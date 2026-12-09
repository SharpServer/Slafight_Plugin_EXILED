using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// 機動部隊 Omega-7 "Pandora's Box" が携行する SCP-076-2 抑止起爆装置です。
/// </summary>
public sealed class PandraBreaker : CustomItem
{
    private const float CooldownSeconds = 60f;
    private float nextUseAt;

    public override string Name => "Pandora's Breaker";
    public override string Description => "反乱状態の SCP-076-2 に埋め込まれた抑止爆弾を遠隔起爆する装置。";
    public override ItemType BaseType => ItemType.Coin;
    public override Rarity Rarity => Rarity.Epic;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.red;

    protected override void RegisterEvents()
    {
        PlayerHandlers.FlippingCoin += OnFlippingCoin;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.FlippingCoin -= OnFlippingCoin;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        nextUseAt = 0f;
        base.OnTrackingStopped();
    }

    private void OnFlippingCoin(FlippingCoinEventArgs ev)
    {
        if (ev?.Player == null || !Check(ev.Player) || !ev.Player.IsSafePlayer())
            return;

        if (Time.time < nextUseAt)
        {
            float remain = Mathf.Ceil(nextUseAt - Time.time);
            ev.Player.ShowHint($"<size=22><color=#ffaa66>装置は再充電中です (残り {remain:0} 秒)</color></size>", 2.5f);
            return;
        }

        if (Scp076.TryTriggerRemoteDetonation(ev.Player, out string message))
        {
            nextUseAt = Time.time + CooldownSeconds;
            ev.Player.ShowHint($"<size=24><color=#ff5555>{message}</color></size>", 4f);
            return;
        }

        ev.Player.ShowHint($"<size=22><color=#ffdd88>{message}</color></size>", 3f);
    }
}
