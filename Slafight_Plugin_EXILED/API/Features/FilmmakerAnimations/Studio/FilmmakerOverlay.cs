using System;
using System.Collections.Generic;
using DisplayKit.Elements;
using DisplayKit.Enums;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// 見ている人の画面に重ねる映画用の層 (上下の黒帯・暗転と閃光・タイトル文字) です。
/// 黒帯と暗転は 1 枚の DisplayKit キャンバスを共有し、寿命のあるタイトルは 1 件ごとに独立したキャンバスで
/// 生成・破棄します (バニラの DisplayKit は Spawn 済みキャンバスへの要素追加・Remove で Children が回収されないため)。
/// </summary>
internal sealed class FilmmakerOverlay : IDisposable
{
    private const int SortOrder = 5;
    private const int TitleSortOrder = SortOrder + 1;
    private const int MaxActiveTitles = 16;
    private const float UpdateInterval = 1f / 30f;

    private readonly HashSet<uint> spawnedTo = [];
    private readonly List<Title> titles = [];
    private readonly List<uint> staleViewerIds = [];

    private DisplayCanvas canvas;
    private DisplayElement barTop;
    private DisplayElement barBottom;
    private DisplayElement tint;

    private Ramp bars;
    private Ramp fade;
    private Color fadeColor = Color.black;
    private Ramp flash;
    private Color flashColor = Color.white;

    private float nextUpdate;
    private float sentBars = -1f;
    private Color sentTint = new(-1f, 0f, 0f, 0f);

    /// <summary>時刻の関数として値を動かす。頭出ししても正しい値になる。</summary>
    private struct Ramp
    {
        public float From;
        public float To;
        public float Start;
        public float Duration;

        public readonly float At(float time)
            => Duration <= 0f || time >= Start + Duration ? To : time <= Start ? From : Mathf.Lerp(From, To, (time - Start) / Duration);
    }

    private sealed class Title
    {
        public DisplayCanvas Canvas;
        public DisplayText Label;
        public float Start;
        public float Duration;
        public string Style;
        public Color Color;
        public float SentAlpha = -1f;
        public float SentScale = -1f;
        public float SentSpacing = float.NaN;

        public void ResetSent()
        {
            SentAlpha = -1f;
            SentScale = -1f;
            SentSpacing = float.NaN;
        }
    }

    public void AddViewer(Player viewer)
    {
        if (!NetGuards.IsReadyClient(viewer) || !spawnedTo.Add(viewer.ReferenceHub.netId))
            return;

        EnsureCanvas();
        ShowOrSpawn(canvas, viewer.ReferenceHub);

        foreach (Title title in titles)
            ShowOrSpawn(title.Canvas, viewer.ReferenceHub);
    }

    public void RemoveViewer(Player viewer)
    {
        if (viewer?.ReferenceHub == null || !spawnedTo.Remove(viewer.ReferenceHub.netId) || !NetGuards.IsReadyClient(viewer))
            return;

        canvas?.Hide(viewer.ReferenceHub);
        foreach (Title title in titles)
            title.Canvas?.Hide(viewer.ReferenceHub);
    }

    /// <param name="ratio">画面の高さに対する片側の黒帯の割合。0 で消す。</param>
    public void SetLetterbox(float time, float ratio, float duration) =>
        bars = new Ramp { From = bars.At(time), To = Mathf.Clamp(ratio, 0f, 0.3f), Start = time, Duration = duration };

    public void Fade(float time, Color color, float alpha, float duration)
    {
        fade = new Ramp { From = fade.At(time), To = Mathf.Clamp01(alpha), Start = time, Duration = duration };
        fadeColor = color;
        nextUpdate = 0f;
    }

    /// <summary>一瞬だけ塗りつぶし、<paramref name="duration"/> 秒で抜けます。</summary>
    public void Flash(float time, Color color, float alpha, float duration)
    {
        flash = new Ramp { From = Mathf.Clamp01(alpha), To = 0f, Start = time, Duration = Mathf.Max(0.05f, duration) };
        flashColor = color;
        nextUpdate = 0f;
    }

    /// <param name="style">
    /// <c>impact</c> 拍に叩きつける / <c>drift</c> 字間が開きながら漂う / <c>caption</c> 左下の小さな字幕 / <c>type</c> 端末風に打ち出す
    /// </param>
    public void ShowTitle(float time, string text, string style, float duration, float size, Color color)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        while (titles.Count >= MaxActiveTitles)
        {
            DestroyCanvasSafe(titles[0].Canvas);
            titles.RemoveAt(0);
        }

        style = string.IsNullOrWhiteSpace(style) ? "impact" : style.Trim().ToLowerInvariant();
        bool caption = style is "caption" or "type";

        DisplayCanvas titleCanvas = UiBuilder.CreateRootCanvas(TitleSortOrder);
        DisplayElement box = titleCanvas.AddAnchoredBox(caption ? UiAnchor.BottomLeft : UiAnchor.MiddleCenter, caption ? 84f : 0f, caption ? 150f : 0f);
        DisplayText label = box.AddLabel(
            text,
            size > 0f ? size : style switch { "impact" => 150f, "drift" => 92f, _ => 26f },
            color.WithAlpha(0f),
            style switch { "impact" => FontType.RobotoBold, "drift" => FontType.RobotoThin, "type" => FontType.RobotoMonoMedium, _ => FontType.RobotoMedium },
            align: caption ? TextAnchor.LowerLeft : TextAnchor.MiddleCenter,
            wrap: false);

        Title title = new()
        {
            Canvas = titleCanvas,
            Label = label,
            Start = time,
            Duration = Mathf.Max(0.1f, duration),
            Style = style,
            Color = color,
        };

        // 初期フレームの値を Spawn 前に焼き込んでおき、Construct 完了時に最新値へ再同期する。
        Animate(title, 0f);
        titleCanvas.OnPlayerCanvasConstructed += _ =>
        {
            title.ResetSent();
            nextUpdate = 0f;
        };

        SpawnToCurrentViewers(titleCanvas);
        titles.Add(title);
        nextUpdate = 0f;
    }

    public void Reset()
    {
        bars = fade = flash = default;
        ClearTitles();
        if (canvas != null)
            ApplyBackdrop(0f);
        nextUpdate = 0f;
    }

    public void Tick(float time)
    {
        if ((canvas == null && titles.Count == 0) || Time.time < nextUpdate)
            return;

        nextUpdate = Time.time + UpdateInterval;

        if (canvas != null)
            ApplyBackdrop(time);

        for (int i = titles.Count - 1; i >= 0; i--)
        {
            Title title = titles[i];
            float age = time - title.Start;
            if (age < -0.01f || age > title.Duration)
            {
                DestroyCanvasSafe(title.Canvas);
                titles.RemoveAt(i);
                continue;
            }

            Animate(title, age);
        }
    }

    private void ApplyBackdrop(float time)
    {
        float bar = Mathf.Round(bars.At(time) * 1000f) / 10f;
        if (!Mathf.Approximately(bar, sentBars))
        {
            sentBars = bar;
            barTop.Size.Height = Length.Percent(bar);
            barBottom.Size.Height = Length.Percent(bar);
        }

        float fadeAlpha = fade.At(time);
        float flashAlpha = flash.At(time);
        Color mixed = flashAlpha > 0.004f
            ? Color.Lerp(fadeColor, flashColor, flashAlpha / Mathf.Max(0.004f, flashAlpha + fadeAlpha * (1f - flashAlpha)))
            : fadeColor;
        mixed.a = Mathf.Round((1f - (1f - fadeAlpha) * (1f - flashAlpha)) * 100f) / 100f;
        if (mixed != sentTint)
        {
            sentTint = mixed;
            tint.Background.Color = mixed;
        }
    }

    private static void Animate(Title title, float age)
    {
        float left = title.Duration - age;
        float alpha;
        float scale = 1f;
        float spacing = 0f;
        switch (title.Style)
        {
            case "drift":
                float progress = age / title.Duration;
                alpha = Mathf.Clamp01(age / 0.7f) * Mathf.Clamp01(left / 0.7f);
                scale = 1f + progress * 0.06f;
                spacing = Mathf.Lerp(14f, 34f, progress);
                break;
            case "caption":
            case "type":
                alpha = Mathf.Clamp01(age / 0.12f) * Mathf.Clamp01(left / 0.25f);
                spacing = 3f;
                break;
            default:
                // 大きく入って 0.1 秒で締まり、残りはゆっくり膨らむ。
                alpha = Mathf.Clamp01(left / 0.12f);
                scale = age < 0.1f ? Mathf.Lerp(1.5f, 1f, 1f - Mathf.Pow(1f - age / 0.1f, 3f)) : 1f + (age - 0.1f) * 0.035f;
                spacing = 6f;
                break;
        }

        alpha = Mathf.Round(alpha * 50f) / 50f;
        if (!Mathf.Approximately(alpha, title.SentAlpha))
        {
            title.SentAlpha = alpha;
            title.Label.Text.Color = title.Color.WithAlpha(title.Color.a * alpha);
        }

        scale = Mathf.Round(scale * 250f) / 250f;
        if (!Mathf.Approximately(scale, title.SentScale))
        {
            title.SentScale = scale;
            title.Label.Transform.Scale = new Scale(new Vector3(scale, scale, 1f));
        }

        spacing = Mathf.Round(spacing * 2f) / 2f;
        if (!Mathf.Approximately(spacing, title.SentSpacing))
        {
            title.SentSpacing = spacing;
            title.Label.Text.LetterSpacing = Length.Pixels(spacing);
        }
    }

    private void EnsureCanvas()
    {
        if (canvas != null)
            return;

        // HUD より奥に置き、ロビーの人数表示などは黒帯の上に残す。
        canvas = UiBuilder.CreateRootCanvas(SortOrder);
        tint = FullWidth(canvas);
        tint.Position.Top = Length.Pixels(0f);
        tint.Position.Bottom = Length.Pixels(0f);
        tint.Background.Color = Color.clear;

        barTop = FullWidth(canvas);
        barTop.Position.Top = Length.Pixels(0f);
        barBottom = FullWidth(canvas);
        barBottom.Position.Bottom = Length.Pixels(0f);
        foreach (DisplayElement bar in new[] { barTop, barBottom })
        {
            bar.Size.Height = Length.Percent(0f);
            bar.Background.Color = Color.black;
        }

        canvas.OnPlayerCanvasConstructed += _ =>
        {
            sentBars = -1f;
            sentTint = new(-1f, 0f, 0f, 0f);
            nextUpdate = 0f;
        };
    }

    private void SpawnToCurrentViewers(DisplayCanvas target)
    {
        if (target == null || spawnedTo.Count == 0)
            return;

        staleViewerIds.Clear();
        foreach (uint netId in spawnedTo)
        {
            if (!ReferenceHub.TryGetHubNetID(netId, out ReferenceHub hub) || !NetGuards.IsReadyClient(hub))
            {
                staleViewerIds.Add(netId);
                continue;
            }

            ShowOrSpawn(target, hub);
        }

        foreach (uint stale in staleViewerIds)
            spawnedTo.Remove(stale);
        staleViewerIds.Clear();
    }

    private static void ShowOrSpawn(DisplayCanvas target, ReferenceHub hub)
    {
        if (target == null || !NetGuards.IsReadyClient(hub))
            return;

        int connectionId = hub.connectionToClient.connectionId;
        if (target.Observers.ContainsKey(connectionId))
            target.Show(hub);
        else
            target.Spawn(hub);
    }

    private static DisplayElement FullWidth(DisplayCanvas root)
    {
        DisplayElement element = root.AddElement();
        element.Position.Position = Position.Absolute;
        element.Position.Left = Length.Pixels(0f);
        element.Position.Right = Length.Pixels(0f);
        return element;
    }

    private void ClearTitles()
    {
        foreach (Title title in titles)
            DestroyCanvasSafe(title.Canvas);

        titles.Clear();
    }

    private static void DestroyCanvasSafe(DisplayCanvas target)
    {
        if (target == null)
            return;

        try
        {
            target.Destroy();
        }
        catch (Exception ex)
        {
            Log.Debug($"[FilmmakerOverlay] Canvas 破棄時の例外を無視しました: {ex.Message}");
        }
    }

    public void Dispose()
    {
        ClearTitles();
        spawnedTo.Clear();
        DestroyCanvasSafe(canvas);
        canvas = null;
    }
}
