using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.SpawnSets.ChaosInsurgents;

/// <summary>
/// カオス側の初回ウェーブでのみ抽選に出る先遣侵入部隊（Security Team の対となる初回波）です。
/// </summary>
public sealed class ChaosIntruderWaveSet : SpawnSet
{
    public override string Name => "Chaos Intruder";
    public override string Description => "カオス・インサージェンシーの先遣侵入部隊です。";
    public override Faction RespawnFaction => Faction.FoundationEnemy;
    public override int RespawnWeight => 999;
    public override float RespawnRatio => 1.0f;
    public override SpawnVehicle Vehicle => SpawnVehicle.ChaosVan;
    public override string Theme => AudioPaths.WaveThemes.Chaos;

    protected override bool TriggerCondition() => WaveCount(Faction.FoundationEnemy) == 0;

    protected override void BuildAnnouncement(SpawnAnnouncement a) =>
        a.Cassie($"Attention All personnel . Detected {a.SpawnCount} Chaos Insurgency Intruder Forces in Gate A . Please Terminate Them")
         .Subtitle($"全職員に通達。Gate A に {a.SpawnCount} 人の{SpawnAnnouncement.Colored("カオス先遣侵入班", CustomTeam.Get<ChaosTeam>().Color)}が検出されました。")
         .Line("見つけ次第終了してください。");

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<ChaosSignal>(1, true),
        SpawnSetRoleDefinition.Custom<ChaosIntruder>(99, false),
    ];
}
