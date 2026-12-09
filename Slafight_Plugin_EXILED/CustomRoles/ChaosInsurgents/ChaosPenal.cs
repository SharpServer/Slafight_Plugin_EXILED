using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// 軽装で前線に投入されるカオス懲罰兵です。
/// </summary>
public sealed class ChaosPenal : CustomRole
{
    public override string Name => "Chaos Penal";
    public override string Description =>
        "最低限の武装のみを支給されたカオス懲罰兵。\n" +
        "機動力と数の優位を活かし、本隊の突破口を切り開け。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosConscript;
    public override Vector3? SpawnPosition => PositionProvider.GetChaosSpawnPosition();
    public override float? MaxHealth => 95f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.GunFSP9,
        ItemType.ArmorLight,
        ItemType.Painkillers,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(KeycardConscripts),
        typeof(FakeGrenade),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 90,
    };
}
