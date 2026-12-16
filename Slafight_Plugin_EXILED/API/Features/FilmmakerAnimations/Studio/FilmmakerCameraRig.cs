using System;
using System.Collections.Generic;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// カメラキー・追従・注視・手持ち揺れ・衝撃から、その時刻のカメラ姿勢を決めます。
/// キーの位置は見る人の体の位置で、目はその <see cref="EyeHeight"/> 上です。
/// </summary>
internal sealed class FilmmakerCameraRig(FilmmakerScenePlayer owner)
{
    private const float EyeHeight = FilmmakerAnimationClip.DefaultEyeHeight;

    /// <summary>追従の向きをならす時定数 (秒)。役者が狙いを変えるたびにカメラが振り回されないようにする。</summary>
    private const float HeadingLag = 0.22f;

    private readonly List<Punch> punches = [];
    private readonly Dictionary<string, (float yaw, float time, int cut)> headings = new(StringComparer.Ordinal);
    private SceneMotionPath path;
    private Quaternion smoothedLook;
    private int smoothedCut = int.MinValue;
    private float lastTime;

    private readonly struct Punch(float start, float amount, float duration, float seed)
    {
        public float Start { get; } = start;
        public float Amount { get; } = amount;
        public float Duration { get; } = duration;
        public float Seed { get; } = seed;
    }

    /// <summary>今の目の位置。アクターにカメラ目線をさせるときの注視点です。</summary>
    public Vector3 EyePosition { get; private set; }

    public void Rebuild(FilmmakerScene scene) => path = SceneMotionPath.Build(scene, scene.CameraKeys);

    public void Reset()
    {
        punches.Clear();
        headings.Clear();
        smoothedCut = int.MinValue;
    }

    /// <summary>銃声・爆発・拍に合わせて画面を突き上げます。<paramref name="amount"/> は 1 で爆発の至近くらい。</summary>
    public void AddPunch(float time, float amount, float duration = 0.35f)
    {
        if (punches.Count > 12)
            punches.RemoveAt(0);

        punches.Add(new Punch(time, amount, Mathf.Max(0.05f, duration), UnityEngine.Random.value * 100f));
    }

    public bool TryEvaluate(float time, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (path == null || !path.TryGetSegment(time, out int from, out int to, out float progress))
            return false;

        if (!CanResolve(from, time) || !CanResolve(to, time))
            return false;

        (position, rotation) = path.Interpolate(from, to, progress, index => Pose(index, time));
        float eased = path[to].Blend == SceneBlendMode.Spline ? progress : SceneMotionPath.Ease(path[to].Blend, progress);
        rotation = ApplyLook(from, to, eased, position + Vector3.up * EyeHeight, rotation, time);

        SceneTransformKey a = path[from].Key;
        SceneTransformKey b = path[to].Key;
        ApplyHandheld(Mathf.Lerp(a.Handheld, b.Handheld, progress), time, ref position, ref rotation);
        ApplyShake(Mathf.Lerp(a.Shake, b.Shake, progress), time, ref position, ref rotation);
        ApplyPunches(time, ref position, ref rotation);

        EyePosition = position + Vector3.up * EyeHeight;
        lastTime = time;
        return true;
    }

    private bool CanResolve(int index, float time)
        => string.IsNullOrEmpty(path[index].Key.Follow) || owner.TryGetAnchor(path[index].Key.Follow, time, out _, out _);

    private (Vector3, Quaternion) Pose(int index, float time)
    {
        SceneMotionPath.Node node = path[index];
        if (string.IsNullOrEmpty(node.Key.Follow) || !owner.TryGetAnchor(node.Key.Follow, time, out Vector3 anchor, out Quaternion heading))
            return (node.Position, node.Rotation);

        Quaternion frame = node.Key.FollowHeading ? Quaternion.Euler(0f, SmoothHeading(node.Key.Follow, heading.eulerAngles.y, time), 0f) : Quaternion.identity;
        return (anchor + frame * node.Position, frame * node.Rotation);
    }

    private float SmoothHeading(string name, float yaw, float time)
    {
        int cut = path.CutIndexAt(time);
        if (headings.TryGetValue(name, out var last) && last.cut == cut && time - last.time is >= 0f and < 0.5f)
            yaw = Mathf.LerpAngle(last.yaw, yaw, 1f - Mathf.Exp(-(time - last.time) / HeadingLag));

        headings[name] = (yaw, time, cut);
        return yaw;
    }

    private Quaternion ApplyLook(int from, int to, float eased, Vector3 eye, Quaternion rotation, float time)
    {
        bool looksA = TryLook(path[from].Key, eye, time, out Quaternion lookA);
        bool looksB = TryLook(path[to].Key, eye, time, out Quaternion lookB);
        if (!looksA && !looksB)
        {
            smoothedCut = int.MinValue;
            return rotation;
        }

        Quaternion wanted = looksA && looksB ? Quaternion.Slerp(lookA, lookB, eased)
            : looksA ? Quaternion.Slerp(lookA, rotation, eased)
            : Quaternion.Slerp(rotation, lookB, eased);

        int cut = path.CutIndexAt(time);
        float lag = Mathf.Lerp(path[from].Key.LookLag, path[to].Key.LookLag, eased);
        float elapsed = time - lastTime;
        if (cut != smoothedCut || lag <= 0.001f || elapsed is <= 0f or > 0.5f)
            smoothedLook = wanted;
        else
            smoothedLook = Quaternion.Slerp(smoothedLook, wanted, 1f - Mathf.Exp(-elapsed / lag));

        smoothedCut = cut;
        return smoothedLook;
    }

    private bool TryLook(SceneTransformKey key, Vector3 eye, float time, out Quaternion look)
    {
        look = Quaternion.identity;
        if (string.IsNullOrEmpty(key.LookAt) || !owner.TryGetLookPoint(key.LookAt, time, out Vector3 point, seen: true))
            return false;

        Vector3 to = point + (key.LookOffset?.ToVector3() ?? Vector3.zero) - eye;
        if (to.sqrMagnitude < 0.0001f)
            return false;

        look = Quaternion.LookRotation(to, Vector3.up);
        return true;
    }

    private static float Noise(float seed, float time) => Mathf.PerlinNoise(seed, time) * 2f - 1f;

    private static void ApplyHandheld(float amount, float time, ref Vector3 position, ref Quaternion rotation)
    {
        if (amount <= 0f)
            return;

        // 呼吸のような遅い揺れに、歩調くらいの細かい揺れを重ねる。
        float slow = time * 0.7f;
        float quick = time * 2.3f;
        position += new Vector3(Noise(3f, slow), Noise(7f, slow) + 0.35f * Noise(8f, quick), Noise(13f, slow)) * (0.055f * amount);
        rotation *= Quaternion.Euler(
            (Noise(17f, slow) * 1.5f + Noise(18f, quick) * 0.45f) * amount,
            (Noise(29f, slow) * 1.8f + Noise(31f, quick) * 0.45f) * amount,
            0f);
    }

    private static void ApplyShake(float amount, float time, ref Vector3 position, ref Quaternion rotation)
    {
        if (amount <= 0f)
            return;

        float n = time * 6f;
        position += new Vector3(Noise(11f, n), Noise(23f, n), Noise(37f, n)) * (amount * 0.04f / Mathf.Sqrt(3f));
        rotation *= Quaternion.Euler(Noise(47f, n) * amount * 2.5f, Noise(59f, n) * amount * 2.5f, 0f);
    }

    private void ApplyPunches(float time, ref Vector3 position, ref Quaternion rotation)
    {
        for (int i = punches.Count - 1; i >= 0; i--)
        {
            Punch punch = punches[i];
            float age = (time - punch.Start) / punch.Duration;
            if (age is < 0f or >= 1f)
            {
                if (age >= 1f)
                    punches.RemoveAt(i);
                continue;
            }

            float strength = punch.Amount * (1f - age) * (1f - age);
            float n = time * 26f;
            rotation *= Quaternion.Euler(
                (-1.2f + Noise(punch.Seed, n) * 2.2f) * strength,
                Noise(punch.Seed + 50f, n) * 2.2f * strength,
                0f);
            position += rotation * new Vector3(Noise(punch.Seed + 9f, n) * 0.04f, Noise(punch.Seed + 21f, n) * 0.04f, -0.07f) * strength;
        }
    }
}
