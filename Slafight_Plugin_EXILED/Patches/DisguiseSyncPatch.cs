using Exiled.API.Features;
using HarmonyLib;
using Mirror;
using PlayerRoles.PlayableScps.Scp953;
using PlayerRoles.PlayableScps.Scp3114;
using Slafight_Plugin_EXILED.ForceSystem;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// SCP-953 と SCP-3114 の変装開始・切替・解除を即座に検知し、部隊名札と影の所属を同期します。
/// </summary>
[HarmonyPatch]
internal static class DisguiseSyncPatch
{
    [HarmonyPatch(typeof(Scp953DisguiseController), nameof(Scp953DisguiseController.CurrentDisguise), MethodType.Setter)]
    [HarmonyPostfix]
    private static void FoxChanged(Scp953DisguiseController __instance)
    {
        if (!NetworkServer.active || __instance == null || __instance.Role == null || __instance.Role.Pooled)
            return;

        ReferenceHub owner = __instance.Owner;
        if (owner == null)
            return;

        Sync(owner);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(Scp3114Identity), nameof(Scp3114Identity.OnIdentityStatusChanged))]
    private static void SkeletonChanged(Scp3114Identity __instance)
    {
        if (NetworkServer.active && __instance != null && __instance.Role != null && !__instance.Role.Pooled)
            Sync(__instance.Owner);
    }

    private static void Sync(ReferenceHub owner)
    {
        try
        {
            ForceDisguiseTracker.OnDisguiseChanged(owner);
        }
        catch (System.Exception exception)
        {
            Log.Debug($"[DisguiseSyncPatch] Disguise sync failed: {exception.Message}");
        }
    }
}
