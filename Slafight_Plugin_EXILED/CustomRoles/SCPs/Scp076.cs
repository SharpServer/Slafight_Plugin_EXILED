using System;
using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Omega7;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// 機動部隊 Omega-7 "Pandora's Box" により投入される異常戦闘員 SCP-076-2 です。
/// 未反逆の間は財団陣営として勝利に貢献し、財団職員 3 キルまたは Omega-7 全滅で SCP 陣営へ反逆します。
/// </summary>
public sealed class Scp076 : CustomRole
{
    private const int RebellionKillThreshold = 3;
    private const float SuppressionCountdownSeconds = 600f;
    private const byte BaseMoveBoost = 25;
    private const byte RebellionMoveBoost = 40;
    private const string SuppressionKillReason = "抑制装置の起爆により終了";

    private static readonly TerminationCause SuppressionDeviceCause = TerminationCause.Custom(
        "successfully terminated by detonation of the restraint device .",
        "は、<color=#ff3333>抑制装置</color>の起爆により終了されました。");

    private bool isRebelling;
    private bool isDetonatingSuppression;
    private bool omegaSevenPresent;
    private int foundationKillCount;
    private float detonationAt;

    public bool IsRebelling => isRebelling;

    public override string Name => "SCP-076";
    public override string Description =>
        "機動部隊 Omega-7 \"Pandora's Box\" に運用される異常戦闘員。\n" +
        "未反逆の間は財団陣営として敵対勢力を排除せよ。\n" +
        "<color=#ff4444>財団職員を 3 人殺害、または Omega-7 が全滅すると反逆状態となり、10 分後に抑制装置が起爆する。</color>";
    protected override float HintDuration => 10f;
    public override string Objective => isRebelling
        ? "抑制装置の起爆までに、視界に入る全ての敵を切り刻め。"
        : "Omega-7 と共闘し、財団の敵対勢力を殲滅せよ。";
    public override string CustomInfo => isRebelling
        ? "<color=#ff2222>SCP-076 [反逆]</color>"
        : "<color=#ff8844>SCP-076 (Omega-7)</color>";
    public override CustomTeam Team => isRebelling
        ? CustomTeam.Get<ScpTeam>()
        : CustomTeam.Get<FoundationTeam>();
    public override string TeamLabel => isRebelling
        ? CustomTeam.Get<ScpTeam>().HudName
        : $"{CustomTeam.Get<FoundationTeam>().HudName} - Omega-7";
    public override RoleTypeId BaseRole => RoleTypeId.Tutorial;
    public override Vector3? SpawnPosition => PositionProvider.GetNtfSpawnPosition();
    public override float? MaxHealth => 1500f;
    public override float? MaxHumeShield => 500f;
    public override float HumeShieldRegenerationMultiplier => 2.5f;

    public override string Status
    {
        get
        {
            if (isRebelling && detonationAt > 0f)
            {
                float remain = Mathf.Max(0f, detonationAt - Time.time);
                int min = Mathf.FloorToInt(remain / 60f);
                int sec = Mathf.FloorToInt(remain % 60f);
                return $"<color=#ff4444>反逆状態 — 抑制装置起爆まで {min:00}:{sec:00}</color>";
            }

            if (foundationKillCount > 0)
                return $"<color=#ffaa44>警告: 財団職員殺害 {foundationKillCount}/{RebellionKillThreshold}</color>";

            return base.Status;
        }
    }

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(Spear),
    ];

    public override IReadOnlyList<RoleEffect> Effects =>
    [
        RoleEffect.Of<NaturalHeal>(1),
        RoleEffect.Of<Scp1853>(1),
        RoleEffect.Of<MovementBoost>(BaseMoveBoost),
    ];

    protected override void RegisterEvents()
    {
        PlayerHandlers.Dying += OnAnyPlayerDying;
        PlayerHandlers.Died += OnAnyPlayerDied;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Died -= OnAnyPlayerDied;
        PlayerHandlers.Dying -= OnAnyPlayerDying;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        SpecificFlagsManager.TryAddFlag(Player, SpecificFlagType.PickingDisabled);
        SpecificFlagsManager.TryAddFlag(Player, SpecificFlagType.DroppingDisabled);

        AbilityBase.Give<AbsolutePowerAbility>(Player);
        AbilityBase.Give<GenerateWeaponAbility>(Player);

        // 部隊全員のスポーン完了後に Omega-7 メンバーの存在を記録する。
        Scope.Delay(1f, _ =>
        {
            omegaSevenPresent = HasLivingOmegaSeven();
        });
    }

    protected override void OnRemoved()
    {
        if (Player.IsSafePlayer())
        {
            SpecificFlagsManager.TryRemoveFlag(Player, SpecificFlagType.PickingDisabled);
            SpecificFlagsManager.TryRemoveFlag(Player, SpecificFlagType.DroppingDisabled);
        }
    }

    /// <summary>
    /// Pandora's Breaker から反逆中の SCP-076-2 の抑制装置を遠隔起爆します。
    /// </summary>
    public static bool TryTriggerRemoteDetonation(Player activator, out string message)
    {
        List<Scp076> active = AllOf<Scp076>()
            .Where(r => r.Player.IsSafePlayer() && r.Player.IsAlive)
            .ToList();

        if (active.Count == 0)
        {
            message = "現在、施設内に生存している SCP-076 は存在しません。";
            return false;
        }

        List<Scp076> rebels = active.Where(r => r.isRebelling).ToList();
        if (rebels.Count == 0)
        {
            message = "SCP-076 は現在制御下にあります（反逆時のみ起爆可能）。";
            return false;
        }

        foreach (Scp076 rebel in rebels)
            rebel.DetonateSuppressionDevice(activator);

        message = $"SCP-076 ({rebels.Count} 体) の抑制装置を遠隔起爆しました！";
        return true;
    }

    private void OnAnyPlayerDying(DyingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        if (IsMine(ev.Player))
        {
            if (isDetonatingSuppression)
                CassieHelper.AnnounceTermination(ev, "SCP 0 7 6", $"<color={ServerColors.Carmine}>SCP-076</color>", SuppressionDeviceCause, true);
            else
                CassieHelper.AnnounceTermination(ev, "SCP 0 7 6", $"<color={ServerColors.Carmine}>SCP-076</color>", true);
            return;
        }

        if (!isRebelling && IsMine(ev.Attacker) && ev.Player.IsSafePlayer() && IsFoundationAligned(ev.Player))
        {
            foundationKillCount++;
            if (foundationKillCount >= RebellionKillThreshold)
                EnterRebellion("財団職員を 3 人殺害したため、制御を振り切った！");
            else
                Player.ShowHint($"<size=22><color=#ffaa44>警告: 財団職員殺害 ({foundationKillCount}/{RebellionKillThreshold})</color></size>", 3f);
        }
    }

    private void OnAnyPlayerDied(DiedEventArgs ev)
    {
        if (isRebelling || !omegaSevenPresent)
            return;

        // 死亡直後の役職切替を待ってから Omega-7 の残存を確認する。
        Scope.Delay(0.5f, _ =>
        {
            if (!isRebelling && omegaSevenPresent && !HasLivingOmegaSeven())
                EnterRebellion("Omega-7 部隊が全滅し、SCP-076 の拘束制御が失われた！");
        });
    }

    private void EnterRebellion(string reason)
    {
        if (isRebelling || !Player.IsSafePlayer() || !Player.IsAlive)
            return;

        isRebelling = true;
        detonationAt = Time.time + SuppressionCountdownSeconds;

        Player.EnableEffect<MovementBoost>(RebellionMoveBoost);
        CustomInfoDisplay.Apply(Player, CustomInfo, CustomInfoOptions);

        Player.ShowHint(
            $"<size=24><color=#ff3333><b>【反逆状態】</b></color>\n{reason}\n" +
            "10 分後に体内の抑制装置が自動起爆する！</size>",
            8f);

        Exiled.API.Features.Cassie.MessageTranslated(
            "Warning . SCP 0 7 6 has lost control . All personnel please terminate it immediately .",
            "<color=#ff3333>警告。SCP-076 の制御が失われました。全職員は直ちに終了措置を行ってください。</color>",
            true);

        Scope.Delay(SuppressionCountdownSeconds, p =>
        {
            if (Check(p) && p.IsAlive)
                DetonateSuppressionDevice(null);
        });
    }

    private void DetonateSuppressionDevice(Player activator)
    {
        if (isDetonatingSuppression || !Player.IsSafePlayer() || !Player.IsAlive)
            return;

        isDetonatingSuppression = true;

        try
        {
            if (Exiled.API.Features.Items.Item.Create(ItemType.GrenadeHE) is ExplosiveGrenade grenade)
            {
                grenade.FuseTime = 0.05f;
                grenade.SpawnActive(Player.Position, activator ?? Player);
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"[Scp076] 抑制装置エフェクト生成に失敗: {exception.Message}");
        }

        Player.Kill(SuppressionKillReason);
    }

    private static bool IsFoundationAligned(Player player)
        => player.IsInTeam<FoundationTeam>() || player.IsInTeam<GuardTeam>() || player.IsInTeam<ScientistTeam>();

    private static bool HasLivingOmegaSeven()
        => PlayersOf<PdxWarden>().Any(p => p.IsAlive) || PlayersOf<PdxWatcher>().Any(p => p.IsAlive);
}
