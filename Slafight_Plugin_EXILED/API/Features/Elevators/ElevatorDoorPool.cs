using System;
using System.Collections.Generic;
using System.Linq;
using Interactables;
using Interactables.Interobjects;
using Interactables.Interobjects.DoorUtils;
using Mirror;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// クライアントの「グループごとの扉一覧」に、本家の扉より後ろの番号で並ぶ扉を用意して使い回します。
/// </summary>
/// <remarks>
/// <para>
/// かごの位置は同期されず、サーバーもクライアントも同じグループの <see cref="ElevatorDoor"/> から計算する。
/// 扉のグループは Prefab 固定なので、湧かせた扉は必ず本家のグループの一覧へ高さ順で入る。
/// そこで最初は <see cref="HighY"/> に湧かせて末尾へ並ばせ、直後に本来の位置へ移す。
/// </para>
/// <para>扉を消すと後ろの番号がずれるため、ラウンド中は消さずに <see cref="Return"/> で退避させる。</para>
/// </remarks>
internal static class ElevatorDoorPool
{
    private const float HighY = 5000f;
    private const float HighStep = 20f;

    /// <summary>サーバーだけで使うグループ番号。本家の階数や一斉操作に混ざらないようにする。</summary>
    internal const ElevatorGroup ServerGroup = (ElevatorGroup)200;

    /// <summary>
    /// レール用の扉に常時かけるロック。階番号が 2 以上だと、クライアントのパネル表示は用意された画像の範囲を超えて例外になる。
    /// 本家の扉のロックが変わったときは、その例外が本家の扉の更新まで止めてしまう。ロック中は画像を参照しないので起きない。
    /// </summary>
    internal const DoorLockReason RailLock = DoorLockReason.SpecialDoorFeature;

    private static readonly List<PooledElevatorDoor> Doors = [];
    private static readonly Dictionary<NetworkIdentity, PooledElevatorDoor> ByIdentity = [];
    private static readonly Dictionary<ElevatorGroup, int> NextOrdinal = [];

    internal static bool IsEmpty => Doors.Count == 0;

    internal static bool TryGet(NetworkIdentity identity, out PooledElevatorDoor door) => ByIdentity.TryGetValue(identity, out door);

    internal static bool TryGet(ElevatorDoor door, out PooledElevatorDoor pooled) => TryGet(door.netIdentity, out pooled);

    /// <summary>見えない扉を、階番号の小さい順に必要な数だけ借ります。</summary>
    internal static List<PooledElevatorDoor> RentRails(bool diagonal, int count)
    {
        ElevatorDoor prefab = ElevatorCatalog.GetRailPrefab(diagonal);
        List<PooledElevatorDoor> rented = [.. Doors.Where(door => door.IsFree(prefab, rail: true)).OrderBy(door => door.Ordinal).Take(count)];

        while (rented.Count < count)
            rented.Add(Create(prefab, rail: true));

        foreach (PooledElevatorDoor door in rented)
            door.InUse = true;

        return rented;
    }

    /// <summary>見える外扉を 1 枚借ります。</summary>
    internal static PooledElevatorDoor RentDoor(ElevatorDoorStyle style, Vector3 position, Quaternion rotation)
    {
        ElevatorDoor prefab = ElevatorCatalog.GetDoorPrefab(style);
        PooledElevatorDoor door = Doors.FirstOrDefault(candidate => candidate.IsFree(prefab, rail: false)) ?? Create(prefab, rail: false);

        door.InUse = true;
        door.SetPose(position, rotation, Vector3.one);
        return door;
    }

    internal static void Return(PooledElevatorDoor door)
    {
        if (door == null || !door.InUse)
            return;

        door.InUse = false;
        door.Owner = null;
        door.Stop = null;
        if (door.Door == null)
            return;

        door.Door.NetworkTargetState = false;
        door.Door.NetworkActiveLocks = (ushort)(door.IsRail ? RailLock : DoorLockReason.None);
        door.Door.RequiredPermissions = default;
        door.SetPose(new Vector3(0f, door.SpawnHeight, 0f), Quaternion.identity, Vector3.zero);
    }

    /// <summary>
    /// 指定した扉を送る前に、高い位置で見せておく扉です。相手がこのグループの扉をまだ 1 枚も知らなければ全部、
    /// 知っていれば（新しく増えた扉なので）その 1 枚だけになります。
    /// </summary>
    internal static List<PooledElevatorDoor> GetDoorsToAnnounce(PooledElevatorDoor door, NetworkConnection connection)
    {
        List<PooledElevatorDoor> group = [.. Doors.Where(other => other.ClientGroup == door.ClientGroup && other.Door != null)];
        bool isNewcomer = group.All(other => other == door || !other.Door.netIdentity.observers.ContainsKey(connection.connectionId));
        return isNewcomer ? [.. group.OrderBy(other => other.Ordinal)] : [door];
    }

    /// <summary>ラウンドの切り替わりで参照を手放します。実体はシーンと一緒に消えます。</summary>
    internal static void Reset()
    {
        foreach (PooledElevatorDoor door in Doors)
            InteractableCollider.AllInstances.Remove(door.Door);

        Doors.Clear();
        ByIdentity.Clear();
        NextOrdinal.Clear();
    }

    private static PooledElevatorDoor Create(ElevatorDoor prefab, bool rail)
    {
        ElevatorGroup group = prefab._group;
        int ordinal = NextOrdinal.TryGetValue(group, out int next) ? next : 0;
        List<ElevatorDoor> vanilla = ElevatorDoor.GetDoorsForGroup(group);
        int level = vanilla.Count + ordinal;
        if (level >= CustomElevator.IdleLevel)
            throw new InvalidOperationException($"エレベーターの階を使い切りました (グループ {group}, 上限 {CustomElevator.IdleLevel})。");

        float height = HighY + HighStep * ordinal;
        ElevatorDoor door = Object.Instantiate(prefab, new Vector3(0f, height, 0f), Quaternion.identity);
        door.name = $"CustomElevator {(rail ? "Rail" : "Door")} {group}[{level}]";

        // Awake で本家のグループへ入っているので、サーバー側だけ外しておく。
        vanilla.Remove(door);
        door._group = ServerGroup;
        ElevatorDoor.GetDoorsForGroup(ServerGroup).Add(door);

        if (rail)
        {
            door.ActiveLocks = (ushort)RailLock;
            // レールは経路計算専用。幅を 0 にしてもパネル等の Collider は残る。
            // プールでは外扉とレールを別々に再利用するので、生成時に一度だけ切る。
            foreach (Collider collider in door.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
        }

        BindPanels(door);

        var pooled = new PooledElevatorDoor(door, prefab, group, ordinal, level, height, rail);
        NextOrdinal[group] = ordinal + 1;
        Doors.Add(pooled);
        ByIdentity[door.netIdentity] = pooled;

        NetworkServer.Spawn(door.gameObject);
        return pooled;
    }

    /// <summary>
    /// 呼び出しパネルの番号は、クライアントがそのとき見た高さから決める。使い回しや途中参加で人によって違う番号になるので、
    /// サーバーはどの番号でも同じパネルとして受け取る。
    /// </summary>
    private static void BindPanels(ElevatorDoor door)
    {
        foreach (ElevatorPanel panel in door.GetComponentsInChildren<ElevatorPanel>(true))
        {
            // 本家のかごを探して結び付く処理を止める。
            panel.enabled = false;
            panel.Target = door;

            Dictionary<byte, InteractableCollider> colliders = InteractableCollider.AllInstances[door] = [];
            for (int id = 0; id <= byte.MaxValue; id++)
                colliders[(byte)id] = panel;
        }
    }
}

/// <summary><see cref="ElevatorDoorPool"/> が管理する扉 1 枚です。</summary>
internal sealed class PooledElevatorDoor(
    ElevatorDoor door, ElevatorDoor prefab, ElevatorGroup clientGroup, int ordinal, int level, float spawnHeight, bool isRail)
{
    public ElevatorDoor Door { get; } = door;

    public ElevatorGroup ClientGroup { get; } = clientGroup;

    public int Ordinal { get; } = ordinal;

    /// <summary>クライアントの一覧での番号。かごの行き先にはこの値を送る。</summary>
    public int Level { get; } = level;

    /// <summary>クライアントに最初に見せる高さ。並び順はこれで決まる。</summary>
    public float SpawnHeight { get; } = spawnHeight;

    public bool IsRail { get; } = isRail;

    public bool InUse { get; set; }

    public CustomElevator Owner { get; set; }

    public CustomElevator.Stop Stop { get; set; }

    public bool IsFree(ElevatorDoor wanted, bool rail) => !InUse && IsRail == rail && prefab == wanted && Door != null;

    public void SetPose(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Transform transform = Door.transform;
        transform.SetPositionAndRotation(position, rotation);
        transform.localScale = scale;
        ElevatorNetwork.PushPose(Door.netIdentity);
    }
}
