using Exiled.API.Features;
using LabApi.Events.Arguments.WarheadEvents;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// ラウンドリスタート時に次ラウンドのゲームモードを抽選して待機させ、ラウンド開始時に起動します。
/// 実行中モードが名乗る制限も効かせます。
/// </summary>
/// <remarks><see cref="GameMode.Weight"/> が 0 のモードは手動起動専用です。</remarks>
public sealed class GameModeRoundHandler : EventHandlerBase
{
    /// <summary>
    /// ラウンド開始から待機中モードの起動までの待ち時間です。
    /// </summary>
    private const float StartDelay = 0.75f;

    /// <summary>
    /// 通常ラウンド（モード無し）の最小重みです。
    /// 旧 <c>SpecialEventsHandler</c> の通常期イベント重み合計（42）を基準にしており、
    /// 実装済みモードが少ない時期でも単一モードが突出した確率で出ないようにします。
    /// 候補の重み合計がこれを上回った場合は候補合計と同値になり、モード発生率を最大 50% に抑えます。
    /// </summary>
    private const int MinNoModeWeight = 42;

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += OnRestartingRound;
        ServerHandlers.WaitingForPlayers += OnWaitingForPlayers;
        ServerHandlers.RoundStarted += OnRoundStarted;
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= OnRestartingRound;
        ServerHandlers.WaitingForPlayers -= OnWaitingForPlayers;
        ServerHandlers.RoundStarted -= OnRoundStarted;
    }

    /// <summary>
    /// モードが核を禁じているなら止めます。
    /// </summary>
    public override void OnWarheadStarting(WarheadStartingEventArgs ev)
    {
        if (GameMode.Current is { AllowsWarhead: false })
            ev.IsAllowed = false;
    }

    private static void OnRestartingRound()
    {
        GameMode.StopCurrent();
        GameMode.PrepareNextOnRestart(MinNoModeWeight);
    }

    private static void OnWaitingForPlayers()
    {
        GameMode.EnsureNextPrepared(MinNoModeWeight);
    }

    private static void OnRoundStarted()
    {
        RoundScope.Current.Delay(StartDelay, StartPreparedMode);
    }

    private static void StartPreparedMode()
    {
        GameMode pending = GameMode.ConsumeNext();

        if (GameMode.Current is not null || pending is null) return;

        if (pending.Start())
            Log.Debug($"[Slafight] ゲームモード '{pending.Name}' を開始しました。");
    }
}
