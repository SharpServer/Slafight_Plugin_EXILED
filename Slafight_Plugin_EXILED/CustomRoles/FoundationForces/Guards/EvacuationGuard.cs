using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.Guards;

/// <summary>
/// 下層武器庫（LCZ Armory）に配置され、初期避難誘導を担う避難警備員です。
/// </summary>
public sealed class EvacuationGuard : CustomRole
{
    public override string Name => "Evacuation Guard";
    public override string Description => "軽度収容区画の避難誘導を担う警備員。\n下層武器庫から出動し、研究員の確保と D クラスの鎮圧を行え。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<GuardTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.FacilityGuard;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 2;

    public override Vector3? SpawnPosition =>
        Room.Get(RoomType.LczArmory)?.WorldPosition(Vector3.up);

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardGuard,
        ItemType.GunFSP9,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.GrenadeFlash,
        ItemType.Radio,
        ItemType.Flashlight,
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 90,
    };
}
