using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using ExiledItem = Exiled.API.Features.Items.Item;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// S-Nav 系 (300 / 310 / Ultimate) の共通基底。
/// 1 シリアル = 1 インスタンスで探知レンジ・電池消費・部屋/SCP 検知を管理します。
/// </summary>
public abstract class SnavBase : CustomItem
{
    private RadioRange mode = RadioRange.Short;

    public override ItemType BaseType => ItemType.Radio;

    // 中身は無線機でも別の道具なので、無線機と一緒に持てるようにする。
    public override bool IgnoreCategoryLimits => true;

    /// <summary>true のときスキャン実行時にラジオバッテリーを消費します。</summary>
    protected virtual bool ConsumesBattery => false;

    /// <summary>スキャン対象となるバニラ部屋タイプ一覧。</summary>
    protected abstract IReadOnlyCollection<RoomType> TargetRooms { get; }

    /// <summary>true のとき範囲内の SCP も併せて探知します。</summary>
    protected virtual bool DetectScps => false;

    /// <summary>現在の探知プリセット。</summary>
    public RadioRange CurrentMode => mode;

    protected override void RegisterEvents()
    {
        PlayerHandlers.ChangingRadioPreset += OnChangingRadioPreset;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.ChangingRadioPreset -= OnChangingRadioPreset;
        base.UnregisterEvents();
    }

    protected override void OnSelected(PlayerChangedItemEventArgs ev)
    {
        if (ExiledItem.Get(Serial) is Radio radio)
            mode = radio.Range;

        base.OnSelected(ev);
    }

    private void OnChangingRadioPreset(ChangingRadioPresetEventArgs ev)
    {
        if (ev?.Item == null || !Check(ev.Item))
            return;

        if (ConsumesBattery && ev.Radio.BatteryLevel < 10)
            return;

        mode = ev.NewValue;
        ev.Player?.ShowHint(GetRangeHint(mode), 3f);
    }

    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev)
    {
        if (!ev.Throw)
            return;

        Player? player = Player.Get(ev.Player.ReferenceHub);
        if (player == null || !player.IsSafePlayer())
            return;

        if (ExiledItem.Get(Serial) is not Radio radio)
            return;

        ev.IsAllowed = false;
        mode = radio.Range;

        if (ConsumesBattery)
        {
            byte consumption = GetConsumption(mode);
            if (radio.BatteryLevel < consumption)
            {
                player.ShowHint("<size=24><color=#ff6666>バッテリー不足！</color></size>", 3f);
                return;
            }

            radio.BatteryLevel = (byte)Mathf.Max(0, radio.BatteryLevel - consumption);
        }

        ExecuteScan(player);
    }

    private void ExecuteScan(Player player)
    {
        Vector3 origin = player.Position;
        float range = GetRange(mode);
        List<Room> rooms = DetectRoomsInRange(origin, range, TargetRooms);

        if (!DetectScps)
        {
            string text = rooms.Count > 0
                ? $"<size=23>[{mode}] 見つかった部屋：\n" +
                  string.Join("\n", rooms.Select(r => $"{r.Type.TranslateRoomName()}: {Vector3.Distance(origin, r.Position):F0}m")) +
                  "</size>"
                : $"<size=23>[{mode}] 検知された部屋なし</size>";
            player.ShowHint(text, 10f);
            return;
        }

        List<Player> scps = DetectScpsInRange(origin, range);
        string roomsText = rooms.Count > 0
            ? string.Join("\n", rooms.Select(r => $"{r.Type.TranslateRoomName()}: {Vector3.Distance(origin, r.Position):F0}m"))
            : "なし";
        string scpsText = scps.Count > 0
            ? string.Join("\n", scps.Select(p => $"{p.Nickname} ({FormatScpLabel(p)}): {Vector3.Distance(origin, p.Position):F0}m"))
            : "なし";

        player.ShowHint(
            $"<size=22>[{mode}] 検知された部屋：\n{roomsText}\n\n検知されたSCP：\n{scpsText}</size>",
            10f);
    }

    private static string FormatScpLabel(Player target)
    {
        if (CustomRole.Of(target) is { } customRole)
            return customRole.Name;

        return target.Role.Type.ToString();
    }

    private static List<Room> DetectRoomsInRange(Vector3 origin, float range, IReadOnlyCollection<RoomType> targets)
    {
        if (range <= 0f)
            return [];

        return Room.List
            .Where(r => r != null && targets.Contains(r.Type) && Vector3.Distance(origin, r.Position) <= range)
            .OrderBy(r => Vector3.Distance(origin, r.Position))
            .ToList();
    }

    private static List<Player> DetectScpsInRange(Vector3 origin, float range)
    {
        if (range <= 0f)
            return [];

        return Player.List
            .Where(p => p.IsSafePlayer() && p.IsAlive && p.IsInTeam<ScpTeam>() && Vector3.Distance(origin, p.Position) <= range)
            .OrderBy(p => Vector3.Distance(origin, p.Position))
            .ToList();
    }

    protected static float GetRange(RadioRange preset) => preset switch
    {
        RadioRange.Short => 30f,
        RadioRange.Medium => 60f,
        RadioRange.Long => 80f,
        RadioRange.Ultra => 100f,
        _ => 0f,
    };

    protected static string GetRangeHint(RadioRange preset) => preset switch
    {
        RadioRange.Short => "<size=24>近距離 (30m) 探知モード</size>",
        RadioRange.Medium => "<size=24>中距離 (60m) 探知モード</size>",
        RadioRange.Long => "<size=24>長距離 (80m) 探知モード</size>",
        RadioRange.Ultra => "<size=24>超長距離 (100m) 探知モード</size>",
        _ => string.Empty,
    };

    protected static byte GetConsumption(RadioRange preset) => preset switch
    {
        RadioRange.Short => 5,
        RadioRange.Medium => 10,
        RadioRange.Long => 15,
        RadioRange.Ultra => 25,
        _ => 40,
    };
}
