using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

namespace Slafight_Plugin_EXILED.SpawnSets.ChaosInsurgents;

/// <summary>
/// ラウンド最初の増援がカオス側なら、必ず来る先遣侵入部隊（Security Team の対となる初回波）です。
/// </summary>
public sealed class ChaosIntruderWaveSet : SpawnSet
{
    public override string Name => "Chaos Intruder";
    public override string Description => "カオス・インサージェンシーの先遣侵入部隊です。";
    public override Faction RespawnFaction => Faction.FoundationEnemy;
    public override int RespawnWeight => 100;
    public override bool IsGuaranteed => true;
    public override float RespawnRatio => 1.0f;
    public override SpawnVehicle Vehicle => SpawnVehicle.ChaosVan;
    public override string Theme => AudioPaths.WaveThemes.Chaos;

    protected override bool TriggerCondition() => IsOpeningWave;

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<ChaosSignal>(1, true),
        SpawnSetRoleDefinition.Custom<ChaosIntruder>(99, false),
    ];
}
