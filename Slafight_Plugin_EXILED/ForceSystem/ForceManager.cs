using Exiled.API.Features;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.ForceSystem.Forces;

using ExiledChangingRoleEventArgs = Exiled.Events.EventArgs.Player.ChangingRoleEventArgs;
using ExiledDiedEventArgs = Exiled.Events.EventArgs.Player.DiedEventArgs;
using ExiledLeftEventArgs = Exiled.Events.EventArgs.Player.LeftEventArgs;
using ExiledSpawnedEventArgs = Exiled.Events.EventArgs.Player.SpawnedEventArgs;
using PlayerHandlers = Exiled.Events.Handlers.Player;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.ForceSystem;

/// <summary>
/// 部隊システムの入口です。波が出たら隊を作り、評価ループを回します。
/// </summary>
public sealed class ForceManager : EventHandlerBase
{
    /// <inheritdoc />
    public override void RegisterEvents()
    {
        // 名札の %extrainfo% に部隊名と階級を差し込む。
        CustomInfoDisplay.ExtraInfoProvider = ForceNameplate.Text;

        SpawnSystem.Spawned += OnSpawned;
        PlayerHandlers.Spawned += OnRoleSpawned;
        PlayerHandlers.ChangingRole += OnChangingRole;
        PlayerHandlers.Died += OnDied;
        PlayerHandlers.Left += OnLeft;
        ServerHandlers.RestartingRound += OnRestartingRound;
        ServerHandlers.WaitingForPlayers += OnRestartingRound;
        ServerHandlers.RoundStarted += OnRoundStarted;

        base.RegisterEvents();
    }

    /// <inheritdoc />
    public override void UnregisterEvents()
    {
        if (CustomInfoDisplay.ExtraInfoProvider == ForceNameplate.Text)
            CustomInfoDisplay.ExtraInfoProvider = null;

        SpawnSystem.Spawned -= OnSpawned;
        PlayerHandlers.Spawned -= OnRoleSpawned;
        PlayerHandlers.ChangingRole -= OnChangingRole;
        PlayerHandlers.Died -= OnDied;
        PlayerHandlers.Left -= OnLeft;
        ServerHandlers.RestartingRound -= OnRestartingRound;
        ServerHandlers.WaitingForPlayers -= OnRestartingRound;
        ServerHandlers.RoundStarted -= OnRoundStarted;

        ForceRegistry.Reset();

        base.UnregisterEvents();
    }

    /// <summary>
    /// ラウンド開始時に評価ループを起こします。
    /// </summary>
    private static void OnRoundStarted() => ForceEvaluator.Start();

    private static void OnRestartingRound() => ForceRegistry.Reset();

    /// <summary>
    /// 役職が変わった人の所属を見直します。
    /// </summary>
    private static void OnRoleSpawned(ExiledSpawnedEventArgs ev)
    {
        if (ev?.Player is not { } player) return;

        ForceRegistry.Refresh(player);
        if (player.IsSafePlayer() && player.IsAlive && ForceKinds.For(player) != null &&
            !RoleHold.IsHeld(player) && ForceRegistry.MemberOf(player) != null)
            ForceNameplate.Refresh(player);

        ForceDisguiseTracker.SyncPlayer(player);
    }

    private static void OnChangingRole(ExiledChangingRoleEventArgs ev)
    {
        if (ev is null || !ev.IsAllowed || ev.Player is not { } player) return;

        if (ev.NewRole != RoleTypeId.Scp953)
            ForceDisguiseTracker.Remove(player, clearNameplate: true);
    }

    private static void OnDied(ExiledDiedEventArgs ev)
    {
        if (ev?.Player is not { } player) return;

        ForceRegistry.RemovePlayer(player, refresh: true);
        ForceDisguiseTracker.Remove(player, clearNameplate: true);
    }

    private static void OnLeft(ExiledLeftEventArgs ev)
    {
        if (ev?.Player is not { } player) return;

        ForceRegistry.RemovePlayer(player, refresh: false);
        ForceDisguiseTracker.Remove(player, clearNameplate: false);
    }

    /// <summary>
    /// 波が出たら、その波ぶんの隊を 1 つ作ります。
    /// </summary>
    private static void OnSpawned(SpawnedEventArgs ev)
    {
        if (ev?.Players is not { Count: > 0 }) return;

        // 波が自分で名乗るならそれが最優先。名乗らなければ陣営から決める。
        ForceBase force = ev.Wave?.CreateForce(ev.UnitId, ev.UnitName)
                          ?? Create(ev.Wave?.RespawnFaction ?? Faction.Unclassified, ev.UnitId, ev.UnitName);

        if (force is null) return;

        foreach (Player player in ev.Players)
        {
            if (!player.IsSafePlayer() || !player.IsAlive || !force.Accepts(player)) continue;
            if (ForceRegistry.MemberOf(player) is not { } member) continue;

            force.Add(member);
        }

        if (force.Members.Count == 0) return;

        ForceRegistry.Register(force);
        ForceEvaluator.AssignTopLead(force);
        foreach (ForceMember member in force.Members)
            ForceNameplate.Refresh(member.Player);
    }

    /// <summary>
    /// 陣営に合った隊を作ります。部隊システムの対象外なら null。
    /// </summary>
    private static ForceBase Create(Faction faction, byte? unitId, string unitName)
    {
        switch (faction)
        {
            case Faction.FoundationStaff:
                // NTF はバニラが採番した部隊名をそのまま名乗る。名札との食い違いを避けるため。
                return new MobileTaskForce(unitName, unitId);

            case Faction.FoundationEnemy:
                return new ChaosForce();

            default:
                return null;
        }
    }
}
