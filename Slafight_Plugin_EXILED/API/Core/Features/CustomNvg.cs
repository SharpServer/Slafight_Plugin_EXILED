using System;
using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp1344;
using InventorySystem.Items;
using InventorySystem.Items.Usables.Scp1344;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles.FirstPersonControl.Thirdperson.Subcontrollers.Wearables;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using ExiledLight = Exiled.API.Features.Toys.Light;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using Scp1344Handlers = Exiled.Events.Handlers.Scp1344;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// 暗視ゴーグル (NVG) のカスタムアイテム基底。
/// 1 シリアル = 1 インスタンスで電池残量・ライト・暗視エフェクトを完結して管理します。
/// </summary>
public abstract class CustomNvg : CustomItem
{
    public const float MaxBattery = 100f;
    private const float TickInterval = 0.2f;

    private float battery = MaxBattery;
    private bool isActive;
    private uint activeOwnerNetId;
    private ExiledLight? nvgLight;
    private CoroutineHandle batteryLoop;
    private string lastHudText = string.Empty;

    public override ItemType BaseType => ItemType.SCP1344;

    /// <summary>1秒あたりの電池消費量 (%)。0 以下で無限。</summary>
    protected virtual float DrainPerSecond => 1.5f;

    /// <summary>補助ライトの色。白飛びしない落ち着いた色味を推奨。</summary>
    protected virtual Color LightColor => new(0.55f, 0.95f, 0.65f);

    /// <summary>補助ライトの到達距離 (m)。</summary>
    protected virtual float LightRange => 26f;

    /// <summary>補助ライトの最大強度。</summary>
    protected virtual float LightIntensity => 1.8f;

    /// <summary>バニラ NightVision エフェクトの最大強度 (0-255)。</summary>
    protected virtual byte NightVisionMaxIntensity => 140;

    /// <summary>電池低下時の NightVision 最低強度 (0-255)。</summary>
    protected virtual byte NightVisionMinIntensity => 70;

    /// <summary>true のとき SCP-1344 本来の透視効果を維持する（青 NVG 用）。</summary>
    protected virtual bool KeepScp1344Vision => false;

    /// <summary>true のとき電池切れで視界をブラックアウト (Blindness=255) にする。</summary>
    protected virtual bool UseBlackout => true;

    /// <summary>装着完了までの所要秒数（バニラは 5.0 秒）。</summary>
    protected virtual float EquipDuration => 2.5f;

    /// <summary>取り外し完了までの所要秒数（バニラは 5.1 秒）。</summary>
    protected virtual float RemoveDuration => 1.5f;

    /// <summary>現在の電池残量 (0-100)。</summary>
    public float Battery => IsInfiniteBattery ? MaxBattery : battery;

    /// <summary>電池消費が無効（無限）かどうか。</summary>
    public bool IsInfiniteBattery => DrainPerSecond <= 0f;

    /// <summary>現在装着して稼働中かどうか。</summary>
    public bool IsActive => isActive;

    /// <summary>電池切れブラックアウト状態かどうか。</summary>
    public bool IsBlackout => isActive && !IsInfiniteBattery && UseBlackout && battery <= 0f;

    /// <summary>電池残量を設定します。装着中なら視界・ライト・HUD へ即時反映します。</summary>
    public void SetBattery(float value)
    {
        if (IsInfiniteBattery)
            return;

        battery = Mathf.Clamp(value, 0f, MaxBattery);
        if (isActive && TryGetActiveOwner(out Player owner))
        {
            ApplyVisionAndLight(owner);
            UpdateHud(owner);
        }
    }

    /// <summary>電池を 100% まで充電します。</summary>
    public void Recharge() => SetBattery(MaxBattery);

    protected override void OnTrackingStarted()
    {
        battery = MaxBattery;
        base.OnTrackingStarted();
    }

    protected override void RegisterEvents()
    {
        Scp1344Handlers.ChangingStatus += OnScp1344ChangingStatus;
        Scp1344Handlers.ChangedStatus += OnScp1344ChangedStatus;
        Scp1344Handlers.Deactivating += OnScp1344Deactivating;
        PlayerHandlers.ChangingRole += OnOwnerChangingRole;
        PlayerHandlers.Died += OnOwnerDied;
        PlayerHandlers.Left += OnOwnerLeft;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        Scp1344Handlers.ChangingStatus -= OnScp1344ChangingStatus;
        Scp1344Handlers.ChangedStatus -= OnScp1344ChangedStatus;
        Scp1344Handlers.Deactivating -= OnScp1344Deactivating;
        PlayerHandlers.ChangingRole -= OnOwnerChangingRole;
        PlayerHandlers.Died -= OnOwnerDied;
        PlayerHandlers.Left -= OnOwnerLeft;
        base.UnregisterEvents();
    }

    protected override void OnDropCompleted(PlayerDroppedItemEventArgs ev)
    {
        Deactivate(clearWearable: true);
        base.OnDropCompleted(ev);
    }

    protected override void OnTrackingStopped()
    {
        Deactivate(clearWearable: true);
        base.OnTrackingStopped();
    }

    /// <summary>Harmony パッチや状態遷移後にバニラエフェクトの上書きを打ち消し、NVG 視界を再同期します。</summary>
    internal void SyncVisionEffects(Player? player = null)
    {
        Player? target = player ?? (TryGetActiveOwner(out Player activeOwner) ? activeOwner : Owner);
        if (target == null || !target.IsSafePlayer())
            return;

        if (!isActive)
            return;

        ApplyVisionAndLight(target);
    }

    private void OnScp1344ChangedStatus(ChangedStatusEventArgs ev)
    {
        if (ev?.Item == null || !Check(ev.Item))
            return;

        switch (ev.Scp1344Status)
        {
            case Scp1344Status.Activating:
                ev.Scp1344.Base._useTime = Mathf.Clamp(5f - EquipDuration, 0f, 4.9f);
                break;

            case Scp1344Status.Active:
                if (ev.Player is { } wearer && wearer.IsSafePlayer() && wearer.IsAlive)
                    Activate(wearer);
                break;

            case Scp1344Status.Deactivating:
                ev.Scp1344.Base._useTime = Mathf.Clamp(5.1f - RemoveDuration, 0f, 5.0f);
                break;
        }
    }

    private void OnScp1344ChangingStatus(ChangingStatusEventArgs ev)
    {
        if (ev == null || !ev.IsAllowed || ev.Item == null || !Check(ev.Item))
            return;

        if (ev.Scp1344StatusOld == Scp1344Status.Deactivating &&
            ev.Scp1344StatusNew == Scp1344Status.Idle)
        {
            Deactivate(clearWearable: true);
        }
    }

    private void OnScp1344Deactivating(DeactivatingEventArgs ev)
    {
        if (ev == null || !ev.IsAllowed || ev.Item == null || !Check(ev.Item))
            return;

        // バニラの目潰し・失明シーケンスをスキップして安全に外す。
        ev.NewStatus = Scp1344Status.Idle;
        ev.IsAllowed = false;
    }

    private void OnOwnerChangingRole(ChangingRoleEventArgs ev)
    {
        if (isActive && ev?.IsAllowed == true && ev.Player != null && ev.Player.GetNetId() == activeOwnerNetId)
            Deactivate(clearWearable: true);
    }

    private void OnOwnerDied(DiedEventArgs ev)
    {
        if (isActive && ev?.Player != null && ev.Player.GetNetId() == activeOwnerNetId)
            Deactivate(clearWearable: true);
    }

    private void OnOwnerLeft(LeftEventArgs ev)
    {
        if (isActive && ev?.Player != null && ev.Player.GetNetId() == activeOwnerNetId)
            Deactivate(clearWearable: false);
    }

    private void Activate(Player player)
    {
        Deactivate(clearWearable: false);

        isActive = true;
        activeOwnerNetId = player.GetNetId();
        lastHudText = string.Empty;

        player.DisableEffect<SeveredEyes>();
        if (!KeepScp1344Vision)
            player.DisableEffect<CustomPlayerEffects.Scp1344>();

        if (player.ReferenceHub != null)
            WearableSync.EnableWearables(player.ReferenceHub, WearableElements.Scp1344Goggles);

        nvgLight = CreateNvgLight(player);
        ApplyVisionAndLight(player);
        UpdateHud(player);
        OnActivated(player);

        batteryLoop = RoundScope.Current.Track(Timing.RunCoroutine(BatteryTickLoop()));
    }

    private void Deactivate(bool clearWearable)
    {
        if (batteryLoop.IsRunning)
            Timing.KillCoroutines(batteryLoop);
        batteryLoop = default;

        if (nvgLight != null)
        {
            nvgLight.RemoveShowState();
            nvgLight.SafeDestroy();
            nvgLight = null;
        }

        Player deactivatedOwner = null;
        if (isActive && TryGetActiveOwner(out Player owner))
        {
            deactivatedOwner = owner;
            owner.DisableEffect<NightVision>();
            owner.DisableEffect<Blindness>();
            owner.DisableEffect<CustomPlayerEffects.Scp1344>();
            owner.DisableEffect<SeveredEyes>();
            if (clearWearable && owner.ReferenceHub != null)
                WearableSync.DisableWearables(owner.ReferenceHub, WearableElements.Scp1344Goggles);

            if (!string.IsNullOrEmpty(lastHudText))
                EffectedInfoTextProvider.Clear(owner);
        }

        bool wasActive = isActive;
        isActive = false;
        activeOwnerNetId = 0;
        lastHudText = string.Empty;

        if (wasActive)
            OnDeactivated(deactivatedOwner);
    }

    /// <summary>ゴーグル装着完了時に呼ばれます。</summary>
    protected virtual void OnActivated(Player owner) { }

    /// <summary>ゴーグル解除時に呼ばれます。</summary>
    protected virtual void OnDeactivated(Player? owner) { }

    private IEnumerator<float> BatteryTickLoop()
    {
        while (isActive)
        {
            yield return Timing.WaitForSeconds(TickInterval);

            if (!isActive || !TryGetActiveOwner(out Player owner) || !owner.IsAlive)
            {
                Deactivate(clearWearable: true);
                yield break;
            }

            if (Owner != owner)
            {
                Deactivate(clearWearable: true);
                yield break;
            }

            if (!IsInfiniteBattery && battery > 0f)
                battery = Mathf.Max(0f, battery - DrainPerSecond * TickInterval);

            ApplyVisionAndLight(owner);
            UpdateHud(owner);
        }
    }

    private ExiledLight? CreateNvgLight(Player player)
    {
        try
        {
#if SCPSL_15
            ExiledLight light = ExiledLight.Create(position: player.CameraTransform.position, color: LightColor, spawn: false);
#else
            ExiledLight light = ExiledLight.Create(player.CameraTransform.position, null, null, false, LightColor);
#endif
            if (light?.Base == null)
                return null;

            light.ShadowType = LightShadows.None;
            light.Range = 0f;
            light.Intensity = 0f;
            light.Transform.SetParent(player.Transform, true);
            light.Spawn();

            light.InitShowState(new NetworkShowState
            {
                OwnerId = player.Id,
                ShowToOwner = true,
                SpectatorVisibility = SpectatorVisibility.Show,
            });

            return light;
        }
        catch (Exception ex)
        {
            Log.Error($"[CustomNvg] CreateNvgLight failed: {ex}");
            return null;
        }
    }

    private void ApplyVisionAndLight(Player owner)
    {
        owner.DisableEffect<SeveredEyes>();
        if (!KeepScp1344Vision)
            owner.DisableEffect<CustomPlayerEffects.Scp1344>();

        if (IsBlackout)
        {
            owner.DisableEffect<NightVision>();
            owner.EnableEffect<Blindness>(byte.MaxValue);
            SetLightState(0f, 0f);
            return;
        }

        owner.DisableEffect<Blindness>();

        float ratio = IsInfiniteBattery ? 1f : Mathf.Clamp01(battery / MaxBattery);
        if (NightVisionMaxIntensity > 0)
        {
            byte nvIntensity = (byte)Mathf.RoundToInt(Mathf.Lerp(NightVisionMinIntensity, NightVisionMaxIntensity, ratio));
            owner.EnableEffect<NightVision>(nvIntensity);
        }

        float intensityScale = Mathf.Lerp(0.55f, 1f, ratio);
        SetLightState(LightRange, LightIntensity * intensityScale);
    }

    private void SetLightState(float range, float intensity)
    {
        if (nvgLight?.Base == null)
            return;

        nvgLight.Range = range;
        nvgLight.Intensity = intensity;
    }

    private void UpdateHud(Player owner)
    {
        string text;
        if (IsBlackout)
        {
            text = "<color=#ff5555>NVG電池: 0% - 電池切れ</color>";
        }
        else if (IsInfiniteBattery)
        {
            text = "<color=#88ff88>NVG電池: ∞</color>";
        }
        else
        {
            int percent = Mathf.Clamp(Mathf.CeilToInt(battery), 0, 100);
            string color = percent <= 15 ? "#ffdd66" : "#88ff88";
            text = $"<color={color}>NVG電池: {percent}%</color>";
        }

        if (text == lastHudText)
            return;

        lastHudText = text;
        EffectedInfoTextProvider.Set(owner, text);
    }

    private bool TryGetActiveOwner(out Player owner)
    {
        owner = null!;
        if (activeOwnerNetId == 0)
            return false;

        Player? found = Player.Get(activeOwnerNetId);
        if (found == null || !found.IsSafePlayer())
            return false;

        owner = found;
        return true;
    }
}
