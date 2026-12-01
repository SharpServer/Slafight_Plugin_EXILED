using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Scp1344;
using InventorySystem.Items.Usables.Scp1344;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ExiledScp1344Handlers = Exiled.Events.Handlers.Scp1344;

namespace Slafight_Plugin_EXILED.CustomItems.SCPs;

/// <summary>
/// SCP-035（所有欲の仮面）アイテム。
/// 仮面の床モデル・装着モデルの管理、拾得制限、およびカスタムロール <see cref="Scp035"/> へのスムーズな移行を担います。
/// </summary>
public sealed class Scp035Item : CustomUsableItem
{
    public const string SmileMaskSchematic = "SCP035_Mask_Smile";
    public const string SadMaskSchematic = "SCP035_Mask_Sad";
    public const string MaskWearSlot = "scp035-mask";

    // 調整済みの顔面位置（Scientist 基準 0.6135, 0.175）を Head ボーン原点基準へ変換し、わずかに前方クリアランスを持たせたオフセット。
    // Head ボーン基準にすることで、待機・歩き・しゃがみ・首振り・役職ごとの身長差に自動追従する。
    private static readonly Vector3 MaskHeadLocalOffset = new(0f, 0.0725f, 0.18f);

    // ダメージによって仮面が外れたプレイヤーは、そのラウンド中もう拾えない。
    private static readonly HashSet<uint> DetachedWearerNetIds = [];
    private static RoundScope? blockedScope;
    private static bool pendingSpawnAsSad;

    private bool isSadPickup;
    private bool consuming;

    public override string Name => "SCP-035";
    public override string Description => "所有欲をそそる白い陶磁器の仮面。";
    public override ItemType BaseType => ItemType.SCP1344;
    public override Rarity Rarity => Rarity.Legendary;

    protected override bool SuppressVanillaEffects => true;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.85f, 0.15f, 0.2f);
    protected override float PickupLightIntensity => 0.9f;
    protected override float PickupLightRange => 3.5f;
    protected override string PickupSchematicName => isSadPickup ? SadMaskSchematic : SmileMaskSchematic;
    protected override Quaternion PickupSchematicRotationOffset => Quaternion.Euler(-90f, 0f, 0f);
    protected override Vector3 PickupSchematicOffset => new Vector3(0f, 0.08f, 0f);
    protected override bool ForcePickupUprightOnLanding => true;
    protected override string PickupHint => string.Empty;
    protected override string SelectedHint =>
        "<size=22><color=#C50000>SCP-035</color>\n使用すると仮面を装着し、SCP-035へ変貌する。</size>";

    protected override void RegisterEvents()
    {
        ExiledScp1344Handlers.ChangingStatus += OnScp1344ChangingStatus;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        ExiledScp1344Handlers.ChangingStatus -= OnScp1344ChangingStatus;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStarted()
    {
        EnsureRoundCleanup();
        if (pendingSpawnAsSad)
        {
            isSadPickup = true;
            pendingSpawnAsSad = false;
        }

        base.OnTrackingStarted();
    }

    protected override void OnPickupStarting(PlayerPickingUpItemEventArgs ev)
    {
        Player? player = ev.Player.AsExiled();
        if (player == null || !player.IsSafePlayer())
            return;

        if (CustomRole.Is<Scp035>(player))
        {
            ev.IsAllowed = false;
            return;
        }

        if (HasDetachedBefore(player))
        {
            ev.IsAllowed = false;
            player.ShowHint("<size=22><color=red>一度仮面が外れたため、もう拾うことができない……。</color></size>", 3.5f);
            return;
        }

        base.OnPickupStarting(ev);
    }

    protected override void OnPickupCompleted(PlayerPickedUpItemEventArgs ev)
    {
        base.OnPickupCompleted(ev);

        Player? player = ev.Player.AsExiled();
        if (player == null || !player.IsSafePlayer() || !player.IsAlive)
            return;

        // 機動部隊は拾っただけでは被らず、自発的に使用して装着できる。
        if (player.IsInTeam<FoundationTeam>())
        {
            player.ShowHint(
                "<size=22><color=#70C3FF>機動部隊の訓練により、SCP-035の精神干渉に耐えた。</color>\nアイテムを使用すると自発的に装着できる。</size>",
                6f);
            return;
        }

        // 機動部隊以外が拾った場合は強制的に着用し、SCP-035へ移行する。
        uint netId = player.GetNetId();
        Timing.CallDelayed(0f, () =>
        {
            if (Player.Get(netId) is { } target && target.IsSafePlayer() && target.IsAlive)
                EquipMaskAndTransition(target, forced: true);
        });
    }

    protected override void OnDropCompleted(PlayerDroppedItemEventArgs ev)
    {
        // MTF 等が手動で落とした仮面は通常の笑顔モデルに戻す。
        isSadPickup = false;
        base.OnDropCompleted(ev);
    }

    protected override bool CanStartUse(PlayerUsingItemEventArgs ev)
    {
        Player? player = ev.Player.AsExiled();
        if (player == null || CustomRole.Is<Scp035>(player) || HasDetachedBefore(player))
            return false;

        return base.CanStartUse(ev);
    }

    protected override void OnCustomUse()
    {
        if (Owner is not { } player || !player.IsSafePlayer() || !player.IsAlive)
            return;

        EquipMaskAndTransition(player, forced: false);
    }

    private void OnScp1344ChangingStatus(ChangingStatusEventArgs ev)
    {
        if (!Check(ev.Scp1344))
            return;

        // バニラ SCP-1344 の目突き・X線・SeveredEyes へ入る前に止めて SCP-035 装着へ移行する。
        if (ev.Scp1344StatusNew is Scp1344Status.Stabbing or Scp1344Status.Active)
        {
            ev.IsAllowed = false;

            if (ev.Player is { } player && player.IsSafePlayer() && player.IsAlive)
            {
                uint netId = player.GetNetId();
                Timing.CallDelayed(0f, () =>
                {
                    if (Player.Get(netId) is { } target && target.IsSafePlayer() && target.IsAlive)
                        EquipMaskAndTransition(target, forced: false);
                });
            }
        }
    }

    /// <summary>
    /// 仮面の消費・ロールへのスムーズな移行・顔面モデルの装着を一括で行います。
    /// </summary>
    private void EquipMaskAndTransition(Player player, bool forced)
    {
        if (consuming || CustomRole.Is<Scp035>(player))
            return;

        consuming = true;

        // SCP-1344 のバニラ装着演出で一時的に付く視覚エフェクトを念のため払う。
        player.DisableEffect<CustomPlayerEffects.Scp1344>();
        player.DisableEffect<Blindness>();
        player.DisableEffect<SeveredEyes>();

        RoleTypeId originalRole = player.Role.Type;
        bool wasFoundation = IsFoundationPersonnel(player);

        // 先にインベントリ上の仮面アイテムを消費してからカスタムロールへ移行する。
        Destroy();

        if (!Scp035.Possess(player, originalRole, wasFoundation))
            return;

        AttachMaskModel(player);

        if (forced)
        {
            player.ShowHint(
                "<size=23><color=#C50000><b>SCP-035に意識を乗っ取られた！</b></color>\n" +
                "仮面が顔に張り付き、外すことができない……！</size>",
                7f);
        }
    }

    /// <summary>プレイヤーの顔面に通常の笑顔仮面モデルを装着します。</summary>
    public static PlayerWear? AttachMaskModel(Player player)
    {
        if (!player.IsSafePlayer())
            return null;

        return player.Wear(SmileMaskSchematic, new WearOptions
        {
            Slot = MaskWearSlot,
            Anchor = WearAnchor.Head,
            Offset = MaskHeadLocalOffset,
            OffsetIsBoneLocal = true,
            FollowAnimationRotation = true,
            Scale = Vector3.one * 1.06f,
            ShowToWearer = false,
        });
    }

    /// <summary>プレイヤーの顔面から仮面モデルを外します。</summary>
    public static void RemoveMaskModel(Player player)
    {
        if (player.IsSafePlayer())
            player.RemoveWear(MaskWearSlot);
    }

    /// <summary>ダメージによる解除や死亡時に悲しい顔の仮面を床へ落とします。</summary>
    public static Scp035Item? SpawnDetachedMask(Vector3 position, Player? formerWearer, bool blockFormerWearer)
    {
        EnsureRoundCleanup();

        if (blockFormerWearer && formerWearer != null)
        {
            uint netId = formerWearer.GetNetId();
            if (netId != 0)
                DetachedWearerNetIds.Add(netId);
        }

        pendingSpawnAsSad = true;
        try
        {
            return CustomItem.Spawn<Scp035Item>(position + Vector3.up * 0.2f);
        }
        finally
        {
            pendingSpawnAsSad = false;
        }
    }

    public static bool HasDetachedBefore(Player? player) =>
        player != null && DetachedWearerNetIds.Contains(player.GetNetId());

    internal static bool IsFoundationPersonnel(Player player)
    {
        if (player.GetTeam() is { } team)
        {
            if (team is FoundationTeam or GuardTeam or ScientistTeam or O5Team)
                return true;

            if (!team.IsGroupOfInterest)
                return true;
        }

        return player.Role.Type is
            RoleTypeId.Scientist or
            RoleTypeId.FacilityGuard or
            RoleTypeId.NtfPrivate or
            RoleTypeId.NtfSergeant or
            RoleTypeId.NtfSpecialist or
            RoleTypeId.NtfCaptain;
    }

    private static void EnsureRoundCleanup()
    {
        if (ReferenceEquals(blockedScope, RoundScope.Current))
            return;

        blockedScope = RoundScope.Current;
        DetachedWearerNetIds.Clear();
        blockedScope.OnEnd(() => DetachedWearerNetIds.Clear());
    }
}
