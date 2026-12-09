using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// ほとんどが不発（ダミー）だが、ごく稀（1/11）に本物の爆発を起こす訓練用グレネードです。
/// </summary>
public sealed class FakeGrenade : CustomItem
{
    private const float FuseSeconds = 0.5f;
    private const int LiveExplosionDenominator = 11;

    private ushort thrownProjectileSerial;

    public override string Name => "訓練用グレネード";
    public override string Description => "演習用のダミー手榴弾。滅多に爆発しないが、ごく稀に実弾が紛れている。";
    public override ItemType BaseType => ItemType.GrenadeHE;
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
            grenade.FuseTime = FuseSeconds;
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

        // 1/11 の確率だけ本物としてそのまま炸裂させる。
        if (Random.Range(0, LiveExplosionDenominator) == 0)
            return;

        ev.TargetsToAffect.Clear();
    }
}
