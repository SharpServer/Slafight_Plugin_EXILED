using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.ClassD;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.Neutrals.Scientists;

/// <summary>
/// SCP-173 の観察実験を担当していた研究員です。
/// </summary>
public sealed class ObjectObserver : CustomRole
{
    public override string Name => "Object Observer";
    public override string Description => "SCP-173 収容室の観察任務に当たっていた研究員。見張りに慣れ、人より長く瞬きを我慢できる。\n研究権限カードと S-NAV を携え、速やかに安全な脱出を目指せ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScientistTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scientist;
    public override float? MaxHealth => 100f;

    public override Vector3? SpawnPosition => Janitor.Resolve173ConnectorPosition();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardResearchCoordinator,
        ItemType.Medkit,
        ItemType.Flashlight,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(SNAV300),
    ];
}
