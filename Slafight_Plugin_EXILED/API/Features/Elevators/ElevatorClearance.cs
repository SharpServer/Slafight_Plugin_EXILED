using Interactables.Interobjects;
using PlayerRoles.FirstPersonControl;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>乗っている人が地形に押し出されずに動ける距離を調べます。</summary>
/// <remarks>
/// かごは壁も床も素通りするが、乗っている人の当たり判定は残る。天井などを突き抜けるとかごの外へ押し出され、
/// そのまま地形の裏へ落ちてしまう。クライアントも自分で同じ計算をするので、サーバーだけ当たり判定を切っても防げない。
/// </remarks>
internal static class ElevatorClearance
{
    /// <summary>床の段差や接している壁を障害物と見なさないための余裕。</summary>
    private const float Margin = 0.15f;

    private const float Headroom = 2.4f;

    /// <summary><paramref name="stop"/> のかごを <paramref name="path"/> だけ動かすとき、何にも当たらずに進める距離です。</summary>
    internal static float Measure(CustomElevator elevator, CustomElevator.Stop stop, Vector3 path, out Collider obstacle)
    {
        Bounds space = ElevatorCatalog.GetPassengerSpace(elevator.Style);
        Vector3 center = stop.Position + stop.Rotation * (space.center + Vector3.up * (Headroom + Margin) * 0.5f);
        var halfExtents = new Vector3(space.extents.x, (Headroom - Margin) * 0.5f, space.extents.z);
        float clear = path.magnitude;
        obstacle = null;

        foreach (RaycastHit hit in Physics.BoxCastAll(
                     center, halfExtents, path, stop.Rotation, clear + Margin, FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore))
        {
            float distance = Mathf.Max(0f, hit.distance - Margin);
            if (distance >= clear || !IsObstacle(hit.collider, elevator))
                continue;

            clear = distance;
            obstacle = hit.collider;
        }

        return clear;
    }

    private static bool IsObstacle(Collider collider, CustomElevator elevator)
        => collider is not CharacterController &&
           collider.attachedRigidbody is not { isKinematic: false } &&
           !collider.transform.IsChildOf(elevator.Cabin) &&
           !(collider.GetComponentInParent<ElevatorDoor>() is { } door && ElevatorDoorPool.TryGet(door, out _));
}
