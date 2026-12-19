using Exiled.API.Features;
using HarmonyLib;
using PlayerRoles.FirstPersonControl;
using RelativePositioning;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Patches;

// ServerOverridePosition compresses the destination immediately, before the
// streamer's next update. A missing waypoint can clamp any axis at ~128 m.
[HarmonyPatch(typeof(FirstPersonMovementModule), nameof(FirstPersonMovementModule.ServerOverridePosition))]
internal static class WaypointPositionOverridePatch
{
    [HarmonyPrefix]
    private static void Prefix(FirstPersonMovementModule __instance, Vector3 position)
    {
        if (!WaypointChunkStreamer.IsConfigured || !Player.Get(__instance.Hub).IsSafePlayer())
            return;

        var relative = new RelativePosition(position);
        if (relative.OutOfRange || relative.WaypointId == 0)
            WaypointChunkStreamer.EnsureCoverage(position);
    }

    // 転送後、次の FPC 更新より先にかごが動くと、降りた人にも移動量が加算される。
    [HarmonyPostfix]
    private static void Postfix(FirstPersonMovementModule __instance)
    {
        if (CustomElevator.IsActive &&
            WaypointBase.TryGetWaypoint(__instance.RelativePosition.WaypointId, out ElevatorWaypoint previous) &&
            previous != null && CustomElevator.TryGet(previous.Elevator, out _) &&
            !previous.Elevator.WorldspaceBounds.Contains(__instance.Position))
            __instance.UpdateRelativePosition();
    }
}
