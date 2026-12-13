using System;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// モデレーター向けの視線操作ツールです。
/// <c>T</c> (投げキー) でモード切替、コイン使用で実行します。破壊的操作は 2 段階確認を要求します。
/// </summary>
public sealed class ModeratorUtil : CustomItem
{
    private const float RaycastDistance = 32f;
    private const float ConfirmWindowSeconds = 4f;
    private const string KickReason = "モデレーターによってサーバーからキックされました。";

    public enum ModMode
    {
        Inspect,
        Warn,
        HealAndClear,
        BringOrTeleport,
        ClearInventory,
        Kick,
    }

    private static readonly ModMode[] Modes = (ModMode[])Enum.GetValues(typeof(ModMode));

    private ModMode currentMode = ModMode.Inspect;
    private ModMode pendingConfirmMode;
    private uint pendingConfirmTargetNetId;
    private float pendingConfirmUntil;

    public override string Name => "Moderator Utility";
    public override string Description => "視線先のプレイヤーを確認・処置できる管理者ツール。\nTキーでモード切替 / クリックで実行（破壊操作は2回確認）。";
    public override ItemType BaseType => ItemType.Coin;
    public override bool IgnoreCategoryLimits => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.cyan;
    protected override string SelectedHint =>
        $"<size=23><b>Moderator Utility</b> [{GetModeLabel(currentMode)}]</size>\n" +
        $"<size=19>{GetModeHelp(currentMode)}\n<color=#aaaaaa>(Tキー: モード切替 / クリック: 実行)</color></size>";
    protected override float SelectedHintDuration => 3.5f;

    protected override void RegisterEvents()
    {
        PlayerHandlers.FlippingCoin += OnFlippingCoin;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.FlippingCoin -= OnFlippingCoin;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        ClearPendingConfirm();
        base.OnTrackingStopped();
    }

    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev)
    {
        if (!ev.Throw)
            return;

        Player moderator = Player.Get(ev.Player.ReferenceHub);
        if (!moderator.IsSafePlayer())
            return;

        ev.IsAllowed = false;
        ClearPendingConfirm();

        int next = ((int)currentMode + 1) % Modes.Length;
        currentMode = Modes[next];

        moderator.ShowHint(
            $"<size=23><b>モード切替:</b> {GetModeLabel(currentMode)}</size>\n" +
            $"<size=19>{GetModeHelp(currentMode)}</size>",
            3f);
    }

    private void OnFlippingCoin(FlippingCoinEventArgs ev)
    {
        if (ev?.Player == null || !Check(ev.Player))
            return;

        Player moderator = ev.Player;
        if (!TryRaycast(moderator, out Player target, out RaycastHit hit))
        {
            ClearPendingConfirm();
            moderator.ShowHint("<size=21><color=#ff9966>視線先に有効な対象がありません。</color></size>", 2f);
            return;
        }

        switch (currentMode)
        {
            case ModMode.Inspect:
                ExecuteInspect(moderator, target);
                break;

            case ModMode.Warn:
                ExecuteWarn(moderator, target);
                break;

            case ModMode.HealAndClear:
                ExecuteHealAndClear(moderator, target);
                break;

            case ModMode.BringOrTeleport:
                ExecuteBringOrTeleport(moderator, target, hit);
                break;

            case ModMode.ClearInventory:
                ExecuteConfirmedAction(moderator, target, ModMode.ClearInventory, "インベントリ消去", p =>
                {
                    p.ClearInventory();
                    p.ShowHint("<size=24><color=#ffaa44>管理者によりインベントリが整理されました。</color></size>", 4f);
                });
                break;

            case ModMode.Kick:
                ExecuteConfirmedAction(moderator, target, ModMode.Kick, "キック", p => p.Kick(KickReason));
                break;
        }
    }

    private static void ExecuteInspect(Player moderator, Player target)
    {
        if (!target.IsSafePlayer())
        {
            moderator.ShowHint("<size=21><color=#ff9966>プレイヤーに照準を合わせてください。</color></size>", 2f);
            return;
        }

        string roleName = CustomRole.Of(target)?.Name ?? target.Role.Type.ToString();
        string teamName = CustomTeam.Of(target)?.Name ?? target.Role.Team.ToString();
        string flags = $"{(target.IsCuffed ? "[拘束]" : string.Empty)}{(target.IsGodModeEnabled ? "[God]" : string.Empty)}{(target.IsBypassModeEnabled ? "[Bypass]" : string.Empty)}";

        moderator.ShowHint(
            $"<size=21><b>[Inspect]</b> {target.Nickname} (ID:{target.Id}) {flags}\n" +
            $"Role: {roleName} / Team: {teamName}\n" +
            $"HP: {target.Health:0}/{target.MaxHealth:0}  HS: {target.HumeShield:0}  Ping: {target.Ping}ms\n" +
            $"UserId: {target.UserId}</size>",
            6f);
    }

    private static void ExecuteWarn(Player moderator, Player target)
    {
        if (!target.IsSafePlayer())
        {
            moderator.ShowHint("<size=21><color=#ff9966>警告対象のプレイヤーに照準を合わせてください。</color></size>", 2f);
            return;
        }

        target.ShowHint(
            "<size=26><color=#ff4444><b>[管理者警告]</b></color>\n" +
            "モデレーターから注意を受けています。ルールに従い行動を改めてください。</size>",
            6f);
        moderator.ShowHint($"<size=21><color=#88ff88>{target.Nickname} に警告を送信しました。</color></size>", 3f);
    }

    private static void ExecuteHealAndClear(Player moderator, Player target)
    {
        if (!target.IsSafePlayer())
        {
            moderator.ShowHint("<size=21><color=#ff9966>回復対象のプレイヤーに照準を合わせてください。</color></size>", 2f);
            return;
        }

        target.Health = target.MaxHealth;
        target.DisableAllEffects();
        target.ShowHint("<size=22><color=#88ff88>管理者により体力・状態異常が回復されました。</color></size>", 3f);
        moderator.ShowHint($"<size=21><color=#88ff88>{target.Nickname} を全回復・状態異常解除しました。</color></size>", 3f);
    }

    private static void ExecuteBringOrTeleport(Player moderator, Player target, RaycastHit hit)
    {
        if (target.IsSafePlayer())
        {
            Vector3 destination = moderator.Position + moderator.CameraTransform.forward * 1.8f + Vector3.up * 0.1f;
            target.Position = destination;
            moderator.ShowHint($"<size=21><color=#88ccff>{target.Nickname} を手前へ移動しました。</color></size>", 2.5f);
            return;
        }

        Vector3 safePoint = hit.point + hit.normal * 0.5f + Vector3.up * 0.5f;
        moderator.Position = safePoint;
        moderator.ShowHint("<size=21><color=#88ccff>照準先へ移動しました。</color></size>", 2f);
    }

    private void ExecuteConfirmedAction(
        Player moderator,
        Player target,
        ModMode mode,
        string actionName,
        Action<Player> action)
    {
        if (!target.IsSafePlayer())
        {
            ClearPendingConfirm();
            moderator.ShowHint($"<size=21><color=#ff9966>{actionName}対象のプレイヤーに照準を合わせてください。</color></size>", 2f);
            return;
        }

        uint targetNetId = target.GetNetId();
        bool isConfirmed =
            pendingConfirmMode == mode
            && pendingConfirmTargetNetId == targetNetId
            && Time.time <= pendingConfirmUntil;

        if (!isConfirmed)
        {
            pendingConfirmMode = mode;
            pendingConfirmTargetNetId = targetNetId;
            pendingConfirmUntil = Time.time + ConfirmWindowSeconds;

            moderator.ShowHint(
                $"<size=23><color=#ffaa44><b>[確認]</b> {target.Nickname} に対して「{actionName}」を実行しますか？</color>\n" +
                $"<size=19>{ConfirmWindowSeconds:0}秒以内にもう一度クリックすると実行されます。</size></size>",
                ConfirmWindowSeconds);
            return;
        }

        ClearPendingConfirm();
        action(target);
        moderator.ShowHint($"<size=21><color=#ff6666>{target.Nickname} に対して「{actionName}」を実行しました。</color></size>", 3f);
    }

    private void ClearPendingConfirm()
    {
        pendingConfirmTargetNetId = 0;
        pendingConfirmUntil = 0f;
    }

    private static bool TryRaycast(Player moderator, out Player hitPlayer, out RaycastHit hit)
    {
        hitPlayer = null;
        hit = default;
        Transform cam = moderator.CameraTransform;
        Vector3 origin = cam.position + cam.forward * 0.35f;

        foreach (RaycastHit candidate in Physics
                     .RaycastAll(origin, cam.forward, RaycastDistance, ~0, QueryTriggerInteraction.Ignore)
                     .OrderBy(h => h.distance))
        {
            ReferenceHub hub = ResolveHub(candidate.collider);

            // 自分自身と、名札用などの Internal NPC は素通りする。
            if (hub != null && (hub == moderator.ReferenceHub || InternalNpcRegistry.IsManaged(hub.PlayerId)))
                continue;

            hit = candidate;

            if (hub != null && Player.Get(hub) is { } player && player.IsSafePlayer())
                hitPlayer = player;

            return true;
        }

        return false;
    }

    /// <summary>
    /// 着せたモデルの当たり判定は ReferenceHub の子ではないので、<see cref="IDestructible"/> の netId から装着者を引きます。
    /// </summary>
    private static ReferenceHub ResolveHub(Collider collider)
    {
        ReferenceHub hub = collider.GetComponentInParent<ReferenceHub>();

        if (hub != null)
            return hub;

        return collider.TryGetComponent(out IDestructible destructible) &&
               ReferenceHub.TryGetHubNetID(destructible.NetworkId, out hub)
            ? hub
            : null;
    }

    private static string GetModeLabel(ModMode mode) => mode switch
    {
        ModMode.Inspect => "<color=#88ddff>情報確認</color>",
        ModMode.Warn => "<color=#ffee66>警告送信</color>",
        ModMode.HealAndClear => "<color=#88ff88>全回復・異常解除</color>",
        ModMode.BringOrTeleport => "<color=#aa99ff>引き寄せ / 地点移動</color>",
        ModMode.ClearInventory => "<color=#ffaa44>インベントリ消去 (2段階確認)</color>",
        ModMode.Kick => "<color=#ff5555>キック (2段階確認)</color>",
        _ => mode.ToString(),
    };

    private static string GetModeHelp(ModMode mode) => mode switch
    {
        ModMode.Inspect => "照準先の役職・HP・UserId 等を表示します。",
        ModMode.Warn => "照準先のプレイヤーへ管理者警告を表示します。",
        ModMode.HealAndClear => "照準先の体力・エフェクトを正常状態へ回復します。",
        ModMode.BringOrTeleport => "プレイヤーに合わせると引き寄せ、床/壁に合わせると自身が移動します。",
        ModMode.ClearInventory => "照準先プレイヤーの所持品を消去します（2回クリックで確定）。",
        ModMode.Kick => "照準先プレイヤーをサーバーからキックします（2回クリックで確定）。",
        _ => string.Empty,
    };
}
