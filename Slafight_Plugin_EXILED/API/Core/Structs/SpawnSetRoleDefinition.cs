using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Handlers;

namespace Slafight_Plugin_EXILED.API.Core.Structs;

/// <summary>
/// <see cref="SpawnSet"/> に並べる 1 行分の役職定義です。count が人数上限、Weight が出やすさです。
/// </summary>
public readonly struct SpawnSetRoleDefinition
{
    private readonly Func<Player, bool> spawn;

    private readonly Func<SpawnRoleContext, bool> condition;

    private readonly bool withoutVehicle;

    private SpawnSetRoleDefinition(
        Func<Player, bool> spawn,
        int count,
        bool isForced,
        float weight,
        Func<SpawnRoleContext, bool> condition = null,
        IReadOnlyList<SpawnSetRoleDefinition> poolEntries = null,
        bool withoutVehicle = false)
    {
        this.spawn = spawn;
        this.condition = condition;
        Count = count;
        IsForced = isForced;
        Weight = weight;
        PoolEntries = poolEntries;
        this.withoutVehicle = withoutVehicle;
    }

    /// <summary>
    /// グループ枠 (<see cref="Pool(int, SpawnSetRoleDefinition[])"/>) の候補一覧です。通常行は null。
    /// </summary>
    public IReadOnlyList<SpawnSetRoleDefinition> PoolEntries { get; }

    /// <summary>
    /// この行を何人まで割り当てるかです。上限の役割も兼ねます。
    /// </summary>
    public int Count { get; }

    /// <summary>
    /// 重み抽選を通さず、他の行より先に 1 人ずつ確保するかどうかです。
    /// </summary>
    public bool IsForced { get; }

    /// <summary>
    /// 抽選の重みです。既定の 1 なら他の行と等確率。
    /// 0 以下にすると <see cref="IsForced"/> でない限り選ばれません。
    /// </summary>
    public float Weight { get; }

    /// <summary>
    /// バニラ役職を割り当てます。
    /// </summary>
    public static SpawnSetRoleDefinition Vanilla(
        RoleTypeId role,
        int count = 1,
        bool isForced = false,
        float weight = 1f)
    {
        return new SpawnSetRoleDefinition(
            player =>
            {
                int previousLife = player.LifeIdentifier;

                if (WaveSpawnContext.Current is { } context && context.CanBoard)
                {
                    RoleSpawnFlags flags = RoleSpawnFlags.AssignInventory | RoleSpawnFlags.UseSpawnpoint |
                                           context.IntroScreenFlag;
                    context.SetRole(player, role, flags);
                }
                else
                {
                    SpawnReason reason = FirstRolesHandler.IsAssigningFirstRoles
                        ? SpawnReason.RoundStart
                        : SpawnReason.ForceClass;
                    player.Role.Set(role, reason, RoleSpawnFlags.All);
                }

                return player.Role.Type == role && player.LifeIdentifier != previousLife;
            },
            count,
            isForced,
            weight);
    }

    /// <summary>
    /// カスタム役職を割り当てます。割り当てごとに新しいインスタンスが作られます。
    /// </summary>
    public static SpawnSetRoleDefinition Custom<T>(
        int count = 1,
        bool isForced = false,
        float weight = 1f)
        where T : CustomRole, new()
    {
        return new SpawnSetRoleDefinition(
            player => CustomRole.Spawn<T>(player) is not null,
            count,
            isForced,
            weight);
    }

    /// <summary>
    /// 複数の役職候補を 1 つの枠としてまとめます。この行が選ばれるたび、中の候補から重み抽選で 1 つを割り当てます。
    /// </summary>
    public static SpawnSetRoleDefinition Pool(
        int count = 1,
        bool isForced = false,
        float weight = 1f,
        params SpawnSetRoleDefinition[] entries)
    {
        return new SpawnSetRoleDefinition(
            spawn: null,
            count,
            isForced,
            weight,
            poolEntries: entries ?? []);
    }

    /// <summary>
    /// 複数の役職候補を 1 つの枠としてまとめます。この行が選ばれるたび、中の候補から重み抽選で 1 つを割り当てます。
    /// </summary>
    public static SpawnSetRoleDefinition Pool(int count, params SpawnSetRoleDefinition[] entries) =>
        Pool(count, isForced: false, weight: 1f, entries);

    /// <summary>
    /// 条件を満たす間だけ抽選枠に入れます。重ねると AND になります。
    /// </summary>
    public SpawnSetRoleDefinition When(Func<SpawnRoleContext, bool> predicate)
    {
        if (predicate is null)
            return this;

        Func<SpawnRoleContext, bool> previous = condition;

        return new SpawnSetRoleDefinition(
            spawn,
            Count,
            IsForced,
            Weight,
            previous is null ? predicate : context => previous(context) && predicate(context),
            PoolEntries,
            withoutVehicle);
    }

    /// <summary>
    /// この行だけ <see cref="SpawnSet.Vehicle"/> に乗せず、役職側のスポーン位置に出します。
    /// グループ枠に付けると、中の候補すべてに効きます。
    /// </summary>
    public SpawnSetRoleDefinition WithoutVehicle() => new(
        spawn,
        Count,
        IsForced,
        Weight,
        condition,
        PoolEntries?.Select(entry => entry.WithoutVehicle()).ToArray(),
        withoutVehicle: true);

    /// <summary>
    /// この実行で <paramref name="count"/> 人割り当てた後から抽選枠に入れます。
    /// <c>AfterSpawned(1)</c> なら 2 人目以降。
    /// </summary>
    public SpawnSetRoleDefinition AfterSpawned(int count) => When(context => context.SpawnedCount >= count);

    /// <summary>
    /// この実行の総人数が <paramref name="count"/> 人以上のときだけ抽選枠に入れます。
    /// </summary>
    public SpawnSetRoleDefinition MinPlanned(int count) => When(context => context.PlannedCount >= count);

    /// <summary>
    /// 条件を満たしているか。条件が無ければ常に true。
    /// </summary>
    public bool Allows(SpawnRoleContext context) => condition is null || condition(context);

    /// <summary>
    /// 割り当てを実行します。
    /// </summary>
    public bool SpawnFor(Player player)
    {
        if (spawn is null)
            return false;

        using (WaveSpawnContext.Push(withoutVehicle ? null : WaveSpawnContext.Current))
            return spawn(player);
    }
}
