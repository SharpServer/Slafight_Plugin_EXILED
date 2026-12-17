using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 機動部隊 Nu-7 の指揮官が運用するバトルライフルです。
/// </summary>
public sealed class GunN7Sledge : CustomFirearm
{
    private const float ScpDamageMultiplier = 1.15f;

    public override string Name => "MTF-N7-BR \"Sledge\"";
    public override string Description =>
        "Nu-7 指揮官のバトルライフル。一発が重い。\n" +
        "SCP へのダメージ ×1.15。";
    public override ItemType BaseType => ItemType.GunE11SR;
    public override Rarity Rarity => Rarity.Rare;
    protected override Vector3 PickupScale => new(1.05f, 1.05f, 1.15f);
    protected override float? Damage => 32f;
    protected override int? MagazineCapacity => 30;

    protected override void OnHurtingPlayer(PlayerHurtingEventArgs ev)
    {
        if (ev.DamageHandler is StandardDamageHandler standard &&
            HammerDownTargets.IsHostileScp(ev.Player?.ReferenceHub))
        {
            standard.Damage *= ScpDamageMultiplier;
        }

        base.OnHurtingPlayer(ev);
    }
}
