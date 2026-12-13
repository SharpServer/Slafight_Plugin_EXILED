using System;
using System.Collections.Generic;
using System.Linq;
using AdminToys;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using MEC;
using Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;
using UnityEngine;
using Light = Exiled.API.Features.Toys.Light;
using Primitive = Exiled.API.Features.Toys.Primitive;
using Random = System.Random;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Warhead;

/// <summary>
/// Alpha / OMEGA 核弾頭演出で共用する煙柱スポーナー、フラッシュライト、座標解決、プリミティブ生成ヘルパーです。
/// </summary>
public static class WarheadBoomEffectUtil
{
    public const string AlphaGroup = "alpha";
    public const string OmegaGroup = "omega";

    private const float DefaultSpawnRadiusXZ = 5.5f;
    private const float ScaleMin = 0.9f;
    private const float ScaleMax = 1.1f;
    private const int GlobalActiveSmokeCap = 32;

    private static readonly Dictionary<string, List<CoroutineHandle>> SpawnerHandlesByGroup = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, HashSet<WarheadBoomEffect>> ActiveEffectsByGroup = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Random Rng = new();

    /// <summary>
    /// 指定座標に煙エフェクトを <paramref name="duration"/> 秒間、
    /// <paramref name="spawnInterval"/> 間隔で生成し続けます。
    /// </summary>
    public static CoroutineHandle CreateAndStartEffect(
        Vector3 position,
        float duration,
        float spawnInterval = 0.15f,
        float spawnIntervalRandomRange = 0.03f,
        string group = AlphaGroup,
        float spawnRadiusXZ = DefaultSpawnRadiusXZ,
        bool omegaBlueTheme = false,
        int maxActiveInGroup = 24,
        float maxRiseHeight = 20f)
    {
        string normalizedGroup = string.IsNullOrWhiteSpace(group) ? AlphaGroup : group;
        int cappedGroupLimit = Mathf.Clamp(maxActiveInGroup, 1, GlobalActiveSmokeCap);

        CoroutineHandle handle = default;
        handle = Timing.RunCoroutine(SpawnLoop(
            () => handle,
            normalizedGroup,
            position,
            Mathf.Max(0.1f, duration),
            Mathf.Max(0.05f, spawnInterval),
            Mathf.Max(0f, spawnIntervalRandomRange),
            Mathf.Max(0f, spawnRadiusXZ),
            omegaBlueTheme,
            cappedGroupLimit,
            maxRiseHeight));

        if (!SpawnerHandlesByGroup.TryGetValue(normalizedGroup, out List<CoroutineHandle> list))
        {
            list = [];
            SpawnerHandlesByGroup[normalizedGroup] = list;
        }

        list.Add(handle);
        return handle;
    }

    /// <summary>指定グループの煙スポーンコルーチンだけを停止します（既に生成された煙は自然消滅します）。</summary>
    public static void StopSpawners(string group)
    {
        if (string.IsNullOrWhiteSpace(group))
            return;

        if (!SpawnerHandlesByGroup.TryGetValue(group, out List<CoroutineHandle> list))
            return;

        foreach (CoroutineHandle handle in list)
        {
            if (handle.IsRunning)
                Timing.KillCoroutines(handle);
        }

        list.Clear();
        SpawnerHandlesByGroup.Remove(group);
    }

    /// <summary>指定グループの煙スポーンを停止し、必要なら生存中の煙オブジェクトも即時破棄します。</summary>
    public static void StopGroup(string group, bool destroyActive = true)
    {
        StopSpawners(group);

        if (!ActiveEffectsByGroup.TryGetValue(group, out HashSet<WarheadBoomEffect> active))
            return;

        WarheadBoomEffect[] snapshot = [.. active];
        active.Clear();
        ActiveEffectsByGroup.Remove(group);

        if (!destroyActive)
            return;

        foreach (WarheadBoomEffect effect in snapshot)
        {
            try
            {
                effect.OnEnded = null;
                effect.Destroy();
            }
            catch
            {
                // 破棄時の競合は無視する。
            }
        }
    }

    /// <summary>全グループの煙演出を停止します。</summary>
    public static void StopAllEffects(bool destroyActive = true)
    {
        foreach (string group in SpawnerHandlesByGroup.Keys.ToArray())
            StopSpawners(group);

        foreach (string group in ActiveEffectsByGroup.Keys.ToArray())
            StopGroup(group, destroyActive);
    }

    /// <summary>指定 <see cref="RoomType"/> のローカル座標をワールド座標へ変換します。</summary>
    public static Vector3 ResolveRoomLocalWorldPosition(RoomType roomType, Vector3 localPosition)
    {
        Room? room = Room.List.FirstOrDefault(r => r != null && r.Type == roomType);
        if (room == null)
            return localPosition;

        return room.Position + room.Rotation * localPosition;
    }

    /// <summary>地上（Surface）の中央付近のワールド座標を解決します。</summary>
    public static Vector3 ResolveSurfaceCenterPosition()
    {
        Door? surfaceGate = Door.Get(DoorType.SurfaceGate);
        if (surfaceGate != null)
            return surfaceGate.Position + Vector3.up * 4f;

        List<Vector3> surfaceElevators = [];
        foreach (Door door in Door.List)
        {
            if (door == null || door.Position.y < 250f)
                continue;

            if (door.Type is DoorType.ElevatorGateA or DoorType.ElevatorGateB)
                surfaceElevators.Add(door.Position);
        }

        if (surfaceElevators.Count > 0)
        {
            Vector3 sum = Vector3.zero;
            foreach (Vector3 pos in surfaceElevators)
                sum += pos;
            return (sum / surfaceElevators.Count) + Vector3.up * 4f;
        }

        return new Vector3(55f, 300f, -35f);
    }

    /// <summary>SCP:SL 14 / 15 互換で <see cref="Light"/> トイを生成します。</summary>
    public static Light CreateLight(Vector3 position, Color color, bool spawn = false)
    {
        return Light.Create(position: position, color: color, spawn: spawn);
    }

    /// <summary>SCP:SL 14 / 15 互換で当たり判定なしの可視 <see cref="Primitive"/> トイを生成します。</summary>
    public static Primitive CreateVisualPrimitive(
        PrimitiveType shape,
        Vector3 position,
        Quaternion rotation,
        Vector3 scale,
        Color color,
        bool spawn = true)
    {
        PrimitiveToyType toyType = shape switch
        {
            PrimitiveType.Sphere => PrimitiveToyType.Sphere,
            PrimitiveType.Capsule => PrimitiveToyType.Capsule,
            PrimitiveType.Cylinder => PrimitiveToyType.Cylinder,
            PrimitiveType.Plane => PrimitiveToyType.Plane,
            PrimitiveType.Quad => PrimitiveToyType.Quad,
            _ => PrimitiveToyType.Cube,
        };

        Primitive primitive = Primitive.Create(
            position: position,
            rotation: rotation,
            scale: scale,
            type: toyType,
            flags: PrimitiveFlags.Visible,
            color: color,
            spawn: false);

        if (primitive.Base != null)
        {
            primitive.Base.NetworkIsStatic = false;
            primitive.Base.NetworkMovementSmoothing = 60;
            primitive.Base.NetworkPrimitiveFlags = PrimitiveFlags.Visible;
        }

        if (spawn)
            primitive.Spawn();

        return primitive;
    }

    /// <summary>
    /// 起爆時の巨大フラッシュライトを EaseOut 拡大 → EaseIn フェードアウトで再生します（更新レート 25 Hz ≤ 30 Hz）。
    /// </summary>
    public static IEnumerator<float> RunFlashLightCoroutine(
        Vector3 position,
        Color expandStartColor,
        Color peakColor,
        Color fadeEndColor,
        float expandDuration,
        float fadeDuration,
        float maxIntensity,
        float maxRange,
        List<Light> trackedLights,
        float tickInterval = 0.04f)
    {
        float safeTick = Mathf.Max(0.034f, tickInterval); // <= ~29.4 Hz
        Light light = CreateLight(position, expandStartColor, spawn: false);
        light.LightType = LightType.Point;
        light.Intensity = 0f;
        light.Range = 1f;
        light.ShadowType = LightShadows.None;
        light.Spawn();
        trackedLights.Add(light);

        try
        {
            // フェーズ 1: EaseOut で急拡大
            float expandStart = Time.realtimeSinceStartup;
            while (light.Base != null)
            {
                float elapsed = Time.realtimeSinceStartup - expandStart;
                float ratio = expandDuration > 0f ? Mathf.Clamp01(elapsed / expandDuration) : 1f;
                float eased = 1f - (1f - ratio) * (1f - ratio);

                light.Color = Color.Lerp(expandStartColor, peakColor, eased);
                light.Intensity = Mathf.Lerp(0f, maxIntensity, eased);
                light.Range = Mathf.Lerp(1f, maxRange, eased);

                if (ratio >= 1f)
                    break;

                yield return Timing.WaitForSeconds(safeTick);
            }

            if (light.Base == null)
                yield break;

            light.Color = peakColor;
            light.Intensity = maxIntensity;
            light.Range = maxRange;

            // フェーズ 2: EaseIn でフェードアウト
            float fadeStart = Time.realtimeSinceStartup;
            while (light.Base != null)
            {
                float elapsed = Time.realtimeSinceStartup - fadeStart;
                float ratio = fadeDuration > 0f ? Mathf.Clamp01(elapsed / fadeDuration) : 1f;
                float eased = ratio * ratio;

                light.Color = Color.Lerp(peakColor, fadeEndColor, eased);
                light.Intensity = Mathf.Lerp(maxIntensity, 0f, eased);
                light.Range = Mathf.Lerp(maxRange, 0f, eased);

                if (ratio >= 1f)
                    break;

                yield return Timing.WaitForSeconds(safeTick);
            }
        }
        finally
        {
            trackedLights.Remove(light);
            DestroyLightSafe(light);
        }
    }

    public static void DestroyLightSafe(Light? light)
    {
        if (light == null)
            return;

        try
        {
            if (light.Base != null)
                light.Destroy();
        }
        catch
        {
            // 既に破棄済みなら無視する。
        }
    }

    public static void DestroyPrimitiveSafe(Primitive? primitive)
    {
        if (primitive == null)
            return;

        try
        {
            if (primitive.Base != null)
                primitive.Destroy();
        }
        catch
        {
            // 既に破棄済みなら無視する。
        }
    }

    private static IEnumerator<float> SpawnLoop(
        Func<CoroutineHandle> handleProvider,
        string group,
        Vector3 position,
        float duration,
        float spawnInterval,
        float spawnIntervalRandomRange,
        float spawnRadiusXZ,
        bool omegaBlueTheme,
        int maxActiveInGroup,
        float maxRiseHeight)
    {
        float startedAt = Time.realtimeSinceStartup;

        try
        {
            while (Time.realtimeSinceStartup - startedAt < duration)
            {
                if (GetGroupActiveCount(group) < maxActiveInGroup && GetTotalActiveCount() < GlobalActiveSmokeCap)
                    SpawnOneSmokeObject(group, position, spawnRadiusXZ, omegaBlueTheme, maxRiseHeight);

                float jitter = (float)((Rng.NextDouble() * 2.0 - 1.0) * spawnIntervalRandomRange);
                float waitTime = Mathf.Max(0.05f, spawnInterval + jitter);
                yield return Timing.WaitForSeconds(waitTime);
            }
        }
        finally
        {
            CoroutineHandle handle = handleProvider();
            if (SpawnerHandlesByGroup.TryGetValue(group, out List<CoroutineHandle> list))
                list.Remove(handle);
        }
    }

    private static void SpawnOneSmokeObject(
        string group,
        Vector3 basePosition,
        float spawnRadiusXZ,
        bool omegaBlueTheme,
        float maxRiseHeight)
    {
        float angle = (float)(Rng.NextDouble() * Math.PI * 2.0);
        float radius = (float)(Rng.NextDouble() * spawnRadiusXZ);
        Vector3 spawnPos = basePosition + new Vector3(
            Mathf.Cos(angle) * radius,
            0f,
            Mathf.Sin(angle) * radius);

        Quaternion rotation = Quaternion.Euler(0f, (float)(Rng.NextDouble() * 360.0), 0f);
        float scale = (float)(Rng.NextDouble() * (ScaleMax - ScaleMin) + ScaleMin);

        var effect = new WarheadBoomEffect
        {
            Position = spawnPos,
            Rotation = rotation,
            Scale = Vector3.one * scale,
            UseOmegaBlueTheme = omegaBlueTheme,
            MaxRiseHeight = maxRiseHeight,
        };

        if (!ActiveEffectsByGroup.TryGetValue(group, out HashSet<WarheadBoomEffect> active))
        {
            active = [];
            ActiveEffectsByGroup[group] = active;
        }

        effect.OnEnded = ended =>
        {
            if (ActiveEffectsByGroup.TryGetValue(group, out HashSet<WarheadBoomEffect> set))
                set.Remove(ended);
        };

        if (effect.Create() is WarheadBoomEffect created && created.Schematic != null)
        {
            active.Add(created);
            created.StartSmoke();
        }
        else
        {
            effect.OnEnded = null;
            effect.Destroy();
        }
    }

    private static int GetGroupActiveCount(string group) =>
        ActiveEffectsByGroup.TryGetValue(group, out HashSet<WarheadBoomEffect> active) ? active.Count : 0;

    private static int GetTotalActiveCount()
    {
        int total = 0;
        foreach (HashSet<WarheadBoomEffect> set in ActiveEffectsByGroup.Values)
            total += set.Count;
        return total;
    }
}
