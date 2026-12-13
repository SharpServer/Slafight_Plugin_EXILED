using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

namespace Slafight_Plugin_EXILED.SpawnSets.FoundationForces;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の予備部隊 (ミニウェーブ) です。
/// </summary>
public sealed class HammerDownBackupWaveSet : SpawnSet
{
    public override string Name => "Hammer Down Backup";
    public override string Description => "機動部隊 Nu-7 \"Hammer Down\" の予備部隊です。";
    public override Faction RespawnFaction => Faction.FoundationStaff;
    public override bool IsMiniWave => true;
    public override int RespawnWeight => 20;
    public override int BoostWeight => 30;
    public override float RespawnRatio => 0.5f;
    public override SpawnVehicle Vehicle => SpawnVehicle.NtfChopper;
    public override string Theme => AudioPaths.WaveThemes.Hd;

    protected override bool BoostCondition() => HammerDownWaveSet.IsHighScpThreat();

    protected override void BuildAnnouncement(SpawnAnnouncement a) =>
        a.Cassie("Her man down Backup unit has entered the facility .")
         .Subtitle($"{SpawnAnnouncement.Colored("ハンマーダウン 予備部隊", HammerDownWaveSet.UnitColor)}が施設に到着しました。");

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<HdCommander>(1, true),
        SpawnSetRoleDefinition.Custom<HdBulwark>(1, false, 1.4f),
        SpawnSetRoleDefinition.Custom<HdStriker>(1, false, 1.2f),
        SpawnSetRoleDefinition.Custom<HdInfantry>(99, false, 3.2f),
    ];
}
