using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.Guards;

/// <summary>
/// 施設警備部門を指揮する保安部長です。上層 EzChef から出動します。
/// </summary>
public sealed class SecurityChief : CustomRole
{
    public override string Name => "Security Chief";
    public override string Description => "施設警備員を統括する保安部長。\n改良型 FSP-18 と上位保安カードで警備隊を率い、職員を救出せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<GuardTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.FacilityGuard;
    public override float? MaxHealth => 115f;
    public override int ForceRolePower => 3;

    public override Vector3? SpawnPosition =>
        Room.Get(RoomType.EzChef)?.WorldPosition(Vector3.up * 0.75f);

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.Medkit,
        ItemType.Adrenaline,
        ItemType.GrenadeFlash,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(KeycardSecurityChief),
        typeof(GunFSP18),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 120,
    };
}
