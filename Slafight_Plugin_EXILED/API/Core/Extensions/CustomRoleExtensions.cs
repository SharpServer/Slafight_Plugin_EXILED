using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Extensions;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Core.Extensions;

/// <summary>
/// プレイヤーからカスタム役職を引く拡張です。
/// </summary>
public static class CustomRoleExtensions
{

    /// <summary>
    /// 表示に使う役職名です。カスタム役職があればその名前、無ければバニラ役職の正式名。
    /// </summary>
    public static string GetRoleName(this Player player)
    {
        if (!player.IsSafePlayer()) return string.Empty;

        return CustomRole.Of(player)?.Name ?? player.Role.Type.GetFullName();
    }

    /// <summary>
    /// 陣営定義の色を巻いた役職名です。陣営未定義ならバニラ色を使います。カスタム役職があれば <see cref="CustomRole.HudLabel"/> をそのまま使います。
    /// </summary>
    public static string GetColoredRoleName(this Player player)
    {
        if (!player.IsSafePlayer()) return string.Empty;

        if (CustomRole.Of(player) is { } role)
            return role.HudLabel;

        string name = player.Role.Type.GetFullName();
        if (CustomTeam.Of(player) is { } team)
            return team.Colorize(name);

        string color = ColorUtility.ToHtmlStringRGB(player.Role.Type.GetColor());
        return $"<color=#{color}>{name}</color>";
    }

    /// <summary>
    /// 役職インスタンスの持ち主を、まだ有効なものだけ返します。
    /// </summary>
    public static IEnumerable<Player> Owners(this IEnumerable<CustomRole> roles) =>
        roles is null
            ? []
            : roles.Select(role => role.Player).Where(player => player.IsSafePlayer());
}
