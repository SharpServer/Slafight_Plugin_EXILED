using System.Collections.Generic;
using System.Reflection;
using Exiled.API.Features;
using HarmonyLib;
using PlayerRoles;
using PlayerRoles.PlayableScps.Scp079;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// 最大レベルの SCP-079 は、他の SCP が爆破範囲外で生存していれば核で死なない。本体はその SCP を
/// 土台の役職で数えるため、人間系が土台の SCP-035・076・610 が漏れ、SCP を土台にした第五教会が混ざる。
/// 数える対象を <see cref="ScpTeam"/> の生存者に置き換える。
/// </summary>
[HarmonyPatch(typeof(Scp079Role), nameof(Scp079Role.IsImmuneToWarhead))]
internal static class Scp079WarheadImmunityPatch
{
    private static readonly MethodInfo IsScpMethod = AccessTools.Method(
        typeof(PlayerRolesUtils),
        nameof(PlayerRolesUtils.IsSCP),
        [typeof(ReferenceHub), typeof(bool)]);

    private static readonly MethodInfo IsScpReplacement =
        AccessTools.Method(typeof(Scp079WarheadImmunityPatch), nameof(IsLivingScpTeamMember));

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        bool replaced = false;

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(IsScpMethod))
            {
                instruction.operand = IsScpReplacement;
                replaced = true;
            }

            yield return instruction;
        }

        if (!replaced)
            Log.Error("[Scp079WarheadImmunityPatch] Scp079Role.IsImmuneToWarhead の SCP 判定を検出できませんでした。");
    }

    // 差し替え元の IsSCP と同じ引数を積まれるので、使わない includeZombies も受け取る。
    private static bool IsLivingScpTeamMember(ReferenceHub hub, bool includeZombies) =>
        hub.IsAlive() && Player.Get(hub).IsInTeam<ScpTeam>();
}
