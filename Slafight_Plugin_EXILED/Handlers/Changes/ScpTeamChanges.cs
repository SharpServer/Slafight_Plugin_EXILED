using Exiled.Events.EventArgs.Scp173;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;

using Scp173Handlers = Exiled.Events.Handlers.Scp173;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// SCP 陣営のプレイヤーを SCP-173 の観測者に数えません。
/// </summary>
/// <remarks>
/// バニラの SCP は元々観測者にならないため、実際に効くのは人間・Tutorial ベースのカスタム SCP
/// (SCP-999 / SCP-035 など) が 173 を視界に入れた場合です。これが無いと味方に見られた 173 が固まります。
/// </remarks>
public sealed class ScpTeamChanges : EventHandlerBase
{
    public override void RegisterEvents()
    {
        Scp173Handlers.AddingObserver += OnAddingObserver;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        Scp173Handlers.AddingObserver -= OnAddingObserver;
        base.UnregisterEvents();
    }

    private static void OnAddingObserver(AddingObserverEventArgs ev)
    {
        if (!ev.IsAllowed || ev.Observer is null) return;

        if (CustomTeam.Of(ev.Observer) is ScpTeam)
            ev.IsAllowed = false;
    }
}
