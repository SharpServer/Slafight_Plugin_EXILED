using System;
using System.Collections.Generic;
using AdminToys;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Pickups;
using Exiled.API.Features.Toys;
using Exiled.Events.EventArgs.Player;
using LabApi.Events.Arguments.PlayerEvents;
using MapGeneration;
using MEC;
using Mirror;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using ProjectMER.Events.Arguments;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable;
using ProjectMER.Features.Serializable.Schematics;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ExiledPlayer = Exiled.API.Features.Player;
using ExiledRoom = Exiled.API.Features.Room;
using InteractableToy = LabApi.Features.Wrappers.InteractableToy;
using MerSchematic = ProjectMER.Events.Handlers.Schematic;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;

/// <summary>
/// HCZ テストルーム（<c>HczTestRoom</c>）と SCP-035 収容室（<c>Scp035Chamber</c>）を繋ぐ
/// <c>Rift</c> リフト機構の昇降・乗員転送・音声・安全制御を担当します。
/// </summary>
public sealed class RiftLiftController : EventHandlerBase
{
    private const string RiftSchematicName = "Rift";
    private const string TerminalControlSchematicName = "TerminalControl";

    private const string LiftBottomAnchorName = "Lift_Bottom";
    private const string LiftTopAnchorName = "Lift_Top";
    private const string LiftCallButtonAnchorName = "Lift_CallButton";

    // master の TerminalRift と同じ音（旧 ServerContents 直下の Moving.ogg = Objects/Doors/moving.ogg）。
    private const string MovingAudioFile = AudioPaths.Objects.DoorMoving;
    private const string BeepAudioFile = AudioPaths.System.Beep;
    private const string HczMovingSpeakerName = "RiftLiftHczMoving";
    private const string HczBeepSpeakerName = "RiftLiftHczBeep";
    private const string ChamberMovingSpeakerName = "RiftLift035Moving";
    private const string ChamberBeepSpeakerName = "RiftLift035Beep";
    private const float AudioMaxDistance = 35f;

    // master TerminalRift の昇降仕様（28.5m / 12.5s = 2.28 m/s）を踏襲する。
    private const float HczFullDescentDistance = 28.5f;
    private const float HczFullDescentDuration = 12.5f;
    private const float LiftSpeed = HczFullDescentDistance / HczFullDescentDuration;
    private const float HczTransferDepth = 12.0f;
    private const float HczBottomWaitSeconds = 7.5f;
    private const float ChamberDepartureDelaySeconds = 1.2f;
    private const float BeepDelaySeconds = 0.2f;
    private const float ForceResetTimeoutSeconds = 50f;

    private const float InteractDuration = 0.05f;
    private const float TerminalControlInteractRadiusScale = 0.55f;
    private const float CallButtonInteractRadiusScale = 0.65f;

    // WaypointChunkStreamer（priority = 1）やバニラ部屋より優先して乗員をリフトへ追従させる。
    private const float WaypointPriority = 10f;
    private const byte SmoothMovementSmoothing = 60;

    // HczTestRoom のシャフト領域（縦 15x15 グリッド内かつ床下 -55m まで）。
    private const float HczShaftHalfExtentXZ = 8.0f;
    private const float HczShaftMinLocalY = -55.0f;
    private const float HczShaftMaxLocalY = 15.0f;

    // Rift の甲板は実測 4.405 x 1.982 m（上面 +0.089）。master の 4.5 x 3.5 x 3.5 では前後に 0.75 m はみ出し、
    // 台の脇の床に立っているだけのプレイヤーまで Waypoint の子になってシャフトへ運ばれてしまう。
    // 甲板より少し内側に絞り、高さは甲板上面から頭上までを覆う。
    private static readonly Vector3 WaypointLocalOffset = Vector3.up * 1.5f;
    private static readonly Vector3 WaypointBoundsSize = new(4.3f, 2.8f, 1.9f);
    private static readonly Vector3 TerminalControlInteractOffset = new(0f, 0.55f, 0.18f);

    private readonly Dictionary<EntityId, TerminalControlBinding> hczControls = new();
    private readonly Dictionary<uint, ToyBinding> toyBindings = new();
    private readonly HashSet<EntityId> managed035RiftIds = new();
    private readonly List<CoroutineHandle> activeCoroutines = new();

    private HczLiftEnd? hczEnd;
    private ChamberLiftEnd? chamberEnd;
    private CoroutineHandle timeoutCoroutine;
    private bool isMoving;
    private bool spawningManagedRift;
    private int tripGeneration;

    public override void RegisterEvents()
    {
        MerSchematic.SchematicSpawned += OnSchematicSpawned;
        MerSchematic.SchematicDestroyed += OnSchematicDestroyed;
        Scp035ChamberController.ChamberBound += OnChamberBound;
        Scp035ChamberController.ChamberUnbound += OnChamberUnbound;
        ServerHandlers.RestartingRound += OnRestartingRound;
        PlayerHandlers.ReceivingEffect += OnReceivingEffect;
        PlayerHandlers.ChangingRole += OnChangingRole;
        PlayerHandlers.Dying += OnDying;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        MerSchematic.SchematicSpawned -= OnSchematicSpawned;
        MerSchematic.SchematicDestroyed -= OnSchematicDestroyed;
        Scp035ChamberController.ChamberBound -= OnChamberBound;
        Scp035ChamberController.ChamberUnbound -= OnChamberUnbound;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        PlayerHandlers.ReceivingEffect -= OnReceivingEffect;
        PlayerHandlers.ChangingRole -= OnChangingRole;
        PlayerHandlers.Dying -= OnDying;

        base.UnregisterEvents();
    }

    protected override void OnEnabled()
    {
        ScanLoadedSchematics();

        // Scp035ChamberController が先に有効化されていた場合、既存の収容室インスタンスを取り込む。
        foreach (SchematicObject chamber in Scp035ChamberController.GetActiveChambers())
            BindChamberEnd(chamber);

        base.OnEnabled();
    }

    protected override void OnDisposed()
    {
        CleanupAll();
        base.OnDisposed();
    }

    public override void OnPlayerSearchedToy(PlayerSearchedToyEventArgs ev)
    {
        if (ev.Interactable?.Base == null || ev.Player?.ReferenceHub is not { } hub)
            return;

        if (!toyBindings.TryGetValue(ev.Interactable.Base.netId, out ToyBinding binding))
            return;

        ExiledPlayer? player = ExiledPlayer.Get(hub);
        if (player == null || !player.IsSafePlayer() || !player.IsAlive)
            return;

        switch (binding.Kind)
        {
            case InteractableKind.HczTerminalControl:
                TryStartFromHcz(player);
                break;
            case InteractableKind.ChamberCallButton:
                TryStartFromChamber(player);
                break;
        }
    }

    private void OnSchematicSpawned(SchematicSpawnedEventArgs ev)
    {
        if (ev.Schematic == null)
            return;

        if (string.Equals(ev.Name, RiftSchematicName, StringComparison.OrdinalIgnoreCase))
        {
            // 035 収容室側へ自前で生成した Rift は HCZ 側として誤検出させない。
            if (spawningManagedRift || managed035RiftIds.Contains(ev.Schematic.GetEntityId()))
                return;

            if (IsInHczTestRoom(ev.Schematic))
                BindHczRift(ev.Schematic);

            return;
        }

        if (string.Equals(ev.Name, TerminalControlSchematicName, StringComparison.OrdinalIgnoreCase))
        {
            if (IsInHczTestRoom(ev.Schematic))
                BindHczControl(ev.Schematic);
        }
    }

    private void OnSchematicDestroyed(SchematicDestroyedEventArgs ev)
    {
        if (ev.Schematic == null)
            return;

        EntityId id = ev.Schematic.GetEntityId();

        if (hczEnd != null && hczEnd.SchematicInstanceId == id)
        {
            UnbindHczRift();
            return;
        }

        if (hczControls.ContainsKey(id))
        {
            UnbindHczControl(id);
            return;
        }

        if (chamberEnd != null && chamberEnd.SpawnedRiftInstanceId == id)
        {
            // 035 側の可動 Rift が外部から破棄された場合は 035 端ごと安全に解除する。
            UnbindChamberEnd(chamberEnd.ChamberInstanceId);
        }
    }

    private void OnChamberBound(SchematicObject chamberSchematic)
    {
        if (chamberSchematic == null)
            return;

        BindChamberEnd(chamberSchematic);
    }

    private void OnChamberUnbound(EntityId chamberSchematicEntityId)
    {
        UnbindChamberEnd(chamberSchematicEntityId);
    }

    private void OnRestartingRound()
    {
        CleanupAll();
    }

    private void OnReceivingEffect(ReceivingEffectEventArgs ev)
    {
        if (ev.Player == null || !ev.Player.IsSafePlayer())
            return;

        if (ev.Effect is not PitDeath)
            return;

        if (IsInProtectedLiftArea(ev.Player))
            ev.IsAllowed = false;
    }

    private void OnChangingRole(ChangingRoleEventArgs ev)
    {
        if (ev.Player == null || !ev.IsAllowed || !ev.Player.IsSafePlayer())
            return;

        if (!ev.Player.HasInitializedRole())
            return;

        try
        {
            if (!IsInProtectedLiftArea(ev.Player))
                return;

            ev.Player.DisableEffect<PitDeath>();
            if (IsLivingRole(ev.NewRole))
                ev.Player.EnableEffect(EffectType.SpawnProtected, 3.5f);
        }
        catch
        {
            // 役職遷移直後の状態差による例外は無視する。
        }
    }

    private void OnDying(DyingEventArgs ev)
    {
        if (ev.Player == null || !ev.Player.IsSafePlayer())
            return;

        if (!ev.Player.IsEffectActive<PitDeath>())
            return;

        if (!IsInProtectedLiftArea(ev.Player))
            return;

        ev.IsAllowed = false;
        ev.Player.DisableEffect<PitDeath>();
    }

    private void ScanLoadedSchematics()
    {
        foreach (MapSchematic map in MapUtils.LoadedMaps.Values)
        {
            if (map?.SpawnedObjects == null)
                continue;

            foreach (MapEditorObject obj in map.SpawnedObjects)
            {
                if (obj == null || !obj.TryGetComponent(out SchematicObject schematic))
                    continue;

                if (string.Equals(schematic.Name, RiftSchematicName, StringComparison.OrdinalIgnoreCase))
                {
                    if (!managed035RiftIds.Contains(schematic.GetEntityId()) && IsInHczTestRoom(schematic))
                        BindHczRift(schematic);
                }
                else if (string.Equals(schematic.Name, TerminalControlSchematicName, StringComparison.OrdinalIgnoreCase))
                {
                    if (IsInHczTestRoom(schematic))
                        BindHczControl(schematic);
                }
            }
        }
    }

    private void BindHczRift(SchematicObject schematic)
    {
        if (schematic == null || !NetworkServer.active)
            return;

        EntityId id = schematic.GetEntityId();
        if (hczEnd != null)
        {
            if (hczEnd.SchematicInstanceId == id && hczEnd.IsValid)
                return;

            UnbindHczRift();
        }

        MovablePlatform? platform = MovablePlatform.CreateForExisting(schematic);
        if (platform == null)
            return;

        hczEnd = new HczLiftEnd(id, platform, schematic.Position, schematic.Rotation);
    }

    private void UnbindHczRift()
    {
        if (isMoving)
            ForceReset("HCZ 側 Rift が破棄されました");

        hczEnd?.Dispose();
        hczEnd = null;
    }

    private void BindHczControl(SchematicObject schematic)
    {
        if (schematic == null || !NetworkServer.active)
            return;

        EntityId id = schematic.GetEntityId();
        if (hczControls.ContainsKey(id))
            UnbindHczControl(id);

        Vector3 worldPos = schematic.transform.TransformPoint(TerminalControlInteractOffset);
        InteractableToy toy = CreateInteractable(
            worldPos,
            schematic.transform.rotation,
            TerminalControlInteractRadiusScale,
            "リフト操作端末");

        uint netId = toy.Base.netId;
        hczControls[id] = new TerminalControlBinding(id, netId, toy);
        toyBindings[netId] = new ToyBinding(InteractableKind.HczTerminalControl);
    }

    private void UnbindHczControl(EntityId schematicEntityId)
    {
        if (!hczControls.TryGetValue(schematicEntityId, out TerminalControlBinding binding))
            return;

        hczControls.Remove(schematicEntityId);
        toyBindings.Remove(binding.ToyNetId);
        DestroyToySafe(binding.Toy);
    }

    private void BindChamberEnd(SchematicObject chamberSchematic)
    {
        if (chamberSchematic == null || !NetworkServer.active)
            return;

        EntityId chamberId = chamberSchematic.GetEntityId();
        if (chamberEnd != null)
        {
            if (chamberEnd.ChamberInstanceId == chamberId && chamberEnd.IsValid)
                return;

            if (chamberEnd.IsValid)
            {
                Log.Warn("[Slafight] [RiftLiftController] 別の Scp035Chamber が既に接続されているため追加の接続をスキップします。");
                return;
            }

            UnbindChamberEnd(chamberEnd.ChamberInstanceId);
        }

        SchematicBlock? bottomAnchor = chamberSchematic.FindBlock(LiftBottomAnchorName, allowPartial: false);
        SchematicBlock? topAnchor = chamberSchematic.FindBlock(LiftTopAnchorName, allowPartial: false);
        SchematicBlock? callButtonAnchor = chamberSchematic.FindBlock(LiftCallButtonAnchorName, allowPartial: false);

        if (bottomAnchor == null || topAnchor == null)
        {
            Log.Warn(
                $"[Slafight] [RiftLiftController] Scp035Chamber に必須アンカー " +
                $"('{LiftBottomAnchorName}' または '{LiftTopAnchorName}') が見つからないため、035 側リフトを無効化します。");
            return;
        }

        Vector3 bottomPos = bottomAnchor.transform.position;
        Quaternion bottomRot = bottomAnchor.transform.rotation;
        Vector3 topPos = topAnchor.transform.position;

        SchematicObject? spawnedRift = SpawnManagedRift(bottomPos, bottomRot);
        if (spawnedRift == null)
        {
            Log.Warn($"[Slafight] [RiftLiftController] 035 収容室用の '{RiftSchematicName}' スキマティック生成に失敗しました。");
            return;
        }

        EntityId riftId = spawnedRift.GetEntityId();
        managed035RiftIds.Add(riftId);

        MovablePlatform? platform = MovablePlatform.CreateForExisting(spawnedRift);
        if (platform == null)
        {
            managed035RiftIds.Remove(riftId);
            DestroySchematicSafe(spawnedRift);
            return;
        }

        InteractableToy? callToy = null;
        uint callToyNetId = 0;
        if (callButtonAnchor != null)
        {
            callToy = CreateInteractable(
                callButtonAnchor.transform.position,
                callButtonAnchor.transform.rotation,
                CallButtonInteractRadiusScale,
                "リフト呼び出しボタン");
            callToyNetId = callToy.Base.netId;
            toyBindings[callToyNetId] = new ToyBinding(InteractableKind.ChamberCallButton);
        }
        else
        {
            Log.Warn($"[Slafight] [RiftLiftController] Scp035Chamber にアンカー '{LiftCallButtonAnchorName}' が見つかりませんでした。");
        }

        chamberEnd = new ChamberLiftEnd(
            chamberId,
            riftId,
            platform,
            bottomPos,
            topPos,
            bottomRot,
            callToyNetId,
            callToy);
    }

    private void UnbindChamberEnd(EntityId chamberSchematicEntityId)
    {
        if (chamberEnd == null || chamberEnd.ChamberInstanceId != chamberSchematicEntityId)
            return;

        if (isMoving)
            ForceReset("Scp035Chamber が破棄されました");

        ChamberLiftEnd old = chamberEnd;
        chamberEnd = null;

        if (old.CallToyNetId != 0)
            toyBindings.Remove(old.CallToyNetId);

        DestroyToySafe(old.CallToy);
        managed035RiftIds.Remove(old.SpawnedRiftInstanceId);
        old.Dispose();
    }

    private void CleanupAll()
    {
        tripGeneration++;
        isMoving = false;
        KillAllTripCoroutines();
        StopAllSpeakers();

        foreach (TerminalControlBinding control in new List<TerminalControlBinding>(hczControls.Values))
            DestroyToySafe(control.Toy);
        hczControls.Clear();

        if (chamberEnd != null)
        {
            ChamberLiftEnd oldChamber = chamberEnd;
            chamberEnd = null;
            DestroyToySafe(oldChamber.CallToy);
            managed035RiftIds.Remove(oldChamber.SpawnedRiftInstanceId);
            oldChamber.Dispose();
        }

        if (hczEnd != null)
        {
            HczLiftEnd oldHcz = hczEnd;
            hczEnd = null;
            oldHcz.Dispose();
        }

        toyBindings.Clear();
        managed035RiftIds.Clear();
    }

    private void TryStartFromHcz(ExiledPlayer caller)
    {
        if (Round.IsLobby || Round.IsEnded)
            return;

        if (isMoving)
        {
            caller.ShowHint("<color=orange>リフトは現在稼働中です。完了までお待ちください。</color>", 3f);
            return;
        }

        if (hczEnd == null || !hczEnd.IsValid)
        {
            caller.ShowHint("<color=orange>リフト本体が検出できないため稼働できません。</color>", 3f);
            return;
        }

        bool hasChamber = chamberEnd != null && chamberEnd.IsValid;
        BeginTrip(hasChamber ? RunDownTripWithChamber : RunHczStandaloneTrip);
    }

    private void TryStartFromChamber(ExiledPlayer caller)
    {
        if (Round.IsLobby || Round.IsEnded)
            return;

        if (isMoving)
        {
            caller.ShowHint("<color=orange>リフトは現在稼働中です。完了までお待ちください。</color>", 3f);
            return;
        }

        if (chamberEnd == null || !chamberEnd.IsValid)
        {
            caller.ShowHint("<color=orange>リフト本体が利用できないため稼働できません。</color>", 3f);
            return;
        }

        if (hczEnd == null || !hczEnd.IsValid)
        {
            caller.ShowHint("<color=orange>接続先のリフト（HCZ テストルーム）が存在しないため稼働できません。</color>", 3.5f);
            return;
        }

        BeginTrip(RunUpTripToHcz);
    }

    private void BeginTrip(Func<int, IEnumerator<float>> tripFactory)
    {
        KillAllTripCoroutines();
        StopAllSpeakers();

        isMoving = true;
        int gen = ++tripGeneration;

        timeoutCoroutine = Timing.CallDelayed(ForceResetTimeoutSeconds, () =>
        {
            if (gen == tripGeneration && isMoving)
                ForceReset("タイムアウト (50秒)");
        });

        TrackCoroutine(Timing.RunCoroutine(tripFactory(gen)));
    }

    private void FinishTrip(int gen)
    {
        if (gen != tripGeneration)
            return;

        KillAllTripCoroutines();
        isMoving = false;
    }

    private void ForceReset(string reason)
    {
        Log.Warn($"[Slafight] [RiftLiftController] リフトを強制リセットします ({reason})。");

        tripGeneration++;
        isMoving = false;
        KillAllTripCoroutines();
        StopAllSpeakers();

        if (hczEnd != null && hczEnd.IsValid)
            hczEnd.Platform.SnapWithoutCarrying(hczEnd.HomePosition);

        if (chamberEnd != null && chamberEnd.IsValid)
            chamberEnd.Platform.SnapWithoutCarrying(chamberEnd.LiftBottomPosition);
    }

    /// <summary>
    /// 下りトリップ: HCZ テストルーム → SCP-035 収容室（12m 地点で乗員を転送し、HCZ 側はそのまま底まで行って空で戻る）。
    /// </summary>
    private IEnumerator<float> RunDownTripWithChamber(int gen)
    {
        HczLiftEnd? hcz = hczEnd;
        ChamberLiftEnd? chamber = chamberEnd;
        if (hcz == null || !hcz.IsValid || chamber == null || !chamber.IsValid)
        {
            ForceReset("下り開始時にリフトが無効");
            yield break;
        }

        // 035 側の Rift を事前に Lift_Top へ無音スナップ配置しておく（底にいるプレイヤーを巻き込まない）。
        chamber.Platform.SnapWithoutCarrying(chamber.LiftTopPosition);

        Vector3 hczTop = hcz.HomePosition;
        Vector3 hczTransferPos = hczTop + Vector3.down * HczTransferDepth;
        Vector3 hczBottom = hczTop + Vector3.down * HczFullDescentDistance;

        float transferDuration = HczTransferDepth / LiftSpeed;
        float remainingDescentDuration = Mathf.Max(0.1f, HczFullDescentDuration - transferDuration);
        float chamberDescentDuration = ComputeTravelDuration(chamber.LiftTopPosition, chamber.LiftBottomPosition);

        PlayMovingAudio(hcz.Platform, HczMovingSpeakerName);

        // 第 1 区間: HCZ 側が 12m 降下して暗所（転送地点）へ到達する。
        yield return Timing.WaitUntilDone(
            TrackCoroutine(Timing.RunCoroutine(MovePlatform(gen, hcz.Platform, hczTop, hczTransferPos, transferDuration))));

        if (!IsTripActive(gen) || !hcz.IsValid || !chamber.IsValid)
            yield break;

        // 乗員（プレイヤーおよびドロップアイテム）を 035 側 Rift（Lift_Top）へ相対位置維持で転送する。
        TeleportRiders(hcz.Platform, chamber.Platform);

        // 035 側 Rift の降下を並列で開始する。
        CoroutineHandle chamberDescent = TrackCoroutine(Timing.RunCoroutine(
            RunPlatformMoveWithArrivalBeep(
                gen,
                chamber.Platform,
                chamber.LiftTopPosition,
                chamber.LiftBottomPosition,
                chamberDescentDuration,
                ChamberMovingSpeakerName,
                ChamberBeepSpeakerName)));

        // 第 2 区間: HCZ 側 Rift はそのまま 28.5m 地点まで空で降下を続ける。
        yield return Timing.WaitUntilDone(
            TrackCoroutine(Timing.RunCoroutine(MovePlatform(gen, hcz.Platform, hczTransferPos, hczBottom, remainingDescentDuration))));

        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        StopSpeaker(HczMovingSpeakerName);
        yield return Timing.WaitForSeconds(BeepDelaySeconds);
        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        PlayBeepAudio(hcz.Platform, HczBeepSpeakerName);

        yield return Timing.WaitForSeconds(HczBottomWaitSeconds);
        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        // HCZ 側 Rift が空で上昇して元の床位置へ戻る。
        PlayMovingAudio(hcz.Platform, HczMovingSpeakerName);
        yield return Timing.WaitUntilDone(
            TrackCoroutine(Timing.RunCoroutine(MovePlatform(gen, hcz.Platform, hczBottom, hczTop, HczFullDescentDuration))));

        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        StopSpeaker(HczMovingSpeakerName);
        yield return Timing.WaitForSeconds(BeepDelaySeconds);
        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        PlayBeepAudio(hcz.Platform, HczBeepSpeakerName);

        while (chamberDescent.IsRunning && IsTripActive(gen))
            yield return Timing.WaitForOneFrame;

        FinishTrip(gen);
    }

    /// <summary>
    /// 上りトリップ: SCP-035 収容室 → HCZ テストルーム（035 側が上昇する間に HCZ 側を -12m へ降ろし、頂点で転送してそれぞれ戻る）。
    /// </summary>
    private IEnumerator<float> RunUpTripToHcz(int gen)
    {
        HczLiftEnd? hcz = hczEnd;
        ChamberLiftEnd? chamber = chamberEnd;
        if (hcz == null || !hcz.IsValid || chamber == null || !chamber.IsValid)
        {
            ForceReset("上り開始時にリフトが無効");
            yield break;
        }

        Vector3 hczTop = hcz.HomePosition;
        Vector3 hczTransferPos = hczTop + Vector3.down * HczTransferDepth;
        float hczSegmentDuration = HczTransferDepth / LiftSpeed;
        float chamberSegmentDuration = ComputeTravelDuration(chamber.LiftBottomPosition, chamber.LiftTopPosition);

        // 発車予告ビープ＋短い待機（乗り場の床から押した人でも余裕で甲板に乗れるようにする）。
        PlayBeepAudio(chamber.Platform, ChamberBeepSpeakerName);
        yield return Timing.WaitForSeconds(ChamberDepartureDelaySeconds);
        if (!IsTripActive(gen) || !hcz.IsValid || !chamber.IsValid)
            yield break;

        // フェーズ A: 035 側 Rift が Lift_Top へ上昇し、同時に HCZ 側 Rift が空のまま -12m へ降下する。
        PlayMovingAudio(chamber.Platform, ChamberMovingSpeakerName);
        PlayMovingAudio(hcz.Platform, HczMovingSpeakerName);

        CoroutineHandle chamberAscent = TrackCoroutine(Timing.RunCoroutine(
            MovePlatform(gen, chamber.Platform, chamber.LiftBottomPosition, chamber.LiftTopPosition, chamberSegmentDuration)));
        CoroutineHandle hczPreDescent = TrackCoroutine(Timing.RunCoroutine(
            MovePlatform(gen, hcz.Platform, hczTop, hczTransferPos, hczSegmentDuration)));

        while ((chamberAscent.IsRunning || hczPreDescent.IsRunning) && IsTripActive(gen))
        {
            if (!hcz.IsValid || !chamber.IsValid)
            {
                ForceReset("上り合流中にリフトが破棄されました");
                yield break;
            }

            yield return Timing.WaitForOneFrame;
        }

        if (!IsTripActive(gen) || !hcz.IsValid || !chamber.IsValid)
            yield break;

        // 合流地点で乗員（プレイヤーおよびドロップアイテム）を 035 側 Rift → HCZ 側 Rift へ転送する。
        TeleportRiders(chamber.Platform, hcz.Platform);

        // フェーズ B: HCZ 側 Rift が床まで上昇し、035 側 Rift は空で Lift_Bottom へ戻る。
        CoroutineHandle hczAscent = TrackCoroutine(Timing.RunCoroutine(
            RunPlatformMoveWithArrivalBeep(
                gen,
                hcz.Platform,
                hczTransferPos,
                hczTop,
                hczSegmentDuration,
                HczMovingSpeakerName,
                HczBeepSpeakerName)));

        CoroutineHandle chamberReturn = TrackCoroutine(Timing.RunCoroutine(
            RunPlatformMoveWithArrivalBeep(
                gen,
                chamber.Platform,
                chamber.LiftTopPosition,
                chamber.LiftBottomPosition,
                chamberSegmentDuration,
                ChamberMovingSpeakerName,
                ChamberBeepSpeakerName)));

        while ((hczAscent.IsRunning || chamberReturn.IsRunning) && IsTripActive(gen))
            yield return Timing.WaitForOneFrame;

        FinishTrip(gen);
    }

    /// <summary>
    /// 035 収容室が存在しない場合のフォールバック（master TerminalRift と同じ単純な往復挙動）。
    /// </summary>
    private IEnumerator<float> RunHczStandaloneTrip(int gen)
    {
        HczLiftEnd? hcz = hczEnd;
        if (hcz == null || !hcz.IsValid)
        {
            ForceReset("単独稼働開始時に HCZ Rift が無効");
            yield break;
        }

        Vector3 hczTop = hcz.HomePosition;
        Vector3 hczBottom = hczTop + Vector3.down * HczFullDescentDistance;

        PlayMovingAudio(hcz.Platform, HczMovingSpeakerName);
        yield return Timing.WaitUntilDone(
            TrackCoroutine(Timing.RunCoroutine(MovePlatform(gen, hcz.Platform, hczTop, hczBottom, HczFullDescentDuration))));

        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        StopSpeaker(HczMovingSpeakerName);
        yield return Timing.WaitForSeconds(BeepDelaySeconds);
        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        PlayBeepAudio(hcz.Platform, HczBeepSpeakerName);

        yield return Timing.WaitForSeconds(HczBottomWaitSeconds);
        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        PlayMovingAudio(hcz.Platform, HczMovingSpeakerName);
        yield return Timing.WaitUntilDone(
            TrackCoroutine(Timing.RunCoroutine(MovePlatform(gen, hcz.Platform, hczBottom, hczTop, HczFullDescentDuration))));

        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        StopSpeaker(HczMovingSpeakerName);
        yield return Timing.WaitForSeconds(BeepDelaySeconds);
        if (!IsTripActive(gen) || !hcz.IsValid)
            yield break;

        PlayBeepAudio(hcz.Platform, HczBeepSpeakerName);

        FinishTrip(gen);
    }

    private IEnumerator<float> RunPlatformMoveWithArrivalBeep(
        int gen,
        MovablePlatform platform,
        Vector3 from,
        Vector3 to,
        float duration,
        string movingSpeakerName,
        string beepSpeakerName)
    {
        PlayMovingAudio(platform, movingSpeakerName);
        yield return Timing.WaitUntilDone(
            TrackCoroutine(Timing.RunCoroutine(MovePlatform(gen, platform, from, to, duration))));

        if (!IsTripActive(gen) || !platform.IsValid)
            yield break;

        StopSpeaker(movingSpeakerName);
        yield return Timing.WaitForSeconds(BeepDelaySeconds);
        if (!IsTripActive(gen) || !platform.IsValid)
            yield break;

        PlayBeepAudio(platform, beepSpeakerName);
    }

    private IEnumerator<float> MovePlatform(
        int gen,
        MovablePlatform platform,
        Vector3 from,
        Vector3 to,
        float duration)
    {
        if (!platform.IsValid)
        {
            ForceReset("移動開始時にプラットフォームが無効");
            yield break;
        }

        platform.SetMovementSmoothing(SmoothMovementSmoothing);

        float safeDuration = Mathf.Max(0.05f, duration);
        float elapsed = 0f;

        while (elapsed < safeDuration)
        {
            if (!NetworkServer.active || Round.IsLobby || Round.IsEnded)
            {
                ForceReset("移動中にラウンドが終了しました");
                yield break;
            }

            if (!IsTripActive(gen))
                yield break;

            if (!platform.IsValid)
            {
                ForceReset("移動中にプラットフォームが破棄されました");
                yield break;
            }

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / safeDuration);
            platform.SetPositionAndCarry(Vector3.Lerp(from, to, t));

            yield return Timing.WaitForOneFrame;
        }

        if (IsTripActive(gen) && platform.IsValid)
            platform.SetPositionAndCarry(to);
    }

    /// <summary>
    /// <paramref name="source"/> の Waypoint 境界内にある生存プレイヤーおよびピックアップを、
    /// プラットフォーム間の Yaw 差分を反映した相対位置のまま <paramref name="destination"/> へ転送します。
    /// </summary>
    private static void TeleportRiders(MovablePlatform source, MovablePlatform destination)
    {
        if (!source.IsValid || !destination.IsValid || source.Waypoint == null)
            return;

        Vector3 sourcePos = source.Schematic.transform.position;
        Vector3 destPos = destination.Schematic.transform.position;
        float yawDelta = Mathf.DeltaAngle(
            source.Schematic.transform.eulerAngles.y,
            destination.Schematic.transform.eulerAngles.y);
        Quaternion yawRotation = Quaternion.Euler(0f, yawDelta, 0f);
        bool rotateYaw = Mathf.Abs(yawDelta) > 0.01f;

        foreach (ExiledPlayer player in new List<ExiledPlayer>(ExiledPlayer.List))
        {
            if (!player.IsSafePlayer() || !player.IsAlive)
                continue;

            // SCP-079 のような非物理ロールは転送しない。
            if (player.Role?.Base is not IFpcRole fpcRole)
                continue;

            if (!IsInsideWaypointBounds(source.Waypoint, player.Position))
                continue;

            Vector3 relativeOffset = player.Position - sourcePos;
            Vector3 targetPos = destPos + (yawRotation * relativeOffset);

            player.Position = targetPos;
            // 両方の台がこのフレームから動く。旧台の乗員一覧から先に抜けておく。
            fpcRole.FpcModule.UpdateRelativePosition();

            if (rotateYaw)
            {
                Vector3 cameraEuler = player.CameraTransform.eulerAngles;
                player.Rotation = Quaternion.Euler(cameraEuler.x, cameraEuler.y + yawDelta, 0f);
            }

            NeutralizeFallVelocity(fpcRole);
        }

        foreach (Pickup pickup in new List<Pickup>(Pickup.List))
        {
            if (pickup?.Base == null || !pickup.IsSpawned)
                continue;

            Vector3 pickupPos = pickup.Position;
            if (!IsInsideWaypointBounds(source.Waypoint, pickupPos))
                continue;

            Vector3 relativeOffset = pickupPos - sourcePos;
            Vector3 targetPos = destPos + (yawRotation * relativeOffset);
            Quaternion targetRot = yawRotation * pickup.Rotation;

            pickup.Position = targetPos;
            pickup.Rotation = targetRot;

            if (pickup.Rigidbody is { } rb)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }

                rb.position = targetPos;
                rb.rotation = targetRot;
                rb.WakeUp();
            }
        }
    }

    private static void NeutralizeFallVelocity(IFpcRole fpcRole)
    {
        FpcMotor motor = fpcRole.FpcModule.Motor;
        Vector3 moveDirection = motor.MoveDirection;
        moveDirection.y = 0f;
        motor.MoveDirection = moveDirection;
        motor.Velocity = Vector3.zero;
        motor.ResetFallDamageCooldown();
    }

    private bool IsInProtectedLiftArea(ExiledPlayer player)
    {
        if (player.CurrentRoom?.Type == RoomType.HczTestRoom)
            return true;

        Vector3 pos = player.Position;

        if (hczEnd != null && hczEnd.IsValid && IsInsideWaypointBounds(hczEnd.Platform.Waypoint, pos))
            return true;

        if (chamberEnd != null && chamberEnd.IsValid && IsInsideWaypointBounds(chamberEnd.Platform.Waypoint, pos))
            return true;

        return IsInsideHczShaftColumn(pos);
    }

    private bool IsInsideHczShaftColumn(Vector3 worldPos)
    {
        ExiledRoom? testRoom = ExiledRoom.Get(RoomType.HczTestRoom);
        if (testRoom != null)
        {
            Vector3 local = testRoom.Transform.InverseTransformPoint(worldPos);
            if (Mathf.Abs(local.x) <= HczShaftHalfExtentXZ &&
                Mathf.Abs(local.z) <= HczShaftHalfExtentXZ &&
                local.y >= HczShaftMinLocalY &&
                local.y <= HczShaftMaxLocalY)
            {
                return true;
            }
        }

        if (hczEnd != null && hczEnd.IsValid)
        {
            Vector3 delta = worldPos - hczEnd.HomePosition;
            if (Mathf.Abs(delta.x) <= HczShaftHalfExtentXZ &&
                Mathf.Abs(delta.z) <= HczShaftHalfExtentXZ &&
                delta.y >= HczShaftMinLocalY &&
                delta.y <= HczShaftMaxLocalY)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInHczTestRoom(SchematicObject schematic)
    {
        if (schematic == null)
            return false;

        if (schematic.TryGetComponent(out MapEditorObject meo))
        {
            if (meo.Room != null && meo.Room.Name == RoomName.HczTestroom)
                return true;

            if (string.Equals(meo.Base?.Room, "HczTestRoom", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        Vector3 pos = schematic.Position;
        ExiledRoom? room = ExiledRoom.Get(pos);
        if (room != null)
            return room.Type == RoomType.HczTestRoom;

        // シャフト下部のオブジェクトは部屋グリッド外に落ちる場合があるため、HczTestRoom 直下の円柱領域も確認する。
        ExiledRoom? testRoom = ExiledRoom.Get(RoomType.HczTestRoom);
        if (testRoom == null)
            return false;

        Vector3 local = testRoom.Transform.InverseTransformPoint(pos);
        return Mathf.Abs(local.x) <= HczShaftHalfExtentXZ &&
               Mathf.Abs(local.z) <= HczShaftHalfExtentXZ &&
               local.y >= HczShaftMinLocalY &&
               local.y <= HczShaftMaxLocalY;
    }

    private static bool IsInsideWaypointBounds(Waypoint? waypoint, Vector3 worldPos)
    {
        if (waypoint?.Base == null)
            return false;

        Transform wpTransform = waypoint.Base.transform;
        Vector3 local = Quaternion.Inverse(wpTransform.rotation) * (worldPos - wpTransform.position);
        Vector3 half = waypoint.BoundsSize * 0.5f;
        return Mathf.Abs(local.x) <= half.x &&
               Mathf.Abs(local.y) <= half.y &&
               Mathf.Abs(local.z) <= half.z;
    }

    private static bool IsLivingRole(RoleTypeId role) =>
        role is not (RoleTypeId.None or RoleTypeId.Spectator or RoleTypeId.Overwatch or RoleTypeId.Filmmaker);

    private static float ComputeTravelDuration(Vector3 from, Vector3 to) =>
        Mathf.Max(0.1f, Vector3.Distance(from, to) / LiftSpeed);

    private SchematicObject? SpawnManagedRift(Vector3 position, Quaternion rotation)
    {
        var serializable = new SerializableSchematic
        {
            SchematicName = RiftSchematicName,
            Position = position,
            Rotation = rotation.eulerAngles,
            Scale = Vector3.one,
        };
        var options = new SchematicSpawnOptions { OptimizePrimitives = false };

        spawningManagedRift = true;
        try
        {
            return ObjectSpawner.TrySpawnSchematic(serializable, options, out SchematicObject schematic)
                ? schematic
                : null;
        }
        finally
        {
            spawningManagedRift = false;
        }
    }

    private static InteractableToy CreateInteractable(
        Vector3 position,
        Quaternion rotation,
        float radiusScale,
        string displayName)
    {
        InteractableToy toy = InteractableToy.Create(
            position,
            rotation,
            Vector3.one * radiusScale,
            parent: null,
            networkSpawn: false);

        toy.Shape = InvisibleInteractableToy.ColliderShape.Sphere;
        toy.InteractionDuration = InteractDuration;
        InteractableHintMetadata.SetDisplayName(toy.Base, displayName);
        toy.Spawn();
        return toy;
    }

    private static void PlayMovingAudio(MovablePlatform platform, string speakerName)
    {
        if (!platform.IsValid)
            return;

        StopSpeaker(speakerName);
        try
        {
            SpeakerApi.Play(
                MovingAudioFile,
                speakerName,
                platform.Schematic.Position,
                destroyOnEnd: true,
                parent: platform.Schematic.transform,
                isSpatial: false,
                maxDistance: AudioMaxDistance,
                minDistance: 0f);
        }
        catch
        {
            // 音声再生失敗でリフト昇降を止めない。
        }
    }

    private static void PlayBeepAudio(MovablePlatform platform, string speakerName)
    {
        if (!platform.IsValid)
            return;

        StopSpeaker(speakerName);
        try
        {
            SpeakerApi.Play(
                BeepAudioFile,
                speakerName,
                platform.Schematic.Position,
                destroyOnEnd: true,
                parent: platform.Schematic.transform,
                isSpatial: false,
                maxDistance: AudioMaxDistance,
                minDistance: 0f);
        }
        catch
        {
            // 音声再生失敗でリフト昇降を止めない。
        }
    }

    private static void StopSpeaker(string speakerName)
    {
        try
        {
            SpeakerApi.TryDestroy(speakerName);
        }
        catch
        {
            // スピーカー破棄時の競合は無視する。
        }
    }

    private static void StopAllSpeakers()
    {
        StopSpeaker(HczMovingSpeakerName);
        StopSpeaker(HczBeepSpeakerName);
        StopSpeaker(ChamberMovingSpeakerName);
        StopSpeaker(ChamberBeepSpeakerName);
    }

    private bool IsTripActive(int gen) => isMoving && gen == tripGeneration;

    private CoroutineHandle TrackCoroutine(CoroutineHandle handle)
    {
        activeCoroutines.Add(handle);
        return handle;
    }

    private void KillAllTripCoroutines()
    {
        if (timeoutCoroutine.IsRunning)
            Timing.KillCoroutines(timeoutCoroutine);
        timeoutCoroutine = default;

        foreach (CoroutineHandle handle in activeCoroutines)
        {
            if (handle.IsRunning)
                Timing.KillCoroutines(handle);
        }

        activeCoroutines.Clear();
    }

    private static void DestroyToySafe(InteractableToy? toy)
    {
        if (toy == null || toy.IsDestroyed)
            return;

        try
        {
            toy.Destroy();
        }
        catch
        {
            // 既に破棄済みの場合は無視する。
        }
    }

    private static void DestroySchematicSafe(SchematicObject? schematic)
    {
        if (schematic == null)
            return;

        try
        {
            schematic.Destroy();
        }
        catch
        {
            // 既に破棄済みの場合は無視する。
        }
    }

    private enum InteractableKind
    {
        HczTerminalControl,
        ChamberCallButton,
    }

    private readonly struct ToyBinding
    {
        public ToyBinding(InteractableKind kind) => Kind = kind;

        public InteractableKind Kind { get; }
    }

    private sealed class TerminalControlBinding
    {
        public TerminalControlBinding(EntityId schematicEntityId, uint toyNetId, InteractableToy toy)
        {
            SchematicInstanceId = schematicEntityId;
            ToyNetId = toyNetId;
            Toy = toy;
        }

        public EntityId SchematicInstanceId { get; }
        public uint ToyNetId { get; }
        public InteractableToy Toy { get; }
    }

    private sealed class HczLiftEnd
    {
        public HczLiftEnd(EntityId schematicEntityId, MovablePlatform platform, Vector3 homePosition, Quaternion homeRotation)
        {
            SchematicInstanceId = schematicEntityId;
            Platform = platform;
            HomePosition = homePosition;
            HomeRotation = homeRotation;
        }

        public EntityId SchematicInstanceId { get; }
        public MovablePlatform Platform { get; }
        public Vector3 HomePosition { get; }
        public Quaternion HomeRotation { get; }
        public bool IsValid => Platform.IsValid;

        public void Dispose() => Platform.Dispose(destroySchematic: false);
    }

    private sealed class ChamberLiftEnd
    {
        public ChamberLiftEnd(
            EntityId chamberEntityId,
            EntityId spawnedRiftEntityId,
            MovablePlatform platform,
            Vector3 liftBottomPosition,
            Vector3 liftTopPosition,
            Quaternion anchorRotation,
            uint callToyNetId,
            InteractableToy? callToy)
        {
            ChamberInstanceId = chamberEntityId;
            SpawnedRiftInstanceId = spawnedRiftEntityId;
            Platform = platform;
            LiftBottomPosition = liftBottomPosition;
            LiftTopPosition = liftTopPosition;
            AnchorRotation = anchorRotation;
            CallToyNetId = callToyNetId;
            CallToy = callToy;
        }

        public EntityId ChamberInstanceId { get; }
        public EntityId SpawnedRiftInstanceId { get; }
        public MovablePlatform Platform { get; }
        public Vector3 LiftBottomPosition { get; }
        public Vector3 LiftTopPosition { get; }
        public Quaternion AnchorRotation { get; }
        public uint CallToyNetId { get; }
        public InteractableToy? CallToy { get; }
        public bool IsValid => Platform.IsValid;

        public void Dispose() => Platform.Dispose(destroySchematic: true);
    }

    /// <summary>
    /// 昇降対象となる <c>Rift</c> スキマティック本体と追従用 <see cref="Waypoint"/> をまとめて管理します。
    /// </summary>
    private sealed class MovablePlatform
    {
        private readonly AdminToyBase? rootToy;
        private readonly float previousSyncInterval;
        private readonly CoroutineHandle followDeck;

        private MovablePlatform(SchematicObject schematic, AdminToyBase? rootToy, Waypoint waypoint)
        {
            Schematic = schematic;
            this.rootToy = rootToy;
            Waypoint = waypoint;
            if (rootToy != null)
            {
                previousSyncInterval = rootToy.syncInterval;
                rootToy.syncInterval = 0f;
            }
            followDeck = Timing.RunCoroutine(FollowExternalMoves());
        }

        public SchematicObject Schematic { get; }
        public Waypoint? Waypoint { get; private set; }
        public bool IsValid => Schematic != null && Schematic.gameObject != null && Waypoint?.Base != null;

        public static MovablePlatform? CreateForExisting(SchematicObject schematic)
        {
            if (schematic == null || schematic.gameObject == null)
                return null;

            // クライアント最適化されたプリミティブをネイティブ Mirror オブジェクトへ昇格し、親移動に追従させる。
            PrimitiveOptimizationManager.PromoteSchematic(schematic);

            AdminToyBase? rootToy = schematic.GetComponent<AdminToyBase>();
            foreach (AdminToyBase toy in schematic.GetComponentsInChildren<AdminToyBase>(true))
            {
                if (toy == null)
                    continue;

                toy.NetworkIsStatic = false;
                toy.NetworkMovementSmoothing = SmoothMovementSmoothing;
            }

            // 親の補間より先に WaypointToy.LateUpdate が走ると、乗員だけが前フレームに残る。
            // 甲板と同じ送信間隔・補間でワールド座標を同期し、親の更新順に依存させない。
            Transform deck = schematic.transform;
            Waypoint waypoint = Waypoint.Create(
                parent: null,
                position: deck.TransformPoint(WaypointLocalOffset),
                rotation: deck.rotation,
                scale: WaypointBoundsSize,
                priority: WaypointPriority,
                visualizeBounds: false,
                spawn: false);

            waypoint.IsStatic = false;
            waypoint.MovementSmoothing = SmoothMovementSmoothing;
            waypoint.Base.syncInterval = 0f;
            waypoint.Spawn();

            return new MovablePlatform(schematic, rootToy, waypoint);
        }

        public void SetMovementSmoothing(byte smoothing)
        {
            if (rootToy != null)
                rootToy.NetworkMovementSmoothing = smoothing;
            Waypoint!.MovementSmoothing = smoothing;
        }

        // 停止中に MER の編集などで台を動かした場合も、元の場所に乗車判定を残さない。
        private IEnumerator<float> FollowExternalMoves()
        {
            while (IsValid)
            {
                Transform deck = Schematic.transform;
                Transform anchor = Waypoint!.Base.transform;
                if (anchor.position != deck.TransformPoint(WaypointLocalOffset) || anchor.rotation != deck.rotation)
                    SetPositionAndCarry(deck.position);

                yield return Timing.WaitForOneFrame;
            }
        }

        private WaypointToy MoveDeck(Vector3 worldPosition)
        {
            Transform deck = Schematic.transform;
            deck.position = worldPosition;
            WaypointToy waypoint = Waypoint!.Base;
            waypoint.transform.SetPositionAndRotation(deck.TransformPoint(WaypointLocalOffset), deck.rotation);
            rootToy?.UpdatePositionServer();
            waypoint.UpdatePositionServer();
            return waypoint;
        }

        public void SetPositionAndCarry(Vector3 worldPosition)
        {
            if (!IsValid)
                return;

            MoveDeck(worldPosition).UpdateWaypointChildren();
        }

        /// <summary>
        /// 乗員を Waypoint で引きずらずにプラットフォームだけを瞬時に移動させます（事前待機配置やリセット用）。
        /// </summary>
        public void SnapWithoutCarrying(Vector3 worldPosition)
        {
            if (!IsValid)
                return;

            SetMovementSmoothing(0);
            WaypointToy waypoint = MoveDeck(worldPosition);
            // 次の LateUpdate で待機位置までの距離を乗員に加算しない。
            waypoint.transform.GetPositionAndRotation(out waypoint._prevPos, out waypoint._prevRot);
        }

        public void Dispose(bool destroySchematic)
        {
            if (followDeck.IsRunning)
                Timing.KillCoroutines(followDeck);
            if (rootToy != null)
                rootToy.syncInterval = previousSyncInterval;

            if (Waypoint != null)
            {
                try
                {
                    Waypoint.Destroy();
                }
                catch
                {
                    // 既に破棄済みの場合は無視する。
                }

                Waypoint = null;
            }

            if (destroySchematic && Schematic != null)
                DestroySchematicSafe(Schematic);
        }
    }
}
