#nullable enable
using System;
using Exiled.API.Features;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using PlayerRoles;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;
using Respawning.Waves;
using Respawning.Waves.Generic;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>実際にバニラの入場演出を開始したウェーブの役職割り当てスコープです。</summary>
internal sealed class WaveSpawnContext(SpawnableWaveBase wave)
{
    [ThreadStatic]
    private static WaveSpawnContext? current;

    internal static WaveSpawnContext? Current => current;

    private RoleChangeReason Reason => wave is IMiniWave ? RoleChangeReason.RespawnMiniwave : RoleChangeReason.Respawn;

    internal static HelicopterSequenceSpawner? ArrivingHelicopter
    {
        get
        {
            HelicopterSequenceSpawner? spawner = HelicopterSequenceSpawner.Singleton;
            return spawner != null && spawner._sequenceAnimator != null &&
                   spawner._sequenceAnimator._serverIsArriving
                ? spawner
                : null;
        }
    }

    internal bool CanUseIntro(RoleTypeId role) => wave switch
    {
        NtfSpawnWave => ArrivingHelicopter != null && role.GetTeam() == Team.FoundationForces,
        NtfMiniWave => role != RoleTypeId.FacilityGuard && role.GetTeam() == Team.FoundationForces,
        ChaosSpawnWave or ChaosMiniWave => role.GetTeam() == Team.ChaosInsurgency,
        _ => false,
    };

    internal RoleSpawnFlags IntroScreenFlag => wave is NtfSpawnWave
        ? RoleSpawnFlags.None
        : wave.SpawnFlags & RoleSpawnFlags.ShowIntroScreen;

    internal void SetRole(Player player, RoleTypeId role, RoleSpawnFlags flags)
    {
        ReferenceHub hub = player.ReferenceHub;
        if (role != RoleTypeId.FacilityGuard || wave is not NtfSpawnWave || ArrivingHelicopter is not { } helicopter)
        {
            hub.roleManager.ServerSetRole(role, Reason, flags);
            return;
        }

        // 本体の NTF 兵科と同じく、スポーン保護が付く前に降下を登録する。
        void SetHelicopterSpawnpoint(PlayerSpawningEventArgs ev)
        {
            if (!ev.IsAllowed || !ev.UseSpawnPoint || ev.Player?.ReferenceHub != hub ||
                ev.Role.RoleTypeId != role || ev.Role.ServerSpawnReason != Reason || IsRappelling(player))
                return;

            if (helicopter.IsReset)
                helicopter.ServerStartSpawnSequence(Faction.FoundationStaff);

            helicopter.ServerRegisterSpawnedPlayer(ev.Role);
            if (IsRappelling(player))
                ev.SetSpawnpoint(helicopter.Position);
            else
                helicopter._playersToDeploy.RemoveAll(entry => entry.Player == hub);
        }

        PlayerEvents.Spawning += SetHelicopterSpawnpoint;
        try
        {
            hub.roleManager.ServerSetRole(role, Reason, flags);
        }
        finally
        {
            PlayerEvents.Spawning -= SetHelicopterSpawnpoint;
        }
    }

    internal static bool IsRappelling(Player player) =>
        player.TryGetEffect(out Rappelling rappelling) && rappelling.IsEnabled;

    internal bool UsesSequencePosition(Player player) => wave is not NtfSpawnWave || IsRappelling(player);

    internal static IDisposable Push(WaveSpawnContext? context)
    {
        WaveSpawnContext? previous = current;
        current = context;
        return new Scope(previous);
    }

    private sealed class Scope(WaveSpawnContext? previous) : IDisposable
    {
        public void Dispose() => current = previous;
    }
}
