using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using MEC;
using PlayerRoles;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using Ragdoll = Exiled.API.Features.Ragdoll.Ragdoll;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class SuspiciousTablet : CustomUsableItem
{
    private const float RespawnSeconds = 120f;
    private const float RespawnYOffset = 1.05f;

    private static readonly Dictionary<uint, PendingRespawn> PendingRespawns = new();

    private sealed class PendingRespawn
    {
        public uint NetId { get; init; }
        public string UserId { get; init; }
        public Vector3 Position { get; init; }
        public RoleTypeId VanillaRole { get; init; }
        public System.Type CustomRoleType { get; init; }
        public Ragdoll Ragdoll { get; set; }
    }

    public override string Name => "怪しい薬";
    public override string Description => "「誰でも100%安心・安全に一時的な死亡を体験することが可能です！」";
    public override ItemType BaseType => ItemType.Adrenaline;

    protected override bool SuppressVanillaEffects => true;
    // バニラ効果を止めると消費もされないため、1 回で破棄させる。
    protected override int MaximumUses => 1;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.yellow;

    protected override void OnUseStarting(LabApi.Events.Arguments.PlayerEvents.PlayerUsingItemEventArgs ev)
    {
        Player player = Player.Get(ev.Player.ReferenceHub);
        if (ev.Player.ReferenceHub.GetTeam() == Team.SCPs || player.IsInTeam<ScpTeam>() || player.IsInTeam<WarriorsTeam>())
            ev.IsAllowed = false;

        base.OnUseStarting(ev);
    }

    protected override void OnCustomUse()
    {
        Player player = Owner;
        if (!player.IsSafePlayer()) return;

        uint netId = player.GetNetId();
        RoundScope scope = RoundScope.Current;
        var pending = new PendingRespawn
        {
            NetId = netId,
            UserId = player.UserId ?? string.Empty,
            Position = player.Position,
            VanillaRole = player.Role.Type,
            CustomRoleType = CustomRole.Of(player)?.GetType(),
        };

        PendingRespawns[netId] = pending;
        scope.OnEnd(ClearPendingRespawns);
        player.Kill("薬によって仮死状態に至った！");

        if (player.IsAlive)
        {
            PendingRespawns.Remove(netId);
            return;
        }

        player.ShowHint("<color=yellow><b>※120秒後まで湧かなかった場合に復活します。</b></color>", 8f);
    }

    internal static void OnDied(DiedEventArgs ev)
    {
        if (ev.Player == null || ev.Ragdoll == null) return;
        uint netId = ev.Player.GetNetId();
        if (!PendingRespawns.TryGetValue(netId, out PendingRespawn pending)) return;
        if (ev.Player.UserId != pending.UserId) return;

        ev.Ragdoll.DamageHandler = new CustomReasonDamageHandler("自害した");
        pending.Ragdoll = ev.Ragdoll;
        RoundScope.Current.Track(Timing.RunCoroutine(RespawnAfterDelay(pending)));
    }

    private static IEnumerator<float> RespawnAfterDelay(PendingRespawn pending)
    {
        try
        {
            for (int elapsed = 0; elapsed < RespawnSeconds; elapsed++)
            {
                Player player = FindPlayer(pending);
                if (player == null) yield break;

                if (player.IsAlive || !RagdollExists(pending))
                {
                    ShowFailure(player);
                    yield break;
                }

                EffectedInfoTextProvider.Set(player, $"復活まで：{Mathf.CeilToInt(RespawnSeconds - elapsed)}");
                yield return Timing.WaitForSeconds(1f);
            }

            Player respawningPlayer = FindPlayer(pending);
            if (respawningPlayer == null) yield break;
            if (!respawningPlayer.IsDead || !RagdollExists(pending))
            {
                ShowFailure(respawningPlayer);
                yield break;
            }

            EffectedInfoTextProvider.Clear(respawningPlayer);
            if (pending.CustomRoleType != null)
                CustomRole.Spawn(pending.CustomRoleType, respawningPlayer, RoleSpawnFlags.None);
            else
                respawningPlayer.SetRole(pending.VanillaRole, RoleSpawnFlags.None);

            yield return Timing.WaitForSeconds(0.5f);

            Player restoredPlayer = FindPlayer(pending);
            if (restoredPlayer == null) yield break;
            if (!restoredPlayer.IsAlive)
            {
                ShowFailure(restoredPlayer);
                yield break;
            }

            RestorePosition(restoredPlayer, pending.Position);
            restoredPlayer.EnableEffect<VisualTraumatized>(255);
            if (RagdollExists(pending))
                pending.Ragdoll.Destroy();
        }
        finally
        {
            PendingRespawns.Remove(pending.NetId);
            Player player = FindPlayer(pending);
            if (player != null) EffectedInfoTextProvider.Clear(player);
        }
    }

    // 片付け済みのラグドールはラッパーが残っても GameObject が消える。
    private static bool RagdollExists(PendingRespawn pending) => pending.Ragdoll?.GameObject != null;

    private static Player FindPlayer(PendingRespawn pending) => Player.List.FirstOrDefault(player =>
        player.IsSafePlayer() && player.GetNetId() == pending.NetId && player.IsConnected && player.UserId == pending.UserId);

    private static void RestorePosition(Player player, Vector3 position)
    {
        bool previousGodMode = player.IsGodModeEnabled;
        player.IsGodModeEnabled = true;
        player.Position = position + Vector3.up * RespawnYOffset;
        player.IsGodModeEnabled = previousGodMode;
    }

    private static void ShowFailure(Player player)
    {
        EffectedInfoTextProvider.Clear(player);
        player.ShowHint("<color=red><b>あなたが飲んだ薬は不良品だった！！！！！</b></color>");
    }

    private static void ClearPendingRespawns()
    {
        foreach (PendingRespawn pending in PendingRespawns.Values)
        {
            Player player = FindPlayer(pending);
            if (player != null) EffectedInfoTextProvider.Clear(player);
        }

        PendingRespawns.Clear();
    }
}

/// <summary>薬の使用後に必要な死亡イベントをアイテム実体の寿命から独立して購読します。</summary>
public sealed class SuspiciousTabletLifecycleHandler : EventHandlerBase
{
    public override void RegisterEvents()
    {
        PlayerHandlers.Died += SuspiciousTablet.OnDied;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        PlayerHandlers.Died -= SuspiciousTablet.OnDied;
        base.UnregisterEvents();
    }
}
