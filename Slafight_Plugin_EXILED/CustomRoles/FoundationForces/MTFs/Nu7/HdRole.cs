using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の共通基底です。
/// </summary>
public abstract class HdRole : CustomRole
{
    private const string UnitColor = "#727472";

    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override string HudLabel => $"<color={UnitColor}>{Name}</color>";
    public override string CustomInfo => $"<color={UnitColor}>{Name}</color>";
}
