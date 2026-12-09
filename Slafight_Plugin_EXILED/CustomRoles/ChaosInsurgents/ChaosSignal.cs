using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// S-NAV と消音 SMG を携行し、索敵・通信支援を担うカオス通信兵です。
/// </summary>
public sealed class ChaosSignal : CustomRole
{
    public override string Name => "Chaos Signal";
    public override string Description =>
        "索敵・電子支援を担当するカオス通信兵。\n" +
        "S-NAV 310 と消音銃 Suppressiver で敵配置を把握し、味方を誘導せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosConscript;
    public override Vector3? SpawnPosition => PositionProvider.GetChaosSpawnPosition();
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 2;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardChaosInsurgency,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunSuppressiver),
        typeof(SNAV310),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 144,
    };
}
