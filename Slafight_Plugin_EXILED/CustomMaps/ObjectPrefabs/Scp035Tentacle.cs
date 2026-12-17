using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp096;
using MEC;
using PlayerRoles;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable.Schematics;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Interface;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

public enum TentacleBehaviorMode
{
    Normal,
    Restraint,
}

/// <summary>
/// 触手 NPC のラグドール抑止・SCP-096 ターゲット除外・味方 SCP からの誤射防止と被弾ひるみを仲介します。
/// </summary>
public sealed class Scp035TentacleEventHandler : EventHandlerBase
{
    public override void RegisterEvents()
    {
        Exiled.Events.Handlers.Player.SpawningRagdoll += OnSpawningRagdoll;
        Exiled.Events.Handlers.Player.Hurting += OnHurting;
        Exiled.Events.Handlers.Scp096.AddingTarget += OnScp096AddingTarget;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        Exiled.Events.Handlers.Player.SpawningRagdoll -= OnSpawningRagdoll;
        Exiled.Events.Handlers.Player.Hurting -= OnHurting;
        Exiled.Events.Handlers.Scp096.AddingTarget -= OnScp096AddingTarget;
        base.UnregisterEvents();
    }

    public override void OnServerRoundRestarted() => Scp035Tentacle.ClearNpcRegistry();

    protected override void OnDisposed() => Scp035Tentacle.ClearNpcRegistry();

    private static void OnSpawningRagdoll(SpawningRagdollEventArgs ev)
    {
        if (ev.Player != null && Scp035Tentacle.IsTentacleNpc(ev.Player.Id))
            ev.IsAllowed = false;
    }

    private static void OnScp096AddingTarget(AddingTargetEventArgs ev)
    {
        if (ev.Target != null && Scp035Tentacle.IsTentacleNpc(ev.Target.Id))
            ev.IsAllowed = false;
    }

    private static void OnHurting(HurtingEventArgs ev)
    {
        if (ev.Player == null || !Scp035Tentacle.TryGetByNpcId(ev.Player.Id, out Scp035Tentacle tentacle))
            return;

        // 味方 SCP / SCP-035 の攻撃で触手を壊さない。
        if (ev.Attacker != null && ev.Attacker.IsInTeam<ScpTeam>())
        {
            ev.IsAllowed = false;
            return;
        }

        if (ev.IsAllowed && ev.Amount > 0f)
            tentacle.NotifyDamaged();
    }
}

/// <summary>
/// SCP-035 の触手 ObjectPrefab。見た目は SCP035_Tentacle Schematic + ProceduralRigPlayer、
/// 通常モードの耐久当たり判定は不可視 NPC で受けます。
/// </summary>
public sealed class Scp035Tentacle : ObjectPrefab
{
    private const float FpcCapsuleHeight = 1.8f;
    private const float NpcUpdateInterval = 0.08f;
    private const float FadeRevealDelay = 0.16f;
    private const int GaugeSegments = 10;
    private static readonly Vector3 HiddenStagingPosition = new(0f, -450f, 0f);

    private static readonly Dictionary<int, Scp035Tentacle> ByNpcId = new();

    private Npc? npc;
    private CoroutineHandle npcLoop;
    private float createdAt;
    private int lastShownHpSegments = -1;
    private int lastShownTimeSegments = -1;
    private bool retracting;

    public TentacleBehaviorMode Mode { get; set; } = TentacleBehaviorMode.Normal;
    public Player? Owner { get; set; }
    public float RestraintPhaseOffset { get; set; }
    public bool Destructible { get; set; } = true;
    public float MaxHealth { get; set; } = 1000f;
    public float ColumnHeight { get; set; } = 2.0f;
    public float BaseThickness { get; set; } = 0.14f;
    public float AttackRange { get; set; } = 2.15f;
    public float AwarenessRange { get; set; } = 6.5f;
    public float AttackDamage { get; set; } = 35f;
    public float AttackInterval { get; set; } = 2.5f;
    public string HurtMessage { get; set; } = "SCP-035の触手に襲われた";

    internal static bool IsTentacleNpc(int playerId) => ByNpcId.ContainsKey(playerId);

    internal static bool TryGetByNpcId(int playerId, out Scp035Tentacle tentacle) =>
        ByNpcId.TryGetValue(playerId, out tentacle!);

    internal static void ClearNpcRegistry() => ByNpcId.Clear();

    protected override void OnCreate()
    {
        createdAt = Time.time;

        var data = new SerializableSchematic
        {
            SchematicName = "SCP035_Tentacle",
            Position = Position,
            Rotation = Rotation.eulerAngles,
            Scale = Scale
        };
        var schematic = ObjectSpawner.SpawnSchematic(data, new SchematicSpawnOptions { OptimizePrimitives = false });
        if (schematic == null)
        {
            Log.Warn("[Scp035Tentacle] Schematic 'SCP035_Tentacle' could not be spawned.");
            return;
        }

        SetManagedSchematic(schematic);

        if (Destructible && Mode == TentacleBehaviorMode.Normal)
            SpawnHitboxNpc();
    }

    private Scp035TentacleRig? Rig => Schematic == null
        ? null
        : ObjectPrefabInstances.GetAll<Scp035TentacleRig>().FirstOrDefault(rig => rig.Source == Schematic);

    public bool TryEmerge() => Rig?.Emerge() == true;
    public bool TryStrike(Vector3 worldPoint) => Rig?.TryStrikePoint(worldPoint) == true;

    public bool TryRetract()
    {
        if (retracting)
            return true;

        retracting = true;
        CleanupNpc(destroyNpc: true);

        if (Rig is { } rig && rig.TryRetract(Destroy))
            return true;

        Destroy();
        return true;
    }

    internal void NotifyDamaged()
    {
        if (!retracting)
            Rig?.TriggerFlinch();
    }

    private void SpawnHitboxNpc()
    {
        // 一瞬でも素の Tutorial が現場に見えないよう、見えない隔離座標へ RoleTypeId.None で湧かせて
        // Fade=255 がクライアントへ行き渡ってから触手の位置へ移動させる。
        npc = Npc.Spawn("Tentacle", RoleTypeId.None, true, HiddenStagingPosition);
        if (npc == null)
        {
            Log.Warn("[Scp035Tentacle] Failed to spawn hitbox NPC.");
            return;
        }

        ByNpcId[npc.Id] = this;
        InternalNpcRegistry.Register(npc, InternalNpcCategory.Tentacle);
        npc.HideNpcFromClientPlayerList("Scp035Tentacle:spawn");

        ScheduleDelayed(Npc.SpawnSetRoleDelay + 0.1f, ConfigureHitboxNpc);
    }

    private void ConfigureHitboxNpc()
    {
        if (retracting || npc == null || !npc.IsConnected)
        {
            CleanupNpc(destroyNpc: true);
            return;
        }

        npc.Role.Set(RoleTypeId.Tutorial, SpawnReason.ForceClass, RoleSpawnFlags.None);
        npc.Position = HiddenStagingPosition;

        float verticalScale = Mathf.Max(1f, ColumnHeight / FpcCapsuleHeight);
        float horizontalScale = Mathf.Clamp(BaseThickness * 1.6f, 0.35f, 0.8f);
        npc.Scale = new Vector3(horizontalScale, verticalScale, horizontalScale);

        npc.HideNpcFromClientPlayerList("Scp035Tentacle:post-spawn");
        npc.IsNoclipPermitted = true;
        npc.IsNoclipEnabled = true;
        npc.IsGodModeEnabled = false;
        npc.IsSpectatable = false;
        npc.EnableEffect(EffectType.Fade, 255);

        npc.MaxHealth = MaxHealth;
        npc.Health = MaxHealth;
        UpdateStatusInfo(force: true);

        ScheduleDelayed(FadeRevealDelay, ActivateHitboxNpcAtTarget);
    }

    private void ActivateHitboxNpcAtTarget()
    {
        if (retracting || npc is not { IsAlive: true })
        {
            CleanupNpc(destroyNpc: true);
            return;
        }

        npc.EnableEffect(EffectType.Fade, 255);
        npc.Position = Position;
        UpdateStatusInfo(force: true);
        npcLoop = Timing.RunCoroutine(MaintainHitboxNpc());
    }

    private IEnumerator<float> MaintainHitboxNpc()
    {
        while (!retracting)
        {
            if (npc is not { IsAlive: true })
            {
                TryRetract();
                yield break;
            }

            npc.Position = Position;
            UpdateStatusInfo();
            yield return Timing.WaitForSeconds(NpcUpdateInterval);
        }
    }

    private void UpdateStatusInfo(bool force = false)
    {
        if (npc == null)
            return;

        float health = Mathf.Max(0f, npc.Health);
        float maxHp = Mathf.Max(1f, MaxHealth);
        float hpRatio = Mathf.Clamp01(health / maxHp);
        int hpSegments = ComputeFilledSegments(hpRatio);

        bool hasTimer = AutoDestroyEnabled && AutoDestroyTime > 0f;
        float timeRatio = hasTimer ? Mathf.Clamp01((AutoDestroyTime - (Time.time - createdAt)) / AutoDestroyTime) : -1f;
        int timeSegments = hasTimer ? ComputeFilledSegments(timeRatio) : -1;

        if (!force && hpSegments == lastShownHpSegments && timeSegments == lastShownTimeSegments)
            return;

        lastShownHpSegments = hpSegments;
        lastShownTimeSegments = timeSegments;

        string hpColor = hpSegments > 6 ? ServerColors.Emerald : hpSegments > 3 ? ServerColors.Yellow : ServerColors.Crimson;
        string hpGauge = BuildGauge(hpSegments, hpColor);

        if (hasTimer)
        {
            string timeColor = timeSegments > 3 ? ServerColors.Cyan : ServerColors.Pumpkin;
            string timeGauge = BuildGauge(timeSegments, timeColor);

            npc.CustomInfo =
                $"<color={ServerColors.Red}>Tentacle</color>\n" +
                $"<color={ServerColors.White}>HP: </color>{hpGauge}\n" +
                $"<color={ServerColors.White}>REMAINING TIME: </color>{timeGauge}";
        }
        else
        {
            npc.CustomInfo =
                $"<color={ServerColors.Red}>Tentacle</color>\n" +
                $"<color={ServerColors.White}>HP: </color>{hpGauge}";
        }

        npc.InfoArea = PlayerInfoArea.CustomInfo;
    }

    private static int ComputeFilledSegments(float ratio)
    {
        float clamped = Mathf.Clamp01(ratio);
        return clamped <= 0f ? 0 : Mathf.Clamp(Mathf.CeilToInt(clamped * GaugeSegments), 1, GaugeSegments);
    }

    private static string BuildGauge(int filled, string filledColorHex)
    {
        filled = Mathf.Clamp(filled, 0, GaugeSegments);
        int empty = GaugeSegments - filled;

        // SCP:SL の CustomInfo クライアント側パーサに合わせて <color=#XXXXXX>...</color> と
        // 純 ASCII の枠・バー文字のみで構成する（<#...> や <b> はクライアント側で noparse される）。
        var sb = new StringBuilder(96);
        sb.Append($"<color={ServerColors.White}>(</color>");
        if (filled > 0)
        {
            sb.Append("<color=").Append(filledColorHex).Append('>');
            sb.Append('|', filled);
            sb.Append("</color>");
        }

        if (empty > 0)
        {
            sb.Append($"<color={ServerColors.Nickel}>");
            sb.Append('|', empty);
            sb.Append("</color>");
        }

        sb.Append($"<color={ServerColors.White}>)</color>");
        return sb.ToString();
    }

    private void CleanupNpc(bool destroyNpc)
    {
        if (npcLoop.IsRunning)
            Timing.KillCoroutines(npcLoop);
        npcLoop = default;

        if (npc == null)
            return;

        int npcId = npc.Id;
        ByNpcId.Remove(npcId);
        InternalNpcRegistry.Unregister(npcId);

        if (destroyNpc)
        {
            try
            {
                npc.Destroy();
            }
            catch
            {
                // ignore
            }
        }

        npc = null;
    }

    public override bool HandleModCommand(ArraySegment<string> args, out string response)
    {
        if (args.Count == 0)
        {
            response = "Subcommands: emerge, strike, retract";
            return false;
        }

        string sub = args.At(0).ToLowerInvariant();
        switch (sub)
        {
            case "emerge":
                bool emerged = TryEmerge();
                response = emerged ? "Tentacle emerging." : "Tentacle cannot emerge right now.";
                return emerged;
            case "strike":
                Vector3 target = Position + Rotation * Vector3.forward * 1.8f;
                bool struck = TryStrike(target);
                response = struck ? "Tentacle striking." : "Tentacle cannot strike right now.";
                return struck;
            case "retract":
                bool retracted = TryRetract();
                response = retracted ? "Tentacle retracting." : "Tentacle cannot retract right now.";
                return retracted;
            default:
                response = $"Unknown subcommand '{sub}'. Available: emerge, strike, retract";
                return false;
        }
    }

    protected override IEnumerator<float> AutoDestroy()
    {
        yield return Timing.WaitForSeconds(AutoDestroyTime);
        TryRetract();
    }

    protected override void OnDestroy()
    {
        retracting = true;
        CleanupNpc(destroyNpc: true);
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        retracting = true;
        CleanupNpc(destroyNpc: false);
        base.OnRoundRestarting();
    }
}

/// <summary>
/// MainParts に紐づくプロシージャルリグ制御。周囲の敵への動的追従・複数パターンの打撃・拘束モーションを駆動します。
/// </summary>
public sealed class Scp035TentacleRig : ObjectPrefab, IObjectPrefabMarkerReceiver
{
    private enum Motion { Hidden, Emerging, Idle, Restraining, Striking, Flinching, Retracting }

    private const float WatchInterval = 0.14f;
    private const float FlinchCooldown = 0.65f;
    private const float VerticalDetectLimit = 2.6f;

    private Motion motion;
    private SchematicObjectPrefabObject? marker;
    private ProceduralRigPlayer? player;
    private Scp035Tentacle? ownerPrefab;
    private TentacleMotionSeed seed;
    private TentacleStrikeStyle lastStyle = (TentacleStrikeStyle)(-1);

    private CoroutineHandle watch;
    private CoroutineHandle impactHandle;
    private float nextStrike;
    private float nextFlinch;
    private float idleStartTime;
    private float lastIdleSampleTime;
    private float currentYaw;
    private float desiredYaw;
    private float currentAlertness;
    private float desiredAlertness;
    private float currentPitchBias;
    private float desiredPitchBias;

    internal SchematicObject? Source => marker == null ? null : marker.Schematic;
    public override bool FollowMarkerTransform => false;
    public override bool IsSaveable { get; set; } = false;
    protected override float SetupDelay => 0f;

    public string EmergeSoundFile { get; set; } = AudioPaths.Objects.TentacleEmerge;
    public string StrikeSoundFile { get; set; } = AudioPaths.Objects.TentacleStrike;
    public string RetractSoundFile { get; set; } = AudioPaths.Objects.TentacleRetract;

    private bool IsRestraintMode => ownerPrefab?.Mode == TentacleBehaviorMode.Restraint;
    private float AttackRange => ownerPrefab?.AttackRange ?? 2.15f;
    private float AwarenessRange => ownerPrefab?.AwarenessRange ?? 6.5f;
    private float AttackDamage => ownerPrefab?.AttackDamage ?? 35f;
    private float AttackInterval => ownerPrefab?.AttackInterval ?? 2.5f;
    private string HurtMessage => ownerPrefab?.HurtMessage ?? "SCP-035の触手に襲われた";

    public void BindMarker(SchematicObjectPrefabObject value) => marker = value;

    protected override void OnSetup()
    {
        if (!marker || !Source)
            return;

        PrimitiveOptimizationManager.PromoteSchematic(Source!);
        ownerPrefab = ObjectPrefabInstances.GetAll<Scp035Tentacle>().FirstOrDefault(t => t.Schematic == Source);
        seed = TentacleMotionSeed.CreateRandom();
        player = new ProceduralRigPlayer(marker.transform, "", "1", "1/2", "1/2/3", "1/2/3/4");

        Emerge();

        if (!IsRestraintMode)
            watch = Timing.RunCoroutine(WatchAndTrack());
    }

    public bool Emerge()
    {
        if (player == null || motion != Motion.Hidden)
            return false;

        motion = Motion.Emerging;
        PlaySound(EmergeSoundFile, "emerge");

        if (IsRestraintMode)
        {
            player.Play(
                TentaclePoses.RestraintEmergeSeconds,
                (i, t) => TentaclePoses.RestraintEmerge(i, t, seed),
                onComplete: BeginRestraintLoop);
        }
        else
        {
            player.Play(
                TentaclePoses.EmergeSeconds,
                (i, t) => TentaclePoses.Emerge(i, t, seed),
                onComplete: EnterDynamicIdle);
        }

        return true;
    }

    private void BeginRestraintLoop()
    {
        if (player == null || player.IsDisposed || motion == Motion.Retracting)
            return;

        motion = Motion.Restraining;
        float phaseOffset = ownerPrefab?.RestraintPhaseOffset ?? 0f;
        player.Play(
            TentaclePoses.RestraintCycleSeconds,
            (i, t) => TentaclePoses.RestraintBind(i, t, phaseOffset, seed),
            loop: true,
            blendSeconds: 0.08f);
    }

    private void EnterDynamicIdle()
    {
        if (player == null || player.IsDisposed || motion == Motion.Retracting)
            return;

        motion = Motion.Idle;
        idleStartTime = Time.time;
        lastIdleSampleTime = Time.time;
        player.Play(
            TentaclePoses.DynamicIdleLoopSeconds,
            SampleDynamicIdle,
            loop: true,
            blendSeconds: 0.24f);
    }

    private RigOffset SampleDynamicIdle(int joint, float _)
    {
        float now = Time.time;
        if (joint == 0)
        {
            float dt = Mathf.Clamp(now - lastIdleSampleTime, 0f, 0.1f);
            lastIdleSampleTime = now;

            float turnRate = Mathf.Lerp(110f, 290f, desiredAlertness);
            currentYaw = Mathf.MoveTowardsAngle(currentYaw, desiredYaw, turnRate * dt);
            currentAlertness = Mathf.MoveTowards(currentAlertness, desiredAlertness, 2.4f * dt);
            currentPitchBias = Mathf.MoveTowards(currentPitchBias, desiredPitchBias, 36f * dt);
        }

        return TentaclePoses.DynamicIdle(
            joint,
            now - idleStartTime,
            seed,
            currentYaw,
            currentAlertness,
            currentPitchBias);
    }

    public bool TryStrikePoint(Vector3 worldPoint) => TryStrikeInternal(worldPoint, target: null);

    private bool TryStrikeTarget(Player target) => TryStrikeInternal(target.Position, target);

    private bool TryStrikeInternal(Vector3 worldPoint, Player? target)
    {
        if (player == null || !marker || !Source || motion != Motion.Idle || Time.time < nextStrike)
            return false;

        Vector3 localTarget = Source.transform.InverseTransformPoint(worldPoint);
        float targetYaw = Mathf.Atan2(localTarget.x, localTarget.z) * Mathf.Rad2Deg;
        float pitchBias = ComputePitchBias(localTarget);
        float startYaw = currentYaw;
        TentacleStrikeStyle style = PickNextStrikeStyle();
        float duration = TentaclePoses.GetStrikeDuration(style);
        float impactDelay = duration * TentaclePoses.GetStrikeImpactTime(style);

        motion = Motion.Striking;
        nextStrike = Time.time + Mathf.Max(duration + 0.1f, AttackInterval);
        currentYaw = targetYaw;
        desiredYaw = targetYaw;
        PlaySound(StrikeSoundFile, "strike");

        player.Play(
            duration,
            (i, t) => TentaclePoses.Strike(i, t, startYaw, targetYaw, pitchBias, style, seed),
            blendSeconds: 0.10f,
            onComplete: EnterDynamicIdle);

        if (target != null)
        {
            if (impactHandle.IsRunning)
                Timing.KillCoroutines(impactHandle);

            uint targetNetId = target.GetNetId();
            impactHandle = Timing.CallDelayed(impactDelay, () => ApplyStrikeImpact(targetNetId));
        }

        return true;
    }

    private void ApplyStrikeImpact(uint targetNetId)
    {
        impactHandle = default;

        if (!marker || motion != Motion.Striking)
            return;

        if (Player.Get(targetNetId) is not { } target || !IsValidEnemy(target))
            return;

        Vector3 delta = target.Position - marker.transform.position;
        float horizontalSqr = delta.x * delta.x + delta.z * delta.z;
        float maxRange = AttackRange + 0.55f;
        if (horizontalSqr > maxRange * maxRange || Mathf.Abs(delta.y) > VerticalDetectLimit)
            return;

        target.Hurt(AttackDamage, HurtMessage);
        Player? owner = ownerPrefab?.Owner;
        if (owner != null && owner.IsSafePlayer() && owner.IsAlive)
            owner.ShowHitMarker();
    }

    public void TriggerFlinch()
    {
        if (player == null || player.IsDisposed || IsRestraintMode || motion != Motion.Idle || Time.time < nextFlinch)
            return;

        motion = Motion.Flinching;
        nextFlinch = Time.time + FlinchCooldown;
        float frozenYaw = currentYaw;
        player.Play(
            TentaclePoses.FlinchSeconds,
            (i, t) => TentaclePoses.Flinch(i, t, frozenYaw, seed),
            blendSeconds: 0.05f,
            onComplete: EnterDynamicIdle);
    }

    public bool TryRetract(Action? onHidden = null)
    {
        if (player == null || motion is Motion.Hidden or Motion.Retracting)
            return false;

        if (impactHandle.IsRunning)
            Timing.KillCoroutines(impactHandle);
        impactHandle = default;

        motion = Motion.Retracting;
        PlaySound(RetractSoundFile, "retract");

        if (IsRestraintMode)
        {
            player.Play(
                TentaclePoses.RestraintRetractSeconds,
                (i, t) => TentaclePoses.RestraintRetract(i, t, seed),
                blendSeconds: 0.08f,
                onComplete: () =>
                {
                    motion = Motion.Hidden;
                    onHidden?.Invoke();
                });
        }
        else
        {
            player.Play(
                TentaclePoses.RetractSeconds,
                (i, t) => TentaclePoses.Retract(i, t, seed),
                blendSeconds: 0.16f,
                onComplete: () =>
                {
                    motion = Motion.Hidden;
                    onHidden?.Invoke();
                });
        }

        return true;
    }

    private TentacleStrikeStyle PickNextStrikeStyle()
    {
        TentacleStrikeStyle chosen;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            chosen = (TentacleStrikeStyle)UnityEngine.Random.Range(0, 4);
            if (chosen != lastStyle)
            {
                lastStyle = chosen;
                return chosen;
            }
        }

        lastStyle = TentacleStrikeStyle.OverheadSlam;
        return lastStyle;
    }

    private static float ComputePitchBias(Vector3 localTarget)
    {
        float horizontal = Mathf.Sqrt(localTarget.x * localTarget.x + localTarget.z * localTarget.z);
        float heightOffset = (localTarget.y - 1.15f);
        return Mathf.Clamp(-heightOffset * 14f + Mathf.Clamp(2.0f - horizontal, -0.5f, 1.0f) * 6f, -18f, 18f);
    }

    private void PlaySound(string fileName, string phase)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !marker)
            return;

        SpeakerApi.Play(
            fileName,
            $"scp035-tentacle-{ObjectInstanceID}-{phase}",
            marker.transform.position,
            destroyOnEnd: true,
            isSpatial: true,
            maxDistance: 14f,
            minDistance: 1f);
    }

    private IEnumerator<float> WatchAndTrack()
    {
        while (marker && Source)
        {
            yield return Timing.WaitForSeconds(WatchInterval);
            if (!marker || !Source || motion == Motion.Retracting)
                continue;

            Player? nearest = FindNearestEnemy(AwarenessRange, out float horizontalSqr);
            if (nearest != null)
            {
                Vector3 localTarget = Source.transform.InverseTransformPoint(nearest.Position);
                desiredYaw = Mathf.Atan2(localTarget.x, localTarget.z) * Mathf.Rad2Deg;
                desiredPitchBias = ComputePitchBias(localTarget);
                float dist = Mathf.Sqrt(horizontalSqr);
                desiredAlertness = Mathf.Clamp01(1f - Mathf.InverseLerp(AttackRange * 0.7f, AwarenessRange, dist));

                if (motion == Motion.Idle && Time.time >= nextStrike && horizontalSqr <= AttackRange * AttackRange)
                    TryStrikeTarget(nearest);
            }
            else
            {
                desiredAlertness = 0f;
                desiredPitchBias = 0f;
            }
        }
    }

    private Player? FindNearestEnemy(float maxRange, out float nearestHorizontalSqr)
    {
        nearestHorizontalSqr = maxRange * maxRange;
        if (!marker)
            return null;

        Vector3 origin = marker.transform.position;
        Player? nearest = null;
        foreach (Player candidate in Player.List)
        {
            if (!IsValidEnemy(candidate))
                continue;

            Vector3 delta = candidate.Position - origin;
            if (Mathf.Abs(delta.y) > VerticalDetectLimit)
                continue;

            float sqr = delta.x * delta.x + delta.z * delta.z;
            if (sqr >= nearestHorizontalSqr)
                continue;

            nearestHorizontalSqr = sqr;
            nearest = candidate;
        }

        return nearest;
    }

    private static bool IsValidEnemy(Player? candidate)
    {
        if (candidate == null || !candidate.IsSafePlayer() || !candidate.IsAlive)
            return false;

        if (InternalNpcRegistry.IsManaged(candidate.Id))
            return false;

        return !candidate.IsInTeam<ScpTeam>();
    }

    private void Release(bool roundRestart)
    {
        if (watch.IsRunning)
            Timing.KillCoroutines(watch);
        watch = default;

        if (impactHandle.IsRunning)
            Timing.KillCoroutines(impactHandle);
        impactHandle = default;

        if (roundRestart)
            player?.ReleaseRoundState();
        else
            player?.Dispose();

        player = null;
        marker = null;
        ownerPrefab = null;
    }

    protected override void OnDestroy() => Release(false);
    protected override void OnRoundRestarting() => Release(true);
}
