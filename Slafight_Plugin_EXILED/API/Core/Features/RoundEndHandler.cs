using System;
using System.Linq;
using Exiled.API.Features;
using LabApi.Events.Arguments.ServerEvents;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.Sequences;

using ExiledRoundEndedEventArgs = Exiled.Events.EventArgs.Server.RoundEndedEventArgs;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// ゲーム本体の終了判定に答えてラウンドの終了を決め、勝利画面を出します。勝者は <see cref="CustomTeam.FindWinner"/> が決めます。
/// </summary>
public sealed class RoundEndHandler : EventHandlerBase
{
    private CustomTeam winner;

    /// <inheritdoc />
    public override HandlerLifetime Lifetime => HandlerLifetime.Round;

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        ServerHandlers.RoundEnded += OnRoundEnded;
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        ServerHandlers.RoundEnded -= OnRoundEnded;
        base.UnregisterEvents();
    }

    /// <inheritdoc />
    public override void OnServerRoundEndingConditionsCheck(RoundEndingConditionsCheckEventArgs ev)
    {
        if (Round.IsLocked)
        {
            ev.CanEnd = false;

            return;
        }

        // OMEGA WARHEAD から誰かが逃げ切ったら、残った人が脱出か爆発で居なくなるまで決着を待つ。
        // 待たないと、最後の人間が逃げ切った瞬間に SCP の勝ちになってしまう。
        if (OmegaEvacuation.Winner is { } evacuated)
        {
            if (!HasRoundTeamAlive())
            {
                winner = evacuated;
                ev.CanEnd = true;

                return;
            }

            if (OmegaEvacuation.IsAwaitingOutcome)
            {
                winner = null;
                ev.CanEnd = false;

                return;
            }
        }

        // 人間素体の SCP-035 等がいるとバニラ側の集計が終了条件を見落としたり、
        // 誤った勝者を出したりするため、どの陣営でもここで終了許可と勝者を確定させる。
        winner = CustomTeam.FindWinner();
        if (winner is not null)
        {
            ev.CanEnd = true;

            return;
        }

        // 敵対するカスタム陣営同士がまだ生きている（例: SCP-035 と Chaos / MTF）場合や、
        // 独自終了を持つ陣営が生存している場合は、バニラの早期ラウンド終了を必ず止める。
        if (CustomTeam.HasHostileTeamsAlive() || HasCustomEndingTeamAlive())
            ev.CanEnd = false;
    }

    /// <inheritdoc />
    public override void OnServerRoundEnding(RoundEndingEventArgs ev)
    {
        if (winner is { VanillaLeadingTeam: { } leadingTeam })
            ev.LeadingTeam = leadingTeam;
    }

    /// <summary>
    /// 置き換える画面があれば、バニラの勝利画面の代わりに出します。
    /// </summary>
    private void OnRoundEnded(ExiledRoundEndedEventArgs ev)
    {
        if (winner is null)
            return;

        Log.Debug($"[Slafight] ラウンド終了: {winner.GetVictoryReason()}");

        try
        {
            if ((GameMode.Current?.CreateVictoryScreen(winner) ?? winner.CreateVictoryScreen()) is not { } screen)
                return;

            screen.ShowAll(ev.TimeToRestart);
            ev.ShowRoundSummary = false;
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] 勝利画面を出せなかったため、バニラの画面に任せます: {exception}");
        }
    }

    /// <summary>
    /// ラウンドの決着に関わる陣営に、まだ生存者が居るか。
    /// </summary>
    private static bool HasRoundTeamAlive() =>
        CustomTeam.All.Any(team => (team.ParticipatesInVictory || !team.UsesVanillaEnding) && team.Members.Any());

    /// <summary>
    /// 独自の終了処理を持つ陣営に、まだ生存者が居るか。
    /// </summary>
    private static bool HasCustomEndingTeamAlive() =>
        CustomTeam.All.Any(team => !team.UsesVanillaEnding && team.Members.Any());
}
