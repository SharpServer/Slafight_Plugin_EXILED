using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.API.Features;

public enum CustomInfoUnitNameMode
{
    Native,
    Inline,
    Hidden
}

public sealed class CustomInfoDisplayOptions
{
    public const string CustomInfoToken = "%custominfo%";
    public const string CustomNameToken = "%customname%";
    public const string RoleNameToken = "%rolename%";
    public const string UnitNameToken = "%unitname%";

    /// <summary>
    /// 部隊システムが差し込む行です。<see cref="CustomInfoDisplay.ExtraInfoProvider"/> が中身を返します。
    /// </summary>
    public const string ExtraInfoToken = "%extrainfo%";

    public static readonly CustomInfoDisplayOptions Default = new();

    /// <summary>
    /// 表示順です。既定は 名前 → 役職 → 追加情報 です。
    /// </summary>
    public string Order { get; set; } = CustomNameToken + RoleNameToken + ExtraInfoToken;
    public bool ShowCustomName { get; set; } = true;
    public bool ShowRoleName { get; set; } = true;
    public string? RoleNameOverride { get; set; }
    public CustomInfoUnitNameMode UnitNameMode { get; set; } = CustomInfoUnitNameMode.Native;

    /// <summary>
    /// バニラの階級表示 (GiveOrders / FollowOrders / SameRank) を出すかどうか。既定は true。
    /// </summary>
    public bool ShowPowerStatus { get; set; } = true;

    public CustomInfoDisplayOptions Clone()
        => new()
        {
            Order = Order,
            ShowCustomName = ShowCustomName,
            ShowRoleName = ShowRoleName,
            RoleNameOverride = RoleNameOverride,
            UnitNameMode = UnitNameMode,
            ShowPowerStatus = ShowPowerStatus
        };
}

public static class CustomInfoDisplay
{
    private const string EmptyColorTag = "<color=#FFFFFF></color>";
    // バニラ Misc.PlayerCustomInfoRegex で弾かれる文字（絵文字・装飾記号・タグ文字等）を名札用ニックネームから除去する。
    private static readonly Regex UnsupportedCustomNameChars =
        new(@"[^\p{L}\p{P}\p{Sc}\p{N} ^=+|~`\n]", RegexOptions.Compiled);
    // 切断後に同じ Player.Id が再利用されても、前の人の名札を引き継がない。
    private static readonly ConditionalWeakTable<Player, DisplayState> States = new();

    /// <summary>
    /// <see cref="CustomInfoDisplayOptions.ExtraInfoToken"/> の中身を返します。null ならその行は出ません。
    /// </summary>
    public static Func<Player, string>? ExtraInfoProvider { get; set; }

    /// <summary>
    /// まだ名札を管理していないプレイヤーを既定の見た目で管理下に置きます。管理済みなら何もしません。
    /// </summary>
    public static void EnsureTracked(Player player, CustomInfoDisplayOptions? options = null)
    {
        if (player == null || States.TryGetValue(player, out _))
            return;

        options ??= CustomInfoDisplayOptions.Default;
        States.Add(player, new DisplayState(null, options.Clone(), true));
        Render(player, null, options);
    }

    public static void Apply(Player player, string? customInfo, CustomInfoDisplayOptions? options = null)
    {
        if (player == null)
            return;

        options ??= CustomInfoDisplayOptions.Default;
        States.Remove(player);
        States.Add(player, new DisplayState(customInfo, options.Clone(), false));
        Render(player, customInfo, options);
    }

    public static void Refresh(Player player)
    {
        if (player == null)
            return;

        if (States.TryGetValue(player, out var state))
            Render(player, state.CustomInfo, state.Options);
    }

    /// <summary>部隊表示のためだけに追加した名札を外し、既存の役職の名札は残す。</summary>
    internal static void ReleaseTracking(Player player)
    {
        if (player == null || !States.TryGetValue(player, out var state)) return;
        if (state.IsFallback)
            Clear(player);
        else
            Render(player, state.CustomInfo, state.Options);
    }

    public static string? GetAssignedCustomInfo(Player player)
        => player != null && States.TryGetValue(player, out var state)
            ? state.CustomInfo
            : player?.CustomInfo;

    private static void Render(Player player, string? customInfo, CustomInfoDisplayOptions options)
    {
        string roleReplacement = ProcessText(
            CustomSeason.Current.LocalizeScpText(ResolveRoleName(player, customInfo, options)));
        string customName = ProcessCustomNameText(GetCustomName(player));
        string unitName = ProcessText(Scp953DisguiseHelper.GetApparentUnitName(player));
        string extraInfo = ProcessText(ResolveExtraInfo(player));
        bool hasForceLine = !string.IsNullOrWhiteSpace(extraInfo) &&
                            options.Order.Contains(CustomInfoDisplayOptions.ExtraInfoToken);

        var replacements = new Dictionary<string, string>
        {
            [CustomInfoDisplayOptions.CustomInfoToken] = BuildLine(roleReplacement),
            [CustomInfoDisplayOptions.CustomNameToken] = options.ShowCustomName ? BuildLine(customName) : string.Empty,
            [CustomInfoDisplayOptions.RoleNameToken] = options.ShowRoleName ? BuildLine(roleReplacement) : string.Empty,
            [CustomInfoDisplayOptions.UnitNameToken] = options.UnitNameMode == CustomInfoUnitNameMode.Inline ? BuildLine(unitName) : string.Empty,
            [CustomInfoDisplayOptions.ExtraInfoToken] = BuildLine(extraInfo)
        };

        string rendered = replacements.Aggregate(
            EmptyColorTag + options.Order,
            (current, kvp) => current.Replace(kvp.Key, kvp.Value));

        player.CustomInfo = rendered.TrimEnd('\n', '\r');
        // 本体は空の部隊名にも括弧を付ける。分隊・単独の表示中は元の出撃隊名も重ねない。
        ApplyInfoArea(player, options, !string.IsNullOrWhiteSpace(unitName), hasForceLine);
    }

    /// <summary>
    /// 追加情報を解決します。提供側が落ちても名札全体を巻き添えにしません。
    /// </summary>
    private static string? ResolveExtraInfo(Player player)
    {
        if (ExtraInfoProvider is not { } provider)
            return null;

        try
        {
            return provider(player);
        }
        catch
        {
            return null;
        }
    }

    public static void Clear(Player player)
    {
        if (player == null)
            return;

        player.CustomInfo = null;
        States.Remove(player);
        player.InfoArea |= PlayerInfoArea.Nickname;
        player.InfoArea |= PlayerInfoArea.Badge;
        player.InfoArea |= PlayerInfoArea.CustomInfo;
        if (string.IsNullOrWhiteSpace(Scp953DisguiseHelper.GetApparentUnitName(player)))
            player.InfoArea &= ~PlayerInfoArea.UnitName;
        else
            player.InfoArea |= PlayerInfoArea.UnitName;
        player.InfoArea |= PlayerInfoArea.PowerStatus;
        player.InfoArea |= PlayerInfoArea.Role;
    }

    private static void ApplyInfoArea(Player player, CustomInfoDisplayOptions options, bool hasUnitName, bool hasForceLine)
    {
        player.InfoArea |= PlayerInfoArea.CustomInfo;
        player.InfoArea &= ~PlayerInfoArea.Nickname;
        player.InfoArea &= ~PlayerInfoArea.Role;

        if (options.UnitNameMode == CustomInfoUnitNameMode.Native && hasUnitName && !hasForceLine)
            player.InfoArea |= PlayerInfoArea.UnitName;
        else
            player.InfoArea &= ~PlayerInfoArea.UnitName;

        if (options.ShowPowerStatus && !hasForceLine)
            player.InfoArea |= PlayerInfoArea.PowerStatus;
        else
            player.InfoArea &= ~PlayerInfoArea.PowerStatus;
    }

    private static string GetCustomName(Player player)
        => Scp953DisguiseHelper.GetApparentCustomName(player);

    private static string GetRoleName(Player player)
        => Scp953DisguiseHelper.GetApparentRoleName(player);

    /// <summary>
    /// 名札の役職行を決めます。変装中の SCP-953 だけは、役職が固定で持つ <c>CustomInfo</c> ではなく
    /// 現在の変装先を名乗ります。ここで変装を優先しないと、変装しても名札に SCP-953 が残って正体が漏れます。
    /// </summary>
    private static string ResolveRoleName(Player player, string? customInfo, CustomInfoDisplayOptions options)
    {
        if (Scp953DisguiseHelper.TryGetDisguise(player, out _))
            return GetRoleName(player);

        return options.RoleNameOverride ?? customInfo ?? GetRoleName(player);
    }

    private static string ProcessText(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : text.Replace("[br]", "\n");

    private static string ProcessCustomNameText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string normalized = ProcessText(text).Replace('[', '|').Replace(']', '|');
        return UnsupportedCustomNameChars.Replace(normalized, string.Empty);
    }

    private static string BuildLine(string text)
        => string.IsNullOrEmpty(text) ? string.Empty : text + "\n";

    private sealed class DisplayState
    {
        public DisplayState(string? customInfo, CustomInfoDisplayOptions options, bool isFallback)
        {
            CustomInfo = customInfo;
            Options = options;
            IsFallback = isFallback;
        }

        public bool IsFallback { get; }
        public string? CustomInfo { get; }
        public CustomInfoDisplayOptions Options { get; }
    }
}
