using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;

namespace Slafight_Plugin_EXILED.CustomTeams;

public sealed class GocTeam : CustomTeam
{
    public override string Name => "世界オカルト連合";
    public override string Color => "#0000C8";
    public override string CassieName => "G O C";
    public override bool UsesVanillaEnding => false;
    public override VictoryCondition Victory => VictoryCondition.LastStanding(30);
    public override string Objective => "人類第一に、財団に抵抗せよ。";

    public override VictoryScreen CreateVictoryScreen()
    {
        VictoryScreen screen = VictoryScreen.Create(this);
        screen.Theme = VictoryThemes.Report;
        screen.Message = "世界オカルト連合がサイトを制圧。確認された脅威存在はすべて排除対象として処理された。";

        return screen;
    }

    protected override bool IncludesVanilla(Player player) => false;
}
