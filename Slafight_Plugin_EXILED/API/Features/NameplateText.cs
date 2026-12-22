#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// 名札 (CustomInfo) に載せる文字を、本体の検証を必ず通る形に整えます。
/// </summary>
/// <remarks>
/// 使えない文字・タグ・色が 1 つでも混ざると、クライアントは名札全体のタグを効かせず、そのまま文字として出します。
/// プレイヤーが決めた名前も混ざるので、名札へ入れる前に必ずここを通します。
/// </remarks>
public static class NameplateText
{
    private static readonly Regex Tag = new(
        @"<(?<close>/)?(?<name>color|size|b|i|#[0-9a-f]{6}(?:[0-9a-f]{2})?)(?:=(?<value>[^<>]*))?>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Unsupported = new(@"[^\p{L}\p{P}\p{Sc}\p{N} ^=+|~`\n]", RegexOptions.Compiled);

    private static readonly (string Hex, Color32 Color)[] Palette =
    [
        .. Misc.AcceptedColours.Select(hex => ("#" + hex, ParseHex(hex)))
    ];

    /// <summary>
    /// 使えるタグは残し、使えない文字とタグを取り除きます。色は許可された中で最も近いものへ寄せます。
    /// </summary>
    /// <param name="allowSize">文字の大きさを変えるタグを残すか。プレイヤーが決める名前では false にします。</param>
    public static string Sanitize(string? text, bool allowSize = true)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        string source = text!.Replace("[br]", "\n").Replace("\\u003c", "<").Replace("\\u003e", ">");
        StringBuilder result = new(source.Length);
        List<string> open = [];
        int position = 0;

        foreach (Match match in Tag.Matches(source))
        {
            result.Append(Plain(source.Substring(position, match.Index - position)));
            position = match.Index + match.Length;

            string name = match.Groups["name"].Value.ToLowerInvariant();
            string value = match.Groups["value"].Value.Trim('"', ' ');

            if (name[0] == '#')
            {
                value = name;
                name = "color";
            }

            if (match.Groups["close"].Success)
            {
                if (!open.Contains(name)) continue;

                // 入れ子が崩れていても、開いた順に閉じて釣り合わせる。
                string closed;
                do
                {
                    closed = open[open.Count - 1];
                    open.RemoveAt(open.Count - 1);
                    result.Append("</").Append(closed).Append('>');
                }
                while (closed != name);

                continue;
            }

            string? opening = name switch
            {
                "color" => ColorUtility.TryParseHtmlString(value, out Color color) ? $"<color={NearestColor(color)}>" : null,
                "size" => allowSize && value.Length > 0 && value.All(c => char.IsDigit(c) || c is '%' or '.') ? $"<size={value}>" : null,
                _ => $"<{name}>",
            };

            if (opening is null) continue;

            result.Append(opening);
            open.Add(name);
        }

        result.Append(Plain(source.Substring(position)));

        for (int i = open.Count - 1; i >= 0; i--)
            result.Append("</").Append(open[i]).Append('>');

        return result.ToString();
    }

    /// <summary>タグを含まない文字列として整えます。角括弧と山括弧は、見た目の近い使える記号に替えます。</summary>
    public static string Plain(string text) => Unsupported.Replace(
        text.Replace('[', '［').Replace(']', '］').Replace('<', '‹').Replace('>', '›').Replace('＜', '‹').Replace('＞', '›'),
        string.Empty);

    private static string NearestColor(Color32 color) =>
        Palette.OrderBy(entry => Square(entry.Color.r - color.r) + Square(entry.Color.g - color.g) + Square(entry.Color.b - color.b)).First().Hex;

    private static int Square(int value) => value * value;

    private static Color32 ParseHex(string hex)
    {
        int rgb = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }
}
