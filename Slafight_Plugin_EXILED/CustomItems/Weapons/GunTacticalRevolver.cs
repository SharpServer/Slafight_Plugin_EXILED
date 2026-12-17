using CustomPlayerEffects;
using Exiled.API.Features;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// ヘッドショットで脳震盪を与え、リロード時に銃器操作性を高める戦術リボルバーです。
/// </summary>
public sealed class GunTacticalRevolver : CustomFirearm
{
    public override string Name => "Tactical Revolver";
    public override string Description =>
        "戦術仕様に調整された大口径リボルバー。\nヘッドショットで強い脳震盪を与え、リロード完了時に一時的な集中バフを得る。";
    public override ItemType BaseType => ItemType.GunRevolver;
    public override Rarity Rarity => Rarity.Rare;

    protected override float? Damage => 52f;
    protected override int? MagazineCapacity => 6;

    protected override void OnHurtingPlayer(PlayerHurtingEventArgs ev)
    {
        if (ev.DamageHandler is StandardDamageHandler { Hitbox: HitboxType.Headshot }
            && Player.Get(ev.Player?.ReferenceHub) is { } victim
            && victim.IsSafePlayer())
        {
            victim.EnableEffect<Concussed>(255, 6f);
        }

        base.OnHurtingPlayer(ev);
    }

    protected override void OnReloadCompleted(PlayerReloadedWeaponEventArgs ev)
    {
        if (Owner is { } owner && owner.IsSafePlayer())
            owner.EnableEffect<Scp1853>(2, 10f);

        base.OnReloadCompleted(ev);
    }
}
