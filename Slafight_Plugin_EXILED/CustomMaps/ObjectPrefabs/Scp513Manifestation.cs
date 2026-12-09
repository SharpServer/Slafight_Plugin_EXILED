using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>
/// SCP-513-1 のストーキング演出 1 体分。
/// 対象プレイヤーと観戦者のみに表示され、対象へ追従します。
/// </summary>
public sealed class Scp513Manifestation : ObjectPrefab
{
    protected override string SchematicName => "SCP513";
    protected override float SetupDelay => 0f;

    public Player? TargetPlayer { get; set; }

    public Scp513Manifestation()
    {
        IsSaveable = false;
    }

    protected override void OnSetup()
    {
        if (Schematic == null || TargetPlayer == null || !TargetPlayer.IsSafePlayer())
        {
            Destroy();
            return;
        }

        Schematic.transform.SetParent(TargetPlayer.Transform, true);
        Schematic.NetworkIdentities.InitShowState(new NetworkShowState
        {
            OwnerId = TargetPlayer.Id,
            ShowToOwner = true,
            SpectatorVisibility = SpectatorVisibility.Show,
        });
    }

    protected override void OnDestroy()
    {
        Schematic?.NetworkIdentities.RemoveShowState();
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        Schematic?.NetworkIdentities.RemoveShowState();
        base.OnRoundRestarting();
    }
}
