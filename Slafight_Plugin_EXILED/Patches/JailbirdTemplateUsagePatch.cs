using HarmonyLib;
using InventorySystem.Items.Jailbird;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// EXILED 10 はピックアップを作るたびに Jailbird の消耗度を計算し直すが、所持品ではなくアイテムの雛形から作るときは
/// 計算元がまだ無く、例外でピックアップごと消える。雛形は消耗していないので計算を飛ばす。
/// </summary>
[HarmonyPatch(typeof(JailbirdDeteriorationTracker), nameof(JailbirdDeteriorationTracker.RecheckUsage))]
internal static class JailbirdTemplateUsagePatch
{
    [HarmonyPrefix]
    private static bool Prefix(JailbirdDeteriorationTracker __instance) => __instance._jailbird != null;
}
