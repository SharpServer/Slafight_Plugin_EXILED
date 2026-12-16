using AudioPooling;
using HarmonyLib;
using InventorySystem.Items.Firearms.Modules;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.PlayableScps.Scp953.VoiceLines;
using PlayerRoles.Subroutines.VoiceLines;
using PlayerRoles.Visibility;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// 距離 (屋内 36m / 地上 100m) を外れた相手は位置も役職も送られず、カメラがその部屋へ切り替わった瞬間に
/// モデルの生成・武器の構え・歩き出しが始まってしまう。シーンを見ている人には、役者を距離で隠さない。
/// </summary>
[HarmonyPatch(typeof(FpcVisibilityController), nameof(FpcVisibilityController.GetActiveFlags))]
internal static class FilmmakerActorRangePatch
{
    [HarmonyPostfix]
    private static void Postfix(FpcVisibilityController __instance, ReferenceHub observer, ref InvisibilityFlags __result)
    {
        if ((__result & InvisibilityFlags.OutOfRange) != 0 && FilmmakerScenePlayer.IsWatching(observer, __instance.Owner))
            __result &= ~InvisibilityFlags.OutOfRange;
    }
}

/// <summary>アクターの銃声を <see cref="FilmmakerMixer"/> の音量で送ります。</summary>
[HarmonyPatch(typeof(AudioModule), nameof(AudioModule.ServerSendToNearbyPlayers))]
internal static class FilmmakerGunSoundPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AudioModule __instance, int index, MixerChannel channel, float audioRange, float pitch)
        => !FilmmakerScenePlayer.TryFindActor(__instance.Firearm.Owner, out FilmmakerScenePlayer session, out FilmmakerActorDriver actor) ||
           !session.Stage.Mixer.TrySendGunSound(__instance, actor, index, channel, audioRange, pitch);
}

/// <summary>
/// SCP-953 は登場・被弾・殺害のたびに自分で喋る。首を掴んだときの台詞だけ残し、ほかの独り言は止める。
/// </summary>
[HarmonyPatch(typeof(VoiceLineTriggerBase), nameof(VoiceLineTriggerBase.ServerSendVoiceLine))]
internal static class FilmmakerVoiceLinePatch
{
    [HarmonyPrefix]
    private static bool Prefix(VoiceLineTriggerBase __instance)
        => __instance is Scp953GrappleTrigger || !__instance.Role.TryGetOwner(out ReferenceHub hub) ||
           !FilmmakerScenePlayer.TryFindActor(hub, out _, out _);
}
