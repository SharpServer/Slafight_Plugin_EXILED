using System;
using System.Collections.Generic;
using System.Linq;
using CommandSystem.Commands.RemoteAdmin.Cleanup;
using CustomPlayerEffects;
using Decals;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using InventorySystem.Items.Pickups;
using Mirror;
using PlayerRoles;
using PlayerRoles.ChaosCar;
using PlayerRoles.FirstPersonControl.Spawnpoints.SpawnSequences.NtfHelicopter;
using PlayerRoles.Ragdolls;
using PlayerRoles.PlayableScps.Scp3114;
using Respawning;
using Respawning.Waves;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomMaps.Features.Warhead;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// 舞台装置 (扉・乗り物・テスラ・画面効果) と、その後始末を受け持ちます。
/// ロビーで流したシーンの跡がラウンドへ残らないよう、変えたものは頭出しと終了のときに元へ戻します。
/// </summary>
internal sealed class FilmmakerStage : IDisposable
{
    private const string SmokeGroup = "filmmaker";
    private const int MaxRagdolls = 26;

    private readonly FilmmakerScenePlayer owner;
    private readonly HashSet<ushort> itemSerials = [];
    private readonly List<BasicRagdoll> ragdolls = [];
    private readonly Dictionary<Door, (bool open, DoorLockType locks)> doors = [];
    private readonly Dictionary<Window, float> intactWindows = [];
    private readonly HashSet<Door> destroyedDoors = [];
    private readonly HashSet<string> viewerEffects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Faction, float> influence = [];

    private bool helicopterUsed;
    private bool carUsed;

    public FilmmakerStage(FilmmakerScenePlayer owner)
    {
        this.owner = owner;
        Mixer = new FilmmakerMixer(owner);
        RagdollManager.OnRagdollSpawned += OnRagdollSpawned;
        foreach (Window window in Window.List)
        {
            if (!window.IsBroken)
                intactWindows[window] = window.Base.Health;
        }

        foreach (Door door in Door.List)
        {
            if (door is BreakableDoor { IsDestroyed: true })
                destroyedDoors.Add(door);
        }

        foreach (KeyValuePair<Faction, float> pair in FactionInfluenceManager.Influence)
            influence[pair.Key] = pair.Value;
    }

    public FilmmakerOverlay Overlay { get; } = new();

    public FilmmakerMixer Mixer { get; }

    /// <summary>台本の ViewerEffect を掛けている最中か。それ以外の画面効果は見ている人に付けない。</summary>
    public bool IsApplyingViewerEffect { get; private set; }

    public void TrackItem(ushort serial)
    {
        if (serial != 0)
            itemSerials.Add(serial);
    }

    /// <summary>このクラスが受け持つイベントなら実行して true を返します。</summary>
    public bool TryExecute(SceneGameEvent ev, float time)
    {
        switch ((ev.Type ?? "").Trim().ToLowerInvariant())
        {
            case "title":
                Overlay.ShowTitle(time, ev.Text, ev.Action, ev.Duration, ev.Value, ParseColor(ev.Target, Color.white));
                return true;

            case "fade":
                Overlay.Fade(time, ParseColor(ev.Target, Color.black), ev.Value, ev.Duration);
                return true;

            case "flash":
                Overlay.Flash(time, ParseColor(ev.Target, Color.white), ev.Value > 0f ? ev.Value : 1f, ev.Duration);
                return true;

            case "letterbox":
                Overlay.SetLetterbox(time, ev.Value, ev.Duration);
                return true;

            case "punch":
                owner.Camera.AddPunch(time, ev.Value > 0f ? ev.Value : 1f, ev.Duration);
                return true;

            case "viewereffect":
                ApplyViewerEffect(ev);
                return true;

            case "mix":
                Mixer.Set(ev.Target, time, ev.Value, ev.Duration);
                return true;

            case "vehicle":
                RunVehicle(ev);
                return true;

            case "tesla":
                if (owner.TryResolvePosition(ev, out Vector3 gatePosition))
                    Exiled.API.Features.TeslaGate.List.OrderBy(gate => (gate.Position - gatePosition).sqrMagnitude).FirstOrDefault()?.Trigger(ev.Flag);
                return true;

            case "smoke":
                if (owner.TryResolvePosition(ev, out Vector3 smokePosition))
                    WarheadBoomEffectUtil.CreateAndStartEffect(smokePosition, ev.Duration, group: SmokeGroup, spawnRadiusXZ: Mathf.Max(0.5f, ev.Value), maxRiseHeight: 26f);
                return true;

            case "clear":
                Clear(ev.Target);
                return true;

            default:
                return false;
        }
    }

    // ───────────────────────────────
    // 扉
    // ───────────────────────────────

    /// <summary><see cref="SceneGameEvent.Target"/> の扉。空で位置があれば、そこに一番近い扉 1 枚。</summary>
    public IEnumerable<Door> FindDoors(SceneGameEvent ev)
    {
        bool placed = !string.IsNullOrWhiteSpace(ev.RoomRef) || ev.Position.ToVector3() != Vector3.zero;
        if (string.IsNullOrWhiteSpace(ev.Target) && placed)
        {
            if (!owner.TryResolvePosition(ev, out Vector3 position))
                return [];

            Door nearest = Door.List.OrderBy(door => (door.Position - position).sqrMagnitude).FirstOrDefault();
            return nearest != null && (nearest.Position - position).magnitude < 6f ? [nearest] : [];
        }

        if (string.IsNullOrWhiteSpace(ev.Target) || string.Equals(ev.Target, "All", StringComparison.OrdinalIgnoreCase))
            return Door.List;

        return Enum.TryParse(ev.Target, true, out DoorType type) && Door.Get(type) is { } single ? [single] : [];
    }

    public void RememberDoor(Door door)
    {
        if (!doors.ContainsKey(door))
            doors[door] = (door.IsOpen, door.DoorLockType);
    }

    private void RestoreDoors()
    {
        foreach (KeyValuePair<Door, (bool open, DoorLockType locks)> pair in doors)
        {
            Door door = pair.Key;
            if (door?.Base == null)
                continue;

            if (door is BreakableDoor { IsDestroyed: true } broken)
                broken.Repair();

            if (door.DoorLockType != pair.Value.locks)
            {
                door.Unlock();
                if (pair.Value.locks != DoorLockType.None)
                    door.ChangeLock(pair.Value.locks);
            }

            door.IsOpen = pair.Value.open;
        }

        doors.Clear();

        // 台本にない爆風や突進で壊れた扉も直す。
        foreach (Door door in Door.List)
        {
            if (door is BreakableDoor { IsDestroyed: true } broken && !destroyedDoors.Contains(door))
                broken.Repair();
        }
    }

    // ───────────────────────────────
    // 乗り物
    // ───────────────────────────────

    /// <summary>
    /// 増援演出だけを動かします。ウェーブの時計・トークン・出現人数には触りません。<br/>
    /// Action: <c>HeliArrive</c> / <c>HeliDeploy</c> (Target のアクターをラペリング降下) / <c>HeliLeave</c> / <c>ChaosCar</c> / <c>Stop</c>
    /// </summary>
    private void RunVehicle(SceneGameEvent ev)
    {
        switch ((ev.Action ?? "").Trim().ToLowerInvariant())
        {
            case "heliarrive":
                helicopterUsed = true;
                Helicopter?.ServerSetArriving(targetState: true, force: true);
                break;

            case "helideploy":
                if (HelicopterSequenceSpawner.Singleton == null)
                    break;

                foreach (string id in (ev.Target ?? "").Split(','))
                {
                    if (!owner.TryGetDriver(id.Trim(), out FilmmakerActorDriver driver) || !driver.IsOnStage)
                        continue;

                    // 順番が来るまでは本来の待機場所に置く。そのままだと着地点に立って見えてしまう。
                    driver.Npc.Position = HelicopterSequenceSpawner.Singleton.Position;
                    driver.Npc.DisableEffect(EffectType.SpawnProtected);
                    HelicopterSequenceSpawner.Singleton.ServerRegisterSpawnedPlayer(driver.Npc.ReferenceHub.roleManager.CurrentRole);

                    // 本体はロープが出る前の登録を無視するが、シーンはロープと同時に滑り降りる絵のため早めに降ろす。
                    if (!HelicopterSequenceAnimator.RopeDeployed)
                    {
                        driver.Npc.ReferenceHub.playerEffectsController.EnableEffect<Rappelling>();
                        HelicopterSequenceSpawner.Singleton._playersToDeploy.Add(new HelicopterSequenceSpawner.PlayerToDeploy(driver.Npc.ReferenceHub));
                    }
                }

                break;

            case "helileave":
                Helicopter?.ServerSetArriving(targetState: false, force: false);
                break;

            case "chaoscar":
                if (!WaveManager.TryGet(out ChaosSpawnWave wave) || ChaosCarAnimPlayer.Singleton == null)
                    break;

                // クライアントは Trigger の通知で、サーバーは直接再生する。サーバー側は検問の遮断機とカメラの追従に要る。
                carUsed = true;
                WaveUpdateMessage.ServerSendUpdate(wave, UpdateMessageFlags.Trigger);
                ChaosCarAnimPlayer.Singleton.Play();
                break;

            case "stop":
                StopVehicles();
                break;
        }
    }

    private static HelicopterSequenceAnimator Helicopter => UnityEngine.Object.FindAnyObjectByType<HelicopterSequenceAnimator>();

    public static bool TryGetVehicle(string name, out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        switch (name)
        {
            case "@heli" when HelicopterSequenceAnimator.IsAnimationPlaying:
                position = HelicopterSequenceAnimator.LastPosition;
                rotation = HelicopterSequenceAnimator.LastRotation;
                return true;

            case "@car" when ChaosCarAnimPlayer.Singleton != null && ChaosCarAnimPlayer.Singleton._receiver is { } car && car != null && car.gameObject.activeSelf:
                car.transform.GetPositionAndRotation(out position, out rotation);
                return true;

            default:
                return false;
        }
    }

    private void StopVehicles()
    {
        if (helicopterUsed)
        {
            helicopterUsed = false;
            if (HelicopterSequenceSpawner.Singleton != null)
                HelicopterSequenceSpawner.Singleton.ResetDeployments();
            Helicopter?.ServerSetArriving(targetState: false, force: false);
        }

        if (carUsed && ChaosCarAnimPlayer.Singleton != null)
        {
            // クライアントの車は最後まで走り去るが、サーバー側の轢き判定は残さない。
            carUsed = false;
            ChaosCarAnimPlayer.Singleton._playbackSw.Stop();
            ChaosCarAnimPlayer.Singleton._receiver.gameObject.SetActive(false);
        }
    }

    // ───────────────────────────────
    // 見ている人
    // ───────────────────────────────

    private void ApplyViewerEffect(SceneGameEvent ev)
    {
        string name = (ev.Target ?? "").Trim();
        if (name.Length == 0)
            return;

        viewerEffects.Add(name);
        IsApplyingViewerEffect = true;
        foreach (Player viewer in owner.Viewers)
        {
            if (TryGetEffect(viewer, name, out StatusEffectBase effect))
                effect.ServerSetState((byte)Mathf.Clamp(ev.Value, 0f, 255f), ev.Value > 0f ? ev.Duration : 0f);
        }

        IsApplyingViewerEffect = false;
    }

    /// <summary>効果をクラス名で探す。VisualTraumatized のようなプラグイン独自の見た目だけの効果も選べる。</summary>
    private static bool TryGetEffect(Player viewer, string name, out StatusEffectBase effect)
    {
        effect = viewer.ReferenceHub.playerEffectsController.AllEffects.FirstOrDefault(candidate =>
            string.Equals(candidate.GetType().Name, name, StringComparison.OrdinalIgnoreCase));
        return effect != null;
    }

    public void ClearViewer(Player viewer)
    {
        Overlay.RemoveViewer(viewer);
        DisableViewerEffects(viewer);
    }

    private void DisableViewerEffects(Player viewer)
    {
        foreach (string name in viewerEffects)
        {
            if (TryGetEffect(viewer, name, out StatusEffectBase effect))
                effect.ServerDisable();
        }
    }

    // ───────────────────────────────
    // 後始末
    // ───────────────────────────────

    private void OnRagdollSpawned(BasicRagdoll ragdoll)
    {
        if (ragdoll == null)
            return;

        // SCP-3114 は最初の登場で変装用の死体を 2 体置く。持ち主は空で、名前だけが役者のものになる。
        bool disguiseCorpse = ragdoll.Info.OwnerHub == null && ragdoll.Info.Handler is Scp3114DamageHandler && owner.HasActorNamed(ragdoll.Info.Nickname);
        if (!disguiseCorpse && !owner.IsActor(ragdoll.Info.OwnerHub))
            return;

        ragdolls.Add(ragdoll);
        while (ragdolls.Count > MaxRagdolls)
        {
            DestroyRagdoll(ragdolls[0]);
            ragdolls.RemoveAt(0);
        }
    }

    private static void DestroyRagdoll(BasicRagdoll ragdoll)
    {
        if (ragdoll != null && ragdoll.gameObject != null)
            NetworkServer.Destroy(ragdoll.gameObject);
    }

    /// <param name="what">ragdolls / pickups / decals / effects。空なら全部。</param>
    private void Clear(string what)
    {
        what = (what ?? "").Trim().ToLowerInvariant();
        bool all = what is "" or "all";
        if (all || what == "ragdolls")
        {
            foreach (BasicRagdoll ragdoll in ragdolls)
                DestroyRagdoll(ragdoll);

            ragdolls.Clear();
        }

        if (all || what == "pickups")
        {
            foreach (ItemPickupBase pickup in UnityEngine.Object.FindObjectsByType<ItemPickupBase>())
            {
                if (itemSerials.Contains(pickup.Info.Serial) || (pickup.PreviousOwner.IsSet && owner.IsActor(pickup.PreviousOwner.Hub)))
                    pickup.DestroySelf();
            }

            itemSerials.Clear();
        }

        if (all || what == "decals")
        {
            foreach (Player viewer in owner.Viewers.Where(NetGuards.IsReadyClient))
            {
                foreach (DecalPoolType type in new[] { DecalPoolType.Bullet, DecalPoolType.Blood, DecalPoolType.Buckshot, DecalPoolType.GlassCrack })
                    viewer.Connection.Send(new DecalCleanupMessage(type, int.MaxValue));
            }
        }

        if (all || what == "effects")
        {
            foreach (Player viewer in owner.Viewers)
                DisableViewerEffects(viewer);

            viewerEffects.Clear();
        }
    }

    /// <summary>頭出しと折り返しのときに、舞台を開演前の状態へ戻します。</summary>
    public void Reset()
    {
        WarheadBoomEffectUtil.StopGroup(SmokeGroup);
        StopVehicles();
        Clear(null);
        RestoreDoors();
        RestoreWindows();
        foreach (KeyValuePair<Faction, float> pair in influence)
        {
            if (!Mathf.Approximately(FactionInfluenceManager.Get(pair.Key), pair.Value))
                FactionInfluenceManager.Set(pair.Key, pair.Value);
        }

        Overlay.Reset();
        Mixer.Reset();
    }

    private void RestoreWindows()
    {
        foreach (KeyValuePair<Window, float> pair in intactWindows)
        {
            if (pair.Key?.Base == null || !pair.Key.IsBroken)
                continue;

            pair.Key.Base.Health = pair.Value;
            pair.Key.Base.IsBroken = false;
        }
    }

    public void Dispose()
    {
        Reset();
        RagdollManager.OnRagdollSpawned -= OnRagdollSpawned;
        Overlay.Dispose();
    }

    private static Color ParseColor(string html, Color fallback)
        => ColorUtility.TryParseHtmlString(html ?? "", out Color color) ? color : fallback;
}
