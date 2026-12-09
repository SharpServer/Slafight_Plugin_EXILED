using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// 消音マークスマンライフル SL-8 で遠距離から敵幹部を排除するカオス狙撃手です。
/// </summary>
public sealed class ChaosSniper : CustomRole
{
    public override string Name => "Chaos Sniper";
    public override string Description =>
        "長距離精密射撃を担うカオス狙撃手。\n" +
        "消音高貫通ライフル SL-8 で敵の指揮官や特殊部隊を撃ち抜け。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosMarauder;
    public override Vector3? SpawnPosition => PositionProvider.GetChaosSpawnPosition();
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 3;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardChaosInsurgency,
        ItemType.GunCOM18,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.Adrenaline,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunSL8),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 40,
        [ItemType.Ammo9x19] = 45,
    };
}
