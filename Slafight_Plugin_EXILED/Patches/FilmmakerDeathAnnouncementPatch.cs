using HarmonyLib;
using PlayerRoles;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// 演出の収容放送を ViewerShield が取り消す前に、本体は攻撃者の部隊名を翻訳する。
/// 部隊名を持たない財団の役者に限り、空文字を翻訳せず既定の放送を返す。
/// </summary>
[HarmonyPatch(typeof(AttackerDamageHandler), nameof(AttackerDamageHandler.CassieDeathAnnouncement), MethodType.Getter)]
internal static class FilmmakerDeathAnnouncementPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AttackerDamageHandler __instance, ref DamageHandlerBase.CassieAnnouncement __result)
    {
        var attacker = __instance.Attacker;
        if (!attacker.IsSet || !string.IsNullOrWhiteSpace(attacker.UnitName) ||
            attacker.Role.GetTeam() != Team.FoundationForces ||
            !FilmmakerScenePlayer.TryFindActor(attacker.Hub, out _, out var actor) ||
            !ReferenceEquals(actor.Hub, attacker.Hub))
            return true;

        __result = DamageHandlerBase.CassieAnnouncement.Default;
        return false;
    }
}
