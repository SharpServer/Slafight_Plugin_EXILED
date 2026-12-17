using System.Text.RegularExpressions;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Core.Structs;

/// <summary>
/// スポーン時に画面中央へ出す役職紹介です。バニラの「YOU ARE / ロール名 / 説明」をこの内容で置き換えます。
/// </summary>
/// <remarks>表示は <see cref="RoleIntroScreen"/> が行います。</remarks>
public sealed record RoleIntro
{
    private static readonly Regex ColorTag = new("<color=\"?(#[0-9a-fA-F]{6,8}|[a-zA-Z]+)\"?>", RegexOptions.Compiled);

    /// <summary>役職名の上に出す小さな見出しです。</summary>
    public string Header { get; init; } = "YOU ARE";

    /// <summary>中央に大きく出す役職名です。英数字はバニラと同じ書体になります。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>役職名の色です。</summary>
    public Color Color { get; init; } = Color.white;

    /// <summary>役職名の下に出す説明です。リッチテキストと改行が使えます。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>鳴らす音の ServerContents 基準のパスです。null なら鳴らしません。</summary>
    public string Sound { get; init; } = AudioPaths.System.SpawnBell;

    /// <summary>音量です。既定はバニラのスポーンベルと同じ大きさです。</summary>
    /// <remarks>バニラの値は 0.35。スピーカーはモノラルなので同じ値だと 0.7 倍の大きさになり、その分を足してある。</remarks>
    public float Volume { get; init; } = 0.5f;

    /// <summary>
    /// 役職の表示名と陣営色から作ります。名前に色タグが付いていれば、その色を優先します。
    /// </summary>
    public static RoleIntro Create(string name, string teamColor, string description)
    {
        Match colorTag = ColorTag.Match(name);
        string colorCode = colorTag.Success ? colorTag.Groups[1].Value : teamColor;

        return new RoleIntro
        {
            Name = CustomSeason.Current.LocalizeScpText(name).RemoveUnityRichTextTag(),
            Color = ColorUtility.TryParseHtmlString(colorCode, out Color color) ? color : Color.white,
            Description = description,
        };
    }
}
