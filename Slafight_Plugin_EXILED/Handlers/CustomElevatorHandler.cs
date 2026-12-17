using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>ラウンドの切り替わりとプラグイン停止で、自作エレベーターを片付けます。</summary>
public sealed class CustomElevatorHandler : EventHandlerBase
{
    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += CustomElevator.ResetRound;

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= CustomElevator.ResetRound;

        base.UnregisterEvents();
    }

    protected override void OnDisposed()
    {
        CustomElevator.DestroyAll();
        CustomElevator.ResetRound();

        base.OnDisposed();
    }
}
