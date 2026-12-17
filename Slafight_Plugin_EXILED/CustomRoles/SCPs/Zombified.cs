using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// 異常現象や感染によって生み出される変異体ゾンビ（SCP-049-2 派生）です。
/// </summary>
public sealed class Zombified : CustomRole
{
    public override string Name => "Zombified";
    public override string Description => "異常に侵され理性を失った感染体。\n近接攻撃と連携で生存者を追い詰めよ。";
    public override string Objective => "生存者を殲滅せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp0492;
    public override float? MaxHealth => 125f;
    public override RoleVoiceSettings Voice => RoleVoiceSettings.WithProximity();
}
