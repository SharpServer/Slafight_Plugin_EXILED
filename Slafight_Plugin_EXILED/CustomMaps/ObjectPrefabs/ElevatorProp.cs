using Interactables.Interobjects;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>動かない置物のかごです。位置と向きは <see cref="ElevatorStop"/> と同じく、出入口の中心の床と外へ出る方向です。</summary>
public sealed class ElevatorProp : ObjectPrefab
{
    private ElevatorChamber chamber;
    private ElevatorStyle spawnedStyle;

    /// <summary>かごの種類です。</summary>
    public ElevatorStyle Style { get; set; }

    public override bool FollowMarkerTransform => false;

    protected override float SetupDelay => 0f;

    public override void SyncManagedObjects()
    {
        base.SyncManagedObjects();
        if (chamber == null)
            return;

        if (spawnedStyle != Style)
            Spawn();
        else
            CustomElevator.MoveProp(chamber, Style, Position, Rotation);
    }

    protected override void OnSetup() => Spawn();

    protected override void OnDestroy() => Despawn();

    protected override void OnRoundRestarting() => chamber = null;

    private void Spawn()
    {
        Despawn();
        chamber = CustomElevator.SpawnProp(Style, Position, Rotation);
        spawnedStyle = Style;
    }

    private void Despawn()
    {
        if (chamber != null)
            CustomElevator.DestroyProp(chamber);
        chamber = null;
    }
}
