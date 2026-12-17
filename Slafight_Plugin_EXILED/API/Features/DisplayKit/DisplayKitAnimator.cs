using System;
using System.Collections.Generic;
using global::DisplayKit.Elements;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using UnityEngine.UIElements;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// SCP:SL 15.0 の DisplayKit 向け軽量マイクロアニメーションエンジンです。
/// アクティブなトゥイーンが存在するときだけ 24 Hz で駆動し、アイドル時は CPU・通信量ともに 0 です。
/// </summary>
public sealed class DisplayKitAnimator : EventHandlerBase
{
    private const float FrameInterval = 1f / 24f;

    private static readonly Dictionary<string, ActiveTween> Tweens = new(StringComparer.Ordinal);
    private static readonly List<string> CompletedKeys = new(16);
    private static CoroutineHandle tickerHandle;
    private static int roundGeneration;

    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += OnRestartingRound;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= OnRestartingRound;
        CancelAll();
        base.UnregisterEvents();
    }

    protected override void OnDisposed()
    {
        CancelAll();
        base.OnDisposed();
    }

    // ==================== イージング ====================

    public static float EaseOutCubic(float t)
    {
        float inv = 1f - Mathf.Clamp01(t);
        return 1f - (inv * inv * inv);
    }

    public static float EaseOutQuart(float t)
    {
        float inv = 1f - Mathf.Clamp01(t);
        return 1f - (inv * inv * inv * inv);
    }

    public static float EaseInCubic(float t)
    {
        float c = Mathf.Clamp01(t);
        return c * c * c;
    }

    public static float EaseInOutSine(float t)
    {
        float c = Mathf.Clamp01(t);
        return 0.5f * (1f - Mathf.Cos(c * Mathf.PI));
    }

    // ==================== 公開モーション API ====================

    /// <summary>スライド＋フェードイン（ロール切替・通信着信・トースト出現向け）。</summary>
    public static void SlideFadeIn(
        string key,
        DisplayElement? element,
        float fromOffsetX,
        float fromOffsetY,
        float duration = 0.28f,
        float targetOpacity = 1f)
    {
        if (element == null || string.IsNullOrEmpty(key))
            return;

        element.Display.Opacity = 0f;
        element.Transform.Translate = new Translate(Length.Pixels(fromOffsetX), Length.Pixels(fromOffsetY));

        StartTween(key, duration, loop: false, t =>
        {
            float e = EaseOutCubic(t);
            element.Display.Opacity = Mathf.Lerp(0f, targetOpacity, e);
            element.Transform.Translate = new Translate(
                Length.Pixels(Mathf.Lerp(fromOffsetX, 0f, e)),
                Length.Pixels(Mathf.Lerp(fromOffsetY, 0f, e)));
        }, onComplete: () =>
        {
            element.Display.Opacity = targetOpacity;
            element.Transform.Translate = new Translate(Length.Pixels(0f), Length.Pixels(0f));
        });
    }

    /// <summary>控えめなポップイン（レティクル下の [E] インタラクト表示向け）。</summary>
    public static void PopIn(
        string key,
        DisplayElement? element,
        float startScale = 0.94f,
        float fromOffsetY = 8f,
        float duration = 0.16f)
    {
        if (element == null || string.IsNullOrEmpty(key))
            return;

        element.Display.Opacity = 0f;
        element.Transform.Scale = new Scale(new Vector2(startScale, startScale));
        element.Transform.Translate = new Translate(Length.Pixels(0f), Length.Pixels(fromOffsetY));

        StartTween(key, duration, loop: false, t =>
        {
            float e = EaseOutQuart(t);
            float sc = Mathf.Lerp(startScale, 1f, e);
            element.Display.Opacity = e;
            element.Transform.Scale = new Scale(new Vector2(sc, sc));
            element.Transform.Translate = new Translate(Length.Pixels(0f), Length.Pixels(Mathf.Lerp(fromOffsetY, 0f, e)));
        }, onComplete: () =>
        {
            element.Display.Opacity = 1f;
            element.Transform.Scale = new Scale(Vector2.one);
            element.Transform.Translate = new Translate(Length.Pixels(0f), Length.Pixels(0f));
        });
    }

    /// <summary>フェード＋微スライドアウト後にコールバック（Unmount 等）を実行します。</summary>
    public static void FadeOutAndRun(
        string key,
        DisplayElement? element,
        float toOffsetY,
        float duration,
        Action onComplete)
    {
        if (element == null || string.IsNullOrEmpty(key))
        {
            onComplete?.Invoke();
            return;
        }

        float startOpacity = element.Display.Opacity.value > 0.01f ? element.Display.Opacity.value : 1f;
        StartTween(key, duration, loop: false, t =>
        {
            float e = EaseInCubic(t);
            element.Display.Opacity = Mathf.Lerp(startOpacity, 0f, e);
            element.Transform.Translate = new Translate(Length.Pixels(0f), Length.Pixels(Mathf.Lerp(0f, toOffsetY, e)));
        }, onComplete: onComplete);
    }

    /// <summary>バー要素の幅（%）を滑らかに補間します（HP・クールダウン・進捗バー向け）。</summary>
    public static void AnimateWidthPercent(
        string key,
        DisplayElement? fillElement,
        float fromPct,
        float toPct,
        float duration = 0.24f)
    {
        if (fillElement == null || string.IsNullOrEmpty(key))
            return;

        float start = Mathf.Clamp(fromPct, 0f, 100f);
        float end = Mathf.Clamp(toPct, 0f, 100f);
        if (Mathf.Abs(start - end) < 0.25f || duration <= 0.01f)
        {
            fillElement.Size.Width = Length.Percent(end);
            Cancel(key);
            return;
        }

        fillElement.Size.Width = Length.Percent(start);
        StartTween(key, duration, loop: false, t =>
        {
            float cur = Mathf.Lerp(start, end, EaseOutCubic(t));
            fillElement.Size.Width = Length.Percent(cur);
        }, onComplete: () =>
        {
            fillElement.Size.Width = Length.Percent(end);
        });
    }

    /// <summary>残り時間ヘアライン（100% → 0%）を線形に縮小します（トースト通知向け）。</summary>
    public static void AnimateCountdownBar(
        string key,
        DisplayElement? barElement,
        float duration)
    {
        if (barElement == null || string.IsNullOrEmpty(key) || duration <= 0.05f)
            return;

        barElement.Size.Width = Length.Percent(100f);
        StartTween(key, duration, loop: false, t =>
        {
            float rem = Mathf.Clamp01(1f - t) * 100f;
            barElement.Size.Width = Length.Percent(rem);
        }, onComplete: () =>
        {
            barElement.Size.Width = Length.Percent(0f);
        });
    }

    /// <summary>アクセント要素の緩やかな呼吸パルス（非常イベント・低体力警告・Ready フラッシュ向け）。</summary>
    public static void StartPulse(
        string key,
        DisplayElement? element,
        float minOpacity = 0.42f,
        float maxOpacity = 1.0f,
        float periodSeconds = 1.8f)
    {
        if (element == null || string.IsNullOrEmpty(key))
            return;

        float period = Mathf.Max(0.3f, periodSeconds);
        StartTween(key, period, loop: true, t =>
        {
            float wave = 0.5f * (1f - Mathf.Cos(t * Mathf.PI * 2f));
            element.Display.Opacity = Mathf.Lerp(minOpacity, maxOpacity, wave);
        });
    }

    /// <summary>単発のアクセントフラッシュ（スキル Ready 完了やロール切替時の短い光沢）。</summary>
    public static void FlashAccent(
        string key,
        DisplayElement? element,
        Color flashColor,
        Color restColor,
        float duration = 0.45f)
    {
        if (element == null || string.IsNullOrEmpty(key))
            return;

        element.Background.Color = flashColor;
        StartTween(key, duration, loop: false, t =>
        {
            element.Background.Color = Color.Lerp(flashColor, restColor, EaseOutCubic(t));
        }, onComplete: () =>
        {
            element.Background.Color = restColor;
        });
    }

    /// <summary>経過秒を渡しながら <paramref name="duration"/> 秒のあいだ更新し、最後に <paramref name="onComplete"/> を呼びます。</summary>
    public static void Play(string key, float duration, Action<float> onTime, Action onComplete)
    {
        onTime(0f);
        StartTween(key, duration, loop: false, t => onTime(t * duration), onComplete);
    }

    /// <summary>指定キーのアニメーションを停止します。</summary>
    public static void Cancel(string key)
    {
        if (!string.IsNullOrEmpty(key))
            Tweens.Remove(key);
    }

    /// <summary>指定プレフィックス（例：<c>p:12:role.</c>）に一致する全アニメーションを停止します。</summary>
    public static void CancelPrefix(string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || Tweens.Count == 0)
            return;

        List<string>? toRemove = null;
        foreach (string key in Tweens.Keys)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            toRemove ??= [];
            toRemove.Add(key);
        }

        if (toRemove == null)
            return;

        foreach (string key in toRemove)
            Tweens.Remove(key);
    }

    public static void CancelAll()
    {
        roundGeneration++;
        Tweens.Clear();
        if (tickerHandle.IsRunning)
            Timing.KillCoroutines(tickerHandle);
    }

    // ==================== 内部ループ ====================

    private static void StartTween(string key, float duration, bool loop, Action<float> onUpdate, Action? onComplete = null)
    {
        float safeDuration = Mathf.Max(0.02f, duration);
        Tweens[key] = new ActiveTween(safeDuration, loop, onUpdate, onComplete, roundGeneration);
        EnsureTickerRunning();
    }

    private static void EnsureTickerRunning()
    {
        if (tickerHandle.IsRunning)
            return;

        tickerHandle = Timing.RunCoroutine(TickLoop());
    }

    private static IEnumerator<float> TickLoop()
    {
        float lastTime = Time.unscaledTime;

        while (Tweens.Count > 0)
        {
            yield return Timing.WaitForSeconds(FrameInterval);

            float now = Time.unscaledTime;
            float dt = Mathf.Clamp(now - lastTime, 0.001f, 0.15f);
            lastTime = now;

            CompletedKeys.Clear();
            List<Action>? callbacks = null;

            foreach (KeyValuePair<string, ActiveTween> pair in new List<KeyValuePair<string, ActiveTween>>(Tweens))
            {
                ActiveTween tween = pair.Value;
                if (tween.Generation != roundGeneration)
                {
                    CompletedKeys.Add(pair.Key);
                    continue;
                }

                tween.Elapsed += dt;
                float normalized = tween.Elapsed / tween.Duration;

                if (tween.Loop)
                {
                    normalized %= 1f;
                    InvokeSafe(tween.OnUpdate, normalized);
                    continue;
                }

                if (normalized >= 1f)
                {
                    CompletedKeys.Add(pair.Key);
                    if (tween.OnComplete != null)
                    {
                        callbacks ??= [];
                        callbacks.Add(tween.OnComplete);
                    }
                    else
                    {
                        InvokeSafe(tween.OnUpdate, 1f);
                    }
                }
                else
                {
                    InvokeSafe(tween.OnUpdate, normalized);
                }
            }

            foreach (string done in CompletedKeys)
                Tweens.Remove(done);

            if (callbacks != null)
            {
                foreach (Action cb in callbacks)
                {
                    try { cb(); }
                    catch { /* 個別アニメーション破棄後のコールバック例外を握り潰す */ }
                }
            }
        }
    }

    private static void InvokeSafe(Action<float> fn, float t)
    {
        try { fn(t); }
        catch { /* 破棄済み Canvas 要素への更新は安全に無視 */ }
    }

    private static void OnRestartingRound() => CancelAll();

    private sealed class ActiveTween
    {
        public ActiveTween(float duration, bool loop, Action<float> onUpdate, Action? onComplete, int generation)
        {
            Duration = duration;
            Loop = loop;
            OnUpdate = onUpdate;
            OnComplete = onComplete;
            Generation = generation;
        }

        public float Duration { get; }
        public bool Loop { get; }
        public Action<float> OnUpdate { get; }
        public Action? OnComplete { get; }
        public int Generation { get; }
        public float Elapsed { get; set; }
    }
}
