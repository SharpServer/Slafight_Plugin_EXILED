using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Patches;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>旧ラウンドの遅延送信と初期ロール同期の再試行を無効化します。</summary>
public sealed class NetworkRestartHandler : EventHandlerBase
{
    public override void OnServerRoundRestarted() => PlayerRoleManagerRoleSyncPatch.ResetState();

    protected override void OnDisabled()
    {
        PlayerRoleManagerRoleSyncPatch.ResetState();
        RestartConnectionPatch.OnDisabled();
    }
}
