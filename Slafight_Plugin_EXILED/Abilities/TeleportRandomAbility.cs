using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>人間のいない部屋へ移動します。</summary>
public sealed class TeleportRandomAbility : AbilityBase
{
    private static readonly HashSet<RoomType> ExcludedRooms =
    [
        RoomType.Lcz173, RoomType.LczClassDSpawn,
        RoomType.SurfaceExterior, RoomType.SurfaceCassie, RoomType.SurfaceGateA, RoomType.SurfaceGateB, RoomType.SurfaceGarage,
        RoomType.EzCollapsedTunnel,
        RoomType.Lcz330, RoomType.LczArmory, RoomType.HczArmory, RoomType.LczCheckpointA,
        RoomType.LczCheckpointB, RoomType.LczToilets, RoomType.Hcz049, RoomType.Hcz939,
        RoomType.HczCrossRoomWater, RoomType.HczEzCheckpointA, RoomType.HczEzCheckpointB,
        RoomType.Hcz096, RoomType.Hcz106, RoomType.HczTestRoom,
        // EXILED がまだ型を持たない部屋。SCP-953 収容室がこれにあたる。
        RoomType.Unknown
    ];

    public override string Name => "ランダムテレポート";
    public override string Description => "人間のいない場所へ瞬間移動します。";
    public override float Cooldown => 180f;

    protected override bool CanUse(out string failureReason)
    {
        if (!base.CanUse(out failureReason)) return false;
        if (Candidates().Any()) return true;
        failureReason = "安全なテレポート位置が見つかりませんでした。";
        return false;
    }

    protected override void OnUsed()
    {
        List<Vector3> candidates = Candidates().ToList();
        if (candidates.Count == 0) return;
        Vector3 destination = candidates[Random.Range(0, candidates.Count)];
        Room targetRoom = Room.Get(destination);
        Player.CurrentRoom?.TurnOffLights(2.5f);
        targetRoom?.TurnOffLights(2.5f);
        Player.Position = destination + Vector3.up * 1.05f;
    }

    private IEnumerable<Vector3> Candidates() =>
        Room.List.Where(room => room != null && room.Zone == Player.Zone && IsValid(room))
            .Select(room => room.WorldPosition(Vector3.zero))
            .Concat(Player.List.Where(target => target.IsSafePlayer() && target != Player && target.IsAlive && IsValid(Room.Get(target.Position)))
                .Select(target => target.Position));

    private static bool IsValid(Room room) => room != null && !ExcludedRooms.Contains(room.Type) &&
        !room.Players.Any(occupant => occupant.IsAlive && !occupant.IsInTeam<ScpTeam>());
}
