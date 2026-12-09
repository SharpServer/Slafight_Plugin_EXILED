using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// 大容量軽機関銃 Super Logicer と重装甲で前線を粉砕するカオス・コマンドーです。
/// </summary>
public sealed class ChaosCommando : CustomRole
{
    public override string Name => "Chaos Commando";
    public override string Description =>
        "カオス・インサージェンシーの精鋭重装指揮官。\n" +
        "Super Logicer と VIP 防弾ベストの火力・耐久力で敵部隊を圧倒せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosRepressor;
    public override Vector3? SpawnPosition => PositionProvider.GetChaosSpawnPosition();
    public override float? MaxHealth => 135f;
    public override int ForceRolePower => 5;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardChaosInsurgency,
        ItemType.Adrenaline,
        ItemType.GrenadeHE,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunSuperLogicer),
        typeof(ArmorVip),
        typeof(AdvancedMedkit),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo762x39] = 200,
    };
}
