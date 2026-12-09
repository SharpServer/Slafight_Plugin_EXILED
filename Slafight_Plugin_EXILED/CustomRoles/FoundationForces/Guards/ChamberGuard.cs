using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.ClassD;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.Guards;

/// <summary>
/// SCP-173 収容室の直近警備を担当するチェンバーガードです。
/// </summary>
public sealed class ChamberGuard : CustomRole
{
    public override string Name => "Chamber Guard";
    public override string Description => "SCP-173 収容室の警備任務に就いていた施設警備員。\n観察員を護衛しつつ、収容違反に備えよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<GuardTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.FacilityGuard;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 1;

    public override Vector3? SpawnPosition => Janitor.Resolve173ConnectorPosition();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardGuard,
        ItemType.GunFSP9,
        ItemType.ArmorLight,
        ItemType.Medkit,
        ItemType.Radio,
        ItemType.Flashlight,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(FakeGrenade),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 60,
    };
}
