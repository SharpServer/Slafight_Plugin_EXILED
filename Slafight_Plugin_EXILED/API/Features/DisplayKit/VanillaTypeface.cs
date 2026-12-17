using System;
using System.Collections.Generic;
using System.Linq;
using global::DisplayKit.Elements;
using global::DisplayKit.Enums;
using global::DisplayKit.Interfaces;
using UnityEngine;
using UnityEngine.UIElements;

namespace Slafight_Plugin_EXILED.API.Features.DisplayKit;

/// <summary>
/// バニラがロール名と勝利チーム名に使う角ばった書体 (Oliver's Barney) を、DisplayKit の図形で組み立てます。
/// </summary>
/// <remarks>
/// DisplayKit で選べる書体は Roboto 系だけなので、字形を矩形・楕円角・台形に分けて持っています。
/// 収録外の文字 (日本語など) は、バニラと同じく通常の書体で同じ行に並べます。
/// </remarks>
public static class VanillaTypeface
{
    /// <summary>大文字の高さです。字形の座標はすべて 1em = 1000 で、上端が 0 です。</summary>
    private const float CapHeight = 701f;

    private const float SpaceAdvance = 301f;

    /// <summary>通常の書体で並べる文字の、文字サイズに対する大きさです。</summary>
    private const float FallbackScale = 0.88f;

    private const float BorderSlack = 0.9f;

    /// <summary>2 行に折ったときの行の高さです。</summary>
    private const float LineHeight = 1f;

    private static readonly Dictionary<char, Glyph> Glyphs = new()
    {
        ['A'] = Parse(684, "r 45 0 263 138 75 0 0 0|r 45 138 263 563|r 308 270 67 158|r 308 0 67 151|r 375 0 264 137 0 75 0 0|r 375 137 264 564"),
        ['B'] = Parse(684, "r 50 0 264 701|r 314 0 67 154|r 314 272 67 144|r 314 546 67 155|r 381 0 260 138 0 77 0 0|r 381 138 260 213 0 0 38 0|r 381 351 263 215 0 39 0 0|r 381 566 263 135 0 0 78 0"),
        ['C'] = Parse(590, "r 41 546 283 155 0 0 0 70|r 324 546 241 155|r 41 157 264 389|r 41 0 284 157 69 0 0 0|r 325 0 238 157"),
        ['D'] = Parse(685, "r 50 546 313 155|r 363 546 281 155 0 0 70 0|r 50 157 264 389|r 381 157 263 389|r 50 0 312 157|r 362 0 282 157 0 69 0 0"),
        ['E'] = Parse(645, "r 50 0 264 701|r 314 546 304 155|r 314 265 219 155|r 314 0 304 157"),
        ['F'] = Parse(638, "r 50 0 264 701|r 314 274 192 154|r 314 0 306 157"),
        ['G'] = Parse(685, "r 41 546 283 155 0 0 0 70|r 324 546 311 155|r 41 157 265 389|r 371 274 264 272|r 41 0 284 157 69 0 0 0|r 325 0 310 157"),
        ['H'] = Parse(693, "r 50 0 265 701|r 315 274 65 154|r 380 0 263 701"),
        ['I'] = Parse(364, "r 50 0 264 701"),
        ['J'] = Parse(457, "r 15 546 165 155|r 180 546 233 155 0 0 70 0|r 148 0 265 546"),
        ['K'] = Parse(686, "r 50 519 264 182|r 50 0 264 156|t 314 519 170 182 81 0|b 484 519 189 182 0 91|b 50 307 532 212 0 105|t 50 156 519 151 0 92|b 314 78 144 78 40 0|t 458 78 159 78 0 48|b 354 0 148 78 40 0|t 502 0 163 78 0 48"),
        ['L'] = Parse(470, "r 50 546 399 155|r 50 0 265 546"),
        ['M'] = Parse(941, "r 50 411 242 290|r 637 411 254 290|r 50 386 841 25|t 292 411 345 290 87 86|b 50 0 413 386 0 90|b 463 0 428 386 76 0"),
        ['N'] = Parse(717, "r 50 414 234 287|r 50 276 617 138|r 434 0 233 276|t 284 414 383 287 140 0|b 50 0 384 276 0 131"),
        ['O'] = Parse(676, "r 41 546 298 155 0 0 0 68|r 339 546 295 155 0 0 68 0|r 41 157 264 389|r 370 157 264 389|r 41 0 298 157 68 0 0 0|r 339 0 295 157 0 68 0 0"),
        ['P'] = Parse(667, "r 50 0 264 701|r 314 274 66 154|r 314 0 66 157|r 380 0 264 147 0 74 0 0|r 380 147 264 137|r 380 284 264 144 0 0 74 0"),
        ['Q'] = Parse(709, "r 41 546 283 155 0 0 0 70|r 324 546 377 155|r 41 157 265 389|r 372 157 263 389|r 41 0 299 157 68 0 0 0|r 340 0 295 157 0 68 0 0"),
        ['R'] = Parse(686, "r 50 495 265 206|r 50 283 424 122|r 474 283 170 122 0 0 69 0|r 50 157 265 126|r 380 157 264 126|r 50 0 312 157|r 362 0 282 157 0 69 0 0|t 356 598 148 103 40 0|b 503 598 164 103 0 49|t 315 495 143 103 40 0|b 458 495 160 103 0 49|b 50 405 520 90 0 43"),
        ['S'] = Parse(677, "r 62 546 329 155|r 391 546 244 155 0 0 70 0|r 372 428 263 118|r 41 274 316 154 0 0 0 66|r 357 274 278 154 0 65 0 0|r 41 157 264 117|r 41 0 242 157 69 0 0 0|r 283 0 325 157"),
        ['T'] = Parse(624, "r 180 157 264 544|r 14 0 594 157"),
        ['U'] = Parse(683, "r 45 546 296 155 0 0 0 68|r 341 546 297 155 0 0 68 0|r 45 0 263 546|r 373 0 265 546"),
        ['V'] = Parse(637, "t 102 357 430 344 85 89|t 13 0 192 357 89 0|b 205 0 113 357 0 49|b 318 0 116 357 55 0|t 434 0 190 357 0 92"),
        ['W'] = Parse(919, "r 45 546 281 155 0 0 0 70|r 326 546 265 155|r 591 546 283 155 0 0 70 0|r 45 0 264 546|r 375 0 170 546|r 610 0 264 546"),
        ['X'] = Parse(665, "b 19 479 174 222 81 0|t 193 479 133 222 0 61|t 326 479 132 222 56 0|b 458 479 188 222 0 84|b 100 315 462 164 60 62|t 119 223 423 92 41 43|t 19 0 202 223 100 0|b 221 0 118 223 0 58|b 339 112 103 112 27 0|t 442 112 152 112 0 52|b 366 0 115 112 27 0|t 481 0 164 112 0 52"),
        ['Y'] = Parse(679, "r 36 0 263 284|r 36 284 263 144 0 0 0 74|r 88 546 280 155|r 299 274 69 154|r 368 0 264 556|r 368 556 264 145 0 0 74 0"),
        ['Z'] = Parse(657, "b 21 546 609 155 74 0|b 95 449 157 97 46 0|t 253 449 160 97 0 48|b 142 352 158 97 46 0|t 300 352 161 97 0 48|b 188 254 159 97 46 0|t 347 254 162 97 0 48|b 235 157 160 97 46 0|t 394 157 162 97 0 48|t 38 0 596 157 0 77"),
        ['0'] = Parse(676, "r 41 546 298 151 0 0 0 69|r 339 546 296 151 0 0 69 0|r 41 160 262 386|r 368 160 267 386|r 41 0 298 160 67 0 0 0|r 339 0 296 160 0 67 0 0"),
        ['1'] = Parse(410, "r 103 157 263 544|r 21 0 126 157|r 147 0 219 157 0 69 0 0"),
        ['2'] = Parse(674, "r 40 546 594 155|r 40 428 264 118|r 40 274 298 154 67 0 0 0|r 338 274 296 154 0 0 68 0|r 369 157 265 117|r 90 0 260 157|r 350 0 284 157 0 69 0 0"),
        ['3'] = Parse(568, "r 31 546 215 155|r 246 546 280 155 0 0 70 0|r 262 428 264 118|r 262 157 264 117|r 33 0 212 157|r 245 0 281 157 0 69 0 0|r 436 351 90 77 0 99 0 0|r 435 274 91 77 0 0 97 0|r 99 274 336 154"),
        ['4'] = Parse(732, "r 366 527 264 174|r 36 371 225 156 0 0 0 69|r 261 371 452 156|r 36 0 264 371|r 366 184 264 187"),
        ['5'] = Parse(684, "r 47 546 312 155|r 359 546 283 155 0 0 70 0|r 378 428 264 118|r 47 274 314 154|r 361 274 281 154 0 70 0 0|r 47 157 264 117|r 47 0 595 157"),
        ['6'] = Parse(667, "r 41 0 264 148 74 0 0 0|r 41 148 264 407|r 41 555 264 146 0 0 0 74|r 305 546 65 155|r 305 274 65 154|r 305 0 245 157|r 370 274 264 143 0 74 0 0|r 370 417 264 139|r 370 556 264 145 0 0 74 0"),
        ['7'] = Parse(674, "b 32 565 175 136 66 0|t 207 565 177 136 0 67|b 98 429 176 136 66 0|t 274 429 177 136 0 67|b 164 293 176 136 66 0|t 340 293 178 136 0 67|b 230 157 176 136 66 0|t 406 157 178 136 0 67|t 50 0 612 157 0 77"),
        ['8'] = Parse(676, "r 41 546 299 155 0 0 0 68|r 340 546 294 155 0 0 68 0|r 41 422 265 124|r 371 422 263 124|r 41 351 88 71 92 0 0 0|r 129 351 418 71|r 547 351 87 71 0 92 0 0|r 45 274 91 77 0 0 0 84|r 136 274 404 77|r 540 274 91 77 0 0 84 0|r 45 157 261 117|r 371 157 260 117|r 45 0 295 157 67 0 0 0|r 340 0 291 157 0 67 0 0"),
        ['9'] = Parse(665, "r 29 0 265 147 74 0 0 0|r 29 147 265 137|r 29 284 265 144 0 0 0 74|r 130 546 230 155|r 294 274 66 154|r 294 0 66 157|r 360 0 264 146 0 75 0 0|r 360 146 264 410|r 360 556 264 145 0 0 75 0"),
        ['-'] = Parse(289, "r 26 302 237 99"),
        ['.'] = Parse(232, "r 45 560 143 150 50 50 50 50"),
        [':'] = Parse(243, "r 50 560 143 150 50 50 50 50|r 50 256 143 151 50 50 50 50"),
        ['!'] = Parse(365, "r 50 546 265 155|r 50 0 265 495"),
        ['?'] = Parse(654, "r 50 546 248 155|r 50 428 248 67|r 50 274 296 154|r 346 274 282 154 0 0 69 0|r 365 157 263 117|r 50 0 296 157|r 346 0 282 157 0 69 0 0"),
        ['&'] = Parse(714, "r 41 546 281 155 0 0 0 70|r 322 546 379 155|r 41 392 264 154|r 370 445 264 101|r 41 237 660 155|r 41 157 264 80|r 41 0 282 157 69 0 0 0|r 323 0 146 157"),
        ['\''] = Parse(222, "r 47 -8 65 76 95 0 0 0|r 112 -8 66 76 0 95 0 0|t 81 188 57 81 7 7|t 77 174 61 14 5 0|t 49 93 119 81 27 29|t 48 68 128 25 0 9"),
        ['+'] = Parse(578, "r 221 420 136 171|r 50 283 478 137|r 221 113 136 170"),
    };

    private enum ShapeKind
    {
        /// <summary>矩形。角ごとに楕円の丸みを持てます。</summary>
        Box,

        /// <summary>下辺が広い台形。</summary>
        WideBottom,

        /// <summary>上辺が広い台形。</summary>
        WideTop,
    }

    /// <summary>
    /// 枠に収まる最大の文字サイズで名前を描きます。長い名前は、その方が大きくなるなら 2 行に折ります。
    /// </summary>
    /// <param name="parent">追加先です。文字は中央揃えで並びます。</param>
    /// <param name="outline">縁取りの太さ (px) です。0 で縁を付けません。</param>
    /// <param name="outlines">
    /// 縁の要素の受け取り先です。縁は図形どうしが重なっているので、文字を半透明で見せ続けるなら先に消してください。
    /// </param>
    public static DisplayElement AddVanillaTitle(
        this IDisplayElement parent,
        string text,
        Color color,
        float maxFontSize = 150f,
        float maxWidth = 1688f,
        float maxHeight = 203f,
        float outline = 2f,
        ICollection<DisplayElement> outlines = null)
    {
        (string[] lines, float fontSize) = Fit(text, maxFontSize, maxWidth, maxHeight);

        DisplayElement block = parent.AddColumn(Align.Center, Justify.Center);
        block.Flex.Shrink = 0f;

        foreach (string line in lines)
            AddLine(block, line, fontSize, color, outline, outlines);

        return block;
    }

    private static void AddLine(
        DisplayElement block, string line, float fontSize, Color color, float outline, ICollection<DisplayElement> outlines)
    {
        DisplayElement row = block.AddRow(Align.Center, Justify.Center).HeightPx(fontSize * LineHeight);
        row.Flex.Shrink = 0f;

        foreach ((bool isVanilla, string run) in SplitRuns(line))
        {
            if (isVanilla)
            {
                AddGlyphs(row, run, fontSize, color, outline, outlines);
                continue;
            }

            DisplayText label = row.AddLabel(
                run.Replace(' ', '\u00A0'), fontSize * FallbackScale, color, FontType.RobotoBold, FontStyle.Bold, TextAnchor.MiddleCenter, wrap: false);
            label.Flex.Shrink = 0f;

            if (outline > 0f)
                label.WithShadow(0f, 0f, outline * 2f, Color.black.WithAlpha(color.a));
        }
    }

    private static void AddGlyphs(
        DisplayElement row, string run, float fontSize, Color color, float outline, ICollection<DisplayElement> outlines)
    {
        float scale = fontSize / 1000f;
        DisplayElement canvas = row.AddElement().SizePx(Mathf.Round(Measure(run) * fontSize), Mathf.Round(CapHeight * scale));
        canvas.Flex.Shrink = 0f;

        // 縁は、全図形を少し太らせたものを先に敷いて作る。
        if (outline > 0f)
        {
            DisplayElement back = canvas.AddElement();
            back.Position.Position = Position.Absolute;
            AddRun(back, run, scale, Color.black.WithAlpha(color.a), outline);
            outlines?.Add(back);
        }

        AddRun(canvas, run, scale, color, 0f);
    }

    private static void AddRun(DisplayElement parent, string run, float scale, Color color, float grow) =>
        BakedElement.Add(
            parent,
            $"typeface|{run}|{scale}|{ColorUtility.ToHtmlStringRGBA(color)}|{grow}",
            canvas => DrawRun(canvas, run, scale, color, grow));

    private static void DrawRun(DisplayElement canvas, string run, float scale, Color color, float grow)
    {
        canvas.Position.Position = Position.Absolute;

        float x = 0f;
        foreach (char raw in run)
        {
            if (Glyphs.TryGetValue(char.ToUpperInvariant(raw), out Glyph glyph))
            {
                foreach (Shape shape in glyph.Shapes)
                    Draw(canvas, shape, x, scale, color, grow);

                x += glyph.Advance * scale;
            }
            else
            {
                x += SpaceAdvance * scale;
            }
        }
    }

    private static void Draw(DisplayElement canvas, in Shape shape, float offsetX, float scale, Color color, float grow)
    {
        // 隣の図形との間に隙間や重なりを作らないように、辺の位置を整数に揃える。
        float left = Mathf.Round(offsetX + shape.X * scale);
        float top = Mathf.Round(shape.Y * scale);
        float width = Mathf.Round(offsetX + (shape.X + shape.Width) * scale) - left + grow * 2f;
        float height = Mathf.Round((shape.Y + shape.Height) * scale) - top + grow * 2f;
        left -= grow;
        top -= grow;

        DisplayElement element = canvas.AddElement();
        element.Position.Position = Position.Absolute;
        element.Position.Left = Length.Pixels(left);

        if (shape.Kind == ShapeKind.Box)
        {
            element.Position.Top = Length.Pixels(top);
            element.SizePx(width, height).Background(color);

            if (shape.Corners is not { } corners)
                return;

            // UI Toolkit は割合を幅と高さへ別々に掛けるので、横長の丸みになる。字形はそれに合わせて割ってある。
            element.Border.TopLeftRadius = Length.Percent(corners[0]);
            element.Border.TopRightRadius = Length.Percent(corners[1]);
            element.Border.BottomRightRadius = Length.Percent(corners[2]);
            element.Border.BottomLeftRadius = Length.Percent(corners[3]);
            return;
        }

        // 台形は枠線の合わせ目で作る。枠線は要素の半分の太さまでしか描かれないので、高さを倍にして片側だけ使う。
        // 太さは画面のピクセルに切り捨てられる。等倍でない解像度でも隣と離れないように、その分だけ余らせる。
        bool wideBottom = shape.Kind == ShapeKind.WideBottom;
        float bottom = top + height;
        height += BorderSlack;
        element.Position.Top = Length.Pixels(wideBottom ? bottom - height * 2f : top);
        element.SizePx(width, height * 2f);

        Color clear = color.WithAlpha(0f);
        element.Border.LeftWidth = shape.SlantLeft * scale;
        element.Border.RightWidth = shape.SlantRight * scale;
        element.Border.LeftColor = clear;
        element.Border.RightColor = clear;

        if (wideBottom)
        {
            element.Border.BottomWidth = height;
            element.Border.BottomColor = color;
        }
        else
        {
            element.Border.TopWidth = height;
            element.Border.TopColor = color;
        }
    }

    private static (string[] Lines, float FontSize) Fit(string text, float maxFontSize, float maxWidth, float maxHeight)
    {
        text = text.Trim();
        float single = Mathf.Min(maxFontSize, maxWidth / Mathf.Max(0.01f, Measure(text)));

        string[] best = [text];
        float bestSize = single;
        float bestWidth = float.MaxValue;

        for (int i = text.IndexOf(' '); i > 0; i = text.IndexOf(' ', i + 1))
        {
            string[] lines = [text.Substring(0, i), text.Substring(i + 1)];
            float width = lines.Max(Measure);
            float size = Mathf.Min(maxFontSize, maxHeight / (2f * LineHeight), maxWidth / width);

            // 同じ大きさになるなら、2 行の長さが揃う折り方を選ぶ。
            if (size > bestSize || size == bestSize && width < bestWidth && best.Length == 2)
                (best, bestSize, bestWidth) = (lines, size, width);
        }

        return (best, Mathf.Floor(bestSize));
    }

    /// <summary>1 行の幅を em で返します。収録外の文字の幅は見積もりです。</summary>
    private static float Measure(string text)
    {
        float width = 0f;
        foreach ((bool isVanilla, string run) in SplitRuns(text))
        {
            foreach (char c in run)
            {
                if (isVanilla)
                    width += (Glyphs.TryGetValue(char.ToUpperInvariant(c), out Glyph glyph) ? glyph.Advance : SpaceAdvance) / 1000f;
                else
                    width += (c < 0x2E80 ? 0.6f : 1.06f) * FallbackScale;
            }
        }

        return width;
    }

    /// <summary>収録済みの文字と、それ以外の文字のまとまりに分けます。空白は直前のまとまりに付きます。</summary>
    private static List<(bool IsVanilla, string Text)> SplitRuns(string text)
    {
        List<(bool, string)> runs = [];
        int start = 0;
        bool? current = null;

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ')
                continue;

            bool isVanilla = Glyphs.ContainsKey(char.ToUpperInvariant(text[i]));
            if (current is { } previous && previous != isVanilla)
            {
                runs.Add((previous, text.Substring(start, i - start)));
                start = i;
            }

            current = isVanilla;
        }

        if (current is { } last)
            runs.Add((last, text.Substring(start)));

        return runs;
    }

    private static Glyph Parse(float advance, string shapes) =>
        new(advance, [.. shapes.Split('|').Select(ParseShape)]);

    /// <summary>
    /// <c>r x y 幅 高さ [左上 右上 右下 左下]</c> は矩形と角の丸み (%)、<c>b|t x y 幅 高さ 左 右</c> は下広がり・上広がりの台形と傾きです。
    /// </summary>
    /// <summary>
    /// <c>r x y 幅 高さ [左上 右上 右下 左下]</c> は矩形と角の丸み (%)、<c>b|t x y 幅 高さ 左 右</c> は下広がり・上広がりの台形と傾きです。
    /// </summary>
    private static Shape ParseShape(string source)
    {
        string[] parts = source.Split(' ');
        float[] v = [.. parts.Skip(1).Select(float.Parse)];

        if (parts[0] != "r")
            return new Shape(parts[0] == "b" ? ShapeKind.WideBottom : ShapeKind.WideTop, v[0], v[1], v[2], v[3], v[4], v[5], null);

        return new Shape(ShapeKind.Box, v[0], v[1], v[2], v[3], 0f, 0f, v.Length > 4 ? [.. v.Skip(4)] : null);
    }

    private sealed class Glyph(float advance, Shape[] shapes)
    {
        public float Advance { get; } = advance;

        public Shape[] Shapes { get; } = shapes;
    }

    private readonly struct Shape(
        ShapeKind kind, float x, float y, float width, float height, float slantLeft, float slantRight, float[] corners)
    {
        public ShapeKind Kind { get; } = kind;
        public float X { get; } = x;
        public float Y { get; } = y;
        public float Width { get; } = width;
        public float Height { get; } = height;

        /// <summary>台形の、左右それぞれの傾きの幅です。</summary>
        public float SlantLeft { get; } = slantLeft;
        public float SlantRight { get; } = slantRight;

        /// <summary>左上・右上・右下・左下の丸みです (要素の大きさに対する %)。</summary>
        public float[] Corners { get; } = corners;
    }
}
