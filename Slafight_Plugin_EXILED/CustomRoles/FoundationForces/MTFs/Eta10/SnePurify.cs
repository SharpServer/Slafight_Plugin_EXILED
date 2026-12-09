using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Eta10;

/// <summary>
/// 機動部隊 Eta-10 "See No Evil" の隊長（ピュリファイ）です。
/// </summary>
public sealed class SnePurify : SneRole
{
    public override string Name => "Eta-10 Purify";
    public override string Description =>
        "機動部隊 Eta-10 \"See No Evil\" の指揮官。\n" +
        "重武装と各種血清を駆使し、反ミーム汚染を根絶せよ。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfCaptain;
    public override float? MaxHealth => 120f;
    public override int ForceRolePower => 5;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFCaptain,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunFRMGX),
        typeof(AntiMemeGoggle),
        typeof(NeutralizeGrenade),
        typeof(ArmorVip),
        typeof(SerumC),
        typeof(SerumD),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 160,
    };
}
