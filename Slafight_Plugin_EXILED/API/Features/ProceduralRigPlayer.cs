using System;
using System.Collections.Generic;
using AdminToys;
using MEC;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>Local offsets from a joint's authored rest pose. Scale is multiplicative.</summary>
public readonly struct RigOffset(Vector3 translation, Quaternion rotation, Vector3 scale)
{
    public readonly Vector3 Translation = translation;
    public readonly Quaternion Rotation = rotation;
    public readonly Vector3 Scale = scale;

    public static RigOffset Identity => new(Vector3.zero, Quaternion.identity, Vector3.one);

    public static RigOffset FromTranslation(Vector3 translation) =>
        new(translation, Quaternion.identity, Vector3.one);

    public static RigOffset FromRotation(Quaternion rotation) =>
        new(Vector3.zero, rotation, Vector3.one);

    public static RigOffset FromEuler(float pitch, float yaw, float roll) =>
        new(Vector3.zero, Quaternion.Euler(pitch, yaw, roll), Vector3.one);

    public static RigOffset FromScale(Vector3 scale) =>
        new(Vector3.zero, Quaternion.identity, scale);

    public static RigOffset Blend(RigOffset a, RigOffset b, float t) => new(
        Vector3.Lerp(a.Translation, b.Translation, t),
        Quaternion.Slerp(a.Rotation, b.Rotation, t),
        Vector3.Lerp(a.Scale, b.Scale, t));

    public static RigOffset Combine(RigOffset a, RigOffset b) => new(
        a.Translation + b.Translation,
        a.Rotation * b.Rotation,
        Vector3.Scale(a.Scale, b.Scale));
}

/// <summary>Common timing helpers for procedural rig samplers.</summary>
public static class RigCurve
{
    public static float Ramp(float time, float from, float to) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, time));

    public static float Pulse(float time, float riseFrom, float riseTo, float fallFrom, float fallTo) =>
        Ramp(time, riseFrom, riseTo) * (1f - Ramp(time, fallFrom, fallTo));
}

/// <summary>Reusable procedural animation clip descriptor.</summary>
public readonly struct ProceduralRigClip(
    float duration,
    Func<int, float, RigOffset> sampler,
    bool loop = false,
    float blendSeconds = 0f)
{
    public float Duration { get; } = duration;
    public Func<int, float, RigOffset> Sampler { get; } = sampler ?? throw new ArgumentNullException(nameof(sampler));
    public bool Loop { get; } = loop;
    public float BlendSeconds { get; } = blendSeconds;
}

/// <summary>
/// Main-thread procedural animation player for one authored Transform hierarchy (such as a ProjectMER schematic rig).
/// Joint paths are relative to root, and "" binds root itself.
/// Each sample receives the joint index and clip time in seconds. Replacing a clip cancels its pending completion.
/// </summary>
public sealed class ProceduralRigPlayer : IDisposable
{
    public const float DefaultSampleRate = 30f;
    public const byte DefaultMovementSmoothing = 60;

    private readonly Transform[] joints;
    private readonly RigOffset[] rest, current, start;
    private readonly AdminToyBase[] toys;
    private readonly bool[] originalStatic;
    private readonly byte[] originalSmoothing;
    private readonly float sampleInterval;
    private Func<int, float, RigOffset>? sample;
    private Action? completed;
    private float began, duration, fade;
    private bool looping, disposed;
    private CoroutineHandle runner;

    public int JointCount => joints.Length;
    public bool IsPlaying => runner.IsRunning;
    public bool IsDisposed => disposed;
    public float Elapsed => sample == null ? 0f : Mathf.Max(0f, Time.time - began);
    public float NormalizedTime => sample == null || duration <= 0f
        ? 0f
        : looping
            ? Mathf.Repeat(Elapsed, duration) / duration
            : Mathf.Clamp01(Elapsed / duration);

    public ProceduralRigPlayer(Transform root, params string[] paths)
        : this(root, (IReadOnlyList<string>)paths, DefaultSampleRate, DefaultMovementSmoothing)
    {
    }

    public ProceduralRigPlayer(
        Transform root,
        IReadOnlyList<string> paths,
        float sampleRate = DefaultSampleRate,
        byte movementSmoothing = DefaultMovementSmoothing)
    {
        if (!root || paths == null || paths.Count == 0)
            throw new ArgumentException("A live root and at least one joint path are required.");
        if (!(sampleRate > 0f) || float.IsInfinity(sampleRate))
            throw new ArgumentOutOfRangeException(nameof(sampleRate));

        sampleInterval = 1f / sampleRate;
        joints = new Transform[paths.Count];
        rest = new RigOffset[paths.Count];
        current = new RigOffset[paths.Count];
        start = new RigOffset[paths.Count];
        var unique = new HashSet<Transform>();
        for (int i = 0; i < paths.Count; i++)
        {
            var path = paths[i] ?? throw new ArgumentException($"Null rig joint path at index {i}.");
            var joint = path.Length == 0 ? root : root.Find(path);
            if (!joint || !unique.Add(joint))
                throw new ArgumentException($"Missing or duplicate rig joint '{path}'.");
            joints[i] = joint;
            rest[i] = new RigOffset(joint.localPosition, joint.localRotation, joint.localScale);
            current[i] = RigOffset.Identity;
        }

        // AdminToyBase replicates local TRS. Network-parented geometry follows these
        // joints on the client and needs no additional SyncVar writes per sample.
        var animatedToys = new List<AdminToyBase>();
        foreach (var joint in joints)
        {
            if (joint.TryGetComponent<AdminToyBase>(out var toy))
                animatedToys.Add(toy);
        }

        toys = animatedToys.ToArray();
        originalStatic = new bool[toys.Length];
        originalSmoothing = new byte[toys.Length];
        for (int i = 0; i < toys.Length; i++)
        {
            originalStatic[i] = toys[i].NetworkIsStatic;
            originalSmoothing[i] = toys[i].NetworkMovementSmoothing;
            toys[i].NetworkIsStatic = false;
            if (toys[i].NetworkMovementSmoothing == 0 && movementSmoothing > 0)
                toys[i].NetworkMovementSmoothing = movementSmoothing;
        }
    }

    public void Play(ProceduralRigClip clip, float? blendSeconds = null, Action? onComplete = null) =>
        Play(clip.Duration, clip.Sampler, clip.Loop, blendSeconds ?? clip.BlendSeconds, onComplete);

    public void Play(
        float seconds,
        Func<int, float, RigOffset> sampler,
        bool loop = false,
        float blendSeconds = 0f,
        Action? onComplete = null)
    {
        if (disposed) throw new ObjectDisposedException(nameof(ProceduralRigPlayer));
        if (!(seconds > 0f) || float.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!(blendSeconds >= 0f) || float.IsInfinity(blendSeconds)) throw new ArgumentOutOfRangeException(nameof(blendSeconds));

        sample = sampler ?? throw new ArgumentNullException(nameof(sampler));
        Array.Copy(current, start, current.Length);
        completed = onComplete;
        duration = seconds;
        looping = loop;
        fade = Mathf.Min(seconds, blendSeconds);
        began = Time.time;
        SampleSafely(0f);
        if (!runner.IsRunning)
            runner = Timing.RunCoroutine(Run());
    }

    private IEnumerator<float> Run()
    {
        while (!disposed)
        {
            yield return Timing.WaitForSeconds(sampleInterval);
            if (Array.Exists(joints, joint => !joint))
            {
                runner = default;
                Dispose();
                yield break;
            }

            float elapsed = Time.time - began;
            SampleSafely(elapsed);
            if (looping || elapsed < duration)
                continue;

            var callback = completed;
            completed = null;
            sample = null;
            runner = default;
            callback?.Invoke();
            yield break;
        }
    }

    private void SampleSafely(float elapsed)
    {
        try
        {
            Apply(elapsed);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Apply(float elapsed)
    {
        float time = looping ? Mathf.Repeat(elapsed, duration) : Mathf.Min(elapsed, duration);
        float weight = fade > 0f ? Mathf.SmoothStep(0f, 1f, elapsed / fade) : 1f;
        for (int i = 0; i < joints.Length; i++)
        {
            current[i] = RigOffset.Blend(start[i], sample!(i, time), weight);
            Write(i, current[i]);
        }

        foreach (var toy in toys)
        {
            if (toy)
                toy.UpdatePositionServer();
        }
    }

    private void Write(int i, RigOffset offset)
    {
        joints[i].localPosition = rest[i].Translation + offset.Translation;
        joints[i].localRotation = rest[i].Rotation * offset.Rotation;
        joints[i].localScale = Vector3.Scale(rest[i].Scale, offset.Scale);
    }

    /// <summary>Cancel the current clip and its completion. Keep the pose for the next blend unless reset is requested.</summary>
    public void Stop(bool resetPose = false)
    {
        if (runner.IsRunning)
            Timing.KillCoroutines(runner);
        runner = default;
        sample = null;
        completed = null;
        if (!resetPose || disposed)
            return;

        for (int i = 0; i < joints.Length; i++)
        {
            current[i] = RigOffset.Identity;
            if (joints[i])
                Write(i, current[i]);
        }

        foreach (var toy in toys)
        {
            if (toy)
                toy.UpdatePositionServer();
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;

        Stop(resetPose: true);
        disposed = true;
        for (int i = 0; i < toys.Length; i++)
        {
            if (!toys[i])
                continue;
            toys[i].NetworkIsStatic = originalStatic[i];
            toys[i].NetworkMovementSmoothing = originalSmoothing[i];
        }
    }

    /// <summary>Releases coroutine state on round restart without touching Unity objects being torn down.</summary>
    public void ReleaseRoundState()
    {
        Stop();
        disposed = true;
    }
}
