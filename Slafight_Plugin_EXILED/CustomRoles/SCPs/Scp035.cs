using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Extensions;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp096;
using Exiled.Events.EventArgs.Warhead;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.CustomItems.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ExiledPlayerHandlers = Exiled.Events.Handlers.Player;
using ExiledScp096Handlers = Exiled.Events.Handlers.Scp096;
using ExiledWarheadHandlers = Exiled.Events.Handlers.Warhead;
using LabPlayerEvents = LabApi.Events.Handlers.PlayerEvents;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// ラウンド横断の SCP-035 関連制御（核弾頭解除不能ロック、SCP-096 の味方誤反応防止）を管理します。
/// </summary>
public sealed class Scp035GlobalHandler : EventHandlerBase
{
    public static bool IsWarheadLockedByScp035 { get; private set; }

    public override void RegisterEvents()
    {
        ExiledWarheadHandlers.Starting += OnWarheadStarting;
        ExiledWarheadHandlers.Stopping += OnWarheadStopping;
        ExiledWarheadHandlers.Detonated += OnWarheadDetonated;
        ExiledScp096Handlers.AddingTarget += OnScp096AddingTarget;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ExiledWarheadHandlers.Starting -= OnWarheadStarting;
        ExiledWarheadHandlers.Stopping -= OnWarheadStopping;
        ExiledWarheadHandlers.Detonated -= OnWarheadDetonated;
        ExiledScp096Handlers.AddingTarget -= OnScp096AddingTarget;
        IsWarheadLockedByScp035 = false;
        base.UnregisterEvents();
    }

    public override void OnServerRoundRestarted() => IsWarheadLockedByScp035 = false;

    protected override void OnDisposed() => IsWarheadLockedByScp035 = false;

    private static void OnWarheadStarting(StartingEventArgs ev)
    {
        if (!ev.IsAllowed || ev.Player == null || !ev.Player.IsSafePlayer())
            return;

        if (CustomRole.Of(ev.Player) is not Scp035 scp035)
            return;

        IsWarheadLockedByScp035 = true;
        scp035.EnterAwakenedState();
    }

    private static void OnWarheadStopping(StoppingEventArgs ev)
    {
        if (!IsWarheadLockedByScp035)
            return;

        ev.IsAllowed = false;
        ev.Player?.ShowHint(
            "<size=22><color=red>SCP-035の干渉により、核弾頭は解除不能になっています！</color></size>",
            4f);
    }

    private static void OnWarheadDetonated() => IsWarheadLockedByScp035 = false;

    private static void OnScp096AddingTarget(AddingTargetEventArgs ev)
    {
        if (ev.Target != null && CustomRole.Is<Scp035>(ev.Target))
            ev.IsAllowed = false;
    }
}

/// <summary>
/// SCP-035（所有欲の仮面）カスタムロール。
/// バフ・腐食・回復制限・仮面強制解除＆後遺症・覚醒状態への移行と自動触手など、ロール側の挙動を一元管理します。
/// </summary>
public sealed class Scp035 : CustomRole
{
    private const float NormalHealthBonus = 650f;
    private const float NormalHumeShieldBonus = 150f;
    private const byte NormalDamageBoost = 20;
    private const float DetachHealthThreshold = 100f;
    private const float CorrosionMinInterval = 30f;
    private const float CorrosionMaxInterval = 60f;
    private const float CorrosionDamage = 30f;

    private const float AftereffectDuration = 60f;
    private const float AftereffectTickInterval = 2f;
    private const float AftereffectDamagePerTick = 1.5f;

    private const float AwakenedHealth = 1000f;
    private const float AwakenedHumeShield = 250f;
    private const byte AwakenedDamageBoost = 22;
    private const float AwakenedProximityRange = 4.5f;
    private const float AwakenedProximityCheckInterval = 0.45f;
    private const float AwakenedProximityPerTargetCooldown = 5.5f;
    private const float AwakenedAutoTentacleLifetime = 5f;
    private const float AwakenedProximityMaxVerticalDelta = 2.4f;

    private RoleTypeId? explicitBaseRole;
    private bool possessedFromItem;
    private bool wasFoundationPersonnel;
    private float originalMaxHealth = 100f;
    private float originalHealth = 100f;
    private float originalMaxHumeShield;
    private float originalHumeShield;

    private bool applyingCorrosion;
    private bool detaching;
    private bool detachedCleanly;
    private CoroutineHandle corrosionCoroutine;
    private CoroutineHandle proximityLoop;
    private readonly Dictionary<uint, float> nextAutoTentacleAt = [];

    public bool IsAwakened { get; private set; }

    public override string Name => "SCP-035";
    public override string CustomInfo => "<color=#C50000>SCP-035</color>";
    public override string Description =>
        "所有欲の仮面に肉体を乗っ取られた存在。\n" +
        "触手アビリティを駆使して敵を排除し、核弾頭を起動して覚醒を目指せ。\n" +
        "<color=yellow>※回復アイテムは鎮痛剤のみ使用可能</color>";
    public override string Objective => "SCP陣営として敵対勢力を排除し、核弾頭の起動を目指せ";
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();

    public override RoleTypeId BaseRole =>
        explicitBaseRole ?? (IsHumanRole(PreviousRole) ? PreviousRole : RoleTypeId.Scientist);

    public override string Status => IsAwakened
        ? "状態：<color=#FF2A2A><b>覚醒</b></color>（仮面解除なし / 腐食停止）"
        : "状態：<color=#FF884D>通常</color>（他者攻撃でHP100以下になると仮面解除）";

    protected override float HintDuration => 8f;

    /// <summary>
    /// <see cref="Scp035Item"/> からスムーズに SCP-035 へ移行させます（位置・インベントリ・元ロールを維持）。
    /// </summary>
    public static bool Possess(Player player, RoleTypeId originalRole, bool wasFoundation)
    {
        if (!player.IsSafePlayer() || !player.IsAlive)
            return false;

        float baseMaxHp = player.MaxHealth > 0f ? player.MaxHealth : 100f;
        float baseHp = Mathf.Clamp(player.Health, 1f, baseMaxHp);
        float baseMaxHs = player.MaxHumeShield > 0f ? player.MaxHumeShield : 0f;
        float baseHs = Mathf.Clamp(player.HumeShield, 0f, baseMaxHs);

        var role = new Scp035
        {
            explicitBaseRole = IsHumanRole(originalRole) ? originalRole : RoleTypeId.Scientist,
            possessedFromItem = true,
            wasFoundationPersonnel = wasFoundation,
            originalMaxHealth = baseMaxHp,
            originalHealth = baseHp,
            originalMaxHumeShield = baseMaxHs,
            originalHumeShield = baseHs,
        };

        return role.Spawn(player, RoleSpawnFlags.None);
    }

    protected override void RegisterEvents()
    {
        ExiledPlayerHandlers.Hurting += OnHurting;
        ExiledPlayerHandlers.Dying += OnDying;
        ExiledPlayerHandlers.Handcuffing += OnHandcuffing;
        ExiledPlayerHandlers.Spawned += OnAnyPlayerSpawned;
        LabPlayerEvents.UsingItem += OnUsingItem;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        ExiledPlayerHandlers.Hurting -= OnHurting;
        ExiledPlayerHandlers.Dying -= OnDying;
        ExiledPlayerHandlers.Handcuffing -= OnHandcuffing;
        ExiledPlayerHandlers.Spawned -= OnAnyPlayerSpawned;
        LabPlayerEvents.UsingItem -= OnUsingItem;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        if (!possessedFromItem)
        {
            originalMaxHealth = Player.MaxHealth > 0f ? Player.MaxHealth : 100f;
            originalHealth = Mathf.Clamp(Player.Health, 1f, originalMaxHealth);
            originalMaxHumeShield = 0f;
            originalHumeShield = 0f;
            wasFoundationPersonnel = IsFoundationRole(BaseRole);
        }

        // 通常 SCP-035 ステータス付与（HP +650, HumeShield +150, DamageBoost +20）
        Player.MaxHealth = originalMaxHealth + NormalHealthBonus;
        Player.Health = Mathf.Clamp(originalHealth + NormalHealthBonus, 1f, Player.MaxHealth);

        SetHumeShield(originalMaxHumeShield + NormalHumeShieldBonus);
        Player.HumeShield = Mathf.Clamp(originalHumeShield + NormalHumeShieldBonus, 0f, Player.MaxHumeShield);

        Player.EnableEffect<DamageBoost>(NormalDamageBoost, 0f);
        AbilityBase.Give<Scp035TentacleAbility>(Player);

        // コマンド等から直接スポーンした場合も仮面モデルを確実に付与する（アイテム経由は Scp035Item 側で付与）。
        if (!possessedFromItem && !Player.HasWear(Scp035Item.MaskWearSlot))
            Scp035Item.AttachMaskModel(Player);

        corrosionCoroutine = Scope.Track(Timing.RunCoroutine(CorrosionLoop()));
    }

    protected override void OnRemoved()
    {
        nextAutoTentacleAt.Clear();

        if (Player.IsSafePlayer())
        {
            Scp035Item.RemoveMaskModel(Player);

            if (Player.IsAlive)
            {
                Player.DisableEffect<DamageBoost>();

                if (!detachedCleanly && Player.Role.Type == BaseRole)
                {
                    Player.MaxHealth = originalMaxHealth;
                    Player.Health = Mathf.Clamp(Player.Health, 1f, originalMaxHealth);
                    if (IsAwakened)
                        Player.ChangeAppearance(BaseRole);
                }
            }
        }

        base.OnRemoved();
    }

    /// <summary>覚醒状態へ移行します。</summary>
    public void EnterAwakenedState()
    {
        if (IsAwakened || !Check(Player) || !Player.IsAlive)
            return;

        IsAwakened = true;
        detaching = false;

        if (corrosionCoroutine.IsRunning)
            Timing.KillCoroutines(corrosionCoroutine);
        corrosionCoroutine = default;

        // 覚醒ステータス（HP 1000, HumeShield 250, DamageBoost 22, 腐食0, 仮面解除なし, 見た目チュートリアル）
        Player.MaxHealth = AwakenedHealth;
        Player.Health = AwakenedHealth;
        SetHumeShield(AwakenedHumeShield);
        Player.EnableEffect<DamageBoost>(AwakenedDamageBoost, 0f);

        if (Player.IsCuffed)
            Player.RemoveHandcuffs();

        Player.ChangeAppearance(RoleTypeId.Tutorial);

        if (AbilityBase.Get<Scp035TentacleAbility>(Player) is { } tentacleAbility)
            tentacleAbility.ApplyAwakenedCooldown();
        else
            AbilityBase.Give<Scp035TentacleAbility>(Player);

        if (!proximityLoop.IsRunning)
            proximityLoop = Scope.RunLoop(AwakenedProximityCheckInterval, CheckAwakenedProximityTentacles);

        Player.ShowHint(
            "<size=24><color=#FF2222><b>SCP-035 覚醒状態へ移行！</b></color>\n" +
            "核弾頭は解除不能となり、腐食が停止・仮面解除が無効化された！\n" +
            "触手クールダウンが大幅短縮され、接近する敵へ自動的に触手が出現する！</size>",
            9f);
    }

    private IEnumerator<float> CorrosionLoop()
    {
        while (!IsAwakened && Check(Player) && Player.IsAlive)
        {
            float wait = UnityEngine.Random.Range(CorrosionMinInterval, CorrosionMaxInterval);
            yield return Timing.WaitForSeconds(wait);

            if (IsAwakened || detaching || !Check(Player) || !Player.IsAlive)
                yield break;

            applyingCorrosion = true;
            try
            {
                // 腐食による継続ダメージでは仮面が外れず、そのまま減って死亡する。
                Player.Hurt(CorrosionDamage, "SCP-035の腐食");
            }
            finally
            {
                applyingCorrosion = false;
            }
        }
    }

    private void CheckAwakenedProximityTentacles(Player owner)
    {
        if (!IsAwakened || !Check(owner) || !owner.IsAlive)
            return;

        float now = Time.time;
        Vector3 ownerPos = owner.Position;
        Vector3 ownerEye = owner.CameraTransform.position;
        float rangeSqr = AwakenedProximityRange * AwakenedProximityRange;

        foreach (Player candidate in Player.List)
        {
            if (candidate == null || candidate == owner || !candidate.IsSafePlayer() || !candidate.IsAlive)
                continue;

            if (InternalNpcRegistry.IsManaged(candidate.Id) || candidate.IsInTeam<ScpTeam>())
                continue;

            Vector3 delta = candidate.Position - ownerPos;
            if (Mathf.Abs(delta.y) > AwakenedProximityMaxVerticalDelta)
                continue;

            float sqr = delta.x * delta.x + delta.z * delta.z;
            if (sqr > rangeSqr)
                continue;

            uint targetNetId = candidate.GetNetId();
            if (nextAutoTentacleAt.TryGetValue(targetNetId, out float readyAt) && now < readyAt)
                continue;

            if (Physics.Linecast(ownerEye, candidate.Position + Vector3.up * 0.4f, (int)LayerMasks.OnlyWorldCollision))
                continue;

            nextAutoTentacleAt[targetNetId] = now + AwakenedProximityPerTargetCooldown;

            Vector3 faceDir = ownerPos - candidate.Position;
            faceDir.y = 0f;
            Quaternion rot = faceDir.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(faceDir.normalized, Vector3.up)
                : Quaternion.identity;

            Scp035TentacleAbility.SpawnGroundTentacle(
                candidate.Position,
                rot,
                owner,
                AwakenedAutoTentacleLifetime);
        }
    }

    private void OnHurting(HurtingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        // SCP陣営同士の誤射・干渉を防止する。
        if (IsMine(ev.Player) && ev.Attacker != null && ev.Attacker != Player && ev.Attacker.IsInTeam<ScpTeam>())
        {
            ev.IsAllowed = false;
            return;
        }

        if (IsMine(ev.Attacker) && ev.Player != null && ev.Player != Player && ev.Player.IsInTeam<ScpTeam>())
        {
            ev.IsAllowed = false;
            return;
        }

        if (!IsMine(ev.Player))
            return;

        if (detaching)
        {
            ev.IsAllowed = false;
            return;
        }

        if (IsAwakened || applyingCorrosion)
            return;

        // 他者からの攻撃で HP <= 100 に突入したら仮面が強制解除される。
        if (ev.Attacker == null || ev.Attacker == Player)
            return;

        float shield = Mathf.Max(0f, Player.HumeShield);
        float hpDamage = Mathf.Max(0f, ev.Amount - shield);
        float projectedHp = Player.Health - hpDamage;

        if (projectedHp > DetachHealthThreshold)
            return;

        // 1撃で即死するダメージ（爆弾・MicroHID等）の場合はそのまま死亡させる（OnDyingでSad仮面を落とす）。
        if (projectedHp <= 0f)
            return;

        detaching = true;
        uint netId = NetId;
        float finalHp = Mathf.Clamp(projectedHp, 1f, DetachHealthThreshold);
        Timing.CallDelayed(0f, () =>
        {
            if (Player.Get(netId) is { } target && Check(target) && target.IsAlive)
                ExecuteForcedMaskDetachment(target, finalHp);
        });
    }

    private void ExecuteForcedMaskDetachment(Player player, float remainingHp)
    {
        detachedCleanly = true;

        bool wasFoundation = wasFoundationPersonnel;
        float restoreMaxHp = originalMaxHealth;
        Vector3 dropPosition = player.Position;

        Scp035Item.RemoveMaskModel(player);
        Scp035Item.SpawnDetachedMask(dropPosition, player, blockFormerWearer: true);

        player.DisableEffect<DamageBoost>();
        Remove(player);

        if (wasFoundation)
        {
            // 財団系の人間は仮面が外れると強制的に Dクラス職員になる（位置・インベントリは維持）。
            player.Role.Set(RoleTypeId.ClassD, SpawnReason.ForceClass, RoleSpawnFlags.None);
            player.MaxHealth = 100f;
            player.Health = Mathf.Clamp(remainingHp, 1f, 100f);
            player.ShowHint(
                "<size=22><color=red>ダメージを受けすぎたため、SCP-035の仮面が外れた！</color>\n" +
                "もうこの仮面を拾うことはできない。\n" +
                "<color=#FF9900>財団職員としての資格を失い、Dクラス職員となった……。</color>\n" +
                "1分間、後遺症による継続ダメージを受け続ける。</size>",
                9f);
        }
        else
        {
            player.MaxHealth = restoreMaxHp;
            player.Health = Mathf.Clamp(remainingHp, 1f, restoreMaxHp);
            player.ShowHint(
                "<size=22><color=red>ダメージを受けすぎたため、SCP-035の仮面が外れた！</color>\n" +
                "強化ステータスが剥がれ、もうこの仮面を拾うことはできない。\n" +
                "1分間、後遺症による継続ダメージを受け続ける。</size>",
                8f);
        }

        StartAftereffectCoroutine(player);
    }

    private static void StartAftereffectCoroutine(Player player)
    {
        uint netId = player.GetNetId();
        if (netId == 0)
            return;

        RoundScope.Current.Track(Timing.RunCoroutine(AftereffectLoop(netId)));
    }

    private static IEnumerator<float> AftereffectLoop(uint targetNetId)
    {
        float endTime = Time.time + AftereffectDuration;

        while (Time.time < endTime)
        {
            yield return Timing.WaitForSeconds(AftereffectTickInterval);

            if (Player.Get(targetNetId) is not { } victim || !victim.IsSafePlayer() || !victim.IsAlive)
                yield break;

            if (Is<Scp035>(victim))
                yield break;

            victim.Hurt(AftereffectDamagePerTick, "SCP-035の後遺症");
        }
    }

    private void OnDying(DyingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Player))
            return;

        Scp035Item.RemoveMaskModel(ev.Player);

        // 非覚醒時の死亡（腐食死・大ダメージ即死）は悲しい仮面を床に落とす。
        if (!IsAwakened)
            Scp035Item.SpawnDetachedMask(ev.Player.Position, ev.Player, blockFormerWearer: false);

        CassieHelper.AnnounceTermination(ev, "SCP 0 3 5", $"<color={Team.Color}>{Name}</color>", true);
    }

    private void OnHandcuffing(HandcuffingEventArgs ev)
    {
        if (IsMine(ev.Target))
            ev.IsAllowed = false;
    }

    private void OnAnyPlayerSpawned(Exiled.Events.EventArgs.Player.SpawnedEventArgs ev)
    {
        if (!IsAwakened || ev.Player == null || !ev.Player.IsSafePlayer() || ev.Player == Player)
            return;

        if (!Check(Player) || !Player.IsAlive)
            return;

        Player.ChangeAppearance(RoleTypeId.Tutorial, [ev.Player]);
    }

    private void OnUsingItem(PlayerUsingItemEventArgs ev)
    {
        if (!ev.IsAllowed || !Check(ev.Player))
            return;

        // 回復アイテムは鎮痛剤（Painkillers）のみ使用可能。
        if (ev.UsableItem.Type is ItemType.Medkit or ItemType.Adrenaline or ItemType.SCP500)
        {
            ev.IsAllowed = false;
            Player.ShowHint("<size=22><color=red>SCP-035は鎮痛剤以外の回復アイテムを使用できません。</color></size>", 3f);
        }
    }

    private static bool IsHumanRole(RoleTypeId role) => role is
        RoleTypeId.ClassD or
        RoleTypeId.Scientist or
        RoleTypeId.FacilityGuard or
        RoleTypeId.NtfPrivate or
        RoleTypeId.NtfSergeant or
        RoleTypeId.NtfSpecialist or
        RoleTypeId.NtfCaptain or
        RoleTypeId.ChaosConscript or
        RoleTypeId.ChaosRifleman or
        RoleTypeId.ChaosRepressor or
        RoleTypeId.ChaosMarauder;

    private static bool IsFoundationRole(RoleTypeId role) => role is
        RoleTypeId.Scientist or
        RoleTypeId.FacilityGuard or
        RoleTypeId.NtfPrivate or
        RoleTypeId.NtfSergeant or
        RoleTypeId.NtfSpecialist or
        RoleTypeId.NtfCaptain;
}
