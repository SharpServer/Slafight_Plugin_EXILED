using System;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using global::DisplayKit.Interfaces;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// 画面上の標準アンカー位置です。
/// </summary>
public enum UiAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    MiddleCenter,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
}

/// <summary>
/// SCP:SL 15.0 バニラ HUD（左下 100 HP スレート板・右上 ECHO-07 部隊表記）の実測色調に合わせた
/// 控えめで硬質な共通カラーパレットです。
/// </summary>
public static class UiColors
{
    // サーフェス（バニラ HP バー近傍のクールスレート＆極薄スモーク）
    public static readonly Color PlateSlate = new(0.078f, 0.098f, 0.122f, 0.72f);
    public static readonly Color PlateDim = new(0.051f, 0.067f, 0.082f, 0.56f);
    public static readonly Color PlateTerminal = new(0.043f, 0.055f, 0.067f, 0.80f);
    public static readonly Color KeycapFill = new(0.086f, 0.106f, 0.133f, 0.82f);

    // ヘアライン枠線（丸角・ネオングローは使わない）
    public static readonly Color SteelHairline = new(0.553f, 0.635f, 0.722f, 0.29f);
    public static readonly Color SteelSubtle = new(0.553f, 0.635f, 0.722f, 0.16f);
    public static readonly Color SteelBright = new(0.784f, 0.839f, 0.898f, 0.60f);

    // テキスト（彩度を抑えた冷白・スレートグレー）
    public static readonly Color InkPrimary = new(0.910f, 0.933f, 0.957f, 1.00f);
    public static readonly Color InkSecondary = new(0.604f, 0.659f, 0.718f, 1.00f);
    public static readonly Color InkMuted = new(0.447f, 0.502f, 0.561f, 1.00f);
    public static readonly Color InkWatermark = new(0.706f, 0.761f, 0.816f, 0.54f);

    // 陣営・状態アクセント（すべてバニラ環境光に溶け込む低〜中彩度）
    public static readonly Color UnitBlue = new(0.490f, 0.667f, 0.847f, 1.00f);
    public static readonly Color AlertAmber = new(0.788f, 0.592f, 0.227f, 1.00f);
    public static readonly Color AlertCrimson = new(0.769f, 0.282f, 0.282f, 1.00f);
    public static readonly Color StatusSage = new(0.431f, 0.608f, 0.490f, 1.00f);

    public static readonly Color TrackEmpty = new(1.00f, 1.00f, 1.00f, 0.12f);
    public static readonly Color ShadowStrong = new(0.00f, 0.00f, 0.00f, 0.88f);
    public static readonly Color ShadowSoft = new(0.00f, 0.00f, 0.00f, 0.68f);

    public static Color WithAlpha(this Color c, float alpha) => new(c.r, c.g, c.b, alpha);

    /// <summary>見た目の明るさ (相対輝度、0〜1) です。</summary>
    public static float Luminance(this Color c)
    {
        Color linear = c.linear;
        return 0.2126f * linear.r + 0.7152f * linear.g + 0.0722f * linear.b;
    }

    /// <summary>紺や黒など、暗い背景に沈む色を読める明るさまで白へ寄せます。足りている色はそのまま返します。</summary>
    public static Color ReadableOnDark(this Color c)
    {
        // 黒に対するコントラスト比で約 3:1。陣営色の赤 (#C50000) がちょうど足りる。
        const float minimum = 0.11f;

        Color result = c;
        for (float mix = 0.05f; result.Luminance() < minimum; mix += 0.05f)
            result = Color.Lerp(c, Color.white, mix).WithAlpha(c.a);

        return result;
    }
}

/// <summary>
/// <see cref="DisplayKit"/> の要素ツリーを簡潔かつ直感的に組み上げるための Fluent ビルダー群です。
/// </summary>
public static class UiBuilder
{
    public static DisplayCanvas CreateRootCanvas(int sortOrder = 20, CanvasVisibility visibility = CanvasVisibility.Visible)
    {
        DisplayCanvas canvas = DisplayCanvas.Create();
        canvas.SortOrder = sortOrder;
        canvas.DefaultVisibility = visibility;
        canvas.Position.Position = Position.Absolute;
        canvas.Position.Top = Length.Pixels(0f);
        canvas.Position.Bottom = Length.Pixels(0f);
        canvas.Position.Left = Length.Pixels(0f);
        canvas.Position.Right = Length.Pixels(0f);
        canvas.Size.Width = Length.Percent(100f);
        canvas.Size.Height = Length.Percent(100f);
        return canvas;
    }

    public static DisplayElement AddElement(this IDisplayElement parent) => new(parent);

    public static DisplayElement AddAnchoredBox(
        this DisplayCanvas root,
        UiAnchor anchor,
        float marginX = 24f,
        float marginY = 24f)
    {
        var box = new DisplayElement(root);
        box.Position.Position = Position.Absolute;

        switch (anchor)
        {
            case UiAnchor.TopLeft:
                box.Position.Top = Length.Pixels(marginY);
                box.Position.Left = Length.Pixels(marginX);
                box.Align.AlignItems = Align.FlexStart;
                break;

            case UiAnchor.TopCenter:
                box.Position.Top = Length.Pixels(marginY);
                box.Position.Left = Length.Pixels(0f);
                box.Position.Right = Length.Pixels(0f);
                box.Align.AlignItems = Align.Center;
                break;

            case UiAnchor.TopRight:
                box.Position.Top = Length.Pixels(marginY);
                box.Position.Right = Length.Pixels(marginX);
                box.Align.AlignItems = Align.FlexEnd;
                break;

            case UiAnchor.MiddleLeft:
                box.Position.Top = Length.Percent(44f);
                box.Position.Left = Length.Pixels(marginX);
                box.Align.AlignItems = Align.FlexStart;
                break;

            case UiAnchor.MiddleCenter:
                box.Position.Top = Length.Pixels(0f);
                box.Position.Bottom = Length.Pixels(0f);
                box.Position.Left = Length.Pixels(0f);
                box.Position.Right = Length.Pixels(0f);
                box.Align.AlignItems = Align.Center;
                box.Align.JustifyContent = Justify.Center;
                break;

            case UiAnchor.MiddleRight:
                box.Position.Top = Length.Percent(40f);
                box.Position.Right = Length.Pixels(marginX);
                box.Align.AlignItems = Align.FlexEnd;
                break;

            case UiAnchor.BottomLeft:
                box.Position.Bottom = Length.Pixels(marginY);
                box.Position.Left = Length.Pixels(marginX);
                box.Align.AlignItems = Align.FlexStart;
                break;

            case UiAnchor.BottomCenter:
                box.Position.Bottom = Length.Pixels(marginY);
                box.Position.Left = Length.Pixels(0f);
                box.Position.Right = Length.Pixels(0f);
                box.Align.AlignItems = Align.Center;
                break;

            case UiAnchor.BottomRight:
                box.Position.Bottom = Length.Pixels(marginY);
                box.Position.Right = Length.Pixels(marginX);
                box.Align.AlignItems = Align.FlexEnd;
                break;
        }

        box.Flex.Direction = FlexDirection.Column;
        return box;
    }

    public static DisplayElement AddRow(this IDisplayElement parent, Align alignItems = Align.Center, Justify justify = Justify.FlexStart)
    {
        var row = new DisplayElement(parent);
        row.Flex.Direction = FlexDirection.Row;
        row.Align.AlignItems = alignItems;
        row.Align.JustifyContent = justify;
        return row;
    }

    public static DisplayElement AddColumn(this IDisplayElement parent, Align alignItems = Align.Stretch, Justify justify = Justify.FlexStart)
    {
        var col = new DisplayElement(parent);
        col.Flex.Direction = FlexDirection.Column;
        col.Align.AlignItems = alignItems;
        col.Align.JustifyContent = justify;
        return col;
    }

    public static DisplayText AddLabel(
        this IDisplayElement parent,
        string content,
        float fontSizePx = 13.5f,
        Color? color = null,
        FontType font = FontType.Default,
        FontStyle fontStyle = FontStyle.Normal,
        TextAnchor align = TextAnchor.UpperLeft,
        bool wrap = true)
    {
        var label = new DisplayText(parent, content);
        label.Text.Font = font;
        label.Text.FontSize = Length.Pixels(fontSizePx);
        label.Text.Color = color ?? UiColors.InkPrimary;
        label.Text.FontStyle = fontStyle;
        label.Text.Align = align;
        label.Text.Wrap = wrap ? WhiteSpace.Normal : WhiteSpace.NoWrap;
        return label;
    }

    /// <summary>FPS ネイティブの鋭角キートップ（[E] / [F] など）を追加します。</summary>
    public static DisplayElement AddKeycap(this IDisplayElement parent, string keyText, float boxSize = 24f, Color? borderColor = null)
    {
        DisplayElement box = parent.AddElement()
            .SizePx(boxSize, boxSize)
            .Background(UiColors.KeycapFill)
            .Border(1f, borderColor ?? UiColors.SteelBright);
        box.Align.JustifyContent = Justify.Center;
        box.Align.AlignItems = Align.Center;
        box.AddLabel(keyText, boxSize * 0.52f, UiColors.InkPrimary, FontType.RobotoBold, FontStyle.Bold, TextAnchor.MiddleCenter, wrap: false);
        return box;
    }

    public static DisplayElement AddDivider(this IDisplayElement parent, Color? color = null, float height = 1f, float verticalMargin = 5f)
    {
        DisplayElement line = parent.AddElement()
            .Background(color ?? UiColors.SteelHairline)
            .HeightPx(height)
            .Margin(verticalMargin, 0f, verticalMargin, 0f);
        line.Size.Width = Length.Percent(100f);
        return line;
    }

    public static DisplayElement AddProgressBar(
        this IDisplayElement parent,
        float progress01,
        Color fillColor,
        float widthPx = 64f,
        float heightPx = 3f,
        Color? trackColor = null)
    {
        DisplayElement track = parent.AddElement()
            .SizePx(widthPx, heightPx)
            .Background(trackColor ?? UiColors.TrackEmpty);
        track.Display.Overflow = Overflow.Hidden;

        DisplayElement fill = track.AddElement()
            .Background(fillColor);
        fill.Size.Width = Length.Percent(Mathf.Clamp01(progress01) * 100f);
        fill.Size.Height = Length.Percent(100f);
        return fill;
    }

    public static DisplayElement Background(this DisplayElement el, Color color)
    {
        el.Background.Color = color;
        return el;
    }

    public static DisplayElement Opacity(this DisplayElement el, float alpha)
    {
        el.Display.Opacity = Mathf.Clamp01(alpha);
        return el;
    }

    public static DisplayElement SizePx(this DisplayElement el, float width, float height)
    {
        el.Size.Width = Length.Pixels(width);
        el.Size.Height = Length.Pixels(height);
        return el;
    }

    public static DisplayElement WidthPx(this DisplayElement el, float width)
    {
        el.Size.Width = Length.Pixels(width);
        return el;
    }

    public static DisplayElement HeightPx(this DisplayElement el, float height)
    {
        el.Size.Height = Length.Pixels(height);
        return el;
    }

    public static DisplayElement MinMaxWidth(this DisplayElement el, float? minPx = null, float? maxPx = null)
    {
        if (minPx.HasValue) el.Size.MinWidth = Length.Pixels(minPx.Value);
        if (maxPx.HasValue) el.Size.MaxWidth = Length.Pixels(maxPx.Value);
        return el;
    }

    public static DisplayElement Padding(this DisplayElement el, float vertical, float horizontal) =>
        el.Padding(vertical, horizontal, vertical, horizontal);

    public static DisplayElement Padding(this DisplayElement el, float top, float right, float bottom, float left)
    {
        el.Spacing.PaddingTop = Length.Pixels(top);
        el.Spacing.PaddingRight = Length.Pixels(right);
        el.Spacing.PaddingBottom = Length.Pixels(bottom);
        el.Spacing.PaddingLeft = Length.Pixels(left);
        return el;
    }

    public static DisplayElement Margin(this DisplayElement el, float top, float right, float bottom, float left)
    {
        el.Spacing.MarginTop = Length.Pixels(top);
        el.Spacing.MarginRight = Length.Pixels(right);
        el.Spacing.MarginBottom = Length.Pixels(bottom);
        el.Spacing.MarginLeft = Length.Pixels(left);
        return el;
    }

    public static DisplayElement Border(this DisplayElement el, float width, Color color, float radius = 0f)
    {
        el.Border.TopWidth = width;
        el.Border.BottomWidth = width;
        el.Border.LeftWidth = width;
        el.Border.RightWidth = width;
        el.Border.TopColor = color;
        el.Border.BottomColor = color;
        el.Border.LeftColor = color;
        el.Border.RightColor = color;
        return radius > 0f ? el.Radius(radius) : el;
    }

    public static DisplayElement HorizontalRuleBorders(this DisplayElement el, float topWidth, Color topColor, float bottomWidth, Color bottomColor)
    {
        if (topWidth > 0f)
        {
            el.Border.TopWidth = topWidth;
            el.Border.TopColor = topColor;
        }

        if (bottomWidth > 0f)
        {
            el.Border.BottomWidth = bottomWidth;
            el.Border.BottomColor = bottomColor;
        }

        return el;
    }

    public static DisplayElement LeftAccentBorder(this DisplayElement el, float width, Color color)
    {
        el.Border.LeftWidth = width;
        el.Border.LeftColor = color;
        return el;
    }

    public static DisplayElement RightAccentBorder(this DisplayElement el, float width, Color color)
    {
        el.Border.RightWidth = width;
        el.Border.RightColor = color;
        return el;
    }

    public static DisplayElement Radius(this DisplayElement el, float radius)
    {
        Length r = Length.Pixels(radius);
        el.Border.TopLeftRadius = r;
        el.Border.TopRightRadius = r;
        el.Border.BottomLeftRadius = r;
        el.Border.BottomRightRadius = r;
        return el;
    }

    public static DisplayText WithShadow(
        this DisplayText label,
        float offsetX = 1f,
        float offsetY = 1f,
        float blurRadius = 2f,
        Color? color = null)
    {
        label.Text.TextShadow = new TextShadow
        {
            offset = new Vector2(offsetX, offsetY),
            blurRadius = blurRadius,
            color = color ?? UiColors.ShadowStrong,
        };
        return label;
    }

    public static DisplayText WithLetterSpacing(this DisplayText label, float px)
    {
        label.Text.LetterSpacing = Length.Pixels(px);
        return label;
    }

    public static DisplayText WithMargin(this DisplayText label, float top = 0f, float right = 0f, float bottom = 0f, float left = 0f)
    {
        if (top != 0f) label.Spacing.MarginTop = Length.Pixels(top);
        if (right != 0f) label.Spacing.MarginRight = Length.Pixels(right);
        if (bottom != 0f) label.Spacing.MarginBottom = Length.Pixels(bottom);
        if (left != 0f) label.Spacing.MarginLeft = Length.Pixels(left);
        return label;
    }

    /// <summary>
    /// 幅を決めて折り返させます。幅を決めない和文は、実測との端数の差で最後の句点だけが次の行へ落ちることがあります。
    /// </summary>
    public static DisplayText WithWidth(this DisplayText label, float px)
    {
        label.Size.Width = Length.Pixels(px);
        return label;
    }

    /// <summary>高さを決めます。欧文だけの文字と和文混じりの文字を、同じ行の高さで並べるときに使います。</summary>
    public static DisplayText WithHeight(this DisplayText label, float px)
    {
        label.Size.Height = Length.Pixels(px);
        return label;
    }

    public static void SetTextIfChanged(this DisplayText label, string text)
    {
        if (!string.Equals(label.Content, text, StringComparison.Ordinal))
            label.Content = text;
    }

    public static void SetColorIfChanged(this DisplayText label, Color color)
    {
        if (label.Text.Color.value != color)
            label.Text.Color = color;
    }

    public static void SetBackgroundIfChanged(this DisplayElement el, Color color)
    {
        if (el.Background.Color.value != color)
            el.Background.Color = color;
    }

    public static void SetVisibleIfChanged(this DisplayElement el, bool visible)
    {
        DisplayStyle desired = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (el.Display.Display.value != desired)
            el.Display.Display = desired;
    }
}
