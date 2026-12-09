using System.Collections.Generic;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using LabApi.Events.Arguments.ServerEvents;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Entities;

/// <summary>
/// SCP-513-1 のストーキング対象管理と出現サイクルを担うイベントハンドラ。
/// EventHandlerRegistry により自動登録され、netId ベースで対象を追跡します。
/// </summary>
public sealed class Scp513Handler : EventHandlerBase
{
    private static readonly HashSet<uint> StalkingTargetNetIds = [];
    private static readonly List<Scp513Manifestation> ActiveManifestations = [];
    private static CoroutineHandle loopHandle;

    public static void AddTarget(Player? player)
    {
        if (player == null || !player.IsSafePlayer())
            return;

        uint netId = player.GetNetId();
        if (netId == 0)
            return;

        StalkingTargetNetIds.Add(netId);
        EnsureLoopRunning();
    }

    public static void RemoveTarget(Player? player)
    {
        if (player == null)
            return;

        uint netId = player.GetNetId();
        if (netId != 0)
            StalkingTargetNetIds.Remove(netId);
    }

    public override void RegisterEvents()
    {
        PlayerHandlers.ChangingRole += OnChangingRole;
        PlayerHandlers.Died += OnDied;
        PlayerHandlers.Left += OnLeft;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        PlayerHandlers.ChangingRole -= OnChangingRole;
        PlayerHandlers.Died -= OnDied;
        PlayerHandlers.Left -= OnLeft;
        base.UnregisterEvents();
    }

    public override void OnServerRoundStarted()
    {
        ResetState();
        EnsureLoopRunning();
    }

    public override void OnServerRoundEnded(RoundEndedEventArgs ev) => ResetState();

    public override void OnServerRoundRestarted() => ResetState();

    protected override void OnDisposed() => ResetState();

    private static void OnChangingRole(ChangingRoleEventArgs ev)
    {
        if (ev == null || !ev.IsAllowed || ev.Player == null)
            return;

        RemoveTarget(ev.Player);
    }

    private static void OnDied(DiedEventArgs ev)
    {
        if (ev?.Player != null)
            RemoveTarget(ev.Player);
    }

    private static void OnLeft(LeftEventArgs ev)
    {
        if (ev?.Player != null)
            RemoveTarget(ev.Player);
    }

    private static void EnsureLoopRunning()
    {
        if (!loopHandle.IsRunning)
            loopHandle = Timing.RunCoroutine(StalkingLoop());
    }

    private static void ResetState()
    {
        if (loopHandle.IsRunning)
            Timing.KillCoroutines(loopHandle);
        loopHandle = default;

        DestroyActiveManifestations();
        StalkingTargetNetIds.Clear();
    }

    private static void DestroyActiveManifestations()
    {
        foreach (Scp513Manifestation manifestation in ActiveManifestations)
            manifestation?.Destroy();

        ActiveManifestations.Clear();
    }

    private static IEnumerator<float> StalkingLoop()
    {
        while (true)
        {
            if (RoundSummary.SummaryActive)
            {
                DestroyActiveManifestations();
                loopHandle = default;
                yield break;
            }

            DestroyActiveManifestations();

            yield return Timing.WaitForSeconds(Random.Range(8f, 15f));

            if (RoundSummary.SummaryActive)
            {
                loopHandle = default;
                yield break;
            }

            foreach (uint netId in new List<uint>(StalkingTargetNetIds))
            {
                Player? player = Player.Get(netId);
                if (player == null || !player.IsSafePlayer() || !player.IsAlive)
                {
                    if (player == null || !player.IsConnected)
                        StalkingTargetNetIds.Remove(netId);
                    continue;
                }

                Vector3 spawnPos = player.Position + player.Transform.forward * 7.5f;
                Vector3 lookDir = player.Position - spawnPos;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude < 0.001f)
                    lookDir = new Vector3(player.Transform.forward.x, 0f, player.Transform.forward.z);

                Quaternion rotation = lookDir.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                    : Quaternion.identity;

                var manifestation = (Scp513Manifestation)new Scp513Manifestation
                {
                    Position = spawnPos,
                    Rotation = rotation,
                    TargetPlayer = player,
                }.Create();

                ActiveManifestations.Add(manifestation);
            }

            yield return Timing.WaitForSeconds(Random.Range(2f, 7f));
        }
    }
}
