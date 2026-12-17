using InventorySystem.Items;
using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp1344;
using InventorySystem.Items.Usables.Scp1344;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Arguments.Scp914Events;
using MEC;
using PlayerRoles;
using PlayerRoles.FirstPersonControl.Thirdperson.Subcontrollers.Wearables;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ExiledPlayerHandlers = Exiled.Events.Handlers.Player;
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
    private static bool pendingSpawnAsInertSad;

    private bool isInertSadPickup;
    private bool isWornMask;
    private bool allowInternalStatusChange;
    private bool consuming;
    private float lastLockedHintAt;

    public bool IsWornMask => isWornMask;

    public override string Name => "SCP-035";
    public override string Description => "所有欲をそそる白い陶磁器の仮面。";
    public override ItemType BaseType => ItemType.SCP1344;
    public override Rarity Rarity => Rarity.Legendary;

    protected override bool SuppressVanillaEffects => true;
    protected override bool PickupLightEnabled => !isInertSadPickup;
    protected override Color PickupLightColor => new(0.85f, 0.15f, 0.2f);
    protected override float PickupLightIntensity => 0.9f;
    protected override float PickupLightRange => 3.5f;
    protected override string PickupSchematicName => isInertSadPickup ? SadMaskSchematic : SmileMaskSchematic;
    protected override bool UseSchematicPickupProxy => true;
    protected override Quaternion PickupSchematicRotationOffset => Quaternion.Euler(-90f, 0f, 0f);
    protected override Vector3 PickupSchematicOffset => new Vector3(0f, 0.08f, 0f);
    protected override bool ForcePickupUprightOnLanding => true;
    protected override string PickupHint => string.Empty;
    protected override string SelectedHint => isWornMask
        ? string.Empty
        : "<size=22><color=#C50000>SCP-035</color>\n使用すると仮面を装着し、SCP-035へ変貌する。</size>";

    protected override void RegisterEvents()
    {
        ExiledPlayerHandlers.ChangingItem += OnPlayerChangingItem;
        ExiledScp1344Handlers.ChangingStatus += OnScp1344ChangingStatus;
        ExiledScp1344Handlers.ChangedStatus += OnScp1344ChangedStatus;
        ExiledScp1344Handlers.Deactivating += OnScp1344Deactivating;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        ExiledPlayerHandlers.ChangingItem -= OnPlayerChangingItem;
        ExiledScp1344Handlers.ChangingStatus -= OnScp1344ChangingStatus;
        ExiledScp1344Handlers.ChangedStatus -= OnScp1344ChangedStatus;
        ExiledScp1344Handlers.Deactivating -= OnScp1344Deactivating;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStarted()
    {
        EnsureRoundCleanup();
        if (pendingSpawnAsInertSad)
        {
            isInertSadPickup = true;
            pendingSpawnAsInertSad = false;
        }

        base.OnTrackingStarted();
    }

    protected override void OnPickupStarting(PlayerPickingUpItemEventArgs ev)
    {
        // 覚醒後の死亡で落ちた悲しい仮面は完全に無力化されており、触っても何も起きない。
        if (isInertSadPickup)
        {
            ev.IsAllowed = false;
            return;
        }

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

    private void OnPlayerChangingItem(ChangingItemEventArgs ev)
    {
        if (!isWornMask || ev.Item == null || !Check(ev.Item))
            return;

        ev.IsAllowed = false;
        ShowMaskLockedHint(ev.Player);
    }

    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev)
    {
        if (isWornMask)
        {
            ev.IsAllowed = false;
            ShowMaskLockedHint(ev.Player.AsExiled());
            return;
        }

        base.OnDropStarting(ev);
    }

    private void ShowMaskLockedHint(Player? player)
    {
        if (player == null || !player.IsSafePlayer())
            return;

        if (Time.time - lastLockedHintAt < 1.5f)
            return;

        lastLockedHintAt = Time.time;
        player.ShowHint("<size=22><color=#C50000>SCP-035の仮面は顔に張り付いており、外すことができない……！</color></size>", 2.5f);
    }

    protected override void OnDropCompleted(PlayerDroppedItemEventArgs ev)
    {
        // 通常ドロップの仮面は常に活性な笑顔モデルにする。
        isInertSadPickup = false;
        isWornMask = false;
        base.OnDropCompleted(ev);
    }

    protected override void OnScp914ProcessingInventoryItem(Scp914ProcessingInventoryItemEventArgs ev)
    {
        if (isWornMask)
        {
            ev.IsAllowed = false;
            return;
        }

        base.OnScp914ProcessingInventoryItem(ev);
    }

    protected override bool CanStartUse(PlayerUsingItemEventArgs ev)
    {
        if (isInertSadPickup || isWornMask)
            return false;

        Player? player = ev.Player.AsExiled();
        if (player == null || CustomRole.Is<Scp035>(player) || HasDetachedBefore(player))
            return false;

        return base.CanStartUse(ev);
    }

    protected override void OnCustomUse()
    {
        if (isWornMask || Owner is not { } player || !player.IsSafePlayer() || !player.IsAlive)
            return;

        EquipMaskAndTransition(player, forced: false);
    }

    private void OnScp1344ChangingStatus(ChangingStatusEventArgs ev)
    {
        if (!Check(ev.Scp1344))
            return;

        if (allowInternalStatusChange)
            return;

        if (isWornMask)
        {
            ev.IsAllowed = false;
            return;
        }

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

    private void OnScp1344ChangedStatus(ChangedStatusEventArgs ev)
    {
        if (!Check(ev.Scp1344) || !isWornMask)
            return;

        // CustomGoggles と同様に、Active 状態へ移行した直後にバニラ SCP-1344 効果とバニラゴーグルを即座に打ち消す。
        if (ev.Scp1344Status == Scp1344Status.Active && ev.Player is { } player && player.IsSafePlayer())
            SuppressVanilla1344EffectsAndModel(player);
    }

    private void OnScp1344Deactivating(DeactivatingEventArgs ev)
    {
        if (!Check(ev.Scp1344) || !isWornMask || allowInternalStatusChange)
            return;

        ev.IsAllowed = false;
    }

    /// <summary>
    /// 仮面を着用スロット状態へ切り替え、ロール移行と顔面モデル装着を一括で行います。
    /// </summary>
    private void EquipMaskAndTransition(Player player, bool forced)
    {
        if (consuming || isWornMask || CustomRole.Is<Scp035>(player))
            return;

        consuming = true;
        isWornMask = true;

        SuppressVanilla1344EffectsAndModel(player);

        if (Check(player))
            player.CurrentItem = null;

        RoleTypeId originalRole = player.Role.Type;
        bool wasFoundation = IsFoundationPersonnel(player);

        // Possess 内の Role.Set で CurLifeId が進むため、実際の Active 同期はロール移行後に確定させる。
        if (!Scp035.Possess(player, originalRole, wasFoundation))
        {
            ClearWornStatusAndDestroy();
            return;
        }

        AttachMaskModel(player);
        ScheduleWornStatusActivation(player);

        if (forced)
        {
            player.ShowHint(
                "<size=23><color=#C50000><b>SCP-035に意識を乗っ取られた！</b></color>\n" +
                "仮面が顔に張り付き、外すことができない……！</size>",
                7f);
        }
    }

    /// <summary>
    /// ロール移行・インベントリ同期が完了したタイミングで実 Scp1344Item を Active（着用状態）へ移行し、
    /// バニラ効果（X線・盲目・目突き・ゴーグル表示）だけを打ち消します。
    /// </summary>
    internal void ScheduleWornStatusActivation(Player player)
    {
        isWornMask = true;
        consuming = false;

        if (Check(player))
            player.CurrentItem = null;

        uint ownerNetId = player.GetNetId();
        ushort expectedSerial = Serial;

        // Role.Set による CurLifeId 更新と Inventory 同期がクライアントへ届いた後に ServerSetStatus(Active) を送る。
        Timing.CallDelayed(0.2f, () =>
        {
            if (!isWornMask || Serial != expectedSerial)
                return;

            if (Player.Get(ownerNetId) is not { } current || !current.IsSafePlayer() || !current.IsAlive)
                return;

            ApplyRealWornActiveStatus(current);
        });
    }

    private void ApplyRealWornActiveStatus(Player player)
    {
        if (Item?.Base is not Scp1344Item scp1344)
            return;

        if (Check(player))
            player.CurrentItem = null;

        allowInternalStatusChange = true;
        try
        {
            scp1344._savedIntensity = 0;
            scp1344._cancelationTime = 0f;
            scp1344._useTime = 0f;
            scp1344.ServerSetStatus(Scp1344Status.Active);
        }
        finally
        {
            allowInternalStatusChange = false;
        }

        SuppressVanilla1344EffectsAndModel(player);

        uint netId = player.GetNetId();
        Timing.CallDelayed(0f, () =>
        {
            if (Player.Get(netId) is { } target && target.IsSafePlayer() && target.IsAlive)
                SuppressVanilla1344EffectsAndModel(target);
        });
    }

    private static void SuppressVanilla1344EffectsAndModel(Player player)
    {
        player.DisableEffect<CustomPlayerEffects.Scp1344>();
        player.DisableEffect<Blindness>();
        player.DisableEffect<SeveredEyes>();
        WearableSync.DisableWearables(player.ReferenceHub, WearableElements.Scp1344Goggles);
    }

    private void ClearWornStatusAndDestroy()
    {
        Player? owner = Owner;
        isWornMask = false;
        consuming = false;

        if (Item?.Base is Scp1344Item scp1344)
        {
            allowInternalStatusChange = true;
            try
            {
                // ActivateFinalEffects を通さず Idle へ戻すことで SeveredEyes を発生させずに安全解除する。
                scp1344.ServerSetStatus(Scp1344Status.Idle);
            }
            finally
            {
                allowInternalStatusChange = false;
            }
        }

        if (owner != null && owner.IsSafePlayer())
            SuppressVanilla1344EffectsAndModel(owner);

        Destroy();
    }

    /// <summary>
    /// SCP-035 プレイヤーのインベントリに着用状態の SCP-035 スロットを確実に 1 枠確保します。
    /// </summary>
    public static Scp035Item? EnsureWornMaskItem(Player player)
    {
        if (!player.IsSafePlayer() || !player.IsAlive)
            return null;

        foreach (CustomItem tracked in new List<CustomItem>(Tracked))
        {
            if (tracked is Scp035Item mask && mask.Owner == player)
            {
                mask.ScheduleWornStatusActivation(player);
                return mask;
            }
        }

        if (player.IsInventoryFull)
            return null;

        Scp035Item? given = Give<Scp035Item>(player);
        given?.ScheduleWornStatusActivation(player);
        return given;
    }

    /// <summary>
    /// SCP-035 解除・死亡・ロール削除時に、着用状態の SCP-035 スロットをインベントリから取り除きます。
    /// </summary>
    public static void RemoveWornMaskItem(Player player)
    {
        if (!player.IsSafePlayer())
            return;

        foreach (CustomItem tracked in new List<CustomItem>(Tracked))
        {
            if (tracked is Scp035Item mask && mask.isWornMask && mask.Owner == player)
                mask.ClearWornStatusAndDestroy();
        }
    }

    /// <summary>
    /// 途中スポーン・観戦者向けに着用状態の SCP-1344 ステータスメッセージを再同期します。
    /// </summary>
    public static void SyncWornStatusForViewer(Player wearer, Player viewer)
    {
        if (!wearer.IsSafePlayer() || !viewer.IsSafePlayer() || viewer.Connection == null)
            return;

        foreach (CustomItem tracked in Tracked)
        {
            if (tracked is Scp035Item mask && mask.isWornMask && mask.Owner == wearer && mask.Serial != 0)
                viewer.Connection.Send(new Scp1344StatusMessage(mask.Serial, Scp1344Status.Active));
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

    /// <summary>非覚醒時の解除や死亡時に、引き続き拾得可能な笑顔の仮面を床へ落とします。</summary>
    public static Scp035Item? SpawnDetachedMask(
        Vector3 position,
        Player? formerWearer,
        bool blockFormerWearer,
        Quaternion? rotation = null,
        float verticalOffset = 0.2f)
    {
        EnsureRoundCleanup();

        if (blockFormerWearer && formerWearer != null)
        {
            uint netId = formerWearer.GetNetId();
            if (netId != 0)
                DetachedWearerNetIds.Add(netId);
        }

        return CustomItem.Spawn<Scp035Item>(position + Vector3.up * verticalOffset, rotation);
    }

    /// <summary>覚醒後 SCP-035 が倒された際に、触っても何も起きない完全無力化の悲しい仮面を床へ落とします。</summary>
    public static Scp035Item? SpawnInertSadMask(Vector3 position)
    {
        EnsureRoundCleanup();

        pendingSpawnAsInertSad = true;
        try
        {
            return CustomItem.Spawn<Scp035Item>(position + Vector3.up * 0.2f);
        }
        finally
        {
            pendingSpawnAsInertSad = false;
        }
    }

    public static bool HasDetachedBefore(Player? player) =>
        player != null && DetachedWearerNetIds.Contains(player.GetNetId());

    internal static bool IsFoundationPersonnel(Player player)
    {
        if (CustomTeam.Of(player) is { } team)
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
