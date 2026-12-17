using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using PlayerRoles;
using Slafight_Plugin_EXILED.Abilities;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

public class Scp106 : CustomRole
{
    private readonly Dictionary<uint, float> damage = [];
    private Player target;
    private uint targetId;
    private int targetLife;
    private float huntEnd;
    private string ownerAudio;
    private string targetAudio;

    public override string Name => "SCP-106";
    public override string CustomInfo => Name;
    public override string Description => "ポケットディメンションへ人々を連れて行く老人。\n大きなダメージを与えた敵を追跡し、陥没穴で人間を引き込め。";
    public override string Objective => "しつこい追跡を繰り返し、領域へと引きずり込め。";
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scp106;
    public override string Status => TryGetHuntTarget(out var victim)
        ? $"Target: {victim.Nickname}\nDistance: {Vector3.Distance(Player.Position, victim.Position):F1}m / Time: {Mathf.Max(0f, huntEnd - Time.time):F0}s"
        : base.Status;

    protected override void RegisterEvents()
    {
        PlayerHandlers.Hurt += OnHurt;
        PlayerHandlers.ChangingRole += OnChangingRole;
        PlayerHandlers.Died += OnDied;
        PlayerHandlers.Left += OnLeft;
        PlayerHandlers.Dying += OnDying;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Hurt -= OnHurt;
        PlayerHandlers.ChangingRole -= OnChangingRole;
        PlayerHandlers.Died -= OnDied;
        PlayerHandlers.Left -= OnLeft;
        PlayerHandlers.Dying -= OnDying;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        AbilityBase.Give<CreateSinkholeAbility>(Player);
        Scope.RunLoop(0.5f, _ => TickHunt());
    }

    protected override void OnRemoved()
    {
        EndHunt();
        damage.Clear();
        AbilityBase.Revoke<CreateSinkholeAbility>(Player);
    }

    public bool TryGetHuntTarget(out Player victim)
    {
        victim = target;
        return victim.IsSafePlayer() && victim.GetNetId() == targetId && victim.IsAlive && victim.LifeIdentifier == targetLife;
    }

    private void OnHurt(HurtEventArgs ev)
    {
        var attacker = ev.Attacker;
        if (!IsMine(ev.Player) || target != null || !attacker.IsSafePlayer() || !attacker.IsAlive ||
            ev.Amount <= 0 || float.IsNaN(ev.Amount) || float.IsInfinity(ev.Amount) || IsScp(attacker)) return;
        uint id = attacker.GetNetId();
        if (id == 0) return;
        damage.TryGetValue(id, out float total);
        damage[id] = total + ev.Amount;
        if (damage[id] >= 500f) StartHunt(attacker);
    }

    /// <summary>カスタム SCP (人間ベース含む) も含めて SCP 陣営かを判定します。</summary>
    internal static bool IsScp(Player player) => CustomTeam.Of(player) is ScpTeam;

    private void StartHunt(Player victim)
    {
        target = victim;
        targetId = victim.GetNetId();
        targetLife = victim.LifeIdentifier;
        huntEnd = Time.time + 100f;
        damage.Clear();
        victim.EnableEffect(EffectType.AnomalousTarget, 100f);
        victim.EnableEffect(EffectType.Traumatized, 100f);
        Player.EnableEffect(EffectType.MovementBoost, 20, 100f);
        Player.EnableEffect(EffectType.Invigorated, 1, 100f);
        AbilityBase.Give<Scp106TargetTeleportAbility>(Player);
        ownerAudio = $"Scp106Hunt_{Player.GetNetId()}_owner";
        targetAudio = $"Scp106Hunt_{Player.GetNetId()}_target";
        uint ownerId = Player.GetNetId();
        uint victimId = targetId;
        PlayerSpeakerManager.PlayLoop(Player, AudioPaths.Scps.Scp106Chase, ownerAudio, listeners: p => p != null && p.GetNetId() == ownerId);
        PlayerSpeakerManager.PlayLoop(victim, AudioPaths.Scps.Scp106Chase, targetAudio, listeners: p => p != null && p.GetNetId() == victimId);
        Player.ShowHint($"<color=#c50000>{victim.Nickname}を追跡します。</color>", 5f);
        victim.ShowHint("<color=#c50000>SCP-106に追跡されています。100m離れると逃げられます。</color>", 5f);
    }

    private void TickHunt()
    {
        if (target == null) return;
        if (!TryGetHuntTarget(out var victim) || Time.time >= huntEnd || Vector3.Distance(Player.Position, victim.Position) >= 100f)
        {
            EndHunt();
            return;
        }
        EffectedInfoTextProvider.Set(victim, $"<color=#c50000>SCP-106に追跡されています</color>  距離: {Vector3.Distance(Player.Position, victim.Position):F1}m", 1.25f);
    }

    private void EndHunt()
    {
        if (target == null) return;
        var victim = target;
        bool sameTarget = victim.IsSafePlayer() && victim.GetNetId() == targetId && victim.LifeIdentifier == targetLife;
        target = null;
        PlayerSpeakerManager.Stop(Player.Id, ownerAudio);
        PlayerSpeakerManager.Stop(victim.Id, targetAudio);
        AbilityBase.Revoke<Scp106TargetTeleportAbility>(Player);
        if (Player.IsSafePlayer())
        {
            Player.DisableEffect(EffectType.MovementBoost);
            Player.DisableEffect(EffectType.Invigorated);
        }
        if (sameTarget)
        {
            victim.DisableEffect(EffectType.AnomalousTarget);
            victim.DisableEffect(EffectType.Traumatized);
            EffectedInfoTextProvider.Clear(victim);
        }
    }

    private void OnChangingRole(ChangingRoleEventArgs ev) { if (ev.Player != null) { damage.Remove(ev.Player.GetNetId()); if (ev.Player == target) EndHunt(); } }
    private void OnDied(DiedEventArgs ev) { if (ev.Player == target) EndHunt(); }
    private void OnLeft(LeftEventArgs ev) { if (ev.Player != null) { damage.Remove(ev.Player.GetNetId()); if (ev.Player == target) EndHunt(); } }
    private void OnDying(DyingEventArgs ev) { if (ev.IsAllowed && IsMine(ev.Player)) CassieHelper.AnnounceTermination(ev, "SCP 1 0 6", $"<color={Team.Color}>{Name}</color>", true); }
}
