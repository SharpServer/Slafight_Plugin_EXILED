using System.Linq;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// 序盤に最後の SCP が切断したら、観戦者の 1 人に同じ SCP を引き継がせます。
/// </summary>
public sealed class ScpReplacementHandler : EventHandlerBase
{
    private const float WindowSeconds = 180f;

    /// <summary><see cref="CustomRole"/> が退出者の役職を外す前に読むための優先度です。</summary>
    private const int BeforeRoleCleanup = 100;

    /// <remarks>ラウンド再開では全員が順に切断する。その前に外れるので、交代は起きない。</remarks>
    public override HandlerLifetime Lifetime => HandlerLifetime.Round;

    /// <inheritdoc />
    public override void RegisterEvents()
    {
        PlayerHandlers.Left.Subscribe(OnLeft, BeforeRoleCleanup);
        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        PlayerHandlers.Left -= OnLeft;
        base.UnregisterEvents();
    }

    private static void OnLeft(LeftEventArgs ev)
    {
        if (!Round.InProgress || Round.ElapsedTime.TotalSeconds >= WindowSeconds)
            return;

        Player leaving = ev.Player;
        if (!leaving.IsInTeam<ScpTeam>())
            return;

        CustomRole role = CustomRole.Of(leaving);
        RoleTypeId vanillaRole = leaving.Role.Type;
        if (role is Zombified || role is null && vanillaRole is RoleTypeId.Scp0492)
            return;

        if (Player.List.Any(player => player != leaving && player.IsInTeam<ScpTeam>()))
            return;

        if (SpawnSystem.Candidates().Where(player => player != leaving).Shuffled().FirstOrDefault() is not { } successor)
            return;

        if (role is not null)
            CustomRole.Spawn(role.GetType(), successor);
        else
            successor.SetRole(vanillaRole);

        HudBackend.ShowToast(
            successor,
            new ToastHudPayload("交代", "SCPのプレイヤーが切断したため、代わりに出現しました。", 6f),
            "scp_replacement");
    }
}
