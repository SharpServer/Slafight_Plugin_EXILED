using Exiled.Events.EventArgs.Item;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;

using ItemHandlers = Exiled.Events.Handlers.Item;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// SCP-076-2 が生成する重戦斧です。高い一撃火力と引き換えに振り直しクールダウンを持ちます。
/// </summary>
public sealed class BattleAxe : CustomItem
{
    public const float BaseDamage = 140f;
    public const float SwingCooldownSeconds = 4f;

    private float nextSwingAllowedAt;

    public override string Name => "バトルアックス";
    public override string Description => $"一撃で重傷を与える巨大な戦斧（攻撃間隔 {SwingCooldownSeconds:0} 秒）。";
    public override ItemType BaseType => ItemType.Jailbird;
    public override Rarity Rarity => Rarity.Epic;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.red;

    protected override void RegisterEvents()
    {
        ItemHandlers.Swinging += OnSwinging;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        ItemHandlers.Swinging -= OnSwinging;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        nextSwingAllowedAt = 0f;
        base.OnTrackingStopped();
    }

    private void OnSwinging(SwingingEventArgs ev)
    {
        if (ev.Item == null || !Check(ev.Item.Serial))
            return;

        if (Time.time < nextSwingAllowedAt)
        {
            ev.IsAllowed = false;
            return;
        }

        nextSwingAllowedAt = Time.time + SwingCooldownSeconds;
    }

    protected override void OnHurtingPlayer(PlayerHurtingEventArgs ev)
    {
        if (ev.DamageHandler is StandardDamageHandler standard)
            standard.Damage = BaseDamage;

        base.OnHurtingPlayer(ev);
    }
}
