using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// SCP-076-2 が携行する黒曜石の槍です。
/// </summary>
public sealed class Spear : CustomItem
{
    public const float BaseDamage = 50f;

    public override string Name => "槍";
    public override string Description => "SCP-076-2 が具現化する近接用の槍。安定した威力で敵を切り裂く。";
    public override ItemType BaseType => ItemType.Jailbird;
    public override Rarity Rarity => Rarity.Rare;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.red;

    protected override void OnHurtingPlayer(PlayerHurtingEventArgs ev)
    {
        if (ev.DamageHandler is StandardDamageHandler standard)
            standard.Damage = BaseDamage;

        base.OnHurtingPlayer(ev);
    }
}
