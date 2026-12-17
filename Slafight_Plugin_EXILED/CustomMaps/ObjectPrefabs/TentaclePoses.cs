using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

internal enum TentacleStrikeStyle
{
    OverheadSlam,
    WhipLeft,
    WhipRight,
    CorkscrewLunge,
}

internal readonly struct TentacleMotionSeed
{
    public readonly float PhaseA;
    public readonly float PhaseB;
    public readonly float PhaseC;
    public readonly float FreqA;
    public readonly float FreqB;
    public readonly float SwayScale;
    public readonly float TwistSign;

    public TentacleMotionSeed(int seed)
    {
        var rng = new System.Random(seed);
        PhaseA = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        PhaseB = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        PhaseC = (float)(rng.NextDouble() * Mathf.PI * 2.0);
        FreqA = 0.85f + (float)(rng.NextDouble() * 0.45f);
        FreqB = 1.45f + (float)(rng.NextDouble() * 0.70f);
        SwayScale = 0.85f + (float)(rng.NextDouble() * 0.35f);
        TwistSign = rng.Next(2) == 0 ? 1f : -1f;
    }

    public static TentacleMotionSeed CreateRandom() =>
        new(UnityEngine.Random.Range(int.MinValue, int.MaxValue));
}

internal static class TentaclePoses
{
    internal const float EmergeSeconds = 1.15f;
    internal const float RestraintEmergeSeconds = 0.28f;
    internal const float DynamicIdleLoopSeconds = 120f;
    internal const float RetractSeconds = 0.85f;
    internal const float RestraintRetractSeconds = 0.42f;
    internal const float RestraintCycleSeconds = 0.92f;
    internal const float FlinchSeconds = 0.36f;

    internal static float GetStrikeDuration(TentacleStrikeStyle style) => style switch
    {
        TentacleStrikeStyle.OverheadSlam => 1.05f,
        TentacleStrikeStyle.WhipLeft or TentacleStrikeStyle.WhipRight => 0.96f,
        TentacleStrikeStyle.CorkscrewLunge => 1.12f,
        _ => 1.05f,
    };

    /// <summary>正規化時間 [0..1] で打撃が最も深く届くインパクト瞬間。</summary>
    internal static float GetStrikeImpactTime(TentacleStrikeStyle style) => style switch
    {
        TentacleStrikeStyle.OverheadSlam => 0.44f,
        TentacleStrikeStyle.WhipLeft or TentacleStrikeStyle.WhipRight => 0.40f,
        TentacleStrikeStyle.CorkscrewLunge => 0.46f,
        _ => 0.44f,
    };

    internal static RigOffset Emerge(int joint, float t, TentacleMotionSeed seed)
    {
        float phase = Mathf.Clamp01(t / EmergeSeconds);
        return Uncoil(joint, phase, seed, aggressive: false);
    }

    internal static RigOffset RestraintEmerge(int joint, float t, TentacleMotionSeed seed)
    {
        float phase = Mathf.Clamp01(t / RestraintEmergeSeconds);
        return Uncoil(joint, phase, seed, aggressive: true);
    }

    internal static RigOffset Retract(int joint, float t, TentacleMotionSeed seed)
    {
        float phase = 1f - Mathf.Clamp01(t / RetractSeconds);
        return Uncoil(joint, phase, seed, aggressive: false);
    }

    internal static RigOffset RestraintRetract(int joint, float t, TentacleMotionSeed seed)
    {
        float phase = 1f - Mathf.Clamp01(t / RestraintRetractSeconds);
        return Uncoil(joint, phase, seed, aggressive: true);
    }

    /// <summary>
    /// 固定ループに見えない多周波数の有機的な揺らぎ + 周囲の敵方向へ動的に向き・前傾する追跡待機ポーズ。
    /// </summary>
    internal static RigOffset DynamicIdle(
        int joint,
        float elapsed,
        TentacleMotionSeed seed,
        float trackedYaw,
        float alertness,
        float targetPitchBias)
    {
        float p1 = elapsed * (1.35f * seed.FreqA) + seed.PhaseA;
        float p2 = elapsed * (2.35f * seed.FreqB) + seed.PhaseB;
        float p3 = elapsed * 0.62f + seed.PhaseC;

        float calm = 1f - alertness;
        float tempo = Mathf.Lerp(1f, 1.55f, alertness);

        if (joint == 0)
        {
            float breatheY = (0.016f + 0.012f * alertness) * Mathf.Sin(p1 * tempo);
            float wanderYaw = (11f * calm + 4.5f * alertness) * Mathf.Sin(p3) * seed.TwistSign;
            float basePitch = Mathf.Lerp(-2f, 8f + targetPitchBias * 0.35f, alertness)
                              + 2.2f * Mathf.Sin(p1 * 0.8f);
            float baseRoll = (2.5f + 2f * alertness) * Mathf.Cos(p2 * 0.7f);
            float pulseScale = 1f + 0.03f * alertness * Mathf.Sin(p2);

            return new RigOffset(
                new Vector3(0f, breatheY, 0.025f * alertness),
                Quaternion.Euler(basePitch, trackedYaw + wanderYaw, baseRoll),
                new Vector3(pulseScale, 1f + 0.02f * Mathf.Sin(p1), pulseScale));
        }

        // 先端に向かって位相が遅れながらうねる進行波。
        float lag = (joint - 1) * 0.78f;
        float primary = Mathf.Sin(p1 * tempo - lag);
        float secondary = Mathf.Sin(p2 * tempo - lag * 1.15f);
        float drift = Mathf.Cos(p3 - lag * 0.55f);

        // 敵を捕捉すると根元を反らせて獲物を睨む捕食姿勢へ移行する。
        float stalkPitch = joint switch
        {
            1 => Mathf.Lerp(1.5f, -7.5f, alertness),
            2 => Mathf.Lerp(2.0f, 5.5f + targetPitchBias * 0.25f, alertness),
            3 => Mathf.Lerp(1.0f, 10.5f + targetPitchBias * 0.35f, alertness),
            _ => Mathf.Lerp(0.5f, 12.0f + targetPitchBias * 0.30f, alertness),
        };

        float amp = (2.4f + joint * 1.45f) * seed.SwayScale;
        float pitch = stalkPitch + amp * (0.65f * primary + 0.35f * secondary);
        float yaw = (3.2f + joint * 1.6f) * (0.6f * secondary + 0.4f * drift) * seed.TwistSign;
        float roll = (2.8f + joint * 1.4f) * Mathf.Cos(p1 * tempo - lag * 0.9f);

        return RigOffset.FromEuler(pitch, yaw, roll);
    }

    /// <summary>
    /// 4種類の打撃スタイル（叩きつけ・左右薙ぎ払い・螺旋突き）を対象の角度と高低差に合わせて動的生成する。
    /// </summary>
    internal static RigOffset Strike(
        int joint,
        float t,
        float startYaw,
        float targetYaw,
        float pitchBias,
        TentacleStrikeStyle style,
        TentacleMotionSeed seed)
    {
        float duration = GetStrikeDuration(style);
        float n = Mathf.Clamp01(t / duration);

        if (joint == 0)
        {
            float aimBlend = RigCurve.Pulse(n, 0.0f, 0.22f, 0.74f, 1.0f);
            float yaw = Mathf.LerpAngle(startYaw, targetYaw, aimBlend);
            float sweep = style switch
            {
                TentacleStrikeStyle.WhipLeft => -26f * RigCurve.Pulse(n, 0.02f, 0.22f, 0.26f, 0.40f)
                                                + 32f * RigCurve.Pulse(n, 0.26f, 0.44f, 0.56f, 0.90f),
                TentacleStrikeStyle.WhipRight => 26f * RigCurve.Pulse(n, 0.02f, 0.22f, 0.26f, 0.40f)
                                                 - 32f * RigCurve.Pulse(n, 0.26f, 0.44f, 0.56f, 0.90f),
                TentacleStrikeStyle.CorkscrewLunge => 22f * seed.TwistSign * Mathf.Sin(n * Mathf.PI * 2.5f)
                                                      * RigCurve.Pulse(n, 0.08f, 0.35f, 0.62f, 0.95f),
                _ => 0f,
            };

            float lunge = RigCurve.Pulse(n, 0.24f, 0.44f, 0.56f, 0.88f);
            float stretchY = 1f + (style == TentacleStrikeStyle.CorkscrewLunge ? 0.16f : 0.08f) * lunge;
            float basePitch = (style == TentacleStrikeStyle.OverheadSlam ? 10f : 6f) * lunge
                              - 7f * RigCurve.Pulse(n, 0.0f, 0.22f, 0.24f, 0.36f);

            return new RigOffset(
                Vector3.up * (0.05f * lunge),
                Quaternion.Euler(basePitch, yaw + sweep, 0f),
                new Vector3(1f - 0.06f * lunge, stretchY, 1f - 0.06f * lunge));
        }

        // 先端へ伝播する鞭の遅延。
        float lag = 0.032f * (joint - 1);
        float wind = RigCurve.Pulse(n, lag, 0.22f + lag, 0.25f + lag, 0.38f + lag);
        float thrust = RigCurve.Pulse(n, 0.24f + lag, 0.42f + lag, 0.52f + lag, 0.82f + lag);
        float recoil = RigCurve.Pulse(n, 0.54f + lag, 0.74f + lag, 0.78f + lag, 1.0f);

        return style switch
        {
            TentacleStrikeStyle.WhipLeft => RigOffset.FromEuler(
                -wind * (4f + joint * 2f) + thrust * (9f + joint * 3.5f + pitchBias * 0.25f) - recoil * (3f + joint),
                -wind * (8f + joint * 4.5f) + thrust * (14f + joint * 5.5f) - recoil * (4f + joint * 1.5f),
                -wind * (5f + joint * 2f) + thrust * (8f + joint * 3f)),

            TentacleStrikeStyle.WhipRight => RigOffset.FromEuler(
                -wind * (4f + joint * 2f) + thrust * (9f + joint * 3.5f + pitchBias * 0.25f) - recoil * (3f + joint),
                wind * (8f + joint * 4.5f) - thrust * (14f + joint * 5.5f) + recoil * (4f + joint * 1.5f),
                wind * (5f + joint * 2f) - thrust * (8f + joint * 3f)),

            TentacleStrikeStyle.CorkscrewLunge => RigOffset.FromEuler(
                -wind * (9f + joint * 3f) + thrust * (15f + joint * 4.8f + pitchBias * 0.30f) - recoil * (4f + joint),
                (10f + joint * 4f) * seed.TwistSign * Mathf.Sin((n - lag) * Mathf.PI * 3f) * (wind + thrust),
                (12f + joint * 3f) * seed.TwistSign * thrust),

            // OverheadSlam
            _ => RigOffset.FromEuler(
                -wind * (8f + joint * 3.2f) + thrust * (16f + joint * 5.2f + pitchBias * 0.30f) - recoil * (4.5f + joint * 1.4f),
                wind * joint * 1.8f * seed.TwistSign,
                -recoil * joint * 1.5f * seed.TwistSign),
        };
    }

    /// <summary>
    /// 4本拘束用の高速・継続締め付けアニメーション。
    /// 対象の周囲から内向きに大きく覆いかぶさり、脈動しながら激しくうねり続ける。
    /// </summary>
    internal static RigOffset RestraintBind(int joint, float t, float phaseOffset, TentacleMotionSeed seed)
    {
        float cycle = 2f * Mathf.PI * (t / RestraintCycleSeconds + phaseOffset);
        float fast = cycle * 2f + seed.PhaseA;
        float squeeze = 0.5f + 0.5f * Mathf.Sin(cycle);

        if (joint == 0)
        {
            float basePitch = 14f + 7f * squeeze + 3f * Mathf.Sin(fast);
            float baseYaw = 14f * Mathf.Sin(cycle + seed.PhaseB) * seed.TwistSign;
            float baseRoll = 6f * Mathf.Cos(fast);
            float stretchY = 0.94f + 0.12f * squeeze;

            return new RigOffset(
                new Vector3(0f, -0.04f + 0.05f * squeeze, 0.06f * squeeze),
                Quaternion.Euler(basePitch, baseYaw, baseRoll),
                new Vector3(1.04f, stretchY, 1.04f));
        }

        float lag = (joint - 1) * 0.58f;
        float wave = Mathf.Sin(cycle - lag);
        float tremble = Mathf.Sin(fast - lag * 1.3f);

        // 内向き（+Z＝対象方向）へ強く巻き込み、先端で絡みつく。
        float inwardCurl = joint switch
        {
            1 => 15f + 8f * squeeze,
            2 => 20f + 10f * squeeze,
            3 => 24f + 12f * squeeze,
            _ => 22f + 14f * squeeze,
        };

        float pitch = inwardCurl + (5f + joint * 2.2f) * wave + 2.5f * tremble;
        float yaw = (10f + joint * 4.5f) * Mathf.Cos(cycle - lag * 0.85f) * seed.TwistSign;
        float roll = (8f + joint * 3f) * tremble;

        return RigOffset.FromEuler(pitch, yaw, roll);
    }

    /// <summary>被弾時の短いひるみリアクション。</summary>
    internal static RigOffset Flinch(int joint, float t, float currentYaw, TentacleMotionSeed seed)
    {
        float n = Mathf.Clamp01(t / FlinchSeconds);
        float kick = RigCurve.Pulse(n, 0f, 0.18f, 0.35f, 1f);
        float shudder = Mathf.Sin(n * Mathf.PI * 5f) * (1f - n);

        if (joint == 0)
        {
            return new RigOffset(
                Vector3.down * (0.04f * kick),
                Quaternion.Euler(-9f * kick, currentYaw + 10f * shudder * seed.TwistSign, 7f * shudder),
                new Vector3(1f + 0.08f * kick, 1f - 0.07f * kick, 1f + 0.08f * kick));
        }

        return RigOffset.FromEuler(
            -(6f + joint * 3f) * kick + 5f * shudder,
            (4f + joint * 2.5f) * shudder * seed.TwistSign,
            (5f + joint * 2f) * shudder);
    }

    private static RigOffset Uncoil(int joint, float phase, TentacleMotionSeed seed, bool aggressive)
    {
        if (joint == 0)
        {
            float rise = RigCurve.Ramp(phase, 0f, aggressive ? 0.72f : 0.82f);
            float girth = Mathf.Lerp(0.08f, 1f, RigCurve.Ramp(phase, 0f, aggressive ? 0.55f : 0.65f));
            float pitch = aggressive ? Mathf.Lerp(0f, 14f, rise) : 0f;
            return new RigOffset(
                Vector3.down * (1f - rise) * 0.17f,
                Quaternion.Euler(pitch, (1f - rise) * 28f * seed.TwistSign, 0f),
                new Vector3(girth, Mathf.Lerp(0.01f, 1f, rise), girth));
        }

        float step = aggressive ? 0.035f : 0.055f;
        float local = RigCurve.Ramp(phase, step * (joint - 1), (aggressive ? 0.82f : 0.77f) + step * (joint - 1));
        float targetCurl = aggressive ? (12f + joint * 4f) : 0f;
        float startCurl = (12f + joint * 3f) - Mathf.Sin(local * Mathf.PI) * (aggressive ? 11f : 7f);
        return RigOffset.FromEuler(
            Mathf.Lerp(startCurl, targetCurl, local),
            (1f - local) * joint * 4.5f * seed.TwistSign,
            0f);
    }
}
