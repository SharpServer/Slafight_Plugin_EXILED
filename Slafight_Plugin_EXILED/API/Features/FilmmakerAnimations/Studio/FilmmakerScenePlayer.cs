using System;
using System.Collections.Generic;
using System.Linq;
using CursorManagement;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.API.Features.Items;
using Exiled.API.Features.Roles;
using InventorySystem.Items;
using MEC;
using Mirror;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using RelativePositioning;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Structs;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Light = Exiled.API.Features.Toys.Light;

using MapHandlers = Exiled.Events.Handlers.Map;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// <see cref="FilmmakerScene"/> のライブスクラブ（エディター連動）および本番/ロビーループ再生を行います。
/// </summary>
public sealed class FilmmakerScenePlayer : IDisposable
{
    private const string SceneAudioPrefix = "FilmmakerScene_Audio_";

    /// <summary>この時刻ちょうどのイベントも「今」として発火させるための幅。</summary>
    private const float FireEpsilon = 0.0005f;

    /// <summary>曲を先に送っておく秒数。これ以下の一瞬の詰まりなら、曲は途切れも遅れもしない。</summary>
    private const float AudioLead = 0.2f;

    private static readonly List<FilmmakerScenePlayer> ActiveSessions = [];
    private static readonly Dictionary<uint, (FilmmakerScenePlayer session, FilmmakerActorDriver driver)> StagedActors = new();

    private readonly Dictionary<string, FilmmakerActorDriver> drivers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Light> lightsByTrackId = new(StringComparer.Ordinal);
    private readonly List<SchematicObject> spawnedSchematics = [];
    private readonly Dictionary<Room, RoomLightSnapshot> savedRooms = new();
    private readonly Dictionary<string, (Playback playback, float volume)> activeAudio = new(StringComparer.Ordinal);
    private readonly List<CoroutineHandle> auxCoroutines = [];
    private readonly HashSet<uint> viewerNetIds = [];
    private readonly Dictionary<uint, (IFpcRole fpc, LockMovementOverride lockObj)> movementLocks = new();
    private readonly HashSet<string> firedEvents = new(StringComparer.Ordinal);
    private readonly HashSet<string> wantedAudio = new(StringComparer.Ordinal);
    private readonly HashSet<string> missingClips = new(StringComparer.OrdinalIgnoreCase);

    private FilmmakerScene scene;
    private CoroutineHandle playbackCoroutine;
    private Action onCompleted;
    private float currentTime;
    private bool isPlaying;
    private bool loopOverride;
    private bool lockCameraMovement;
    private bool disposed;
    private bool catchingUp;
    private FilmmakerViewerShield shield;

    /// <summary>
    /// シーン内の <see cref="SceneGameEvent"/>（特に <c>CustomCue</c> など）が発火したときに通知されます。
    /// 任意のゲームモード・ウェーブ・ハンドラから購読して独自演出と連動できます。
    /// </summary>
    public static event Action<FilmmakerScenePlayer, SceneGameEvent> EventFired;

    /// <summary>再生中にビューアをカメラトラックへ合わせるか。Studio の経路録画中はオフ。</summary>
    public bool ApplyCamera { get; set; } = true;

    /// <summary>動かさないアクター (Studio で経路を録画中のもの)。</summary>
    public string HeldActorId { get; set; }

    public FilmmakerScene Scene => scene;

    internal FilmmakerCameraRig Camera { get; private set; }

    internal FilmmakerStage Stage { get; private set; }

    internal IEnumerable<Player> Viewers => viewerNetIds.Select(FindViewer).Where(viewer => viewer != null);

    public float CurrentTime => currentTime;
    public bool IsPlaying => isPlaying;
    public bool IsDisposed => disposed;

    public static IReadOnlyList<FilmmakerScenePlayer> Active => ActiveSessions;

    public static void StopAll()
    {
        foreach (FilmmakerScenePlayer session in ActiveSessions.ToArray())
            session.Dispose();

        ActiveSessions.Clear();
    }

    /// <summary>
    /// 保存済みシーン名から汎用的にシーンを再生します。
    /// カメラキーが空のシーンならプレイヤーの視点を拘束せず、ワールド演出（ダミー・音声・照明・イベント）だけを実行します。
    /// </summary>
    public static bool TryPlayByName(
        string sceneName,
        IEnumerable<Player> viewers,
        out FilmmakerScenePlayer session,
        out string response,
        bool? loop = null,
        bool lockMovement = true,
        Action onCompleted = null)
    {
        session = null;
        if (!FilmmakerSceneStorage.TryLoad(sceneName, out FilmmakerScene loaded, out response))
            return false;

        session = Start(loaded, viewers, loop ?? loaded.Loop, lockMovement, autoPlay: true, onCompleted: onCompleted);
        response = $"シーン '{loaded.Name}' を再生開始しました ({loaded.Duration:0.##}s)。";
        return true;
    }

    /// <summary>
    /// シーンを新規セッションで開始します。再生中はカメラ・複数ダミー・ライト・部屋照明・音声・ゲーム内イベントが同期稼働します。
    /// </summary>
    public static FilmmakerScenePlayer Start(
        FilmmakerScene scene,
        IEnumerable<Player> viewers,
        bool loop = false,
        bool lockMovement = true,
        bool autoPlay = true,
        Action onCompleted = null)
    {
        if (scene == null)
            throw new ArgumentNullException(nameof(scene));

        scene.Normalize();

        var session = new FilmmakerScenePlayer
        {
            scene = scene,
            loopOverride = loop || scene.Loop,
            // カメラトラックが無いワールド演出シーンではプレイヤーの移動を奪わない。
            lockCameraMovement = lockMovement && scene.HasCameraMotion,
            onCompleted = onCompleted,
        };
        session.Camera = new FilmmakerCameraRig(session);
        session.Stage = new FilmmakerStage(session);
        session.shield = new FilmmakerViewerShield(session);
        session.Camera.Rebuild(scene);
        PlayerHandlers.Shot += session.OnShot;
        PlayerHandlers.Hurting += session.OnHurting;
        MapHandlers.ExplodingGrenade += session.OnExplodingGrenade;

        if (viewers != null)
        {
            foreach (Player viewer in viewers)
            {
                if (viewer.IsSafePlayer())
                    session.AddViewer(viewer);
            }
        }

        ActiveSessions.Add(session);
        session.SyncSceneEntities(scene);
        session.EvaluateAt(0f, fireEvents: false);

        if (autoPlay)
            session.Play(0f);

        return session;
    }

    /// <summary>
    /// 再生中のセッションへ途中から視聴プレイヤーを追加します（WaitingForPlayers の途中参加向け）。
    /// </summary>
    public void AddViewer(Player viewer, bool applyCamera = true)
    {
        if (disposed || !viewer.IsSafePlayer())
            return;

        uint netId = viewer.GetNetId();
        if (netId == 0)
            return;

        viewerNetIds.Add(netId);
        if (isPlaying && lockCameraMovement)
            TryLockViewer(viewer, netId);

        if (scene?.HasCameraMotion == true)
        {
            SetViewerTangible(viewer, false);
            viewer.EnableEffect<ChaseThemeMute>();
            Stage.Overlay.AddViewer(viewer);
        }

        if (isPlaying)
        {
            foreach ((Playback playback, _) in activeAudio.Values)
                SpeakerApi.Resync(playback, viewer, AudioLead);
        }

        if (applyCamera && scene?.HasCameraMotion == true && Camera.TryEvaluate(currentTime, out Vector3 position, out Quaternion rotation))
            ApplyPoseToPlayer(viewer, position, rotation);
    }

    public void SetMovementLock(bool locked)
    {
        lockCameraMovement = locked && (scene?.HasCameraMotion ?? true);
        if (disposed)
            return;

        if (isPlaying && lockCameraMovement)
            LockAllViewers();
        else
            UnlockAllViewers();
    }

    public void RemoveViewer(Player viewer)
    {
        if (viewer == null)
            return;

        uint netId = viewer.GetNetId();
        if (viewerNetIds.Remove(netId))
            ReleaseViewer(viewer);
        UnlockViewer(netId);
    }

    private static Player FindViewer(uint netId)
        => ReferenceHub.TryGetHubNetID(netId, out ReferenceHub hub) && Player.Get(hub) is { } player && player.IsSafePlayer() ? player : null;

    private void ReleaseViewer(Player viewer)
    {
        if (viewer?.ReferenceHub == null)
            return;

        Stage.ClearViewer(viewer);
        viewer.DisableEffect<ChaseThemeMute>();
        SetViewerTangible(viewer, true);
    }

    /// <summary>カメラ役の体が弾を受けたり、役者の通り道をふさいだりしないようにします。</summary>
    private static void SetViewerTangible(Player viewer, bool tangible)
    {
        if (viewer.ReferenceHub.roleManager.CurrentRole is not IFpcRole { FpcModule: { ModuleReady: true } module })
            return;

        module.CharController.detectCollisions = tangible;
        foreach (HitboxIdentity hitbox in module.CharacterModelInstance.Hitboxes)
            hitbox.SetColliders(tangible);
    }

    /// <summary>
    /// Studio エディターからシーン構造を更新し、指定時刻へ即座にスクラブします。
    /// </summary>
    public void Scrub(FilmmakerScene updatedScene, float time, bool applyCamera = true)
    {
        if (disposed || updatedScene == null)
            return;

        updatedScene.Normalize();
        scene = updatedScene;
        loopOverride = updatedScene.Loop;
        Pause();
        Camera.Rebuild(scene);

        currentTime = Mathf.Clamp(time, 0f, scene.Duration);
        SyncSceneEntities(scene);
        EvaluateAt(currentTime, fireEvents: false, applyCamera: applyCamera);
    }

    /// <summary>
    /// シーンを差し替えずに再生位置だけ動かします（Studio のプレイヘッド操作用の軽量版スクラブ）。
    /// </summary>
    public void Seek(float time, bool applyCamera = true)
    {
        if (disposed || scene == null)
            return;

        Pause();
        currentTime = Mathf.Clamp(time, 0f, scene.Duration);
        EvaluateAt(currentTime, fireEvents: false, applyCamera: applyCamera);
    }

    /// <summary>
    /// 再生します。<paramref name="fromTime"/> を渡すとそこから頭出しし、それより前の出来事は
    /// 「もう起きた」扱いにして、続いている音声・ヒント・Schematic などは途中の状態から再現します。
    /// 省略すると一時停止した位置から再開します。
    /// </summary>
    public void Play(float? fromTime = null)
    {
        if (disposed || scene == null)
            return;

        if (playbackCoroutine.IsRunning)
            Timing.KillCoroutines(playbackCoroutine);

        StopAllAudio();
        if (fromTime.HasValue)
        {
            currentTime = Mathf.Clamp(fromTime.Value, 0f, scene.Duration);
            RewindStage();
            CatchUpTo(currentTime);
        }

        isPlaying = true;
        if (lockCameraMovement && scene.HasCameraMotion && ApplyCamera)
            LockAllViewers();
        else
            UnlockAllViewers();
        playbackCoroutine = Timing.RunCoroutine(PlaybackLoop());
    }

    public void Pause()
    {
        isPlaying = false;
        if (playbackCoroutine.IsRunning)
            Timing.KillCoroutines(playbackCoroutine);

        playbackCoroutine = default;
        UnlockAllViewers();
        StopAllAudio();
    }

    public bool TryGetSpawnedActor(string trackId, out Npc npc)
    {
        npc = TryGetDriver(trackId, out FilmmakerActorDriver driver) ? driver.Npc : null;
        return npc != null;
    }

    internal bool TryGetDriver(string trackId, out FilmmakerActorDriver driver)
    {
        driver = null;
        return !string.IsNullOrEmpty(trackId) && drivers.TryGetValue(trackId, out driver) && driver.Npc is { IsConnected: true };
    }

    internal bool TryGetDriver(ReferenceHub hub, out FilmmakerActorDriver driver)
    {
        bool found = TryFindActor(hub, out FilmmakerScenePlayer session, out driver) && session == this;
        if (!found)
            driver = null;
        return found;
    }

    internal bool IsActor(ReferenceHub hub) => TryGetDriver(hub, out _);

    internal bool HasActorNamed(string nickname) => drivers.Values.Any(driver => driver.Npc?.Nickname == nickname);

    /// <summary>カメラをこのシーンに預けている人か。</summary>
    internal bool IsViewer(ReferenceHub hub)
        => hub != null && scene?.HasCameraMotion == true && viewerNetIds.Contains(hub.netId);

    internal static bool TryFindActor(ReferenceHub hub, out FilmmakerScenePlayer session, out FilmmakerActorDriver driver)
    {
        session = null;
        driver = null;
        if (hub == null || !StagedActors.TryGetValue(hub.netId, out (FilmmakerScenePlayer session, FilmmakerActorDriver driver) entry))
            return false;

        (session, driver) = entry;
        return true;
    }

    /// <summary><paramref name="observer"/> が、その役者の出ているシーンを見ているか。</summary>
    internal static bool IsWatching(ReferenceHub observer, ReferenceHub actor)
        => TryFindActor(actor, out FilmmakerScenePlayer session, out _) && session.IsViewer(observer);

    /// <summary>カメラの追従先 (アクター・乗り物) の位置と向き。見ている人の画面に映っている位置で返す。</summary>
    internal bool TryGetAnchor(string name, float time, out Vector3 position, out Quaternion rotation)
    {
        if (name.StartsWith("@", StringComparison.Ordinal))
            return FilmmakerStage.TryGetVehicle(name, out position, out rotation);

        position = Vector3.zero;
        rotation = Quaternion.identity;
        if (!TryGetDriver(name, out FilmmakerActorDriver driver))
            return false;

        position = driver.SeenPosition;
        rotation = driver.LastRotation;
        return true;
    }

    /// <param name="seen">カメラの注視なら true。クライアントの補間で遅れて見えている位置を返す。</param>
    internal bool TryGetLookPoint(string name, float time, out Vector3 point, bool seen = false)
    {
        point = Vector3.zero;
        if (name == "@camera")
        {
            point = Camera.EyePosition;
            return true;
        }

        if (name.StartsWith("@", StringComparison.Ordinal))
            return FilmmakerStage.TryGetVehicle(name, out point, out _);

        if (!TryGetDriver(name, out FilmmakerActorDriver driver))
            return false;

        point = driver.LastEyePosition + (seen ? driver.SeenPosition - driver.LastPosition : Vector3.zero);
        return true;
    }

    /// <summary>演技指示の相手の胸元、または指示に書かれた位置。</summary>
    internal bool ResolveTargetPoint(SceneActionPin cue, float time, out Vector3 point)
    {
        if (!string.IsNullOrEmpty(cue.Target))
        {
            if (!TryGetLookPoint(cue.Target, time, out point))
                return false;

            if (!cue.Target.StartsWith("@", StringComparison.Ordinal) && cue.Type is not "look")
                point += Vector3.down * 0.3f;
            return true;
        }

        point = Vector3.zero;
        return cue.Position != null && TryResolvePosition(cue.Position, cue.Room, cue.RoomRef, out point);
    }

    internal bool TryResolvePosition(SceneGameEvent ev, out Vector3 position) => TryResolvePosition(ev.Position, ev.Room, ev.RoomRef, out position);

    private bool TryResolvePosition(SceneVec3 local, string room, string roomRef, out Vector3 position)
    {
        position = Vector3.zero;
        if (!string.IsNullOrWhiteSpace(roomRef) && FilmmakerRoomResolver.Resolve(scene, roomRef).Room == null)
            return false;

        return scene.TryToWorld(local.ToVector3(), Quaternion.identity, room, roomRef, out position, out _);
    }

    internal void ReportStuck(FilmmakerActorDriver driver, float time, float distance)
        => Log.Debug($"[FilmmakerScenePlayer] {scene.Name} t={time:0.00}: {driver.Npc.Nickname} が軌道から {distance:0.0}m 離れたので戻しました。");

    private void OnHurting(Exiled.Events.EventArgs.Player.HurtingEventArgs ev)
    {
        if (ev.Player == null || !drivers.Values.Any(driver => driver.Npc == ev.Player && !driver.ExpectsDeath))
            return;

        if (ev.Amount < 0f || ev.Amount >= ev.Player.Health)
            ev.IsAllowed = false;
    }

    private void OnShot(Exiled.Events.EventArgs.Player.ShotEventArgs ev)
    {
        FilmmakerActorDriver shooter = drivers.Values.FirstOrDefault(driver => driver.Npc == ev.Player);
        if (shooter == null)
            return;

        shooter.OnShot();
        float distance = (ev.Player.Position - Camera.EyePosition).magnitude;
        if (distance < 9f)
            Camera.AddPunch(currentTime, Mathf.Lerp(0.16f, 0.02f, distance / 9f), 0.12f);
    }

    private void OnExplodingGrenade(Exiled.Events.EventArgs.Map.ExplodingGrenadeEventArgs ev)
    {
        float distance = (ev.Position - Camera.EyePosition).magnitude;
        if (distance < 45f)
            Camera.AddPunch(currentTime, Mathf.Lerp(1.6f, 0.1f, distance / 45f), 0.7f);
    }

    public bool TryFireActorAction(string trackId, string actionPath, out string response)
    {
        if (!TryGetSpawnedActor(trackId, out Npc npc))
        {
            response = "対象アクターのダミーがまだスポーンされていません。一度 Scrub してダミーを配置してください。";
            return false;
        }

        return DummyActions.TryInvoke(npc, actionPath, out response);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        Pause();

        shield?.Dispose();
        PlayerHandlers.Shot -= OnShot;
        PlayerHandlers.Hurting -= OnHurting;
        MapHandlers.ExplodingGrenade -= OnExplodingGrenade;

        foreach (uint netId in movementLocks.Keys.ToArray())
            UnlockViewer(netId);
        movementLocks.Clear();
        foreach (Player viewer in Viewers.ToArray())
            ReleaseViewer(viewer);

        // 死体と落とし物は持ち主のアクターで見分けるので、アクターより先に片付ける。
        Stage.Dispose();
        viewerNetIds.Clear();

        foreach (string trackId in drivers.Keys.ToArray())
            ReleaseActor(trackId);

        foreach (Light light in lightsByTrackId.Values.ToArray())
        {
            if (light?.Base != null)
                light.Destroy();
        }
        lightsByTrackId.Clear();

        DestroySpawnedSchematics();
        KillAuxCoroutines();
        RestoreAllRooms();
        StopAllAudio();
        ActiveSessions.Remove(this);
    }

    /// <summary>
    /// 任意の <see cref="SceneGameEvent"/> を単発で実行します（Studio からのテスト発火にも使用）。
    /// </summary>
    /// <param name="notify">false にすると <see cref="EventFired"/> を起こさない（途中再生の状態合わせ用）。</param>
    public void ExecuteGameEvent(SceneGameEvent ev, bool notify = true)
    {
        if (ev == null || scene == null)
            return;

        string type = (ev.Type ?? string.Empty).Trim();
        if (Stage.TryExecute(ev, catchingUp ? ev.Time : currentTime))
            type = string.Empty;

        switch (type.ToLowerInvariant())
        {
            case "cassie":
                if (!string.IsNullOrWhiteSpace(ev.Text))
                {
                    if (ev.Flag)
                        Exiled.API.Features.Cassie.Clear();

                    if (!string.IsNullOrWhiteSpace(ev.Subtitle))
                        Exiled.API.Features.Cassie.MessageTranslated(ev.Text, ev.Subtitle, isNoisy: true);
                    else
                        Exiled.API.Features.Cassie.Message(ev.Text, isNoisy: true);
                }
                break;

            case "hint":
                if (!string.IsNullOrWhiteSpace(ev.Text))
                {
                    float dur = Mathf.Max(0.5f, ev.Duration);
                    foreach (Player p in ResolveEventRecipients(ev.Target))
                        p.ShowHint(ev.Text, dur);
                }
                break;

            case "broadcast":
                if (!string.IsNullOrWhiteSpace(ev.Text))
                {
                    ushort dur = (ushort)Mathf.Clamp(Mathf.RoundToInt(ev.Duration), 1, 60);
                    foreach (Player p in ResolveEventRecipients(ev.Target))
                        p.Broadcast(dur, ev.Text);
                }
                break;

            case "door":
                ExecuteDoorEvent(ev);
                break;

            case "explosion":
                if (!scene.TryToWorld(ev.Position.ToVector3(), Quaternion.identity, ev.Room, ev.RoomRef, out Vector3 boomPos, out _)) break;
                if (ev.Flag)
                {
                    // 実ダメージ爆発
                    if (Exiled.API.Features.Items.Item.Create(ItemType.GrenadeHE) is ExplosiveGrenade grenade)
                    {
                        grenade.FuseTime = 0.05f;
                        grenade.SpawnActive(boomPos);
                    }
                }
                else
                {
                    // 演出のみ（無害な爆発エフェクト）
                    if (Exiled.API.Features.Items.Item.Create(ItemType.GrenadeHE) is ExplosiveGrenade grenade)
                    {
                        grenade.FuseTime = 0.05f;
                        grenade.ConcussDuration = 0f;
                        grenade.BurnDuration = 0f;
                        grenade.MaxRadius = 0.01f;
                        grenade.SpawnActive(boomPos);
                    }
                }
                break;

            case "flickerlights":
                float flickerSec = Mathf.Max(0.2f, ev.Duration);
                if (string.IsNullOrWhiteSpace(ev.Target) || string.Equals(ev.Target, "All", StringComparison.OrdinalIgnoreCase))
                {
                    Map.TurnOffAllLights(flickerSec);
                }
                else if (Enum.TryParse(ev.Target, true, out RoomType roomType) && Room.Get(roomType) is { } room)
                {
                    room.TurnOffLights(flickerSec);
                }
                break;

            case "warhead":
                switch ((ev.Action ?? string.Empty).Trim().ToLowerInvariant())
                {
                    case "start":
                        Warhead.Start();
                        break;
                    case "stop":
                        Warhead.Stop();
                        break;
                    case "lock":
                        Warhead.IsLocked = true;
                        break;
                    case "unlock":
                        Warhead.IsLocked = false;
                        break;
                }
                break;

            case "schematic":
                if (!string.IsNullOrWhiteSpace(ev.Target))
                {
                    if (!scene.TryToWorld(ev.Position.ToVector3(), ev.Rotation.ToQuaternion(), ev.Room, ev.RoomRef, out Vector3 sp, out Quaternion sr)) break;
                    if (ObjectSpawner.TrySpawnSchematic(ev.Target, sp, sr, ev.Scale.ToVector3(), out SchematicObject schem))
                    {
                        spawnedSchematics.Add(schem);
                        if (ev.Duration > 0f)
                        {
                            auxCoroutines.Add(Timing.CallDelayed(ev.Duration, () =>
                            {
                                if (schem != null)
                                {
                                    spawnedSchematics.Remove(schem);
                                    try { schem.Destroy(); } catch { /* ignored */ }
                                }
                            }));
                        }
                    }
                }
                break;

            case "customcue":
            default:
                break;
        }

        if (!notify)
            return;

        try
        {
            EventFired?.Invoke(this, ev);
        }
        catch (Exception exception)
        {
            Log.Error($"[FilmmakerScenePlayer] EventFired ハンドラで例外: {exception}");
        }
    }

    // ───────────────────────────────
    // 再生ループ & フレーム評価
    // ───────────────────────────────

    private IEnumerator<float> PlaybackLoop()
    {
        // 音声は NetworkTime の速さで送られるので、シーンの時計も同じ時計に合わせる（deltaTime の積算はラグで遅れる）。
        double anchor = NetworkTime.time - currentTime;
        EvaluateAt(currentTime, fireEvents: false, applyCamera: ApplyCamera);
        FireEventsInRange(currentTime - FireEpsilon, currentTime);
        SyncAudioAt(currentTime);
        float lastTime = currentTime;

        while (!disposed && isPlaying && scene != null)
        {
            yield return Timing.WaitForOneFrame;

            if (disposed || !isPlaying || scene == null)
                yield break;

            float nextTime = (float)(NetworkTime.time - anchor);
            if (nextTime >= scene.Duration)
            {
                FireEventsInRange(lastTime, scene.Duration);
                if (loopOverride || scene.Loop)
                {
                    nextTime %= Mathf.Max(0.05f, scene.Duration);
                    anchor = NetworkTime.time - nextTime;
                    RewindStage();
                    StopAllAudio();
                    lastTime = -FireEpsilon;
                }
                else
                {
                    currentTime = scene.Duration;
                    EvaluateAt(currentTime, fireEvents: false, applyCamera: ApplyCamera);
                    isPlaying = false;
                    UnlockAllViewers();
                    try { onCompleted?.Invoke(); } catch (Exception ex) { Log.Error($"[FilmmakerScenePlayer] onCompleted 例外: {ex}"); }
                    yield break;
                }
            }

            currentTime = nextTime;
            FireEventsInRange(lastTime, currentTime);
            EvaluateAt(currentTime, fireEvents: false, applyCamera: ApplyCamera);
            SyncAudioAt(currentTime);
            lastTime = currentTime;
        }
    }

    /// <summary>
    /// <paramref name="time"/> から再生を始める前に、それより前の出来事を済ませた状態にします。
    /// 瞬間の演出（CASSIE・爆発・核・CustomCue・アクション）は飛ばし、続いているものは残り時間で再現します。
    /// </summary>
    private void CatchUpTo(float time)
    {
        if (scene == null)
            return;

        float before = time - FireEpsilon;
        catchingUp = true;
        foreach (SceneActorTrack actor in scene.Actors)
        {
            for (int i = 0; i < actor.Actions.Count; i++)
            {
                if (actor.Actions[i].Time <= before)
                    firedEvents.Add($"act:{actor.Id}:{i}");
            }
        }

        foreach (SceneGameEvent ev in scene.Events)
        {
            if (ev.Time > before)
                break;

            firedEvents.Add($"evt:{ev.Id}");
            float elapsed = time - ev.Time;
            switch ((ev.Type ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "door":
                    // 開閉・ロック・破壊は状態なので、時刻順に当てれば今の状態になる。
                    ExecuteGameEvent(ev, notify: false);
                    break;
                case "schematic" when ev.Duration <= 0f || elapsed < ev.Duration:
                case "hint" or "broadcast" or "flickerlights" when elapsed < ev.Duration:
                    ExecuteGameEvent(ev.WithDuration(ev.Duration > 0f ? ev.Duration - elapsed : 0f), notify: false);
                    break;
                case "letterbox" or "fade" or "mix":
                    ExecuteGameEvent(ev, notify: false);
                    break;
                case "viewereffect" when ev.Duration <= 0f || elapsed < ev.Duration:
                    ExecuteGameEvent(ev.WithDuration(ev.Duration > 0f ? ev.Duration - elapsed : 0f), notify: false);
                    break;
            }
        }

        catchingUp = false;
    }

    /// <summary>頭出しと折り返しの前に、役者と舞台を開演前へ戻します。</summary>
    private void RewindStage()
    {
        firedEvents.Clear();
        Camera.Reset();
        Stage.Reset();
        foreach (FilmmakerActorDriver driver in drivers.Values)
            driver.ResetTo();
    }

    /// <summary>
    /// 今の時刻で鳴っているべき音声だけを鳴らします。途中から入る音声はクリップの途中から、
    /// フェードイン中なら途中の音量から始め、停止時刻やクリップ終端を過ぎたものは止めます。
    /// </summary>
    private void SyncAudioAt(float time)
    {
        if (scene == null)
            return;

        wantedAudio.Clear();
        foreach (SceneAudioEvent audio in scene.Audio)
        {
            if (string.IsNullOrWhiteSpace(audio.ClipPath) || time < audio.Time || missingClips.Contains(audio.ClipPath))
                continue;

            if (audio.StopAt is { } stopAt && time >= stopAt)
                continue;

            float into = time - audio.Time;
            float clipLength = SpeakerApi.GetClipDuration(audio.ClipPath);
            if (!audio.Loop && clipLength > 0f && into >= clipLength)
                continue;

            wantedAudio.Add(audio.Id);

            // 一度鳴らしたものは、自然に終わっていても頭出し・ループ折り返しまで鳴らし直さない。
            float volume = VolumeAt(audio, into, time);
            if (!activeAudio.TryGetValue(audio.Id, out (Playback playback, float volume) active))
            {
                StartAudio(audio, into, volume);
            }
            else if (Mathf.Abs(active.volume - volume) > 0.01f)
            {
                active.playback.SetVolume(volume);
                activeAudio[audio.Id] = (active.playback, volume);
            }
        }

        foreach (string id in activeAudio.Keys.ToArray())
        {
            if (!wantedAudio.Contains(id))
                StopAudio(id);
        }
    }

    /// <summary>フェードインと曲の音量 (Mix) を掛けた、今の大きさ。</summary>
    private float VolumeAt(SceneAudioEvent audio, float into, float time)
    {
        float fade = audio.FadeIn > 0.05f ? Mathf.Clamp01(into / audio.FadeIn) : 1f;
        return Mathf.Clamp(audio.Volume, 0f, 5f) * fade * (audio.IsSpatial ? 1f : Stage.Mixer.MusicAt(time));
    }

    private void StartAudio(SceneAudioEvent audio, float offset, float volume)
    {
        string playerName = $"{SceneAudioPrefix}{scene.Name}_{audio.Id}";
        Vector3 audioPos = Vector3.zero;
        Transform attachParent = null;

        if (audio.IsSpatial)
        {
            if (!string.IsNullOrWhiteSpace(audio.RoomRef) && FilmmakerRoomResolver.Resolve(scene, audio.RoomRef).Room == null) return;
            if (!string.IsNullOrWhiteSpace(audio.AttachActorId) && TryGetSpawnedActor(audio.AttachActorId, out Npc attachNpc))
            {
                audioPos = attachNpc.Position;
                attachParent = attachNpc.Transform;
            }
            else
            {
                if (!scene.TryToWorld(audio.Position.ToVector3(), Quaternion.identity, audio.Room, audio.RoomRef, out audioPos, out _)) return;
            }
        }

        float maxDist = audio.IsSpatial ? Mathf.Max(1f, audio.MaxDistance) : 99999f;
        float minDist = audio.IsSpatial ? Mathf.Max(0.1f, audio.MinDistance) : 0.1f;
        float startAt = Mathf.Max(0f, offset);

        Playback playback = audio.Loop
            ? SpeakerApi.PlayLoop(audio.ClipPath, playerName, audioPos, parent: attachParent, isSpatial: audio.IsSpatial, maxDistance: maxDist, minDistance: minDist, volume: volume, startAt: startAt, lead: AudioLead)
            : SpeakerApi.Play(audio.ClipPath, playerName, audioPos, destroyOnEnd: true, parent: attachParent, isSpatial: audio.IsSpatial, maxDistance: maxDist, minDistance: minDist, volume: volume, startAt: startAt, lead: AudioLead);

        activeAudio[audio.Id] = (playback, volume);
    }

    private void EvaluateAt(float time, bool fireEvents, bool applyCamera = true)
    {
        if (scene == null)
            return;

        foreach (FilmmakerActorDriver driver in drivers.Values)
        {
            if (driver.TrackId != HeldActorId)
                driver.Tick(time, isPlaying);
        }

        // 追従と注視は役者の今の位置を見るので、カメラは役者のあとに決める。
        Vector3 cameraPosition = default;
        Quaternion cameraRotation = default;
        bool hasCamera = applyCamera && scene.CameraKeys.Count > 0 && Camera.TryEvaluate(time, out cameraPosition, out cameraRotation);
        foreach (uint netId in viewerNetIds.ToArray())
        {
            Player viewer = FindViewer(netId);
            if (viewer == null)
            {
                viewerNetIds.Remove(netId);
                UnlockViewer(netId);
                continue;
            }

            if (hasCamera)
                ApplyPoseToPlayer(viewer, cameraPosition, cameraRotation);
        }

        Stage.Overlay.Tick(time);

        foreach (SceneLightTrack track in scene.Lights)
        {
            if (!lightsByTrackId.TryGetValue(track.Id, out Light light) || light?.Base == null)
                continue;

            if (!TryEvaluateLightWorld(scene, track.Keys, time, out Vector3 worldPos, out Color color, out float intensity, out float range))
            {
                light.Destroy();
                lightsByTrackId.Remove(track.Id);
                continue;
            }

            light.Position = worldPos;
            light.Color = color;
            light.Intensity = intensity;
            light.Range = range;
        }

        ApplyRoomLightsAt(time);

        if (fireEvents)
            FireEventsInRange(-0.001f, time);
    }

    internal static void ApplyPoseToPlayer(Player target, Vector3 worldPos, Quaternion worldRot, bool clearVelocity = true)
    {
        if (target?.ReferenceHub?.roleManager?.CurrentRole is not IFpcRole fpcRole ||
            fpcRole.FpcModule?.ModuleReady != true)
            return;

        if (!IsFinite(worldPos))
            return;

        WaypointChunkStreamer.EnsureCoverage(worldPos);
        target.Position = worldPos;
        fpcRole.FpcModule.Motor.ReceivedPosition = new RelativePosition(worldPos);
        target.Rotation = worldRot;
        if (clearVelocity) fpcRole.FpcModule.Motor.Velocity = Vector3.zero;
        fpcRole.FpcModule.Motor.ResetFallDamageCooldown();
    }

    private void FireEventsInRange(float fromExclusive, float toInclusive)
    {
        if (scene == null)
            return;

        foreach (SceneActorTrack actor in scene.Actors)
        {
            if (!TryGetDriver(actor.Id, out FilmmakerActorDriver driver))
                continue;

            for (int i = 0; i < actor.Actions.Count; i++)
            {
                SceneActionPin pin = actor.Actions[i];
                if (pin.Time <= fromExclusive || pin.Time > toInclusive)
                    continue;

                string key = $"act:{actor.Id}:{i}";
                if (!firedEvents.Add(key))
                    continue;

                if (!string.IsNullOrWhiteSpace(pin.Type))
                    driver.Perform(pin, toInclusive);
                else if (!string.IsNullOrWhiteSpace(pin.Path))
                    DummyActions.TryInvoke(driver.Npc, pin.Path, out _);
            }
        }

        foreach (SceneGameEvent ev in scene.Events)
        {
            if (ev.Time <= fromExclusive || ev.Time > toInclusive)
                continue;

            string key = $"evt:{ev.Id}";
            if (!firedEvents.Add(key))
                continue;

            ExecuteGameEvent(ev);
        }
    }

    // ───────────────────────────────
    // エンティティ同期（差分追加・削除）
    // ───────────────────────────────

    private void SyncSceneEntities(FilmmakerScene targetScene)
    {
        // 不要になったアクターを削除
        HashSet<string> wantedActors = [.. targetScene.Actors.Select(a => a.Id)];
        foreach (string existingId in drivers.Keys.ToArray())
        {
            if (!wantedActors.Contains(existingId))
                ReleaseActor(existingId);
        }

        foreach (SceneActorTrack track in targetScene.Actors)
        {
            if (TryGetDriver(track.Id, out FilmmakerActorDriver existing))
            {
                existing.SetTrack(track);
                existing.ResetTo();
                continue;
            }

            ReleaseActor(track.Id);
            Npc spawned = Npc.Spawn(string.IsNullOrWhiteSpace(track.Name) ? "Actor" : track.Name, RoleTypeId.Spectator, true);

            // 演出用の内部 NPC: Tab のプレイヤー一覧・観戦・ロビーの開始人数に出さない。
            InternalNpcRegistry.Register(spawned, InternalNpcCategory.Generic);
            spawned.HideNpcFromClientPlayerList("FilmmakerScene:spawn");

            string trackId = track.Id;
            Timing.CallDelayed(Npc.SpawnSetRoleDelay + 0.1f, () =>
            {
                // 待っている間にシーンが差し替わっていることがあるので、今のトラックで設定する。
                SceneActorTrack current = scene?.Actors.FirstOrDefault(a => a.Id == trackId);
                if (disposed || current == null || spawned == null || !spawned.IsConnected || drivers.ContainsKey(trackId))
                {
                    if (spawned != null)
                        DestroyActor(spawned);
                    return;
                }

                spawned.HideNpcFromClientPlayerList("FilmmakerScene:ready");
                spawned.InfoArea = 0;
                var driver = new FilmmakerActorDriver(this, current, spawned);
                drivers[trackId] = driver;
                StagedActors[driver.NetId] = (this, driver);
            });
        }

        // ライト同期
        HashSet<string> wantedLights = [.. targetScene.Lights.Select(l => l.Id)];
        foreach (string existingId in lightsByTrackId.Keys.ToArray())
        {
            if (!wantedLights.Contains(existingId))
            {
                if (lightsByTrackId[existingId]?.Base != null)
                    lightsByTrackId[existingId].Destroy();
                lightsByTrackId.Remove(existingId);
            }
        }

        foreach (SceneLightTrack track in targetScene.Lights)
        {
            if (!TryEvaluateLightWorld(targetScene, track.Keys, currentTime, out _, out _, out _, out _))
            {
                if (lightsByTrackId.TryGetValue(track.Id, out Light unresolved)) { if (unresolved?.Base != null) unresolved.Destroy(); lightsByTrackId.Remove(track.Id); }
                continue;
            }
            if (lightsByTrackId.TryGetValue(track.Id, out Light existing) && existing?.Base != null)
            {
                existing.ShadowType = track.Shadows ? LightShadows.Soft : LightShadows.None;
                continue;
            }

            Vector3 pos = Vector3.zero;
            Color color = Color.white;
            float intensity = 300f;
            float range = 12f;

            if (TryEvaluateLightWorld(targetScene, track.Keys, currentTime, out Vector3 lp, out Color c, out float i, out float r))
            {
                pos = lp;
                color = c;
                intensity = i;
                range = r;
            }

            Light created = Light.Create(position: pos, color: color, spawn: false);
            created.Intensity = intensity;
            created.Range = range;
            created.ShadowType = track.Shadows ? LightShadows.Soft : LightShadows.None;
            created.Spawn();
            lightsByTrackId[track.Id] = created;
        }

        // 再生中に読み込むと詰まり、尺も分からないので、編集・開始時に読んでおく。
        foreach (SceneAudioEvent audio in targetScene.Audio)
        {
            if (string.IsNullOrWhiteSpace(audio.ClipPath) || missingClips.Contains(audio.ClipPath))
                continue;

            if (SpeakerApi.GetClipDuration(audio.ClipPath) <= 0f && !SpeakerApi.TryLoadClip(audio.ClipPath))
                missingClips.Add(audio.ClipPath);
        }
    }

    private void ApplyRoomLightsAt(float time)
    {
        if (scene == null || scene.RoomLights.Count == 0)
            return;

        Dictionary<Room, SceneRoomLightEvent> latestByRoom = new();
        foreach (SceneRoomLightEvent ev in scene.RoomLights)
        {
            if (ev.Time > time)
                break;

            if (!Enum.TryParse(ev.Room, true, out RoomType roomType) || roomType == RoomType.Unknown)
                continue;

            Room room = Room.Get(roomType);
            if (room != null)
                latestByRoom[room] = ev;
        }

        foreach (KeyValuePair<Room, SceneRoomLightEvent> pair in latestByRoom)
        {
            Room room = pair.Key;
            SceneRoomLightEvent ev = pair.Value;

            if (!savedRooms.ContainsKey(room))
                savedRooms[room] = new RoomLightSnapshot(room.AreLightsOff, room.Color);

            room.AreLightsOff = !ev.LightsOn;
            if (!string.IsNullOrWhiteSpace(ev.Color) && ColorUtility.TryParseHtmlString(ev.Color, out Color parsed))
                room.Color = parsed;
        }
    }

    private void RestoreAllRooms()
    {
        foreach (KeyValuePair<Room, RoomLightSnapshot> pair in savedRooms)
        {
            Room room = pair.Key;
            if (room == null)
                continue;

            room.AreLightsOff = pair.Value.LightsOff;
            if (pair.Value.Color == Color.clear)
                room.ResetColor();
            else
                room.Color = pair.Value.Color;
        }

        savedRooms.Clear();
    }

    private void StopAudio(string id)
    {
        if (activeAudio.TryGetValue(id, out (Playback playback, float volume) active))
        {
            active.playback.Stop();
            activeAudio.Remove(id);
        }
    }

    private void StopAllAudio()
    {
        foreach ((Playback playback, _) in activeAudio.Values.ToArray())
            playback.Stop();

        activeAudio.Clear();
    }

    private IEnumerable<Player> ResolveEventRecipients(string targetMode)
    {
        if (string.Equals(targetMode, "Viewers", StringComparison.OrdinalIgnoreCase) && viewerNetIds.Count > 0)
            return Player.List.Where(p => p.IsSafePlayer() && !p.IsNPC && viewerNetIds.Contains(p.GetNetId()));

        return Player.List.Where(p => p.IsSafePlayer() && !p.IsNPC);
    }

    private void ExecuteDoorEvent(SceneGameEvent ev)
    {
        string action = (ev.Action ?? "Open").Trim().ToLowerInvariant();
        foreach (Door door in Stage.FindDoors(ev))
        {
            if (door == null)
                continue;

            Stage.RememberDoor(door);

            switch (action)
            {
                case "open":
                    door.IsOpen = true;
                    break;
                case "close":
                    door.IsOpen = false;
                    break;
                case "lock":
                    door.Lock(ev.Duration > 0f ? ev.Duration : 30f, DoorLockType.AdminCommand);
                    break;
                case "unlock":
                    door.Unlock();
                    break;
                case "break":
                    if (door is BreakableDoor breakable && !breakable.IsDestroyed)
                        breakable.Break();
                    break;
                case "repair":
                    if (door is BreakableDoor broken && broken.IsDestroyed)
                        broken.Repair();
                    break;
            }
        }
    }

    private void DestroySpawnedSchematics()
    {
        foreach (SchematicObject schem in spawnedSchematics.ToArray())
        {
            if (schem != null)
            {
                try { schem.Destroy(); } catch { /* ignored */ }
            }
        }

        spawnedSchematics.Clear();
    }

    private void KillAuxCoroutines()
    {
        foreach (CoroutineHandle h in auxCoroutines)
        {
            if (h.IsRunning)
                Timing.KillCoroutines(h);
        }

        auxCoroutines.Clear();
    }

    private void LockAllViewers()
    {
        foreach (uint netId in viewerNetIds.ToArray())
        {
            Player viewer = Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
            if (viewer != null)
                TryLockViewer(viewer, netId);
        }
    }

    private void UnlockAllViewers()
    {
        foreach (uint netId in movementLocks.Keys.ToArray())
            UnlockViewer(netId);
    }

    private void TryLockViewer(Player viewer, uint netId)
    {
        if (movementLocks.ContainsKey(netId))
            return;

        if (viewer.ReferenceHub?.roleManager?.CurrentRole is not IFpcRole fpcRole || fpcRole.FpcModule?.ModuleReady != true)
            return;

        var lockObj = new LockMovementOverride();
        fpcRole.FpcModule.Motor.RegisterMovementLock(lockObj);
        movementLocks[netId] = (fpcRole, lockObj);
    }

    private void UnlockViewer(uint netId)
    {
        if (!movementLocks.TryGetValue(netId, out (IFpcRole fpc, LockMovementOverride lockObj) entry))
            return;

        movementLocks.Remove(netId);
        try { entry.fpc?.FpcModule?.Motor?.UnregisterMovementLock(entry.lockObj); }
        catch { /* ignored */ }
    }

    private void ReleaseActor(string trackId)
    {
        if (!drivers.TryGetValue(trackId, out FilmmakerActorDriver driver))
            return;

        driver.Dispose();
        drivers.Remove(trackId);
        StagedActors.Remove(driver.NetId);
        DestroyActor(driver.Npc);
    }

    private static void DestroyActor(Npc npc)
    {
        if (npc == null)
            return;

        FilmmakerAnimationPlayer.Stop(npc);
        InternalNpcRegistry.Unregister(npc.Id);
        if (npc.IsConnected)
            npc.Destroy();
    }

    // ───────────────────────────────
    // 補間計算（Smooth / Linear / Cut）
    // ───────────────────────────────

    /// <summary>
    /// キーをそれぞれの基準部屋でワールド座標へ直してから補間します。部屋をまたぐ移動も、シードが変わっても
    /// 各キーの部屋に付いていきます。
    /// </summary>
    private static readonly List<SceneTransformKey> ResolvableTransforms = new();
    private static readonly List<SceneLightKey> ResolvableLights = new();

    public static bool TryEvaluateWorld(
        FilmmakerScene scene,
        IReadOnlyList<SceneTransformKey> keys,
        float time,
        out Vector3 position,
        out Quaternion rotation)
    {
        ResolvableTransforms.Clear();
        if (keys != null) foreach (SceneTransformKey key in keys)
            if (string.IsNullOrWhiteSpace(key.RoomRef) || FilmmakerRoomResolver.Resolve(scene, key.RoomRef).Room != null) ResolvableTransforms.Add(key);
        return TryEvaluateTransform(ResolvableTransforms, time, key =>
        {
            scene.TryToWorld(key.Position.ToVector3(), key.Rotation.ToQuaternion(), key.Room, key.RoomRef, out Vector3 p, out Quaternion r);
            return (p, r);
        }, out position, out rotation);
    }

    public static bool TryEvaluateTransform(
        IReadOnlyList<SceneTransformKey> keys,
        float time,
        out Vector3 position,
        out Quaternion rotation)
        => TryEvaluateTransform(keys, time, key => (key.Position.ToVector3(), key.Rotation.ToQuaternion()), out position, out rotation);

    private static bool TryEvaluateTransform(
        IReadOnlyList<SceneTransformKey> keys,
        float time,
        Func<SceneTransformKey, (Vector3 pos, Quaternion rot)> resolve,
        out Vector3 position,
        out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        if (keys == null || keys.Count == 0)
            return false;

        // ちょうどキーの時刻ならそのキー。同時刻に重ねたキー (到達 → Cut) は後ろのもの = 切替後。
        for (int i = keys.Count - 1; i >= 0; i--)
        {
            if (Mathf.Abs(keys[i].Time - time) < 0.0005f)
            {
                (position, rotation) = resolve(keys[i]);
                return true;
            }
        }

        if (keys.Count == 1 || time <= keys[0].Time)
        {
            (position, rotation) = resolve(keys[0]);
            return true;
        }

        int last = keys.Count - 1;
        if (time >= keys[last].Time)
        {
            (position, rotation) = resolve(keys[last]);
            return true;
        }

        for (int i = 0; i < last; i++)
        {
            SceneTransformKey a = keys[i];
            SceneTransformKey b = keys[i + 1];
            if (time < a.Time || time > b.Time)
                continue;

            // 次キー (b) が Cut の場合だけ、b の時刻に到達するまで前キー (a) を定点維持して瞬間切替する。
            // Cut キーの次の区間 (a が Cut, b が Smooth/Linear) は普通に a → b へ補間移動する。
            if (b.ParsedBlend == SceneBlendMode.Cut)
            {
                (position, rotation) = resolve(Mathf.Approximately(time, b.Time) ? b : a);
                return true;
            }

            float span = Mathf.Max(0.0001f, b.Time - a.Time);
            float t = Mathf.Clamp01((time - a.Time) / span);
            if (b.ParsedBlend == SceneBlendMode.Smooth)
                t = Mathf.SmoothStep(0f, 1f, t);

            (Vector3 pa, Quaternion ra) = resolve(a);
            (Vector3 pb, Quaternion rb) = resolve(b);
            position = Vector3.Lerp(pa, pb, t);
            rotation = Quaternion.Slerp(ra, rb, t);
            return true;
        }

        return false;
    }

    /// <summary>ライトキーの位置を各キーの基準部屋でワールド座標にして補間します。</summary>
    public static bool TryEvaluateLightWorld(
        FilmmakerScene scene,
        IReadOnlyList<SceneLightKey> keys,
        float time,
        out Vector3 position,
        out Color color,
        out float intensity,
        out float range)
    {
        ResolvableLights.Clear();
        if (keys != null) foreach (SceneLightKey key in keys)
            if (string.IsNullOrWhiteSpace(key.RoomRef) || FilmmakerRoomResolver.Resolve(scene, key.RoomRef).Room != null) ResolvableLights.Add(key);
        return TryEvaluateLight(ResolvableLights, time, key =>
        {
            scene.TryToWorld(key.Position.ToVector3(), Quaternion.identity, key.Room, key.RoomRef, out Vector3 p, out _);
            return p;
        }, out position, out color, out intensity, out range);
    }

    public static bool TryEvaluateLight(
        IReadOnlyList<SceneLightKey> keys,
        float time,
        out Vector3 position,
        out Color color,
        out float intensity,
        out float range)
        => TryEvaluateLight(keys, time, key => key.Position.ToVector3(), out position, out color, out intensity, out range);

    private static bool TryEvaluateLight(
        IReadOnlyList<SceneLightKey> keys,
        float time,
        Func<SceneLightKey, Vector3> resolve,
        out Vector3 position,
        out Color color,
        out float intensity,
        out float range)
    {
        position = Vector3.zero;
        color = Color.white;
        intensity = 300f;
        range = 12f;

        if (keys == null || keys.Count == 0)
            return false;

        if (keys.Count == 1 || time <= keys[0].Time)
        {
            ApplyLightKey(keys[0], resolve, out position, out color, out intensity, out range);
            return true;
        }

        int last = keys.Count - 1;
        if (time >= keys[last].Time)
        {
            ApplyLightKey(keys[last], resolve, out position, out color, out intensity, out range);
            return true;
        }

        for (int i = 0; i < last; i++)
        {
            SceneLightKey a = keys[i];
            SceneLightKey b = keys[i + 1];
            if (time < a.Time || time > b.Time)
                continue;

            if (b.ParsedBlend == SceneBlendMode.Cut)
            {
                ApplyLightKey(Mathf.Approximately(time, b.Time) ? b : a, resolve, out position, out color, out intensity, out range);
                return true;
            }

            float span = Mathf.Max(0.0001f, b.Time - a.Time);
            float t = Mathf.Clamp01((time - a.Time) / span);
            if (b.ParsedBlend == SceneBlendMode.Smooth)
                t = Mathf.SmoothStep(0f, 1f, t);

            ApplyLightKey(a, resolve, out Vector3 pa, out Color ca, out float ia, out float ra);
            ApplyLightKey(b, resolve, out Vector3 pb, out Color cb, out float ib, out float rb);

            position = Vector3.Lerp(pa, pb, t);
            color = Color.Lerp(ca, cb, t);
            intensity = Mathf.Lerp(ia, ib, t);
            range = Mathf.Lerp(ra, rb, t);
            return true;
        }

        return false;
    }

    private static void ApplyLightKey(SceneLightKey key, Func<SceneLightKey, Vector3> resolve, out Vector3 pos, out Color color, out float intensity, out float range)
    {
        pos = resolve(key);
        color = ColorUtility.TryParseHtmlString(key.Color, out Color parsed) ? parsed : Color.white;
        intensity = Mathf.Max(0f, key.Intensity);
        range = Mathf.Max(0.1f, key.Range);
    }

    private static bool IsFinite(Vector3 v)
        => !float.IsNaN(v.x) && !float.IsInfinity(v.x)
           && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
           && !float.IsNaN(v.z) && !float.IsInfinity(v.z);

    private readonly struct RoomLightSnapshot(bool lightsOff, Color color)
    {
        public bool LightsOff { get; } = lightsOff;
        public Color Color { get; } = color;
    }

    private sealed class LockMovementOverride : ICursorOverride
    {
        public CursorOverrideMode CursorOverride => CursorOverrideMode.NoOverride;
        public bool LockMovement => true;
        public bool LockCameraMovement => true;
    }
}

/// <summary>
/// ラウンド切替時に稼働中の <see cref="FilmmakerScenePlayer"/> を安全に片付けます。
/// </summary>
public sealed class FilmmakerScenePlayerLifecycle : EventHandlerBase
{
    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += FilmmakerScenePlayer.StopAll;
        Exiled.Events.Handlers.Map.Generated += FilmmakerRoomResolver.Invalidate;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= FilmmakerScenePlayer.StopAll;
        Exiled.Events.Handlers.Map.Generated -= FilmmakerRoomResolver.Invalidate;
        FilmmakerRoomResolver.Invalidate();
        FilmmakerScenePlayer.StopAll();
        base.UnregisterEvents();
    }
}
