using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.Guards;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.ClassD;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.Scientists;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using UnityEngine;

namespace Slafight_Plugin_EXILED.SpawnSets.RoundStart;

public class FirstRolesHumanSet : SpawnSet
{
    public override string Name => "First Spawn Human Roles";

    public override bool RoundRobin => true;

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        // Dクラス枠
        SpawnSetRoleDefinition.Pool(count: 99,
            SpawnSetRoleDefinition.Vanilla(RoleTypeId.ClassD, count: 99),
            SpawnSetRoleDefinition.Custom<Janitor>(count: 3),
            SpawnSetRoleDefinition.Custom<ChaosUndercoverAgent>(count: 1)),

        // 科学者枠
        SpawnSetRoleDefinition.Pool(count: 99,
            SpawnSetRoleDefinition.Vanilla(RoleTypeId.Scientist, count: 99),
            SpawnSetRoleDefinition.Custom<ZoneManager>(count: 2),
            SpawnSetRoleDefinition.Custom<FacilityManager>(count: 1),
            SpawnSetRoleDefinition.Custom<Engineer>(count: 99),
            SpawnSetRoleDefinition.Custom<ObjectObserver>(count: 1)),

        // 警備員枠
        SpawnSetRoleDefinition.Pool(count: 99,
            SpawnSetRoleDefinition.Vanilla(RoleTypeId.FacilityGuard, count: 99),
            SpawnSetRoleDefinition.Custom<EvacuationGuard>(count: 1),
            SpawnSetRoleDefinition.Custom<SecurityChief>(count: 1),
            SpawnSetRoleDefinition.Custom<ChamberGuard>(count: 1),
            SpawnSetRoleDefinition.Custom<SupplyManager>(count: 2)),
    ];
}

public class FirstRolesSCPsSet : SpawnSet
{
    public override string Name => "First Spawn SCPs Roles";

    protected override int ResolveAllowedCount(int candidateCount) =>
        HasForcedCandidates ? base.ResolveAllowedCount(candidateCount) : Mathf.Max(1, candidateCount / 5);

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        // バニラベース SCPs
        SpawnSetRoleDefinition.Custom<Scp173>(count: 1, weight: 1.15f),
        SpawnSetRoleDefinition.Custom<Scp106>(count: 1, weight: 1.1f),
        SpawnSetRoleDefinition.Custom<Scp939>(count: 1, weight: 1.1f),
        SpawnSetRoleDefinition.Custom<Scp049>(count: 1, weight: 1.08f),
        // 079は単独だと何もできないので2体目以降から。
        SpawnSetRoleDefinition.Custom<Scp079>(count: 1, weight: 1.05f).AfterSpawned(1),
        SpawnSetRoleDefinition.Custom<Scp3114>(count: 1, weight: 0.85f),
        SpawnSetRoleDefinition.Custom<Scp096>(count: 1, weight: 0.9f),
        SpawnSetRoleDefinition.Custom<Scp953>(count: 1, weight: 0.9f),

        // カスタム SCPs
        SpawnSetRoleDefinition.Custom<Scp610>(count: 1, weight: 0.85f),
        SpawnSetRoleDefinition.Custom<Scp035>(count: 1, weight: 0.85f),
        // 3005は強力なので2体目以降から。
        SpawnSetRoleDefinition.Custom<Scp3005>(count: 1, weight: 0.95f).AfterSpawned(1),
        // 999は中立癒やし枠なので単独 SCP にならないよう2体目以降から低確率で出現。
        SpawnSetRoleDefinition.Custom<Scp999>(count: 1, weight: 0.35f).AfterSpawned(1),
    ];
}
