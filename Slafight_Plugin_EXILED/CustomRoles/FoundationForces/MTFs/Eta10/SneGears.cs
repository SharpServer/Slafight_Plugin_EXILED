using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Eta10;

/// <summary>
/// 機動部隊 Eta-10 "See No Evil" の装備・支援担当（ギアーズ）です。
/// </summary>
public sealed class SneGears : SneRole
{
    public override string Name => "Eta-10 Gears";
    public override string Description =>
        "機動部隊 Eta-10 \"See No Evil\" の装備支援隊員。\n" +
        "無力化グレネードと高度救急キットで前線を維持せよ。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfSergeant;
    public override float? MaxHealth => 105f;
    public override int ForceRolePower => 3;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunE11SR,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(AntiMemeGoggle),
        typeof(NeutralizeGrenade),
        typeof(AdvancedMedkit),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 120,
    };
}
