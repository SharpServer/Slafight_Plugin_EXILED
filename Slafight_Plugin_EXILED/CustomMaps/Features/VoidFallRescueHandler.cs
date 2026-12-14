using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using MEC;
using PlayerRoles.FirstPersonControl;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features;

/// <summary>
/// マップの外へ落ちて二度と戻れなくなったプレイヤーを Pocket Dimension へ救出します。
/// </summary>
/// <remarks>
/// <para>
/// 判定は Y 座標のしきい値ではありません。着地できない自由落下が一定時間続き、かつ
/// 周囲と足元に何も無い (= 本当に虚空に居る) ことを毎周期確かめてから発動します。
/// </para>
/// <para>
/// 通常の落下や縦穴・リフトは「足元に床がある」「壁が近い」「部屋の中に居る」のいずれかに
/// 当たるので救出されません。逆にマップ外へ抜けた場合は部屋判定が外れ、床も無いため
/// 短時間で条件を満たします。
/// </para>
/// </remarks>
public sealed class VoidFallRescueHandler : EventHandlerBase
{
    /// <summary>判定周期。落下速度を測るので短くしすぎても精度は上がりません。</summary>
    private const float ScanInterval = 0.2f;

    /// <summary>連続で落下し続けた時間の下限。終端速度なら 100m 以上落ちたことになります。</summary>
    private const float RequiredFallSeconds = 2.5f;

    /// <summary>自由落下が乗っているとみなす下向き速度 (m/s)。重力 -19.6 なら約 0.7 秒で到達します。</summary>
    private const float RequiredDownSpeed = 14f;

    /// <summary>周囲に何も無い状態が続いた時間の下限。</summary>
    private const float RequiredClearSeconds = 1.5f;

    /// <summary>周囲の障害物を探す半径。通路や縦穴の中なら壁や床の縁がここに入ります。</summary>
    private const float ClearanceRadius = 3f;

    /// <summary>これより下に床が無ければ着地できない (= 虚空) と判断します。</summary>
    private const float GroundProbeDistance = 400f;

    /// <summary>1 周期の位置差分として受け付ける最大値。テレポートを落下と誤認しないため。</summary>
    private const float MaxPlausibleDropPerScan = 40f;

    private const string RescueHint =
        "<color=#9A6BFF>虚空に落ちた… Pocket Dimension へ引きずり込まれる。</color>";

    /// <summary>床・壁として扱う静的コライダーのレイヤー。</summary>
    private static readonly int SolidWorldMask = (int)(
        LayerMasks.Default |
        LayerMasks.InvisibleCollider |
        LayerMasks.Fence |
        LayerMasks.OnlyWorldCollision |
        LayerMasks.Door |
        LayerMasks.Glass);

    private static readonly Collider[] ClearanceBuffer = new Collider[4];

    private sealed class FallState
    {
        public Vector3 LastPosition;
        public float FallSeconds;
        public float ClearSeconds;
        public float LastScanTime;
        public bool Seen;
    }

    private readonly Dictionary<uint, FallState> states = [];
    private readonly List<uint> scratch = [];

    public override void RegisterEvents()
    {
        ServerHandlers.RoundStarted += OnRoundStarted;
        ServerHandlers.RestartingRound += OnRestartingRound;
        PlayerHandlers.ChangingRole += OnChangingRole;
        PlayerHandlers.Left += OnLeft;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RoundStarted -= OnRoundStarted;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        PlayerHandlers.ChangingRole -= OnChangingRole;
        PlayerHandlers.Left -= OnLeft;
        Clear();
        base.UnregisterEvents();
    }

    private void OnRoundStarted()
    {
        Clear();
        RoundScope.Current.RunLoop(ScanInterval, Scan);
    }

    private void OnRestartingRound() => Clear();

    private void Scan()
    {
        if (Round.IsLobby || Round.IsEnded)
            return;

        float now = Time.time;

        foreach (FallState state in states.Values)
            state.Seen = false;

        foreach (Player player in Player.List)
        {
            if (player?.ReferenceHub is null || !player.IsAlive)
                continue;

            uint netId = player.GetNetId();

            if (netId == 0)
                continue;

            if (!CanDrift(player, out float downSpeed))
            {
                // 地面・壁・部屋に触れている間はカウンタを戻す。
                if (states.TryGetValue(netId, out FallState resting))
                {
                    resting.FallSeconds = 0f;
                    resting.ClearSeconds = 0f;
                    resting.LastPosition = player.Position;
                    resting.LastScanTime = now;
                }

                continue;
            }

            Tick(player, netId, downSpeed, now);
        }

        Prune();
    }

    /// <summary>
    /// 落下判定に値する状態か。ここでは速度だけを見て、床や壁の判定は <see cref="Tick"/> に任せます。
    /// </summary>
    private static bool CanDrift(Player player, out float downSpeed)
    {
        downSpeed = 0f;

        if (!player.IsSafePlayer() || player.IsNPC || player.IsDead)
            return false;

        // 無敵・noclip は演出や管理作業中のことが多いので触らない。
        if (player.IsGodModeEnabled || player.IsNoclipEnabled)
            return false;

        if (player.Zone is ZoneType.Pocket || player.IsEffectActive<PocketCorroding>())
            return false;

        if (!player.TryGetFpcMovement(out FirstPersonMovementModule module, out FpcMotor motor))
            return false;

        if (module.IsGrounded || module.Noclip.IsActive)
            return false;

        downSpeed = Mathf.Max(0f, -motor.Velocity.y);

        return true;
    }

    private void Tick(Player player, uint netId, float motorDownSpeed, float now)
    {
        Vector3 position = player.Position;

        if (!states.TryGetValue(netId, out FallState state))
        {
            state = new FallState();
            states[netId] = state;
            state.LastPosition = position;
            state.LastScanTime = now;
            state.Seen = true;

            return;
        }

        state.Seen = true;

        float dt = Mathf.Clamp(now - state.LastScanTime, 0.01f, 1f);
        float drop = state.LastPosition.y - position.y;

        state.LastPosition = position;
        state.LastScanTime = now;

        // 位置差分とモーター速度の大きい方を採用し、瞬間的なテレポートは落下とみなさない。
        float measuredSpeed = drop > MaxPlausibleDropPerScan ? 0f : Mathf.Max(0f, drop / dt);
        float downSpeed = Mathf.Max(measuredSpeed, Mathf.Min(motorDownSpeed, MaxPlausibleDropPerScan));

        // 部屋の中に居る / 上向きに動いた / 速度が乗っていない、のいずれかなら落下カウンタは無効。
        if (downSpeed < RequiredDownSpeed || player.CurrentRoom != null)
        {
            state.FallSeconds = 0f;
            state.ClearSeconds = 0f;

            return;
        }

        state.FallSeconds += dt;

        bool clear = !HasGroundBelow(position) && !HasNearbyGeometry(position);
        state.ClearSeconds = clear ? state.ClearSeconds + dt : 0f;

        if (state.FallSeconds < RequiredFallSeconds || state.ClearSeconds < RequiredClearSeconds)
            return;

        Rescue(player, state);
    }

    private static void Rescue(Player player, FallState state)
    {
        state.FallSeconds = 0f;
        state.ClearSeconds = 0f;

        Log.Debug($"[VoidFall] {player.Nickname} を虚空から Pocket Dimension へ救出します。");

        PocketPull.Send(player, RescueHint);
    }

    /// <summary>足元に着地できるものが無いか。</summary>
    private static bool HasGroundBelow(Vector3 position)
        => Physics.Raycast(
            position + Vector3.up * 0.5f,
            Vector3.down,
            GroundProbeDistance,
            SolidWorldMask,
            QueryTriggerInteraction.Ignore);

    /// <summary>周囲に壁や床の縁が無いか。</summary>
    private static bool HasNearbyGeometry(Vector3 position)
        => Physics.OverlapSphereNonAlloc(
            position,
            ClearanceRadius,
            ClearanceBuffer,
            SolidWorldMask,
            QueryTriggerInteraction.Ignore) > 0;

    private void Prune()
    {
        if (states.Count == 0)
            return;

        scratch.Clear();

        foreach (KeyValuePair<uint, FallState> entry in states)
        {
            if (!entry.Value.Seen)
                scratch.Add(entry.Key);
        }

        foreach (uint netId in scratch)
            states.Remove(netId);

        scratch.Clear();
    }

    private void Forget(uint netId) => states.Remove(netId);

    private void OnLeft(LeftEventArgs ev)
    {
        if (ev.Player != null)
            Forget(ev.Player.GetNetId());
    }

    private void OnChangingRole(ChangingRoleEventArgs ev)
    {
        if (ev.Player != null)
            Forget(ev.Player.GetNetId());
    }

    private void Clear()
    {
        states.Clear();
        scratch.Clear();
    }
}
