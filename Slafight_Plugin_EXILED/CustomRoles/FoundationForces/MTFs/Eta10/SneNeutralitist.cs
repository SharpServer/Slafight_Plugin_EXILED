using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Eta10;

/// <summary>
/// 機動部隊 Eta-10 "See No Evil" の対反ミーム無力化専門員（ニュートラライティスト）です。
/// </summary>
public sealed class SneNeutralitist : SneRole
{
    public override string Name => "Eta-10 Neutralitist";
    public override string Description =>
        "機動部隊 Eta-10 \"See No Evil\" の反ミーム無力化専門員。\n" +
        "複数の無力化グレネードと Serum-C で SCP-3005 と第五教会を撃破せよ。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfSpecialist;
    public override float? MaxHealth => 110f;
    public override int ForceRolePower => 4;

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
        typeof(NeutralizeGrenade),
        typeof(SerumC),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 120,
    };
}
