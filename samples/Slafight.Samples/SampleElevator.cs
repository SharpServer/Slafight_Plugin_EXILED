using Exiled.API.Enums;
using Exiled.API.Features;
using Interactables.Interobjects.DoorUtils;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;

namespace Slafight.Samples;

/// <summary>
/// エレベーターの書き方の見本です。マップに置いたものへ処理を足す方法と、コードだけで作る方法の両方を示します。
/// </summary>
public sealed class SampleElevator : EventHandlerBase
{
    public override HandlerLifetime Lifetime => HandlerLifetime.Round;

    /// <summary>
    /// 2 つの部屋を結びます。階の位置は出入口の中心の床、角度はかごから廊下へ出る向きで、どちらも部屋のローカル座標です。
    /// </summary>
    public static CustomElevator Build() => CustomElevator.Create(
        "sample",
        new ElevatorSettings
        {
            Style = ElevatorStyle.Nuke,
            AutoReturnDelay = 30f,
            RequiredPermissions = DoorPermissionFlags.ContainmentLevelTwo,
        },
        [
            CustomElevator.Stop.InRoom(Room.Get(RoomType.Hcz049), new Vector3(4f, 0f, 0f), 90f, "HCZ"),
            CustomElevator.Stop.InRoom(Room.Get(RoomType.EzGateA), new Vector3(0f, 0f, 3f), 180f, "EZ"),
        ]);

    /// <summary>MER の <c>ElevatorStop</c> で作ったエレベーターは後から組み上がるので、できた時点で受け取ります。</summary>
    public override void RegisterEvents()
    {
        CustomElevator.Created += OnCreated;

        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        CustomElevator.Created -= OnCreated;

        base.UnregisterEvents();
    }

    private static void OnCreated(CustomElevator elevator)
    {
        if (elevator.Id != "sample")
            return;

        // 満員なら動かさない。
        elevator.Departing += ev => ev.IsAllowed = System.Linq.Enumerable.Count(ev.Elevator.Players) <= 6;
        elevator.Arrived += (lift, stop) =>
        {
            foreach (Player player in lift.Players)
                player.ShowHint($"{stop} に到着しました", 3f);
        };
    }
}
