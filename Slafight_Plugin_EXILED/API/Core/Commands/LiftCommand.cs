using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Exiled.API.Features;
using ProjectMER.Features;
using ProjectMER.Features.Enums;
using ProjectMER.Features.Extensions;
using ProjectMER.Features.Objects;
using ProjectMER.Features.Serializable;
using ProjectMER.Features.ToolGun;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;
using UnityEngine;
using LabPlayer = LabApi.Features.Wrappers.Player;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>
/// エレベーターを置く・動かす・調べる運営コマンドです。置いた階やボタンは MER のマーカーになるので、<c>mp save</c> で保存できます。
/// </summary>
public sealed class LiftCommand : CommandBase
{
    private const string TestId = "test";
    private const float YawSnap = 15f;

    /// <summary>1 台全体に効く <see cref="ElevatorStop"/> の項目。残りは階ごとの項目。</summary>
    private static readonly HashSet<string> LiftOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(ElevatorStop.Style), nameof(ElevatorStop.Travel), nameof(ElevatorStop.ShaftHeight), nameof(ElevatorStop.AutoReturn),
        nameof(ElevatorStop.AutoCycle), nameof(ElevatorStop.Permissions), nameof(ElevatorStop.RequireAll),
    };

    private static readonly string[] StopOptions =
    [
        nameof(ElevatorStop.Name), nameof(ElevatorStop.Order), nameof(ElevatorStop.Door), nameof(ElevatorStop.Locked), nameof(ElevatorStop.Start),
    ];

    public override Type Parent => typeof(RootCommand);

    public override string Command => "lift";

    public override string[] Aliases => ["elevator", "ev"];

    public override string Usage => "lift <list|info|styles|test|add|button|prop|set|align|call|tp|lock|unlock|remove|help>";

    public override string Description => "エレベーターを置く・動かす・調べます。詳しくは slc lift help。";

    protected override bool OnExecute(out string response)
    {
        TryGetArgument(0, out string action);
        try
        {
            switch (action?.ToLowerInvariant())
            {
                case null or "list" or "ls":
                    return List(out response);
                case "info" or "status":
                    return Info(out response);
                case "styles" or "style":
                    return Styles(out response);
                case "test" or "demo":
                    return Test(out response);
                case "add" or "stop" or "create":
                    return Add(out response);
                case "button" or "btn":
                    return Button(out response);
                case "prop":
                    return Prop(out response);
                case "set" or "mod":
                    return Set(out response);
                case "align":
                    return Align(out response);
                case "call" or "go" or "send":
                    return Call(out response);
                case "tp" or "goto":
                    return Teleport(out response);
                case "lock":
                    return SetLocked(true, out response);
                case "unlock":
                    return SetLocked(false, out response);
                case "remove" or "delete" or "del":
                    return Remove(out response);
                default:
                    response = Help();
                    return action.Equals("help", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (CommandFailure failure)
        {
            response = failure.Message;
            return false;
        }
    }

    private static string Help() =>
        """
        <b>slc lift</b> — エレベーター
          <b>list</b>                              一覧
          <b>info</b> <lift>                       階・状態の詳細
          <b>styles</b>                            かごの種類と移動時間

          <b>test</b> [種類] [高さ]                見ている床にお試し用を 1 台（保存されません）
          <b>add</b> <lift> [種類] [階の名前] [Key=Value…]
                                            見ている床に階を追加。2 つ置けば動きます
          <b>add</b> <lift> up=12                  直前の階の 12m 真上に追加（down / forward / back も可）
          <b>button</b> <lift> [行き先]            見ている所にボタンを追加（行き先: here / next / 階の名前・番号）
          <b>prop</b> <種類>                       見ている床に、動かない置物のかごを追加
          <b>set</b> <lift> [階] Key=Value…        設定を変更（階を省くと 1 台全体）
          <b>align</b> <lift>                      全部の階を 1 階の真上・真下に揃える
          <b>remove</b> <lift> [階]                削除

          <b>call</b> <lift> [階]                  動かす（省略で次の階）
          <b>tp</b> <lift>                         かごの中へ移動
          <b>lock</b> / <b>unlock</b> <lift>

        置いた階とボタンは MER のマーカーです。動かすのは mp position grab、保存は mp save <マップ名>。
        """;

    private static bool List(out string response)
    {
        if (CustomElevator.List.Count == 0)
        {
            response = "エレベーターはまだありません。slc lift test でお試し、slc lift add <名前> で作成できます。";
            return true;
        }

        var builder = new StringBuilder($"<b>エレベーター</b> ({CustomElevator.List.Count} 台)\n");
        foreach (CustomElevator elevator in CustomElevator.List.OrderBy(elevator => elevator.Id, StringComparer.OrdinalIgnoreCase))
            builder.AppendLine($"  <b>{elevator.Id}</b>  {elevator.Style}  {DescribeState(elevator)}  階: {string.Join(" / ", elevator.Stops)}");

        response = builder.ToString().TrimEnd();
        return true;
    }

    private bool Info(out string response)
    {
        CustomElevator elevator = RequireElevator(1);
        var builder = new StringBuilder($"<b>{elevator.Id}</b>  {DescribeState(elevator)}\n");
        builder.AppendLine($"  種類: {elevator.Style} (呼んでから {ElevatorCatalog.GetTotalTime(elevator.Style):0.#} 秒)  動き方: {elevator.Settings.Travel}");
        builder.AppendLine($"  乗っている人: {elevator.Players.Count()} 人");
        if (elevator.Settings.AutoReturnDelay > 0f)
            builder.AppendLine($"  {elevator.Settings.AutoReturnDelay:0.#} 秒で {elevator.StartStop} へ戻る");
        if (elevator.Settings.AutoCycleDelay > 0f)
            builder.AppendLine($"  {elevator.Settings.AutoCycleDelay:0.#} 秒ごとに自動運転");
        foreach (CustomElevator.Stop stop in elevator.Stops)
        {
            string marks = (stop == elevator.Current ? " ←かご" : string.Empty) + (stop.IsLocked ? " [停止しない]" : string.Empty);
            builder.AppendLine($"  {stop.Number}. {stop}  {Format(stop.Position)} 向き {stop.Rotation.eulerAngles.y:0}°{marks}");
        }

        foreach ((CustomElevator.Stop from, CustomElevator.Stop to) in elevator.Stops.Zip(elevator.Stops.Skip(1), (from, to) => (from, to)))
        {
            if (elevator.TryGetObstacle(from, to, out Collider obstacle))
                builder.AppendLine($"  ※ {from} ⇔ {to}: 途中の '{obstacle.name}' {Format(obstacle.bounds.center)} に人が当たるので、手前で切り替えて運びます");
        }

        response = builder.ToString().TrimEnd();
        return true;
    }

    private static bool Styles(out string response)
    {
        var builder = new StringBuilder("<b>かごの種類</b>\n");
        foreach (ElevatorStyle style in ElevatorCatalog.All)
            builder.AppendLine($"  <b>{style}</b>  移動 {ElevatorCatalog.GetTravelTime(style):0.#} 秒 (扉を含めて {ElevatorCatalog.GetTotalTime(style):0.#} 秒)");
        response = builder.ToString().TrimEnd();
        return true;
    }

    private bool Test(out string response)
    {
        (Vector3 position, Quaternion rotation) = RequireLookedFloor();
        ElevatorStyle style = ElevatorStyle.Standard;
        float height = 12f;
        foreach (string token in Arguments.Skip(1))
        {
            if (TryParseStyle(token, out ElevatorStyle parsed))
                style = parsed;
            else if (!TryParseFloat(token, out height))
                throw new CommandFailure("使い方: slc lift test [種類] [高さ]。種類は slc lift styles で確認できます。");
        }

        CustomElevator.Get(TestId)?.Destroy();
        CustomElevator.Create(TestId, style,
            new CustomElevator.Stop(position, rotation, "下"),
            new CustomElevator.Stop(position + Vector3.up * height, rotation, "上"));
        response = $"お試し用エレベーター '{TestId}' ({style}) を作りました。{height:0.#}m 上と行き来します。" +
                   $"乗ってパネルを押すか、slc lift call {TestId}。消すときは slc lift remove {TestId}。";
        return true;
    }

    private bool Add(out string response)
    {
        string lift = RequireName(1);
        Dictionary<string, string> options = new() { [nameof(ElevatorStop.Lift)] = lift };
        Vector3? offset = null;
        foreach (string token in Arguments.Skip(2))
        {
            if (TryParseOffset(token, out Vector3 parsed))
                offset = (offset ?? Vector3.zero) + parsed;
            else if (TryParseOption(token, out string key, out string value))
                options[RequireStopOption(key)] = value;
            else if (TryParseStyle(token, out ElevatorStyle style))
                options[nameof(ElevatorStop.Style)] = style.ToString();
            else
                options[nameof(ElevatorStop.Name)] = token;
        }

        Vector3 position;
        Quaternion rotation;
        if (offset is { } move)
        {
            ElevatorStop origin = ObjectPrefabInstances.GetAllSnapshot().OfType<ElevatorStop>().LastOrDefault(stop => IsLift(stop.Lift, lift)) ??
                                  throw new CommandFailure($"'{lift}' の階がまだありません。最初の 1 つは床を見て slc lift add {lift} で置いてください。");
            position = origin.Position + origin.Rotation * move;
            rotation = origin.Rotation;
        }
        else
        {
            (position, rotation) = RequireLookedFloor();
        }

        CreateMarker(nameof(ElevatorStop), position, rotation, options);
        int count = FindMarkers(lift).Count;
        response = count < 2
            ? $"'{lift}' の 1 つ目の階を置きました。もう 1 つ置くと動きます（真上なら slc lift add {lift} up=12）。"
            : $"'{lift}' に階を追加しました（{count} 階）。残すには mp save <マップ名>。";
        return true;
    }

    private bool Button(out string response)
    {
        string lift = RequireName(1);
        Dictionary<string, string> options = new() { [nameof(ElevatorButton.Lift)] = lift };
        foreach (string token in Arguments.Skip(2))
        {
            if (TryParseOption(token, out string key, out string value))
                options[key] = value;
            else
                options[nameof(ElevatorButton.Target)] = token;
        }

        RaycastHit hit = RequireLook();
        Quaternion rotation = Mathf.Abs(hit.normal.y) > 0.9f ? FaceSender(hit.point) : Quaternion.LookRotation(hit.normal);
        CreateMarker(nameof(ElevatorButton), hit.point + hit.normal * 0.03f, rotation, options);
        options.TryGetValue(nameof(ElevatorButton.Target), out string target);
        response = $"'{lift}' のボタンを置きました（行き先: {target ?? "here"}）。残すには mp save <マップ名>。";
        return true;
    }

    private bool Prop(out string response)
    {
        if (!TryGetArgument(1, out string raw) || !TryParseStyle(raw, out ElevatorStyle style))
            throw new CommandFailure($"使い方: slc lift prop <{string.Join("|", ElevatorCatalog.All)}>");

        (Vector3 position, Quaternion rotation) = RequireLookedFloor();
        CreateMarker(nameof(ElevatorProp), position, rotation, new Dictionary<string, string> { [nameof(ElevatorProp.Style)] = style.ToString() });
        response = $"{style} の置物を置きました。残すには mp save <マップ名>。";
        return true;
    }

    private bool Set(out string response)
    {
        string lift = RequireName(1);
        List<MapEditorObject> markers = RequireMarkers(lift);
        string stopText = null;
        var changes = new List<(string Key, string Value)>();
        foreach (string token in Arguments.Skip(2))
        {
            if (TryParseOption(token, out string key, out string value))
                changes.Add((RequireStopOption(key), value));
            else
                stopText = token;
        }

        if (changes.Count == 0)
            throw new CommandFailure($"使い方: slc lift set <lift> [階] Key=Value…\n  1 台全体: {string.Join(", ", LiftOptions)}\n  階ごと: {string.Join(", ", StopOptions)}");

        MapEditorObject only = stopText == null ? null : RequireStopMarker(lift, stopText);
        if (only == null && changes.FirstOrDefault(change => !LiftOptions.Contains(change.Key)).Key is { } perStop)
            throw new CommandFailure($"{perStop} は階ごとの設定です。slc lift set {lift} <階> {perStop}=… のように階を指定してください。");

        foreach ((string key, string value) in changes)
        {
            foreach (MapEditorObject marker in only == null || LiftOptions.Contains(key) ? markers : [only])
                ((SerializableObjectPrefabMarker)marker.Base).Options[key] = value;
        }

        foreach (MapEditorObject marker in markers)
            marker.UpdateObjectAndCopies();

        response = $"'{lift}' に {string.Join(", ", changes.Select(change => $"{change.Key}={change.Value}"))} を設定しました。";
        return true;
    }

    private bool Align(out string response)
    {
        string lift = RequireName(1);
        CustomElevator elevator = RequireElevator(1);
        CustomElevator.Stop origin = elevator.Stops[0];
        foreach (CustomElevator.Stop stop in elevator.Stops.Skip(1).ToArray())
            MoveMarker(RequireStopMarker(lift, stop.Number.ToString(CultureInfo.InvariantCulture)),
                new Vector3(origin.Position.x, stop.Position.y, origin.Position.z), origin.Rotation);

        response = $"'{lift}' の全部の階を {origin} の真上・真下に揃えました。";
        return true;
    }

    private bool Call(out string response)
    {
        CustomElevator elevator = RequireElevator(1);
        TryGetArgument(2, out string text);
        CustomElevator.Stop stop = elevator.FindStop(text) ??
                                   throw new CommandFailure($"'{elevator.Id}' に階 '{text}' はありません。階: {string.Join(" / ", elevator.Stops)}");
        if (stop == elevator.Current && !elevator.IsMoving)
            throw new CommandFailure($"'{elevator.Id}' はもう {stop} にいます。");
        if (!elevator.Call(stop, Sender, force: true))
            throw new CommandFailure($"'{elevator.Id}' の出発はプラグインに止められました。");

        response = $"'{elevator.Id}' を {stop} へ動かします。";
        return true;
    }

    private bool Teleport(out string response)
    {
        CustomElevator elevator = RequireElevator(1);
        if (Sender is not { IsAlive: true })
            throw new CommandFailure("生きているプレイヤーから実行してください。");

        Sender.Position = elevator.BoardingPosition;
        response = $"'{elevator.Id}' のかごへ移動しました。";
        return true;
    }

    private bool SetLocked(bool isLocked, out string response)
    {
        CustomElevator elevator = RequireElevator(1);
        elevator.IsLocked = isLocked;
        response = isLocked ? $"'{elevator.Id}' をロックしました。" : $"'{elevator.Id}' のロックを外しました。";
        return true;
    }

    private bool Remove(out string response)
    {
        string lift = RequireName(1);
        if (TryGetArgument(2, out string stopText))
        {
            ToolGunHandler.DeleteObject(RequireStopMarker(lift, stopText));
            response = $"'{lift}' の {stopText} を削除しました。";
            return true;
        }

        List<MapEditorObject> markers = FindMarkers(lift);
        foreach (MapEditorObject marker in markers)
            ToolGunHandler.DeleteObject(marker);

        if (markers.Count == 0)
            RequireElevator(1).Destroy();

        response = $"'{lift}' を削除しました。";
        return true;
    }

    private static string DescribeState(CustomElevator elevator)
        => (elevator.IsMoving ? $"{elevator.Current} → {elevator.Destination}" : $"{elevator.Current} に停止中") +
           (elevator.IsLocked ? " [ロック]" : string.Empty);

    private string RequireName(int index) => TryGetArgument(index, out string name)
        ? name
        : throw new CommandFailure("エレベーターの名前を指定してください。例: slc lift add main");

    private CustomElevator RequireElevator(int index)
    {
        if (TryGetArgument(index, out string id))
            return CustomElevator.Get(id) ?? throw new CommandFailure($"エレベーター '{id}' はありません。slc lift list で確認してください。");

        // 中にいるか 1 台しかなければ、名前を省ける。
        CustomElevator inside = Sender == null ? null : CustomElevator.GetAt(Sender.Position);
        return inside ?? (CustomElevator.List.Count == 1 ? CustomElevator.List.First() : throw new CommandFailure("エレベーターの名前を指定してください。slc lift list で確認できます。"));
    }

    private RaycastHit RequireLook()
        => Sender != null && ToolGunHandler.Raycast(LabPlayer.Get(Sender.ReferenceHub), out RaycastHit hit)
            ? hit
            : throw new CommandFailure("置きたい場所を見ながら、ゲーム内から実行してください。");

    /// <summary>見ている所の床と、こちらを向く角度。壁を見ていたら、その手前の床にする。</summary>
    private (Vector3 Position, Quaternion Rotation) RequireLookedFloor()
    {
        RaycastHit hit = RequireLook();
        Vector3 point = hit.point;
        if (hit.normal.y < 0.5f && ToolGunHandler.Raycast(hit.point + hit.normal * 0.3f, Vector3.down, out RaycastHit floor))
            point = floor.point;

        return (point, FaceSender(point));
    }

    private Quaternion FaceSender(Vector3 from)
    {
        Vector3 toSender = Sender.Position - from;
        float yaw = Mathf.Atan2(toSender.x, toSender.z) * Mathf.Rad2Deg;
        return Quaternion.Euler(0f, Mathf.Round(yaw / YawSnap) * YawSnap, 0f);
    }

    private void CreateMarker(string prefabType, Vector3 position, Quaternion rotation, Dictionary<string, string> options)
    {
        MapEditorObject created = ToolGunHandler.CreateObjectAndGet(position, ToolGunObjectType.ObjectPrefabMarker) ??
                                  throw new CommandFailure("MER のマーカーを作れませんでした。");
        var marker = (SerializableObjectPrefabMarker)created.Base;
        marker.PrefabType = prefabType;
        marker.Options = options;
        MoveMarker(created, position, rotation);
        if (Sender != null)
            ToolGunHandler.SelectObject(LabPlayer.Get(Sender.ReferenceHub), created);
    }

    private static void MoveMarker(MapEditorObject marker, Vector3 position, Quaternion rotation)
    {
        marker.Base.Position = marker.Room.GetRelativePosition(position);
        marker.Base.Rotation = (Quaternion.Inverse(marker.Room.GetAbsoluteRotation(Vector3.zero)) * rotation).eulerAngles;
        marker.UpdateObjectAndCopies();
    }

    private static List<MapEditorObject> FindMarkers(string lift) =>
    [
        .. MapUtils.LoadedMaps.Values
            .SelectMany(map => map.SpawnedObjects)
            .Where(spawned => spawned != null && spawned.Base is SerializableObjectPrefabMarker marker &&
                              ObjectPrefabRegistry.TryResolveExact(marker.PrefabType, out ObjectPrefabDescriptor descriptor, out _) &&
                              descriptor.PrefabType == typeof(ElevatorStop) &&
                              IsLift(marker.Options.TryGetValue(nameof(ElevatorStop.Lift), out string name) ? name : "main", lift)),
    ];

    private static List<MapEditorObject> RequireMarkers(string lift)
    {
        List<MapEditorObject> markers = FindMarkers(lift);
        return markers.Count > 0
            ? markers
            : throw new CommandFailure($"'{lift}' の階は MER のマップにありません（Schematic 内の階は Unity で、test やプラグインのものはコードで変更します）。");
    }

    private static MapEditorObject RequireStopMarker(string lift, string stopText)
    {
        List<MapEditorObject> markers = RequireMarkers(lift);
        CustomElevator.Stop stop = CustomElevator.Get(lift)?.FindStop(stopText) ?? throw new CommandFailure($"'{lift}' に階 '{stopText}' はありません。");
        return markers.FirstOrDefault(marker => (marker.transform.position - stop.Position).sqrMagnitude < 0.01f) ??
               throw new CommandFailure($"'{stopText}' は Schematic の中の階なので、ここからは変更できません。");
    }

    private static bool IsLift(string name, string lift) => string.Equals(name?.Trim(), lift, StringComparison.OrdinalIgnoreCase);

    private static string RequireStopOption(string key)
        => LiftOptions.Concat(StopOptions).FirstOrDefault(option => option.Equals(key, StringComparison.OrdinalIgnoreCase)) ??
           throw new CommandFailure($"設定 '{key}' はありません。使えるもの: {string.Join(", ", LiftOptions.Concat(StopOptions))}");

    private static bool TryParseOption(string token, out string key, out string value)
    {
        int separator = token.IndexOf('=');
        key = separator > 0 ? token[..separator].Trim() : string.Empty;
        value = separator > 0 ? token[(separator + 1)..].Trim() : string.Empty;
        return separator > 0;
    }

    private static bool TryParseOffset(string token, out Vector3 offset)
    {
        offset = Vector3.zero;
        if (!TryParseOption(token, out string key, out string value) || !TryParseFloat(value, out float distance))
            return false;

        Vector3? direction = key.ToLowerInvariant() switch
        {
            "up" => Vector3.up,
            "down" => Vector3.down,
            "forward" or "fwd" => Vector3.forward,
            "back" => Vector3.back,
            _ => null,
        };
        offset = (direction ?? Vector3.zero) * distance;
        return direction != null;
    }

    private static bool TryParseStyle(string token, out ElevatorStyle style)
        => Enum.TryParse(token, ignoreCase: true, out style) && style != ElevatorStyle.Auto && Enum.IsDefined(typeof(ElevatorStyle), style) && !char.IsDigit(token[0]);

    private static bool TryParseFloat(string token, out float value)
        => float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !float.IsNaN(value) && !float.IsInfinity(value);

    private static string Format(Vector3 value)
        => string.Format(CultureInfo.InvariantCulture, "({0:0.#}, {1:0.#}, {2:0.#})", value.x, value.y, value.z);

    /// <summary>実行者へそのまま返す失敗理由です。</summary>
    private sealed class CommandFailure(string message) : Exception(message);
}
