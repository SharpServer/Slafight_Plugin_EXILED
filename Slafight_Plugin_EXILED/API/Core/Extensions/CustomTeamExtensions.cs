using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.API.Core.Extensions;

/// <summary>
/// プレイヤーから陣営を引く拡張です。陣営インスタンスが null でも落ちません。
/// </summary>
public static class CustomTeamExtensions
{
    private const string DefaultColor = "#FFFFFF";

    /// <summary>
    /// <typeparamref name="T"/> に属しているかどうか。
    /// </summary>
    public static bool IsInTeam<T>(this Player player) where T : CustomTeam, new() =>
        CustomTeam.Get<T>().Includes(player);

    /// <summary>
    /// 指定した陣営に属しているかどうか。<paramref name="team"/> が null なら false。
    /// </summary>
    public static bool IsInTeam(this Player player, CustomTeam team) => team is not null && team.Includes(player);

    /// <summary>
    /// 2 人が勝敗判定上おなじ側かどうか。どちらかが陣営を持たなければゲーム本体の陣営で判定します。
    /// </summary>
    public static bool IsAllyOf(this Player player, Player other) => CustomTeam.AreAllies(player, other);

    /// <summary>
    /// 2 人が敵対しているかどうか。自分自身は敵になりません。
    /// </summary>
    public static bool IsEnemyOf(this Player player, Player other)
    {
        if (!player.IsSafePlayer() || !other.IsSafePlayer()) return false;
        if (ReferenceEquals(player, other)) return false;

        return !CustomTeam.AreAllies(player, other);
    }

    /// <summary>
    /// 勝敗判定上おなじ側にいる生存プレイヤーです。既定では自分を含みません。
    /// </summary>
    public static IEnumerable<Player> GetAllies(this Player player, bool includeSelf = false)
    {
        if (!player.IsSafePlayer()) return [];

        return Player.List.Where(other =>
            other.IsSafePlayer() &&
            other.IsAlive &&
            (includeSelf || !ReferenceEquals(other, player)) &&
            CustomTeam.AreAllies(player, other));
    }

    /// <summary>
    /// 敵対している生存プレイヤーです。
    /// </summary>
    public static IEnumerable<Player> GetEnemies(this Player player)
    {
        if (!player.IsSafePlayer()) return [];

        return Player.List.Where(other => other.IsAlive && player.IsEnemyOf(other));
    }

    /// <summary>
    /// 陣営の表示色です。陣営が null でも白を返します。
    /// </summary>
    private static string ColorOrDefault(this CustomTeam team) => team?.Color ?? DefaultColor;

    /// <summary>
    /// 陣営色で文字列を巻きます。陣営が null なら白で巻きます。
    /// </summary>
    public static string Colorize(this CustomTeam team, string text) =>
        $"<color={team.ColorOrDefault()}>{text}</color>";

    /// <summary>
    /// この陣営の生存者が持っているカスタム役職です。バニラ役職の生存者は含みません。
    /// </summary>
    public static IEnumerable<CustomRole> GetRoles(this CustomTeam team) =>
        team is null
            ? []
            : team.Members.Select(CustomRole.Of).Where(role => role is not null);

    /// <summary>
    /// この陣営の生存者のうち <typeparamref name="T"/> の役職を持っている者です。
    /// </summary>
    public static IEnumerable<T> GetRoles<T>(this CustomTeam team) where T : CustomRole =>
        team.GetRoles().OfType<T>();

}
