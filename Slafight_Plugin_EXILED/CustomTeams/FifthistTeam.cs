using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.CustomRoles.Fifthists;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class FifthistTeam : CustomTeam
{
    public override string Name => "第五教会";
    public override string Color => ServerColors.Magenta;
    public override string CassieName => "$pitch_1.05 5 5 5 $pitch_1 Forces";
    public override bool UsesVanillaEnding => false;
    public override bool ShowsRoster => true;

    /// <summary>
    /// SCP-3005 も味方として数え、それ以外の敵対陣営が全滅したら勝ち。教会員が居なくても SCP-3005 だけで成立します。
    /// </summary>
    /// <remarks>SCP-3005 は SCP 陣営でもあり、単体では SCPs の条件も同時に満たす。教会の勝ちにするため SCPs より優先する。</remarks>
    public override VictoryCondition Victory => VictoryCondition.Custom(
        team =>
        {
            List<Player> alive = [.. Player.List.Where(player => player.IsSafePlayer() && player.IsAlive)];

            return alive.Any(IsRosterMember) && !alive.Any(player =>
                !IsRosterMember(player) && Of(player) is { ParticipatesInVictory: true } other && !team.IsSameSide(other));
        },
        priority: Get<ScpTeam>().Victory.Priority + 1);

    public override string Objective => "第五を探し出し、救出し、従い、施設を占領せよ。";

    public override VictoryScreen CreateVictoryScreen()
    {
        VictoryScreen screen = VictoryScreen.Create(this);
        screen.Theme = VictoryThemes.Takeover;
        screen.Message = "施設は第五に満たされた。もはや、それ以外の数を数える者は居ない。";

        return screen;
    }

    /// <summary>SCP-3005 か第五教会 司祭が場に居るか。第五教会の波はこの間だけ出ます。</summary>
    public static bool IsBlessed =>
        CustomRole.PlayersOf<Scp3005>().Any(player => player.IsAlive) ||
        CustomRole.PlayersOf<FifthistPriest>().Any(player => player.IsAlive);

    public override bool IsRosterMember(Player player) => base.IsRosterMember(player) || CustomRole.Is<Scp3005>(player);

    public override SpawnSetRoleDefinition? Escape(EscapeContext escape)
    {
        if (escape.IsEscortedByAllyOf<ChaosTeam>())
            return SpawnSetRoleDefinition.Vanilla(RoleTypeId.ChaosConscript);

        if (escape.IsEscortedByAllyOf<FoundationTeam>())
            return SpawnSetRoleDefinition.Custom<NtfPrivate>();

        return null;
    }

    protected override bool IncludesVanilla(Player player) => false;
}
