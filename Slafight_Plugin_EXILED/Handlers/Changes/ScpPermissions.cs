using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// SCP 陣営のプレイヤー（人間ベース等のカスタム SCP 役職を含む）がチェックポイント系ドアおよび Gate A 武器庫を開閉できるようにします。
/// </summary>
public sealed class ScpPermissions : EventHandlerBase
{
    private static readonly HashSet<DoorType> AllowedDoors =
    [
        DoorType.Checkpoint,
        DoorType.CheckpointLczA,
        DoorType.CheckpointLczB,
        DoorType.CheckpointLczC,
        DoorType.CheckpointEzHczA,
        DoorType.CheckpointEzHczB,
        DoorType.CheckpointGateA,
        DoorType.CheckpointGateB,
        DoorType.EzGateBCheckpoint,
        DoorType.CheckpointArmoryA,
        DoorType.CheckpointArmoryB,
        DoorType.GateAArmory,
    ];

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        PlayerHandlers.InteractingDoor += OnInteractingDoor;
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        PlayerHandlers.InteractingDoor -= OnInteractingDoor;
        base.UnregisterEvents();
    }

    private static void OnInteractingDoor(InteractingDoorEventArgs ev)
    {
        if (ev.IsAllowed || ev.Door is null || ev.Door.IsLocked)
            return;

        if (!ev.Player.IsSafePlayer())
            return;

        if (!AllowedDoors.Contains(ev.Door.Type))
            return;

        if (CustomTeam.Of(ev.Player) is not ScpTeam)
            return;

        ev.IsAllowed = true;
    }
}
