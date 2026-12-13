using Exiled.API.Features;

namespace Slafight_Plugin_EXILED.Extensions;

/// <summary>
/// ラウンド操作の補助です。
/// </summary>
public static class RoundUtils
{
    /// <summary>
    /// ラウンド進行中 (ロビー・リザルト表示中を除く) のときだけ再起動します。
    /// </summary>
    public static void TryRestart()
    {
        if (!Round.InProgress || Round.IsLobby || !Round.IsStarted || RoundSummary.SummaryActive) return;

        Round.Restart(false);
    }
}
