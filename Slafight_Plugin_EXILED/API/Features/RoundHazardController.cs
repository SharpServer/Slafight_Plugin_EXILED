using System;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Map;
using Exiled.Events.EventArgs.Warhead;
using LightContainmentZoneDecontamination;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;
using Slafight_Plugin_EXILED.Sequences;
using ServerHandler = Exiled.Events.Handlers.Server;
using MapHandler = Exiled.Events.Handlers.Map;
using WarheadHandler = Exiled.Events.Handlers.Warhead;

namespace Slafight_Plugin_EXILED.API.Features;

public sealed class RoundHazardController : EventHandlerBase
{
    private const string DefaultDecontaminationCancelMessage = "除染は取り消されました";

    private static string _lightDecontaminationCancelMessage = DefaultDecontaminationCancelMessage;
    private static DecontaminationSnapshot? _decontaminationSnapshot;

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        WarheadHandler.DeadmanSwitchInitiating += OnDeadmanSwitchInitiating;
        ServerHandler.RoundStarted += WatchWarheadDoors;
        if (Round.IsStarted) WatchWarheadDoors();
        MapHandler.Decontaminating += OnDecontaminating;

        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        WarheadHandler.DeadmanSwitchInitiating -= OnDeadmanSwitchInitiating;
        ServerHandler.RoundStarted -= WatchWarheadDoors;
        StopWatchingDoors();
        MapHandler.Decontaminating -= OnDecontaminating;

        ResetRoundState();

        base.UnregisterEvents();
    }

    internal static bool HoldDoorsOpen { get; private set; }
    private MEC.CoroutineHandle doorWatch;

    private void WatchWarheadDoors()
    {
        if (doorWatch.IsRunning) return;

        // 起動・停止イベントはキャンセル可能。実際の状態が変わった時だけ扉を走査する。
        RoundScope scope = RoundScope.Current;
        scope.OnEnd(StopWatchingDoors);
        doorWatch = scope.RunLoop(0.1f, () =>
        {
            bool active = AlphaWarheadOverrideAbility.IsActivated ||
                          SequenceManager.CurrentSequence is OmegaWarheadSequence ||
                          (AlphaWarheadController.Singleton != null && (Warhead.IsInProgress || Warhead.IsDetonated));
            if (active == HoldDoorsOpen) return;

            HoldDoorsOpen = active;
            foreach (UsefulDoor door in ObjectPrefabInstances.GetAll<UsefulDoor>())
            {
                try
                {
                    door.SetWarheadHold(active);
                }
                catch (Exception ex)
                {
                    Log.Error($"[UDoor] Warhead sync failed for {door.AuthoringId}: {ex}");
                }
            }
        });
    }

    private void StopWatchingDoors()
    {
        if (doorWatch.IsRunning) MEC.Timing.KillCoroutines(doorWatch);
        doorWatch = default;
        HoldDoorsOpen = false;
    }

    public static bool IsDeadmanSwitchBlocked { get; private set; }

    public static bool IsLightDecontaminationBlocked { get; private set; }

    public static bool IsLightDecontaminationControllerDisableRequested { get; private set; }

    public static void SetAlphaWarheadDisarmLocked(bool locked)
    {
        try
        {
            Warhead.IsLocked = locked;
        }
        catch (Exception ex)
        {
            Log.Debug($"[RoundHazardController] Failed to set alpha warhead lock to {locked}: {ex.Message}");
        }
    }

    public static void SetDeadmanSwitchBlocked(bool blocked)
    {
        IsDeadmanSwitchBlocked = blocked;
    }

    public static void BlockLightDecontamination()
    {
        IsLightDecontaminationBlocked = true;
    }

    public static void DisableLightDecontamination(string cancelMessage = DefaultDecontaminationCancelMessage)
    {
        IsLightDecontaminationBlocked = true;
        IsLightDecontaminationControllerDisableRequested = true;
        _lightDecontaminationCancelMessage = string.IsNullOrWhiteSpace(cancelMessage)
            ? DefaultDecontaminationCancelMessage
            : cancelMessage;

        TryDisableLightDecontaminationController();
    }

    public static void EnableLightDecontamination()
    {
        IsLightDecontaminationBlocked = false;
        IsLightDecontaminationControllerDisableRequested = false;
        _lightDecontaminationCancelMessage = DefaultDecontaminationCancelMessage;
        TryRestoreLightDecontaminationController();
    }

    public static void ResetRoundState()
    {
        IsDeadmanSwitchBlocked = false;
        EnableLightDecontamination();
        SetAlphaWarheadDisarmLocked(false);
    }

    private static void OnDeadmanSwitchInitiating(DeadmanSwitchInitiatingEventArgs ev)
    {
        if (!IsDeadmanSwitchBlocked)
            return;

        ev.IsAllowed = false;
        Log.Debug("[RoundHazardController] Deadman switch initiation blocked.");
    }

    private static void OnDecontaminating(DecontaminatingEventArgs ev)
    {
        if (IsLightDecontaminationControllerDisableRequested)
            TryDisableLightDecontaminationController();

        if (!IsLightDecontaminationBlocked)
            return;

        ev.IsAllowed = false;
        Log.Debug("[RoundHazardController] Light containment decontamination blocked.");
    }

    private static void TryDisableLightDecontaminationController()
    {
        var controller = DecontaminationController.Singleton;
        if (controller == null)
        {
            Log.Debug("[RoundHazardController] DecontaminationController.Singleton is null; event cancellation remains active.");
            return;
        }

        try
        {
            CaptureDecontaminationSnapshot(controller);

            controller.DecontaminationOverride = DecontaminationStatus.Disabled;
            DecontaminationController.ElapsedTime = 0f;
            DecontaminationController.DeconBroadcastDeconMessage = _lightDecontaminationCancelMessage;
        }
        catch (Exception ex)
        {
            Log.Error($"[RoundHazardController] Failed to disable light containment decontamination: {ex}");
        }
    }

    private static void TryRestoreLightDecontaminationController()
    {
        if (_decontaminationSnapshot == null)
            return;

        var snapshot = _decontaminationSnapshot.Value;
        _decontaminationSnapshot = null;

        var controller = DecontaminationController.Singleton;
        if (controller == null)
            return;

        try
        {
            DecontaminationController.ElapsedTime = snapshot.ElapsedTime;
            controller.DecontaminationOverride = snapshot.Status;
            DecontaminationController.DeconBroadcastDeconMessage = snapshot.BroadcastMessage;
        }
        catch (Exception ex)
        {
            Log.Error($"[RoundHazardController] Failed to restore light containment decontamination: {ex}");
        }
    }

    private static void CaptureDecontaminationSnapshot(DecontaminationController controller)
    {
        if (_decontaminationSnapshot != null)
            return;

        _decontaminationSnapshot = new DecontaminationSnapshot(
            controller.DecontaminationOverride,
            DecontaminationController.ElapsedTime,
            DecontaminationController.DeconBroadcastDeconMessage);
    }

    private readonly struct DecontaminationSnapshot
    {
        public DecontaminationSnapshot(
            DecontaminationStatus status,
            float elapsedTime,
            string broadcastMessage)
        {
            Status = status;
            ElapsedTime = elapsedTime;
            BroadcastMessage = broadcastMessage;
        }

        public DecontaminationStatus Status { get; }

        public float ElapsedTime { get; }

        public string BroadcastMessage { get; }
    }
}
