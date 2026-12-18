using System.Collections.Generic;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items.ThrowableProjectiles;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using ProjectMER.Features.Objects;
using ProjectMER.Features;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using MapEvents = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Epsilon11;

public sealed class Firefly : CustomItem
{
    public override string Name => "FIREFLY";
    public override string Description => "投げて設置。30秒間、半径12m以内の敵の数だけを投擲者に通知する。";
    public override ItemType BaseType => ItemType.GrenadeFlash;
    public override bool IgnoreCategoryLimits => true;
    protected override string PickupSchematicName => "E11_FIREFLY";
    protected override bool UseSchematicPickupProxy => true;
    protected override bool UseSchematicPickupInteractable => true;
    protected override Vector3 PickupSchematicOffset => Vector3.up * 0.143f;
    protected override bool ForcePickupUprightOnLanding => true;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.53f, 1f, 0.25f);

    private ushort projectile;
    private Player scout;
    private int life;

    protected override void RegisterEvents() => MapEvents.ExplodingGrenade += Deploy;
    protected override void UnregisterEvents() => MapEvents.ExplodingGrenade -= Deploy;

    protected override void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
    {
        projectile = ev.Projectile?.Serial ?? Serial;
        scout = Player.Get(ev.Player.ReferenceHub);
        life = scout.LifeIdentifier;
        ImpactFuse.Attach(ev.Projectile?.Base as TimeGrenade);
    }

    private void Deploy(ExplodingGrenadeEventArgs ev)
    {
        if (projectile == 0 || ev.Projectile?.Serial != projectile) return;
        projectile = 0;
        ev.TargetsToAffect.Clear();
        Vector3 point = ev.Projectile.Position;
        if (Physics.Raycast(point + Vector3.up * 0.1f, Vector3.down, out RaycastHit floor, 4f,
                LayerMask.GetMask("Default"), QueryTriggerInteraction.Ignore))
            point = floor.point + Vector3.up * 0.143f;
        if (!ObjectSpawner.TrySpawnSchematic(PickupSchematicName, point, Quaternion.identity, out var sensor)) return;
        var scope = RoundScope.Current;
        scope.OnEnd(() => { if (sensor != null) sensor.Destroy(); });
        scope.Track(Timing.RunCoroutine(Scan(sensor, scout, life, point)));
    }

    private static IEnumerator<float> Scan(SchematicObject sensor, Player owner, int lifeId, Vector3 point)
    {
        float end = Time.time + 30f;
        while (sensor != null && Time.time < end && owner.IsSafePlayer() && owner.IsAlive && owner.LifeIdentifier == lifeId)
        {
            int count = 0;
            foreach (Player other in Player.List)
                if (other.IsSafePlayer() && other.IsAlive && owner.IsEnemyOf(other) &&
                    (other.Position - point).sqrMagnitude <= 144f) count++;
            owner.ShowHint($"<size=22><color=#acff58>FIREFLY</color>  敵 {count}  /  残り {Mathf.CeilToInt(end - Time.time)} 秒</size>", 2f);
            yield return Timing.WaitForSeconds(2f);
        }
        if (sensor != null) sensor.Destroy();
    }
}
