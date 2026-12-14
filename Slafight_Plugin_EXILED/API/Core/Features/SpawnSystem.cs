using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Server;
using PlayerRoles;
using PlayerRoles.PlayableScps.Scp953.Disguises;
using Respawning;
using Respawning.NamingRules;
using Respawning.Waves;
using Respawning.Waves.Generic;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.Extensions;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// リスポーンウェーブを引き受けます。バニラのウェーブは取り消し、出す <see cref="SpawnSet"/> をこちらで決めます。
/// </summary>
public sealed class SpawnSystem : EventHandlerBase
{
    private static readonly List<RegisteredOverride> Overrides = [];

    private static long sequence;

    private static bool spawning;

    /// <summary>入場演出の開始前に事前選定したウェーブ計画です。</summary>
    private static PendingWavePlan pendingPlan;

    private static (SpawnableWaveBase Source, SpawnSet Wave) forcedWave;

    private static WaveSpawn waveSpawn;

    /// <summary>登録済みの SpawnSystem が車両演出を引き受けているか。</summary>
    internal static bool ControlsVehicleEffects { get; private set; }

    /// <summary>
    /// 割り当て中の波に配る部隊番号です。<see cref="Summon"/> の間だけ入ります。
    /// </summary>
    private static byte? pendingUnitId;

    /// <summary>
    /// 直近にこちらが配った部隊番号です。まだ 1 度も配っていなければ -1。
    /// </summary>
    private static int lastIssuedUnitId = -1;

    /// <summary>
    /// 波を出す直前に呼ばれます。<see cref="SpawningEventArgs.Wave"/> を差し替えれば別の波になり、
    /// <see cref="SpawningEventArgs.IsAllowed"/> を false にすれば出ません。
    /// </summary>
    public static event Action<SpawningEventArgs> Spawning;

    /// <summary>
    /// 波を出した直後に呼ばれます。演出はここで拾ってください。
    /// </summary>
    public static event Action<SpawnedEventArgs> Spawned;

    /// <summary>
    /// 一時的にリスポーンを止めます。
    /// </summary>
    public static bool IsSuspended { get; set; }

    /// <summary>
    /// 抽選に使う乱数です。試験で固定したいときに差し替えます。
    /// </summary>
    public static Func<int, int> IndexSelector { get; set; } = max => UnityEngine.Random.Range(0, max);

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        ServerHandlers.RespawningTeam += OnRespawningTeam;
        ServerHandlers.RestartingRound += ResetRuntimeState;
        ServerHandlers.WaitingForPlayers += ResetRuntimeState;
        ControlsVehicleEffects = true;

        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        ControlsVehicleEffects = false;
        ServerHandlers.RespawningTeam -= OnRespawningTeam;
        ServerHandlers.RestartingRound -= ResetRuntimeState;
        ServerHandlers.WaitingForPlayers -= ResetRuntimeState;
        ResetRuntimeState();

        base.UnregisterEvents();
    }

    /// <summary>
    /// 次に条件が合ったウェーブを、指定した波に差し替えます。
    /// </summary>
    /// <returns>取り消しに使う手札。</returns>
    public static Guid AddOverride(SpawnOverride rule)
    {
        if (rule?.Wave is null)
            throw new ArgumentNullException(nameof(rule));

        Guid id = Guid.NewGuid();
        Overrides.Add(new RegisteredOverride(id, rule, ++sequence));

        return id;
    }

    /// <summary>
    /// 予約した差し替えを取り消します。
    /// </summary>
    public static bool RemoveOverride(Guid id) => Overrides.RemoveAll(entry => entry.Id == id) > 0;

    /// <summary>
    /// 予約した差し替えをすべて取り消します。
    /// </summary>
    public static void ClearOverrides() => Overrides.Clear();

    /// <summary>
    /// バニラのタイマーを待たず、いますぐ波を出します (入場演出の待機は行いません)。
    /// </summary>
    /// <returns>実際に出たプレイヤー。割り当てた順。</returns>
    public static List<Player> ForceSpawn(SpawnSet wave) => Summon(wave, null, null);

    /// <summary>指定した波をバニラの増援キューに予約します。演出を持たない波は即時に割り当てます。</summary>
    public static WaveTriggerResult TriggerWave(SpawnSet wave)
    {
        if (wave is null)
            return WaveTriggerResult.None;

        if (wave.UsesVanillaIntro && TryFindVanillaWave(wave, out SpawnableWaveBase vanillaWave))
        {
            if (IsSuspended)
                return WaveTriggerResult.None;

            if (WaveManager.State != WaveQueueState.Idle || spawning)
                return WaveTriggerResult.Busy;

            if (!Candidates().Any(player => WaveSpawner.CanBeSpawned(player.ReferenceHub)))
                return WaveTriggerResult.NoCandidates;

            WaveManager.InitiateRespawn(vanillaWave);
            if (WaveManager.State != WaveQueueState.WaveSelected || !ReferenceEquals(WaveManager._nextWave, vanillaWave))
                return WaveTriggerResult.None;

            forcedWave = (vanillaWave, wave);
            return WaveTriggerResult.IntroStarted;
        }

        int assigned = ForceSpawn(wave).Count;
        return assigned > 0 ? WaveTriggerResult.SpawnedImmediately(assigned) : WaveTriggerResult.NoCandidates;
    }

    /// <summary>本体が演出を開始するフレームで使うウェーブを選定します。</summary>
    internal static bool PrepareIncomingWave(SpawnableWaveBase vanillaWave)
    {
        SpawnSet forced = ReferenceEquals(forcedWave.Source, vanillaWave) ? forcedWave.Wave : null;
        forcedWave = default;

        if (IsSuspended || spawning || !Candidates().Any(player => WaveSpawner.CanBeSpawned(player.ReferenceHub)))
        {
            pendingPlan = new PendingWavePlan(vanillaWave, null, false, false);
            return false;
        }

        Faction faction = vanillaWave.TargetFaction;
        bool miniWave = vanillaWave is IMiniWave;
        RegisteredOverride matched = forced is null
            ? FindOverride(rule => rule.MatchesIncoming(vanillaWave, faction, miniWave))
            : null;
        SpawnSet selected = forced ?? matched?.Rule.Wave ?? SpawnContext.Active.Roll(faction, miniWave, IndexSelector);
        bool allowIntro = ShouldUseVanillaIntro(selected, vanillaWave) &&
                          (vanillaWave is not NtfSpawnWave || WaveSpawnContext.ArrivingHelicopter == null);

        pendingPlan = new PendingWavePlan(vanillaWave, selected, allowIntro, forced is not null, matched?.Id);
        return allowIntro;
    }

    internal static bool IsIntroSuppressed(SpawnableWaveBase wave) =>
        pendingPlan is { AllowIntro: false } plan && ReferenceEquals(plan.VanillaWave, wave);

    /// <summary>対象者が全員いなくなった演出を終了し、次の波へ予約を持ち越さないようにします。</summary>
    internal static void CancelEmptyIntro()
    {
        if (WaveManager.State != WaveQueueState.WaveSpawning ||
            pendingPlan is not { } plan ||
            !ReferenceEquals(plan.VanillaWave, WaveManager._nextWave) ||
            plan.VanillaWave is IAnimatedWave { IsAnimationPlaying: true } ||
            WaveSpawner.AnyPlayersAvailable)
            return;

        pendingPlan = null;
        ReturnEmptyHelicopter(plan);
        WaveManager._nextWave = null;
        WaveManager.State = WaveQueueState.Idle;
    }

    /// <summary>
    /// 選定された <see cref="SpawnSet"/> が、渡されたバニラウェーブの入場演出と整合するかどうか。
    /// </summary>
    internal static bool ShouldUseVanillaIntro(SpawnSet wave, SpawnableWaveBase vanillaWave)
    {
        if (wave is null || vanillaWave is null || !wave.UsesVanillaIntro || wave.OverridePosition.HasValue)
            return false;

        return vanillaWave switch
        {
            NtfSpawnWave => !wave.IsMiniWave && wave.Vehicle == SpawnVehicle.NtfChopper,
            ChaosSpawnWave => !wave.IsMiniWave && wave.Vehicle == SpawnVehicle.ChaosVan,
            NtfMiniWave => wave.IsMiniWave && wave.Vehicle == SpawnVehicle.NtfChopper,
            ChaosMiniWave => wave.IsMiniWave && wave.Vehicle == SpawnVehicle.ChaosVan,
            _ => false,
        };
    }

    private static bool TryFindVanillaWave(SpawnSet wave, out SpawnableWaveBase vanillaWave)
    {
        vanillaWave = null;

        if (wave is null)
            return false;

        if (wave.IsMiniWave)
        {
            if (wave.Vehicle == SpawnVehicle.NtfChopper && WaveManager.TryGet<NtfMiniWave>(out NtfMiniWave ntfMini))
            {
                vanillaWave = ntfMini;
                return true;
            }

            if (wave.Vehicle == SpawnVehicle.ChaosVan && WaveManager.TryGet<ChaosMiniWave>(out ChaosMiniWave chaosMini))
            {
                vanillaWave = chaosMini;
                return true;
            }

            return false;
        }

        if (wave.Vehicle == SpawnVehicle.NtfChopper && WaveManager.TryGet<NtfSpawnWave>(out NtfSpawnWave ntfMain))
        {
            vanillaWave = ntfMain;
            return true;
        }

        if (wave.Vehicle == SpawnVehicle.ChaosVan && WaveManager.TryGet<ChaosSpawnWave>(out ChaosSpawnWave chaosMain))
        {
            vanillaWave = chaosMain;
            return true;
        }

        return false;
    }

    private static IEnumerable<Player> Candidates() => Player.List.Where(IsCandidate);

    private static bool IsCandidate(Player player) =>
        player.IsSafePlayer() && !player.IsOverwatchEnabled &&
        player.ReferenceHub.roleManager._curRole is PlayerRoles.Spectating.SpectatorRole &&
        CustomRole.Of(player) is null;

    private static void OnRespawningTeam(RespawningTeamEventArgs ev)
    {
        bool allowed = ev.IsAllowed;
        ev.IsAllowed = false;

        if (!allowed || IsSuspended || spawning || ev.Wave?.Base is not { } vanillaWave)
            return;

        WaveSpawn invocation = ReferenceEquals(waveSpawn?.Source, vanillaWave) ? waveSpawn : null;
        PendingWavePlan plan = invocation?.Plan;
        Faction faction = vanillaWave.TargetFaction;
        bool miniWave = vanillaWave is IMiniWave;
        SpawnSet selected = plan?.Wave;

        if (plan is not { Forced: true })
        {
            RegisteredOverride matched = FindOverride(rule => rule.Matches(ev, faction, miniWave));
            if (matched is not null)
            {
                Overrides.Remove(matched);
                selected = matched.Rule.Wave;
            }
            else if (plan is null || plan.OverrideId.HasValue)
            {
                selected = SpawnContext.Active.Roll(faction, miniWave, IndexSelector);
            }
        }

        WaveSpawnContext context = plan is { AllowIntro: true } && ShouldUseVanillaIntro(selected, vanillaWave)
            ? new WaveSpawnContext(vanillaWave)
            : null;

        List<Player> spawned = Summon(selected, ev, context);
        if (invocation is not null)
            invocation.Participants.AddRange(spawned.Where(player => player.IsSafePlayer()).Select(player => player.ReferenceHub));
    }

    /// <summary>本体に実際の増援メンバーを返し、空の NTF 到着を後片付けします。</summary>
    internal static List<ReferenceHub> SpawnVanillaWave(SpawnableWaveBase vanillaWave)
    {
        if (!ControlsVehicleEffects)
            return WaveSpawner.SpawnWave(vanillaWave);

        PendingWavePlan plan = ReferenceEquals(pendingPlan?.VanillaWave, vanillaWave) ? pendingPlan : null;
        if (plan is not null)
            pendingPlan = null;

        WaveSpawn previous = waveSpawn;
        WaveSpawn invocation = new(vanillaWave, plan);
        waveSpawn = invocation;

        try
        {
            List<ReferenceHub> hubs = WaveSpawner.SpawnWave(vanillaWave);
            hubs.AddRange(invocation.Participants);
            return hubs;
        }
        finally
        {
            waveSpawn = previous;
            ReturnEmptyHelicopter(plan);
        }
    }

    private static void ReturnEmptyHelicopter(PendingWavePlan plan)
    {
        if (plan is { AllowIntro: true, VanillaWave: NtfSpawnWave } &&
            WaveSpawnContext.ArrivingHelicopter is { } spawner && spawner._playersToDeploy.Count == 0)
        {
            spawner._sequenceAnimator.ServerSetArriving(false);
        }
    }

    private static RegisteredOverride FindOverride(Func<SpawnOverride, bool> matches) => Overrides
        .Where(entry => matches(entry.Rule))
        .OrderByDescending(entry => entry.Rule.Priority)
        .ThenBy(entry => entry.Sequence)
        .FirstOrDefault();

    /// <summary>
    /// 波を実際に出します。
    /// </summary>
    private static List<Player> Summon(SpawnSet wave, RespawningTeamEventArgs source, WaveSpawnContext waveContext)
    {
        if (wave is null || spawning)
            return [];

        // 自動ウェーブでは本体の出撃条件を使い、人数は SpawnSet の設定で決める。
        List<Player> candidates = source is null
            ? Candidates().ToList()
            : Candidates().Where(player => WaveSpawner.CanBeSpawned(player.ReferenceHub)).ToList();

        if (candidates.Count == 0)
            return [];

        spawning = true;
        try
        {
            SpawningEventArgs args = new(wave, SpawnContext.Active, candidates, source, PeekUnitId(wave));
            Spawning?.Invoke(args);
            if (!args.IsAllowed || args.Wave is null)
                return [];

            if (waveContext is not null && !ShouldUseVanillaIntro(args.Wave, source?.Wave?.Base))
                waveContext = null;

            // ハンドラ中に離脱・役職変更したプレイヤーを出撃させない。
            candidates.RemoveAll(player => !IsCandidate(player));
            if (candidates.Count == 0)
                return [];

            (byte? unitId, string unitName) = CommitUnit(args.Wave);
            pendingUnitId = unitId;
            if (unitId is not null)
                PlayerRoleManager.OnRoleChanged += ApplyUnitId;

            List<Player> spawned;
            try
            {
                using (WaveSpawnContext.Push(waveContext))
                    spawned = args.Wave.SpawnFor(candidates);
            }
            finally
            {
                if (unitId is not null)
                    PlayerRoleManager.OnRoleChanged -= ApplyUnitId;
                pendingUnitId = null;
            }

            if (spawned.Count > 0)
            {
                UnlockScp953Disguises(spawned);
                try
                {
                    Spawned?.Invoke(new SpawnedEventArgs(args.Wave, spawned, unitId, unitName));
                }
                catch (Exception exception)
                {
                    Log.Error($"[Slafight] ウェーブ '{args.Wave.Name}' の出撃通知で例外が発生しました: {exception}");
                }
            }

            return spawned;
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] ウェーブ '{wave.Name}' の割り当てで例外が発生しました: {exception}");
            return [];
        }
        finally
        {
            spawning = false;
        }
    }

    /// <summary>
    /// バニラの <see cref="WaveSpawner.SpawnWave"/> をキャンセルしているため、カスタムウェーブで出現した
    /// 軍隊系役職に対応する SCP-953 変装枠 (<see cref="Scp953MilitaryDisguise"/>) をここで解放します。
    /// </summary>
    private static void UnlockScp953Disguises(IReadOnlyList<Player> spawned)
    {
        try
        {
            Scp953DisguiseBase[] all = Scp953DisguiseRegistry.All;
            if (all is null || all.Length == 0)
                return;

            HashSet<RoleTypeId> spawnedRoles = [];
            foreach (Player player in spawned)
            {
                if (player?.Role is { } role)
                    spawnedRoles.Add(role.Type);
            }

            if (spawnedRoles.Count == 0)
                return;

            foreach (Scp953DisguiseBase disguise in all)
            {
                if (disguise is Scp953MilitaryDisguise { IsUnlocked: false } military &&
                    spawnedRoles.Contains(military.TargetRole))
                {
                    military.IsUnlocked = true;
                }
            }
        }
        catch (Exception exception)
        {
            Log.Debug($"[SpawnSystem] SCP-953 軍隊変装の解放に失敗しました: {exception.Message}");
        }
    }

    /// <summary>
    /// この波に配る部隊番号を決めます。FoundationStaff の波でなければ null。
    /// </summary>
    private static byte? PeekUnitId(SpawnSet wave)
    {
        if (wave?.RespawnFaction is not Faction.FoundationStaff) return null;

        return NextUnitId();
    }

    /// <summary>
    /// 次に配れる部隊番号です。まだ確定させません。使える番号が無ければ null。
    /// </summary>
    /// <remarks>部隊システムの命名もここを基点にします。</remarks>
    internal static byte? NextUnitId()
    {
        if (!NamingRulesManager.TryGetNamingRule(Team.FoundationForces, out _)) return null;

        int generated = NamingRulesManager.GeneratedNames.TryGetValue(Team.FoundationForces, out List<string> names)
            ? names.Count
            : 0;

        int next = lastIssuedUnitId < 0 ? generated : Math.Max(generated, lastIssuedUnitId + 1);

        // UnitNameId は byte 1 つ。溢れるならこちらでは触らず、バニラの採番に任せる。
        return next > byte.MaxValue ? null : (byte)next;
    }

    /// <summary>
    /// 次の部隊番号を確定し、その部隊名をバニラに作らせます。使える番号が無ければ null。
    /// </summary>
    internal static (byte? Id, string Name) IssueUnit()
    {
        if (NextUnitId() is not { } unitId) return (null, null);

        if (!NamingRulesManager.TryGetNamingRule(Team.FoundationForces, out UnitNamingRule rule)) return (null, null);

        NamingRulesManager.ServerGenerateName(Team.FoundationForces, rule);
        lastIssuedUnitId = unitId;

        // GeneratedNames はホストクライアントの受信待ちで遅れるが、
        // LastGeneratedName は GenerateNew が同期で入れるのでここで確実に読める。
        return (unitId, rule.LastGeneratedName);
    }

    /// <summary>
    /// この波に配る部隊番号と部隊名を確定します。FoundationStaff の波でなければどちらも null。
    /// </summary>
    private static (byte? Id, string Name) CommitUnit(SpawnSet wave)
    {
        if (wave?.RespawnFaction is not Faction.FoundationStaff) return (null, null);

        return IssueUnit();
    }

    /// <summary>
    /// 割り当て中のプレイヤーに、この波の部隊番号を書き込みます。
    /// </summary>
    private static void ApplyUnitId(ReferenceHub hub, PlayerRoleBase previous, PlayerRoleBase current)
    {
        if (pendingUnitId is not { } unitId) return;

        if (current is HumanRole { UsesUnitNames: true } humanRole)
            humanRole.UnitNameId = unitId;
    }

    private static void ResetRuntimeState()
    {
        Overrides.Clear();
        pendingPlan = null;
        forcedWave = default;
        waveSpawn = null;
        IsSuspended = false;
        spawning = false;
        pendingUnitId = null;
        lastIssuedUnitId = -1;
        SpawnSet.ClearHistory();
        SpawnContext.Reset();
    }

    private sealed record PendingWavePlan(
        SpawnableWaveBase VanillaWave,
        SpawnSet Wave,
        bool AllowIntro,
        bool Forced,
        Guid? OverrideId = null);

    private sealed class WaveSpawn(SpawnableWaveBase source, PendingWavePlan plan)
    {
        internal SpawnableWaveBase Source { get; } = source;
        internal PendingWavePlan Plan { get; } = plan;
        internal List<ReferenceHub> Participants { get; } = [];
    }

    private sealed class RegisteredOverride(Guid id, SpawnOverride rule, long sequence)
    {
        public Guid Id { get; } = id;

        public SpawnOverride Rule { get; } = rule;

        public long Sequence { get; } = sequence;
    }
}

/// <summary>
/// <see cref="SpawnSystem.TriggerWave"/> の実行結果です。
/// </summary>
public readonly struct WaveTriggerResult
{
    private WaveTriggerResult(WaveTriggerOutcome outcome, int assignedCount)
    {
        Outcome = outcome;
        AssignedCount = assignedCount;
    }

    public static WaveTriggerResult None => new(WaveTriggerOutcome.None, 0);
    public static WaveTriggerResult Busy => new(WaveTriggerOutcome.Busy, 0);
    public static WaveTriggerResult NoCandidates => new(WaveTriggerOutcome.NoCandidates, 0);
    public static WaveTriggerResult IntroStarted => new(WaveTriggerOutcome.IntroStarted, 0);
    public static WaveTriggerResult SpawnedImmediately(int count) => new(WaveTriggerOutcome.SpawnedImmediately, count);

    public WaveTriggerOutcome Outcome { get; }
    public int AssignedCount { get; }
}

/// <summary><see cref="SpawnSystem.TriggerWave"/> の分岐種別です。</summary>
public enum WaveTriggerOutcome
{
    None,
    NoCandidates,
    IntroStarted,
    SpawnedImmediately,
    Busy,
}
