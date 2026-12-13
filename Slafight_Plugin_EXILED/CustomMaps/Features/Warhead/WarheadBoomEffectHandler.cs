using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.Events.EventArgs.Warhead;
using MEC;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Light = Exiled.API.Features.Toys.Light;
using ServerHandlers = Exiled.Events.Handlers.Server;
using WarheadApi = Exiled.API.Features.Warhead;
using WarheadHandlers = Exiled.Events.Handlers.Warhead;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Warhead;

/// <summary>
/// Alpha Warhead の起爆直前ドラマ演出（煙柱・グローバル音声・巨大フラッシュ）および
/// 起爆後演出（生存者への Concussed 255/10s・エレベーターの無電力ロック）を管理します。
/// </summary>
public sealed class WarheadBoomEffectHandler : EventHandlerBase
{
    private const string AlphaDramaSpeakerName = "AlphaWarheadDrama";
    private const float DramaLeadSeconds = 10f;
    private const float FlashLeadSeconds = 0.3f;
    private const float FlashExpandDuration = 0.35f;
    private const float FlashFadeDuration = 5.55f;
    private const float FlashMaxIntensity = 20_000_000f;
    private const float FlashMaxRange = 120f;
    private const float FlashTickInterval = 0.04f; // 25 Hz (<= 30 Hz)
    private const float SmokeSpawnInterval = 0.15f;
    private const float SmokeSpawnJitter = 0.03f;
    private const float SmokeRadiusXZ = 5.5f;
    private const int SmokeMaxActive = 24;

    private static readonly Vector3 HczNukeShaftLocal = new(30f, -80f, 0f);
    private static readonly Color AlphaFlashColor = new(1f, 217f / 255f, 128f / 255f, 1f); // #FFD980

    private readonly List<CoroutineHandle> _extraHandles = [];
    private readonly List<Light> _activeLights = [];

    private CoroutineHandle _countdownHandle;
    private CoroutineHandle _postDetonationHandle;
    private bool _postDetonationEffectsApplied;
    private bool _roundHooked;

    /// <summary>現在有効なインスタンス（運営プレビューコマンド参照用）。</summary>
    internal static WarheadBoomEffectHandler? Instance { get; private set; }

    /// <summary>Alpha Warhead の起爆直前ドラマ演出（残り 10 秒〜起爆）が作動中かどうか。</summary>
    public static bool IsBooming { get; private set; }

    public override void RegisterEvents()
    {
        WarheadHandlers.Starting += OnStarting;
        WarheadHandlers.Stopping += OnStopping;
        WarheadHandlers.Detonating += OnDetonating;
        WarheadHandlers.Detonated += OnDetonated;
        ServerHandlers.RestartingRound += OnRestartingRound;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        WarheadHandlers.Starting -= OnStarting;
        WarheadHandlers.Stopping -= OnStopping;
        WarheadHandlers.Detonating -= OnDetonating;
        WarheadHandlers.Detonated -= OnDetonated;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        base.UnregisterEvents();
    }

    protected override void OnEnabled()
    {
        Instance = this;
        base.OnEnabled();
    }

    protected override void OnDisposed()
    {
        if (ReferenceEquals(Instance, this))
            Instance = null;

        CleanupAllEffects(destroyActiveSmoke: true);
        base.OnDisposed();
    }

    /// <summary>
    /// 運営デバッグ用：Alpha Warhead 起爆直前ドラマを単独プレビューします（実際の起爆・殺害は行いません）。
    /// </summary>
    internal bool TryAdminPreviewDrama(float durationSeconds, out string response)
    {
        if (Round.IsLobby)
        {
            response = "ロビー中はこのプレビューを実行できません。";
            return false;
        }

        float clamped = Mathf.Clamp(durationSeconds, 2f, 15f);
        CleanupAllEffects(destroyActiveSmoke: true);
        EnsureRoundCleanupHook();
        StartNearDetonationDrama(clamped);

        response = $"Alpha Warhead 起爆直前ドラマの単独プレビューを開始しました（{clamped:0.#} 秒後にフラッシュ、実起爆なし）。";
        return true;
    }

    /// <summary>
    /// 運営デバッグ用：実際の Alpha Warhead を短縮カウントダウンで開始し、ドラマ〜起爆後処理まで一気通貫で確認します。
    /// </summary>
    internal bool TryAdminPreviewLive(float countdownSeconds, out string response)
    {
        if (!Round.IsStarted || Round.IsEnded)
        {
            response = "ラウンド進行中ではないため Alpha Warhead を開始できません。";
            return false;
        }

        if (WarheadApi.IsDetonated)
        {
            response = "Alpha Warhead はこのラウンドで既に起爆済みです。";
            return false;
        }

        float clamped = Mathf.Clamp(countdownSeconds, 11f, 30f);
        WarheadApi.IsLocked = false;
        if (!WarheadApi.IsInProgress)
            WarheadApi.Start();

        WarheadApi.DetonationTimer = clamped;
        response = $"Alpha Warhead を残り {clamped:0.#} 秒で開始しました（残り 10 秒でドラマ演出が自動発火します）。";
        return true;
    }

    /// <summary>進行中の Alpha Warhead 演出を即時停止・清掃します。</summary>
    internal void StopPreviewOrActiveEffects() => CleanupAllEffects(destroyActiveSmoke: true);

    private void OnStarting(StartingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        _postDetonationEffectsApplied = false;
        CleanupAllEffects(destroyActiveSmoke: true);
        EnsureRoundCleanupHook();

        _countdownHandle = Timing.RunCoroutine(WatchCountdownCoroutine());
    }

    private void OnStopping(StoppingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        CleanupAllEffects(destroyActiveSmoke: true);
    }

    private void OnDetonating(DetonatingEventArgs ev)
    {
        if (!ev.IsAllowed)
            return;

        _postDetonationEffectsApplied = false;
        if (_postDetonationHandle.IsRunning)
            Timing.KillCoroutines(_postDetonationHandle);

        _postDetonationHandle = Timing.RunCoroutine(PostDetonationFallbackCoroutine());
    }

    private void OnDetonated() => ApplyPostDetonationEffects("WarheadHandlers.Detonated");

    private void OnRestartingRound()
    {
        _roundHooked = false;
        CleanupAllEffects(destroyActiveSmoke: false);
    }

    private void EnsureRoundCleanupHook()
    {
        if (_roundHooked)
            return;

        _roundHooked = true;
        RoundScope.Current.OnEnd(() =>
        {
            _roundHooked = false;
            CleanupAllEffects(destroyActiveSmoke: false);
        });
    }

    private IEnumerator<float> WatchCountdownCoroutine()
    {
        yield return Timing.WaitForSeconds(0.1f);

        if (!WarheadApi.IsInProgress || Round.IsLobby)
            yield break;

        float startTimer = WarheadApi.DetonationTimer;
        float startRealTime = Time.realtimeSinceStartup;

        while (WarheadApi.IsInProgress && !Round.IsLobby)
        {
            float elapsed = Time.realtimeSinceStartup - startRealTime;
            float estimatedRemaining = startTimer - elapsed;
            float liveTimer = WarheadApi.DetonationTimer;

            // 管理者コマンド等で残り時間が大きく短縮・変更された場合は基準を再同期する。
            if (liveTimer > 0f && Mathf.Abs(liveTimer - estimatedRemaining) > 1.5f)
            {
                startTimer = liveTimer;
                startRealTime = Time.realtimeSinceStartup;
                estimatedRemaining = liveTimer;
            }

            if (estimatedRemaining <= DramaLeadSeconds)
            {
                StartNearDetonationDrama(Mathf.Max(0.5f, estimatedRemaining));
                yield break;
            }

            yield return Timing.WaitForSeconds(0.1f);
        }
    }

    private void StartNearDetonationDrama(float remainingSeconds)
    {
        IsBooming = true;

        Vector3 effectPos = WarheadBoomEffectUtil.ResolveRoomLocalWorldPosition(RoomType.HczNuke, HczNukeShaftLocal);

        WarheadBoomEffectUtil.CreateAndStartEffect(
            position: effectPos,
            duration: remainingSeconds,
            spawnInterval: SmokeSpawnInterval,
            spawnIntervalRandomRange: SmokeSpawnJitter,
            group: WarheadBoomEffectUtil.AlphaGroup,
            spawnRadiusXZ: SmokeRadiusXZ,
            omegaBlueTheme: false,
            maxActiveInGroup: SmokeMaxActive);

        SpeakerApi.TryDestroy(AlphaDramaSpeakerName);
        SpeakerApi.Play(
            AudioPaths.Sequences.AlphaWarheadDrama,
            AlphaDramaSpeakerName,
            Vector3.zero,
            destroyOnEnd: true,
            isSpatial: false,
            maxDistance: 99999f,
            minDistance: 0.1f);

        float flashDelay = Mathf.Max(0f, remainingSeconds - FlashLeadSeconds);
        _extraHandles.Add(Timing.RunCoroutine(FlashAfterDelayCoroutine(effectPos, flashDelay)));
    }

    private IEnumerator<float> FlashAfterDelayCoroutine(Vector3 position, float delay)
    {
        if (delay > 0f)
            yield return Timing.WaitForSeconds(delay);

        if (Round.IsLobby)
            yield break;

        _extraHandles.Add(Timing.RunCoroutine(WarheadBoomEffectUtil.RunFlashLightCoroutine(
            position: position,
            expandStartColor: AlphaFlashColor,
            peakColor: AlphaFlashColor,
            fadeEndColor: AlphaFlashColor,
            expandDuration: FlashExpandDuration,
            fadeDuration: FlashFadeDuration,
            maxIntensity: FlashMaxIntensity,
            maxRange: FlashMaxRange,
            trackedLights: _activeLights,
            tickInterval: FlashTickInterval)));
    }

    private IEnumerator<float> PostDetonationFallbackCoroutine()
    {
        yield return Timing.WaitForOneFrame;

        float deadline = Time.realtimeSinceStartup + 2f;
        while (!Round.IsLobby && Time.realtimeSinceStartup <= deadline)
        {
            if (WarheadApi.IsDetonated || AlphaWarheadController.Singleton?.AlreadyDetonated == true)
            {
                ApplyPostDetonationEffects("WarheadHandlers.Detonating fallback");
                yield break;
            }

            yield return Timing.WaitForSeconds(0.05f);
        }
    }

    private void ApplyPostDetonationEffects(string source)
    {
        if (_postDetonationEffectsApplied)
            return;

        _postDetonationEffectsApplied = true;
        Log.Debug($"[WarheadBoomEffectHandler] Applying post-detonation effects from {source}.");

        // 新規煙スポーンのみ停止し、フラッシュライトの 5.55 秒フェードアウト余韻は最後まで出し切る。
        WarheadBoomEffectUtil.StopSpawners(WarheadBoomEffectUtil.AlphaGroup);
        IsBooming = false;

        if (Round.IsLobby)
            return;

        // 施設内の殺害はバニラ Alpha Warhead に任せ、生存者への衝撃波 Concussed とエレベーター施錠のみ行う。
        foreach (Player player in new List<Player>(Player.List))
        {
            if (player == null || !player.IsSafePlayer() || !player.IsAlive)
                continue;

            try
            {
                if (!player.EnableEffect(EffectType.Concussed, 255, 10f))
                    Log.Debug($"[WarheadBoomEffectHandler] Concussed was not accepted for {player.Nickname}.");
            }
            catch (Exception ex)
            {
                Log.Warn($"[WarheadBoomEffectHandler] Failed to apply Concussed to {player.Nickname}: {ex}");
            }
        }

        foreach (Door door in new List<Door>(Door.List))
        {
            if (door == null || !door.IsElevator)
                continue;

            try
            {
                door.Lock(DoorLockType.NoPower);
            }
            catch (Exception ex)
            {
                Log.Warn($"[WarheadBoomEffectHandler] Failed to lock elevator door {door.Name}: {ex}");
            }
        }
    }

    private void CleanupAllEffects(bool destroyActiveSmoke)
    {
        if (_countdownHandle.IsRunning)
            Timing.KillCoroutines(_countdownHandle);
        if (_postDetonationHandle.IsRunning)
            Timing.KillCoroutines(_postDetonationHandle);

        _countdownHandle = default;
        _postDetonationHandle = default;

        foreach (CoroutineHandle handle in _extraHandles)
        {
            if (handle.IsRunning)
                Timing.KillCoroutines(handle);
        }

        _extraHandles.Clear();

        foreach (Light light in _activeLights.ToArray())
            WarheadBoomEffectUtil.DestroyLightSafe(light);

        _activeLights.Clear();

        SpeakerApi.TryDestroy(AlphaDramaSpeakerName);
        WarheadBoomEffectUtil.StopGroup(WarheadBoomEffectUtil.AlphaGroup, destroyActiveSmoke);
        IsBooming = false;
        _postDetonationEffectsApplied = false;
    }
}
