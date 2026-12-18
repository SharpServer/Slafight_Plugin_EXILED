using System;
using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Items;
using Footprinting;
using InventorySystem.Items;
using InventorySystem.Items.Autosync;
using InventorySystem.Items.Firearms.Attachments;
using InventorySystem.Items.ThrowableProjectiles;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using MEC;
using Mirror;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Thirdperson.Subcontrollers;
using PlayerRoles.PlayableScps.Scp096;
using PlayerRoles.PlayableScps.Scp106;
using PlayerRoles.PlayableScps.Scp173;
using PlayerRoles.PlayableScps.Scp939;
using PlayerRoles.PlayableScps.Scp953;
using PlayerRoles.PlayableScps.Scp953.Disguises;
using PlayerRoles.Subroutines;
using PlayerStatsSystem;
using RelativePositioning;
using UnityEngine;
using Firearm = Exiled.API.Features.Items.Firearm;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// 1 人のダミーを、プレイヤーと同じ入力 (行き先・視線・キー) で演技させます。
/// </summary>
/// <remarks>
/// 歩きは <c>FpcMotor.ReceivedPosition</c> に少し先の位置を渡し、本物の CharacterController に歩かせます。
/// 毎フレーム位置を書き込むと速度と接地が壊れ、歩行アニメも足音も出ないためです。射撃と SCP の能力も
/// 本物の処理を通すので、銃口炎・着弾・出血・死体まで通常のプレイと同じになります。<br/>
/// 演技指示 (<see cref="SceneActionPin.Type"/>):
/// <list type="bullet">
/// <item><c>cast</c> 役職を替えて登場 (Text=役職, Items=所持品)。Duration を書くとその秒数だけ舞台袖で支度し、
/// 姿を見せずに構え・歩き出し・射撃を始めておける (本番の <see cref="EntranceLead"/> 秒前に姿を、本番の瞬間に銃声を出す。
/// 直前のカットに写り込むときは Value で短くする)。<c>exit</c> 舞台袖へ下がる</item>
/// <item><c>look</c> Target か Position を見続ける (Duration=0 で次の look まで, Text=<c>free</c> で解除)。<c>face</c> 表情 (Text)</item>
/// <item><c>equip</c> 持ち替え (Text=<c>GunE11SR:Flashlight+HoloSight</c>, 空で素手)。<c>ads</c> 覗き込み</item>
/// <item><c>shoot</c> Target を狙って Duration 秒撃つ (Value&gt;0 なら Value 秒間隔の単射)。<c>reload</c></item>
/// <item><c>throw</c> 投擲。約 1.35 秒後に手を離れ、そこから Duration 秒後に Target の足元で起爆 (Text=アイテム)</item>
/// <item><c>ability</c> SCP の能力 (Text=attack / lunge / rage / charge / calm / rise / sink / sound)。<c>key</c> 任意のキー (Text=ActionName)</item>
/// <item>SCP-953 の <c>ability</c>: <c>disguise:役職</c> (Target を書けばその人になりすます)、<c>reveal</c>、<c>hunt</c> (狩りの構えの切替)、
/// <c>pounce</c>、<c>grapple:kill</c> / <c>grapple:disguise</c> (Target の首を掴み、Duration 秒後に殺す / 姿を奪う)</item>
/// <item><c>jump</c>, <c>effect</c> ステータス効果 (Text, Value=強度)</item>
/// <item><c>kill</c> 死ぬ (Text=死因, Target=殺した相手, Value=吹き飛ぶ速さ)</item>
/// </list>
/// </remarks>
internal sealed class FilmmakerActorDriver
{
    /// <summary>台本にない弾や爆風で倒れないための体力。被弾の反応は普通に出る。</summary>
    private const float PlotArmorHealth = 100000f;

    private const float EyeHeight = FilmmakerAnimationClip.DefaultEyeHeight;

    /// <summary>これ以上軌道から離れ、<see cref="StuckSeconds"/> 続いたら瞬間移動で追いつかせる。</summary>
    private const float StuckDistance = 1.2f;
    private const float StuckSeconds = 0.35f;

    private const float DriftSeconds = 1.6f;

    /// <summary>本番の何秒前に姿を出すか。足運びと向きの補間が、カメラの切り替わる前に落ち着く長さ。</summary>
    private const float EntranceLead = 0.45f;

    /// <summary>瞬間移動のたびに姿を消しておく秒数。短い距離をクライアントの補間に滑らせない。</summary>
    private const float HopSeconds = 0.05f;

    private const float ThrowWindup = 0.45f;

    /// <summary>振りかぶりのうち、ゲームが投げてよいと認める割合 (0.8) に少し足したもの。</summary>
    private const float ThrowReadyRatio = 0.82f;

    private readonly FilmmakerScenePlayer owner;
    private readonly List<CoroutineHandle> routines = [];
    private readonly HashSet<ActionName> heldKeys = [];

    private SceneActorTrack track;
    private SceneMotionPath path;

    private int castIndex = int.MinValue;
    private int cutIndex = int.MinValue;
    private float roleReadyAt;
    private float stuckFor;

    /// <summary>本番の時刻。舞台袖で支度しない登場なら 0。</summary>
    private float onAirAt;
    private float entranceLead = EntranceLead;
    private bool placed;
    private float hopUntil;

    /// <summary>
    /// ラペリングや突進など台本の外で動いた分。立っている間は着いた場所に留め、次に歩き出してから軌道へ合流させる。
    /// </summary>
    private Vector3 drift;
    private float driftLeft;
    private bool wasRappelling;
    private bool wasRunning;
    private bool itemsPending;
    private List<string> castItems = [];

    private float yaw;
    private float pitch;
    private float yawVelocity;
    private float pitchVelocity;
    private float recoil;
    private readonly float noiseSeed;

    private SceneActionPin lookCue;
    private float lookUntil;
    private SceneActionPin fireCue;
    private float fireUntil;
    private float nextTap;
    private float runUntil;
    private SceneActionPin runCue;
    private SceneActionPin pendingKill;
    private float pendingKillDeadline;
    private bool dying;

    public FilmmakerActorDriver(FilmmakerScenePlayer owner, SceneActorTrack track, Npc npc)
    {
        this.owner = owner;
        Npc = npc;
        Hub = npc.ReferenceHub;
        NetId = Hub.netId;
        noiseSeed = Math.Abs((track.Id ?? "").GetHashCode() % 1000);
        SetTrack(track);
    }

    public Npc Npc { get; }

    public string TrackId => track.Id;

    public ReferenceHub Hub { get; }

    public uint NetId { get; }

    private FirstPersonMovementModule Module =>
        Hub != null && Hub.roleManager.CurrentRole is IFpcRole { FpcModule: { ModuleReady: true } module } ? module : null;

    /// <summary>演じられる状態 (生きていて移動処理の準備が済んでいる) か。</summary>
    public bool IsOnStage => Npc is { IsConnected: true } && Module != null;

    public Vector3 EyePosition => Hub != null && Hub.PlayerCameraReference != null ? Hub.PlayerCameraReference.position : Npc.Position + Vector3.up * EyeHeight;

    /// <summary>見ている人に姿を送らない間か (支度中・役職を替えた直後・瞬間移動の途中)。</summary>
    public bool IsHidden => !placed || Time.time < hopUntil || (owner.IsPlaying && owner.CurrentTime < onAirAt - entranceLead);

    public bool IsAudible => !owner.IsPlaying || owner.CurrentTime >= onAirAt - 0.02f;

    /// <summary>
    /// 見ている人の画面に映っている位置。クライアントは届いた位置へ補間して近づくので、走っている役者は
    /// サーバーの位置より 0.5m ほど後ろに見える。追従カメラはこちらを基準にしないと構図がずれる。
    /// </summary>
    public Vector3 SeenPosition { get; private set; }

    /// <summary>最後に舞台にいたときの位置。倒れた直後もカメラが行き先を見失わないように残す。</summary>
    public Vector3 LastPosition { get; private set; }
    public Vector3 LastEyePosition { get; private set; }
    public Quaternion LastRotation { get; private set; } = Quaternion.identity;

    public void SetTrack(SceneActorTrack updated)
    {
        track = updated;
        path = SceneMotionPath.Build(owner.Scene, updated.Keys);
    }

    /// <summary>頭出しのときに呼ぶ。次の <see cref="Tick"/> で役職と位置を合わせ直す。</summary>
    public void ResetTo()
    {
        StopRoutines();
        ReleaseAllKeys();
        castIndex = int.MinValue;
        cutIndex = int.MinValue;
        driftLeft = 0f;
        wasRappelling = wasRunning = false;
        lookCue = fireCue = runCue = pendingKill = null;
        lookUntil = fireUntil = runUntil = 0f;
        recoil = 0f;
    }

    public void Dispose()
    {
        StopRoutines();
        ReleaseAllKeys();
    }

    // ───────────────────────────────
    // 毎フレーム
    // ───────────────────────────────

    public void Tick(float time, bool playing)
    {
        if (Npc is not { IsConnected: true })
            return;

        UpdateCast(time, playing);
        UpdatePendingKill(time);

        FirstPersonMovementModule module = Module;
        if (module == null || Time.time < roleReadyAt || !path.TryEvaluate(time, out Vector3 position, out Quaternion rotation))
            return;

        // ラペリング中は降下演出が体を動かす。
        if (Hub.playerEffectsController.GetEffect<PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter.Rappelling>()?.IsEnabled == true)
        {
            wasRappelling = true;
            cutIndex = path.CutIndexAt(time);
            Track(module, false);
            return;
        }

        // SCP-953 に掴まれている間は、掴んだ側の物理が体を動かす。
        if (Hub.playerEffectsController.TryGetEffect(out Grappled grappled) && grappled.IsEnabled)
        {
            cutIndex = path.CutIndexAt(time);
            Track(module, false);
            return;
        }

        if (wasRappelling)
        {
            wasRappelling = false;
            StayHere(module, position);
            yaw = module.MouseLook.CurrentHorizontal;
            Npc.DisableEffect(EffectType.SpawnProtected);
        }

        bool running = runCue != null && time < runUntil;
        if (wasRunning && !running)
            StayHere(module, position);
        wasRunning = running;

        if (itemsPending)
        {
            itemsPending = false;
            PrepareBody();
            GiveItems(castItems);
        }

        if (track.Gait != "free" && Npc.IsHuman)
            Npc.Stamina = 1f;

        // エッセンスが尽きた SCP-953 は、正体を現してもすぐ変装へ戻ってしまう。
        if (Hub.playerStats.TryGetModule(out EssenceStat essence))
            essence.CurValue = essence.MaxValue;

        int cut = path.CutIndexAt(time);
        bool teleport = cut != cutIndex || !playing || track.Noclip || track.Locomotion == "puppet";
        if (cut != cutIndex)
        {
            yaw = rotation.eulerAngles.y;
            pitch = 0f;
            yawVelocity = pitchVelocity = 0f;
            stuckFor = 0f;
            driftLeft = 0f;
        }

        cutIndex = cut;

        Vector3 velocity = PathVelocity(time);
        if (driftLeft > 0f)
        {
            position += drift * (driftLeft / DriftSeconds);
            if (velocity.sqrMagnitude > 0.1f)
            {
                velocity -= drift / DriftSeconds;
                driftLeft -= Time.deltaTime;
            }
        }

        if (teleport)
        {
            if (playing && placed && (module.Position - position).sqrMagnitude > 0.1f)
                hopUntil = Time.time + HopSeconds;

            Place(module, position);
            placed = true;
        }
        else
            Walk(module, time, position, velocity);

        UpdateLook(module, time, rotation, velocity, teleport && !playing);
        UpdateFire(time);
        UpdateFootsteps();

        Track(module, teleport);
        LastRotation = Quaternion.Euler(0f, yaw, 0f);
    }

    private void Track(FirstPersonMovementModule module, bool teleported)
    {
        LastPosition = module.Position;
        LastEyePosition = EyePosition;

        // FpcMotor.UpdateThirdperson と同じ補間。
        float follow = Time.deltaTime * Mathf.Max(3f, module.MaxMovementSpeed) * 2f;
        Vector3 gap = LastPosition - SeenPosition;
        if (teleported || gap.sqrMagnitude > 25f)
        {
            SeenPosition = LastPosition;
            return;
        }

        Vector3 seen = Vector3.Lerp(SeenPosition, LastPosition, follow);
        seen.y = Mathf.Lerp(SeenPosition.y, LastPosition.y, 9f * Time.deltaTime);
        SeenPosition = seen;
    }

    /// <summary>出番前の足音と、効果音を絞り切った場面の足音を消す。</summary>
    private void UpdateFootsteps()
    {
        byte wanted = (byte)(!IsAudible || owner.Stage.Mixer.IsSfxSilent ? 10 : 0);
        SilentWalk silent = Hub.playerEffectsController.GetEffect<SilentWalk>();
        if (silent.Intensity != wanted)
            silent.ServerSetState(wanted);
    }

    private void StayHere(FirstPersonMovementModule module, Vector3 scripted)
    {
        drift = module.Position - scripted;
        drift.y = 0f;
        driftLeft = DriftSeconds;
    }

    private Vector3 PathVelocity(float time)
    {
        const float window = 0.1f;
        if (path.CutIndexAt(time + window) != path.CutIndexAt(time) ||
            !path.TryEvaluate(time, out Vector3 a, out _) || !path.TryEvaluate(time + window, out Vector3 b, out _))
            return Vector3.zero;

        Vector3 move = (b - a) / window;
        move.y = 0f;
        return move;
    }

    private static void Place(FirstPersonMovementModule module, Vector3 position)
    {
        WaypointChunkStreamer.EnsureCoverage(position);
        module.ServerOverridePosition(position);
        module.Motor.ResetFallDamageCooldown();
    }

    /// <summary>軌道上の少し先を行き先として渡し、本物の移動処理に歩かせます。</summary>
    private void Walk(FirstPersonMovementModule module, float time, Vector3 position, Vector3 velocity)
    {
        Vector3 current = module.Position;
        Vector3 goal = position + velocity * Time.deltaTime;
        if (runCue != null && time < runUntil)
        {
            // 飛びかかり・突進の間は、その能力自身の速さで相手の方へ行かせる。
            Vector3 toward = owner.ResolveTargetPoint(runCue, time, out Vector3 target) ? target - current : Npc.Transform.forward;
            toward.y = 0f;
            goal = current + toward.normalized * Mathf.Min(toward.magnitude, 6f);
        }

        Vector3 gap = goal - current;
        gap.y = 0f;

        float speed = velocity.magnitude;
        module.CurrentMovementState = StateFor(module, speed);
        float needed = speed + Mathf.Max(0f, gap.magnitude - 0.12f) * 3f;
        SetSpeedBoost(module, runCue != null && time < runUntil ? 0f : needed);

        stuckFor = gap.magnitude > StuckDistance && (runCue == null || time >= runUntil) ? stuckFor + Time.deltaTime : 0f;
        if (stuckFor > StuckSeconds)
        {
            stuckFor = 0f;
            owner.ReportStuck(this, time, gap.magnitude);
            Place(module, position);
            return;
        }

        WaypointChunkStreamer.EnsureCoverage(goal);
        module.Motor.ReceivedPosition = new RelativePosition(new Vector3(goal.x, current.y, goal.z));
        module.Motor.ResetFallDamageCooldown();
    }

    private PlayerMovementState StateFor(FirstPersonMovementModule module, float speed) => track.Gait switch
    {
        "sneak" => PlayerMovementState.Sneaking,
        "sprint" => PlayerMovementState.Sprinting,
        "walk" => PlayerMovementState.Walking,
        _ => speed > module.WalkSpeed * 1.08f ? PlayerMovementState.Sprinting : PlayerMovementState.Walking,
    };

    private void SetSpeedBoost(FirstPersonMovementModule module, float needed)
    {
        MovementBoost boost = Hub.playerEffectsController.GetEffect<MovementBoost>();
        float max = Mathf.Abs(module.VelocityForState(module.CurrentMovementState, true)) / Mathf.Max(1f, boost.MovementSpeedMultiplier);
        byte intensity = max > 0.1f && needed > max ? (byte)Mathf.Clamp(Mathf.CeilToInt((needed / max - 1f) * 100f), 0, 255) : (byte)0;
        if (boost.Intensity != intensity)
            boost.ServerSetState(intensity);
    }

    private void UpdateLook(FirstPersonMovementModule module, float time, Quaternion keyRotation, Vector3 velocity, bool instant)
    {
        Vector3 euler = keyRotation.eulerAngles;
        float wantedYaw = euler.y;
        float wantedPitch = -Mathf.DeltaAngle(0f, euler.x);
        float smooth = 0.2f;
        float wander = 1f;

        SceneActionPin focus = fireCue != null && time < fireUntil ? fireCue
            : runCue != null && time < runUntil ? runCue
            : lookCue != null && (lookUntil <= 0f || time < lookUntil) ? lookCue
            : null;

        if (focus != null && owner.ResolveTargetPoint(focus, time, out Vector3 point))
        {
            // 掴んだ相手のように体が重なっているときは、向きが定まらないので今の向きを保つ。
            Vector3 to = point - EyePosition;
            if (new Vector2(to.x, to.z).sqrMagnitude < 0.12f)
            {
                wantedYaw = yaw;
            }
            else
            {
                wantedYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                wantedPitch = Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
            }

            smooth = focus == lookCue ? 0.13f : 0.055f;
            wander = focus == lookCue ? 0.35f : 0.12f;
        }
        else if (track.FaceTravel && velocity.magnitude > 0.6f)
        {
            // 角を曲がる前にそちらを向く。
            Vector3 ahead = PathVelocity(time + 0.18f);
            if (ahead.magnitude < 0.6f)
                ahead = velocity;

            wantedYaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
            wantedPitch = 0f;
            smooth = 0.14f;
        }

        float slow = time * 0.55f;
        wantedYaw += (Mathf.PerlinNoise(noiseSeed, slow) - 0.5f) * 9f * wander;
        wantedPitch += (Mathf.PerlinNoise(slow, noiseSeed) - 0.5f) * 6f * wander;

        if (instant)
        {
            yaw = wantedYaw;
            pitch = wantedPitch;
        }
        else
        {
            yaw = Mathf.SmoothDampAngle(yaw, wantedYaw, ref yawVelocity, smooth, 900f, Time.deltaTime);
            pitch = Mathf.SmoothDampAngle(pitch, wantedPitch, ref pitchVelocity, smooth, 900f, Time.deltaTime);
        }

        recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * 9f);
        module.MouseLook.CurrentHorizontal = yaw;
        module.MouseLook.CurrentVertical = Mathf.Clamp(pitch + recoil, -85f, 85f);
    }

    /// <summary>撃った反動を構えに出します。</summary>
    public void OnShot() => recoil = Mathf.Min(recoil + 0.55f, 4f);

    // ───────────────────────────────
    // 登場・退場・死亡
    // ───────────────────────────────

    private (RoleTypeId role, int index) CastAt(float time)
    {
        RoleTypeId role = ParseRole(track.Role);
        int index = -1;
        for (int i = 0; i < track.Actions.Count; i++)
        {
            SceneActionPin cue = track.Actions[i];
            if (cue.Time > time + 0.0005f)
                break;

            switch (cue.Type?.ToLowerInvariant())
            {
                case "cast":
                    role = ParseRole(cue.Text);
                    index = i;
                    break;
                case "exit":
                case "kill":
                    role = RoleTypeId.Spectator;
                    index = i;
                    break;
            }
        }

        return (role, index);
    }

    private static RoleTypeId ParseRole(string name) =>
        Enum.TryParse(name, true, out RoleTypeId role) && role != RoleTypeId.None ? role : RoleTypeId.Spectator;

    private void UpdateCast(float time, bool playing)
    {
        (RoleTypeId role, int index) = CastAt(time);
        if (index == castIndex)
            return;

        bool first = castIndex == int.MinValue;
        castIndex = index;
        SceneActionPin cue = index >= 0 ? track.Actions[index] : null;
        if (!first && playing && cue != null && string.Equals(cue.Type, "kill", StringComparison.OrdinalIgnoreCase) && Npc.IsAlive)
        {
            BeginKill(cue, time);
            return;
        }

        pendingKill = null;
        StopRoutines();
        ReleaseAllKeys();
        lookCue = fireCue = runCue = null;
        cutIndex = int.MinValue;
        placed = false;
        onAirAt = playing && cue is { Duration: > 0f } && string.Equals(cue.Type, "cast", StringComparison.OrdinalIgnoreCase) ? cue.Time + cue.Duration : 0f;
        entranceLead = onAirAt > 0f && cue.Value > 0f ? cue.Value : EntranceLead;

        if (Npc.Role.Type != role || cue != null)
        {
            if (Npc.IsAlive)
                Npc.ClearInventory();

            Npc.Role.Set(role, SpawnReason.ForceClass, RoleSpawnFlags.None);

            // ApplyDisguise は次の Update まで予約だけ。初回の役職同期はそれより先に
            // CurrentDisguise.Index を送るため、役者だけ本体の既定姿で初期化する。
            if (Hub.roleManager.CurrentRole is Scp953Role fox &&
                fox.SubroutineModule.TryGetSubroutine(out Scp953DisguiseController disguise) &&
                disguise.CurrentDisguise == null && Scp953DisguiseRegistry.RevealForm != null)
                disguise.CurrentDisguise = Scp953DisguiseRegistry.RevealForm;
        }

        castItems = cue?.Items ?? (index < 0 ? track.Items : []) ?? [];
        itemsPending = true;
        roleReadyAt = Time.time + 0.06f;
    }

    private void PrepareBody()
    {
        Npc.IsGodModeEnabled = false;
        Npc.IsNoclipEnabled = track.Noclip;
        // 湧き保護が残っていると被弾せず、ラペリングなどの効果も受け付けない。
        Npc.DisableEffect(EffectType.SpawnProtected);
        Npc.MaxHealth = PlotArmorHealth;
        Npc.Health = PlotArmorHealth;
        if (Hub.roleManager.CurrentRole is Scp106Role)
            Hub.playerStats.GetModule<VigorStat>().CurValue = 1f;
    }

    /// <summary>撃たれて死ぬ場合は次に当たる弾で倒し、間に合わなければ直接倒します。</summary>
    private void BeginKill(SceneActionPin cue, float time)
    {
        fireCue = runCue = null;
        ReleaseAllKeys();
        string cause = (cue.Text ?? "").Trim().ToLowerInvariant();
        if (cause is "" or "bullet")
        {
            Hub.playerStats.GetModule<HealthStat>().CurValue = 1f;
            pendingKill = cue;
            pendingKillDeadline = time + 0.08f;
            return;
        }

        Kill(cue, cause);
    }

    private void UpdatePendingKill(float time)
    {
        if (pendingKill == null)
            return;

        if (!Npc.IsAlive)
        {
            pendingKill = null;
            return;
        }

        if (time < pendingKillDeadline)
            return;

        SceneActionPin cue = pendingKill;
        pendingKill = null;
        Kill(cue, "bullet");
    }

    /// <summary>台本どおりの死か。落下や挟まれなど、体力に関係なく即死させる事故からは守る。</summary>
    public bool ExpectsDeath =>
        pendingKill != null || dying || (Hub.playerEffectsController.TryGetEffect(out Grappled grappled) && grappled.IsEnabled);

    private void Kill(SceneActionPin cue, string cause)
    {
        if (!Npc.IsAlive)
            return;

        dying = true;
        try
        {
            DealFatalDamage(cue, cause);
        }
        finally
        {
            dying = false;
        }
    }

    private void DealFatalDamage(SceneActionPin cue, string cause)
    {

        owner.TryGetDriver(cue.Target, out FilmmakerActorDriver killer);
        ReferenceHub killerHub = killer?.IsOnStage == true ? killer.Hub : null;
        Vector3 away = Npc.Position - (killerHub != null ? killerHub.transform.position : Npc.Position + Npc.Transform.forward);
        away.y = 0f;
        away = away.sqrMagnitude > 0.01f ? away.normalized : -Npc.Transform.forward;

        if (Module is { } module && cue.Value > 0f)
            module.Motor.Velocity = away * cue.Value + Vector3.up * (cue.Value * 0.35f);

        if (cause == "snap" && killerHub != null && killerHub.roleManager.CurrentRole is Scp173Role peanut &&
            peanut.SubroutineModule.TryGetSubroutine(out Scp173AudioPlayer audio))
            audio.ServerSendSound(Scp173AudioPlayer.Scp173SoundId.Snap);

        Hub.playerStats.GetModule<HealthStat>().CurValue = 1f;
        DamageHandlerBase handler = CreateHandler(cause, killerHub, away * Mathf.Max(4f, cue.Value));
        if (!Hub.playerStats.DealDamage(handler) && Npc.IsAlive)
            Hub.playerStats.KillPlayer(handler);
    }

    private static DamageHandlerBase CreateHandler(string cause, ReferenceHub killer, Vector3 force)
    {
        PlayerRoleBase role = killer != null ? killer.roleManager.CurrentRole : null;
        const float kill = StandardDamageHandler.KillValue;
        return cause switch
        {
            "snap" when killer != null => new ScpDamageHandler(killer, kill, DeathTranslations.Scp173),
            "claw" when role is Scp939Role scp => new Scp939DamageHandler(scp, kill, Scp939DamageType.Claw),
            "lunge" when role is Scp939Role scp => new Scp939DamageHandler(scp, kill, Scp939DamageType.LungeTarget),
            "049" when killer != null => new Scp049DamageHandler(killer, kill, Scp049DamageHandler.AttackType.Instakill),
            "zombie" when killer != null => new Scp049DamageHandler(killer, kill, Scp049DamageHandler.AttackType.Scp0492),
            "096" when role is Scp096Role scp => new Scp096DamageHandler(scp, kill, Scp096DamageHandler.AttackType.SlapRight),
            "096charge" when role is Scp096Role scp => new Scp096DamageHandler(scp, kill, Scp096DamageHandler.AttackType.Charge),
            "106" when killer != null => new ScpDamageHandler(killer, kill, DeathTranslations.PocketDecay),
            "3114" when killer != null => new ScpDamageHandler(killer, kill, DeathTranslations.Scp3114Slap),
            "953" when role is Scp953Role scp => new Scp953DamageHandler(scp, kill, Scp953DamageType.Slash),
            "953pounce" when role is Scp953Role scp => new Scp953DamageHandler(scp, kill, Scp953DamageType.Pounce),
            "953grapple" when role is Scp953Role scp => new Scp953DamageHandler(scp, kill, Scp953DamageType.Grappled),
            "jailbird" when killer != null => new JailbirdDamageHandler(killer, kill, force.normalized),
            "explosion" => new ExplosionDamageHandler(new Footprint(killer), default, force * 120f, kill, 100, ExplosionType.Grenade),
            "warhead" => new WarheadDamageHandler(),
            "tesla" => new UniversalDamageHandler(kill, DeathTranslations.Tesla),
            "crush" => new UniversalDamageHandler(kill, DeathTranslations.Crushed),
            "fall" => new UniversalDamageHandler(kill, DeathTranslations.Falldown),
            "microhid" => new UniversalDamageHandler(kill, DeathTranslations.MicroHID),
            _ => new UniversalDamageHandler(kill, DeathTranslations.BulletWounds),
        };
    }

    // ───────────────────────────────
    // 指示
    // ───────────────────────────────

    /// <summary>登場・死亡以外の指示を実行します (それらは <see cref="UpdateCast"/> が時刻から決めます)。</summary>
    public void Perform(SceneActionPin cue, float time)
    {
        if (!IsOnStage)
            return;

        switch (cue.Type.ToLowerInvariant())
        {
            case "look":
                lookCue = string.Equals(cue.Text, "free", StringComparison.OrdinalIgnoreCase) ? null : cue;
                lookUntil = cue.Duration > 0f ? cue.Time + cue.Duration : 0f;
                break;

            case "face":
                if (Enum.TryParse(cue.Text, true, out EmotionPresetType emotion))
                    Hub.ServerSetEmotionPreset(emotion);
                break;

            case "equip":
                Equip(cue.Text);
                break;

            case "ads":
                PressKey(ActionName.Zoom, Mathf.Max(0.1f, cue.Duration));
                break;

            case "shoot":
                fireCue = cue;
                fireUntil = cue.Time + Mathf.Max(0.12f, cue.Duration);
                nextTap = time;
                RefillMagazine();
                break;

            case "reload":
                PressKey(ActionName.Reload, 0f);
                break;

            case "throw":
                routines.Add(Timing.RunCoroutine(Throw(cue)));
                break;

            case "ability":
                UseAbility(cue);
                break;

            case "key":
                if (Enum.TryParse(cue.Text, true, out ActionName key))
                    PressKey(key, cue.Duration);
                break;

            case "jump":
                Module.Motor.JumpController.ForceJump(cue.Value > 0f ? cue.Value : Module.JumpSpeed);
                break;

            case "effect":
                if (Npc.TryGetEffect(ParseEffect(cue.Text), out StatusEffectBase effect))
                    effect.ServerSetState((byte)Mathf.Clamp(cue.Value > 0f ? cue.Value : 1f, 0f, 255f), cue.Duration);
                break;
        }
    }

    private static EffectType ParseEffect(string name) => Enum.TryParse(name, true, out EffectType type) ? type : EffectType.None;

    private void UpdateFire(float time)
    {
        if (fireCue == null)
            return;

        if (time >= fireUntil)
        {
            fireCue = null;
            SetKey(ActionName.Shoot, false);
            return;
        }

        if (fireCue.Value > 0f)
        {
            if (time < nextTap)
                return;

            nextTap = time + fireCue.Value;
            PressKey(ActionName.Shoot, 0f);
        }
        else if (!heldKeys.Contains(ActionName.Shoot))
        {
            SetKey(ActionName.Shoot, true);
        }
    }

    private void UseAbility(SceneActionPin cue)
    {
        string[] words = (cue.Text ?? "").Trim().ToLowerInvariant().Split(':');
        string name = words[0].Trim();
        string option = words.Length > 1 ? words[1].Trim() : "";
        PlayerRoleBase role = Hub.roleManager.CurrentRole;
        if (role is Scp953Role fox && UseFoxAbility(fox, name, option, cue))
            return;

        switch (name)
        {
            case "attack" when role is Scp096Role:
                Loopback<Scp096AttackAbility>();
                break;

            case "attack" when FindMeleeAbility() is { } melee:
                routines.Add(Timing.RunCoroutine(SwingMelee(melee)));
                break;

            case "attack":
                PressKey(ActionName.Shoot, 0f);
                break;

            case "lunge" when role is Scp939Role scp && scp.SubroutineModule.TryGetSubroutine(out Scp939LungeAbility lunge):
                runCue = cue;
                runUntil = cue.Time + (cue.Duration > 0f ? cue.Duration : 0.9f);
                lunge.TriggerLunge();
                Module.Motor.JumpController.ForceJump(lunge.LungeJumpSpeed);
                break;

            case "rage" when role is Scp096Role scp && scp.SubroutineModule.TryGetSubroutine(out Scp096RageManager rage):
                rage.ServerEnrage(30f);
                if (cue.Duration > 0f)
                {
                    routines.Add(Timing.CallDelayed(cue.Duration, () =>
                    {
                        if (Hub.roleManager.CurrentRole is Scp096Role raging && raging.StateController.RageState == Scp096RageState.Distressed)
                            raging.StateController.SetRageState(Scp096RageState.Enraged);
                    }));
                }

                break;

            case "calm" when role is Scp096Role scp:
                scp.StateController.SetRageState(Scp096RageState.Docile);
                break;

            case "charge" when role is Scp096Role:
                runCue = cue;
                runUntil = cue.Time + (cue.Duration > 0f ? cue.Duration : 1f);
                Loopback<Scp096ChargeAbility>();
                break;

            case "sink":
            case "rise":
                Hub.playerStats.GetModule<VigorStat>().CurValue = 1f;
                PressKey(ActionName.Run, 0f);
                break;

            case "sound" when role is Scp173Role scp && scp.SubroutineModule.TryGetSubroutine(out Scp173AudioPlayer audio):
                audio.ServerSendSound(cue.Value > 0f ? Scp173AudioPlayer.Scp173SoundId.Snap : Scp173AudioPlayer.Scp173SoundId.Teleport);
                break;
        }
    }

    private bool UseFoxAbility(Scp953Role role, string name, string option, SceneActionPin cue)
    {
        switch (name)
        {
            case "disguise" when role.SubroutineModule.TryGetSubroutine(out Scp953DisguiseController disguise):
                if (owner.TryGetDriver(cue.Target, out FilmmakerActorDriver model) && model.IsOnStage)
                {
                    disguise.ApplyDisguise(new Footprint(model.Hub));
                }
                else if (Enum.TryParse(option, true, out RoleTypeId target))
                {
                    // 試合中の解放条件は見ない。戻り値は未解放だと false になるが、姿は取れている。
                    Scp953DisguiseRegistry.TryGetDisguise(target, out Scp953RoleDisguise form, false);
                    if (form != null)
                        disguise.ApplyDisguise(form);
                }

                // 姿を替えると持ち物は落とされるので、台本の持ち物を持ち直させる。
                routines.Add(Timing.CallDelayed(0.15f, () =>
                {
                    if (IsOnStage)
                        GiveItems(castItems);
                }));
                return true;

            case "reveal" when role.SubroutineModule.TryGetSubroutine(out Scp953DisguiseController disguise):
                disguise.ApplyDisguise(Scp953DisguiseRegistry.RevealForm);
                return true;

            case "hunt":
                Loopback<Scp953FoxHuntAbility>();
                return true;

            case "pounce" when role.SubroutineModule.TryGetSubroutine(out Scp953PounceAbility pounce):
                runCue = cue;
                runUntil = cue.Time + (cue.Duration > 0f ? cue.Duration : 0.8f);

                // 呪われた相手に当たるとゲーム側が勝手に掴んでしまう。掴むかどうかは台本 (grapple) が決める。
                if (owner.TryGetDriver(cue.Target, out FilmmakerActorDriver prey) && prey.Npc.TryGetEffect(out Hexed hexed))
                    hexed.ServerDisable();

                // 本来は溜めている間に配られる番号。無いと当たった瞬間の処理が例外になる。
                if (role.SubroutineModule.TryGetSubroutine(out Scp953GrappleHandler handler))
                    handler._nextSimulatorSerial ??= ++Scp953GrappleHandler._simulatorSerialClock;

                pounce.State = Scp953PounceState.Triggered;
                Module.Motor.JumpController.ForceJump(Mathf.Max(3f, pounce.PounceJumpSpeed));
                return true;

            case "grapple" when role.SubroutineModule.TryGetSubroutine(out Scp953GrappleHandler grapple):
                if (owner.TryGetDriver(cue.Target, out FilmmakerActorDriver victim) && victim.IsOnStage)
                    Grapple(grapple, victim, option == "disguise" ? Scp953GrappleHandler.GrappleDecision.Disguise : Scp953GrappleHandler.GrappleDecision.Kill, cue);
                return true;

            default:
                return false;
        }
    }

    /// <summary>首を掴んで持ち上げ、Duration 秒後に殺すか姿を奪うかを決めさせます。Value を書けばとどめまでの秒数も詰められます。</summary>
    private void Grapple(Scp953GrappleHandler grapple, FilmmakerActorDriver victim, Scp953GrappleHandler.GrappleDecision decision, SceneActionPin cue)
    {
        // 飛びかかりが当たった時点で、ゲーム側がもう掴んでいることがある。掴み直すと物理が二重になる。
        if (!victim.Hub.playerEffectsController.TryGetEffect(out Grappled held) || !held.IsEnabled)
        {
            grapple._nextSimulatorSerial ??= ++Scp953GrappleHandler._simulatorSerialClock;
            Vector3 facing = Npc.Position - victim.Npc.Position;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f)
                victim.Hub.transform.forward = facing.normalized;

            grapple.ServerInitializeGrapple(victim.Hub);
        }

        routines.Add(Timing.CallDelayed(Mathf.Max(0.05f, cue.Duration), () =>
        {
            if (grapple == null || grapple.Role.Pooled)
                return;

            grapple.ServerProcessDecision(decision);
            if (cue.Value > 0f)
                grapple._remainingDecisionApplyDelay = cue.Value;
        }));
    }

    /// <summary>
    /// クライアントが送るはずのコマンドをサーバーへそのまま食わせます。専用サーバーには送り先になる
    /// ローカルクライアントがなく、ダミーの能力の多くは ClientSendCmd で空振りするためです。
    /// </summary>
    private void Loopback<T>() where T : SubroutineBase
    {
        if (Hub.roleManager.CurrentRole is ISubroutinedRole role && role.SubroutineModule.TryGetSubroutine(out T ability))
            Loopback(ability);
    }

    private static void Loopback(SubroutineBase ability)
    {
        using NetworkWriterPooled writer = NetworkWriterPool.Get();
        ability.ClientWriteCmd(writer);
        using NetworkReaderPooled reader = NetworkReaderPool.Get(writer.ToArraySegment());
        ability.ServerProcessCmd(reader);
    }

    private SubroutineBase FindMeleeAbility()
    {
        if (Hub.roleManager.CurrentRole is not ISubroutinedRole role)
            return null;

        foreach (SubroutineBase ability in role.SubroutineModule.AllSubroutines)
        {
            for (Type type = ability.GetType(); type != null; type = type.BaseType)
            {
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PlayerRoles.PlayableScps.Subroutines.ScpAttackAbilityBase<>))
                    return ability;
            }
        }

        return null;
    }

    /// <summary>振りかぶり (全員に見えるアニメ) と当たり判定は別のコマンドなので、本来の間隔で 2 回送ります。</summary>
    private IEnumerator<float> SwingMelee(SubroutineBase melee)
    {
        Type type = melee.GetType();
        System.Reflection.PropertyInfo triggered = type.GetProperty("AttackTriggered");
        float delay = type.GetProperty("AttackDelay")?.GetValue(melee) is float value ? value : 0f;

        SetTriggered(true);
        Loopback(melee);
        if (delay > 0f)
            yield return Timing.WaitForSeconds(delay);

        if (melee == null || melee.Role.Pooled)
            yield break;

        SetTriggered(false);
        Loopback(melee);
        yield break;

        // 設定側は基底クラスの private setter なので、宣言元から引き直す。
        void SetTriggered(bool state) =>
            triggered?.DeclaringType?.GetProperty("AttackTriggered")?.GetSetMethod(true)?.Invoke(melee, [state]);
    }

    // ───────────────────────────────
    // キー
    // ───────────────────────────────

    private void PressKey(ActionName key, float duration)
    {
        if (duration <= 0f)
        {
            ForEachEmulator(emulator => emulator.AddEntry(key, true));
            return;
        }

        SetKey(key, true);
        routines.Add(Timing.CallDelayed(duration, () => SetKey(key, false)));
    }

    private void SetKey(ActionName key, bool held)
    {
        if (held == heldKeys.Contains(key))
            return;

        if (held)
        {
            heldKeys.Add(key);
            ForEachEmulator(emulator => emulator.AddEntry(key, false));
        }
        else
        {
            heldKeys.Remove(key);
            ForEachEmulator(emulator => emulator.RemoveEntry(key));
        }
    }

    private void ReleaseAllKeys()
    {
        foreach (ActionName key in heldKeys.ToArray())
            SetKey(key, false);

        heldKeys.Clear();
    }

    private void ForEachEmulator(Action<NetworkManagerUtils.Dummies.DummyKeyEmulator> action)
    {
        if (Hub == null)
            return;

        if (Hub.roleManager.CurrentRole is ISubroutinedRole role)
        {
            foreach (SubroutineBase ability in role.SubroutineModule.AllSubroutines)
                action(ability.DummyEmulator);
        }

        if (Hub.inventory.CurInstance is AutosyncItem item && item != null)
            action(item.DummyEmulator);
    }

    // ───────────────────────────────
    // 所持品
    // ───────────────────────────────

    private void GiveItems(List<string> specs)
    {
        // 変装中の SCP-953 も銃を持てる。
        if (!Npc.IsHuman && Npc.Role.Type != RoleTypeId.Scp953)
            return;

        Npc.ClearInventory();
        Item hand = null;
        foreach (string spec in specs)
        {
            Item item = AddItem(spec);
            if (item != null && hand == null && item.Category != ItemCategory.Armor)
                hand = item;
        }

        Npc.CurrentItem = hand;
    }

    /// <param name="spec"><c>GunE11SR:Flashlight+HoloSight</c> のように、アイテム名の後ろへアタッチメントを書けます。</param>
    private Item AddItem(string spec)
    {
        string[] parts = (spec ?? "").Split(':');
        if (!Enum.TryParse(parts[0].Trim(), true, out ItemType type) || type == ItemType.None)
            return null;

        Item item = Npc.AddItem(type);
        owner.Stage.TrackItem(item?.Serial ?? 0);
        if (item is Firearm firearm)
        {
            if (parts.Length > 1)
            {
                foreach (string attachment in parts[1].Split('+'))
                {
                    if (Enum.TryParse(attachment.Trim(), true, out AttachmentName name))
                        firearm.AddAttachment(name);
                }
            }

            firearm.MagazineAmmo = firearm.MaxMagazineAmmo;
        }

        return item;
    }

    private void Equip(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            Npc.CurrentItem = null;
            return;
        }

        string name = spec.Split(':')[0].Trim();
        Item item = Npc.Items.FirstOrDefault(owned => string.Equals(owned.Type.ToString(), name, StringComparison.OrdinalIgnoreCase)) ?? AddItem(spec);
        if (item != null)
            Npc.CurrentItem = item;
    }

    private void RefillMagazine()
    {
        if (Npc.CurrentItem is Firearm firearm)
            firearm.MagazineAmmo = Mathf.Max(firearm.MagazineAmmo, firearm.MaxMagazineAmmo);
    }

    private IEnumerator<float> Throw(SceneActionPin cue)
    {
        Item previous = Npc.CurrentItem;
        fireCue = null;
        ReleaseAllKeys();
        Equip(string.IsNullOrWhiteSpace(cue.Text) ? nameof(ItemType.GrenadeHE) : cue.Text);
        lookCue = cue;
        lookUntil = cue.Time + ThrowWindup + 1.2f;

        yield return Timing.WaitForSeconds(ThrowWindup);
        if (!IsOnStage || Hub.inventory.CurInstance is not ThrowableItem throwable)
            yield break;

        throwable.ServerProcessInitiation();
        yield return Timing.WaitForSeconds(throwable.ThrowingAnimTime * ThrowReadyRatio);
        if (!IsOnStage || throwable == null || Hub.inventory.CurInstance != throwable)
            yield break;

        float fuse = cue.Duration > 0f ? cue.Duration : 1.4f;
        Vector3 landing = owner.ResolveTargetPoint(cue, owner.CurrentTime, out Vector3 target) ? target - Vector3.up * 1.2f : Npc.Position + Npc.Transform.forward * 8f;
        PlayerEvents.ThrewProjectile += Aim;
        try
        {
            Transform eye = Hub.PlayerCameraReference;
            throwable.ServerProcessThrowConfirmation(true, eye.position, eye.rotation, Vector3.zero);
        }
        finally
        {
            PlayerEvents.ThrewProjectile -= Aim;
        }

        yield return Timing.WaitForSeconds(0.45f);
        if (IsOnStage && previous != null && Npc.Items.Any(item => item.Serial == previous.Serial))
            Npc.CurrentItem = previous;
        yield break;

        // 狙った場所へ届く初速にし、起爆も台本の時刻に合わせる。
        void Aim(PlayerThrewProjectileEventArgs ev)
        {
            if (ev.Player?.ReferenceHub != Hub || ev.Projectile?.Base is not { } projectile)
                return;

            owner.Stage.TrackItem(projectile.Info.Serial);
            if (projectile is TimeGrenade grenade)
                grenade.TargetTime = NetworkTime.time + fuse;

            if (projectile.TryGetComponent(out Rigidbody body))
            {
                float flight = Mathf.Clamp(fuse * 0.75f, 0.35f, 1.2f);
                Vector3 start = projectile.transform.position;
                body.linearVelocity = (landing - start - 0.5f * flight * flight * Physics.gravity) / flight;
            }
        }
    }

    private void StopRoutines()
    {
        foreach (CoroutineHandle routine in routines)
        {
            if (routine.IsRunning)
                Timing.KillCoroutines(routine);
        }

        routines.Clear();
    }
}
