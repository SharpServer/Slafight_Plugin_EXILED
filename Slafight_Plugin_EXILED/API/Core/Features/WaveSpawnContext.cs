#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Spawnpoints;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;
using Respawning.Waves;
using Respawning.Waves.Generic;
using UnityEngine;
using Player = Exiled.API.Features.Player;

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

    /// <summary>この波の車両にいま乗れるか。NTF 本隊だけは、ヘリが到着している間に限ります。</summary>
    internal bool CanBoard => wave is not NtfSpawnWave || ArrivingHelicopter != null;

    /// <summary>本体がこの波の搭乗先を用意している役職です。</summary>
    private RoleTypeId BoardingRole => wave.TargetFaction == Faction.FoundationStaff
        ? RoleTypeId.NtfPrivate
        : RoleTypeId.ChaosRifleman;

    internal RoleSpawnFlags IntroScreenFlag => wave is NtfSpawnWave
        ? RoleSpawnFlags.None
        : wave.SpawnFlags & RoleSpawnFlags.ShowIntroScreen;

    /// <summary>役職を割り当て、車両に乗せます。</summary>
    /// <returns>スポーン位置を車両側で決めたか。false なら役職側の位置指定を使ってください。</returns>
    internal bool SetRole(Player player, RoleTypeId role, RoleSpawnFlags flags)
    {
        ReferenceHub hub = player.ReferenceHub;

        // NTF 兵科とカオスは、役職変更の中で本体が自分で乗る。
        if (role.GetTeam() == BoardingRole.GetTeam() && role != RoleTypeId.FacilityGuard)
        {
            hub.roleManager.ServerSetRole(role, Reason, flags);
            return wave is not NtfSpawnWave || IsRappelling(player);
        }

        bool boarded = false;

        // 本体の兵科と同じく、スポーン保護が付く前に搭乗を登録する。
        void Board(PlayerSpawningEventArgs ev)
        {
            if (!ev.IsAllowed || ev.Player?.ReferenceHub != hub ||
                ev.Role.RoleTypeId != role || ev.Role.ServerSpawnReason != Reason ||
                !TryBoard(player, ev.Role, out Vector3 position, out float rotation))
                return;

            ev.SetSpawnpoint(position, rotation);
            boarded = true;
        }

        PlayerEvents.Spawning += Board;
        try
        {
            hub.roleManager.ServerSetRole(role, Reason, flags);
        }
        finally
        {
            PlayerEvents.Spawning -= Board;
        }

        return boarded;
    }

    /// <summary>搭乗先を持たない役職を、<see cref="BoardingRole"/> の搭乗先に乗せます。</summary>
    private bool TryBoard(Player player, PlayerRoleBase role, out Vector3 position, out float rotation)
    {
        position = default;
        rotation = 0f;

        if (!BoardingRole.TryGetRoleTemplate(out IFpcRole template) || template.SpawnpointHandler is not { } handler)
            return false;

        ISequencedSpawnpointHandler[] seats = handler is ConditionalSpawnpointHandler conditional
            ? [.. conditional._conditionalSpawnpoints.Where(entry => entry.Condition == Reason).SelectMany(Seats)]
            : [];

        // カオス本隊のように搬入設備を動かさない波は、通常のスポーン地点が車両の位置になる。
        if (seats.Length == 0)
            return handler.TryGetSpawnpoint(out position, out rotation);

        // 同じ波の味方が使っている設備に相乗りする。無ければ空き、それも無ければ最古の設備を空ける。
        ISequencedSpawnpointHandler? seat = seats.FirstOrDefault(entry =>
            entry.SequenceHandler.CanBeUsedByCurrentFaction &&
            entry.SequenceHandler.CurrentFaction == wave.TargetFaction);

        if (seat is null)
        {
            ISequencedSpawnpointHandler[] free = [.. seats.Where(entry => entry.SequenceHandler.IsReset)];
            if (free.Length > 0)
            {
                seat = free[UnityEngine.Random.Range(0, free.Length)];
            }
            else
            {
                seat = seats.OrderBy(entry => entry.SequenceHandler.StartTime).First();
                seat.SequenceHandler.ServerForceResetSpawnSequence();
            }
        }

        if (!seat.TryGetSpawnpoint(out position, out rotation))
            return false;

        ISpawnSequenceHandler sequence = seat.SequenceHandler;
        if (sequence.IsReset)
            sequence.ServerStartSpawnSequence(wave.TargetFaction);

        sequence.ServerRegisterSpawnedPlayer(role);

        if (sequence is not HelicopterSequenceSpawner helicopter || IsRappelling(player))
            return true;

        // 降下エフェクトを拒否されたプレイヤーを、降下待ちに残さない。
        helicopter._playersToDeploy.RemoveAll(entry => entry.Player == player.ReferenceHub);
        return false;
    }

    private static IEnumerable<ISequencedSpawnpointHandler> Seats(
        ConditionalSpawnpointHandler.SerializedSpawnpoint entry) =>
    [
        .. entry.ElevatorSpawnpoints,
        .. entry.BulkheadSpawnpoints,
        .. entry.HelicopterSpawnpoints,
    ];

    private static bool IsRappelling(Player player) =>
        player.TryGetEffect(out Rappelling rappelling) && rappelling.IsEnabled;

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
