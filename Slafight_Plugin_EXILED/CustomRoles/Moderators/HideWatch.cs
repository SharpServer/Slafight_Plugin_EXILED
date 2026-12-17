using Exiled.Events.EventArgs.Player;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

using LabPlayerEvents = LabApi.Events.Handlers.PlayerEvents;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.Moderators;

/// <summary>
/// Overwatch 状態を Spectator として偽装表示する隠密監視ロールです。
/// </summary>
public sealed class HideWatch : CustomRole
{
    public override string Name => "Hide Watch";
    public override string Description => "Overwatch 状態を観戦者に見せかけて監視する隠密観戦ロール。";
    public override string CustomInfo => $"<color={ServerColors.Cyan}>THE HIDEWATCH</color>";
    public override CustomTeam Team => CustomTeam.Get<ModeratorsTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Overwatch;

    protected override void RegisterEvents()
    {
        PlayerHandlers.Verified += OnVerified;
        LabPlayerEvents.RaPlayerListAddingPlayer += OnListedInRemoteAdmin;
        LabPlayerEvents.RequestedRaPlayerInfo += OnInspectedInRemoteAdmin;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        LabPlayerEvents.RequestedRaPlayerInfo -= OnInspectedInRemoteAdmin;
        LabPlayerEvents.RaPlayerListAddingPlayer -= OnListedInRemoteAdmin;
        PlayerHandlers.Verified -= OnVerified;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        Scope.Delay(0.25f, p =>
        {
            if (Check(p))
                p.SetAppearance(RoleTypeId.Spectator, showIntroScreen: false, skipJump: true);
        });
    }

    /// <summary>RA のプレイヤー一覧に付く Overwatch の目印を消します。</summary>
    private void OnListedInRemoteAdmin(PlayerRaPlayerListAddingPlayerEventArgs ev)
    {
        if (Check(ev.Target))
            ev.InOverwatch = false;
    }

    /// <summary>RA のプレイヤー詳細に付く Overwatch の表示を消します。</summary>
    private void OnInspectedInRemoteAdmin(PlayerRequestedRaPlayerInfoEventArgs ev)
    {
        if (Check(ev.Target))
            ev.InfoBuilder.Replace(" <color=#008080>[OVERWATCH MODE]</color>", string.Empty);
    }

    private void OnVerified(VerifiedEventArgs ev)
    {
        if (!ev.Player.IsSafePlayer() || !Player.IsSafePlayer())
            return;

        // 後から参加したプレイヤーにも Spectator 表示を維持する。
        Scope.Delay(0.5f, p =>
        {
            if (Check(p) && ev.Player.IsSafePlayer())
                p.SetAppearance(RoleTypeId.Spectator, [ev.Player], showIntroScreen: false, skipJump: true);
        });
    }
}
