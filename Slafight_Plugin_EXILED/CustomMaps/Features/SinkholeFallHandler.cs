using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Hazards;
using Exiled.Events.EventArgs.Player;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features;

public sealed class SinkholeFallHandler : EventHandlerBase
{
    private sealed class Fall
    {
        public Player Player;
        public uint Id;
        public int Life;
        public bool GodMode;
    }
    private readonly Dictionary<uint, Fall> falls = [];

    public override void RegisterEvents()
    {
        ServerHandlers.RoundStarted += OnRoundStarted;
        PlayerHandlers.Left += OnLeft;
        PlayerHandlers.ChangingRole += OnChangingRole;
        base.RegisterEvents();
    }
    public override void UnregisterEvents()
    {
        ServerHandlers.RoundStarted -= OnRoundStarted;
        PlayerHandlers.Left -= OnLeft;
        PlayerHandlers.ChangingRole -= OnChangingRole;
        Cleanup();
        base.UnregisterEvents();
    }
    private void OnRoundStarted()
    {
        Cleanup();
        var scope = RoundScope.Current;
        scope.OnEnd(Cleanup);
        scope.RunLoop(0.5f, Scan);
    }
    private void Scan()
    {
        if (Round.IsLobby || Round.IsEnded) return;
        foreach (var player in Player.List)
        {
            if (!player.IsSafePlayer() || !player.IsAlive || Scp106.IsScp(player)) continue;
            uint id = player.GetNetId();
            if (id == 0 || falls.ContainsKey(id)) continue;
            foreach (var hazard in Hazard.List)
            {
                if (hazard.Type != HazardType.Sinkhole || Vector3.Distance(player.Position, hazard.Position) > 1.5f) continue;
                var fall = new Fall { Player = player, Id = id, Life = player.LifeIdentifier, GodMode = player.IsGodModeEnabled };
                falls[id] = fall;
                player.IsGodModeEnabled = true;
                try { SpeakerApi.Play("SinkholeFall.ogg", $"Sinkhole_{id}", player.Position, destroyOnEnd: true, isSpatial: true, maxDistance: 10f); }
                catch (Exception ex) { Log.Warn($"[Sinkhole] 音声再生に失敗しました: {ex.Message}"); }
                RoundScope.Current.Track(Timing.RunCoroutine(Animate(fall, hazard.Position)));
                break;
            }
        }
    }
    private IEnumerator<float> Animate(Fall fall, Vector3 position)
    {
        var start = fall.Player.Position;
        float started = Time.time;
        while (Time.time - started < 3f)
        {
            if (!Valid(fall) || !fall.Player.IsAlive) { Finish(fall); yield break; }
            fall.Player.Position = Vector3.Lerp(start, position + Vector3.down * 1.05f, (Time.time - started) / 3f);
            yield return Timing.WaitForOneFrame;
        }
        if (Valid(fall) && fall.Player.IsAlive) fall.Player.EnableEffect(EffectType.PocketCorroding);
        Finish(fall);
    }
    private static bool Valid(Fall fall) => fall.Player.IsSafePlayer() && fall.Player.GetNetId() == fall.Id && fall.Player.LifeIdentifier == fall.Life;
    private void Finish(Fall fall)
    {
        if (!falls.TryGetValue(fall.Id, out var current) || current != fall) return;
        falls.Remove(fall.Id);
        if (fall.Player?.ReferenceHub != null && fall.Player.GetNetId() == fall.Id && fall.Player.LifeIdentifier == fall.Life)
            fall.Player.IsGodModeEnabled = fall.GodMode;
    }
    private void Cleanup() { foreach (var fall in new List<Fall>(falls.Values)) Finish(fall); }
    private void OnLeft(LeftEventArgs ev) { if (ev.Player != null && falls.TryGetValue(ev.Player.GetNetId(), out var fall)) Finish(fall); }
    private void OnChangingRole(ChangingRoleEventArgs ev) { if (ev.Player != null && falls.TryGetValue(ev.Player.GetNetId(), out var fall)) Finish(fall); }
}
