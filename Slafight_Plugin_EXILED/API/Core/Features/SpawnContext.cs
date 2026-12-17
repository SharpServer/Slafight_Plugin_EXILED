using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using PlayerRoles;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// 「いまどの波が出やすいか」を決める状況です。波ごとの重みを上書きします。
/// </summary>
public abstract class SpawnContext
{
    private static SpawnSet[] waves;

    /// <summary>
    /// 現在の状況です。既定は <see cref="DefaultContext"/>。
    /// </summary>
    public static SpawnContext Active { get; private set; } = new DefaultContext();

    /// <summary>
    /// 表示名です。
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// 宣言されている波をすべて返します。1 度だけ生成して使い回します。
    /// </summary>
    public static IReadOnlyList<SpawnSet> AllWaves => waves ??= BuildWaves();

    /// <summary>
    /// 状況を切り替えます。
    /// </summary>
    public static void Activate<T>() where T : SpawnContext, new() => Active = new T();

    /// <summary>
    /// 生成済みの状況に切り替えます。
    /// 実行時に型が決まる経路 (コマンド・マップデータ) で使います。
    /// </summary>
    public static void Apply(SpawnContext context) => Active = context ?? new DefaultContext();

    /// <summary>
    /// 既定の状況に戻します。
    /// </summary>
    public static void Reset() => Active = new DefaultContext();

    /// <summary>
    /// 型で波を引きます。
    /// </summary>
    public static SpawnSet Wave<T>() where T : SpawnSet => AllWaves.FirstOrDefault(wave => wave is T);

    /// <summary>
    /// 名前で波を引きます。RA コマンドやマップデータのように、文字列から指す経路で使います。
    /// </summary>
    public static SpawnSet Find(string name)
    {
        return TypeParser.TryParse<SpawnSet>(name, out Type type)
            ? AllWaves.FirstOrDefault(wave => wave.GetType() == type)
            : null;
    }

    /// <summary>
    /// 生成済みの波の一覧を捨てます。次に読まれたときに作り直されます。
    /// </summary>
    public static void Invalidate() => waves = null;

    /// <summary>
    /// この状況での重みです。既定は波が名乗る <see cref="SpawnSet.EffectiveWeight"/> (条件付きの上乗せを含む)。
    /// </summary>
    public virtual int WeightOf(SpawnSet wave) => wave?.EffectiveWeight ?? 0;

    /// <summary>
    /// 条件に合う波から重み付き抽選で 1 つ選びます。<see cref="SpawnSet.CanTrigger"/> でない波は除きます。候補が無ければ null。
    /// </summary>
    /// <param name="chooseIndex">0 以上・引数未満の整数を返すもの。試験で固定したいときに差し替えます。</param>
    public SpawnSet Roll(Faction faction, bool miniWave, Func<int, int> chooseIndex)
    {
        // 重みは候補ごとに 1 回だけ計算し、抽選の途中で条件が変わらないようにする。
        List<(SpawnSet Wave, int Weight)> candidates =
        [
            .. AllWaves
                .Where(wave => wave.RespawnFaction == faction && wave.IsMiniWave == miniWave)
                .Select(wave => (Wave: wave, Weight: WeightOf(wave)))
                .Where(entry => entry.Weight > 0 && entry.Wave.CanTrigger)
        ];

        if (candidates.Any(entry => entry.Wave.IsGuaranteed))
            candidates.RemoveAll(entry => !entry.Wave.IsGuaranteed);

        if (candidates.Count == 0) return null;

        int total = candidates.Sum(entry => entry.Weight);
        int roll = chooseIndex is null ? UnityEngine.Random.Range(0, total) : chooseIndex(total);

        foreach ((SpawnSet wave, int weight) in candidates)
        {
            roll -= weight;

            if (roll < 0) return wave;
        }

        return candidates[candidates.Count - 1].Wave;
    }

    private static SpawnSet[] BuildWaves()
    {
        List<SpawnSet> collected = [];

        foreach (Type type in TypeParser.FindTypes<SpawnSet>())
        {
            try
            {
                SpawnSet candidate = (SpawnSet)Activator.CreateInstance(type);

                collected.Add(candidate);
            }
            catch (Exception exception)
            {
                Log.Error($"[Slafight] ウェーブ {type.FullName} を生成できませんでした: {exception}");
            }
        }

        return [.. collected];
    }
}

/// <summary>
/// 何も上書きしない既定の状況です。波はそれぞれの <see cref="SpawnSet.RespawnWeight"/> どおりに出ます。
/// </summary>
public sealed class DefaultContext : SpawnContext
{
    public override string Name => "Default";
}
