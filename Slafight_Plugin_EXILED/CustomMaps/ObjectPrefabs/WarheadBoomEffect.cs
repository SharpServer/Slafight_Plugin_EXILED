using System;
using System.Collections.Generic;
using AdminToys;
using Exiled.API.Features;
using MEC;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;
using Random = System.Random;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>
/// 核弾頭起爆直前の煙柱 1 粒子分。
/// <c>WarheadBoomEffect</c> スキマティックを最適化オフで生成し、上昇・ドリフト・膨張アニメーションを行います。
/// </summary>
public class WarheadBoomEffect : ObjectPrefab
{
    private const string EffectSchematicName = "WarheadBoomEffect";

    private static class SmokeConfig
    {
        public const float RiseSpeedMin = 4.5f;
        public const float RiseSpeedMax = 8.5f;
        public const float DriftMin = -3f;
        public const float DriftMax = 3f;
        public const float DriftChangeIntervalMin = 0.6f;
        public const float DriftChangeIntervalMax = 1.4f;
        public const float MaxRiseHeight = 20f;
        public const float ScaleMultiplierAtMax = 1.05f;
        public const float TickInterval = 0.05f; // 20 Hz (<= 30 Hz)
    }

    private static readonly Color[] OmegaBluePalette =
    [
        new(0.118f, 0.357f, 1.000f, 1f), // #1E5BFF
        new(0.180f, 0.540f, 1.000f, 1f), // #2E8AFF
        new(0.373f, 0.659f, 1.000f, 1f), // #5FA8FF
        new(0.075f, 0.235f, 0.720f, 1f), // #133CB8
        new(0.560f, 0.830f, 1.000f, 1f), // #8FD4FF
    ];

    private static readonly Color OmegaLightColor = new(0.18f, 0.48f, 1f, 1f);

    private readonly Random _rng = new();
    private CoroutineHandle _smokeCoroutine;
    private Vector3 _spawnPosition;
    private Vector3 _initialScale;
    private bool _isAnimating;

    /// <summary>OMEGA WARHEAD 用の青色テーマを適用するかどうか。</summary>
    public bool UseOmegaBlueTheme { get; set; }

    /// <summary>上昇高度の上限。未設定時は既定の 20m。</summary>
    public float MaxRiseHeight { get; set; } = SmokeConfig.MaxRiseHeight;

    /// <summary>破棄またはラウンド終了時に呼び出される内部コールバック。</summary>
    internal Action<WarheadBoomEffect>? OnEnded { get; set; }

    protected override float SetupDelay => 0f;

    public WarheadBoomEffect()
    {
        IsSaveable = false;
    }

    protected override void OnCreate()
    {
        base.OnCreate();

        if (!SchematicSpawner.TrySpawnMovable(EffectSchematicName, Position, Rotation.eulerAngles, out SchematicObject schematic) ||
            schematic == null)
        {
            Log.Error($"[WarheadBoomEffect] '{EffectSchematicName}' の生成に失敗しました。7777/Schematics の配置を確認してください。");
            return;
        }

        SetManagedSchematic(schematic, destroyPrevious: true, applyScale: true);
        ConfigureVisuals(schematic);

        _spawnPosition = Position;
        _initialScale = Scale;
        _isAnimating = false;
    }

    protected override void OnDestroy()
    {
        StopSmoke();
        NotifyEnded();
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        StopSmoke();
        NotifyEnded();
        base.OnRoundRestarting();
    }

    /// <summary>煙アニメーションを開始します。</summary>
    public void StartSmoke()
    {
        if (_isAnimating || Schematic == null)
            return;

        _isAnimating = true;
        _smokeCoroutine = Timing.RunCoroutine(SmokeRiseRoutine());
    }

    /// <summary>煙アニメーションを途中停止します。</summary>
    public void StopSmoke()
    {
        if (!_isAnimating)
            return;

        _isAnimating = false;
        if (_smokeCoroutine.IsRunning)
            Timing.KillCoroutines(_smokeCoroutine);
        _smokeCoroutine = default;
    }

    private void ConfigureVisuals(SchematicObject schematic)
    {
        foreach (AdminToyBase toy in schematic.GetComponentsInChildren<AdminToyBase>(true))
        {
            if (toy == null)
                continue;

            toy.NetworkIsStatic = false;
            toy.NetworkMovementSmoothing = 60;
        }

        if (!UseOmegaBlueTheme)
            return;

        PrimitiveObjectToy[] primitives = schematic.GetComponentsInChildren<PrimitiveObjectToy>(true);
        for (int i = 0; i < primitives.Length; i++)
        {
            PrimitiveObjectToy primitive = primitives[i];
            if (primitive == null)
                continue;

            Color original = primitive.NetworkMaterialColor;
            Color target = OmegaBluePalette[i % OmegaBluePalette.Length];
            target.a = original.a;
            primitive.NetworkMaterialColor = target;
        }

        foreach (LightSourceToy light in schematic.GetComponentsInChildren<LightSourceToy>(true))
        {
            if (light == null)
                continue;

            light.NetworkLightColor = OmegaLightColor;
        }
    }

    private IEnumerator<float> SmokeRiseRoutine()
    {
        if (Schematic == null)
            yield break;

        Vector3 currentPos = _spawnPosition;
        Vector3 currentScale = _initialScale;

        Vector3 drift = RandomDrift();
        float driftTimer = RandomDriftInterval();

        float riseSpeed = (float)(_rng.NextDouble() * (SmokeConfig.RiseSpeedMax - SmokeConfig.RiseSpeedMin) + SmokeConfig.RiseSpeedMin);
        float maxHeight = Mathf.Max(2f, MaxRiseHeight);
        float totalDuration = maxHeight / riseSpeed;
        float elapsed = 0f;

        while (elapsed < totalDuration && Schematic != null)
        {
            const float dt = SmokeConfig.TickInterval;

            driftTimer -= dt;
            if (driftTimer <= 0f)
            {
                drift = RandomDrift();
                driftTimer = RandomDriftInterval();
            }

            float heightRatio = Mathf.Clamp01(elapsed / totalDuration);
            float verticalDelta = riseSpeed * dt * (1f - heightRatio * 0.4f);

            currentPos += new Vector3(drift.x * dt, verticalDelta, drift.z * dt);
            float scaleMultiplier = Mathf.Lerp(1f, SmokeConfig.ScaleMultiplierAtMax, heightRatio);

            Schematic.Position = currentPos;
            Schematic.Scale = currentScale * scaleMultiplier;

            elapsed += dt;
            yield return Timing.WaitForSeconds(SmokeConfig.TickInterval);
        }

        _isAnimating = false;
        Destroy();
    }

    private void NotifyEnded()
    {
        Action<WarheadBoomEffect>? callback = OnEnded;
        OnEnded = null;
        callback?.Invoke(this);
    }

    private Vector3 RandomDrift() => new(
        (float)(_rng.NextDouble() * (SmokeConfig.DriftMax - SmokeConfig.DriftMin) + SmokeConfig.DriftMin),
        0f,
        (float)(_rng.NextDouble() * (SmokeConfig.DriftMax - SmokeConfig.DriftMin) + SmokeConfig.DriftMin));

    private float RandomDriftInterval() =>
        (float)(_rng.NextDouble() * (SmokeConfig.DriftChangeIntervalMax - SmokeConfig.DriftChangeIntervalMin) + SmokeConfig.DriftChangeIntervalMin);
}
