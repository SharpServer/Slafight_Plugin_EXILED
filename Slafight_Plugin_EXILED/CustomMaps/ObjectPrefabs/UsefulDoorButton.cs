using System;
using System.Linq;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>Unity object references are exported as schematic-local automatic IDs.</summary>
public sealed class UsefulDoorButton : UsefulDoorObject
{
    public string TargetIds { get; set; } = string.Empty;
    public UDoorAction Action { get; set; } = UDoorAction.Toggle;
    public UDoorButtonTargetMode TargetMode { get; set; } = UDoorButtonTargetMode.All;

    protected override void Interact(Player player)
    {
        UDoorInteractionResult result = Press(player, out var denied);
        if (result != UDoorInteractionResult.Success && denied is { } failure)
            DoorAccessManager.Show(player, failure.Door, failure.Reason);
    }

    public UDoorInteractionResult Press() => Press(null, out _);

    /// <summary>このボタンが指定した AuthoringId の UDoor を操作対象に含むかを返します。</summary>
    public bool TargetsAuthoringId(int authoringId)
    {
        if (authoringId == 0 || string.IsNullOrWhiteSpace(TargetIds))
            return false;

        foreach (string token in TargetIds.Split(','))
        {
            if (int.TryParse(token, out int id) && id == authoringId)
                return true;
        }

        return false;
    }

    private UDoorInteractionResult Press(Player? player, out (UsefulDoor Door, DoorAccessDenialReason Reason)? denied)
    {
        denied = null;
        if (Marker == null) return UDoorInteractionResult.InvalidContext;
        if (IsLocked) return UDoorInteractionResult.Locked;
        int[] ids =
        [
            .. TargetIds.Split(',').Select(value => int.TryParse(value, out int id) ? id : 0)
                .Where(id => id != 0).Distinct()
        ];
        UsefulDoor[] doors =
        [
            .. ObjectPrefabInstances.GetAllSnapshot().OfType<UsefulDoor>()
                .Where(door => door.IsInSchematic(Marker.Schematic) && ids.Contains(door.AuthoringId))
        ];
        if (doors.Length == 0) return UDoorInteractionResult.NoTarget;
        UDoorInteractionResult result = UDoorInteractionResult.NoChange;
        foreach (UsefulDoor door in doors)
        {
            DoorAccessDenialReason? reason = player != null ? door.AccessDenial(player) : null;
            UDoorInteractionResult next;
            if (reason is { } failure)
            {
                denied ??= (door, failure);
                next = failure switch
                {
                    DoorAccessDenialReason.Locked => UDoorInteractionResult.Locked,
                    DoorAccessDenialReason.IncorrectCode => UDoorInteractionResult.IncorrectCode,
                    _ => UDoorInteractionResult.PermissionDenied,
                };
            }
            else
            {
                next = door.Request(Action);
            }
            if (next == UDoorInteractionResult.Success) result = next;
            else if (result != UDoorInteractionResult.Success) result = next;
            if (TargetMode == UDoorButtonTargetMode.First) break;
        }
        return result;
    }
}
