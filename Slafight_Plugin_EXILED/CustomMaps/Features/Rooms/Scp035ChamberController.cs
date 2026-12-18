using System;
using System.Collections.Generic;
using System.Linq;
using AdminToys;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.API.Features.Toys;
using Interactables.Interobjects.DoorUtils;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using ProjectMER.Events.Arguments;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.SCPs;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using ExiledPlayer = Exiled.API.Features.Player;
using InteractableToy = LabApi.Features.Wrappers.InteractableToy;
using MerSchematic = ProjectMER.Events.Handlers.Schematic;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;

/// <summary>
/// SCP-035 収容室（<c>Scp035Chamber</c>）の仮面スポーン、収容セル封鎖レバー、およびパージ機構を制御します。
/// </summary>
/// <remarks>
/// <c>Anchor_Tentacle_1</c> 〜 <c>Anchor_Tentacle_4</c> は将来の触手ギミック用の予約アンカーであり、現時点では動作を持たせません。
/// </remarks>
public sealed class Scp035ChamberController : EventHandlerBase
{
    private const string SchematicName = "Scp035Chamber";
    private const string PurgeFxAnimatorObjectName = "PurgeFxRoot";
    private const string PurgeAnimStateName = "Purge";
    private const string PurgeIdleStateName = "Idle";
    private const int PurgeDurationSeconds = 10;
    private const float PurgeBaseDamage = 36f;
    private const float PurgeGasMultiplier = 5f;
    private const float PurgeCooldownSeconds = 60f;
    private const float InteractDuration = 0.05f;
    private const float InteractRadiusScale = 0.45f;
    private const float LeverLockedAngleX = -46f;

    // 収容セル封鎖レバー要求権限: 収容レベル 3 + 管理 1 (Checkpoints) の両方。
    private static readonly DoorPermissionsPolicy LeverPermissionsPolicy = new(
        DoorPermissionFlags.ContainmentLevelThree | DoorPermissionFlags.Checkpoints,
        requireAll: true);

    private static readonly LeverPermissionRequester LeverRequester = new();

    // 収容セルのローカル空間境界（Scp035Chamber スキマティック基準）。
    private const float CellMinX = -4f;
    private const float CellMaxX = 4f;
    private const float CellMinZ = 9f;
    private const float CellMaxZ = 17f;
    private const float CellMinY = -1f;
    private const float CellMaxY = 5f;
    private static readonly Vector3 CellCenterLocal = new(0f, 2f, 13f);
    // ラウンド開始時 SCP-035 スポーン位置（台座 z=13 の正面・セル内 z=11.15、観察窓・セル扉側 -Z を向く）。
    // Player.Position は足元ではなく体の中心 (床から約 0.96m)。床 (y=0) は厚さ 0.2m しかなく、低いとすり抜けて落ちる。
    private static readonly Vector3 BreachPlayerSpawnLocal = new(0f, 1f, 11.15f);
    private const float MaskSpawnRoundStartDelay = 0.6f;

    private static readonly Vector3 LeverInteractOffset = new(0f, 0.14f, 0.05f);
    private static readonly Vector3 PurgeInteractOffset = new(0f, 0.06f, 0f);

    private static readonly Dictionary<EntityId, SchematicObject> ActiveChambers = new();

    private readonly Dictionary<EntityId, ChamberInstance> chambers = new();
    private readonly Dictionary<uint, ToyBinding> toyBindings = new();
    private bool maskSpawnedThisRound;
    private bool breachModeThisRound;
    private uint pendingBreachPlayerNetId;
    private Scp035Item? spawnedPedestalMask;
    private CoroutineHandle roundStartMaskDelay;

    /// <summary>
    /// <c>Scp035Chamber</c> スキマティックが検出・バインドされた際に通知されます。
    /// </summary>
    internal static event Action<SchematicObject>? ChamberBound;

    /// <summary>
    /// <c>Scp035Chamber</c> スキマティックが破棄または解除された際に通知されます。
    /// </summary>
    internal static event Action<EntityId>? ChamberUnbound;

    /// <summary>
    /// 現在バインド済みの有効な <c>Scp035Chamber</c> スキマティック一覧を取得します。
    /// </summary>
    internal static IReadOnlyList<SchematicObject> GetActiveChambers() =>
        ActiveChambers.Values.Where(static schematic => schematic != null).ToArray();

    public override void RegisterEvents()
    {
        MerSchematic.SchematicSpawned += OnSchematicSpawned;
        MerSchematic.SchematicDestroyed += OnSchematicDestroyed;
        ServerHandlers.RestartingRound += OnRestartingRound;
        Scp035.SpawnedRole += OnScp035RoleSpawned;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        MerSchematic.SchematicSpawned -= OnSchematicSpawned;
        MerSchematic.SchematicDestroyed -= OnSchematicDestroyed;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        Scp035.SpawnedRole -= OnScp035RoleSpawned;

        base.UnregisterEvents();
    }

    protected override void OnEnabled()
    {
        ScanLoadedSchematics();
        base.OnEnabled();
    }

    protected override void OnDisposed()
    {
        KillRoundStartDelay();
        ClearAllInstances();
        maskSpawnedThisRound = false;
        breachModeThisRound = false;
        pendingBreachPlayerNetId = 0;
        spawnedPedestalMask = null;
        base.OnDisposed();
    }

    public override void OnServerRoundStarted()
    {
        if (TryFindRoundStartScp035Player(out ExiledPlayer? scp035))
        {
            ActivateBreachForPlayer(scp035);
            return;
        }

        // FirstRolesHandler との実行順序差を吸収するため、短い遅延後に再判定してから仮面をスポーンする。
        KillRoundStartDelay();
        roundStartMaskDelay = Timing.CallDelayed(MaskSpawnRoundStartDelay, () =>
        {
            roundStartMaskDelay = default;
            if (!Round.IsStarted || Round.IsEnded)
                return;

            if (breachModeThisRound || TryFindRoundStartScp035Player(out ExiledPlayer? lateScp035))
            {
                if (!breachModeThisRound && TryFindRoundStartScp035Player(out ExiledPlayer? found))
                    ActivateBreachForPlayer(found);
                return;
            }

            foreach (ChamberInstance chamber in chambers.Values)
            {
                if (chamber.IsValid)
                    chamber.EnsureInitialLockedState();
            }

            TrySpawnMaskForRound();
        });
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

        ChamberInstance chamber = binding.Chamber;
        if (!chamber.IsValid)
        {
            UnbindSchematic(chamber.SchematicInstanceId);
            return;
        }

        switch (binding.Kind)
        {
            case InteractableKind.ShutterLever:
                chamber.ToggleManualLockdown(player);
                break;
            case InteractableKind.PurgeButton:
                chamber.TryStartPurge(player);
                break;
        }
    }

    private void OnSchematicSpawned(SchematicSpawnedEventArgs ev)
    {
        if (ev.Schematic == null || !string.Equals(ev.Name, SchematicName, StringComparison.OrdinalIgnoreCase))
            return;

        ChamberInstance bound = BindSchematic(ev.Schematic);

        if (breachModeThisRound || TryFindRoundStartScp035Player(out _))
        {
            ExiledPlayer? breachPlayer = ResolvePendingBreachPlayer();
            if (breachPlayer == null)
                TryFindRoundStartScp035Player(out breachPlayer);

            breachModeThisRound = true;
            bound.EnterBreachState(breachPlayer);
            if (breachPlayer != null)
                pendingBreachPlayerNetId = 0;
            return;
        }

        if (Round.IsStarted && !Round.IsEnded && !roundStartMaskDelay.IsRunning)
            TrySpawnMaskForRound();
    }

    private void OnSchematicDestroyed(SchematicDestroyedEventArgs ev)
    {
        if (ev.Schematic == null)
            return;

        UnbindSchematic(ev.Schematic.GetEntityId());
    }

    private void OnRestartingRound()
    {
        KillRoundStartDelay();
        maskSpawnedThisRound = false;
        breachModeThisRound = false;
        pendingBreachPlayerNetId = 0;
        spawnedPedestalMask = null;
        ClearAllInstances();
    }

    private void OnScp035RoleSpawned(ExiledPlayer player, bool isRoundStartBreach)
    {
        if (!isRoundStartBreach || player == null || !player.IsSafePlayer())
            return;

        ActivateBreachForPlayer(player);
    }

    private void ActivateBreachForPlayer(ExiledPlayer? player)
    {
        breachModeThisRound = true;
        KillRoundStartDelay();
        DestroySpawnedPedestalMask();

        uint netId = player != null && player.IsSafePlayer() ? player.GetNetId() : 0;
        bool teleported = false;

        foreach (ChamberInstance chamber in new List<ChamberInstance>(chambers.Values))
        {
            if (!chamber.IsValid)
                continue;

            chamber.EnterBreachState(!teleported ? player : null);
            if (player != null)
                teleported = true;
        }

        pendingBreachPlayerNetId = teleported ? 0 : netId;
    }

    private ExiledPlayer? ResolvePendingBreachPlayer()
    {
        if (pendingBreachPlayerNetId == 0)
            return null;

        ExiledPlayer? player = ExiledPlayer.Get(pendingBreachPlayerNetId);
        if (player == null || !player.IsSafePlayer() || !player.IsAlive || !CustomRole.Is<Scp035>(player))
            return null;

        return player;
    }

    private void DestroySpawnedPedestalMask()
    {
        if (spawnedPedestalMask == null)
            return;

        try
        {
            if (spawnedPedestalMask.Pickup != null)
                spawnedPedestalMask.Destroy();
        }
        catch
        {
            // 既に取得・破棄済みの場合は無視する。
        }

        spawnedPedestalMask = null;
    }

    private void KillRoundStartDelay()
    {
        if (roundStartMaskDelay.IsRunning)
            Timing.KillCoroutines(roundStartMaskDelay);
        roundStartMaskDelay = default;
    }

    private static bool TryFindRoundStartScp035Player(out ExiledPlayer? scp035)
    {
        foreach (ExiledPlayer player in ExiledPlayer.List)
        {
            if (player.IsSafePlayer() && player.IsAlive && CustomRole.Is<Scp035>(player))
            {
                scp035 = player;
                return true;
            }
        }

        scp035 = null;
        return false;
    }

    private void ScanLoadedSchematics()
    {
        foreach (MapSchematic map in MapUtils.LoadedMaps.Values)
        {
            if (map?.SpawnedObjects == null)
                continue;

            foreach (MapEditorObject obj in map.SpawnedObjects)
            {
                if (obj == null)
                    continue;

                if (obj.TryGetComponent(out SchematicObject schematic) &&
                    string.Equals(schematic.Name, SchematicName, StringComparison.OrdinalIgnoreCase))
                {
                    BindSchematic(schematic);
                }
            }
        }
    }

    private ChamberInstance BindSchematic(SchematicObject schematic)
    {
        EntityId id = schematic.GetEntityId();
        if (chambers.ContainsKey(id))
            UnbindSchematic(id);

        var instance = new ChamberInstance(schematic, id);
        instance.Initialize(RegisterToy, startLocked: !breachModeThisRound);
        chambers[id] = instance;
        ActiveChambers[id] = schematic;
        NotifyChamberBound(schematic);
        return instance;
    }

    private void UnbindSchematic(EntityId schematicEntityId)
    {
        if (!chambers.TryGetValue(schematicEntityId, out ChamberInstance chamber))
            return;

        chambers.Remove(schematicEntityId);
        ActiveChambers.Remove(schematicEntityId);
        chamber.Dispose(UnregisterToy);
        NotifyChamberUnbound(schematicEntityId);
    }

    private void ClearAllInstances()
    {
        foreach (ChamberInstance chamber in new List<ChamberInstance>(chambers.Values))
        {
            EntityId id = chamber.SchematicInstanceId;
            chambers.Remove(id);
            ActiveChambers.Remove(id);
            chamber.Dispose(UnregisterToy);
            NotifyChamberUnbound(id);
        }

        chambers.Clear();
        ActiveChambers.Clear();
        toyBindings.Clear();
    }

    private static void NotifyChamberBound(SchematicObject schematic)
    {
        try
        {
            ChamberBound?.Invoke(schematic);
        }
        catch (Exception ex)
        {
            Log.Error($"[Slafight] [Scp035ChamberController] ChamberBound 通知中に例外が発生しました: {ex}");
        }
    }

    private static void NotifyChamberUnbound(EntityId schematicEntityId)
    {
        try
        {
            ChamberUnbound?.Invoke(schematicEntityId);
        }
        catch (Exception ex)
        {
            Log.Error($"[Slafight] [Scp035ChamberController] ChamberUnbound 通知中に例外が発生しました: {ex}");
        }
    }

    private void RegisterToy(uint netId, ChamberInstance chamber, InteractableKind kind) =>
        toyBindings[netId] = new ToyBinding(chamber, kind);

    private void UnregisterToy(uint netId) =>
        toyBindings.Remove(netId);

    private void TrySpawnMaskForRound()
    {
        if (breachModeThisRound || maskSpawnedThisRound || HasExistingMaskOrRole())
            return;

        foreach (ChamberInstance chamber in chambers.Values)
        {
            if (!chamber.IsValid)
                continue;

            if (!chamber.TryGetMaskAnchorTransform(out Vector3 anchorPosition, out Quaternion anchorRotation))
                continue;

            Scp035Item? mask = Scp035Item.SpawnDetachedMask(
                anchorPosition,
                formerWearer: null,
                blockFormerWearer: false,
                rotation: anchorRotation,
                verticalOffset: 0.05f);
            if (mask != null)
            {
                spawnedPedestalMask = mask;
                maskSpawnedThisRound = true;
                return;
            }
        }
    }

    private static bool HasExistingMaskOrRole()
    {
        foreach (CustomItem tracked in CustomItem.Tracked)
        {
            if (tracked is Scp035Item)
                return true;
        }

        foreach (ExiledPlayer player in ExiledPlayer.List)
        {
            if (player.IsSafePlayer() && CustomRole.Is<Scp035>(player))
                return true;
        }

        return false;
    }

    private enum InteractableKind
    {
        ShutterLever,
        PurgeButton,
    }

    private readonly struct ToyBinding
    {
        public ToyBinding(ChamberInstance chamber, InteractableKind kind)
        {
            Chamber = chamber;
            Kind = kind;
        }

        public ChamberInstance Chamber { get; }
        public InteractableKind Kind { get; }
    }

    private static float PurgeDamage(float roleMaxHealth, int tick)
    {
        float gasDamage = (roleMaxHealth / 10f + 5f * tick) * DecontamGasGrenade.GasDamageScale;
        return PurgeBaseDamage + gasDamage * (PurgeGasMultiplier - 1f);
    }

    private sealed class ChamberInstance
    {
        private readonly SchematicObject schematic;
        private readonly List<(uint NetId, InteractableToy Toy)> toys = new();

        private Waypoint? roomWaypoint;
        private SchematicBlock? maskAnchor;
        private SchematicBlock? doorCellBlock;
        private SchematicBlock? leverBlock;
        private SchematicBlock? purgeButtonBlock;
        private Animator? purgeAnimator;
        private LeverVisual? shutterLeverVisual;
        private CoroutineHandle purgeCoroutine;
        private CoroutineHandle deferredStateCoroutine;
        private bool manualLockdown;
        private bool purgeLockdown;
        private float purgeCooldownUntil;
        private bool promotedWholeSchematic;

        public ChamberInstance(SchematicObject schematic, EntityId entityId)
        {
            this.schematic = schematic;
            SchematicInstanceId = entityId;
        }

        public EntityId SchematicInstanceId { get; }
        public bool IsValid => schematic != null;
        private bool IsEffectivelyLocked => manualLockdown || purgeLockdown;
        private string PurgeSoundId => $"scp035_purge_{SchematicInstanceId}";
        private string LeverSoundId => $"scp035_lever_{SchematicInstanceId}";

        public void Initialize(Action<uint, ChamberInstance, InteractableKind> registerToy, bool startLocked)
        {
            EnsureRoomWaypoint();
            maskAnchor = schematic.FindBlock("Anchor_Mask", allowPartial: false);
            doorCellBlock = schematic.FindBlock("Door_Cell", allowPartial: false);
            purgeAnimator = FindPurgeAnimator();

            // Anchor_Tentacle_1..4 は将来の触手ギミック用の予約アンカーのため処理を持たせない。

            leverBlock = CreateAnchorInteractable(
                "Lever_CellShutter",
                LeverInteractOffset,
                "セル封鎖レバー (収容Lv3 + 管理Lv1)",
                InteractableKind.ShutterLever,
                registerToy);

            if (leverBlock != null)
            {
                PromotePrimitivesUnder(leverBlock.transform);
                shutterLeverVisual = new LeverVisual(leverBlock.transform);
            }

            purgeButtonBlock = CreateAnchorInteractable(
                "Button_Purge",
                PurgeInteractOffset,
                "収容セル パージボタン",
                InteractableKind.PurgeButton,
                registerToy);

            // 通常ラウンド開始時は封鎖レバー ON（Door_Cell ロック済み）で開始する。
            manualLockdown = startLocked;
            shutterLeverVisual?.SetLocked(manualLockdown);
            ApplyCellLock(forceClose: manualLockdown);

            // UsefulDoor / LabApiDoor の初期化が次フレームになる場合へ備えて 1 度だけ再適用する。
            ScheduleDeferredDoorSync(breachOpen: !startLocked);
        }

        public void EnsureInitialLockedState()
        {
            if (!IsValid)
                return;

            manualLockdown = true;
            shutterLeverVisual?.SetLocked(true);
            ApplyCellLock(forceClose: true);
        }

        public void EnterBreachState(ExiledPlayer? scp035Player)
        {
            if (!IsValid)
                return;

            EnsureRoomWaypoint();
            manualLockdown = false;
            shutterLeverVisual?.SetLocked(false);
            ApplyCellLock(forceClose: false);
            OpenCellAndAirlockDoors(instant: true);
            ScheduleDeferredDoorSync(breachOpen: true);

            if (scp035Player != null && scp035Player.IsSafePlayer() && scp035Player.IsAlive)
            {
                Vector3 spawnWorldPos = schematic.transform.TransformPoint(BreachPlayerSpawnLocal);
                Quaternion spawnWorldRot = schematic.transform.rotation * Quaternion.Euler(0f, 180f, 0f);
                uint netId = scp035Player.GetNetId();

                scp035Player.Position = spawnWorldPos;
                scp035Player.Rotation = spawnWorldRot;

                // SpawnSet 直後のロール初期化で位置が上書きされるケースに備え、1 フレーム後にも補正する。
                Timing.CallDelayed(0.15f, () =>
                {
                    if (!IsValid)
                        return;

                    if (ExiledPlayer.Get(netId) is { } p && p.IsSafePlayer() && p.IsAlive && CustomRole.Is<Scp035>(p))
                    {
                        p.Position = spawnWorldPos;
                        p.Rotation = spawnWorldRot;
                    }
                });
            }
        }

        private void ScheduleDeferredDoorSync(bool breachOpen)
        {
            if (deferredStateCoroutine.IsRunning)
                Timing.KillCoroutines(deferredStateCoroutine);

            deferredStateCoroutine = Timing.CallDelayed(0.35f, () =>
            {
                deferredStateCoroutine = default;
                if (!IsValid)
                    return;

                if (breachOpen)
                {
                    manualLockdown = false;
                    shutterLeverVisual?.SetLocked(false);
                    ApplyCellLock(forceClose: false);
                    OpenCellAndAirlockDoors(instant: true);
                }
                else
                {
                    shutterLeverVisual?.SetLocked(manualLockdown);
                    ApplyCellLock(forceClose: manualLockdown);
                }
            });
        }

        private void OpenCellAndAirlockDoors(bool instant)
        {
            UsefulDoor? cellDoor = FindCellDoor();
            if (cellDoor != null)
            {
                cellDoor.IsLocked = false;
                cellDoor.ForceOpen(instant);
            }

            foreach (SchematicDoorObject doorObj in schematic.GetComponentsInChildren<SchematicDoorObject>(true))
            {
                if (doorObj?.DoorGameObject == null)
                    continue;

                if (Door.Get(doorObj.DoorGameObject) is { } exiledDoor)
                    exiledDoor.IsOpen = true;
            }
        }

        public bool TryGetMaskAnchorTransform(out Vector3 position, out Quaternion rotation)
        {
            if (maskAnchor != null)
            {
                position = maskAnchor.transform.position;
                rotation = maskAnchor.transform.rotation;
                return true;
            }

            position = Vector3.zero;
            rotation = Quaternion.identity;
            return false;
        }

        public void ToggleManualLockdown(ExiledPlayer player)
        {
            Vector3 leverPos = leverBlock != null ? leverBlock.transform.position : schematic.transform.position;

            DoorPermissionFlags available = DoorAccessManager.AvailablePermissions(player.ReferenceHub, LeverRequester);
            if (!LeverPermissionsPolicy.CheckPermissions(available))
            {
                PlayAudioSafe(AudioPaths.Objects.DoorKeycardDeny, LeverSoundId, leverPos, 10f);
                player.ShowHint("<color=orange>アクセス拒否：収容レベル 3 および 管理 1 の権限が必要です。</color>", 3.5f);
                return;
            }

            manualLockdown = !manualLockdown;
            shutterLeverVisual?.SetLocked(manualLockdown);
            ApplyCellLock(forceClose: manualLockdown);
            PlayAudioSafe(AudioPaths.Objects.DoorLeverFlip, LeverSoundId, leverPos, 14f);

            if (manualLockdown)
            {
                player.ShowHint("<color=orange>収容セルを封鎖しました（セル扉ロック中）。</color>", 3.5f);
            }
            else if (purgeLockdown)
            {
                player.ShowHint("<color=orange>封鎖レバーを解除しました（パージ終了後にロック解除されます）。</color>", 3.5f);
            }
            else
            {
                player.ShowHint("<color=#70C3FF>収容セルの封鎖を解除しました。</color>", 3.5f);
            }
        }

        public void TryStartPurge(ExiledPlayer player)
        {
            Vector3 buttonPos = purgeButtonBlock != null ? purgeButtonBlock.transform.position : schematic.transform.position;

            if (purgeLockdown)
            {
                PlayAudioSafe(AudioPaths.Objects.DoorKeycardDeny, PurgeSoundId + "_btn", buttonPos, 10f);
                player.ShowHint("<color=orange>収容セルのパージを実行中です。</color>", 3f);
                return;
            }

            float remainingCooldown = purgeCooldownUntil - Time.time;
            if (remainingCooldown > 0f)
            {
                PlayAudioSafe(AudioPaths.Objects.DoorKeycardDeny, PurgeSoundId + "_btn", buttonPos, 10f);
                int seconds = Mathf.CeilToInt(remainingCooldown);
                player.ShowHint($"<color=orange>パージ機構は冷却中です（残り {seconds} 秒）。</color>", 3f);
                return;
            }

            purgeCooldownUntil = Time.time + PurgeCooldownSeconds;
            purgeLockdown = true;
            ApplyCellLock(forceClose: true);
            PlayPurgeAnimation(active: true);

            Vector3 cellCenter = schematic.transform.TransformPoint(CellCenterLocal);
            PlayAudioSafe(AudioPaths.System.Beep, PurgeSoundId + "_btn", buttonPos, 14f);
            PlayAudioSafe(AudioPaths.System.Vent, PurgeSoundId, cellCenter, 22f);

            if (purgeCoroutine.IsRunning)
                Timing.KillCoroutines(purgeCoroutine);

            purgeCoroutine = Timing.RunCoroutine(RunPurge());
            player.ShowHint($"<color=#70FF70>収容セルの除染パージを開始しました（{PurgeDurationSeconds:0}秒間封鎖）。</color>", 4f);
        }

        public void EnsureRoomWaypoint()
        {
            if (roomWaypoint != null || !IsValid)
                return;

            // 上空配置でも仮面やドロップ品の RelativePosition が常に有効な Waypoint を参照できるよう常駐させる。
            // リフト本体（priority=10）より低く、チャンク配信（priority=1）より高い priority=2 を使用。
            Vector3 center = schematic.transform.TransformPoint(new Vector3(0f, 1.5f, 0f));
            Waypoint wp = Waypoint.Create(
                parent: null,
                position: center,
                rotation: Quaternion.identity,
                scale: Vector3.one * 32f,
                priority: 2f,
                visualizeBounds: false,
                spawn: false);
            wp.IsStatic = true;
            wp.MovementSmoothing = 0;
            wp.Spawn();
            roomWaypoint = wp;
        }

        public void Dispose(Action<uint> unregisterToy)
        {
            if (roomWaypoint != null)
            {
                try
                {
                    roomWaypoint.Destroy();
                }
                catch
                {
                    // 破棄時の競合は無視する。
                }

                roomWaypoint = null;
            }

            if (deferredStateCoroutine.IsRunning)
                Timing.KillCoroutines(deferredStateCoroutine);
            deferredStateCoroutine = default;

            if (purgeCoroutine.IsRunning)
                Timing.KillCoroutines(purgeCoroutine);
            purgeCoroutine = default;

            manualLockdown = false;
            purgeLockdown = false;
            purgeCooldownUntil = 0f;
            shutterLeverVisual?.SetLocked(false);
            PlayPurgeAnimation(active: false);
            StopAudioSafe(PurgeSoundId);

            foreach (var (netId, toy) in toys)
            {
                unregisterToy(netId);
                if (toy != null && !toy.IsDestroyed)
                    toy.Destroy();
            }

            toys.Clear();
        }

        private IEnumerator<float> RunPurge()
        {
            float startedAt = Time.time;
            // 開始直後から毎秒1回。待機のずれを累積させず、終了時の11発目も出さない。
            for (int tick = 0; tick < PurgeDurationSeconds; tick++)
            {
                if (!IsValid)
                    yield break;

                float remaining = PurgeDurationSeconds - (Time.time - startedAt);
                if (remaining <= 0f)
                    break;

                ApplyPurgeGasToCellOccupants(remaining, tick);
                yield return Timing.WaitForSeconds(Mathf.Max(0f, startedAt + tick + 1f - Time.time));
            }

            purgeLockdown = false;
            purgeCoroutine = default;
            StopAudioSafe(PurgeSoundId);

            if (IsValid)
            {
                PlayPurgeAnimation(active: false);
                ApplyCellLock(forceClose: false);
            }
        }

        private Animator? FindPurgeAnimator()
        {
            if (!IsValid)
                return null;

            IReadOnlyList<Animator>? animators = schematic.AnimationController?.Animators;
            if (animators == null || animators.Count == 0)
                return null;

            foreach (Animator animator in animators)
            {
                if (animator != null && string.Equals(animator.gameObject.name, PurgeFxAnimatorObjectName, StringComparison.OrdinalIgnoreCase))
                    return animator;
            }

            return animators[0];
        }

        private void PlayPurgeAnimation(bool active)
        {
            if (!IsValid)
                return;

            purgeAnimator ??= FindPurgeAnimator();
            if (purgeAnimator == null)
                return;

            try
            {
                purgeAnimator.Play(active ? PurgeAnimStateName : PurgeIdleStateName, 0, 0f);
            }
            catch (Exception ex)
            {
                Log.Warn($"[Slafight] [Scp035ChamberController] パージアニメーションの再生に失敗しました: {ex.Message}");
            }
        }

        private static void PlayAudioSafe(string audioPath, string speakerId, Vector3 position, float maxDistance)
        {
            try
            {
                SpeakerApi.TryDestroy(speakerId);
                SpeakerApi.Play(audioPath, speakerId, position, destroyOnEnd: true, isSpatial: false, maxDistance: maxDistance, minDistance: 0.1f);
            }
            catch
            {
                // 音声再生エラーでギミック本体を止めない。
            }
        }

        private static void StopAudioSafe(string speakerId)
        {
            try
            {
                SpeakerApi.TryDestroy(speakerId);
            }
            catch
            {
                // 破棄時の競合は無視する。
            }
        }

        private void ApplyPurgeGasToCellOccupants(float duration, int tick)
        {
            if (!IsValid)
                return;

            Transform root = schematic.transform;
            foreach (ExiledPlayer target in ExiledPlayer.List)
            {
                if (!target.IsSafePlayer() || !target.IsAlive)
                    continue;

                Vector3 local = root.InverseTransformPoint(target.Position);
                if (local.x < CellMinX || local.x > CellMaxX ||
                    local.z < CellMinZ || local.z > CellMaxZ ||
                    local.y < CellMinY || local.y > CellMaxY)
                {
                    continue;
                }

                if (tick == 0 || !target.IsEffectActive<Decontaminating>())
                    DecontamGasGrenade.ApplyScaledDecontamination(target, duration);

                // 効果自体が劣化ガス1回分を与える。セル内だけ残り4回分と固定値を加える。
                // バニラの Decontaminating と同じく、カスタムHP加算前の素体を基準にする。
                if (target.Role.Base is PlayerRoles.IHealthbarRole role)
                    target.Hurt(PurgeDamage(role.MaxHealth, tick), "SCP-035収容室の除染パージ");
            }
        }

        private void ApplyCellLock(bool forceClose)
        {
            UsefulDoor? cellDoor = FindCellDoor();
            if (cellDoor == null)
                return;

            bool locked = IsEffectivelyLocked;
            cellDoor.IsLocked = locked;

            if (forceClose)
                cellDoor.ForceClose();

            foreach (UsefulDoorButton button in ObjectPrefabInstances.GetAllSnapshot().OfType<UsefulDoorButton>())
            {
                if (button.IsInSchematic(schematic) && button.TargetsAuthoringId(cellDoor.AuthoringId))
                    button.IsLocked = locked;
            }
        }

        private UsefulDoor? FindCellDoor()
        {
            if (!IsValid)
                return null;

            UsefulDoor? fallback = null;
            foreach (UsefulDoor door in ObjectPrefabInstances.GetAllSnapshot().OfType<UsefulDoor>())
            {
                if (!door.IsInSchematic(schematic))
                    continue;

                fallback ??= door;

                if (doorCellBlock == null)
                    continue;

                if (door.MarkerTransform != null &&
                    (doorCellBlock.transform == door.MarkerTransform || doorCellBlock.transform.IsChildOf(door.MarkerTransform)))
                {
                    return door;
                }

                if (door.AuthoringId == doorCellBlock.ParentId || door.AuthoringId == doorCellBlock.ObjectId)
                    return door;
            }

            return fallback;
        }

        private SchematicBlock? CreateAnchorInteractable(
            string blockName,
            Vector3 localOffset,
            string displayName,
            InteractableKind kind,
            Action<uint, ChamberInstance, InteractableKind> registerToy)
        {
            SchematicBlock? block = schematic.FindBlock(blockName, allowPartial: false);
            if (block == null)
            {
                Log.Warn($"[Slafight] [Scp035ChamberController] アンカー '{blockName}' が見つかりませんでした。");
                return null;
            }

            Vector3 worldPos = block.transform.TransformPoint(localOffset);
            InteractableToy toy = InteractableToy.Create(
                worldPos,
                block.transform.rotation,
                Vector3.one * InteractRadiusScale,
                parent: null,
                networkSpawn: false);

            toy.Shape = InvisibleInteractableToy.ColliderShape.Sphere;
            toy.InteractionDuration = InteractDuration;
            InteractableHintMetadata.SetDisplayName(toy.Base, displayName);
            toy.Spawn();

            uint netId = toy.Base.netId;
            toys.Add((netId, toy));
            registerToy(netId, this, kind);
            return block;
        }

        private void PromotePrimitivesUnder(Transform root)
        {
            foreach (PrimitiveObjectToy primitive in root.GetComponentsInChildren<PrimitiveObjectToy>(true))
            {
                if (primitive == null)
                    continue;

                PrimitiveOptimizationManager.Promote(primitive);
                if (!promotedWholeSchematic && primitive.netIdentity != null && primitive.netIdentity.netId == 0)
                {
                    promotedWholeSchematic = true;
                    PrimitiveOptimizationManager.PromoteSchematic(schematic);
                }
            }
        }
    }

    private sealed class LeverVisual
    {
        private readonly Transform transform;
        private readonly Quaternion initialLocalRotation;
        private readonly AdminToyBase[] toys;

        public LeverVisual(Transform transform)
        {
            this.transform = transform;
            initialLocalRotation = transform.localRotation;
            toys = transform.GetComponentsInChildren<AdminToyBase>(true);
            foreach (AdminToyBase toy in toys)
            {
                if (toy == null)
                    continue;

                toy.NetworkIsStatic = false;
                toy.NetworkMovementSmoothing = 60;
            }
        }

        public void SetLocked(bool locked)
        {
            if (transform == null)
                return;

            transform.localRotation = locked
                ? initialLocalRotation * Quaternion.Euler(LeverLockedAngleX, 0f, 0f)
                : initialLocalRotation;

            foreach (AdminToyBase toy in toys)
            {
                if (toy != null)
                    toy.UpdatePositionServer();
            }
        }
    }

    private sealed class LeverPermissionRequester : IDoorPermissionRequester
    {
        public DoorPermissionsPolicy PermissionsPolicy => LeverPermissionsPolicy;
        public string RequesterLogSignature => "Scp035Chamber_ShutterLever";
    }
}
