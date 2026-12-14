using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.SpawnSets.RoundStart;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// バニラのラウンド開始割り当てを止め、<see cref="SpawnSet"/> で役職を配ります。
/// </summary>
public sealed class FirstRolesHandler : EventHandlerBase
{
    /// <summary>
    /// ラウンド開始時の初期役職割り当て（<see cref="AssignFirstRoles"/>）が現在実行中かどうか。
    /// </summary>
    internal static bool IsAssigningFirstRoles { get; private set; }

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        PlayerHandlers.ChangingRole += CancelVanillaAssignment;
        ServerHandlers.RoundStarted += AssignFirstRoles;

        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        PlayerHandlers.ChangingRole -= CancelVanillaAssignment;
        ServerHandlers.RoundStarted -= AssignFirstRoles;

        base.UnregisterEvents();
    }

    /// <summary>
    /// バニラのラウンド開始割り当て (<see cref="SpawnReason.RoundStart"/>) だけを止めます。
    /// </summary>
    private static void CancelVanillaAssignment(ChangingRoleEventArgs ev)
    {
        if (!IsAssigningFirstRoles && ev.Reason is SpawnReason.RoundStart)
            ev.IsAllowed = false;
    }

    /// <summary>
    /// SCP を先に、残り全員に人間役職を配ります。
    /// </summary>
    private static void AssignFirstRoles()
    {
        WaitingForPlayersLobbyHandler.ReleaseForRoundStart();

        bool alreadyLocked = Round.IsLocked;
        if (!alreadyLocked)
            Round.IsLocked = true;

        IsAssigningFirstRoles = true;
        try
        {
            new FirstRolesSCPsSet().Spawn();
            new FirstRolesHumanSet().Spawn();
        }
        finally
        {
            IsAssigningFirstRoles = false;
            WaitingForPlayersLobbyHandler.ClearPendingRoundStart();
            if (!alreadyLocked)
                Round.IsLocked = false;
        }
    }
}
