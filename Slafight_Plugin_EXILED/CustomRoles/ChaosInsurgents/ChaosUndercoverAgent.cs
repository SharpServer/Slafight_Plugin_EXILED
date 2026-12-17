using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Extensions;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// 上層 Gate A ドアの少し前に潜伏スポーンするカオス潜入諜報員です。
/// </summary>
public sealed class ChaosUndercoverAgent : CustomRole
{
    private const float OffsetInFrontOfGateADoor = 2.2f;

    public override string Name => "Chaos Undercover Agent";
    public override string Description =>
        "財団職員に成りすまして施設内部へ潜入したカオス諜報員。\n" +
        "C.U.A Spy Kit で外見を切り替えつつ、内部から財団を撹乱し D クラスを救出せよ。";
    public override string CustomInfo => "Facility Guard";
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosConscript;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 2;

    public override Vector3? SpawnPosition => ResolveEzGateAFrontPosition();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.ArmorLight,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(KeycardConscripts),
        typeof(CuaSpyKit),
        typeof(GunSuppressiver),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 108,
    };

    protected override void RegisterEvents()
    {
        PlayerHandlers.Verified += OnVerified;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Verified -= OnVerified;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        Scope.Delay(0.25f, p =>
        {
            if (Check(p) && !CuaSpyKit.HasControlledAppearance(p))
                p.SetAppearance(RoleTypeId.FacilityGuard, showIntroScreen: false, skipJump: true);
        });
    }

    protected override void OnRemoved()
    {
        CuaSpyKit.ClearPlayerState(NetId);
        base.OnRemoved();
    }

    private void OnVerified(VerifiedEventArgs ev)
    {
        if (!ev.Player.IsSafePlayer())
            return;

        Scope.Delay(0.5f, p =>
        {
            if (!Check(p) || !ev.Player.IsSafePlayer())
                return;

            if (CuaSpyKit.HasControlledAppearance(p))
            {
                if (CuaSpyKit.TryGetActiveDisguise(p, out RoleTypeId disguiseRole))
                    p.SetAppearance(disguiseRole, [ev.Player], showIntroScreen: false, skipJump: true);
                return;
            }

            p.SetAppearance(RoleTypeId.FacilityGuard, [ev.Player], showIntroScreen: false, skipJump: true);
        });
    }

    /// <summary>
    /// 上層 Gate A 部屋のドアから室内側へ少し手前の座標を算出します。
    /// </summary>
    private static Vector3? ResolveEzGateAFrontPosition()
    {
        Room ezGateA = Room.Get(RoomType.EzGateA);
        Door gateADoor = Door.Get(DoorType.GateA);

        if (ezGateA != null && gateADoor != null)
        {
            Vector3 toRoomCenter = ezGateA.Position - gateADoor.Position;
            toRoomCenter.y = 0f;

            Vector3 inward = toRoomCenter.sqrMagnitude > 0.01f
                ? toRoomCenter.normalized
                : ezGateA.Transform.forward;

            return gateADoor.Position + inward * OffsetInFrontOfGateADoor + Vector3.up * 0.5f;
        }

        return ezGateA?.WorldPosition(Vector3.up);
    }
}
