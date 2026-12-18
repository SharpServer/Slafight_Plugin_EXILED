#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.ForceSystem.Forces;
using UnityEngine;

namespace Slafight_Plugin_EXILED.ForceSystem;

/// <summary>
/// 部隊陣営に変装中のプレイヤーを、他プレイヤー向け表示 (名札・ForceHUD の人数/編成) でのみ
/// もっともらしい分隊メンバーとして見せる影の所属トラッカーです。
/// </summary>
/// <remarks>
/// 偽装所属を <see cref="ForceBase.Members"/> や <see cref="ForceRegistry"/> には一切登録しません。
/// そのため、隊バフ・指揮権 (TopLead/SubLead)・貢献度・隊通知・部隊視界・勝利判定には影響せず、
/// 変装解除・死亡・役職変更・退出と同時に表示から即座に消えます。
/// </remarks>
public static class ForceDisguiseTracker
{
    private const float ShadowJoinDistance = 15f;
    private const float ShadowDetachDistance = 30f;

    private static readonly float ShadowJoinDistanceSqr = ShadowJoinDistance * ShadowJoinDistance;
    private static readonly float ShadowDetachDistanceSqr = ShadowDetachDistance * ShadowDetachDistance;

    private static readonly Dictionary<uint, ShadowEntry> EntriesByNetId = new();

    private sealed class ShadowEntry
    {
        public ShadowEntry(Player player, ReferenceHub hub, Type forceKind, ForceBase? force)
        {
            Player = player;
            Hub = hub;
            ForceKind = forceKind;
            Force = force;
        }

        public Player Player { get; }
        public ReferenceHub Hub { get; }
        public byte? PreferredUnit { get; set; }
        public Type ForceKind { get; set; }
        public ForceBase? Force { get; set; }
    }

    /// <summary>
    /// 変装中のプレイヤーが部隊陣営 (MTF / Chaos / Class-D) に扮しているかを返します。
    /// </summary>
    public static bool IsForceDisguised(Player? player, out Type? forceKind, out ForceBase? shadowForce)
    {
        forceKind = null;
        shadowForce = null;

        if (player is null || !player.IsSafePlayer() || !player.IsAlive)
            return false;

        if (!DisguiseAppearance.TryGetDisguise(player, out Scp953DisguiseInfo disguise))
            return false;

        Type? kind = ForceKinds.For(disguise.TargetTeam);
        if (kind is null)
            return false;

        forceKind = kind;
        uint netId = player.GetNetId();

        if (netId != 0 &&
            EntriesByNetId.TryGetValue(netId, out ShadowEntry entry) &&
            ReferenceEquals(entry.Hub, player.ReferenceHub) &&
            entry.ForceKind == kind &&
            IsValidForceFor(entry.Force, kind))
        {
            shadowForce = entry.Force;
        }

        return true;
    }

    /// <summary>
    /// 指定した隊に「変装して紛れ込んでいる」生存プレイヤーの人数を返します。
    /// </summary>
    public static int ShadowCountFor(ForceBase? force)
    {
        if (force is null || force.AliveCount <= 0)
            return 0;

        int count = 0;

        foreach (ShadowEntry entry in EntriesByNetId.Values)
        {
            if (!ReferenceEquals(entry.Force, force))
                continue;

            if (IsEntryStillValid(entry))
                count++;
        }

        return count;
    }

    /// <summary>
    /// 他プレイヤー向け UI に表示する隊の人数 (実メンバー + 変装して紛れ込んだ プレイヤー) を返します。
    /// </summary>
    public static int DisplayAliveCount(ForceBase? force) =>
        force is null ? 0 : force.AliveCount + ShadowCountFor(force);

    /// <summary>
    /// 管理コマンド向けに、この隊へ変装所属しているプレイヤーの一覧を返します。
    /// </summary>
    public static IReadOnlyList<Player> GetShadowPlayersFor(ForceBase? force)
    {
        if (force is null)
            return [];

        List<Player> result = [];

        foreach (ShadowEntry entry in EntriesByNetId.Values)
        {
            if (ReferenceEquals(entry.Force, force) && IsEntryStillValid(entry))
                result.Add(entry.Player);
        }

        return result;
    }

    /// <summary>
    /// 単独偽装時の既定呼称を返します。
    /// </summary>
    public static string AloneNameFor(Type? forceKind) =>
        forceKind == typeof(ClassDGang) ? "はぐれ者" : "単独行動";

    /// <summary>
    /// 変装開始・切替・解除の直後に表示を同期します。
    /// </summary>
    internal static void OnDisguiseChanged(ReferenceHub? hub)
    {
        if (hub == null)
            return;

        Player? player = Player.Get(hub);
        if (player is null)
            return;

        SyncPlayer(player);
        if (!IsForceDisguised(player, out _, out _))
            CustomInfoDisplay.Refresh(player);
        Hints.PlayerHUD.Instance?.RefreshDisguisedSpectators(player);
    }

    /// <summary>
    /// プレイヤーの役職変更・死亡・退出時に影の所属と名札を即座に掃除します。
    /// </summary>
    internal static void Remove(Player? player, bool clearNameplate = true)
    {
        if (player is null)
            return;

        uint netId = player.GetNetId();
        bool removed = false;

        if (netId != 0 && EntriesByNetId.TryGetValue(netId, out ShadowEntry entry) &&
            ReferenceEquals(entry.Hub, player.ReferenceHub))
        {
            EntriesByNetId.Remove(netId);
            removed = true;
        }
        else if (player.ReferenceHub != null)
        {
            uint[] staleKeys =
            [
                .. EntriesByNetId
                    .Where(pair => ReferenceEquals(pair.Value.Hub, player.ReferenceHub))
                    .Select(pair => pair.Key)
            ];

            foreach (uint key in staleKeys)
            {
                EntriesByNetId.Remove(key);
                removed = true;
            }
        }

        if (removed && clearNameplate && player.IsSafePlayer())
            RestoreNonForceNameplate(player);
    }

    /// <summary>
    /// 隊が解散されたとき、そこに紛れ込んでいたプレイヤーの影の所属を外して名札を更新します。
    /// </summary>
    internal static void OnForceDissolved(ForceBase? force)
    {
        if (force is null)
            return;

        foreach (ShadowEntry entry in EntriesByNetId.Values.ToArray())
        {
            if (!ReferenceEquals(entry.Force, force))
                continue;

            entry.Force = null;

            if (entry.Player.IsSafePlayer() && entry.Player.IsAlive)
                ForceNameplate.Refresh(entry.Player);
        }
    }

    /// <summary>
    /// <see cref="ForceEvaluator"/> の評価周期ごとに呼ばれ、全プレイヤー の影の所属・離脱と名札を更新します。
    /// </summary>
    internal static void RefreshAll()
    {
        HashSet<uint> seenNetIds = [];

        foreach (Player player in Player.List)
        {
            if (!player.IsSafePlayer() || !player.IsAlive)
                continue;

            if (!DisguiseAppearance.TryGetDisguise(player, out Scp953DisguiseInfo disguise))
                continue;

            Type? kind = ForceKinds.For(disguise.TargetTeam);
            if (kind is null)
                continue;

            uint netId = player.GetNetId();
            if (netId == 0)
                continue;

            seenNetIds.Add(netId);
            UpdateShadowMembership(player, netId, kind, disguise);
            ForceNameplate.Refresh(player);
        }

        foreach (KeyValuePair<uint, ShadowEntry> pair in EntriesByNetId.ToArray())
        {
            if (seenNetIds.Contains(pair.Key))
                continue;

            EntriesByNetId.Remove(pair.Key);

            if (pair.Value.Player.IsSafePlayer() &&
                ReferenceEquals(pair.Value.Player.ReferenceHub, pair.Value.Hub))
            {
                RestoreNonForceNameplate(pair.Value.Player);
            }
        }
    }

    /// <summary>
    /// ラウンド切り替え時に全状態を破棄します。
    /// </summary>
    internal static void Reset()
    {
        ShadowEntry[] entries = EntriesByNetId.Values.ToArray();
        EntriesByNetId.Clear();
        foreach (ShadowEntry entry in entries)
        {
            if (entry.Player.IsSafePlayer() && ReferenceEquals(entry.Player.ReferenceHub, entry.Hub))
                CustomInfoDisplay.ReleaseTracking(entry.Player);
        }
    }

    /// <summary>
    /// 単一プレイヤーの変装状態を即座に反映します。
    /// </summary>
    internal static void SyncPlayer(Player player)
    {
        if (!player.IsSafePlayer() || !player.IsAlive)
        {
            Remove(player, clearNameplate: false);
            return;
        }

        if (!DisguiseAppearance.TryGetDisguise(player, out Scp953DisguiseInfo disguise) ||
            ForceKinds.For(disguise.TargetTeam) is not { } kind)
        {
            Remove(player, clearNameplate: true);
            return;
        }

        uint netId = player.GetNetId();
        if (netId == 0)
            return;

        UpdateShadowMembership(player, netId, kind, disguise);
        ForceNameplate.Refresh(player);
    }

    private static void UpdateShadowMembership(
        Player player,
        uint netId,
        Type kind,
        in Scp953DisguiseInfo disguise)
    {
        if (!EntriesByNetId.TryGetValue(netId, out ShadowEntry entry) ||
            !ReferenceEquals(entry.Hub, player.ReferenceHub))
        {
            entry = new ShadowEntry(player, player.ReferenceHub, kind, null);
            EntriesByNetId[netId] = entry;
        }

        byte? preferred = disguise.HasStolenUnitId ? disguise.StolenUnitId : null;
        if (entry.ForceKind != kind || entry.PreferredUnit != preferred)
        {
            entry.PreferredUnit = preferred;
            entry.ForceKind = kind;
            entry.Force = null;
        }

        // 既に影の所属先がある場合、隊が健在かつ隊長から離脱距離以内なら維持する。
        if (entry.Force is { } current)
        {
            if (!IsValidForceFor(current, kind) || !IsWithinDetachRange(player.Position, current))
                entry.Force = null;
        }

        // 未所属なら、盗用 UnitId 一致 (離脱距離以内) → 15m 以内の最寄り隊 (本隊優先) の順で紛れ込む。
        if (entry.Force is null)
            entry.Force = FindBestShadowForce(player.Position, kind, disguise);
    }

    private static ForceBase? FindBestShadowForce(
        Vector3 origin,
        Type kind,
        in Scp953DisguiseInfo disguise)
    {
        if (disguise.HasStolenUnitId)
        {
            foreach (ForceBase force in ForceRegistry.All)
            {
                if (!IsValidForceFor(force, kind))
                    continue;

                if (force.UnitId == disguise.StolenUnitId && IsWithinDetachRange(origin, force))
                    return force;
            }
        }

        ForceBase? best = null;
        float bestSqr = ShadowJoinDistanceSqr;

        foreach (ForceBase force in ForceRegistry.All)
        {
            if (!IsValidForceFor(force, kind) || !IsWithinDetachRange(origin, force))
                continue;

            foreach (ForceMember other in force.Members)
            {
                if (!other.IsAlive || !other.Player.IsAlive)
                    continue;

                float sqr = (other.Player.Position - origin).sqrMagnitude;
                if (sqr > bestSqr)
                    continue;

                if (best is not null && !force.IsMainForce && best.IsMainForce && sqr >= bestSqr)
                    continue;

                best = force;
                bestSqr = sqr;
            }
        }

        return best;
    }

    private static bool IsValidForceFor(ForceBase? force, Type kind) =>
        force is not null &&
        force.GetType() == kind &&
        force.AliveCount > 0 &&
        ForceRegistry.All.Contains(force);

    private static bool IsWithinDetachRange(Vector3 position, ForceBase force)
    {
        if (force.TopLead is { IsAlive: true } lead && lead.Player.IsAlive)
            return (position - lead.Player.Position).sqrMagnitude <= ShadowDetachDistanceSqr;

        return force.Members.Any(member =>
            member.IsAlive && member.Player.IsAlive &&
            (position - member.Player.Position).sqrMagnitude <= ShadowDetachDistanceSqr);
    }

    private static bool IsEntryStillValid(ShadowEntry entry) =>
        entry.Player.IsSafePlayer() &&
        entry.Player.IsAlive &&
        ReferenceEquals(entry.Player.ReferenceHub, entry.Hub) &&
        DisguiseAppearance.TryGetDisguise(entry.Player, out Scp953DisguiseInfo disguise) &&
        ForceKinds.For(disguise.TargetTeam) == entry.ForceKind;

    private static void RestoreNonForceNameplate(Player player)
    {
        // 実メンバーとして部隊所属中なら部隊名札側へ任せる。
        if (player.GetForceMember() is not null)
        {
            ForceNameplate.Refresh(player);
            return;
        }

        CustomInfoDisplay.ReleaseTracking(player);
    }
}
