using System.Collections.Generic;
using Exiled.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class SNAV310 : SnavBase
{
    private static readonly RoomType[] Targets =
    [
        RoomType.Lcz914,
        RoomType.Lcz330,
        RoomType.LczGlassBox,
        RoomType.Hcz127,
        RoomType.HczCrossRoomWater,
        RoomType.HczHid,
        RoomType.HczNuke,
        RoomType.HczTestRoom,
        RoomType.EzIntercom,
        RoomType.EzGateA,
        RoomType.EzGateB,
    ];

    public override string Name => "S-Nav 310 Navigator";
    public override string Description =>
        "S-Nav 300が改良され、電池不要かつマップが拡張されている。\n様々な近くのユニークな部屋について調べられる。\n投げて使用可能";

    protected override IReadOnlyCollection<RoomType> TargetRooms => Targets;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.cyan;
}
