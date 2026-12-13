using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Server;
using PlayerRoles;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;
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
    public static List<Player> ForceSpawn(SpawnSet wave) => Summon(wave, null,
        new WaveSpawnContext(SpawnReason.ForceClass, false, false, false, false));

    /// <summary>
    /// 指定した波を入場演出付きで発火します。
    /// バニラ演出が利用でき <see cref="WaveManager.State"/> が待機中なら通常の 15.0 入場演出から開始し、
    /// 利用できない場合 (別地点スポーン波・別ウェーブ実行中など) は即時スポーンへフォールバックします。
    /// </summary>
    public static WaveTriggerResult TriggerWave(SpawnSet wave)
    {
        if (wave is null)
            return WaveTriggerResult.None;

        if (Candidates().Count == 0)
            return WaveTriggerResult.NoCandidates;

        if (wave.UsesVanillaIntro &&
            WaveManager.State == WaveQueueState.Idle &&
            TryFindVanillaWave(wave, out SpawnableWaveBase vanillaWave))
        {
            Guid overrideId = AddOverride(new SpawnOverride(wave)
            {
                SourceFaction = vanillaWave.TargetFaction,
                SourceIsMiniWave = vanillaWave is IMiniWave,
                Priority = int.MaxValue,
            });

            WaveManager.InitiateRespawn(vanillaWave);

            if (WaveManager.State != WaveQueueState.Idle)
                return WaveTriggerResult.IntroStarted;

            RemoveOverride(overrideId);
        }

        int assigned = ForceSpawn(wave).Count;
        return assigned > 0 ? WaveTriggerResult.SpawnedImmediately(assigned) : WaveTriggerResult.NoCandidates;
    }

    /// <summary>
    /// バニラウェーブの入場演出が始まる直前に呼ばれ、実際に出す <see cref="SpawnSet"/> を事前選定します。
    /// 返り値が true ならバニラ演出 (ヘリ降下・カオス車両・ミニウェーブ) をそのまま再生します。
    /// </summary>
    internal static bool PrepareIncomingWave(SpawnableWaveBase vanillaWave)
    {
        pendingPlan = null;

        if (IsSuspended || spawning || vanillaWave is null)
            return false;

        Faction faction = vanillaWave.TargetFaction;
        bool miniWave = vanillaWave is IMiniWave;

        SpawnSet selected = null;
        Guid? overrideId = null;

        if (PeekIncomingOverride(vanillaWave, faction, miniWave) is { } matchedOverride)
        {
            selected = matchedOverride.Rule.Wave;
            overrideId = matchedOverride.Id;
        }
        else if (faction is Faction.FoundationStaff or Faction.FoundationEnemy)
        {
            selected = SpawnContext.Active.Roll(faction, miniWave, IndexSelector);
        }

        bool allowVanillaIntro = ShouldUseVanillaIntro(selected, vanillaWave);
        pendingPlan = new PendingWavePlan(vanillaWave, selected, allowVanillaIntro, overrideId);

        return allowVanillaIntro;
    }

    /// <summary>
    /// 選定された <see cref="SpawnSet"/> が、渡されたバニラウェーブの入場演出と整合するかどうか。
    /// </summary>
    internal static bool ShouldUseVanillaIntro(SpawnSet wave, SpawnableWaveBase vanillaWave)
    {
        if (wave is null || vanillaWave is null || !wave.UsesVanillaIntro)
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

    /// <summary>
    /// この波の対象になりうるプレイヤーです。カスタム役職を持つ観戦者は除きます。
    /// </summary>
    private static List<Player> Candidates()
    {
        return
        [
            .. Player.List
                .Where(player => player.IsSafePlayer() &&
                                 player.Role.Type is RoleTypeId.Spectator &&
                                 CustomRole.Of(player) is null)
        ];
    }

    private static void OnRespawningTeam(RespawningTeamEventArgs ev)
    {
        // バニラのウェーブは常に取り消す。誰を出すかはこちらが決める。
        ev.IsAllowed = false;

        PendingWavePlan plan = pendingPlan;
        pendingPlan = null;

        SpawnableWaveBase vanillaWave = ev.Wave?.Base;

        if (IsSuspended || spawning)
        {
            EnsureHelicopterNotStuck(vanillaWave);
            return;
        }

        Faction faction = ev.NextKnownTeam;
        bool miniWave = vanillaWave is IMiniWave || (ev.Wave?.IsMiniWave ?? false);

        SpawnSet selected = null;
        bool playedVanillaIntro = false;

        // 事前選定と同一のバニラウェーブであれば、演出開始時に決めた波をそのまま使う。
        // ただし Predicate 付きの予約が直前に積まれた場合はそちらを優先する。
        if (TakePredicateOverride(ev, faction, miniWave) is { } predicateForced)
        {
            selected = predicateForced;
            playedVanillaIntro = plan is not null && ReferenceEquals(plan.VanillaWave, vanillaWave) && plan.AllowVanillaIntro;
        }
        else if (plan is not null && ReferenceEquals(plan.VanillaWave, vanillaWave))
        {
            if (plan.ConsumedOverrideId is { } overrideId)
                RemoveOverride(overrideId);

            selected = plan.PlannedWave;
            playedVanillaIntro = plan.AllowVanillaIntro;
        }
        else if (TakeOverride(ev, faction, miniWave) is { } forced)
        {
            selected = forced;
            playedVanillaIntro = ShouldUseVanillaIntro(selected, vanillaWave);
        }
        else if (faction is Faction.FoundationStaff or Faction.FoundationEnemy)
        {
            selected = SpawnContext.Active.Roll(faction, miniWave, IndexSelector);
            playedVanillaIntro = ShouldUseVanillaIntro(selected, vanillaWave);
        }

        if (selected is null)
        {
            EnsureHelicopterNotStuck(vanillaWave);
            return;
        }

        bool useVanillaIntro = playedVanillaIntro && ShouldUseVanillaIntro(selected, vanillaWave);
        bool isHelicopterIntro = useVanillaIntro && vanillaWave is NtfSpawnWave && HelicopterSequenceAnimator.IsAnimationPlaying;
        SpawnReason reason = useVanillaIntro
            ? (miniWave ? SpawnReason.RespawnMiniwave : SpawnReason.Respawn)
            : SpawnReason.ForceClass;

        WaveSpawnContext waveContext = new(
            reason,
            useVanillaIntro,
            playedVanillaIntro,
            isHelicopterIntro,
            suppressIntroScreen: isHelicopterIntro);

        Summon(selected, ev, waveContext);
        EnsureHelicopterNotStuck(vanillaWave);
    }

    private static RegisteredOverride PeekIncomingOverride(SpawnableWaveBase vanillaWave, Faction faction, bool miniWave)
    {
        return Overrides
            .Where(entry => entry.Rule.MatchesIncoming(vanillaWave, faction, miniWave))
            .OrderByDescending(entry => entry.Rule.Priority)
            .ThenBy(entry => entry.Sequence)
            .FirstOrDefault();
    }

    private static SpawnSet TakePredicateOverride(RespawningTeamEventArgs ev, Faction faction, bool miniWave)
    {
        RegisteredOverride match = Overrides
            .Where(entry => entry.Rule.Predicate is not null && entry.Rule.Matches(ev, faction, miniWave))
            .OrderByDescending(entry => entry.Rule.Priority)
            .ThenBy(entry => entry.Sequence)
            .FirstOrDefault();

        if (match is null) return null;

        Overrides.Remove(match);

        return match.Rule.Wave;
    }

    /// <summary>
    /// NTF ヘリが到着したにもかかわらず降下対象が 0 人だった場合、<see cref="WaveManager.OnWaveSpawned"/> が
    /// 自動帰還フラグを落としてヘリがホバリングし続けるのを防ぐため即座に帰還させます。
    /// </summary>
    private static void EnsureHelicopterNotStuck(SpawnableWaveBase vanillaWave)
    {
        if (vanillaWave is not NtfSpawnWave || !HelicopterSequenceAnimator.IsAnimationPlaying)
            return;

        HelicopterSequenceSpawner spawner = HelicopterSequenceSpawner.Singleton;
        if (spawner == null || spawner._playersToDeploy.Count > 0)
            return;

        spawner._sequenceAnimator?.ServerSetArriving(false);
        Log.Debug("[SpawnSystem] NTF ヘリ降下対象が 0 人のため、ヘリを即時帰還させました。");
    }

    /// <summary>
    /// 条件に合う差し替えを 1 つ取り出します。優先度が高いものを、同じなら先に予約したものを選びます。
    /// </summary>
    private static SpawnSet TakeOverride(RespawningTeamEventArgs ev, Faction faction, bool miniWave)
    {
        RegisteredOverride match = Overrides
            .Where(entry => entry.Rule.Matches(ev, faction, miniWave))
            .OrderByDescending(entry => entry.Rule.Priority)
            .ThenBy(entry => entry.Sequence)
            .FirstOrDefault();

        if (match is null) return null;

        Overrides.Remove(match);

        return match.Rule.Wave;
    }

    /// <summary>
    /// 波を実際に出します。
    /// </summary>
    private static List<Player> Summon(SpawnSet wave, RespawningTeamEventArgs source, WaveSpawnContext waveContext)
    {
        if (wave is null) return [];

        List<Player> candidates = Candidates();

        if (candidates.Count == 0) return [];

        SpawningEventArgs spawningArgs = new SpawningEventArgs(wave, SpawnContext.Active, candidates, source, PeekUnitId(wave));
        Spawning?.Invoke(spawningArgs);

        if (!spawningArgs.IsAllowed || spawningArgs.Wave is null) return [];

        // Spawning ハンドラで別種の波へ差し替えられた場合、元のバニラ演出と整合しなければ通常スポーンへ落とす。
        if (waveContext is { UseVanillaIntro: true } &&
            !ReferenceEquals(spawningArgs.Wave, wave) &&
            !ShouldUseVanillaIntro(spawningArgs.Wave, source?.Wave?.Base))
        {
            waveContext = new WaveSpawnContext(
                SpawnReason.ForceClass,
                useVanillaIntro: false,
                playedVanillaIntro: waveContext.PlayedVanillaIntro,
                isHelicopterIntro: false,
                suppressIntroScreen: false);
        }

        // 波が差し替えられていることがあるので、実際に出す波で採番する。
        (byte? unitId, string unitName) = CommitUnit(spawningArgs.Wave);

        spawning = true;
        pendingUnitId = unitId;

        if (unitId is not null)
            PlayerRoleManager.OnRoleChanged += ApplyUnitId;

        List<Player> spawned;

        try
        {
            using (WaveSpawnContext.Push(waveContext))
            {
                spawned = spawningArgs.Wave.SpawnFor(candidates);
            }
        }
        catch (Exception exception)
        {
            Log.Error($"[Slafight] ウェーブ '{wave.Name}' の割り当てで例外が発生しました: {exception}");

            return [];
        }
        finally
        {
            if (unitId is not null)
                PlayerRoleManager.OnRoleChanged -= ApplyUnitId;

            pendingUnitId = null;
            spawning = false;
        }

        if (spawned.Count == 0) return spawned;

        UnlockScp953Disguises(spawned);

        Spawned?.Invoke(new SpawnedEventArgs(spawningArgs.Wave, spawned, unitId, unitName));

        return spawned;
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
        IsSuspended = false;
        spawning = false;
        pendingUnitId = null;
        lastIssuedUnitId = -1;
        SpawnSet.ClearHistory();
        SpawnContext.Reset();
    }

    private sealed class PendingWavePlan(
        SpawnableWaveBase vanillaWave,
        SpawnSet plannedWave,
        bool allowVanillaIntro,
        Guid? consumedOverrideId)
    {
        public SpawnableWaveBase VanillaWave { get; } = vanillaWave;
        public SpawnSet PlannedWave { get; } = plannedWave;
        public bool AllowVanillaIntro { get; } = allowVanillaIntro;
        public Guid? ConsumedOverrideId { get; } = consumedOverrideId;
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
}
