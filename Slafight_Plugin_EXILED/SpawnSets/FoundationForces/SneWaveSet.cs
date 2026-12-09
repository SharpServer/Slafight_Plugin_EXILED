using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Eta10;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.SpawnSets.FoundationForces;

/// <summary>
/// 第五教会・SCP-3005 の脅威が存在する間に出撃抽選へ加わる機動部隊 Eta-10 "See No Evil" の通常波です。
/// </summary>
public sealed class SneWaveSet : SpawnSet
{
    public override string Name => "See No Evil";
    public override string Description => "反ミーム存在の無力化を担当する機動部隊 Eta-10 \"See No Evil\" です。";
    public override Faction RespawnFaction => Faction.FoundationStaff;
    public override int RespawnWeight => 60;
    public override int BoostWeight => 40;
    public override float RespawnRatio => 1.0f;
    public override SpawnVehicle Vehicle => SpawnVehicle.NtfChopper;
    public override string Theme => AudioPaths.WaveThemes.Sne;

    protected override bool TriggerCondition() => FifthistTeam.IsBlessed;
    protected override bool BoostCondition() => FifthistTeam.IsBlessed;

    protected override void BuildAnnouncement(SpawnAnnouncement a) =>
        a.Cassie("MtfUnit Eta 10 designated See no E be l HasEntered AllRemaining . This forces work for the anti- me mu termination")
         .Subtitle($"{SpawnAnnouncement.Colored("機動部隊Eta-10 \"シー・ノー・イーヴル\"", "#FF1493")}が施設に到着しました。")
         .Line("残存する全職員は、機動部隊が目的地に到着するまで、標準避難プロトコルに従って行動してください。")
         .Line("この部隊は反ミーム存在の終了の為に招集されました。");

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<SnePurify>(1, true),
        SpawnSetRoleDefinition.Custom<SneNeutralitist>(2, false, 1.6f),
        SpawnSetRoleDefinition.Custom<SneGears>(2, false, 1.4f),
        SpawnSetRoleDefinition.Custom<SneOperator>(99, false, 3.5f),
    ];
}
