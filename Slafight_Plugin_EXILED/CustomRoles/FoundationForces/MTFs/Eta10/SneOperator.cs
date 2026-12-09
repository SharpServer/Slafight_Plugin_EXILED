using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Eta10;

/// <summary>
/// 機動部隊 Eta-10 "See No Evil" の基本隊員（オペレーター）です。
/// </summary>
public sealed class SneOperator : SneRole
{
    public override string Name => "Eta-10 Operator";
    public override string Description =>
        "機動部隊 Eta-10 \"See No Evil\" の基本隊員。\n" +
        "対反ミーム・フィルターゴーグルを装着し、反ミーム脅威を排除せよ。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 2;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunCrossvec,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(AntiMemeGoggle),
        typeof(ArmorInfantry),
        typeof(SerumD),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 160,
    };
}
