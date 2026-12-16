using System.Collections.Generic;
using System.Reflection;
using Exiled.API.Features;
using HarmonyLib;
using PlayerRoles.PlayableScps.Scp096;
using PlayerRoles.Subroutines;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// SCP-096 の標的になった人のチェイス曲は視線と無関係に鳴るが、鳴らすかどうかはサーバーが配る標的リストに
/// 自分がいるかだけで決まる。曲を消している本人に送るリストからだけ本人を抜く (標的であること自体は変わらない)。
/// </summary>
[HarmonyPatch(typeof(Scp096TargetsTracker), nameof(Scp096TargetsTracker.ServerCheckTargets))]
internal static class ChaseThemeMutePatch
{
    private static readonly MethodInfo SendMethod =
        AccessTools.Method(typeof(SubroutineBase), nameof(SubroutineBase.ServerSendRpc), [typeof(bool)]);

    private static readonly MethodInfo SendReplacement = AccessTools.Method(typeof(ChaseThemeMutePatch), nameof(SendTargets));

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        bool replaced = false;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(SendMethod))
            {
                instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                instruction.operand = SendReplacement;
                replaced = true;
            }

            yield return instruction;
        }

        if (!replaced)
            Log.Error("[ChaseThemeMutePatch] Scp096TargetsTracker.ServerCheckTargets の送信処理を検出できませんでした。");
    }

    private static void SendTargets(Scp096TargetsTracker tracker, bool toAll)
    {
        List<ReferenceHub> muted = null;
        foreach (ReferenceHub target in tracker.Targets)
        {
            if (ChaseThemeMuter.IsMuted(target))
                (muted ??= []).Add(target);
        }

        if (muted == null)
        {
            tracker.ServerSendRpc(toAll);
            return;
        }

        tracker.ServerSendRpc((ReferenceHub hub) => !muted.Contains(hub));
        foreach (ReferenceHub target in muted)
        {
            tracker.Targets.Remove(target);
            tracker.ServerSendRpc(target);
            tracker.Targets.Add(target);
        }
    }
}
