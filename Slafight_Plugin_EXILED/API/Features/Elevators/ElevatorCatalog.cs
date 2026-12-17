using System;
using System.Collections.Generic;
using Interactables.Interobjects;
using Mirror;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>かごの種類です。大きさ・見た目・移動時間・音は種類ごとにクライアント側で固定されています。</summary>
public enum ElevatorStyle
{
    /// <summary>指定なし。<see cref="Standard"/> として扱います。</summary>
    Auto,

    /// <summary>LCZ / 049 の標準かご。移動 4 秒。</summary>
    Standard,

    /// <summary>標準かごの Gate 用バリエーション。移動 4 秒。</summary>
    Gates,

    /// <summary>15.0 の Gate A かご。移動 5.5 秒。</summary>
    GateA,

    /// <summary>15.0 の Gate B 大型貨物台（屋根なし、約 8m 四方）。移動 11.2 秒。</summary>
    GateB,

    /// <summary>核サイロのかご。移動 8 秒。</summary>
    Nuke,

    /// <summary>HCZ サーバールームの小型貨物。移動 4 秒。</summary>
    Cargo,

    /// <summary>SCP-914 のかご。移動 4 秒。</summary>
    Scp914,
}

/// <summary>階に置く外扉の種類です。</summary>
public enum ElevatorDoorStyle
{
    /// <summary>かごの種類に合わせて選びます。</summary>
    Auto,

    /// <summary>外扉も呼び出しパネルも置きません。自作の扉や <c>ElevatorButton</c> を使うとき向けです。</summary>
    None,

    /// <summary>LCZ の標準外扉（呼び出しパネル付き）。</summary>
    Standard,

    /// <summary>Gate A の両開き外扉（呼び出しパネル付き）。</summary>
    GateA,

    /// <summary>扉板なしの呼び出しパネルだけ。核サイロと同じ形です。</summary>
    Panel,
}

/// <summary>階から階への動き方です。</summary>
public enum ElevatorTravel
{
    /// <summary>真上・真下の階へは <see cref="Seamless"/>、それ以外や途中に床・壁がある区間は <see cref="Shaft"/>。</summary>
    Auto,

    /// <summary>本家と同じ。出発階から上下へ抜け、途中で到着階のシャフトへ移ります。2 地点はどこでも構いません。</summary>
    Shaft,

    /// <summary>
    /// 途中で飛ばず、2 地点の間を実際に移動します。真上・真下と、かごの向きに沿った前後（トラム）・斜めに対応します。
    /// 横滑りと、前後移動で階ごとに向きが違う構成はできないので、その区間だけ <see cref="Shaft"/> になります。
    /// 乗っている人が地形に当たる区間も同じです。
    /// </summary>
    Seamless,
}

/// <summary>かご・外扉・見えないレール用の扉の Prefab をまとめた表です。値はサーバーの Prefab から読みます。</summary>
public static class ElevatorCatalog
{
    private const uint StandardDoorAsset = 3404893689;
    private const uint GateADoorAsset = 3491221603;
    private const uint PanelDoorAsset = 691108850;
    private const uint DiagonalDoorAsset = 1196041917;

    private static readonly Dictionary<ElevatorStyle, StyleEntry> Styles = new()
    {
        [ElevatorStyle.Standard] = new StyleEntry(2588580243, StandardDoorAsset, ElevatorDoorStyle.Standard, 2.35f, 1.8f, -2.2f, 1.8f),
        [ElevatorStyle.Gates] = new StyleEntry(1757973841, StandardDoorAsset, ElevatorDoorStyle.Standard, 2.35f, 1.8f, -2.2f, 1.8f),
        [ElevatorStyle.GateA] = new StyleEntry(2731931609, GateADoorAsset, ElevatorDoorStyle.GateA, 2.35f, 1.8f, -2.1f, 2.2f),
        [ElevatorStyle.GateB] = new StyleEntry(3241267286, DiagonalDoorAsset, ElevatorDoorStyle.Panel, 4.9f, 3.7f, -4f, 4f),
        [ElevatorStyle.Nuke] = new StyleEntry(912031041, PanelDoorAsset, ElevatorDoorStyle.Panel, 2.35f, 1.65f, -1.65f, 1.65f),
        [ElevatorStyle.Cargo] = new StyleEntry(1323017091, PanelDoorAsset, ElevatorDoorStyle.Panel, 2.35f, 1.65f, -0.7f, 1.65f),
        [ElevatorStyle.Scp914] = new StyleEntry(1939239137, StandardDoorAsset, ElevatorDoorStyle.Standard, 2.35f, 1.8f, -2.2f, 1.8f),
    };

    /// <summary>使えるかごの種類（<see cref="ElevatorStyle.Auto"/> を除く）。</summary>
    public static IReadOnlyCollection<ElevatorStyle> All => Styles.Keys;

    /// <summary>移動そのものにかかる秒数です。扉の開閉は含みません。クライアント側で固定されているので変更できません。</summary>
    public static float GetTravelTime(ElevatorStyle style) => GetChamberPrefab(style)._travelTime;

    /// <summary>呼んでから乗り降りできるようになるまでの秒数です。扉の開閉を含みます。</summary>
    public static float GetTotalTime(ElevatorStyle style)
    {
        ElevatorChamber prefab = GetChamberPrefab(style);
        return prefab._doorCloseTime + prefab._travelTime + prefab._doorOpenTime + prefab._serverLagCompensation;
    }

    /// <summary>出入口の中心（床の高さ）から見た、かご原点のローカル位置です。</summary>
    public static Vector3 GetCabinOffset(ElevatorStyle style)
        => GetPrefab<ElevatorDoor>(Entry(style).OffsetSource)._targetPosition;

    internal static ElevatorStyle Resolve(ElevatorStyle style) => style == ElevatorStyle.Auto ? ElevatorStyle.Standard : style;

    internal static ElevatorDoorStyle Resolve(ElevatorDoorStyle door, ElevatorStyle style)
        => door == ElevatorDoorStyle.Auto ? Entry(style).DefaultDoor : door;

    internal static ElevatorChamber GetChamberPrefab(ElevatorStyle style)
        => GetPrefab<ElevatorChamber>(Entry(style).ChamberAsset);

    /// <summary>レール用扉の潰れた当たり判定を逃がす、かご中心から後方への距離です。</summary>
    internal static float GetBackDepth(ElevatorStyle style) => Entry(style).BackDepth;

    /// <summary>かごの内側で人が立てる範囲です。出入口の中心から見た値で、高さは含みません（Prefab の当たり判定の実測値）。</summary>
    internal static Bounds GetPassengerSpace(ElevatorStyle style)
    {
        StyleEntry entry = Entry(style);
        return new Bounds(
            new Vector3(0f, 0f, GetCabinOffset(style).z + (entry.InnerBack + entry.InnerFront) * 0.5f),
            new Vector3(entry.InnerHalfWidth * 2f, 0f, entry.InnerFront - entry.InnerBack));
    }

    internal static ElevatorDoor GetDoorPrefab(ElevatorDoorStyle door) => GetPrefab<ElevatorDoor>(door switch
    {
        ElevatorDoorStyle.Standard => StandardDoorAsset,
        ElevatorDoorStyle.GateA => GateADoorAsset,
        ElevatorDoorStyle.Panel => PanelDoorAsset,
        _ => throw new ArgumentOutOfRangeException(nameof(door), door, "外扉の Prefab がありません。"),
    });

    /// <summary>レール用の扉です。縦はパネルだけの扉、前後・斜めは Gate B の斜め扉を使います。</summary>
    internal static ElevatorDoor GetRailPrefab(bool diagonal)
        => GetPrefab<ElevatorDoor>(diagonal ? DiagonalDoorAsset : PanelDoorAsset);

    private static StyleEntry Entry(ElevatorStyle style) => Styles[Resolve(style)];

    private static T GetPrefab<T>(uint assetId) where T : Component
    {
        if (NetworkClient.prefabs.TryGetValue(assetId, out GameObject prefab) && prefab != null &&
            prefab.TryGetComponent(out T component))
            return component;

        throw new InvalidOperationException(
            $"エレベーターの Prefab {assetId} ({typeof(T).Name}) がありません。ゲームの更新で番号が変わった可能性があります。");
    }

    private readonly struct StyleEntry(
        uint chamberAsset, uint offsetSource, ElevatorDoorStyle defaultDoor, float backDepth,
        float innerHalfWidth, float innerBack, float innerFront)
    {
        public readonly uint ChamberAsset = chamberAsset;
        public readonly uint OffsetSource = offsetSource;
        public readonly ElevatorDoorStyle DefaultDoor = defaultDoor;
        public readonly float BackDepth = backDepth;
        public readonly float InnerHalfWidth = innerHalfWidth;
        public readonly float InnerBack = innerBack;
        public readonly float InnerFront = innerFront;
    }
}
