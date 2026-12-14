using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Extensions;

public static class PlayerSafetyExtensions
{
    public static bool IsSafePlayer(this Player? player)
    {
        try
        {
            if (player?.ReferenceHub is not { } hub)
                return false;

            if (player.IsHost || hub.IsHost || InternalNpcRegistry.IsManaged(player.Id))
                return false;

            return player.IsNPC || player.IsVerified;
        }
        catch
        {
            return false;
        }
    }

    // CurrentRole の getter は初回に役職変更を発火する。ChangingRole 内でも再入せず判定する。
    internal static bool HasInitializedRole(this Player? player)
    {
        if (player?.ReferenceHub == null)
            return false;

        var manager = player.ReferenceHub.roleManager;
        return manager != null && manager._anySet && manager._curRole != null;
    }

    public static bool IsHidTurretNpc(this Player? player)
        => player is not null &&
           InternalNpcRegistry.IsCategory(player.Id, InternalNpcCategory.HidTurret);
}
