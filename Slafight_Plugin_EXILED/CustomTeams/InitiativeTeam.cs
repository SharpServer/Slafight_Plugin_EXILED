using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class InitiativeTeam : CustomTeam
{
    public override string Name => "境界線イニシアチブ";
    public override string Color => ServerColors.BlueGreen;
    public override string CassieName => "X Power Forces";
    public override bool UsesVanillaEnding => false;
    public override VictoryCondition Victory => VictoryCondition.LastStanding(10);
    public override string Objective => "異なる神に属する奴らを一人残らず絶滅させろ";

    public override VictoryScreen CreateVictoryScreen()
    {
        VictoryScreen screen = VictoryScreen.Create(this);
        screen.Theme = VictoryThemes.Banner;
        screen.Message = "異なる神に属する者は一人残らず絶え、施設には祈りだけが残った。";

        return screen;
    }

    protected override bool IncludesVanilla(Player player) => false;
}
