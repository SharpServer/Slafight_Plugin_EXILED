using System.Collections.Generic;
using Exiled.API.Features;
using MEC;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable.Schematics;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Interface;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>
/// Schematic をかごに載せて一緒に動かします。どれかの階のかごの中に、完成した見た目のまま置いてください。
/// 一番近い階にかごがある前提で、かごとの位置関係を決めます。
/// </summary>
public sealed class ElevatorDecor : ObjectPrefab, IObjectPrefabMarkerReceiver
{
    private const float WaitInterval = 0.25f;
    private const float WarnAfter = 5f;

    private SchematicObjectPrefabObject marker;
    private CustomElevator elevator;
    private CoroutineHandle waiting;
    private SchematicObject ownSchematic;
    private Vector3 ownPosition;
    private Quaternion ownRotation;

    /// <summary>載せるエレベーターの名前です。</summary>
    public string Lift { get; set; } = "main";

    /// <summary>載せる Schematic の名前です。空なら、このマーカーを含む Schematic 自身を載せます。</summary>
    public string SchematicToLoad { get; set; } = string.Empty;

    public override bool FollowMarkerTransform => false;

    protected override float SetupDelay => 0f;

    public void BindMarker(SchematicObjectPrefabObject source) => marker = source;

    /// <summary>かごに載せた後はかごの子として動くので、マーカーには合わせません。</summary>
    public override void SyncManagedObjects()
    {
        if (elevator is { IsDestroyed: false })
            Place(elevator);
    }

    protected override void OnSetup() => waiting = Timing.RunCoroutine(WaitForElevator());

    protected override void OnDestroy()
    {
        Timing.KillCoroutines(waiting);
        elevator = null;
        marker = null;
    }

    protected override void OnRoundRestarting() => OnDestroy();

    /// <summary>エレベーターはマーカーより後に組み上がり、編集で作り直されることもあるので、見張り続けます。</summary>
    private IEnumerator<float> WaitForElevator()
    {
        float waited = 0f;
        while (true)
        {
            if (elevator is not { IsDestroyed: false })
            {
                elevator = ElevatorAuthoring.FindFrom(Lift, marker);
                if (elevator != null)
                    Place(elevator);
                else if (waited < WarnAfter && (waited += WaitInterval) >= WarnAfter)
                    Log.Warn($"[ElevatorDecor] エレベーター '{Lift}' が見つかりません。作られるまで待ちます。");
            }

            yield return Timing.WaitForSeconds(WaitInterval);
        }
    }

    private void Place(CustomElevator target)
    {
        CustomElevator.Stop stop = target.GetNearestStop(Position);
        Quaternion toCabin = Quaternion.Inverse(stop.Rotation);

        if (string.IsNullOrWhiteSpace(SchematicToLoad))
        {
            if (TryTakeOwnSchematic(target))
                Mount(target, ownSchematic, toCabin * (ownPosition - stop.CabinPosition), toCabin * ownRotation);
            return;
        }

        if (Schematic == null && !TryLoadSchematic())
            return;

        Mount(target, Schematic, toCabin * (Position - stop.CabinPosition), toCabin * Rotation);
        Schematic.transform.localScale = Scale;
    }

    private static void Mount(CustomElevator target, SchematicObject schematic, Vector3 localPosition, Quaternion localRotation)
    {
        target.Attach(schematic.transform);
        schematic.transform.localPosition = localPosition;
        schematic.transform.localRotation = localRotation;
    }

    private bool TryTakeOwnSchematic(CustomElevator target)
    {
        if (ownSchematic != null)
            return true;

        SchematicObject own = marker != null ? marker.Schematic : null;
        if (own == null)
        {
            Log.Warn("[ElevatorDecor] SchematicToLoad を指定するか、Schematic の中に置いてください。");
            return false;
        }

        // 階ごと載せると、かごが動くたびに階も動いて止まらなくなる。
        if (ElevatorAuthoring.HasStopIn(target, own))
        {
            Log.Warn($"[ElevatorDecor] '{own.Name}' には '{Lift}' の階が入っているので、かごに載せられません。飾りだけの Schematic に分けてください。");
            return false;
        }

        own.RestoreOriginalState();
        ownSchematic = own;
        ownPosition = own.Position;
        ownRotation = own.Rotation;
        return true;
    }

    private bool TryLoadSchematic()
    {
        if (!ObjectSpawner.TrySpawnSchematic(
                new SerializableSchematic { SchematicName = SchematicToLoad.Trim(), Position = Position, Rotation = Rotation.eulerAngles, Scale = Scale },
                new SchematicSpawnOptions { OptimizePrimitives = false },
                out SchematicObject spawned))
        {
            Log.Warn($"[ElevatorDecor] Schematic '{SchematicToLoad}' を読み込めませんでした。");
            return false;
        }

        SetManagedSchematic(spawned);
        return true;
    }
}
