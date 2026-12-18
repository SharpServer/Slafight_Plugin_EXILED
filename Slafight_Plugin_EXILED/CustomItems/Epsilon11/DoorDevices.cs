using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features.Doors;
using Exiled.API.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using DoorVariant = Interactables.Interobjects.DoorUtils.DoorVariant;

namespace Slafight_Plugin_EXILED.CustomItems.Epsilon11;

public abstract class DoorDevice : FieldDevice
{
    protected override int Charges => 2;

    // 名前付きの特殊扉、チェックポイント、既存の封鎖には介入しない。
    protected static bool Eligible(Door door) =>
        door is BreakableDoor { IsDestroyed: false, IsLocked: false, IsBreakable: true } &&
        !door.IsPartOfCheckpoint && !door.IsKeycardDoor &&
        door.Type is DoorType.EntranceDoor or DoorType.LightContainmentDoor or DoorType.HeavyContainmentDoor;

    protected static SchematicObject Mount(string model, Door door, Player player, float height)
    {
        Vector3 front = door.Base.transform.forward;
        if (Vector3.Dot(player.Position - door.Position, front) < 0f) front = -front;
        return ObjectSpawner.SpawnSchematic(model, door.Position + Vector3.up * height + front * 0.19f,
            Quaternion.LookRotation(-front));
    }

    protected static Door Aim(Player player)
    {
        Transform view = player.CameraTransform;
        if (Physics.Raycast(view.position, view.forward, out RaycastHit hit, 3f, WorldMask, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<DoorVariant>() is { } door)
            return Door.Get(door);
        return null;
    }
}

public sealed class Breach : DoorDevice
{
    public override string Name => "BREACH";
    protected override float HalfHeight => 0.107f;
    public override string Description => "閉じた通常扉を狙って使用。3秒後に扉だけを破壊する。2回分。";
    protected override Color PickupLightColor => new(1f, 0.4f, 0.08f);
    private static readonly HashSet<uint> Pending = [];

    protected override bool Activate(Player player)
    {
        if (Aim(player) is not BreakableDoor door || !Eligible(door) || !door.IsFullyClosed)
        {
            Notice(player, "3m以内の閉じた通常扉を狙ってください");
            return false;
        }
        uint id = door.Base.netId;
        if (Pending.Contains(id)) return false;
        var charge = Mount(PickupSchematicName, door, player, 1.2f);
        if (charge == null) return false;
        Pending.Add(id);
        bool cleared = false;
        void Clear()
        {
            if (cleared) return;
            cleared = true;
            Pending.Remove(id);
            if (charge != null) charge.Destroy();
        }
        var scope = RoundScope.Current;
        scope.OnEnd(Clear);
        scope.Delay(3f, () =>
        {
            bool intact = charge != null;
            Clear();
            if (intact && door.Base != null && door.Base.netId == id && Eligible(door)) door.Break();
        });
        Notice(player, "装着完了  •  3秒後に破砕");
        return true;
    }
}

public sealed class Lockdown : DoorDevice
{
    public override string Name => "LOCKDOWN";
    protected override float HalfHeight => 0.062f;
    public override string Description => "現在の部屋の通常扉を8秒間封鎖する。2回分。";
    private const DoorLockType Lock = DoorLockType.Isolation;

    protected override bool Activate(Player player)
    {
        if (player.CurrentRoom is not { } room) return false;
        int count = 0;
        foreach (Door door in room.Doors)
        {
            if (!Eligible(door)) continue;
            var beacon = Mount(PickupSchematicName, door, player, 2f);
            if (beacon == null) continue;
            count++;
            uint id = door.Base.netId;
            bool released = false;
            void Release()
            {
                if (released) return;
                released = true;
                if (door.Base != null && door.Base.netId == id && door.DoorLockType.HasFlag(Lock))
                    door.ChangeLock(Lock);
                if (beacon != null) beacon.Destroy();
            }
            RoundScope.Current.OnEnd(Release);
            RoundScope.Current.Delay(8f, Release);
            door.IsOpen = false;
            door.Lock(Lock);
        }
        Notice(player, count == 0 ? "封鎖できる通常扉がありません" : $"通常扉 {count} 枚を8秒間封鎖");
        return count > 0;
    }
}
