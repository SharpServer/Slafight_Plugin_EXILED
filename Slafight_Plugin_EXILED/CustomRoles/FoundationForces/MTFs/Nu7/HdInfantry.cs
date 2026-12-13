using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の歩兵です。
/// </summary>
public sealed class HdInfantry : HdRole
{
    public override string Name => "Nu-7 Infantry";
    public override string Description =>
        "機動部隊 Nu-7 \"Hammer Down\" の歩兵。\n" +
        "最下級でも装備は一級品。部隊の数として戦線を押し上げろ。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 105f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunCrossvec,
        ItemType.Medkit,
        ItemType.GrenadeFlash,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 160,
    };
}
