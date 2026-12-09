using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.Guards;

/// <summary>
/// 地上の搬入経路から施設へ物資・武装を届ける補給責任者です。
/// 暫定的に NTF スポーン地点または Chaos スポーン地点のいずれかにスポーンします。
/// </summary>
public sealed class SupplyManager : CustomRole
{
    public override string Name => "Supply Manager";
    public override string Description => "地上の物資搬入を担当する補給責任者。\n武器庫権限カードと充実した装備を味方へ届けよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<GuardTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.FacilityGuard;
    public override float? MaxHealth => 110f;
    public override int ForceRolePower => 2;

    public override Vector3? SpawnPosition =>
        UnityEngine.Random.value < 0.5f
            ? PositionProvider.GetNtfSpawnPosition()
            : PositionProvider.GetChaosSpawnPosition();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.Medkit,
        ItemType.Adrenaline,
        ItemType.Radio,
        ItemType.Flashlight,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(KeycardSupplyManager),
        typeof(GunP90),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 150,
    };
}
