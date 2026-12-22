using System.Linq;
using System.Text.RegularExpressions;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// 役職が C.A.S.S.I.E にどう呼ばれるかの設定です。<see cref="CustomRole.Cassie"/> で返します。
/// </summary>
/// <remarks>季節の呼び替え (<see cref="CustomSeason"/>) は放送するときに掛かるので、ここには素の名前を書きます。</remarks>
/// <param name="Reading">読み上げる名前です ("SCP 0 3 5")。</param>
/// <param name="Subtitle">字幕に出す名前です ("SCP-035")。</param>
public sealed record RoleCassie(string Reading, string Subtitle)
{
    private static readonly Regex ScpNumber = new(@"^SCP-?(\d+)(?!\d|-\d)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>字幕の名前に付ける色です。null なら陣営の色を使います。</summary>
    public string Color { get; init; }

    /// <summary>
    /// "SCP-035" 形式の名前から作ります。後ろに付いた補足 ("(覚醒)" など) は呼びません。
    /// SCP 番号でないものと、SCP-049-2 のような枝番は null。
    /// </summary>
    public static RoleCassie FromScpName(string name)
    {
        Match match = ScpNumber.Match(name ?? string.Empty);

        return match.Success
            ? new RoleCassie($"SCP {string.Join(" ", match.Groups[1].Value.Select(digit => digit.ToString()))}", $"SCP-{match.Groups[1].Value}")
            : null;
    }
}
