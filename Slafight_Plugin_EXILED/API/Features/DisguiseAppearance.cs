#nullable enable
using Exiled.API.Extensions;
using Exiled.API.Features;
using PlayerRoles;
using PlayerRoles.PlayableScps.Scp3114;
using Respawning.NamingRules;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>他者向け表示専用。実所属・勝敗・バフの判定には使わない。</summary>
internal static class DisguiseAppearance
{
    // 既存の公開 API と同じスナップショットを使う。
    public static bool TryGetDisguise(Player? player, out Scp953DisguiseInfo info)
    {
        info = default;
        if (player is null || !player.IsSafePlayer() || !player.IsAlive)
            return false;

        RoleTypeId target;
        string nickname;
        byte unit = 0;
        bool stolen = false;
        switch (player.Role.Type)
        {
            case RoleTypeId.Scp953:
                return Scp953DisguiseHelper.TryGetDisguise(player, out info);
            case RoleTypeId.Scp3114:
                if (player.ReferenceHub.roleManager.CurrentRole is not Scp3114Role { Pooled: false } skeleton ||
                    skeleton._identity == null || !skeleton.Disguised || skeleton.CurIdentity.Ragdoll == null)
                    return false;

                target = skeleton.CurIdentity.StolenRole;
                nickname = skeleton.CurIdentity.Ragdoll.Info.Nickname;
                unit = skeleton.CurIdentity.UnitNameId;
                stolen = true;
                break;
            case RoleTypeId.ChaosConscript when CustomRole.Of(player) is ChaosUndercoverAgent:
                if (!CuaSpyKit.HasControlledAppearance(player))
                    target = RoleTypeId.FacilityGuard;
                else if (!CuaSpyKit.TryGetActiveDisguise(player, out target))
                    return false;

                nickname = string.IsNullOrWhiteSpace(player.CustomName) ? player.Nickname : player.CustomName;
                break;
            default:
                return false;
        }

        if (target is RoleTypeId.None or RoleTypeId.Scp3114)
            return false;

        Team team = PlayerRolesUtils.GetTeam(target);
        bool hasUnit = stolen && team == Team.FoundationForces && target != RoleTypeId.FacilityGuard;
        info = new Scp953DisguiseInfo(target, team, team.GetFaction(), target.GetFullName(),
            nickname, stolen, hasUnit, unit, hasUnit ? NamingRulesManager.ClientFetchReceived(team, unit) : string.Empty,
            target.GetColor());
        return true;
    }

    /// <summary>
    /// 他者向け表示に使う役職型を返します。変装中なら変装先、それ以外は本来の役職です。
    /// </summary>
    public static RoleTypeId GetApparentRole(Player? player)
    {
        if (TryGetDisguise(player, out Scp953DisguiseInfo info))
            return info.TargetRole;

        return player?.Role?.Type ?? RoleTypeId.None;
    }

    /// <summary>
    /// 他者向け表示に使う陣営を返します。変装中なら変装先、それ以外は本来の陣営です。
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
