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
/// 機動部隊 Eta-10 "See No Evil" の増援（ミニウェーブ）です。
/// </summary>
public sealed class SneBackupWaveSet : SpawnSet
{
    public override string Name => "See No Evil Backup";
    public override string Description => "機動部隊 Eta-10 \"See No Evil\" の予備部隊です。";
    public override Faction RespawnFaction => Faction.FoundationStaff;
    public override bool IsMiniWave => true;
    public override int RespawnWeight => 60;
    public override float RespawnRatio => 1.0f;
    public override SpawnVehicle Vehicle => SpawnVehicle.NtfChopper;
    public override string Theme => AudioPaths.WaveThemes.Sne;

    protected override bool TriggerCondition() => FifthistTeam.IsBlessed;

    protected override void BuildAnnouncement(SpawnAnnouncement a) =>
        a.Cassie("See no E be l Backup unit has entered the facility .")
         .Subtitle($"{SpawnAnnouncement.Colored("シー・ノー・イーヴル 予備部隊", "#FF1493")}が施設に到着しました。");

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<SneNeutralitist>(1, false, 1.5f),
        SpawnSetRoleDefinition.Custom<SneGears>(1, false, 1.5f),
        SpawnSetRoleDefinition.Custom<SneOperator>(99, false, 3.5f),
    ];
}
