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

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Omega7;

/// <summary>
/// 機動部隊 Omega-7 "Pandora's Box" の隊長・監視官です。
/// </summary>
public sealed class PdxWarden : CustomRole
{
    public override string Name => "Omega-7 Warden";
    public override string Description =>
        "機動部隊 Omega-7 \"Pandora's Box\" の現場指揮官。\n" +
        "SCP-076 を前線へ導きつつ、反乱時は Pandora's Breaker で即座に抑止せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfCaptain;
    public override Vector3? SpawnPosition => PositionProvider.GetNtfSpawnPosition();
    public override float? MaxHealth => 125f;
    public override int ForceRolePower => 5;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFCaptain,
        ItemType.Medkit,
        ItemType.Adrenaline,
        ItemType.GrenadeHE,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunFRMGX),
        typeof(ArmorVip),
        typeof(PandraBreaker),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 160,
    };
}
