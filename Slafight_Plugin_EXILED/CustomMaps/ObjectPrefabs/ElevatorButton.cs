using System;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;
using PrimitiveObjectToy = LabApi.Features.Wrappers.PrimitiveObjectToy;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>
/// 好きな場所に置けるエレベーターのボタンです。権限・ロック・ヒント表示は UDoor のボタンと同じ項目が使えます。
/// </summary>
public sealed class ElevatorButton : UsefulDoorObject
{
    private static readonly Vector3 ModelSize = new(0.14f, 0.2f, 0.05f);
    private static readonly Color ModelColor = new(0.12f, 0.55f, 0.95f);

    private PrimitiveObjectToy model;

    public ElevatorButton() => InteractionSize = new Vector3(0.3f, 0.35f, 0.3f);

    /// <summary>動かすエレベーターの名前です。</summary>
    public string Lift { get; set; } = "main";

    /// <summary>
    /// 行き先です。階の名前・階番号・<c>next</c>（次の階）・<c>here</c>（ボタンに一番近い階へ呼ぶ）。
    /// </summary>
    public string Target { get; set; } = "here";

    /// <summary>目印の青い板を出します。自作モデルに重ねるときは false にしてください。</summary>
    public bool ShowModel { get; set; } = true;

    public override void SyncManagedObjects()
    {
        base.SyncManagedObjects();
        PlaceModel();
    }

    protected override void OnSetup()
    {
        base.OnSetup();
        if (!ShowModel || Marker == null)
            return;

        model = PrimitiveObjectToy.Create(networkSpawn: false);
        model.Type = AdminToys.PrimitiveToyType.Cube;
        model.Color = ModelColor;
        model.Flags = AdminToys.PrimitiveFlags.Visible;
        PlaceModel();
        model.Spawn();
    }

    protected override void Interact(Player player)
    {
        CustomElevator elevator = ElevatorAuthoring.FindFrom(Lift, Marker);
        if (elevator == null)
        {
            Log.Warn($"[ElevatorButton] エレベーター '{Lift}' が見つかりません。");
            return;
        }

        CustomElevator.Stop stop = string.Equals(Target?.Trim(), "here", StringComparison.OrdinalIgnoreCase)
            ? elevator.GetNearestStop(Position)
            : elevator.FindStop(Target);

        if (stop == null)
            Log.Warn($"[ElevatorButton] エレベーター '{Lift}' に階 '{Target}' がありません。");
        else
            elevator.Call(stop, player);
    }

    protected override void OnDestroy()
    {
        model?.Destroy();
        model = null;
        base.OnDestroy();
    }

    protected override void OnRoundRestarting()
    {
        model = null;
        base.OnRoundRestarting();
    }

    private void PlaceModel()
    {
        if (model == null || model.IsDestroyed || Marker == null)
            return;

        Transform source = Marker.transform;
        model.Transform.SetPositionAndRotation(source.position, source.rotation);
        model.Transform.localScale = Vector3.Scale(ModelSize, source.lossyScale);
    }
}
