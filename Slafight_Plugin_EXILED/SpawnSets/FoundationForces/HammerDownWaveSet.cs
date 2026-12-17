using System.Collections.Generic;
using System.Linq;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.SpawnSets.FoundationForces;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の通常波です。生存 SCP が多いほど出やすくなります。
/// </summary>
public sealed class HammerDownWaveSet : SpawnSet
{
    internal const string UnitColor = "#727472";

    private const int HighThreatScpCount = 3;

    public override string Name => "Hammer Down";
    public override string Description => "大規模な収容違反の鎮圧を担う機動部隊 Nu-7 \"Hammer Down\" です。";
    public override Faction RespawnFaction => Faction.FoundationStaff;
    public override int RespawnWeight => 20;
    public override int BoostWeight => 30;
    public override float RespawnRatio => 1.0f;
    public override SpawnVehicle Vehicle => SpawnVehicle.NtfChopper;
    public override string Theme => AudioPaths.WaveThemes.Hd;

    /// <summary>
    /// 生存 SCP (SCP-049-2 を除く) が多く、Nu-7 が招集されやすい状況か。
    /// </summary>
    internal static bool IsHighScpThreat() =>
        CustomTeam.Get<ScpTeam>().Members.Count(player => player.Role.Type != RoleTypeId.Scp0492) >= HighThreatScpCount;

    protected override bool BoostCondition() => IsHighScpThreat();

    protected override void BuildAnnouncement(SpawnAnnouncement a) =>
        a.Cassie("MtfUnit Nu 7 Designated Her man down", a.UnitCassie, "HasEntered AllRemaining . This forces operated by O5 Command for Big Containment Breachs .")
         .Subtitle($"{SpawnAnnouncement.Colored("機動部隊Nu-7 \"下される鉄槌 - ハンマーダウン\"" + a.UnitSuffix, UnitColor)}が施設に到着しました。")
         .Line("残存する全職員は、機動部隊が目的地に到着するまで、標準避難プロトコルに従って行動してください。")
         .Line("本部隊は大規模な収容違反の鎮圧の為、O5評議会に招集されました。");

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<HdMarshal>(1, false, 0.5f),
        SpawnSetRoleDefinition.Custom<HdCommander>(1, true),
        SpawnSetRoleDefinition.Custom<HdBulwark>(2, false, 1.4f),
        SpawnSetRoleDefinition.Custom<HdStriker>(1, false, 1.2f),
        SpawnSetRoleDefinition.Custom<HdInfantry>(99, false, 3.2f),
    ];
}
