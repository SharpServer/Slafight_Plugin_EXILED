using CentralAuth;
using Exiled.API.Features;
using Mirror;

namespace Slafight_Plugin_EXILED.API.Core.Features;

/// <summary>
/// Mirror へ直接メッセージを送るときの受信可否判定です。
/// </summary>
/// <remarks>実クライアントは isReady に加えて <see cref="ClientInstanceMode.ReadyClient"/> である必要があります。</remarks>
public static class NetGuards
{
    /// <summary>
    /// 実クライアントとして受信できる状態かどうか。
    /// スポーン途中のハブや NPC・ダミーに送ると壊れます。
    /// </summary>
    public static bool IsReadyClient(ReferenceHub hub)
    {
        if (hub == null || hub.authManager == null || hub.Mode != ClientInstanceMode.ReadyClient)
            return false;

        // 切断イベント中は古い接続に isReady が残る。再利用された接続 ID だけでも判定しない。
        NetworkIdentity identity = hub.netIdentity;
        return identity != null && identity.netId != 0 &&
               identity.connectionToClient is { isReady: true } connection &&
               ReferenceEquals(connection.identity, identity) &&
               NetworkServer.connections.TryGetValue(connection.connectionId, out var current) &&
               ReferenceEquals(current, connection);
    }

    /// <inheritdoc cref="IsReadyClient(ReferenceHub)"/>
    public static bool IsReadyClient(Player player) =>
        player?.ReferenceHub is { } hub && IsReadyClient(hub);

    /// <summary>
    /// 未認証でなく接続が生きているかだけを見ます。<see cref="IsReadyClient(ReferenceHub)"/> より緩い判定です。
    /// </summary>
    public static bool IsValidReceiver(ReferenceHub hub)
    {
        if (hub is null) return false;
        if (hub.isLocalPlayer) return false;
        if (hub.Mode == ClientInstanceMode.Unverified) return false;

        return hub.connectionToClient is { isReady: true };
    }
}
