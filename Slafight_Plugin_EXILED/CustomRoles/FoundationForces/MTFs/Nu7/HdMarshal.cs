using System;
using System.Collections.Generic;
using System.Linq;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の元帥です。
/// </summary>
public sealed class HdMarshal : HdRole
{
    public override string Name => "Nu-7 Marshal";
    public override string Description =>
        "機動部隊 Nu-7 \"Hammer Down\" の元帥。\n" +
        "Anvil の弾幕で戦線を支え、部隊を勝利へ導け。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfCaptain;
    public override float? MaxHealth => 125f;
    public override int ForceRolePower => 6;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFCaptain,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunN7Anvil),
        typeof(ArmorVip),
        typeof(MediHolder),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 160,
    };

    protected override void OnSpawned()
    {
        if (Player.GetCustomItems<MediHolder>().FirstOrDefault() is { } holder)
        {
            holder.AddStartingContents(ItemType.Medkit);
            holder.AddStartingCustomContents(typeof(SerumC));
        }
        base.OnSpawned();
    }
}
