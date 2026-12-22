using System;
using Cassie;
using Exiled.API.Features;
using HarmonyLib;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// 本体は死亡が確定するたびにここへ来るが、土台が SCP の役職しか放送せず、呼び名も土台の番号になる。
/// <see cref="CustomRole.Cassie"/> を持つ役職は自前で放送し、本体の放送とは重ねない。
/// </summary>
[HarmonyPatch(typeof(CassieScpTerminationAnnouncement), nameof(CassieScpTerminationAnnouncement.AnnounceScpTermination))]
internal static class CustomRoleTerminationPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ReferenceHub scp, DamageHandlerBase hit)
    {
        try
        {
            return !CassieHelper.TryAnnounceDeath(scp, hit);
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] 終了放送に失敗しました: {exception}");
            return true;
        }
    }
}
