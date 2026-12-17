using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.Extensions;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// 入室したプレイヤーに、HUD と同じ見た目の通知で挨拶を出します。
/// </summary>
public sealed class WelcomeHandler : EventHandlerBase
{
    /// <summary>認証直後は読み込み画面が残っているので、明けるのを待ちます。</summary>
    private const float ShowDelay = 2f;

    private const float Duration = 6f;

    private const string Body = "RP鯖です。役になりきって、自由に楽しんでください！";

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        PlayerHandlers.Verified += OnVerified;
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        PlayerHandlers.Verified -= OnVerified;
        base.UnregisterEvents();
    }

    private static void OnVerified(VerifiedEventArgs ev)
    {
        Player player = ev.Player;

        RoundScope.Current.Delay(ShowDelay, () =>
        {
            if (player.IsSafePlayer())
                HudBackend.ShowToast(player, new ToastHudPayload($"{Plugin.ServerName}へようこそ", Body, Duration), "welcome");
        });
    }
}
