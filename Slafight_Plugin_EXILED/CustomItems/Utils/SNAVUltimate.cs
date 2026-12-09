using System.Collections.Generic;
using Exiled.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class SNAVUltimate : SnavBase
{
    private static readonly RoomType[] Targets =
    [
        RoomType.Lcz914,
        RoomType.Lcz330,
        RoomType.LczGlassBox,
        RoomType.LczArmory,
        RoomType.LczCheckpointA,
        RoomType.LczCheckpointB,
        RoomType.Hcz127,
        RoomType.HczCrossRoomWater,
        RoomType.HczHid,
        RoomType.HczNuke,
        RoomType.HczTestRoom,
        RoomType.Hcz049,
        RoomType.Hcz106,
        RoomType.HczElevatorA,
        RoomType.HczElevatorB,
        RoomType.HczEzCheckpointA,
        RoomType.HczEzCheckpointB,
        RoomType.HczTesla,
        RoomType.EzIntercom,
        RoomType.EzDownstairsPcs,
        RoomType.EzPcs,
        RoomType.EzSmallrooms,
        RoomType.EzGateA,
        RoomType.EzGateB,
    ];

    public override string Name => "S-Nav Ultimate";
    public override string Description =>
        "SCP-914によって改良されたS-Nav。\n電池不要かつマップが大幅に拡張されており、SCPの情報も得られる。\n" +
        "より多くの、近くのユニークな部屋について調べられる。\n投げて使用可能";

    protected override IReadOnlyCollection<RoomType> TargetRooms => Targets;
    protected override bool DetectScps => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.blue;
}
