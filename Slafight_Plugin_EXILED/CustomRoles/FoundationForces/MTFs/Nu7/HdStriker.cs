using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の向こう鎚 (Striker) です。
/// </summary>
public sealed class HdStriker : HdRole
{
    public override string Name => "Nu-7 Striker";
    public override string Description =>
        "機動部隊 Nu-7 \"Hammer Down\" の向こう鎚。\n" +
        "Maul を手に、足の止まった SCP へ踏み込め。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 110f;
    public override int ForceRolePower => 2;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunN7Maul),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo12gauge] = 42,
    };
}
