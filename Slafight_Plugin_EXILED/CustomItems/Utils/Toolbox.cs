using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// 作業（ドア破壊/修理・発電機強制解錠）とメンテナンスロックを切り替えられる工具箱。
/// 1 シリアル = 1 インスタンスでモードとクールダウンを管理します。
/// </summary>
public sealed class Toolbox : CustomItem
{
    private const float CooldownSeconds = 60f;
    private const float RepairRange = 3f;
    private const float MaintenanceLockDuration = 30f;
    private const float HudInterval = 1f;

    public enum UtilType
    {
        Work,
        MaintenanceLock,
    }

    private UtilType selectedMode = UtilType.Work;
    private float cooldownUntil;
    private CoroutineHandle hudLoop;

    public override string Name => "Toolbox";
    public override string Description => "様々な作業を行うことができる便利な工具箱。\nTキーで使う機能を切り替えられる。";
    public override ItemType BaseType => ItemType.Coin;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.yellow;
    protected override string PickupSchematicName => "ToolboxModel";

    public UtilType SelectedMode => selectedMode;
    public float RemainingCooldown => Mathf.Max(0f, cooldownUntil - Time.time);
    public bool IsOnCooldown => RemainingCooldown > 0f;

    protected override void RegisterEvents()
    {
        PlayerHandlers.InteractingDoor += OnInteractingDoor;
        PlayerHandlers.UnlockingGenerator += OnUnlockingGenerator;
        PlayerHandlers.FlippingCoin += OnFlippingCoin;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.InteractingDoor -= OnInteractingDoor;
        PlayerHandlers.UnlockingGenerator -= OnUnlockingGenerator;
        PlayerHandlers.FlippingCoin -= OnFlippingCoin;
        base.UnregisterEvents();
    }

    protected override void OnSelected(PlayerChangedItemEventArgs ev)
    {
        base.OnSelected(ev);

        if (Player.Get(ev.Player.ReferenceHub) is not { } player || !player.IsSafePlayer())
            return;

        StartHudLoop(player);
    }

    protected override void OnDeselected(PlayerChangedItemEventArgs ev)
    {
        StopHudLoop();
        base.OnDeselected(ev);
    }

    protected override void OnTrackingStopped()
    {
        StopHudLoop();
        base.OnTrackingStopped();
    }

    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev)
    {
        if (!ev.Throw)
            return;

        Player? player = Player.Get(ev.Player.ReferenceHub);
        if (player == null || !player.IsSafePlayer())
            return;

        ev.IsAllowed = false;
        selectedMode = selectedMode == UtilType.Work ? UtilType.MaintenanceLock : UtilType.Work;
        ShowModeHint(player);
    }

    private void OnInteractingDoor(InteractingDoorEventArgs ev)
    {
        if (ev?.Player == null || !Check(ev.Player) || IsOnCooldown || ev.Door == null)
            return;

        if (selectedMode == UtilType.Work)
        {
            if (ev.Door is not BreakableDoor breakableDoor || breakableDoor.IsDestroyed || breakableDoor.IsLocked)
                return;

            if (!breakableDoor.Break())
                return;

            StartCooldown(ev.Player);
            return;
        }

        if (ev.Door.IsLocked)
            return;

        Door targetDoor = ev.Door;
        targetDoor.IsOpen = false;
        RoundScope.Current.Track(Timing.CallDelayed(0.5f, () =>
        {
            if (targetDoor?.Base != null)
                targetDoor.Lock(MaintenanceLockDuration, DoorLockType.Lockdown079);
        }));
        StartCooldown(ev.Player);
    }

    private void OnFlippingCoin(FlippingCoinEventArgs ev)
    {
        if (ev?.Player == null || !Check(ev.Player) || IsOnCooldown)
            return;

        if (selectedMode != UtilType.Work)
            return;

        Vector3 origin = ev.Player.Position;
        BreakableDoor? brokenDoor = Door.List
            .OfType<BreakableDoor>()
            .Where(d => d.IsDestroyed && Vector3.Distance(d.Position, origin) <= RepairRange)
            .OrderBy(d => Vector3.Distance(d.Position, origin))
            .FirstOrDefault();

        if (brokenDoor == null)
            return;

        brokenDoor.Repair();
        StartCooldown(ev.Player);
    }

    private void OnUnlockingGenerator(UnlockingGeneratorEventArgs ev)
    {
        if (ev?.Player == null || !Check(ev.Player) || IsOnCooldown)
            return;

        if (selectedMode != UtilType.Work)
            return;

        ev.IsAllowed = true;
        ev.Generator.State = GeneratorState.Unlocked;
        ev.Generator.IsUnlocked = true;
        StartCooldown(ev.Player);
    }

    private void StartCooldown(Player player)
    {
        cooldownUntil = Time.time + CooldownSeconds;
        ShowModeHint(player);
    }

    private void StartHudLoop(Player player)
    {
        StopHudLoop();
        uint netId = player.GetNetId();
        hudLoop = RoundScope.Current.Track(Timing.RunCoroutine(HudLoop(netId)));
    }

    private void StopHudLoop()
    {
        if (hudLoop.IsRunning)
            Timing.KillCoroutines(hudLoop);
        hudLoop = default;
    }

    private IEnumerator<float> HudLoop(uint netId)
    {
        // SelectedHint が流れ切った後にモード表示ループへ切り替える。
        yield return Timing.WaitForSeconds(SelectedHintDuration);

        while (true)
        {
            if (Round.IsLobby)
                break;

            Player? player = Player.Get(netId);
            if (player == null || !player.IsSafePlayer() || !Check(player))
                break;

            ShowModeHint(player);
            yield return Timing.WaitForSeconds(HudInterval);
        }

        hudLoop = default;
    }

    private void ShowModeHint(Player player)
    {
        string cooldownText = IsOnCooldown ? $"\n<color=#ffdd66>(クールダウン中：{Mathf.CeilToInt(RemainingCooldown)}秒)</color>" : string.Empty;
        player.ShowHint(
            $"<size=24>現在選択されている機能：{GetModeTitle(selectedMode)}</size>\n" +
            $"<size=21>{GetModeDescription(selectedMode)}{cooldownText}</size>",
            1.2f);
    }

    private static string GetModeTitle(UtilType mode) => mode switch
    {
        UtilType.Work => "作業",
        UtilType.MaintenanceLock => "メンテナンスロック",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static string GetModeDescription(UtilType mode) => mode switch
    {
        UtilType.Work => "ドアに向かってインタラクトで破壊、近くでコイン使用で破壊済みドアを修理。\n発電機にインタラクトで強制解錠。",
        UtilType.MaintenanceLock => "ドアに向かってインタラクトで閉扉し、30秒間メンテナンスロックする。",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };
}
