using Exiled.Events.EventArgs.Player;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomTeams;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// 人間から SCP まであらゆる姿に化ける九尾狐 SCP-953 です。
/// </summary>
/// <remarks>
/// 変装の中身はバニラの <c>Scp953DisguiseController</c> が保持する。ここでは状態を二重管理せず、
/// 他プレイヤー向けの名札・HUD が変装先を名乗るための表示だけを <see cref="Scp953DisguiseHelper"/> に任せる。
/// 勝敗・敵味方・SCP 残数・体力・所持品などは常に本物の SCP-953 として判定される。
/// </remarks>
public sealed class Scp953 : CustomRole
{
    public override string Name => "SCP-953";
    public override string CustomInfo => Name;
    public override string Description => "財団にすこぶる残酷な扱いをされてきた九尾狐。";
    public override string Objective => "復讐を果たし、施設を壊滅へと追い込め。";
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp953;

    /// <summary>
    /// 変装中は SCP チャットを近くの人間にも届かせ、擬態先として会話できるようにします。
    /// </summary>
    public override RoleVoiceSettings Voice => RoleVoiceSettings.WithProximity();

    protected override void RegisterEvents()
    {
        PlayerHandlers.Dying += OnDying;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Dying -= OnDying;
        base.UnregisterEvents();
    }

    private void OnDying(DyingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Player))
            return;

        CassieHelper.AnnounceTermination(ev, "SCP 9 5 3", $"<color={Team.Color}>{Name}</color>", true);
    }
}
