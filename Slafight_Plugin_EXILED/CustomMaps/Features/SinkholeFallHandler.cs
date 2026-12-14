using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Hazards;
using Exiled.Events.EventArgs.Player;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features;

/// <summary>
/// 陥没穴 (<see cref="HazardType.Sinkhole"/>) に触れた人間を Pocket Dimension へ引き込みます。
/// </summary>
/// <remarks>
/// 穴は数秒で消えるので、毎フレームではなく短い間隔で位置だけ拾い直します。
/// 引き込み中は無敵にして、穴へ吸い込まれる演出が終わってから
/// <see cref="PocketPull"/> で転送するため、途中の転落ダメージで死ぬことはありません。
/// </remarks>
public sealed class SinkholeFallHandler : EventHandlerBase
{
    /// <summary>穴の位置を拾い直す間隔。ブースト移動でも取りこぼさない程度に短くします。</summary>
    private const float ScanInterval = 0.1f;

    /// <summary>穴の中心からこの距離に入ったら引き込み開始。</summary>
    private const float TriggerRadius = 1.6f;

    private const float PullDuration = 3f;

    private const string PullHint = "<color=#9A6BFF>陥没穴に引きずり込まれた。</color>";

    /// <summary>吸い込まれる先。穴の中心から少し沈めた位置。</summary>
    private static readonly Vector3 PullOffset = Vector3.down * 1.05f;

    private sealed class Pull
    {
        public uint NetId;
        public int LifeId;
        public Vector3 Start;
        public bool GodMode;
        public bool Finished;
    }

    private readonly Dictionary<uint, Pull> pulls = [];
    private readonly List<Vector3> holes = [];
    private readonly List<Pull> scratch = [];

    public override void RegisterEvents()
    {
        ServerHandlers.RoundStarted += OnRoundStarted;
        ServerHandlers.RestartingRound += OnRestartingRound;
        PlayerHandlers.Left += OnLeft;
        PlayerHandlers.ChangingRole += OnChangingRole;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RoundStarted -= OnRoundStarted;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        PlayerHandlers.Left -= OnLeft;
        PlayerHandlers.ChangingRole -= OnChangingRole;
        Cleanup();
        base.UnregisterEvents();
    }

    private void OnRoundStarted()
    {
        Cleanup();
        RoundScope.Current.RunLoop(ScanInterval, Scan);
    }

    private void OnRestartingRound() => Cleanup();

    private void Scan()
    {
        if (Round.IsLobby || Round.IsEnded)
            return;

        holes.Clear();

        foreach (Hazard hazard in Hazard.List)
        {
            if (hazard.Type == HazardType.Sinkhole)
                holes.Add(hazard.Position);
        }

        if (holes.Count == 0)
            return;

        float radiusSqr = TriggerRadius * TriggerRadius;

        foreach (Player player in Player.List)
        {
            if (!IsEligible(player))
                continue;

            uint netId = player.GetNetId();

            if (netId == 0 || pulls.ContainsKey(netId))
                continue;

            foreach (Vector3 hole in holes)
            {
                if ((player.Position - hole).sqrMagnitude > radiusSqr)
                    continue;

                Begin(player, netId, hole);
                break;
            }
        }
    }

    /// <summary>穴に飲み込まれてよい相手か。SCP 陣営と Fifthist は対象外です。</summary>
    private static bool IsEligible(Player player)
    {
        if (!player.IsSafePlayer() || !player.IsAlive || player.IsNPC)
            return false;

        if (player.IsGodModeEnabled || player.IsNoclipEnabled)
            return false;

        if (player.Zone is ZoneType.Pocket || player.IsEffectActive<PocketCorroding>())
            return false;

        if (player.IsInTeam<ScpTeam>() || player.IsInTeam<FifthistTeam>())
            return false;

        // 演出で毎フレーム位置を上書きするので、FPC でない役職は素直に対象外にする。
        return player.TryGetFpcMovement(out _, out _);
    }

    private void Begin(Player player, uint netId, Vector3 hole)
    {
        Pull pull = new()
        {
            NetId = netId,
            LifeId = player.LifeIdentifier,
            Start = player.Position,
            GodMode = player.IsGodModeEnabled,
        };

        pulls[netId] = pull;

        // 吸い込まれている間は落下ダメージも当たり判定も要らない。
        player.IsGodModeEnabled = true;

        RoundScope.Current.Track(Timing.RunCoroutine(Animate(pull, hole + PullOffset)));
    }

    private IEnumerator<float> Animate(Pull pull, Vector3 end)
    {
        float started = Time.time;

        while (Time.time - started < PullDuration)
        {
            if (!TryGetTarget(pull, out Player player) || !player.IsAlive)
            {
                Finish(pull);
                yield break;
            }

            player.Position = Vector3.Lerp(pull.Start, end, Mathf.Clamp01((Time.time - started) / PullDuration));

            yield return Timing.WaitForOneFrame;
        }

        if (TryGetTarget(pull, out Player target) && target.IsAlive)
        {
            // 吸い込み用の無敵を戻してから転送する。以降の無敵は PocketPull 側が一瞬だけ持つ。
            Finish(pull);
            PocketPull.Send(target, PullHint);

            yield break;
        }

        Finish(pull);
    }

    /// <summary>引き込みを始めたときと同じプレイヤー・同じライフか。</summary>
    private static bool TryGetTarget(Pull pull, out Player player)
    {
        player = Player.Get(pull.NetId);

        return player?.ReferenceHub != null &&
               !player.IsNPC &&
               player.HasInitializedRole() &&
               player.LifeIdentifier == pull.LifeId;
    }

    private void Finish(Pull pull)
    {
        if (pull.Finished)
            return;

        pull.Finished = true;

        if (pulls.TryGetValue(pull.NetId, out Pull current) && current == pull)
            pulls.Remove(pull.NetId);

        // 役職が変わっていても、同じ接続のままなら自分で付けた無敵だけは必ず戻す。
        Player player = Player.Get(pull.NetId);

        if (player?.ReferenceHub != null)
            player.IsGodModeEnabled = pull.GodMode;
    }

    private void OnLeft(LeftEventArgs ev)
    {
        if (ev.Player != null && pulls.TryGetValue(ev.Player.GetNetId(), out Pull pull))
            Finish(pull);
    }

    private void OnChangingRole(ChangingRoleEventArgs ev)
    {
        if (ev.Player != null && pulls.TryGetValue(ev.Player.GetNetId(), out Pull pull))
            Finish(pull);
    }

    private void Cleanup()
    {
        if (pulls.Count == 0)
            return;

        scratch.Clear();
        scratch.AddRange(pulls.Values);

        foreach (Pull pull in scratch)
            Finish(pull);

        scratch.Clear();
    }
}
