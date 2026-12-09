using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.Neutrals.Scientists;

/// <summary>
/// 上層執務室（EzFacilityManager）から開始する施設管理官です。
/// </summary>
public sealed class FacilityManager : CustomRole
{
    private static readonly Vector3 FacilityManagerRoomLocalSpawn = new(-11.772f, 18.314f, 0.100f);

    public override string Name => "Facility Manager";
    public override string Description => "サイト-02 全体の運営を統括する施設管理官。\n施設管理者カードと VIP 防弾ベストを装備し、機動部隊との合流を図れ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScientistTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scientist;
    public override float? MaxHealth => 120f;

    public override Vector3? SpawnPosition =>
        Room.Get(RoomType.EzChef)?.WorldPosition(FacilityManagerRoomLocalSpawn);

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardFacilityManager,
        ItemType.GunCOM18,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(ArmorVip),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 45,
    };
}
