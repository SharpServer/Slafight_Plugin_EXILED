using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の指揮官です。部隊で唯一 Tongs を持ちます。
/// </summary>
public sealed class HdCommander : HdRole
{
    public override string Name => "Nu-7 Commander";
    public override string Description =>
        "機動部隊 Nu-7 \"Hammer Down\" の指揮官。\n" +
        "Tongs で SCP の足を止め、その隙に部隊で叩け。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfSergeant;
    public override float? MaxHealth => 115f;
    public override int ForceRolePower => 5;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunN7Sledge),
        typeof(TongsGrenade),
        typeof(ArmorVip),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 120,
    };
}
