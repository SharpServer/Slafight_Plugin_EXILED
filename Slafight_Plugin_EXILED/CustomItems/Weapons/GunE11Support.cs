using LabApi.Events.Arguments.PlayerEvents;
using System.Collections.Generic;
using Effects.Outlines;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using PlayerRoles.FirstPersonControl;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerEvents = Exiled.Events.Handlers.Player;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

public sealed class GunE11Support : CustomFirearm
{
    public override string Name => "E-11-SR OBSERVER";
    public override string Description =>
        "20発装填。命中した敵を25m以内の味方に2秒間共有する。再発動は10秒後。";
    public override ItemType BaseType => ItemType.GunE11SR;
    public override Rarity Rarity => Rarity.Rare;

    protected override float? Damage => 28f;
    protected override float? Penetration => 0.72f;
    protected override float? DamageFalloffDistance => 75f;
    protected override int? MagazineCapacity => 20;
    protected override bool AttachmentsModifyCapacity => false;

    protected override string PickupSchematicName => "E11_OBSERVER";
    protected override bool UseSchematicPickupProxy => true;
    protected override bool UseSchematicPickupInteractable => true;

    protected override bool ForcePickupUprightOnLanding => true;
    protected override Quaternion PickupSchematicRotationOffset => Quaternion.Euler(90f, 0f, 0f);
    protected override Vector3 PickupSchematicOffset => Vector3.up * 0.043f;

    // 専用モデルの親は Coin のため、銃の弾倉と薬室を別途保持する。
    private object droppedAmmo;
    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev) => droppedAmmo = OnCaptureState(ev.Item);
    protected override void OnOwnerDying(PlayerDyingEventArgs ev)
    {
        if (Item is { } gun) droppedAmmo = OnCaptureState(gun);
    }

    protected override void OnPickupCompleted(PlayerPickedUpItemEventArgs ev)
    {
        if (droppedAmmo != null) OnRestoreState(ev.Item, droppedAmmo);
        droppedAmmo = null;
    }

    private float nextMark;
    protected override void RegisterEvents()
    {
        base.RegisterEvents();
        PlayerEvents.Hurt += OnHit;
    }

    protected override void UnregisterEvents()
    {
        PlayerEvents.Hurt -= OnHit;
        base.UnregisterEvents();
    }

    private void OnHit(HurtEventArgs ev)
    {
        if (Time.time < nextMark || ev.Amount <= 0 || !Check(ev.Attacker) ||
            ev.HandlerOutput != PlayerStatsSystem.DamageHandlerBase.HandlerOutput.Damaged ||
            ev.DamageHandler.Base is not PlayerStatsSystem.FirearmDamageHandler ||
            !ev.Attacker.IsEnemyOf(ev.Player) || !ev.Player.IsAlive ||
            ev.Player.ReferenceHub.roleManager.CurrentRole is not IFpcRole role) return;

        var model = role.FpcModule.CharacterModelInstance;
        if (model == null || model.OutlineController == null) return;
        uint id = model.OutlineController.NetId;
        if (id == 0) return;
        var outline = new OutlineEffect(id, 120, Color.cyan, 4f, 0f, true, false, null);
        var viewers = new List<ReferenceHub>();
        foreach (Player ally in ev.Attacker.GetAllies(includeSelf: true))
        {
            if (!NetGuards.IsReadyClient(ally) || (ally.Position - ev.Attacker.Position).sqrMagnitude > 625f) continue;
            ally.ReferenceHub.connectionToClient.Send(new OutlineAddMessage(outline));
            viewers.Add(ally.ReferenceHub);
        }
        if (viewers.Count == 0) return;
        nextMark = Time.time + 10f;
        void Clear()
        {
            foreach (ReferenceHub hub in viewers)
                if (NetGuards.IsReadyClient(hub))
                    hub.connectionToClient.Send(new OutlineRemoveMessage(id, outline.OutlineId));
            viewers.Clear();
        }
        RoundScope.Current.OnEnd(Clear);
        RoundScope.Current.Delay(2f, Clear);
    }
}
