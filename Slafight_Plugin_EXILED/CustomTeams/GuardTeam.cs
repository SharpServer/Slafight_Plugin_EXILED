using Exiled.API.Features;
using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.Fifthists;
using Slafight_Plugin_EXILED.API.Core.Structs;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class GuardTeam : CustomTeam
{
    public override string Name => "警備員";
    public override string Color => ServerColors.Cyan;
    public override string CassieName => "Facility Guard Personnel";
    public override bool IsGroupOfInterest => false;
    public override IReadOnlyList<CustomTeam> Allies =>
    [
        CustomTeam.Get<FoundationTeam>(),
        CustomTeam.Get<ScientistTeam>()
    ];
    public override string Objective => "研究員を救出し、施設の秩序を守護せよ。";

    protected override bool IncludesVanilla(Player player) => player.Role.Type == RoleTypeId.FacilityGuard;

    public override SpawnSetRoleDefinition? Escape(EscapeContext escape)
    {
        if (escape.IsEscortedBy<FifthistTeam>())
            return SpawnSetRoleDefinition.Custom<FifthistConvert>();

        return escape.IsEscortedByAllyOf<ChaosTeam>()
            ? SpawnSetRoleDefinition.Vanilla(RoleTypeId.ChaosConscript)
            : null;
    }
}
