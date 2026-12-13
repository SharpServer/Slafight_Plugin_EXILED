using System.Collections.Generic;
using System.Reflection;
using CentralAuth;
using Exiled.API.Features;
using HarmonyLib;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// ロビーのカウントダウンはダミーも人数に数えるため、演出用アクターなどの内部 NPC が
/// 「プレイヤーが揃った」扱いになってラウンドが始まってしまう。<see cref="InternalNpcRegistry"/>
/// に登録された NPC を開始人数から除外する。
/// </summary>
[HarmonyPatch]
internal static class InternalNpcRoundStartCountPatch
{
    private static readonly MethodInfo CountMethod = AccessTools.Method(
        typeof(ReferenceHub),
        nameof(ReferenceHub.GetPlayerCount),
        [typeof(ClientInstanceMode), typeof(ClientInstanceMode), typeof(ClientInstanceMode)]);

    private static readonly MethodInfo CountReplacement =
        AccessTools.Method(typeof(InternalNpcRoundStartCountPatch), nameof(CountRoundStartPlayers));

    private static MethodBase TargetMethod()
        => AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(CharacterClassManager), nameof(CharacterClassManager.Init)));

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        bool replaced = false;

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(CountMethod))
            {
                instruction.operand = CountReplacement;
                replaced = true;
            }

            yield return instruction;
        }

        if (!replaced)
            Log.Error("[InternalNpcRoundStartCountPatch] CharacterClassManager.Init の人数判定を検出できませんでした。");
    }

    private static int CountRoundStartPlayers(ClientInstanceMode first, ClientInstanceMode second, ClientInstanceMode third)
    {
        int count = 0;
        foreach (ReferenceHub hub in ReferenceHub.AllHubs)
        {
            ClientInstanceMode mode = hub.Mode;
            if ((mode == first || mode == second || mode == third) && !InternalNpcRegistry.IsManaged(hub.PlayerId))
                count++;
        }

        return count;
    }
}
