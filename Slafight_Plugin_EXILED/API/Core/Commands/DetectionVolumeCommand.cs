using System;
using System.Collections.Generic;
using System.Linq;
using AdminToys;
using CommandSystem;
using Exiled.API.Features;
using Exiled.API.Features.Toys;
using Exiled.Permissions.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>登録済みの部屋、脱出地点、トリガーポイントを可視化します。</summary>
public sealed class DetectionVolumeCommand : CommandBase
{
    private const int MaximumMarkers = 256;
    private static readonly Dictionary<int, List<Primitive>> Markers = new();

    public override Type Parent => typeof(RootCommand);
    public override string Command => "volume";
    public override string[] Aliases { get; } = ["volumes", "判定表示"];
    public override string Usage => "volume <on|off|list> [self|all]";
    public override string Description => "部屋・脱出地点・トリガーポイントの判定領域を表示します。";

    protected override bool OnExecute(out string response)
    {
        if (Arguments.Count == 0)
        {
            response = "使い方: slc volume <on|off|list> [self|all]";
            return false;
        }

        string action = Arguments.At(0).ToLowerInvariant();
        if (action == "list")
        {
            int rooms = CustomRooms.All.Count;
            int escapes = EscapeZones.All.Count;
            int triggers = CustomTriggerPoint.GetAll().Count();
            response = $"登録領域: 部屋 {rooms} 件 / 脱出地点 {escapes} 件 / トリガーポイント {triggers} 件。表示中: {Markers.Count} セッション。";
            return true;
        }

        if (Sender is null || !Sender.IsSafePlayer())
        {
            response = "この操作は安全なゲーム内プレイヤーから実行してください。";
            return false;
        }

        if (action is "off" or "clear" or "stop")
        {
            bool removed = Clear(Sender.Id);
            response = removed ? "判定領域の表示を停止しました。" : "表示中の判定領域はありません。";
            return removed;
        }

        if (action != "on" && action != "refresh")
        {
            response = "使用できる操作: on / off / list";
            return false;
        }

        bool visibleToAll = TryGetArgument(1, out string visibility) && visibility.Equals("all", StringComparison.OrdinalIgnoreCase);
        if (visibleToAll && !Sender.CheckPermission("slperm.volume.all"))
        {
            response = "全員への表示には slperm.volume.all 権限が必要です。";
            return false;
        }

        Clear(Sender.Id);
        var created = new List<Primitive>();
        foreach (CustomRoom room in CustomRooms.All)
            AddBox(created, room.Bounds, new Color(0.2f, 0.9f, 1f, 0.22f), visibleToAll ? null : Sender);

        foreach (Bounds bounds in EscapeZones.All)
            AddBox(created, bounds, new Color(0.2f, 1f, 0.25f, 0.28f), visibleToAll ? null : Sender);

        foreach (CustomTriggerPoint point in CustomTriggerPoint.GetAll())
        {
            float radius = point.Tag == EscapeZones.MapTag ? EscapeZones.DefaultRadius : 0.35f;
            AddSphere(created, point.Position, Vector3.one * (radius * 2f), new Color(1f, 0.75f, 0.15f, 0.35f), visibleToAll ? null : Sender);
            if (created.Count >= MaximumMarkers) break;
        }

        if (created.Count == 0)
        {
            response = "表示できる判定領域がありません。";
            return false;
        }

        Markers[Sender.Id] = created;
        response = $"判定領域を {created.Count} 個表示しました（{(visibleToAll ? "全員" : "自分のみ")}）。slc volume off で消去できます。";
        return true;
    }

    private static void AddBox(List<Primitive> output, Bounds bounds, Color color, Player owner)
    {
        if (output.Count >= MaximumMarkers) return;
        Primitive primitive = CreatePrimitive(PrimitiveType.Cube, bounds.center, bounds.size, color);
        SetVisibility(primitive, owner);
        output.Add(primitive);
    }

    private static void AddSphere(List<Primitive> output, Vector3 position, Vector3 size, Color color, Player owner)
    {
        if (output.Count >= MaximumMarkers) return;
        Primitive primitive = CreatePrimitive(PrimitiveType.Sphere, position, size, color);
        SetVisibility(primitive, owner);
        output.Add(primitive);
    }

    private static Primitive CreatePrimitive(PrimitiveType shape, Vector3 position, Vector3 scale, Color color)
    {
        Primitive primitive = Primitive.Create(
            parent: null,
            position: position,
            rotation: Quaternion.identity,
            scale: scale,
            type: shape == PrimitiveType.Cube ? PrimitiveToyType.Cube : PrimitiveToyType.Sphere,
            flags: PrimitiveFlags.Visible,
            color: color,
            spawn: true);
        primitive.Collidable = false;
        return primitive;
    }

    private static void SetVisibility(Primitive primitive, Player owner)
    {
        if (owner is null) return;
        primitive.InitShowState(new NetworkShowState
        {
            OwnerId = owner.Id,
            ShowToOwner = true,
            SpectatorVisibility = SpectatorVisibility.Show,
        });
    }

    private static bool Clear(int playerId)
    {
        if (!Markers.TryGetValue(playerId, out List<Primitive> markers)) return false;
        Markers.Remove(playerId);
        foreach (Primitive primitive in markers)
        {
            if (primitive == null) continue;
            try
            {
                primitive.RemoveShowState();
                primitive.Destroy();
            }
            catch (Exception exception)
            {
                Log.Debug($"[Slafight] 判定表示の消去に失敗しました: {exception.Message}");
            }
        }
        return true;
    }

    internal static void CleanupRound()
    {
        foreach (int playerId in Markers.Keys.ToArray()) Clear(playerId);
    }
}

/// <summary>ラウンド再開時に判定表示の Primitive を破棄します。</summary>
public sealed class DetectionVolumeCommandLifecycle : EventHandlerBase
{
    public override void RegisterEvents() => ServerHandlers.RestartingRound += OnRestartingRound;
    public override void UnregisterEvents() => ServerHandlers.RestartingRound -= OnRestartingRound;
    private static void OnRestartingRound() => DetectionVolumeCommand.CleanupRound();
}
