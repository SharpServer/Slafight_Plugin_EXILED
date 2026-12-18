using PlayerRoles.Voice;
using PlayerRoles.Voice.LandlinePhones;
using Slafight_Plugin_EXILED.API.Features;
using VoiceChat;

namespace Slafight_Plugin_EXILED.ProximityChat;

internal static class LandlineSupport
{
    // 標準 SCP の音声には電話用の再生先がない。近接 ON の声だけを通話相手へ直接送る。
    public static VoiceRouteDecision? Route(VoiceRouteContext context)
    {
        var sender = context.Sender.ReferenceHub;
        var receiver = context.Receiver.ReferenceHub;
        if (context.NativeChannel != VoiceChatChannel.None ||
            context.SourceChannel != VoiceChatChannel.ScpChat ||
            !LandlineCallManager.GetConnectionBetweenPlayers(sender, receiver) ||
            FindPhone(sender) is not { } source || FindPhone(receiver) is not { } target ||
            source == target)
            return null;

        return VoiceRouteDecision.Direct(suppressNative: false);
    }

    // クライアントの LocalPlayerLandlineDetector と同じく、範囲内で最寄りの通話中の電話を選ぶ。
    private static LandlinePhone FindPhone(ReferenceHub hub)
    {
        if (hub.roleManager.CurrentRole is not IVoiceRole { VoiceModule: ILandlinePhoneVoiceModule module })
            return null;

        var position = module.LandlineUserPosition;
        LandlinePhone nearest = null;
        var distance = float.MaxValue;
        foreach (var phone in LandlinePhone.InCallInstances)
        {
            var squared = (phone.Position - position).sqrMagnitude;
            if (squared > distance || squared > phone.AudibleRangeSqr)
                continue;

            nearest = phone;
            distance = squared;
        }

        return nearest != null && nearest.ValidatePlayer(hub, out var volume) && volume > 0f ? nearest : null;
    }
}
