using Exiled.API.Enums;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using UnityEngine;
using ExiledScp106Role = Exiled.API.Features.Roles.Scp106Role;

namespace Slafight_Plugin_EXILED.Abilities;

public sealed class Scp106TargetTeleportAbility : AbilityBase
{
    private const float VigorCost = 0f;
    public override string Name => "追跡対象へ侵食";
    public override string Description => "追跡対象のいる部屋へ移動します。";
    public override float Cooldown => 20f;

    protected override bool CanUse(out string failureReason)
    {
        if (!base.CanUse(out failureReason)) return false;
        if (Player.Role is not ExiledScp106Role role || role.IsSubmerged || role.IsDuringAnimation || role.Vigor < VigorCost ||
            CustomRole.Of(Player) is not Scp106 hunt || !hunt.TryGetHuntTarget(out var target) || !TryDestination(target, out _))
        {
            failureReason = "現在は追跡対象へ移動できません。";
            return false;
        }
        return true;
    }

    protected override void OnUsed()
    {
        if (Player.Role is ExiledScp106Role role && CustomRole.Of(Player) is Scp106 hunt &&
            hunt.TryGetHuntTarget(out var target) && TryDestination(target, out var destination) && role.UsePortal(destination, VigorCost))
            Player.ShowHint($"<color=#c50000>{target.Nickname}</color>のいる部屋へ移動を開始します。");
    }

    private static bool TryDestination(Player target, out Vector3 destination)
    {
        destination = Vector3.zero;
        var room = target.CurrentRoom ?? Room.Get(target.Position);
        if (room == null || room.Type is RoomType.SurfaceExterior or RoomType.SurfaceCassie or RoomType.SurfaceGateA or RoomType.SurfaceGateB or RoomType.SurfaceGarage or RoomType.Pocket or RoomType.Unknown ||
            room.Zone is ZoneType.Surface or ZoneType.Pocket or ZoneType.Unspecified or ZoneType.Other) return false;
        destination = target.Position;
        return true;
    }
}
