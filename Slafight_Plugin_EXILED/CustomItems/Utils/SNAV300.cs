using System.Collections.Generic;
using Exiled.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class SNAV300 : SnavBase
{
    private static readonly RoomType[] Targets =
    [
        RoomType.Lcz914,
        RoomType.Hcz127,
        RoomType.HczCrossRoomWater,
        RoomType.HczHid,
        RoomType.HczNuke,
        RoomType.EzIntercom,
        RoomType.EzGateA,
        RoomType.EzGateB,
    ];

    public override string Name => "S-Nav 300";
    public override string Description => "近くのユニークな部屋について調べられる。\n投げて使用可能（バッテリーを消費）";

    protected override bool ConsumesBattery => true;
    protected override IReadOnlyCollection<RoomType> TargetRooms => Targets;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.green;
}
