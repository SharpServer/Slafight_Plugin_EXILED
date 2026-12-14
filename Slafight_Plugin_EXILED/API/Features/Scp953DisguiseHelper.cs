#nullable enable
using Exiled.API.Extensions;
using Exiled.API.Features;
using PlayerRoles;
using PlayerRoles.PlayableScps.Scp953;
using PlayerRoles.PlayableScps.Scp953.Disguises;
using Respawning.NamingRules;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Scp953VanillaRole = PlayerRoles.PlayableScps.Scp953.Scp953Role;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// SCP-953 の変装状態を読み取り、表示層 (Appearance) 向けの偽装情報だけを提供します。
/// </summary>
/// <remarks>
/// <b>偽装ルール (Appearance vs Logic 分離):</b>
/// <list type="bullet">
///   <item>
///     <description><b>表示層 (他者向け UI / 名札 / 分隊 HUD の見せかけ人数・編成):</b>
///     SCP-953 が変装している間は <see cref="Scp953DisguiseInfo"/> の役職・陣営・ニックネーム・ユニット番号を使う。</description>
///   </item>
///   <item>
///     <description><b>本人向け HUD および SCP 味方向け表示:</b>
///     本来の <see cref="RoleTypeId.Scp953"/> / <see cref="Team.SCPs"/> を維持する。</description>
///   </item>
///   <item>
///     <description><b>ロジック層 (勝敗・CustomTeam.Of / AreAllies・FF・隊バフ・指揮権・部隊通信/ラジオ・貢献度・SCP 残数):</b>
///     常に本来の <see cref="RoleTypeId.Scp953"/> / <see cref="Team.SCPs"/> を使い、本ヘルパーを参照しない。</description>
///   </item>
/// </list>
/// </remarks>
public static class Scp953DisguiseHelper
{
    /// <summary>
    /// SCP-953 が有効な役職変装中 (RevealForm 以外) のとき、その変装情報を返します。
    /// </summary>
    public static bool TryGetDisguise(Player? player, out Scp953DisguiseInfo info)
    {
        info = default;

        if (player is null || !player.IsSafePlayer() || !player.IsAlive)
            return false;

        if (player.ReferenceHub?.roleManager?.CurrentRole is not Scp953VanillaRole scp953Role || scp953Role.Pooled)
            return false;

        Scp953DisguiseController? controller = scp953Role._disguiseController;
        if (controller is null &&
            (scp953Role.SubroutineModule is null ||
             !scp953Role.SubroutineModule.TryGetSubroutine(out controller) ||
             controller is null))
            return false;

        if (controller.CurrentDisguise is not Scp953RoleDisguise roleDisguise ||
            roleDisguise is Scp953RevealForm)
            return false;

        RoleTypeId targetRole = roleDisguise.TargetRole;
        if (targetRole is RoleTypeId.None or RoleTypeId.Scp953)
            return false;

        string roleName = roleDisguise.DisplayName;
        if (string.IsNullOrEmpty(roleName))
            roleName = targetRole.GetFullName();

        string nickname = controller.HasStolenNickname && !string.IsNullOrWhiteSpace(controller.CurrentNickname)
            ? controller.CurrentNickname
            : (!string.IsNullOrWhiteSpace(player.CustomName) ? player.CustomName : player.Nickname ?? string.Empty);

        Team targetTeam = PlayerRolesUtils.GetTeam(targetRole);

        // 部隊名は財団 (MTF) しか命名規則を持たない。Chaos などは本物の役職でも部隊名を出さない。
        string unitName = controller.HasStolenUnitId
            ? NamingRulesManager.ClientFetchReceived(targetTeam, controller.StolenUnitId)
            : string.Empty;

        info = new Scp953DisguiseInfo(
            targetRole,
            targetTeam,
            targetTeam.GetFaction(),
            roleName,
            nickname,
            controller.HasStolenNickname,
            controller.HasStolenUnitId,
            controller.StolenUnitId,
            unitName,
            roleDisguise.PrimaryColor);

        return true;
    }

    /// <summary>
    /// 他者向け表示に使う役職型を返します。変装中の SCP-953 なら変装先、それ以外は本来の役職です。
    /// </summary>
    public static RoleTypeId GetApparentRole(Player? player)
    {
        if (TryGetDisguise(player, out Scp953DisguiseInfo info))
            return info.TargetRole;

        return player?.Role?.Type ?? RoleTypeId.None;
    }

    /// <summary>
    /// 他者向け表示に使う陣営を返します。変装中の SCP-953 なら変装先、それ以外は本来の陣営です。
    /// </summary>
    public static Team GetApparentTeam(Player? player)
    {
        if (TryGetDisguise(player, out Scp953DisguiseInfo info))
            return info.TargetTeam;

        return player?.Role?.Team ?? Team.Dead;
    }

    /// <summary>
    /// 他者向け名札に使う表示名 (カスタム名/盗用名) を返します。
    /// </summary>
    public static string GetApparentCustomName(Player? player)
    {
        if (player is null)
            return string.Empty;

        if (TryGetDisguise(player, out Scp953DisguiseInfo info))
            return info.Nickname;

        if (!string.IsNullOrWhiteSpace(player.CustomName))
            return player.CustomName;

        return player.Nickname ?? string.Empty;
    }

    /// <summary>
    /// 他者向け名札に使う役職名を返します。
    /// </summary>
    public static string GetApparentRoleName(Player? player)
    {
        if (player?.Role is null)
            return string.Empty;

        if (TryGetDisguise(player, out Scp953DisguiseInfo info))
            return info.DisplayName;

        return player.Role.Name ?? player.Role.Type.ToString();
    }

    /// <summary>
    /// 他者向け名札に使うユニット名を返します。
    /// </summary>
    public static string GetApparentUnitName(Player? player)
    {
        if (player is null)
            return string.Empty;

        if (TryGetDisguise(player, out Scp953DisguiseInfo info))
            return info.UnitName;

        return player.UnitName ?? string.Empty;
    }
}

/// <summary>
/// 変装中の SCP-953 が他者へ見せる外観情報のスナップショットです。
/// </summary>
public readonly struct Scp953DisguiseInfo
{
    public Scp953DisguiseInfo(
        RoleTypeId targetRole,
        Team targetTeam,
        Faction targetFaction,
        string displayName,
        string nickname,
        bool hasStolenNickname,
        bool hasStolenUnitId,
        byte stolenUnitId,
        string unitName,
        Color primaryColor)
    {
        TargetRole = targetRole;
        TargetTeam = targetTeam;
        TargetFaction = targetFaction;
        DisplayName = displayName;
        Nickname = nickname;
        HasStolenNickname = hasStolenNickname;
        HasStolenUnitId = hasStolenUnitId;
        StolenUnitId = stolenUnitId;
        UnitName = unitName;
        PrimaryColor = primaryColor;
    }

    public RoleTypeId TargetRole { get; }
    public Team TargetTeam { get; }
    public Faction TargetFaction { get; }
    public string DisplayName { get; }
    public string Nickname { get; }
    public bool HasStolenNickname { get; }
    public bool HasStolenUnitId { get; }
    public byte StolenUnitId { get; }
    public string UnitName { get; }
    public Color PrimaryColor { get; }
}
