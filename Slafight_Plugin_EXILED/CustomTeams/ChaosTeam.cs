using Exiled.API.Features;
using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.Fifthists;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;
using Slafight_Plugin_EXILED.API.Core.Structs;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class ChaosTeam : CustomTeam
{
    public override string Name => "カオス・インサージェンシー";
    public override string Color => ServerColors.Green;
    public override string CassieName => "Chaos Insurgency";
    public override RoundSummary.LeadingTeam? VanillaLeadingTeam => RoundSummary.LeadingTeam.ChaosInsurgency;
    public override VictoryCondition Victory => VictoryCondition.LastStanding(60);
    public override IReadOnlyList<CustomTeam> Allies =>
    [
        CustomTeam.Get<ClassDTeam>()
    ];
    public override string Objective => "Dクラス職員を救出し、施設を略奪せよ。";

    protected override bool IncludesVanilla(Player player) => player.Role.Type is
        RoleTypeId.ChaosConscript or RoleTypeId.ChaosRifleman or RoleTypeId.ChaosRepressor or RoleTypeId.ChaosMarauder;

    public override SpawnSetRoleDefinition? Escape(EscapeContext escape)
    {
        if (escape.IsEscortedBy<FifthistTeam>())
            return SpawnSetRoleDefinition.Custom<FifthistConvert>();

        return escape.IsEscortedByAllyOf<FoundationTeam>()
            ? SpawnSetRoleDefinition.Custom<NtfPrivate>()
            : null;
    }
}
