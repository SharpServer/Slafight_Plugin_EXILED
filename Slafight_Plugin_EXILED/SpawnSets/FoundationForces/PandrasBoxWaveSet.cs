using System.Collections.Generic;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Omega7;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;

namespace Slafight_Plugin_EXILED.SpawnSets.FoundationForces;

/// <summary>
/// 機動部隊 Omega-7 "Pandora's Box" の特殊出撃波です。
/// 通常抽選では出ず、Alpha Warhead 起爆時イベントまたは手動コマンドから投入されます。
/// </summary>
public sealed class PandrasBoxWaveSet : SpawnSet
{
    public override string Name => "Pandora's Box";
    public override string Description => "SCP-076 を擁する機動部隊 Omega-7 \"Pandora's Box\" です。";
    public override Faction RespawnFaction => Faction.FoundationStaff;
    public override int RespawnWeight => 0;
    public override int TriggerLimit => 1;
    public override float RespawnRatio => 1.0f;
    public override SpawnVehicle Vehicle => SpawnVehicle.NtfChopper;
    public override string Theme => AudioPaths.WaveThemes.Pdx;

    protected override void BuildAnnouncement(SpawnAnnouncement a) =>
        a.Cassie("MtfUnit Omega 7 designated hand r _SUFFIX_PLURAL_REGULAR o _SUFFIX_PLURAL_SYLLABIC HasEntered AllRemaining .")
         .Subtitle($"{SpawnAnnouncement.Colored("機動部隊Omega-7 \"Pandora's Box\"", ServerColors.Carmine)}が施設に到着しました。");

    public override IReadOnlyList<SpawnSetRoleDefinition> SpawnRoles =>
    [
        SpawnSetRoleDefinition.Custom<Scp076>(1, true),
        SpawnSetRoleDefinition.Custom<PdxWarden>(1, true),
        SpawnSetRoleDefinition.Custom<PdxWatcher>(99, false),
    ];
}
