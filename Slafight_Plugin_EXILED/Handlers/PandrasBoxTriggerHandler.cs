using System.Linq;
using Exiled.API.Features;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.SpawnSets.FoundationForces;
using UnityEngine;

using ServerHandlers = Exiled.Events.Handlers.Server;
using WarheadHandlers = Exiled.Events.Handlers.Warhead;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// Alpha Warhead 起爆時に一定確率で機動部隊 Omega-7 "Pandora's Box" を緊急投入します。
/// </summary>
public sealed class PandrasBoxTriggerHandler : EventHandlerBase
{
    private const int MinimumSpectators = 2;
    private const float TriggerChance = 1f / 3f;
    private const float DeployDelaySeconds = 4f;

    private static bool triggeredThisRound;

    public override void RegisterEvents()
    {
        WarheadHandlers.Detonated += OnWarheadDetonated;
        ServerHandlers.RestartingRound += OnRestartingRound;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= OnRestartingRound;
        WarheadHandlers.Detonated -= OnWarheadDetonated;
        base.UnregisterEvents();
    }

    private static void OnRestartingRound()
    {
        triggeredThisRound = false;
    }

    private static void OnWarheadDetonated()
    {
        if (triggeredThisRound)
            return;

        RoundScope.Current.Delay(DeployDelaySeconds, () =>
        {
            if (triggeredThisRound || Round.IsLobby || Round.IsEnded)
                return;

            int spectators = Player.List.Count(p =>
                p.IsSafePlayer() && p.Role.Type is RoleTypeId.Spectator);

            if (spectators < MinimumSpectators)
                return;

            if (Random.value >= TriggerChance)
                return;

            WaveTriggerOutcome outcome = SpawnSystem.TriggerWave(new PandrasBoxWaveSet()).Outcome;
            triggeredThisRound = outcome is WaveTriggerOutcome.IntroStarted or WaveTriggerOutcome.SpawnedImmediately;
        });
    }
}
