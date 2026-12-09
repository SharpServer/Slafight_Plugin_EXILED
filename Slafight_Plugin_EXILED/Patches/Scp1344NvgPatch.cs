using System;
using Exiled.API.Features;
using HarmonyLib;
using InventorySystem.Items.Usables.Scp1344;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// <see cref="CustomNvg"/> の装着・脱着中にバニラ SCP-1344 の目突き・強制失明処理が割り込まないよう抑止します。
/// </summary>
[HarmonyPatch(typeof(Scp1344Item))]
public static class Scp1344NvgPatch
{
    private static bool TryGetNvg(Scp1344Item? item, out CustomNvg nvg)
    {
        nvg = null!;
        if (item == null)
            return false;

        if (CustomItem.Of(item.ItemSerial) is CustomNvg found)
        {
            nvg = found;
            return true;
        }

        return false;
    }

    [HarmonyPatch(nameof(Scp1344Item.ServerUpdateActive))]
    [HarmonyPrefix]
    private static bool ServerUpdateActivePrefix(Scp1344Item __instance)
    {
        if (!TryGetNvg(__instance, out _))
            return true;

        try
        {
            __instance._useTime += Time.deltaTime;

            if (__instance._useTime >= Scp1344Item.ActivationItemDeselectionTime
                && __instance._useTime < Scp1344Item.ActivationTransitionTime
                && __instance.IsEquipped)
            {
                __instance.OwnerInventory.ServerSelectItem(0);
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"[Scp1344NvgPatch] ServerUpdateActive failed: {ex.Message}");
            return true;
        }
    }

    [HarmonyPatch(nameof(Scp1344Item.ServerChangeStatus))]
    [HarmonyPostfix]
    private static void ServerChangeStatusPostfix(Scp1344Item __instance, Scp1344Status status)
    {
        if (!TryGetNvg(__instance, out CustomNvg nvg))
            return;

        if (status is Scp1344Status.Active or Scp1344Status.Dropping or Scp1344Status.CancelingDeactivation)
            nvg.SyncVisionEffects(Player.Get(__instance.Owner));
    }

    [HarmonyPatch(nameof(Scp1344Item.ActivateFinalEffects))]
    [HarmonyPrefix]
    private static bool ActivateFinalEffectsPrefix(Scp1344Item __instance)
    {
        if (!TryGetNvg(__instance, out CustomNvg nvg))
            return true;

        try
        {
            __instance.Scp1344Effect.IsEnabled = false;
            __instance.SeveredEyesEffect.IsEnabled = false;
            nvg.SyncVisionEffects(Player.Get(__instance.Owner));
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"[Scp1344NvgPatch] ActivateFinalEffects failed: {ex.Message}");
            return true;
        }
    }
}
