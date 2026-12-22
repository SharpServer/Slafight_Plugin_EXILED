using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using Exiled.Events.Patches.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class ScpTeam : CustomTeam
{
    public override string Name => "SCPs";
    public override string Color => ServerColors.Red;
    public override string CassieName => "SCP";
    public override RoundSummary.LeadingTeam? VanillaLeadingTeam => RoundSummary.LeadingTeam.Anomalies;
    public override VictoryCondition Victory => VictoryCondition.LastStanding(40);

    public override string Objective => "己の本能・復讐心と利益の為に動け";

    public override bool ShowsRoster => true;

    /// <summary>発電機の起動数と、起動中の発電機の残り時間です。</summary>
    public override string RosterFooter(Player viewer)
    {
        List<Generator> generators = [.. Generator.List.Where(generator => generator is not null)];

        if (generators.Count == 0) return string.Empty;

        int engaged = generators.Count(generator => generator.IsEngaged);
        string lamps = $"<color={ServerColors.Pumpkin}>{new string('■', engaged)}</color><color={ServerColors.Nickel}>{new string('■', generators.Count - engaged)}</color>";
        List<string> lines = [$"発電機  {lamps}  {engaged}/{generators.Count}"];

        lines.AddRange(generators
            .Where(generator => generator.IsActivating && !generator.IsEngaged)
            .OrderBy(generator => generator.CurrentTime)
            .Select(generator => $"<color={ServerColors.Yellow}>{generator.Room.TranslateRoomName()} {generator.CurrentTime:F0}秒</color>"));

        return string.Join("\n", lines);
    }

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
