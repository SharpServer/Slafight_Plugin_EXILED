using Exiled.API.Features;
using HarmonyLib;
using Mirror;
using PlayerRoles.PlayableScps.Scp953;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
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

            if (Player.Get(owner) is not { } player)
                return;

            // 部隊陣営以外への変装 (SCP・科学者など) では影の所属が動かないため、
            // 名札の役職行をここで描き直す。これが無いと切替直後の名札が前の姿のまま残る。
            if (CustomRole.Of(player) is not null &&
                !ForceDisguiseTracker.IsForceDisguised(player, out _, out _))
            {
                CustomInfoDisplay.Refresh(player);
            }

            PlayerHUD.Instance?.RefreshDisguisedSpectators(player);
        }
        catch (System.Exception exception)
        {
            Log.Debug($"[Scp953DisguiseSyncPatch] Disguise sync failed: {exception.Message}");
        }
    }
}
