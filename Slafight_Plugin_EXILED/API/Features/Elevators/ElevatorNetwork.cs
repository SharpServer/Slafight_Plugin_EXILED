using System;
using System.Collections.Generic;
using Interactables.Interobjects;
using Mirror;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>エレベーターの扉とかごを、クライアントで正しい順番・位置に見せるための送信処理です。</summary>
internal static class ElevatorNetwork
{
    private static readonly ushort SnapFunctionHash = unchecked((ushort)
        "System.Void Interactables.Interobjects.ElevatorChamber::ServerSetDestinationInstantly(System.Int32)".GetStableHashCode());

    /// <summary>
    /// クライアントの応答待ちに使うピンの目印。通常のピン時刻より必ず未来にして、RTT 集計へ混ざらないようにします。
    /// </summary>
    private const double PingSentinelBase = 1e15;

    private static readonly Dictionary<double, PendingPing> Pings = [];
    private static long nextPingId;

    /// <summary>チャンネル 0 の順序保証に乗せて、スポーン通知より後に届くピンを送ります。</summary>
    internal static double SendPing(NetworkConnection connection, Action onPong)
    {
        if (connection == null || !NetworkServer.active)
            return 0;

        double token = PingSentinelBase + ++nextPingId;
        Pings[token] = new PendingPing(connection, onPong);
        connection.Send(new NetworkPingMessage(token), 0);
        return token;
    }

    internal static void ResendPing(NetworkConnection connection, double token)
    {
        if (connection != null && token != 0 && Pings.ContainsKey(token))
            connection.Send(new NetworkPingMessage(token), 0);
    }

    internal static void ForgetPing(double token)
    {
        if (token != 0)
            Pings.Remove(token);
    }

    /// <summary>送信済みの目印なら true を返し、元の <see cref="NetworkTime.OnServerPong"/> には渡しません。</summary>
    internal static bool HandlePong(NetworkConnection conn, double token)
    {
        if (token < PingSentinelBase)
            return false;

        if (Pings.TryGetValue(token, out PendingPing pending) &&
            ReferenceEquals(pending.Connection, conn))
        {
            Pings.Remove(token);
            pending.OnPong?.Invoke();
        }

        return true;
    }

    internal static void ResetPings() => Pings.Clear();

    internal static bool IsReady(NetworkConnectionToClient connection)
        => connection.isReady && ReferenceHub.TryGetHub(connection, out ReferenceHub hub) &&
           NetGuards.IsReadyClient(hub);

    /// <summary>既に見えている全員へ、位置・向き・大きさだけを送り直します。</summary>
    internal static void PushPose(NetworkIdentity identity)
    {
        if (identity == null || identity.netId == 0)
            return;

        foreach (NetworkConnectionToClient connection in identity.observers.Values)
        {
            if (IsReady(connection))
                PushPose(identity, connection);
        }
    }

    /// <summary>
    /// 指定した相手のかごを、動かさずに今の階へ合わせます。合わせる命令は向きに出発階（最初は本家の階）のものを使ってしまうので、
    /// 続けて正しい姿勢を送る。同じフレームで処理されるため、ずれた向きは画面に出ない。
    /// </summary>
    internal static void SnapCabin(ElevatorChamber chamber, NetworkConnection connection)
    {
        using (NetworkWriterPooled writer = NetworkWriterPool.Get())
        {
            writer.WriteInt(chamber._syncDestinationLevel);
            connection.Send(new RpcMessage
            {
                netId = chamber.netId,
                componentIndex = chamber.ComponentIndex,
                functionHash = SnapFunctionHash,
                payload = writer.ToArraySegment(),
            });
        }

        PushPose(chamber.netIdentity, connection);
    }

    /// <summary>スポーン通知の直前。並び順に関わるものを先に送ります。</summary>
    internal static void BeforeSpawnMessage(NetworkIdentity identity, NetworkConnection connection)
    {
        if (identity == null)
            return;

        if (ElevatorDoorPool.TryGet(identity, out PooledElevatorDoor door))
        {
            // 途中参加者へ届く順番は決まっていない。先に届いた扉が本来の低い位置へ移ってしまうと、後から来た扉は
            // 番号に関係なくその後ろへ並ぶので、最初の 1 枚のときに同じグループの全部を番号順に見せておく。
            foreach (PooledElevatorDoor next in ElevatorDoorPool.GetDoorsToAnnounce(door, connection))
                SendHighSpawn(next, connection);
            return;
        }

        // 同じグループの本家のかごより先に届くと、本家の呼び出しパネルがこちらのかごへ結び付いてしまう。
        if (CustomElevator.TryGetGroup(identity, out ElevatorGroup group) &&
            ElevatorChamber.TryGetChamber(group, out ElevatorChamber vanilla) &&
            vanilla.netIdentity != identity &&
            !vanilla.netIdentity.observers.ContainsKey(connection.connectionId))
            NetworkServer.SendSpawnMessage(vanilla.netIdentity, connection);
    }

    /// <summary>スポーン通知の直後。かごは受け取った側で一度本家の階へ向かおうとするので、合わせ直しを予約します。</summary>
    internal static void AfterSpawnMessage(NetworkIdentity identity, NetworkConnection connection)
    {
        if (identity != null && connection is NetworkConnectionToClient client &&
            CustomElevator.TryGet(identity, out CustomElevator elevator))
            elevator.ScheduleSnap(client);
    }

    private sealed class PendingPing(NetworkConnection connection, Action onPong)
    {
        public readonly NetworkConnection Connection = connection;
        public readonly Action OnPong = onPong;
    }

    /// <summary>本文が空なので、扉の開閉などの状態は巻き戻りません。</summary>
    internal static void PushPose(NetworkIdentity identity, NetworkConnection connection)
    {
        if (identity == null || identity.netId == 0 ||
            !identity.observers.TryGetValue(connection.connectionId, out var observer) || !ReferenceEquals(observer, connection))
            return;

        Transform transform = identity.transform;
        connection.Send(new SpawnMessage
        {
            netId = identity.netId,
            sceneId = identity.sceneId,
            assetId = identity.assetId,
            position = transform.localPosition,
            rotation = transform.localRotation,
            scale = transform.localScale,
        });
    }

    private static void SendHighSpawn(PooledElevatorDoor door, NetworkConnection connection)
    {
        NetworkIdentity identity = door.Door.netIdentity;
        using NetworkWriterPooled ownerWriter = NetworkWriterPool.Get();
        using NetworkWriterPooled observersWriter = NetworkWriterPool.Get();
        ArraySegment<byte> payload = NetworkServer.CreateSpawnMessagePayload(false, identity, ownerWriter, observersWriter);
        connection.Send(new SpawnMessage
        {
            netId = identity.netId,
            sceneId = identity.sceneId,
            assetId = identity.assetId,
            position = new Vector3(0f, door.SpawnHeight, 0f),
            rotation = Quaternion.identity,
            scale = Vector3.one,
            payload = payload,
        });
    }
}
