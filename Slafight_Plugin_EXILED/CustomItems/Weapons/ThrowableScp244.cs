using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Exiled.API.Features.Pickups;
using Exiled.API.Features.Pickups.Projectiles;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using InventorySystem.Items.Usables.Scp244;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using Random = UnityEngine.Random;
using MapHandlers = Exiled.Events.Handlers.Map;
using ExiledPickup = Exiled.API.Features.Pickups.Pickup;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

public sealed class ThrowableScp244 : CustomItem
{
    private static readonly Dictionary<ushort, Scp244Pickup> TrackedPickups = new();
    private static readonly Dictionary<ushort, CoroutineHandle> TrackedCoroutines = new();
    private static readonly HashSet<Scp244Pickup> ActivePickups = new();

    public override string Name => "SCP-244 (投擲)";
    public override string Description => "投擲して使用することができるSCP-244";
    public override ItemType BaseType => ItemType.GrenadeFlash;
    public override bool IgnoreCategoryLimits => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.yellow;

    protected override void RegisterEvents()
    {
        MapHandlers.ExplodingGrenade += OnExploding;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        // 投擲物は爆発時に破棄されこのインスタンスの追跡も終わるが、起動した SCP-244 は 5 秒間残す必要がある。
        // 共有状態の片付けはラウンド終了 (RoundScope.OnEnd) と待機開始時に任せる。
        MapHandlers.ExplodingGrenade -= OnExploding;
        base.UnregisterEvents();
    }

    internal static void SpawnAtArmory()
    {
        ClearTrackedProjectiles(destroyPickups: true);
        Door armoryDoor = Door.Get(DoorType.HczArmory);
        if (armoryDoor != null)
            CustomItem.Spawn<ThrowableScp244>(armoryDoor.Position + Vector3.up * 0.25f);
    }

    protected override void OnProjectileThrown(LabApi.Events.Arguments.PlayerEvents.PlayerThrewProjectileEventArgs ev)
    {
        Projectile projectile = (Projectile)ExiledPickup.Get(ev.Projectile?.Base);
        if (projectile == null || !Check(ev.ThrowableItem.Serial)) return;

        Vector3 spawnPosition = projectile.Position + projectile.Transform.forward * 0.5f;
        ItemType type = Random.Range(0, 2) == 0 ? ItemType.SCP244a : ItemType.SCP244b;
        ExiledPickup pickup = ExiledPickup.CreateAndSpawn(type, spawnPosition, projectile.Transform.rotation);
        if (pickup == null) return;

        pickup.Transform.SetParent(projectile.Transform);
        pickup.Transform.localPosition = Vector3.zero;
        pickup.Transform.localRotation = Quaternion.identity;
        pickup.Rigidbody.isKinematic = true;

        Scp244Pickup scp244 = pickup.Cast<Scp244Pickup>();
        if (scp244 == null)
        {
            pickup.Destroy();
            return;
        }

        ushort serial = projectile.Serial;
        TrackedPickups[serial] = scp244;
        ActivePickups.Add(scp244);
        CoroutineHandle handle = RoundScope.Current.Track(Timing.RunCoroutine(TrackPickup(serial)));
        TrackedCoroutines[serial] = handle;
        RoundScope.Current.OnEnd(() => ClearTrackedProjectiles(destroyPickups: true));
    }

    private static IEnumerator<float> TrackPickup(ushort projectileSerial)
    {
        while (TrackedPickups.TryGetValue(projectileSerial, out Scp244Pickup pickup) && pickup != null)
        {
            Projectile projectile = ExiledPickup.Get(projectileSerial) as Projectile;
            if (projectile == null) yield break;

            pickup.Position = Vector3.Lerp(pickup.Position, projectile.Position, Time.deltaTime * 60f);
            pickup.Rotation = Quaternion.Slerp(pickup.Rotation, projectile.Rotation, Time.deltaTime * 60f);
            yield return Timing.WaitForOneFrame;
        }
    }

    private void OnExploding(ExplodingGrenadeEventArgs ev)
    {
        if (ev.Projectile == null) return;
        ushort serial = ev.Projectile.Serial;
        if (!TrackedPickups.TryGetValue(serial, out Scp244Pickup pickup)) return;

        if (TrackedCoroutines.TryGetValue(serial, out CoroutineHandle handle))
        {
            Timing.KillCoroutines(handle);
            TrackedCoroutines.Remove(serial);
        }

        ev.TargetsToAffect.Clear();
        pickup.Transform.SetParent(null);
        pickup.Position = ev.Projectile.Position;
        pickup.Rigidbody.isKinematic = false;
        pickup.State = Scp244State.Active;
        TrackedPickups.Remove(serial);

        RoundScope.Current.Delay(5f, () =>
        {
            if (pickup != null) pickup.State = Scp244State.Destroyed;
            ActivePickups.Remove(pickup);
        });
    }

    private static void ClearTrackedProjectiles(bool destroyPickups)
    {
        foreach (CoroutineHandle handle in TrackedCoroutines.Values)
            Timing.KillCoroutines(handle);
        TrackedCoroutines.Clear();

        if (destroyPickups)
        {
            foreach (Scp244Pickup pickup in ActivePickups)
            {
                try
                {
                    if (pickup != null) pickup.Destroy();
                }
                catch
                {
                    // ラウンド終了時に既に破棄されている場合は何もしない。
                }
            }
        }

        ActivePickups.Clear();
        TrackedPickups.Clear();
    }
}

/// <summary>SCP-244 投擲物と HCZ 武器庫の配置をラウンド開始時に管理します。</summary>
public sealed class ThrowableScp244RoundHandler : EventHandlerBase
{
    public override void OnServerWaitingForPlayers() => ThrowableScp244.SpawnAtArmory();
}
