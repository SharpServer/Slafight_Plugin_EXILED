using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.Guards;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.ClassD;
using Slafight_Plugin_EXILED.CustomRoles.Neutrals.Scientists;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Handlers;

namespace Slafight_Plugin_EXILED.SpawnSets.RoundStart;

public class FirstRolesHumanSet : SpawnSet
{
    public override string Name => "First Spawn Human Roles";

    protected override List<Player> TargetPlayers()
    {
        List<Player> players = base.TargetPlayers();
        if (!WaitingForPlayersLobbyHandler.HasPendingRoundStart)
            return players;

        HashSet<uint> existing = [.. players.Select(p => p.GetNetId())];
        foreach (Player player in Player.List)
        {
            if (WaitingForPlayersLobbyHandler.IsPendingRoundStart(player) && existing.Add(player.GetNetId()))
                players.Add(player);
        }

        return players.Shuffled();
    }

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        // 通常枠
        SpawnSetRoleDefinition.Vanilla(RoleTypeId.ClassD, count: 99, weight: 4.5f),
        SpawnSetRoleDefinition.Vanilla(RoleTypeId.Scientist, count: 99, weight: 2.5f),
        SpawnSetRoleDefinition.Vanilla(RoleTypeId.FacilityGuard, count: 99, weight: 2.0f),

        // 下層・収容室周辺カスタム枠
        SpawnSetRoleDefinition.Custom<Janitor>(count: 1, weight: 1.2f),
        SpawnSetRoleDefinition.Custom<ObjectObserver>(count: 1, weight: 1.0f),
        SpawnSetRoleDefinition.Custom<ChamberGuard>(count: 1, weight: 1.0f),

        // 管理職・専門職員カスタム枠
        SpawnSetRoleDefinition.Custom<ZoneManager>(count: 1, weight: 1.1f).AfterSpawned(2),
        SpawnSetRoleDefinition.Custom<Engineer>(count: 1, weight: 1.0f).AfterSpawned(2),
        SpawnSetRoleDefinition.Custom<FacilityManager>(count: 1, weight: 0.9f).AfterSpawned(4),

        // 警備・補給・潜入カスタム枠
        SpawnSetRoleDefinition.Custom<EvacuationGuard>(count: 1, weight: 1.0f).AfterSpawned(2),
        SpawnSetRoleDefinition.Custom<SecurityChief>(count: 1, weight: 0.95f).AfterSpawned(3),
        SpawnSetRoleDefinition.Custom<SupplyManager>(count: 1, weight: 0.85f).AfterSpawned(4),
        SpawnSetRoleDefinition.Custom<ChaosUndercoverAgent>(count: 1, weight: 0.8f).AfterSpawned(5),
    ];
}

public class FirstRolesSCPsSet : SpawnSet
{
    public override string Name => "First Spawn SCPs Roles";

    protected override List<Player> TargetPlayers()
    {
        List<Player> players = base.TargetPlayers();
        if (!WaitingForPlayersLobbyHandler.HasPendingRoundStart)
            return players;

        HashSet<uint> existing = [.. players.Select(p => p.GetNetId())];
        foreach (Player player in Player.List)
        {
            if (WaitingForPlayersLobbyHandler.IsPendingRoundStart(player) && existing.Add(player.GetNetId()))
                players.Add(player);
        }

        return players.Shuffled();
    }

    public override int AllowedPlayerCount => Player.List.Count(p => p.IsSafePlayer()) switch
    {
        < 4 => 1,
        < 8 => 2,
        < 12 => 3,
        _ => 4,
    };

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        // バニラベース SCPs
        SpawnSetRoleDefinition.Custom<Scp173>(count: 1, weight: 1.15f),
        SpawnSetRoleDefinition.Custom<Scp106>(count: 1, weight: 1.1f),
        SpawnSetRoleDefinition.Custom<Scp939>(count: 1, weight: 1.1f),
        SpawnSetRoleDefinition.Custom<Scp049>(count: 1, weight: 1.08f),
        // 079は単独だと何もできないので2体目以降から。
        SpawnSetRoleDefinition.Custom<Scp079>(count: 1, weight: 1.05f).AfterSpawned(1),
        SpawnSetRoleDefinition.Custom<Scp3114>(count: 1, weight: 0.95f),
        SpawnSetRoleDefinition.Custom<Scp096>(count: 1, weight: 0.85f),

        // カスタム SCPs
        SpawnSetRoleDefinition.Custom<Scp610>(count: 1, weight: 0.9f),
        // 3005は強力なので2体目以降から。
        SpawnSetRoleDefinition.Custom<Scp3005>(count: 1, weight: 0.95f).AfterSpawned(1),
        // 999は中立癒やし枠なので単独 SCP にならないよう2体目以降から低確率で出現。
        SpawnSetRoleDefinition.Custom<Scp999>(count: 1, weight: 0.35f).AfterSpawned(1),
    ];
}
