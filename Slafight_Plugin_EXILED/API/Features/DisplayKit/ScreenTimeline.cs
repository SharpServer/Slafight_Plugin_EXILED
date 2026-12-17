using System;
using System.Collections.Generic;
using global::DisplayKit.Data;
using global::DisplayKit.Elements;
using global::DisplayKit.Interfaces;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// 全画面演出の時間割です。キーの間を直線で補間し、値が動いたときだけ要素に書きます。
/// </summary>
public sealed class ScreenTimeline
{
    /// <summary>不透明度を送る最小の刻みです。細かすぎる変化は見えないので送りません。</summary>
    private const float OpacityStep = 0.02f;

    private readonly List<Track> tracks = [];

    /// <summary>最後のキーまでの秒数です。</summary>
    public float Duration { get; private set; }

    /// <summary>キーに沿って値を動かします。<paramref name="step"/> 未満の変化は書きません。</summary>
    public ScreenTimeline Animate(Action<float> apply, float step, params (float Time, float Value)[] keys)
    {
        tracks.Add(new Track(apply, step, keys));
        Duration = Mathf.Max(Duration, keys[keys.Length - 1].Time);
        return this;
    }

    /// <summary>不透明度を動かします。</summary>
    public ScreenTimeline Opacity(IDisplayElement element, params (float Time, float Value)[] keys) =>
        Animate(value => element.Display.Opacity = value, OpacityStep, keys);

    /// <summary>ずれた位置から滑り込みながら現れます。</summary>
    public ScreenTimeline Enter(IDisplayElement element, float start, float offsetX = 0f, float offsetY = 0f, float duration = 0.4f)
    {
        Opacity(element, (start, 0f), (start + duration, 1f));
        if (offsetX == 0f && offsetY == 0f)
            return this;

        return Animate(
            t =>
            {
                float rest = 1f - DisplayKitAnimator.EaseOutCubic(t);
                element.Transform.Translate = new Translate(Length.Pixels(offsetX * rest), Length.Pixels(offsetY * rest));
            },
            0.01f,
            (start, 0f),
            (start + duration, 1f));
    }

    /// <summary>幅か高さを 0% から 100% まで伸ばします。</summary>
    public ScreenTimeline Grow(DisplayElement element, bool horizontal, float start, float duration) =>
        Animate(
            t =>
            {
                Length length = Length.Percent(DisplayKitAnimator.EaseOutQuart(t) * 100f);
                if (horizontal)
                    element.Size.Width = length;
                else
                    element.Size.Height = length;
            },
            0.004f,
            (start, 0f),
            (start + duration, 1f));

    /// <summary>大きい状態から一気に縮んで止まります。判を押すような登場に使います。</summary>
    public ScreenTimeline Slam(IDisplayElement element, float start, float fromScale = 1.7f, float duration = 0.18f) =>
        Opacity(element, (start, 0f), (start + duration * 0.6f, 1f))
            .Animate(
                t =>
                {
                    float scale = Mathf.Lerp(fromScale, 1f, DisplayKitAnimator.EaseInCubic(t));
                    element.Transform.Scale = new Scale(new Vector2(scale, scale));
                },
                0.01f,
                (start, 0f),
                (start + duration, 1f));

    /// <summary>指定した秒での値を全要素に書きます。</summary>
    public void Evaluate(float time)
    {
        foreach (Track track in tracks)
            track.Evaluate(time);
    }

    private sealed class Track(Action<float> apply, float step, (float Time, float Value)[] keys)
    {
        private float? written;

        public void Evaluate(float time)
        {
            float value = ValueAt(time);
            bool isFinal = time >= keys[keys.Length - 1].Time;

            if (written is { } last && (value == last || !isFinal && Mathf.Abs(value - last) < step))
                return;

            written = value;
            apply(value);
        }

        private float ValueAt(float time)
        {
            if (time <= keys[0].Time)
                return keys[0].Value;

            for (int i = 1; i < keys.Length; i++)
            {
                if (time < keys[i].Time)
                    return Mathf.Lerp(keys[i - 1].Value, keys[i].Value, Mathf.InverseLerp(keys[i - 1].Time, keys[i].Time, time));
            }

            return keys[keys.Length - 1].Value;
        }
    }
}

/// <summary>
/// 時間割付きの全画面を 1 人の画面に出します。
/// </summary>
public static class TimedScreen
{
    /// <summary>
    /// 画面を組み立てて出し、時間割が終わったら片付けます。相手が画面を受け取れないときは false です。
    /// </summary>
    /// <remarks>
    /// DisplayKit は、クライアントが画面を作り終える前の変更を捨てる。時間割は、作り終えた返事が来てから進める。
    /// </remarks>
    /// <param name="onStarted">時間割が動き出したときに呼びます。画面に合わせる音はここで鳴らします。</param>
    public static bool Show(Player player, string slotId, Action<DisplayCanvas, ScreenTimeline> build, Action onStarted = null)
    {
        string animation = AnimationKey(player, slotId);
        DisplayKitAnimator.Cancel(animation);

        ScreenTimeline timeline = new();
        DisplayCanvas canvas = SlafightDisplayKit.Mount(player, slotId, DisplayLayer.Screen, root =>
        {
            build(root, timeline);
            timeline.Evaluate(0f);
        });

        if (canvas == null)
            return false;

        canvas.OnPlayerCanvasConstructed += _ =>
        {
            DisplayKitAnimator.Play(
                animation,
                timeline.Duration,
                timeline.Evaluate,
                () => SlafightDisplayKit.Unmount(player, slotId));
            onStarted?.Invoke();
        };

        return true;
    }

    /// <summary>出している画面を途中で消します。</summary>
    public static bool Hide(Player player, string slotId)
    {
        DisplayKitAnimator.Cancel(AnimationKey(player, slotId));
        return SlafightDisplayKit.Unmount(player, slotId);
    }

    private static string AnimationKey(Player player, string slotId) => $"p:{player.GetNetId()}:{slotId}";
}
