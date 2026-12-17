using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;
using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 機動部隊 Nu-7 の粘着フォーム弾です。範囲内の SCP の足を一時的に鈍らせます。
/// </summary>
public sealed class TongsGrenade : CustomItem
{
    private const float FuseTime = 1f;
    private const byte SlownessIntensity = 30;
    private const float SlownessDuration = 3f;

    private ushort thrownProjectileSerial;

    public override string Name => "N7-G \"Tongs\"";
    public override string Description =>
        "瞬時に硬化する粘着フォームを撒き散らす Nu-7 の制圧弾。\n" +
        "範囲内の SCP を 3 秒間 30% 減速させる。爆発ダメージはない。";
    public override ItemType BaseType => ItemType.GrenadeHE;
    public override Rarity Rarity => Rarity.Uncommon;
    public override bool IgnoreCategoryLimits => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.gray;

    protected override void RegisterEvents()
    {
        MapHandlers.ExplodingGrenade += OnExploding;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        MapHandlers.ExplodingGrenade -= OnExploding;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        thrownProjectileSerial = 0;
        base.OnTrackingStopped();
    }

    protected override void OnProjectileThrowStarting(PlayerThrowingProjectileEventArgs ev)
    {
        if (Exiled.API.Features.Items.Item.Get(ev.ThrowableItem.Serial) is ExplosiveGrenade grenade)
            grenade.FuseTime = FuseTime;
    }

    protected override void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
    {
        thrownProjectileSerial = ev.Projectile?.Serial ?? Serial;
    }

    private void OnExploding(ExplodingGrenadeEventArgs ev)
    {
        if (ev.Projectile == null)
            return;

        ushort projectileSerial = ev.Projectile.Serial;
        if (!Check(projectileSerial) && (thrownProjectileSerial == 0 || projectileSerial != thrownProjectileSerial))
            return;

        var scps = ev.TargetsToAffect.Where(HammerDownTargets.IsHostileScp).ToList();

        // 爆発としての被害は誰にも与えない。
        ev.TargetsToAffect.Clear();

        foreach (var scp in scps)
            scp.EnableEffect(EffectType.Slowness, SlownessIntensity, SlownessDuration);

        if (scps.Count > 0)
            ev.Player?.ShowHitMarker();
    }
}
