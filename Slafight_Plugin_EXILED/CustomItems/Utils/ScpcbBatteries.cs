using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using ExiledItem = Exiled.API.Features.Items.Item;
using ExiledRadio = Exiled.API.Features.Items.Radio;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public abstract class ScpcbBatteryBase : CustomUsableItem
{
    private const float HudInterval = 1f;
    private const float HudDisplaySeconds = 1.25f;
    private const float ResultDisplaySeconds = 2.5f;

    private int selectedTargetIndex;
    private float keepInfoUntil;
    private CoroutineHandle hudLoop;

    public override ItemType BaseType => ItemType.Medkit;
    protected override int MaximumUses => 1;
    protected override bool SuppressVanillaEffects => true;
    protected override bool PickupLightEnabled => true;

    protected virtual BatteryBehavior Behavior => BatteryBehavior.Recharge;
    protected virtual float RechargeAmount => 100f;
    protected virtual bool FullRecharge => true;
    protected virtual string ChargeLabel => FullRecharge ? "100%" : $"+{RechargeAmount:0}%";
    protected virtual string InertText => "この電池は電圧が合わず、NVG / S-Nav / Radio には使えません。";
    protected virtual string LethalText => "異常な電池が強烈な電流を放っています。";

    protected enum BatteryBehavior
    {
        Recharge,
        Inert,
        Lethal,
    }

    protected override void OnPickupCompleted(PlayerPickedUpItemEventArgs ev)
    {
        selectedTargetIndex = 0;
        base.OnPickupCompleted(ev);

        if (Behavior == BatteryBehavior.Lethal && Player.Get(ev.Player.ReferenceHub) is { } victim)
            ShockPlayer(victim);
    }

    protected override void OnSelected(PlayerChangedItemEventArgs ev)
    {
        base.OnSelected(ev);

        if (Player.Get(ev.Player.ReferenceHub) is not { } player || !player.IsSafePlayer())
            return;

        StartHudLoop(player);
        UpdateHud(player, force: false);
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
        if (Behavior != BatteryBehavior.Recharge || !ev.Throw)
            return;

        Player? player = Player.Get(ev.Player.ReferenceHub);
        if (player == null || !player.IsSafePlayer())
            return;

        ev.IsAllowed = false;
        CycleTarget(player);
    }

    protected override bool CanStartUse(PlayerUsingItemEventArgs ev)
    {
        if (!base.CanStartUse(ev))
            return false;

        Player? player = Player.Get(ev.Player.ReferenceHub);
        if (player == null || !player.IsSafePlayer())
            return false;

        return Behavior switch
        {
            BatteryBehavior.Recharge => GetSelectedTarget(player)?.CanRecharge == true,
            BatteryBehavior.Lethal => true,
            _ => false,
        };
    }

    protected override void OnUseStartDenied(PlayerUsingItemEventArgs ev)
    {
        if (Player.Get(ev.Player.ReferenceHub) is { } player && player.IsSafePlayer())
            ShowTemporary(player, BuildDeniedText(player));
    }

    protected override bool CanCompleteUse(PlayerItemUsageEffectsApplyingEventArgs ev)
    {
        if (!base.CanCompleteUse(ev))
            return false;

        Player? player = Player.Get(ev.Player.ReferenceHub);
        if (player == null || !player.IsSafePlayer())
            return false;

        return Behavior switch
        {
            BatteryBehavior.Recharge => GetSelectedTarget(player)?.CanRecharge == true,
            BatteryBehavior.Lethal => true,
            _ => false,
        };
    }

    protected override void OnUseCompletionDenied(PlayerItemUsageEffectsApplyingEventArgs ev)
    {
        if (Player.Get(ev.Player.ReferenceHub) is { } player && player.IsSafePlayer())
            ShowTemporary(player, BuildDeniedText(player));
    }

    protected override void OnCustomUse()
    {
        if (Owner is not { } player || !player.IsSafePlayer())
            return;

        if (Behavior == BatteryBehavior.Lethal)
        {
            ShockPlayer(player);
            return;
        }

        IRechargeableBatteryTarget? target = GetSelectedTarget(player);
        if (target == null || !target.CanRecharge)
            return;

        float before = target.Percent;
        target.Recharge(RechargeAmount, FullRecharge);
        float after = target.Percent;

        ShowTemporary(
            player,
            $"<size=24><color=#88ff88>{target.DisplayName}</color> を充電しました: {before:0}% -> {after:0}%</size>");
    }

    private void CycleTarget(Player player)
    {
        List<IRechargeableBatteryTarget> targets = BatteryRechargeTargets.Find(player, Serial);
        if (targets.Count == 0)
        {
            selectedTargetIndex = 0;
            UpdateHud(player, force: true);
            return;
        }

        selectedTargetIndex = (selectedTargetIndex + 1) % targets.Count;
        keepInfoUntil = 0f;
        UpdateHud(player, force: true);
    }

    private IRechargeableBatteryTarget? GetSelectedTarget(Player player)
    {
        List<IRechargeableBatteryTarget> targets = BatteryRechargeTargets.Find(player, Serial);
        if (targets.Count == 0)
            return null;

        selectedTargetIndex = Mathf.Clamp(selectedTargetIndex, 0, targets.Count - 1);
        return targets[selectedTargetIndex];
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
        while (true)
        {
            yield return Timing.WaitForSeconds(HudInterval);

            Player? player = Player.Get(netId);
            if (player == null || !player.IsSafePlayer() || !Check(player))
                break;

            UpdateHud(player, force: false);
        }

        hudLoop = default;
    }

    private void UpdateHud(Player player, bool force)
    {
        if (!force && Time.time < keepInfoUntil)
            return;

        player.ShowHint(BuildHudText(player), HudDisplaySeconds);
    }

    private string BuildHudText(Player player)
    {
        if (Behavior == BatteryBehavior.Inert)
            return $"<size=23><color=#ffd966>{Name}</color>\n<color=#aaaaaa>{InertText}</color></size>";

        if (Behavior == BatteryBehavior.Lethal)
            return $"<size=23><color=#ff5555>{Name}</color>\n<color=#ff7777>{LethalText}</color></size>";

        List<IRechargeableBatteryTarget> targets = BatteryRechargeTargets.Find(player, Serial);
        if (targets.Count == 0)
            return $"<size=23><color=#ffd966>{Name}</color>\n<color=#ff7777>充電可能な対象がありません</color></size>";

        IRechargeableBatteryTarget target = GetSelectedTarget(player)!;
        string stateColor = target.CanRecharge ? "#88ff88" : "#aaaaaa";
        string actionText = target.CanRecharge
            ? $"充電量: <color=#88ff88>{ChargeLabel}</color>"
            : "<color=#aaaaaa>満充電</color>";

        return
            $"<size=23><color=#ffd966>{Name}</color>\n" +
            $"対象: <color=#88ccff>{target.DisplayName}</color> <color=#aaaaaa>({target.Kind})</color>\n" +
            $"電池: <color={stateColor}>{target.Percent:0}%</color> / {actionText}\n" +
            "<color=#888888>Tキー (投擲): 対象切替 / 使用: 充電</color></size>";
    }

    private string BuildDeniedText(Player player)
    {
        if (Behavior == BatteryBehavior.Inert)
            return $"<size=23><color=#ff7777>{InertText}</color></size>";

        if (Behavior == BatteryBehavior.Lethal)
            return $"<size=23><color=#ff7777>{LethalText}</color></size>";

        IRechargeableBatteryTarget? target = GetSelectedTarget(player);
        return target == null
            ? "<size=23><color=#ff7777>充電可能な対象がありません</color></size>"
            : $"<size=23><color=#ff7777>{target.DisplayName} は既に満充電です</color></size>";
    }

    private void ShowTemporary(Player player, string text)
    {
        keepInfoUntil = Time.time + ResultDisplaySeconds;
        player.ShowHint(text, ResultDisplaySeconds);
    }

    private void ShockPlayer(Player player)
    {
        if (!player.IsSafePlayer() || !player.IsAlive)
            return;

        player.ShowHint($"<size=24><color=#ff5555>{Name}</color>\n<color=#ff7777>{LethalText}</color></size>", 2.5f);
        PlayerScope.Of(player).Delay(0.1f, target =>
        {
            if (!target.IsSafePlayer() || !target.IsAlive)
                return;

            SpeakerApi.Play(AudioPaths.System.PowerUp, $"BatteryStrange_{target.GetNetId()}", target.Position, destroyOnEnd: true, isSpatial: true, maxDistance: 8.5f, minDistance: 1.5f);
            target.ExplodeEffect(ProjectileType.FragGrenade);
            target.Vaporize();
            target.ShowHint("<color=red>うわあああああああああ...!!!\n<size=24>あなたは奇妙なバッテリーで感電死した!!!!!</size></color>", 5.5f);
        });
    }
}

public sealed class ScpcbBattery9V : ScpcbBatteryBase
{
    public override string Name => "9V Battery";
    public override string Description =>
        "小型の角形電池。Tキーで充電対象を選び、使用すると対象のバッテリーを満充電にする。";

    protected override string PickupSchematicName => "Battery9V";
    protected override Color PickupLightColor => Color.yellow;
}

public sealed class ScpcbBattery18V : ScpcbBatteryBase
{
    public override string Name => "18V Battery";
    public override string Description =>
        "高出力の角形電池。NVG、S-Nav、Radioには電圧が合わず、充電には使えない。";

    protected override BatteryBehavior Behavior => BatteryBehavior.Inert;
    protected override string PickupSchematicName => "Battery18V";
    protected override Color PickupLightColor => new(1f, 0.45f, 0f);
}

public sealed class ScpcbBatteryStrange : ScpcbBatteryBase
{
    public override string Name => "Strange Battery";
    public override string Description => "異常な電池。触れるだけで危険な電流を放つ。";

    protected override BatteryBehavior Behavior => BatteryBehavior.Lethal;
    protected override string PickupSchematicName => "BatteryStrange";
    protected override bool PickupLightEnabled => false;
}

public interface IRechargeableBatteryTarget
{
    string Kind { get; }
    string DisplayName { get; }
    float Percent { get; }
    bool CanRecharge { get; }
    void Recharge(float amount, bool fullRecharge);
}

public static class BatteryRechargeTargets
{
    public static List<IRechargeableBatteryTarget> Find(Player player, ushort sourceSerial)
    {
        var targets = new List<IRechargeableBatteryTarget>();

        foreach (ExiledItem item in player.Items.ToList())
        {
            if (item == null || item.Serial == sourceSerial)
                continue;

            CustomItem? custom = CustomItem.Of(item.Serial);
            if (custom is CustomNvg nvg && !nvg.IsInfiniteBattery)
            {
                targets.Add(new NvgBatteryTarget(nvg));
                continue;
            }

            if (item is ExiledRadio radio)
            {
                if (custom is SNAV300 snav)
                    targets.Add(new RadioBatteryTarget(radio, snav.Name, "S-Nav"));
                else if (custom == null)
                    targets.Add(new RadioBatteryTarget(radio, "Radio", "Radio"));
            }
        }

        return targets;
    }

    private sealed class NvgBatteryTarget(CustomNvg nvg) : IRechargeableBatteryTarget
    {
        public string Kind => "NVG";
        public string DisplayName => nvg.Name;
        public float Percent => nvg.Battery;
        public bool CanRecharge => !nvg.IsInfiniteBattery && nvg.Battery < CustomNvg.MaxBattery;

        public void Recharge(float amount, bool fullRecharge)
            => nvg.SetBattery(fullRecharge ? CustomNvg.MaxBattery : nvg.Battery + amount);
    }

    private sealed class RadioBatteryTarget(ExiledRadio item, string displayName, string kind) : IRechargeableBatteryTarget
    {
        public string Kind { get; } = kind;
        public string DisplayName { get; } = displayName;
        public float Percent => item.BatteryLevel;
        public bool CanRecharge => item.BatteryLevel < 100;

        public void Recharge(float amount, bool fullRecharge)
        {
            int next = fullRecharge ? 100 : Mathf.Clamp(Mathf.RoundToInt(item.BatteryLevel + amount), 0, 100);
            item.BatteryLevel = (byte)next;
        }
    }
}
