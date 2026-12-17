using Exiled.API.Features;
using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.Fifthists;
using Slafight_Plugin_EXILED.Seasons;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class FoundationTeam : CustomTeam
{
    public override string Name => "機動部隊";
    public override string Color => ServerColors.Cyan;
    public override string CassieName => Seasonal.Of("MtfUnit").On<HalloweenSeason>("HALLOWEEN_GHOSTBUSTERS");
    public override string SubtitleName => Seasonal.Of(Name).On<HalloweenSeason>("ゴーストバスターズ");
    public override bool IsGroupOfInterest => false;
    public override RoundSummary.LeadingTeam? VanillaLeadingTeam => RoundSummary.LeadingTeam.FacilityForces;
    public override VictoryCondition Victory => VictoryCondition.LastStanding(50);
    public override IReadOnlyList<CustomTeam> Allies =>
    [
        CustomTeam.Get<ScientistTeam>(),
        CustomTeam.Get<GuardTeam>()
    ];
    public override string Objective => "研究員を救出し、施設の秩序を守護せよ。";

    protected override bool IncludesVanilla(Player player) => player.Role.Type is
        RoleTypeId.NtfPrivate or RoleTypeId.NtfSergeant or RoleTypeId.NtfSpecialist or RoleTypeId.NtfCaptain;

    public override SpawnSetRoleDefinition? Escape(EscapeContext escape)
    {
        if (escape.IsEscortedBy<FifthistTeam>())
            return SpawnSetRoleDefinition.Custom<FifthistConvert>();

        return escape.IsEscortedByAllyOf<ChaosTeam>()
            ? SpawnSetRoleDefinition.Vanilla(RoleTypeId.ChaosConscript)
            : null;
    }
}
