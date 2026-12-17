using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.API.Features.Pickups;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using InventorySystem.Items.ThrowableProjectiles;
using InventorySystem.Items.Usables.Scp244;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

public sealed class CoolingGasGrenade : CustomItem
{
    protected override string PickupSchematicName => "Item_CoolingGasGrenade";
    protected override bool UseSchematicPickupProxy => true;
    protected override bool ForcePickupUprightOnLanding => true;
    private const float FogDuration = 20f;
    private static readonly HashSet<Scp244Pickup> ActiveVases = new();
    private ushort projectileSerial;
    public override string Name => "強化冷却ガスグレネード";
    public override string Description => "着弾地点に20秒間冷却霧を展開し、直撃した生物型SCPを50秒間極度に冷却する。";
    public override ItemType BaseType => ItemType.GrenadeFlash;
    public override bool IgnoreCategoryLimits => true;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.5f, 0.85f, 1f);
    protected override void RegisterEvents() { MapHandlers.ExplodingGrenade += Explode; base.RegisterEvents(); }
    protected override void UnregisterEvents() { MapHandlers.ExplodingGrenade -= Explode; base.UnregisterEvents(); }
    protected override void OnTrackingStopped() { projectileSerial = 0; base.OnTrackingStopped(); }
    protected override void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
    {
        projectileSerial = ev.Projectile?.Serial ?? Serial;
        ImpactFuse.Attach(ev.Projectile?.Base as TimeGrenade);
    }
    private void Explode(ExplodingGrenadeEventArgs ev)
    {
        if (ev.Projectile == null || (!Check(ev.Projectile.Serial) && ev.Projectile.Serial != projectileSerial)) return;
        ev.TargetsToAffect.Clear();
        Vector3 point = ev.Projectile.Position;
        foreach (Player player in Player.List.ToArray())
            if (player.IsSafePlayer() && player.IsAlive && player.Role.Type is RoleTypeId.Scp049 or RoleTypeId.Scp0492 or RoleTypeId.Scp939 or RoleTypeId.Scp3114 && Vector3.Distance(player.Position, point) <= 1.2f)
                player.EnableEffect(EffectType.Hypothermia, byte.MaxValue, 50f);
        foreach (float x in new[] { -0.6f, 0.6f })
        foreach (float z in new[] { -0.6f, 0.6f })
        {
            Pickup pickup = Exiled.API.Features.Pickups.Pickup.CreateAndSpawn(x == z ? ItemType.SCP244a : ItemType.SCP244b, point + new Vector3(x, 0, z), Quaternion.identity);
            if (pickup == null) continue;
            if (pickup.Cast<Scp244Pickup>() is not { } vase) { pickup.Destroy(); continue; }
            vase.IsLocked = true;
            vase.Rigidbody.isKinematic = true;
            vase.State = Scp244State.Active;
            ActiveVases.Add(vase);
            RoundScope.Current.Delay(FogDuration, () =>
            {
                if (ActiveVases.Remove(vase) && vase.Base != null) vase.State = Scp244State.Destroyed;
            });
        }
        RoundScope.Current.OnEnd(Clear);
    }
    internal static void SpawnAtArmory()
    {
        Clear();
        Door door = Door.Get(DoorType.HczArmory);
        if (door != null) Spawn<CoolingGasGrenade>(door.Position + Vector3.up * 0.25f);
    }
    private static void Clear()
    {
        foreach (Scp244Pickup vase in ActiveVases.ToArray())
            if (vase.Base != null) vase.Destroy();
        ActiveVases.Clear();
    }
}

public sealed class CoolingGasGrenadeRoundHandler : EventHandlerBase
{
    public override void OnServerWaitingForPlayers() => CoolingGasGrenade.SpawnAtArmory();
}
