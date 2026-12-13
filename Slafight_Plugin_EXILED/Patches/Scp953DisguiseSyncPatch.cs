using Exiled.API.Features;
using HarmonyLib;
using Mirror;
using PlayerRoles.PlayableScps.Scp953;
using Slafight_Plugin_EXILED.ForceSystem;
using Slafight_Plugin_EXILED.Hints;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// SCP-953 の変装開始・切替・解除を即座に検知し、部隊名札と影の所属を同期します。
/// </summary>
[HarmonyPatch(typeof(Scp953DisguiseController), nameof(Scp953DisguiseController.CurrentDisguise), MethodType.Setter)]
internal static class Scp953DisguiseSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(Scp953DisguiseController __instance)
    {
        if (!NetworkServer.active || __instance == null || __instance.Role == null || __instance.Role.Pooled)
            return;

        ReferenceHub owner = __instance.Owner;
        if (owner == null)
            return;

        try
        {
            ForceDisguiseTracker.OnDisguiseChanged(owner);
            if (Player.Get(owner) is { } player)
                PlayerHUD.Instance?.RefreshDisguisedSpectators(player);
        }
        catch (System.Exception exception)
        {
            Log.Debug($"[Scp953DisguiseSyncPatch] Disguise sync failed: {exception.Message}");
        }
    }
}
