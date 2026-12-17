using System.Collections.Generic;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// プレイヤーが操作しない演出・武装・チーム表現用の内部 Npc を種別ごとに一元管理する。
/// 勝利判定・生存者集計・観戦保護などから除外する対象かどうかを、この登録状況だけで判定できるようにする。
/// </summary>
public enum InternalNpcCategory
{
    Generic,
    HidTurret,
    Tentacle,
    TeamNpc,
}

public static class InternalNpcRegistry
{
    private static readonly Dictionary<int, InternalNpcCategory> ManagedNpcs = new();

    public static void Register(Npc? npc, InternalNpcCategory category)
    {
        if (npc == null)
            return;

        ManagedNpcs[npc.Id] = category;

        // EXILED 10 の Player.Role は役職が一度も決まっていないと例外を投げる。出した直後のフレームに Player.List を
        // 回しているループを止めないよう、ゲーム側の初期値 (None) をここで確定させる。
        _ = npc.ReferenceHub.roleManager.CurrentRole;
    }

    public static void Unregister(int npcId)
    {
        if (!ManagedNpcs.ContainsKey(npcId))
            return;

        // Npc.Destroy() は Unity のフレーム末破棄のため、呼び出し直後の同一フレームではまだ ReferenceHub が
        // Player.List に残っている。ここで即座に登録を消すと同一フレーム内の IsSafePlayer() が true になり、
        // ラウンド開始時の人数集計等へ破棄待ちの演出 NPC が混入する。ハブが実際に破棄されるまで登録を維持する。
        if (ReferenceHub.TryGetHub(npcId, out ReferenceHub hub) && hub != null)
            return;

        ManagedNpcs.Remove(npcId);
    }

    internal static void HandleHubRemoved(ReferenceHub? hub)
    {
        if (hub == null)
            return;

        ManagedNpcs.Remove(hub.PlayerId);
    }

    public static bool IsManaged(int playerId)
    {
        return ManagedNpcs.ContainsKey(playerId);
    }

    public static bool IsCategory(int playerId, InternalNpcCategory category)
    {
        return ManagedNpcs.TryGetValue(playerId, out var registered) && registered == category;
    }

    public static void Clear()
    {
        ManagedNpcs.Clear();
    }
}

/// <summary>
/// 内部 NPC の実体破棄・ラウンド再開に合わせて <see cref="InternalNpcRegistry"/> を確実に片付けます。
/// </summary>
public sealed class InternalNpcRegistryLifecycleHandler : EventHandlerBase
{
    public override void RegisterEvents()
    {
        ReferenceHub.OnPlayerRemoved += InternalNpcRegistry.HandleHubRemoved;
        ServerHandlers.RestartingRound += InternalNpcRegistry.Clear;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= InternalNpcRegistry.Clear;
        ReferenceHub.OnPlayerRemoved -= InternalNpcRegistry.HandleHubRemoved;
        base.UnregisterEvents();
    }
}
