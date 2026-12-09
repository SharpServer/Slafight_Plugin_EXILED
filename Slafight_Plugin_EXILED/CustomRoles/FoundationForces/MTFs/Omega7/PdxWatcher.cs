using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Omega7;

/// <summary>
/// 機動部隊 Omega-7 "Pandora's Box" の護衛・監視隊員です。
/// </summary>
public sealed class PdxWatcher : CustomRole
{
    public override string Name => "Omega-7 Watcher";
    public override string Description =>
        "機動部隊 Omega-7 \"Pandora's Box\" の監視隊員。\n" +
        "SCP-076 を援護しつつ、全滅や裏切りが起きないよう警戒せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfSpecialist;
    public override Vector3? SpawnPosition => PositionProvider.GetNtfSpawnPosition();
    public override float? MaxHealth => 110f;
    public override int ForceRolePower => 3;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunE11SR,
        ItemType.Medkit,
        ItemType.Adrenaline,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(ArmorInfantry),
        typeof(PandraBreaker),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 120,
    };
}
