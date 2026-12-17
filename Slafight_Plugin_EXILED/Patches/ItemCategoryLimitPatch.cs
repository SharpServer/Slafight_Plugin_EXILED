using InventorySystem;
using InventorySystem.Items;
using InventorySystem.Items.Armor;
using System;
using HarmonyLib;
using InventorySystem.Configs;
using InventorySystem.Searching;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// ゲーム本体のカテゴリ上限へ Slafight の積み上げ式補正を合成します。
/// </summary>
[HarmonyPatch(
    typeof(InventoryLimits),
    nameof(InventoryLimits.GetCategoryLimit),
    typeof(ItemCategory),
    typeof(ReferenceHub))]
internal static class ItemCategoryLimitPatch
{
    [HarmonyPostfix]
    private static void Postfix(ItemCategory category, ReferenceHub player, ref sbyte __result) =>
        __result = ItemLimitApi.ApplyCategoryLimit(__result, player, category);
}

/// <summary>
/// ValidateAny 内の上限問い合わせに、現在拾おうとしている Pickup のシリアルを渡します。
/// Finalizer で必ず破棄するため、例外や早期 return でも次の判定へ漏れません。
/// </summary>
[HarmonyPatch(typeof(ItemSearchCompletor), nameof(ItemSearchCompletor.ValidateAny))]
internal static class ItemCategoryLimitPickupContextPatch
{
    [HarmonyPrefix]
    private static void Prefix(ItemSearchCompletor __instance) =>
        ItemLimitApi.EnterPickupCheck(__instance?.TargetPickup?.Info.Serial ?? 0);

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception)
    {
        ItemLimitApi.ExitPickupCheck();
        return __exception;
    }
}

/// <summary>
/// 防具の着脱やリロードのあとに走る「持ちすぎ」の掃除にも、同じ補正を効かせます。
/// </summary>
/// <remarks>
/// この掃除は防具から直接上限を引くので <see cref="ItemCategoryLimitPatch"/> を通りません。
/// 補正が漏れると、カテゴリに数えないはずのカスタムアイテムが足元へ落とされます。
/// </remarks>
[HarmonyPatch]
internal static class ArmorLimitSweepPatch
{
    private static ReferenceHub sweeping;

    [HarmonyPatch(typeof(BodyArmorUtils), nameof(BodyArmorUtils.RemoveEverythingExceedingLimits))]
    [HarmonyPrefix]
    private static void EnterSweep(Inventory inv) => sweeping = inv._hub;

    [HarmonyPatch(typeof(BodyArmorUtils), nameof(BodyArmorUtils.RemoveEverythingExceedingLimits))]
    [HarmonyFinalizer]
    private static Exception ExitSweep(Exception __exception)
    {
        sweeping = null;
        return __exception;
    }

    [HarmonyPatch(typeof(InventoryLimits), nameof(InventoryLimits.GetCategoryLimit), typeof(BodyArmor), typeof(ItemCategory))]
    [HarmonyPostfix]
    private static void AdjustLimit(ItemCategory category, ref sbyte __result)
    {
        if (sweeping != null)
            __result = ItemLimitApi.ApplyCategoryLimit(__result, sweeping, category);
    }
}
