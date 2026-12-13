using Exiled.API.Features;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 機動部隊 Nu-7 の対 SCP 装備が効果を発揮する相手の判定です。
/// </summary>
internal static class HammerDownTargets
{
    /// <summary>
    /// 敵対中の SCP か。SCP-049-2 と、SCP 陣営に属さない SCP (SCP-999、従順な SCP-076 など) は含みません。
    /// </summary>
    public static bool IsHostileScp(Player player) =>
        player.IsSafePlayer() &&
        player.Role.Type != RoleTypeId.Scp0492 &&
        player.IsInTeam<ScpTeam>();

    /// <inheritdoc cref="IsHostileScp(Player)"/>
    public static bool IsHostileScp(ReferenceHub hub) => hub != null && IsHostileScp(Player.Get(hub));
}
