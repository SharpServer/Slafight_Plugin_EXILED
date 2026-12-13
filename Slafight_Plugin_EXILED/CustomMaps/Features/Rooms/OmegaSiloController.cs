using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using AdminToys;
using Exiled.API.Features;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using ProjectMER.Events.Arguments;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Sequences;
using UnityEngine;

using ExiledPlayer = Exiled.API.Features.Player;
using InteractableToy = LabApi.Features.Wrappers.InteractableToy;
using MerSchematic = ProjectMER.Events.Handlers.Schematic;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomMaps.Features.Rooms;

/// <summary>
/// OMEGA WARHEAD サイロ（<c>OmegaWarheadSilo</c>）の二人認証、起爆レバー、表示盤、可動機構、警報灯を制御します。
/// </summary>
public sealed class OmegaSiloController : EventHandlerBase
{
    private const string SchematicName = "OmegaWarheadSilo";
    private const float TwoPersonWindowSeconds = 6f;
    private const float MaxPendingOwnerDistance = 15f;
    private const float ArmCoverDurationSeconds = 1f;
    private const float ArmCoverOpenAngleX = -110f;
    private const float ArmLeverPullAngleX = -45f;
    private const float HatchSlideDurationSeconds = 6f;
    private const float HatchDefaultHalfWidth = 2.25f;
    private const float ServiceArmDurationSeconds = 4f;
    private const float ServiceArmRetractDistance = 1.5f;
    private const float InteractDuration = 0.05f;

    // プレイヤーはブース側（+Z）からコンソール（z=18.89）に向かって操作するため、
    // Box コライダーを手前側（+Z）へ広めに張り出して視線・距離判定を大幅に改善する。
    private static readonly Vector3 SlotInteractOffset = new(0f, 0.18f, 0.22f);
    private static readonly Vector3 SlotInteractBoxScale = new(1.15f, 0.75f, 0.95f);
    private static readonly Vector3 LeverInteractOffset = new(0f, 0.22f, 0.22f);
    private static readonly Vector3 LeverInteractBoxScale = new(1.15f, 0.85f, 0.95f);
    private static readonly Color BeaconActiveBlue = new(30f / 255f, 91f / 255f, 1f, 1f);
    private static readonly Color BeaconDarkBlue = new(10f / 255f, 22f / 255f, 56f / 255f, 1f);

    private static readonly Regex SizeOpenTagRegex = new(
        @"^(<size\s*=\s*[^>]+>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly Dictionary<int, SiloInstance> silos = new();
    private readonly Dictionary<uint, ToyBinding> toyBindings = new();

    public override void RegisterEvents()
    {
        MerSchematic.SchematicSpawned += OnSchematicSpawned;
        MerSchematic.SchematicDestroyed += OnSchematicDestroyed;
        ServerHandlers.RestartingRound += OnRestartingRound;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        MerSchematic.SchematicSpawned -= OnSchematicSpawned;
        MerSchematic.SchematicDestroyed -= OnSchematicDestroyed;
        ServerHandlers.RestartingRound -= OnRestartingRound;

        base.UnregisterEvents();
    }

    protected override void OnEnabled()
    {
        ScanLoadedSchematics();
        base.OnEnabled();
    }

    protected override void OnDisposed()
    {
        ClearAllInstances();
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

        SiloInstance silo = binding.Silo;
        if (!silo.IsValid)
        {
            UnbindSchematic(silo.SchematicInstanceId);
            return;
        }

        switch (binding.Kind)
        {
            case InteractableKind.SlotA:
                HandleSlotInteraction(silo, player, SlotSide.A);
                break;
            case InteractableKind.SlotB:
                HandleSlotInteraction(silo, player, SlotSide.B);
                break;
            case InteractableKind.Lever:
                HandleLeverInteraction(silo, player);
                break;
        }
    }

    private void OnSchematicSpawned(SchematicSpawnedEventArgs ev)
    {
        if (ev.Schematic == null || !string.Equals(ev.Name, SchematicName, StringComparison.OrdinalIgnoreCase))
            return;

        BindSchematic(ev.Schematic);
    }

    private void OnSchematicDestroyed(SchematicDestroyedEventArgs ev)
    {
        if (ev.Schematic == null)
            return;

        UnbindSchematic(ev.Schematic.GetInstanceID());
    }

    private void OnRestartingRound()
    {
        foreach (SiloInstance silo in new List<SiloInstance>(silos.Values))
            silo.ResetState();

        ClearAllInstances();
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

    private void BindSchematic(SchematicObject schematic)
    {
        int id = schematic.GetInstanceID();
        if (silos.ContainsKey(id))
            UnbindSchematic(id);

        var instance = new SiloInstance(schematic, id);
        instance.Initialize(RegisterToy);
        silos[id] = instance;
    }

    private void UnbindSchematic(int schematicInstanceId)
    {
        if (!silos.TryGetValue(schematicInstanceId, out SiloInstance silo))
            return;

        silos.Remove(schematicInstanceId);
        silo.Dispose(UnregisterToy);
    }

    private void ClearAllInstances()
    {
        foreach (SiloInstance silo in new List<SiloInstance>(silos.Values))
            silo.Dispose(UnregisterToy);

        silos.Clear();
        toyBindings.Clear();
    }

    private void RegisterToy(uint netId, SiloInstance silo, InteractableKind kind) =>
        toyBindings[netId] = new ToyBinding(silo, kind);

    private void UnregisterToy(uint netId) =>
        toyBindings.Remove(netId);

    private void HandleSlotInteraction(SiloInstance silo, ExiledPlayer player, SlotSide side)
    {
        if (silo.Armed || SequenceManager.CurrentSequence is OmegaWarheadSequence)
        {
            player.ShowHint("<color=#5FA8FF>OMEGA WARHEAD シーケンスは既に作動中です。</color>", 3f);
            return;
        }

        if (silo.Authorized)
        {
            player.ShowHint("<color=#5FA8FF>認証は完了しています。中央の起爆レバーを操作してください。</color>", 3f);
            return;
        }

        Vector3 slotPos = silo.GetAnchorWorldPosition(side == SlotSide.A ? InteractableKind.SlotA : InteractableKind.SlotB);

        if (player.CurrentItem == null || !CustomItem.TryGet<OmegaWarheadAccess>(player.CurrentItem.Serial, out OmegaWarheadAccess heldPass))
        {
            silo.PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "slot_deny", slotPos, 12f);
            player.ShowHint("<color=orange>OMEGA WARHEAD アクセスパスを手に持ってください。</color>", 3f);
            return;
        }

        uint playerNetId = player.GetNetId();
        if (silo.HasActivePending)
        {
            if (silo.PendingSide == side)
            {
                if (silo.PendingPlayerNetId == playerNetId)
                {
                    int remain = Mathf.CeilToInt(Mathf.Max(0f, silo.PendingExpiresAt - Time.time));
                    player.ShowHint($"<color=#CFE3FF>もう一方のスロットでの認証を待機中（残り {remain} 秒）</color>", 2.5f);
                }
                else
                {
                    string otherLabel = side == SlotSide.A ? "B" : "A";
                    silo.PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "slot_deny", slotPos, 12f);
                    player.ShowHint($"<color=orange>このスロットは待機中です。スロット {otherLabel} を操作してください。</color>", 3f);
                }

                return;
            }

            if (silo.PendingPlayerNetId == playerNetId)
            {
                silo.PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "slot_deny", slotPos, 12f);
                player.ShowHint("<color=orange>二人認証が必要です。別の職員がもう一方のスロットを操作してください。</color>", 3.5f);
                return;
            }

            if (TryResolvePendingPass(silo, heldPass.Serial, out OmegaWarheadAccess? firstPass, out ExiledPlayer? firstOwner))
            {
                // 二人認証成立：双方のアクセスパスを消費して起爆許可へ移行する。
                silo.ClearPending();
                firstPass!.Destroy();
                heldPass.Destroy();

                silo.Authorize();
                silo.PlayAudio(AudioPaths.Objects.DoorKeycardAllow, "slot_allow", slotPos, 16f);
                silo.PlayAudio(AudioPaths.Objects.DoorOpen, "cover_open", silo.GetAnchorWorldPosition(InteractableKind.Lever), 16f);

                const string authorizedHint = "<color=#1E5BFF><b>AUTHORIZED — 起爆許可</b></color>\n起爆レバーの保護カバーが開放されました。";
                player.ShowHint(authorizedHint, 5f);
                if (firstOwner != null && firstOwner.IsSafePlayer())
                    firstOwner.ShowHint(authorizedHint, 5f);
                return;
            }

            // 先行側のパスが消えている／所持者が不在・離脱なら仕切り直す。
            silo.ClearPending();
        }

        silo.StartPending(side, playerNetId, heldPass.Serial);
        silo.PlayAudio(AudioPaths.Objects.DoorKeycardAllow, "slot_wait", slotPos, 14f);
        string needLabel = side == SlotSide.A ? "B" : "A";
        player.ShowHint($"<color=#CFE3FF>スロット {needLabel} での二人目認証を待機中（{TwoPersonWindowSeconds:0}秒）</color>", TwoPersonWindowSeconds);
    }

    private static bool TryResolvePendingPass(SiloInstance silo, ushort secondPassSerial, out OmegaWarheadAccess? pass, out ExiledPlayer? owner)
    {
        pass = null;
        owner = null;

        if (silo.PendingPassSerial == 0 || silo.PendingPassSerial == secondPassSerial)
            return false;

        if (!CustomItem.TryGet<OmegaWarheadAccess>(silo.PendingPassSerial, out OmegaWarheadAccess found))
            return false;

        ExiledPlayer? currentOwner = found.Owner;
        if (currentOwner == null || !currentOwner.IsSafePlayer() || !currentOwner.IsAlive)
            return false;

        if (currentOwner.GetNetId() != silo.PendingPlayerNetId)
            return false;

        Vector3 firstSlotPos = silo.GetAnchorWorldPosition(silo.PendingSide == SlotSide.A ? InteractableKind.SlotA : InteractableKind.SlotB);
        if ((currentOwner.Position - firstSlotPos).sqrMagnitude > MaxPendingOwnerDistance * MaxPendingOwnerDistance)
            return false;

        pass = found;
        owner = currentOwner;
        return true;
    }

    private static void HandleLeverInteraction(SiloInstance silo, ExiledPlayer player)
    {
        Vector3 leverPos = silo.GetAnchorWorldPosition(InteractableKind.Lever);

        if (silo.Armed)
        {
            player.ShowHint("<color=#5FA8FF>OMEGA WARHEAD シーケンスは既に作動中です。</color>", 3f);
            return;
        }

        if (!silo.Authorized)
        {
            silo.PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "lever_deny", leverPos, 12f);
            player.ShowHint("<color=orange>保護ロック中：両スロットでの二人認証が必要です。</color>", 3.5f);
            return;
        }

        if (!Round.IsStarted || Round.IsEnded)
        {
            silo.PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "lever_deny", leverPos, 12f);
            player.ShowHint("<color=orange>ラウンド進行中ではないため起爆シーケンスを開始できません。</color>", 4f);
            return;
        }

        if (SequenceManager.CurrentSequence is OmegaWarheadSequence)
        {
            player.ShowHint("<color=#5FA8FF>OMEGA WARHEAD シーケンスは既に作動中です。</color>", 3.5f);
            return;
        }

        var sequence = new OmegaWarheadSequence();
        if (!SequenceManager.TryStart(sequence, true))
        {
            silo.PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "lever_deny", leverPos, 12f);
            string reason = SequenceManager.CurrentSequence is { } active
                ? $"別のシーケンス（{active.Name}）が作動中のため開始できませんでした。"
                : "起爆シーケンスを開始できませんでした（音声の再生またはラウンド状態を確認してください）。";
            player.ShowHint($"<color=orange>{reason}</color>", 4.5f);
            Log.Warn($"[Slafight] [OmegaSiloController] OMEGA WARHEAD シーケンスの開始に失敗しました: {reason}");
            return;
        }

        silo.PlayAudio(AudioPaths.Objects.DoorLeverFlip, "lever_flip", leverPos, 18f);
        silo.PlayAudio(AudioPaths.Objects.DoorBigOpen, "hatch_open", silo.SiloCenterPosition, 35f);
        silo.Arm(sequence, SequenceManager.CurrentRun);
        player.ShowHint("<color=#1E5BFF><b>OMEGA WARHEAD — ARMED</b></color>\n全施設起爆シーケンスを起動しました。", 5f);
    }

    private enum InteractableKind
    {
        SlotA,
        SlotB,
        Lever,
    }

    private enum SlotSide
    {
        A,
        B,
    }

    private readonly struct ToyBinding
    {
        public ToyBinding(SiloInstance silo, InteractableKind kind)
        {
            Silo = silo;
            Kind = kind;
        }

        public SiloInstance Silo { get; }
        public InteractableKind Kind { get; }
    }

    private sealed class SiloInstance
    {
        private readonly SchematicObject schematic;
        private readonly List<(uint NetId, InteractableToy Toy)> toys = new();
        private readonly List<CoroutineHandle> coroutines = new();
        private readonly List<(PrimitiveObjectToy Toy, Color OriginalColor)> beaconLenses = new();

        private readonly Dictionary<InteractableKind, Vector3> anchorWorldPositions = new();

        private MovingPart? armCover;
        private MovingPart? armLever;
        private MovingPart? hatchLeft;
        private MovingPart? hatchRight;
        private MovingPart? serviceArm1;
        private MovingPart? serviceArm2;
        private float hatchLeftHalfWidth = HatchDefaultHalfWidth;
        private float hatchRightHalfWidth = HatchDefaultHalfWidth;

        private TextBoard? statusBoard;
        private TextBoard? countdownBoard;

        private CoroutineHandle pendingTimeout;
        private int pendingGeneration;
        private bool promotedWholeSchematic;

        public SiloInstance(SchematicObject schematic, int instanceId)
        {
            this.schematic = schematic;
            SchematicInstanceId = instanceId;
        }

        public int SchematicInstanceId { get; }
        public bool IsValid => schematic != null;
        public Vector3 SiloCenterPosition => schematic != null ? schematic.transform.TransformPoint(new Vector3(0f, 3f, 13f)) : Vector3.zero;
        public bool Authorized { get; private set; }
        public bool Armed { get; private set; }
        public bool HasActivePending => PendingSide.HasValue && Time.time <= PendingExpiresAt;
        public SlotSide? PendingSide { get; private set; }
        public uint PendingPlayerNetId { get; private set; }
        public ushort PendingPassSerial { get; private set; }
        public float PendingExpiresAt { get; private set; }

        public Vector3 GetAnchorWorldPosition(InteractableKind kind) =>
            anchorWorldPositions.TryGetValue(kind, out Vector3 pos)
                ? pos
                : (schematic != null ? schematic.transform.position : Vector3.zero);

        public void PlayAudio(string audioPath, string suffix, Vector3 position, float maxDistance)
        {
            try
            {
                string id = $"omega_silo_{SchematicInstanceId}_{suffix}";
                SpeakerApi.TryDestroy(id);
                SpeakerApi.Play(audioPath, id, position, destroyOnEnd: true, isSpatial: false, maxDistance: maxDistance, minDistance: 0.1f);
            }
            catch
            {
                // 音声再生エラーでギミックを止めない。
            }
        }

        public void Initialize(Action<uint, SiloInstance, InteractableKind> registerToy)
        {
            CreateAnchorInteractable("Slot_AccessA", SlotInteractOffset, SlotInteractBoxScale, "アクセススロット A", InteractableKind.SlotA, registerToy);
            CreateAnchorInteractable("Slot_AccessB", SlotInteractOffset, SlotInteractBoxScale, "アクセススロット B", InteractableKind.SlotB, registerToy);
            CreateAnchorInteractable("Lever_OmegaArm", LeverInteractOffset, LeverInteractBoxScale, "OMEGA WARHEAD 起爆レバー", InteractableKind.Lever, registerToy);

            armCover = CreateMovingPart("ArmCover");
            armLever = CreateMovingPart("Lever_OmegaArm");
            hatchLeft = CreateMovingPart("Hatch_L");
            hatchRight = CreateMovingPart("Hatch_R");
            serviceArm1 = CreateMovingPart("ServiceArm_1");
            serviceArm2 = CreateMovingPart("ServiceArm_2");

            if (hatchLeft != null)
                hatchLeftHalfWidth = ComputeLocalHalfWidthX(hatchLeft.Transform, HatchDefaultHalfWidth);
            if (hatchRight != null)
                hatchRightHalfWidth = ComputeLocalHalfWidthX(hatchRight.Transform, HatchDefaultHalfWidth);

            statusBoard = CreateTextBoard("Text_OmegaStatus");
            countdownBoard = CreateTextBoard("Text_OmegaCountdown");

            CollectBeacons();
        }

        public void StartPending(SlotSide side, uint playerNetId, ushort passSerial)
        {
            ClearPending();

            PendingSide = side;
            PendingPlayerNetId = playerNetId;
            PendingPassSerial = passSerial;
            PendingExpiresAt = Time.time + TwoPersonWindowSeconds;

            string waitingFor = side == SlotSide.A ? "B" : "A";
            statusBoard?.SetText($"WAITING FOR KEY {waitingFor}...", "#F5C542");

            int gen = ++pendingGeneration;
            pendingTimeout = Timing.CallDelayed(TwoPersonWindowSeconds, () =>
            {
                if (gen != pendingGeneration || Authorized || Armed)
                    return;

                uint waitingNetId = PendingPlayerNetId;
                ClearPending();
                statusBoard?.Reset();
                PlayAudio(AudioPaths.Objects.DoorKeycardDeny, "slot_timeout", GetAnchorWorldPosition(InteractableKind.Lever), 12f);

                if (ExiledPlayer.Get(waitingNetId) is { } waiting && waiting.IsSafePlayer())
                    waiting.ShowHint("<color=orange>認証待機がタイムアウトしました。</color>", 3f);
            });
        }

        public void ClearPending()
        {
            pendingGeneration++;
            if (pendingTimeout.IsRunning)
                Timing.KillCoroutines(pendingTimeout);

            pendingTimeout = default;
            PendingSide = null;
            PendingPlayerNetId = 0;
            PendingPassSerial = 0;
            PendingExpiresAt = 0f;
        }

        public void Authorize()
        {
            Authorized = true;
            statusBoard?.SetText("AUTHORIZED — READY TO ARM", "#5FA8FF");

            if (armCover != null)
                TrackCoroutine(Timing.RunCoroutine(AnimateArmCoverOpen()));
        }

        public void Arm(OmegaWarheadSequence sequence, SequenceRun? run)
        {
            Armed = true;
            Authorized = true;
            ClearPending();

            statusBoard?.SetText("OMEGA WARHEAD — ARMED", "#1E5BFF");
            armLever?.SetLocalRotation(armLever.InitialLocalRotation * Quaternion.Euler(ArmLeverPullAngleX, 0f, 0f));

            float totalDuration = sequence.Playback.IsValid && sequence.Playback.Speaker != null
                ? Mathf.Max(0f, sequence.Playback.Speaker.ClipDuration)
                : 0f;

            TrackCoroutine(Timing.RunCoroutine(RunCountdown(totalDuration, run)));
            TrackCoroutine(Timing.RunCoroutine(RunBeaconBlink(run)));
            TrackCoroutine(Timing.RunCoroutine(AnimateSiloOpen()));
        }

        public void ResetState()
        {
            ClearPending();
            KillAllCoroutines();

            Authorized = false;
            Armed = false;

            armCover?.Reset();
            armLever?.Reset();
            hatchLeft?.Reset();
            hatchRight?.Reset();
            serviceArm1?.Reset();
            serviceArm2?.Reset();

            foreach (var (toy, originalColor) in beaconLenses)
            {
                if (toy != null)
                    toy.NetworkMaterialColor = originalColor;
            }

            statusBoard?.Reset();
            countdownBoard?.Reset();
        }

        public void Dispose(Action<uint> unregisterToy)
        {
            ClearPending();
            KillAllCoroutines();

            foreach (var (netId, toy) in toys)
            {
                unregisterToy(netId);
                if (toy != null && !toy.IsDestroyed)
                    toy.Destroy();
            }

            toys.Clear();
            beaconLenses.Clear();
            anchorWorldPositions.Clear();
        }

        private void CreateAnchorInteractable(
            string blockName,
            Vector3 localOffset,
            Vector3 boxScale,
            string displayName,
            InteractableKind kind,
            Action<uint, SiloInstance, InteractableKind> registerToy)
        {
            SchematicBlock? block = schematic.FindBlock(blockName, allowPartial: false);
            if (block == null)
            {
                Log.Warn($"[Slafight] [OmegaSiloController] アンカー '{blockName}' が見つかりませんでした。");
                return;
            }

            Vector3 worldPos = block.transform.TransformPoint(localOffset);
            anchorWorldPositions[kind] = worldPos;

            InteractableToy toy = InteractableToy.Create(
                worldPos,
                block.transform.rotation,
                boxScale,
                parent: null,
                networkSpawn: false);

            toy.Shape = InvisibleInteractableToy.ColliderShape.Box;
            toy.InteractionDuration = InteractDuration;
            InteractableHintMetadata.SetDisplayName(toy.Base, displayName);
            toy.Spawn();

            uint netId = toy.Base.netId;
            toys.Add((netId, toy));
            registerToy(netId, this, kind);
        }

        private MovingPart? CreateMovingPart(string blockName)
        {
            SchematicBlock? block = schematic.FindBlock(blockName, allowPartial: false);
            if (block == null)
                return null;

            PromotePrimitivesUnder(block.transform);
            return new MovingPart(block.transform);
        }

        private TextBoard? CreateTextBoard(string blockName)
        {
            SchematicBlock? block = schematic.FindBlock(blockName, allowPartial: false);
            if (block == null)
                return null;

            TextToy? textToy = block.GetComponentInChildren<TextToy>(true);
            return textToy != null ? new TextBoard(textToy) : null;
        }

        private void CollectBeacons()
        {
            for (int i = 1; i <= 6; i++)
            {
                SchematicBlock? beacon = schematic.FindBlock($"Beacon_{i}", allowPartial: false);
                if (beacon == null)
                    continue;

                PrimitiveObjectToy[] primitives = beacon.GetComponentsInChildren<PrimitiveObjectToy>(true);
                if (primitives.Length == 0)
                    continue;

                var matched = new List<PrimitiveObjectToy>();
                foreach (PrimitiveObjectToy primitive in primitives)
                {
                    if (primitive == null)
                        continue;

                    // レンズ部（初期色 #112860 のような暗青プリミティブ）を優先して点滅対象にする。
                    Color c = primitive.NetworkMaterialColor;
                    if (c.b > c.r + 0.1f && c.b > c.g + 0.05f)
                        matched.Add(primitive);
                }

                IEnumerable<PrimitiveObjectToy> targets = matched.Count > 0 ? matched : primitives;
                foreach (PrimitiveObjectToy primitive in targets)
                {
                    if (primitive == null)
                        continue;

                    PromotePrimitive(primitive);
                    beaconLenses.Add((primitive, primitive.NetworkMaterialColor));
                }
            }
        }

        private void PromotePrimitivesUnder(Transform root)
        {
            foreach (PrimitiveObjectToy primitive in root.GetComponentsInChildren<PrimitiveObjectToy>(true))
            {
                if (primitive != null)
                    PromotePrimitive(primitive);
            }
        }

        private void PromotePrimitive(PrimitiveObjectToy primitive)
        {
            PrimitiveOptimizationManager.Promote(primitive);
            if (!promotedWholeSchematic && primitive.netIdentity != null && primitive.netIdentity.netId == 0)
            {
                promotedWholeSchematic = true;
                PrimitiveOptimizationManager.PromoteSchematic(schematic);
            }
        }

        private static float ComputeLocalHalfWidthX(Transform root, float fallback)
        {
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;

            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                float half = Mathf.Abs(child.localScale.x) * 0.5f;
                float x = child.localPosition.x;
                if (x - half < minX) minX = x - half;
                if (x + half > maxX) maxX = x + half;
            }

            if (float.IsInfinity(minX) || float.IsInfinity(maxX) || maxX <= minX)
                return fallback;

            return (maxX - minX) * 0.5f;
        }

        private IEnumerator<float> AnimateArmCoverOpen()
        {
            if (armCover == null)
                yield break;

            float startedAt = Time.time;
            Quaternion targetRot = armCover.InitialLocalRotation * Quaternion.Euler(ArmCoverOpenAngleX, 0f, 0f);

            while (IsValid && Time.time - startedAt < ArmCoverDurationSeconds)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.time - startedAt) / ArmCoverDurationSeconds));
                armCover.SetLocalRotation(Quaternion.Slerp(armCover.InitialLocalRotation, targetRot, t));
                yield return Timing.WaitForOneFrame;
            }

            if (IsValid)
                armCover.SetLocalRotation(targetRot);
        }

        private IEnumerator<float> AnimateSiloOpen()
        {
            float startedAt = Time.time;
            float maxDuration = Mathf.Max(HatchSlideDurationSeconds, ServiceArmDurationSeconds);

            Vector3 hatchLeftTarget = hatchLeft != null
                ? hatchLeft.InitialLocalPosition + Vector3.left * hatchLeftHalfWidth
                : Vector3.zero;
            Vector3 hatchRightTarget = hatchRight != null
                ? hatchRight.InitialLocalPosition + Vector3.right * hatchRightHalfWidth
                : Vector3.zero;
            Vector3 arm1Target = serviceArm1 != null
                ? serviceArm1.InitialLocalPosition + serviceArm1.InitialLocalRotation * Vector3.back * ServiceArmRetractDistance
                : Vector3.zero;
            Vector3 arm2Target = serviceArm2 != null
                ? serviceArm2.InitialLocalPosition + serviceArm2.InitialLocalRotation * Vector3.back * ServiceArmRetractDistance
                : Vector3.zero;

            while (IsValid)
            {
                float elapsed = Time.time - startedAt;
                float hatchT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / HatchSlideDurationSeconds));
                float armT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / ServiceArmDurationSeconds));

                hatchLeft?.SetLocalPosition(Vector3.Lerp(hatchLeft.InitialLocalPosition, hatchLeftTarget, hatchT));
                hatchRight?.SetLocalPosition(Vector3.Lerp(hatchRight.InitialLocalPosition, hatchRightTarget, hatchT));
                serviceArm1?.SetLocalPosition(Vector3.Lerp(serviceArm1.InitialLocalPosition, arm1Target, armT));
                serviceArm2?.SetLocalPosition(Vector3.Lerp(serviceArm2.InitialLocalPosition, arm2Target, armT));

                if (elapsed >= maxDuration)
                    yield break;

                yield return Timing.WaitForOneFrame;
            }
        }

        private IEnumerator<float> RunCountdown(float totalDuration, SequenceRun? run)
        {
            float startedAt = Time.time;
            int lastShownSeconds = -1;

            while (IsValid && Armed && (run == null || run.IsActive))
            {
                float remaining = Mathf.Max(0f, totalDuration - (Time.time - startedAt));
                int wholeSeconds = Mathf.CeilToInt(remaining);
                if (wholeSeconds != lastShownSeconds)
                {
                    lastShownSeconds = wholeSeconds;
                    int minutes = wholeSeconds / 60;
                    int seconds = wholeSeconds % 60;
                    countdownBoard?.SetText($"{minutes:00}:{seconds:00}", "#5FA8FF");
                }

                if (remaining <= 0f)
                    yield break;

                yield return Timing.WaitForSeconds(1f);
            }
        }

        private IEnumerator<float> RunBeaconBlink(SequenceRun? run)
        {
            bool bright = true;

            while (IsValid && Armed && (run == null || run.IsActive))
            {
                Color color = bright ? BeaconActiveBlue : BeaconDarkBlue;
                foreach (var (toy, _) in beaconLenses)
                {
                    if (toy != null)
                        toy.NetworkMaterialColor = color;
                }

                bright = !bright;
                yield return Timing.WaitForSeconds(0.5f);
            }
        }

        private void TrackCoroutine(CoroutineHandle handle) => coroutines.Add(handle);

        private void KillAllCoroutines()
        {
            foreach (CoroutineHandle handle in coroutines)
            {
                if (handle.IsRunning)
                    Timing.KillCoroutines(handle);
            }

            coroutines.Clear();
        }
    }

    private sealed class MovingPart
    {
        private readonly AdminToyBase[] toys;

        public MovingPart(Transform transform)
        {
            Transform = transform;
            InitialLocalPosition = transform.localPosition;
            InitialLocalRotation = transform.localRotation;
            toys = transform.GetComponentsInChildren<AdminToyBase>(true);
            foreach (AdminToyBase toy in toys)
            {
                if (toy == null)
                    continue;

                toy.NetworkIsStatic = false;
                toy.NetworkMovementSmoothing = 60;
            }
        }

        public Transform Transform { get; }
        public Vector3 InitialLocalPosition { get; }
        public Quaternion InitialLocalRotation { get; }

        public void SetLocalPosition(Vector3 localPosition)
        {
            if (Transform == null)
                return;

            Transform.localPosition = localPosition;
            SyncToys();
        }

        public void SetLocalRotation(Quaternion localRotation)
        {
            if (Transform == null)
                return;

            Transform.localRotation = localRotation;
            SyncToys();
        }

        public void Reset()
        {
            if (Transform == null)
                return;

            Transform.localPosition = InitialLocalPosition;
            Transform.localRotation = InitialLocalRotation;
            SyncToys();
        }

        private void SyncToys()
        {
            foreach (AdminToyBase toy in toys)
            {
                if (toy != null)
                    toy.UpdatePositionServer();
            }
        }
    }

    private sealed class TextBoard
    {
        private readonly TextToy toy;
        private readonly string initialFormat;
        private readonly string sizePrefix;
        private readonly string sizeSuffix;

        public TextBoard(TextToy toy)
        {
            this.toy = toy;
            initialFormat = toy.TextFormat ?? string.Empty;

            Match match = SizeOpenTagRegex.Match(initialFormat);
            if (match.Success)
            {
                sizePrefix = match.Groups[1].Value;
                sizeSuffix = "</size>";
            }
            else
            {
                sizePrefix = string.Empty;
                sizeSuffix = string.Empty;
            }
        }

        public void SetText(string text, string hexColor)
        {
            if (toy == null)
                return;

            toy.TextFormat = $"{sizePrefix}<align=center><nobr><color={hexColor}><b>{text}</b></color></nobr></align>{sizeSuffix}";
        }

        public void Reset()
        {
            if (toy != null)
                toy.TextFormat = initialFormat;
        }
    }
}
