using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 機動部隊 Nu-7 の向こう鎚 (Striker) が運用するショットガンです。
/// </summary>
public sealed class GunN7Maul : CustomFirearm
{
    private const float ScpDamageMultiplier = 1.15f;

    public override string Name => "MTF-N7-SG \"Maul\"";
    public override string Description =>
        "Nu-7 の近接制圧用ショットガン。\n" +
        "SCP へのダメージ ×1.15。";
    public override ItemType BaseType => ItemType.GunShotgun;
    public override Rarity Rarity => Rarity.Uncommon;
    protected override Vector3 PickupScale => new(1.05f, 1.1f, 1.1f);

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
