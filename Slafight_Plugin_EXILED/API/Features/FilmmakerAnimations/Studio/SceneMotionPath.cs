using System;
using System.Collections.Generic;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// キー列を部屋解決済みのワールド座標へ直しておき、時刻から位置と向きを引く軌道です。
/// 部屋が見つからないキーは除きます。シーンかマップが変わったら作り直してください。
/// </summary>
internal sealed class SceneMotionPath
{
    private const float SameTime = 0.0005f;

    internal readonly struct Node(SceneTransformKey key, Vector3 position, Quaternion rotation, float yaw, float pitch)
    {
        public SceneTransformKey Key { get; } = key;
        public float Time { get; } = key.Time;
        public SceneBlendMode Blend { get; } = key.ParsedBlend;
        public Vector3 Position { get; } = position;
        public Quaternion Rotation { get; } = rotation;

        /// <summary>前のキーから続く角度 (180 度をまたいでも跳ばない)。</summary>
        public float Yaw { get; } = yaw;
        public float Pitch { get; } = pitch;
    }

    private readonly Node[] nodes;

    private SceneMotionPath(Node[] nodes) => this.nodes = nodes;

    public int Count => nodes.Length;

    public static SceneMotionPath Build(FilmmakerScene scene, IReadOnlyList<SceneTransformKey> keys)
    {
        var resolved = new List<Node>(keys?.Count ?? 0);
        foreach (SceneTransformKey key in keys ?? [])
        {
            Vector3 position = key.Position.ToVector3();
            Quaternion rotation = key.Rotation.ToQuaternion();
            if (string.IsNullOrEmpty(key.Follow))
            {
                if (!string.IsNullOrWhiteSpace(key.RoomRef) && FilmmakerRoomResolver.Resolve(scene, key.RoomRef).Room == null)
                    continue;

                scene.TryToWorld(position, rotation, key.Room, key.RoomRef, out position, out rotation);
            }

            Vector3 euler = rotation.eulerAngles;
            float yaw = euler.y;
            float pitch = Mathf.DeltaAngle(0f, euler.x);
            if (resolved.Count > 0)
                yaw = resolved[resolved.Count - 1].Yaw + Mathf.DeltaAngle(resolved[resolved.Count - 1].Yaw, yaw);

            resolved.Add(new Node(key, position, rotation, yaw, pitch));
        }

        return new SceneMotionPath([.. resolved]);
    }

    public Node this[int index] => nodes[index];

    /// <summary><paramref name="time"/> 以前の最後のキー。同時刻に重ねたキー (到達 → Cut) は後ろのもの。</summary>
    public int IndexAt(float time)
    {
        int low = 0;
        int high = nodes.Length - 1;
        int found = 0;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (nodes[middle].Time <= time + SameTime)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>今いるカットの番号。値が変わったら瞬間移動した、ということ。</summary>
    public int CutIndexAt(float time)
    {
        if (nodes.Length == 0)
            return -1;

        for (int i = IndexAt(time); i >= 0; i--)
        {
            if (nodes[i].Blend == SceneBlendMode.Cut)
                return i;
        }

        return -1;
    }

    /// <summary>区間の両端と補間係数。<paramref name="from"/> == <paramref name="to"/> なら静止。</summary>
    public bool TryGetSegment(float time, out int from, out int to, out float progress)
    {
        from = to = 0;
        progress = 0f;
        if (nodes.Length == 0)
            return false;

        from = to = IndexAt(time);
        if (time <= nodes[from].Time + SameTime || from + 1 >= nodes.Length || nodes[from + 1].Blend == SceneBlendMode.Cut)
            return true;

        to = from + 1;
        progress = Mathf.Clamp01((time - nodes[from].Time) / Mathf.Max(0.0001f, nodes[to].Time - nodes[from].Time));
        return true;
    }

    public bool TryEvaluate(float time, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (!TryGetSegment(time, out int from, out int to, out float progress))
            return false;

        (position, rotation) = Interpolate(from, to, progress, i => (nodes[i].Position, nodes[i].Rotation));
        return true;
    }

    /// <summary>区間を補間します。<paramref name="pose"/> は動く基準 (Follow) を使うキーの位置を今の値で返すためのものです。</summary>
    public (Vector3 position, Quaternion rotation) Interpolate(int from, int to, float progress, Func<int, (Vector3, Quaternion)> pose)
    {
        (Vector3 a, Quaternion ra) = pose(from);
        if (from == to)
            return (a, ra);

        (Vector3 b, Quaternion rb) = pose(to);
        if (nodes[to].Blend != SceneBlendMode.Spline)
        {
            float eased = Ease(nodes[to].Blend, progress);
            return (Vector3.Lerp(a, b, eased), Quaternion.Slerp(ra, rb, eased));
        }

        int before = from > 0 && nodes[from].Blend != SceneBlendMode.Cut ? from - 1 : from;
        int after = to + 1 < nodes.Length && nodes[to + 1].Blend != SceneBlendMode.Cut ? to + 1 : to;
        float span = nodes[to].Time - nodes[from].Time;
        Vector3 tangentA = (b - pose(before).Item1) / Mathf.Max(0.0001f, nodes[to].Time - nodes[before].Time) * span;
        Vector3 tangentB = (pose(after).Item1 - a) / Mathf.Max(0.0001f, nodes[after].Time - nodes[from].Time) * span;
        Vector3 position = Hermite(a, tangentA, b, tangentB, progress);

        float yaw = HermiteAngle(n => n.Yaw, before, from, to, after, span, progress);
        float pitch = HermiteAngle(n => n.Pitch, before, from, to, after, span, progress);
        return (position, Quaternion.Euler(pitch, yaw, 0f));
    }

    public static float Ease(SceneBlendMode blend, float t) => blend switch
    {
        SceneBlendMode.Smooth => Mathf.SmoothStep(0f, 1f, t),
        SceneBlendMode.EaseIn => t * t * t,
        SceneBlendMode.EaseOut => 1f - (1f - t) * (1f - t) * (1f - t),
        _ => t,
    };

    private float HermiteAngle(Func<Node, float> angle, int before, int from, int to, int after, float span, float t)
    {
        float a = angle(nodes[from]);
        float b = angle(nodes[to]);
        float tangentA = (b - angle(nodes[before])) / Mathf.Max(0.0001f, nodes[to].Time - nodes[before].Time) * span;
        float tangentB = (angle(nodes[after]) - a) / Mathf.Max(0.0001f, nodes[after].Time - nodes[from].Time) * span;
        return Hermite(a, tangentA, b, tangentB, t);
    }

    private static float Hermite(float a, float ta, float b, float tb, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return (2f * t3 - 3f * t2 + 1f) * a + (t3 - 2f * t2 + t) * ta + (-2f * t3 + 3f * t2) * b + (t3 - t2) * tb;
    }

    private static Vector3 Hermite(Vector3 a, Vector3 ta, Vector3 b, Vector3 tb, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return (2f * t3 - 3f * t2 + 1f) * a + (t3 - 2f * t2 + t) * ta + (-2f * t3 + 3f * t2) * b + (t3 - t2) * tb;
    }
}
