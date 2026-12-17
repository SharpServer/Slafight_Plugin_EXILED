using Exiled.API.Features;
using Exiled.Events.Patches.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class ScpTeam : CustomTeam
{
    public override string Name => "SCPs";
    public override string Color => ServerColors.Red;
    public override string CassieName => "SCP";
    public override RoundSummary.LeadingTeam? VanillaLeadingTeam => RoundSummary.LeadingTeam.Anomalies;
    public override VictoryCondition Victory => VictoryCondition.LastStanding(40);

    public override string Objective => "己の本能・復讐心と利益の為に動け";

    protected override bool IncludesVanilla(Player player)
    {
        return player.Role.Type is
            RoleTypeId.Scp173 or
            RoleTypeId.Scp049 or
            RoleTypeId.Scp079 or
            RoleTypeId.Scp096 or
            RoleTypeId.Scp106 or
            RoleTypeId.Scp0492 or
            RoleTypeId.Scp939 or
            RoleTypeId.Scp3114 or
            RoleTypeId.Scp953;
    }
}
