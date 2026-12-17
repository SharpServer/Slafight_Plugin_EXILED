using UnityEngine;

namespace Slafight_Plugin_EXILED.Extensions;

/// <summary>
/// 色と HTML カラーコードの変換です。2 色の補間は Unity の <see cref="Color.Lerp"/> を使ってください。
/// </summary>
public static class ColorExtensions
{
    /// <summary>
    /// HTML のカラーコード (<c>#RRGGBB</c>・<c>#RRGGBBAA</c>・色名など) を色に変換します。解釈できなければ透明。
    /// </summary>
    public static Color32 FromHex(this string html)
    {
        if (string.IsNullOrEmpty(html))
            return Color.clear;

        string code = html[0] == '#' ? html : "#" + html;

        return ColorUtility.TryParseHtmlString(code, out Color color) ? color : Color.clear;
    }

    /// <summary>
    /// <c>#RRGGBB</c> 形式のカラーコードにします。
    /// </summary>
    public static string ToHex(this Color32 color)
    {
        return $"#{color.r:X2}{color.g:X2}{color.b:X2}";
    }

    /// <summary>
    /// <c>#RRGGBBAA</c> 形式のカラーコードにします。
    /// </summary>
    public static string ToHexWithAlpha(this Color32 color)
    {
        return $"#{color.r:X2}{color.g:X2}{color.b:X2}{color.a:X2}";
    }

    /// <summary>
    /// 0〜1 の値を、青→緑 (<paramref name="redToGreen"/> なら赤→緑) のグラデーション色にします。
    /// </summary>
    public static Color32 ToGradientColor(float value, bool redToGreen = false)
    {
        value = Mathf.Clamp01(value);

        byte red = (byte)(redToGreen ? Mathf.RoundToInt(255 * (1f - value)) : 0);
        byte green = (byte)Mathf.RoundToInt(255 * value);
        byte blue = (byte)(redToGreen ? 0 : Mathf.RoundToInt(255 * (1f - value)));

        return new Color32(red, green, blue, 255);
    }
}
