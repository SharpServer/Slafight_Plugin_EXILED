using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.Extensions;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// そのラウンド 1 回だけ走る特殊ルールです。<see cref="Scope"/> に載せた処理はラウンド終了で止まります。
/// </summary>
public abstract class GameMode
{
    /// <summary>
    /// 既定の抽選重みです。旧 <c>SpecialEventsHandler.DefaultEventWeight</c> に合わせています。
    /// </summary>
    public const int DefaultWeight = 10;

    /// <summary>
    /// 既定のクールダウンラウンド数です。旧 <c>SpecialEventsHandler.EventCooldownCount</c> に合わせています。
    /// </summary>
    public const int DefaultCooldownRounds = 3;

    private static readonly Random DefaultRandom = new();
    private static readonly Dictionary<Type, int> Cooldowns = new();

    private static bool hooked;
    private static bool nextPrepared;
    private static bool nextPinned;

    /// <summary>
    /// 現在走っているゲームモードです。無ければ null。
    /// </summary>
    public static GameMode Current { get; private set; }

    /// <summary>
    /// 次ラウンドで起動予定（抽選済み・予約済み）のゲームモードです。通常ラウンド予定なら null。
    /// </summary>
    public static GameMode Next { get; private set; }

    /// <summary>
    /// 表示名です。
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// 説明です。ロビー表示などに使います。
    /// </summary>
    public virtual string Description => string.Empty;

    /// <summary>
    /// 抽選対象になる最小人数です。
    /// </summary>
    public virtual int MinimumPlayers => 0;

    /// <summary>
    /// 抽選の重みです。0 なら抽選に出ません (手動起動のみ)。
    /// </summary>
    public virtual int Weight => DefaultWeight;

    /// <summary>
    /// 実行後、自動抽選から外すラウンド数です。0 ならクールダウン無し。
    /// </summary>
    public virtual int CooldownRounds => DefaultCooldownRounds;

    /// <summary>
    /// このモードが自動抽選のクールダウン中かどうかです。
    /// </summary>
    public bool IsOnCooldown => RemainingCooldownRounds > 0;

    /// <summary>
    /// 自動抽選のクールダウン残りラウンド数です。0 なら抽選対象に入ります。
    /// </summary>
    public int RemainingCooldownRounds => GetRemainingCooldownRounds(GetType());

    /// <summary>
    /// このモードが今のサーバー状態で選べるかどうかです。
    /// 季節限定などの条件をここに書きます。
    /// </summary>
    public virtual bool IsAvailable => Player.List.Count(player => player.IsSafePlayer()) >= MinimumPlayers;

    /// <summary>
    /// このモードが動いている間、核を使えるかどうかです。
    /// </summary>
    public virtual bool AllowsWarhead => true;

    /// <summary>
    /// 開始時の収容違反アナウンスを流すかどうかです。自前の導入放送を持つモードは false にします。
    /// </summary>
    public virtual bool AllowsBreachAnnouncement => true;

    /// <summary>
    /// 開始時にゲート A / B を封鎖するかどうかです。
    /// </summary>
    public virtual bool AllowsGateLockdown => true;

    /// <summary>
    /// このモード中に差し替える勝利画面です。null なら陣営のものを使います。
    /// </summary>
    public virtual VictoryScreen CreateVictoryScreen(CustomTeam winner) => null;

    /// <summary>
    /// 起動済みで、まだ打ち切られていないかどうか。
    /// </summary>
    public bool IsRunning => ReferenceEquals(Current, this);

    /// <summary>
    /// このモードがもう有効でないかどうか。差し替え時とラウンド終了時に true になります。
    /// </summary>
    public bool IsCanceled => !IsRunning;

    /// <summary>
    /// このモードに紐づくコルーチン置き場です。ラウンド終了で止まります。
    /// </summary>
    protected RoundScope Scope => RoundScope.Current;

    /// <summary>
    /// 宣言されているゲームモードをすべて返します。呼ぶたびに新しいインスタンスです。
    /// </summary>
    public static IReadOnlyList<GameMode> All()
    {
        List<GameMode> modes = [];

        foreach (Type type in TypeParser.FindTypes<GameMode>())
        {
            try
            {
                modes.Add((GameMode)Activator.CreateInstance(type));
            }
            catch (Exception exception)
            {
                Log.Error($"[Slafight] ゲームモード {type.FullName} を生成できませんでした: {exception}");
            }
        }

        return modes;
    }

    /// <summary>
    /// 指定したゲームモード型の自動抽選クールダウン残りラウンド数を返します。
    /// </summary>
    public static int GetRemainingCooldownRounds(Type modeType)
    {
        if (modeType is null) return 0;

        return Cooldowns.TryGetValue(modeType, out int remaining) && remaining > 0 ? remaining : 0;
    }

    /// <summary>
    /// 起動可能なモードから重み付き抽選で 1 つ選びます。候補が無ければ null。
    /// </summary>
    public static GameMode Roll(Random random = null)
    {
        List<GameMode> candidates =
        [
            .. All()
                .Where(mode => mode.Weight > 0 && mode.IsAvailable)
        ];

        if (candidates.Count == 0) return null;

        return RollFromCandidates(candidates, noModeWeight: 0, random);
    }

    /// <summary>
    /// 次ラウンドで起動するゲームモードを明示的に予約します。null を渡すと通常ラウンドを予約します。
    /// </summary>
    public static void SetNext(GameMode mode)
    {
        Next = mode;
        nextPrepared = true;
        nextPinned = true;
    }

    /// <summary>
    /// ラウンドリスタート時に次ラウンドのゲームモードを抽選して待機させます。
    /// <see cref="SetNext"/> で手動予約されている場合はその予約を維持します。
    /// </summary>
    internal static GameMode PrepareNextOnRestart(int minNoModeWeight, Random random = null)
    {
        if (nextPinned)
        {
            SnapshotAndAdvanceCooldowns(Current?.GetType());
            nextPrepared = true;

            return Next;
        }

        return PrepareNext(minNoModeWeight, random);
    }

    /// <summary>
    /// ロビー待機開始時に、まだ次ラウンドが未抽選なら抽選して待機させます。
    /// ラウンドリスタート時や手動予約で既に決定済みなら何もしません。
    /// </summary>
    internal static GameMode EnsureNextPrepared(int minNoModeWeight, Random random = null)
    {
        if (nextPrepared) return Next;

        return PrepareNext(minNoModeWeight, random);
    }

    /// <summary>
    /// 待機中の次ラウンド用ゲームモードを取り出し、待機状態をクリアします。
    /// </summary>
    internal static GameMode ConsumeNext()
    {
        GameMode pending = Next;
        Next = null;
        nextPrepared = false;
        nextPinned = false;

        return pending;
    }

    private static GameMode PrepareNext(int minNoModeWeight, Random random = null)
    {
        Next = RollForRound(minNoModeWeight, random);
        nextPrepared = true;
        nextPinned = false;

        Log.Debug(Next is not null
            ? $"[Slafight] 次ラウンドのゲームモードを '{Next.Name}' に抽選しました。"
            : "[Slafight] 次ラウンドのゲームモードは無しに抽選されました。");

        return Next;
    }

    /// <summary>
    /// ラウンド自動抽選用の重み付き抽選を行います。
    /// クールダウン中のモードを除外し、通常ラウンド（モード無し）の重みを含めて抽選します。
    /// </summary>
    internal static GameMode RollForRound(int minNoModeWeight, Random random = null)
    {
        HashSet<Type> blocked = SnapshotAndAdvanceCooldowns(Current?.GetType());

        if (Current is not null) return null;

        List<GameMode> candidates =
        [
            .. All()
                .Where(mode => mode.Weight > 0 && mode.IsAvailable && !blocked.Contains(mode.GetType()))
        ];

        if (candidates.Count == 0) return null;

        int candidateWeight = candidates.Sum(mode => mode.Weight);
        int noModeWeight = Math.Max(Math.Max(0, minNoModeWeight), candidateWeight);

        return RollFromCandidates(candidates, noModeWeight, random);
    }

    private static GameMode RollFromCandidates(List<GameMode> candidates, int noModeWeight, Random random)
    {
        int total = noModeWeight + candidates.Sum(mode => mode.Weight);
        if (total <= 0) return null;

        int roll = (random ?? DefaultRandom).Next(total);

        foreach (GameMode mode in candidates)
        {
            roll -= mode.Weight;

            if (roll < 0) return mode;
        }

        return null;
    }

    private static HashSet<Type> SnapshotAndAdvanceCooldowns(Type activeType)
    {
        HashSet<Type> blocked = [.. Cooldowns.Keys];

        foreach (Type type in blocked)
        {
            if (type == activeType) continue;

            int next = Cooldowns[type] - 1;
            if (next <= 0)
                Cooldowns.Remove(type);
            else
                Cooldowns[type] = next;
        }

        return blocked;
    }

    /// <summary>
    /// 現在のモードを打ち切ります。
    /// </summary>
    public static void StopCurrent()
    {
        if (Current is not { } mode) return;

        Current = null;

        try
        {
            mode.OnStopped();
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {mode.GetType().Name} の OnStopped で例外が発生しました: {exception}");
        }
    }

    /// <summary>
    /// 現在のモードが指定アセンブリ由来なら停止し、待機中モードも該当すれば解除します。
    /// </summary>
    public static void StopAssembly(Assembly assembly)
    {
        if (assembly is null) return;

        if (Current?.GetType().Assembly == assembly)
            StopCurrent();

        if (Next?.GetType().Assembly == assembly)
        {
            Next = null;
            nextPinned = false;
        }
    }

    /// <summary>
    /// 現在のモードを停止し、待機状態・クールダウン・静的イベント購読を解除します。
    /// </summary>
    public static void Shutdown()
    {
        StopCurrent();
        Next = null;
        nextPrepared = false;
        nextPinned = false;
        Cooldowns.Clear();

        if (!hooked) return;

        ServerHandlers.RestartingRound -= StopCurrent;
        hooked = false;
    }

    /// <summary>
    /// このモードを起動します。走っているモードがあれば先に打ち切ります。
    /// </summary>
    public bool Start()
    {
        StopCurrent();

        Current = this;
        Hook();

        try
        {
            OnStarted();
            RecordCooldown();

            return true;
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] {GetType().Name} の起動に失敗しました: {exception}");
            StopCurrent();

            return false;
        }
    }

    private void RecordCooldown()
    {
        if (CooldownRounds > 0)
            Cooldowns[GetType()] = CooldownRounds;
        else
            Cooldowns.Remove(GetType());
    }

    /// <summary>
    /// 起動時に呼ばれます。役職配布や演出をここで行います。
    /// </summary>
    protected abstract void OnStarted();

    /// <summary>
    /// 打ち切り時・ラウンド終了時に呼ばれます。
    /// <see cref="Scope"/> に載せたものは自動で止まるので、ここに書く必要はありません。
    /// </summary>
    protected virtual void OnStopped()
    {
    }

    private static void Hook()
    {
        if (hooked) return;

        hooked = true;

        ServerHandlers.RestartingRound += StopCurrent;
    }
}
