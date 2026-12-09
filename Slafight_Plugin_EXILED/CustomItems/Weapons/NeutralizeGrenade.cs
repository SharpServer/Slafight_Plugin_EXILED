using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

public sealed class NeutralizeGrenade : CustomItem
{
    private ushort thrownProjectileSerial;

    public override string Name => "対反ミーム無力化グレネード";
    public override string Description => "反ミーム存在及びその影響を受けた者を一時的に無力化し、ダメージを与える。";
    public override ItemType BaseType => ItemType.GrenadeHE;
    public override bool IgnoreCategoryLimits => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => CustomColor.Purple.ToUnityColor();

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
        if (Exiled.API.Features.Items.Item.Get(ev.ThrowableItem.Serial) is ExplosiveGrenade eg)
            eg.FuseTime = 0.5f;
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

        var fifthists = ev.TargetsToAffect
            .Where(player => player.IsSafePlayer() && (player.IsInTeam<FifthistTeam>() || CustomRole.Is<Scp3005>(player)))
            .ToList();

        ev.TargetsToAffect.Clear();

        foreach (var player in fifthists)
        {
            player.EnableEffect(EffectType.SinkHole, 55, 20f);
#if SCPSL_15
            DamageType explosionType = DamageType.ExplosionGrenade;
#else
            DamageType explosionType = DamageType.Explosion;
#endif
            if (player.IsInTeam<FifthistTeam>())
                player.Hurt(25f, explosionType);
            else
                player.Hurt(5000f, explosionType);

            ev.Player?.ShowHitMarker();
        }
    }
}
