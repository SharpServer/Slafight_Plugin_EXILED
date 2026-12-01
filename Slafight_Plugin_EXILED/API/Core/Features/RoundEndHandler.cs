using System.Linq;
using Exiled.API.Features;
using LabApi.Events.Arguments.ServerEvents;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// ゲーム本体の終了判定に答えてラウンドの終了を決めます。勝者は <see cref="CustomTeam.FindWinner"/> が決めます。
/// </summary>
public sealed class RoundEndHandler : EventHandlerBase
{
    /// <summary>
    /// 勝敗表示を出してから実際に終わらせるまでの秒数です。
    /// </summary>
    private const float EndDelay = 10f;

    private bool ended;
    private CustomTeam vanillaWinner;

    /// <inheritdoc />
    public override HandlerLifetime Lifetime => HandlerLifetime.Round;

    /// <inheritdoc />
    public override void OnServerRoundEndingConditionsCheck(RoundEndingConditionsCheckEventArgs ev)
    {
        // 独自終了を始めた後は、バニラに二重で終わらせない。
        if (ended || Round.IsLocked)
        {
            ev.CanEnd = false;

            return;
        }

        if (CustomTeam.FindWinner() is { } winner)
        {
            // バニラに任せる陣営でも、人間素体の SCP-035 等がいるとバニラ側の集計が
            // 終了条件を見落としたり誤った勝者を出したりするため、ここで終了許可と勝者を確定させる。
            if (winner.UsesVanillaEnding)
            {
                vanillaWinner = winner;
                ev.CanEnd = true;

                return;
            }

            vanillaWinner = null;
            ev.CanEnd = false;
            End(winner);

            return;
        }

        vanillaWinner = null;

        // 敵対するカスタム陣営同士がまだ生きている（例: SCP-035 と Chaos / MTF）場合や、
        // 独自終了を持つ陣営が生存している場合は、バニラの早期ラウンド終了を必ず止める。
        if (CustomTeam.HasHostileTeamsAlive() || HasCustomEndingTeamAlive())
            ev.CanEnd = false;
    }

    /// <inheritdoc />
    public override void OnServerRoundEnding(RoundEndingEventArgs ev)
    {
        if (ended)
            return;

        CustomTeam resolvedWinner = CustomTeam.FindWinner() ?? vanillaWinner;
        if (resolvedWinner is { UsesVanillaEnding: true, VanillaLeadingTeam: { } leadingTeam })
            ev.LeadingTeam = leadingTeam;
    }

    /// <summary>
    /// 独自の終了処理を持つ陣営に、まだ生存者が居るか。
    /// </summary>
    private static bool HasCustomEndingTeamAlive() =>
        CustomTeam.All.Any(team => !team.UsesVanillaEnding && team.Members.Any());

    /// <summary>
    /// 勝敗表示を出してラウンドを畳みます。
    /// </summary>
    private void End(CustomTeam winner)
    {
        ended = true;

        // 同じ陣営でも、走っているゲームモードが別の名乗りをすることがある。
        string text = GameMode.Current?.VictoryText(winner) ?? winner.VictoryText;

        if (text is { Length: > 0 })
        {
            // 大きさは VictoryText 側が <size=80> を持っているのでそちらに任せる。
            // 縦位置は互換アダプタが Y≈700 中心に決めるため、ここでは指定できない。
            foreach (Player player in Player.List.Where(candidate => candidate.IsSafePlayer()))
            {
                player.ShowHint(text, EndDelay);
            }
        }

        Log.Debug($"[Slafight] ラウンド終了: {winner.GetVictoryReason()}");

        RoundScope.Current.Delay(EndDelay, () => Round.EndRound(true));
    }
}
