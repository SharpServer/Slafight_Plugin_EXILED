using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Sequences;
using UnityEngine;
using Light = Exiled.API.Features.Toys.Light;
using Primitive = Exiled.API.Features.Toys.Primitive;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Warhead;

/// <summary>
/// OMEGA WARHEAD 起爆カウントダウン終盤（T-30s / T-15s / T-10s / T-0.3s / T=0）の
/// 施設全体演出・サイロ光柱・青色煙柱・青白フラッシュ・地上衝撃波リングをネットワーク軽量に統括します。
/// </summary>
internal static class OmegaWarheadFxController
{
    private const string SiloIgniteSpeakerName = "OmegaSiloColumnIgnite";
    private const string GlobalSwellSpeakerName = "OmegaGlobalSwell";
    private const string GlobalDramaSpeakerName = "OmegaAlphaDrama";

    private const float StrobeLeadSeconds = 30f;
    private const float ColumnLeadSeconds = 15f;
    private const float SmokeLeadSeconds = 10f;
    private const float FlashLeadSeconds = 0.3f;

    private const float StrobeTickInterval = 0.15f;     // ~6.7 Hz (<= 30 Hz)
    private const float ColumnTickInterval = 0.066f;    // ~15 Hz (<= 30 Hz)
    private const float FlashTickInterval = 0.04f;      // 25 Hz (<= 30 Hz)
    private const float ShockwaveTickInterval = 0.04f;  // 25 Hz (<= 30 Hz)

    private const float FlashExpandDuration = 0.35f;
    private const float FlashFadeDuration = 5.55f;
    private const float FlashMaxIntensity = 20_000_000f;
    private const float FlashMaxRange = 140f;

    private const float ShockwaveDuration = 2.0f;
    private const int ShockwaveSegments = 12;
    private const int MaxSiloColumns = 1;
    private const int OmegaSmokeMaxActive = 20;

    private static readonly Vector3 HczNukeShaftLocal = new(30f, -80f, 0f);
    private static readonly Color OmegaBlue = new(30f / 255f, 91f / 255f, 1f, 1f);         // #1E5BFF
    private static readonly Color OmegaWhiteBlue = new(230f / 255f, 240f / 255f, 1f, 1f);  // #E6F0FF
    private static readonly Color StrobeDarkBlue = new(0.03f, 0.09f, 0.28f, 1f);
    private static readonly Color StrobeBrightBlue = new(0.18f, 0.50f, 1.35f, 1f);

    private static readonly List<CoroutineHandle> ActiveCoroutines = [];
    private static readonly List<Primitive> ColumnPrimitives = [];
    private static readonly List<Light> ColumnLights = [];
    private static readonly List<Light> FlashLights = [];
    private static readonly List<Primitive> ShockwavePrimitives = [];

    private static int _activeSessionId;
    private static bool _roundHooked;
    private static bool _strobeStarted;
    private static bool _columnStarted;
    private static bool _smokeStarted;
    private static bool _flashStarted;
    private static bool _detonationNotified;

    /// <summary>OMEGA WARHEAD の終盤演出タイムラインを開始します。</summary>
    public static void Start(OmegaWarheadSequence sequence, SequenceRun run)
    {
        StopImmediate(destroyActiveSmoke: true);
        EnsureRoundCleanupHook();

        int sessionId = ++_activeSessionId;
        _strobeStarted = false;
        _columnStarted = false;
        _smokeStarted = false;
        _flashStarted = false;
        _detonationNotified = false;

        Track(Timing.RunCoroutine(TimelineCoroutine(sequence, run, sessionId)));
    }

    /// <summary>起爆確定時（T=0）に呼び出されます。未発火ならフラッシュ＆衝撃波を発火し、新規煙スポーンを止めます。</summary>
    public static void OnDetonation()
    {
        if (_detonationNotified || _activeSessionId == 0)
            return;

        _detonationNotified = true;
        int sessionId = _activeSessionId;

        if (!_flashStarted)
            TriggerClimaxFlashAndShockwave(sessionId);

        WarheadBoomEffectUtil.StopSpawners(WarheadBoomEffectUtil.OmegaGroup);
        OmegaSiloController.Instance?.SetFastBeaconMode(false);

        if (ColumnPrimitives.Count > 0 || ColumnLights.Count > 0)
            Track(Timing.RunCoroutine(FadeOutColumnCoroutine(sessionId, 1.2f)));
    }

    /// <summary>すべての OMEGA 演出を即時停止・破棄します（キャンセル・リセット・ラウンド終了時）。</summary>
    public static void StopImmediate(bool destroyActiveSmoke)
    {
        _activeSessionId++;
        _strobeStarted = false;
        _columnStarted = false;
        _smokeStarted = false;
        _flashStarted = false;
        _detonationNotified = false;

        foreach (CoroutineHandle handle in ActiveCoroutines)
        {
            if (handle.IsRunning)
                Timing.KillCoroutines(handle);
        }

        ActiveCoroutines.Clear();

        DestroyColumnObjects();
        DestroyFlashLights();
        DestroyShockwaveObjects();

        SpeakerApi.TryDestroy(SiloIgniteSpeakerName);
        SpeakerApi.TryDestroy(GlobalSwellSpeakerName);
        SpeakerApi.TryDestroy(GlobalDramaSpeakerName);
        WarheadBoomEffectUtil.StopGroup(WarheadBoomEffectUtil.OmegaGroup, destroyActiveSmoke);
        OmegaSiloController.Instance?.SetFastBeaconMode(false);
    }

    private static void EnsureRoundCleanupHook()
    {
        if (_roundHooked)
            return;

        _roundHooked = true;
        RoundScope.Current.OnEnd(() =>
        {
            _roundHooked = false;
            StopImmediate(destroyActiveSmoke: false);
        });
    }

    private static IEnumerator<float> TimelineCoroutine(OmegaWarheadSequence sequence, SequenceRun run, int sessionId)
    {
        while (sessionId == _activeSessionId && run.IsActive && !Round.IsLobby)
        {
            float remaining = sequence.GetRemainingSeconds();

            if (!_strobeStarted && remaining <= StrobeLeadSeconds)
            {
                _strobeStarted = true;
                OmegaSiloController.Instance?.SetFastBeaconMode(true);
                Track(Timing.RunCoroutine(FacilityStrobeCoroutine(sequence, run, sessionId)));
            }

            if (!_columnStarted && remaining <= ColumnLeadSeconds)
            {
                _columnStarted = true;
                StartSiloBeamAndGlow(sequence, run, sessionId);
            }

            if (!_smokeStarted && remaining <= SmokeLeadSeconds)
            {
                _smokeStarted = true;
                StartBlueSmokeAndShake(sequence, run, sessionId, Mathf.Max(1f, remaining));
            }

            if (!_flashStarted && remaining <= FlashLeadSeconds)
            {
                TriggerClimaxFlashAndShockwave(sessionId);
                yield break;
            }

            yield return Timing.WaitForSeconds(0.1f);
        }
    }

    private static IEnumerator<float> FacilityStrobeCoroutine(OmegaWarheadSequence sequence, SequenceRun run, int sessionId)
    {
        float phase = 0f;
        float lastTime = Time.realtimeSinceStartup;

        while (sessionId == _activeSessionId && run.IsActive && !_detonationNotified && !Round.IsLobby)
        {
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Clamp(now - lastTime, 0f, 0.5f);
            lastTime = now;

            float remaining = sequence.GetRemainingSeconds();
            // T-30s では 1.6s 周期、T-10s 以降は 0.7s 周期まで加速する青色ストロボ。
            float urgency = 1f - Mathf.Clamp01((remaining - 10f) / 20f);
            float period = Mathf.Lerp(1.6f, 0.7f, urgency);
            phase += (dt / period) * Mathf.PI * 2f;

            float wave = 0.5f + 0.5f * Mathf.Sin(phase);
            // パルス感を強めるため少し鋭く立ち上げる。
            float pulse = Mathf.Pow(wave, 1.6f);
            Color roomColor = Color.Lerp(StrobeDarkBlue, StrobeBrightBlue, pulse);

            foreach (Room room in Room.List)
            {
                if (room == null || room.Type == RoomType.Pocket)
                    continue;

                room.Color = roomColor;
            }

            yield return Timing.WaitForSeconds(StrobeTickInterval);
        }
    }

    private static void StartSiloBeamAndGlow(OmegaWarheadSequence sequence, SequenceRun run, int sessionId)
    {
        OmegaSiloController? siloController = OmegaSiloController.Instance;
        if (siloController == null)
            return;

        IReadOnlyList<OmegaSiloFxAnchor> anchors = siloController.GetFxAnchors();
        if (anchors.Count == 0)
            return;

        int spawnedCount = 0;
        foreach (OmegaSiloFxAnchor anchor in anchors)
        {
            if (spawnedCount >= MaxSiloColumns)
                break;

            spawnedCount++;
            SpeakerApi.TryDestroy(SiloIgniteSpeakerName);
            SpeakerApi.Play(
                AudioPaths.System.PowerUp,
                SiloIgniteSpeakerName,
                anchor.WarheadNoseWorld,
                destroyOnEnd: true,
                isSpatial: true,
                maxDistance: 65f,
                minDistance: 4f,
                volume: 0.75f);

            Track(Timing.RunCoroutine(AnimateSiloColumnCoroutine(anchor, sequence, run, sessionId)));
        }
    }

    private static IEnumerator<float> AnimateSiloColumnCoroutine(
        OmegaSiloFxAnchor anchor,
        OmegaWarheadSequence sequence,
        SequenceRun run,
        int sessionId)
    {
        Quaternion upRot = anchor.Rotation;

        // サイロ光柱：3 層シリンダー + ハッチ口リング + 弾頭発光シェル 2 個 = 計 6 プリミティブ（すべて当たり判定なし）
        Primitive coreBeam = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            anchor.ShaftBaseWorld,
            upRot,
            new Vector3(0.85f, 1f, 0.85f),
            new Color(0.80f, 0.93f, 1f, 0.90f));
        Primitive midBeam = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            anchor.ShaftBaseWorld,
            upRot,
            new Vector3(1.65f, 1f, 1.65f),
            new Color(0.12f, 0.36f, 1f, 0.52f));
        Primitive outerBeam = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            anchor.ShaftBaseWorld,
            upRot,
            new Vector3(2.65f, 1f, 2.65f),
            new Color(0.05f, 0.22f, 0.85f, 0.24f));
        Primitive collarRing = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            anchor.HatchMouthWorld,
            upRot,
            new Vector3(3.6f, 0.18f, 3.6f),
            new Color(0.30f, 0.64f, 1f, 0.42f));

        // 弾頭本体（Landmark: y=-15.88..+0.96）を包む発光シェル 2 個
        Vector3 bodyCenter = anchor.ShaftBaseWorld + anchor.UpDirection * 5.8f;
        Primitive warheadGlowBody = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            bodyCenter,
            upRot,
            new Vector3(2.85f, 6.2f, 2.85f),
            new Color(0.12f, 0.38f, 1f, 0.34f));
        Primitive warheadGlowNose = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Sphere,
            anchor.WarheadNoseWorld,
            upRot,
            new Vector3(2.9f, 2.9f, 2.9f),
            new Color(0.38f, 0.72f, 1f, 0.44f));

        ColumnPrimitives.Add(coreBeam);
        ColumnPrimitives.Add(midBeam);
        ColumnPrimitives.Add(outerBeam);
        ColumnPrimitives.Add(collarRing);
        ColumnPrimitives.Add(warheadGlowBody);
        ColumnPrimitives.Add(warheadGlowNose);

        // サイロ縦方向に 4 つのポイントライト（影なし）
        Light[] lights =
        [
            SpawnColumnLight(anchor.WarheadNoseWorld, 24f),
            SpawnColumnLight(anchor.ShaftBaseWorld + anchor.UpDirection * 18f, 30f),
            SpawnColumnLight(anchor.HatchMouthWorld + anchor.UpDirection * 6f, 36f),
            SpawnColumnLight(anchor.HatchMouthWorld + anchor.UpDirection * 18f, 44f),
        ];

        float startedAt = Time.realtimeSinceStartup;
        const float riseDuration = 6f;

        while (sessionId == _activeSessionId && run.IsActive && !_detonationNotified && !Round.IsLobby)
        {
            float elapsed = Time.realtimeSinceStartup - startedAt;
            float riseT = Mathf.Clamp01(elapsed / riseDuration);
            float easedRise = 1f - (1f - riseT) * (1f - riseT);

            float remaining = sequence.GetRemainingSeconds();
            float climax = 1f - Mathf.Clamp01(remaining / ColumnLeadSeconds);
            float pulse = 0.5f + 0.5f * Mathf.Sin(elapsed * Mathf.Lerp(5f, 14f, climax));

            // Unity の Cylinder は高さ 2*scale.y なので、scale.y = halfHeight
            float coreHalfH = Mathf.Lerp(1.5f, 22f, easedRise);
            float midHalfH = Mathf.Lerp(1.5f, 23f, easedRise);
            float outerHalfH = Mathf.Lerp(1.5f, 21f, easedRise);

            if (coreBeam.Base != null)
            {
                float r = Mathf.Lerp(0.75f, 1.15f, climax) + pulse * 0.14f;
                coreBeam.Position = anchor.ShaftBaseWorld + anchor.UpDirection * coreHalfH;
                coreBeam.Scale = new Vector3(r, coreHalfH, r);
                coreBeam.Color = Color.Lerp(new Color(0.55f, 0.82f, 1f, 0.88f), new Color(0.92f, 0.97f, 1f, 0.96f), climax * 0.7f + pulse * 0.3f);
            }

            if (midBeam.Base != null)
            {
                float r = Mathf.Lerp(1.55f, 2.25f, climax) + pulse * 0.22f;
                midBeam.Position = anchor.ShaftBaseWorld + anchor.UpDirection * midHalfH;
                midBeam.Scale = new Vector3(r, midHalfH, r);
                midBeam.Color = new Color(0.12f, 0.42f + climax * 0.25f, 1f, 0.46f + pulse * 0.14f);
            }

            if (outerBeam.Base != null)
            {
                float r = Mathf.Lerp(2.5f, 3.6f, climax) + pulse * 0.35f;
                outerBeam.Position = anchor.ShaftBaseWorld + anchor.UpDirection * outerHalfH;
                outerBeam.Scale = new Vector3(r, outerHalfH, r);
                outerBeam.Color = new Color(0.06f, 0.26f + climax * 0.2f, 0.98f, 0.20f + pulse * 0.10f);
            }

            if (collarRing.Base != null)
            {
                float ringR = Mathf.Lerp(3.5f, 4.9f, easedRise) + pulse * 0.45f;
                collarRing.Scale = new Vector3(ringR, 0.20f + pulse * 0.12f, ringR);
                collarRing.Color = Color.Lerp(new Color(0.18f, 0.52f, 1f, 0.38f), new Color(0.75f, 0.92f, 1f, 0.65f), pulse * 0.6f + climax * 0.4f);
            }

            if (warheadGlowBody.Base != null)
            {
                float glowR = 2.82f + pulse * 0.16f + climax * 0.18f;
                warheadGlowBody.Scale = new Vector3(glowR, 6.2f, glowR);
                warheadGlowBody.Color = Color.Lerp(new Color(0.12f, 0.36f, 1f, 0.30f), new Color(0.68f, 0.88f, 1f, 0.68f), climax * 0.65f + pulse * 0.35f);
            }

            if (warheadGlowNose.Base != null)
            {
                float noseR = 2.85f + pulse * 0.25f + climax * 0.35f;
                warheadGlowNose.Scale = new Vector3(noseR, noseR, noseR);
                warheadGlowNose.Color = Color.Lerp(new Color(0.28f, 0.62f, 1f, 0.40f), new Color(0.88f, 0.96f, 1f, 0.80f), climax * 0.6f + pulse * 0.4f);
            }

            Color lightColor = Color.Lerp(OmegaBlue, OmegaWhiteBlue, climax * 0.55f + pulse * 0.25f);
            float baseIntensity = Mathf.Lerp(4f, 34f, easedRise * 0.5f + climax * 0.5f) * (0.85f + pulse * 0.30f);
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light.Base == null)
                    continue;

                float heightGate = Mathf.Clamp01(easedRise * 1.4f - i * 0.22f);
                light.Color = lightColor;
                light.Intensity = baseIntensity * heightGate;
            }

            yield return Timing.WaitForSeconds(ColumnTickInterval);
        }
    }

    private static Light SpawnColumnLight(Vector3 position, float range)
    {
        Light light = WarheadBoomEffectUtil.CreateLight(position, OmegaBlue, spawn: false);
        light.LightType = LightType.Point;
        light.Intensity = 0f;
        light.Range = range;
        light.ShadowType = LightShadows.None;
        light.Spawn();
        ColumnLights.Add(light);
        return light;
    }

    private static IEnumerator<float> FadeOutColumnCoroutine(int sessionId, float duration)
    {
        float startedAt = Time.realtimeSinceStartup;
        float[] initialIntensities = new float[ColumnLights.Count];
        for (int i = 0; i < ColumnLights.Count; i++)
            initialIntensities[i] = ColumnLights[i].Base != null ? ColumnLights[i].Intensity : 0f;

        while (sessionId == _activeSessionId && !Round.IsLobby)
        {
            float t = duration > 0f ? Mathf.Clamp01((Time.realtimeSinceStartup - startedAt) / duration) : 1f;
            float inv = 1f - t;

            for (int i = 0; i < ColumnLights.Count; i++)
            {
                if (ColumnLights[i].Base != null)
                    ColumnLights[i].Intensity = initialIntensities[i] * inv;
            }

            foreach (Primitive primitive in ColumnPrimitives)
            {
                if (primitive.Base == null)
                    continue;

                Color c = primitive.Color;
                c.a = Mathf.Min(c.a, inv * 0.6f);
                primitive.Color = c;
            }

            if (t >= 1f)
                break;

            yield return Timing.WaitForSeconds(ColumnTickInterval);
        }

        if (sessionId == _activeSessionId)
            DestroyColumnObjects();
    }

    private static void StartBlueSmokeAndShake(OmegaWarheadSequence sequence, SequenceRun run, int sessionId, float remainingSeconds)
    {
        float smokeDuration = Mathf.Max(0.8f, remainingSeconds - 0.1f);

        // 1) HczNuke シャフトからの青色煙柱
        Vector3 nukePos = WarheadBoomEffectUtil.ResolveRoomLocalWorldPosition(RoomType.HczNuke, HczNukeShaftLocal);
        WarheadBoomEffectUtil.CreateAndStartEffect(
            position: nukePos,
            duration: smokeDuration,
            spawnInterval: 0.24f,
            spawnIntervalRandomRange: 0.04f,
            group: WarheadBoomEffectUtil.OmegaGroup,
            spawnRadiusXZ: 5.0f,
            omegaBlueTheme: true,
            maxActiveInGroup: OmegaSmokeMaxActive,
            maxRiseHeight: 22f);

        // 2) OMEGA サイロシャフトからの青色煙柱（存在する場合）
        OmegaSiloController? siloController = OmegaSiloController.Instance;
        if (siloController != null)
        {
            IReadOnlyList<OmegaSiloFxAnchor> anchors = siloController.GetFxAnchors();
            if (anchors.Count > 0)
            {
                WarheadBoomEffectUtil.CreateAndStartEffect(
                    position: anchors[0].SmokeOriginWorld,
                    duration: smokeDuration,
                    spawnInterval: 0.28f,
                    spawnIntervalRandomRange: 0.04f,
                    group: WarheadBoomEffectUtil.OmegaGroup,
                    spawnRadiusXZ: 3.8f,
                    omegaBlueTheme: true,
                    maxActiveInGroup: OmegaSmokeMaxActive,
                    maxRiseHeight: 28f);
            }
        }

        // 控えめなグローバルエネルギー上昇音（omega_v2.ogg を邪魔しない音量）
        SpeakerApi.TryDestroy(GlobalSwellSpeakerName);
        SpeakerApi.Play(
            AudioPaths.System.PowerUp,
            GlobalSwellSpeakerName,
            Vector3.zero,
            destroyOnEnd: true,
            isSpatial: false,
            maxDistance: 99999f,
            minDistance: 0.1f,
            volume: 0.35f);

        // Alpha Warhead と同じく T-10s で終盤ドラマ音声をグローバル再生し、OMEGA 音声の背後に重ねる。
        SpeakerApi.TryDestroy(GlobalDramaSpeakerName);
        SpeakerApi.Play(
            AudioPaths.Sequences.AlphaWarheadDrama,
            GlobalDramaSpeakerName,
            Vector3.zero,
            destroyOnEnd: true,
            isSpatial: false,
            maxDistance: 99999f,
            minDistance: 0.1f,
            volume: 0.65f);

        Track(Timing.RunCoroutine(CameraShakeCoroutine(sequence, run, sessionId)));
    }

    private static IEnumerator<float> CameraShakeCoroutine(OmegaWarheadSequence sequence, SequenceRun run, int sessionId)
    {
        while (sessionId == _activeSessionId && run.IsActive && !_detonationNotified && !Round.IsLobby)
        {
            float remaining = sequence.GetRemainingSeconds();
            if (remaining <= 0.7f)
                yield break;

            byte intensity = remaining <= 5f ? (byte)36 : (byte)18;
            float duration = remaining <= 5f ? 1.05f : 0.85f;

            foreach (Player player in new List<Player>(Player.List))
            {
                if (player == null || !player.IsSafePlayer() || !player.IsAlive)
                    continue;

                try
                {
                    player.EnableEffect(EffectType.Concussed, intensity, duration);
                }
                catch
                {
                    // 一部ロールや遷移中の例外は無視する。
                }
            }

            yield return Timing.WaitForSeconds(1.5f);
        }
    }

    private static void TriggerClimaxFlashAndShockwave(int sessionId)
    {
        if (_flashStarted)
            return;

        _flashStarted = true;

        // 全生存者へ短い目眩まし Flashed
        foreach (Player player in new List<Player>(Player.List))
        {
            if (player == null || !player.IsSafePlayer() || !player.IsAlive)
                continue;

            try
            {
                player.EnableEffect(EffectType.Flashed, 1, 1.5f);
            }
            catch
            {
                // 状態遷移中の例外は無視する。
            }
        }

        Vector3 surfaceCenter = WarheadBoomEffectUtil.ResolveSurfaceCenterPosition();
        Vector3 nukePos = WarheadBoomEffectUtil.ResolveRoomLocalWorldPosition(RoomType.HczNuke, HczNukeShaftLocal);

        // 青 (#1E5BFF) → 白青 (#E6F0FF) → 青 (#1E5BFF) 巨大フラッシュ（地上 + HczNuke + サイロ、計 2〜3 灯）
        SpawnOmegaFlash(surfaceCenter);
        SpawnOmegaFlash(nukePos);

        // 地上中央に広がる青色衝撃波リング
        Track(Timing.RunCoroutine(RunShockwaveRingCoroutine(surfaceCenter, sessionId)));

        OmegaSiloController? siloController = OmegaSiloController.Instance;
        if (siloController != null)
        {
            IReadOnlyList<OmegaSiloFxAnchor> anchors = siloController.GetFxAnchors();
            if (anchors.Count > 0)
            {
                Vector3 siloMouth = anchors[0].HatchMouthWorld;
                SpawnOmegaFlash(siloMouth);

                // サイロ周辺に観戦者／生存者がいる場合のみ、サイロ上空にも衝撃波リングを出す。
                if (HasPlayerNear(siloMouth, 150f))
                    Track(Timing.RunCoroutine(RunShockwaveRingCoroutine(siloMouth + Vector3.up * 2f, sessionId)));
            }
        }
    }

    private static void SpawnOmegaFlash(Vector3 position)
    {
        Track(Timing.RunCoroutine(WarheadBoomEffectUtil.RunFlashLightCoroutine(
            position: position,
            expandStartColor: OmegaBlue,
            peakColor: OmegaWhiteBlue,
            fadeEndColor: OmegaBlue,
            expandDuration: FlashExpandDuration,
            fadeDuration: FlashFadeDuration,
            maxIntensity: FlashMaxIntensity,
            maxRange: FlashMaxRange,
            trackedLights: FlashLights,
            tickInterval: FlashTickInterval)));
    }

    private static IEnumerator<float> RunShockwaveRingCoroutine(Vector3 center, int sessionId)
    {
        var ringSegments = new Primitive[ShockwaveSegments];
        float angleStep = (Mathf.PI * 2f) / ShockwaveSegments;
        float tanHalf = Mathf.Tan(angleStep * 0.5f);

        for (int i = 0; i < ShockwaveSegments; i++)
        {
            float angle = i * angleStep;
            Quaternion rot = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            Primitive seg = WarheadBoomEffectUtil.CreateVisualPrimitive(
                PrimitiveType.Cube,
                center,
                rot,
                new Vector3(1f, 3f, 1.5f),
                new Color(OmegaWhiteBlue.r, OmegaWhiteBlue.g, OmegaWhiteBlue.b, 0.85f));
            ringSegments[i] = seg;
            ShockwavePrimitives.Add(seg);
        }

        Primitive coreDisc = WarheadBoomEffectUtil.CreateVisualPrimitive(
            PrimitiveType.Cylinder,
            center,
            Quaternion.identity,
            new Vector3(4f, 0.14f, 4f),
            new Color(OmegaBlue.r, OmegaBlue.g, OmegaBlue.b, 0.22f));
        ShockwavePrimitives.Add(coreDisc);

        float startedAt = Time.realtimeSinceStartup;

        try
        {
            while (sessionId == _activeSessionId && !Round.IsLobby)
            {
                float elapsed = Time.realtimeSinceStartup - startedAt;
                float t = Mathf.Clamp01(elapsed / ShockwaveDuration);
                float eased = 1f - (1f - t) * (1f - t); // EaseOut 膨張

                float radius = Mathf.Lerp(2.5f, 115f, eased);
                float segLength = 2f * radius * tanHalf * 1.06f;
                float thickness = Mathf.Lerp(1.8f, 5.2f, eased);
                float height = Mathf.Lerp(3.0f, 12.5f, Mathf.Sin(t * Mathf.PI * 0.7f)) * (1f - t * 0.5f);
                float alpha = Mathf.Lerp(0.88f, 0f, t * t);

                Color ringColor = Color.Lerp(OmegaWhiteBlue, OmegaBlue, Mathf.Clamp01(t * 1.35f));
                ringColor.a = alpha;

                for (int i = 0; i < ShockwaveSegments; i++)
                {
                    Primitive seg = ringSegments[i];
                    if (seg.Base == null)
                        continue;

                    float angle = i * angleStep;
                    float cos = Mathf.Cos(angle);
                    float sin = Mathf.Sin(angle);
                    seg.Position = center + new Vector3(cos * radius, 0f, sin * radius);
                    seg.Scale = new Vector3(thickness, Mathf.Max(0.25f, height), segLength);
                    seg.Color = ringColor;
                }

                if (coreDisc.Base != null)
                {
                    float discDiameter = radius * 1.92f;
                    coreDisc.Scale = new Vector3(discDiameter, 0.14f, discDiameter);
                    coreDisc.Color = new Color(OmegaBlue.r, OmegaBlue.g, OmegaBlue.b, Mathf.Lerp(0.24f, 0f, t));
                }

                if (t >= 1f)
                    break;

                yield return Timing.WaitForSeconds(ShockwaveTickInterval);
            }
        }
        finally
        {
            foreach (Primitive seg in ringSegments)
            {
                ShockwavePrimitives.Remove(seg);
                WarheadBoomEffectUtil.DestroyPrimitiveSafe(seg);
            }

            ShockwavePrimitives.Remove(coreDisc);
            WarheadBoomEffectUtil.DestroyPrimitiveSafe(coreDisc);
        }
    }

    private static bool HasPlayerNear(Vector3 point, float maxDistance)
    {
        float maxSq = maxDistance * maxDistance;
        foreach (Player player in Player.List)
        {
            if (player == null || !player.IsSafePlayer())
                continue;

            if ((player.Position - point).sqrMagnitude <= maxSq)
                return true;
        }

        return false;
    }

    private static void DestroyColumnObjects()
    {
        foreach (Primitive primitive in ColumnPrimitives.ToArray())
            WarheadBoomEffectUtil.DestroyPrimitiveSafe(primitive);
        ColumnPrimitives.Clear();

        foreach (Light light in ColumnLights.ToArray())
            WarheadBoomEffectUtil.DestroyLightSafe(light);
        ColumnLights.Clear();
    }

    private static void DestroyFlashLights()
    {
        foreach (Light light in FlashLights.ToArray())
            WarheadBoomEffectUtil.DestroyLightSafe(light);
        FlashLights.Clear();
    }

    private static void DestroyShockwaveObjects()
    {
        foreach (Primitive primitive in ShockwavePrimitives.ToArray())
            WarheadBoomEffectUtil.DestroyPrimitiveSafe(primitive);
        ShockwavePrimitives.Clear();
    }

    private static void Track(CoroutineHandle handle) => ActiveCoroutines.Add(handle);
}
