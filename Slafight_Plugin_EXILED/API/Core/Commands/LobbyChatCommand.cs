using CommandSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Handlers;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

[CommandHandler(typeof(ClientCommandHandler))]
public sealed class LobbyChatCommand : CommandBase
{
    public override string Command => "lobbychat";
    public override string Permission => string.Empty;
    public override string Description => "今回のロビーで自分の会話の送受信を切り替えます。";

    protected override bool OnExecute(out string response)
    {
        string option = TryGetArgument(0, out var value) ? value.ToLowerInvariant() : null;
        if (Arguments.Count > 1 || option is not (null or "on" or "off"))
        {
            response = ".lobbychat [on|off]";
            return false;
        }

        bool? requested = option == null ? null : option == "on";
        if (!WaitingForPlayersLobbyHandler.TrySetLobbyChat(Sender, requested, out bool enabled))
        {
            response = "ロビー参加中のみ使えます。";
            return false;
        }

        response = enabled ? "ロビー会話の送受信をONにしました。" : "ロビー会話の送受信をOFFにしました。";
        return true;
    }
}
