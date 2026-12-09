using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Exiled.Events.EventArgs.Scp1509;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;
using Scp1509Handlers = Exiled.Events.Handlers.Scp1509;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// 「憎悪の肉」SCP-610 です。攻撃で対象を感染させ、治療されなければ 200 秒後に同胞へ変異させます。
/// </summary>
public sealed class Scp610 : CustomRole
{
    private const float InfectionThresholdHealth = 40f;
    private const float InfectionDurationSeconds = 200f;
    private const float BaseDamageDivisor = 3.5f;
    private const float AlreadyInfectedDamageDivisor = 10f;

    public override string Name => "SCP-610";
    public override string Description =>
        "SCP-610 に感染し変異した人間の成れの果て。\n" +
        "生存者の体力を削って感染させ、SCP-500 で治療されなければ同胞へ変える。";
    protected override float HintDuration => 10f;
    public override string Objective => "生存者を感染させ、憎悪の肉を施設全体へ広げよ。";
    public override string CustomInfo => "<color=#C50000>SCP-610</color>";
    public override CustomTeam Team => CustomTeam.Get<ScpTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Tutorial;
    public override float? MaxHealth => 800f;
    public override Vector3? SpawnPosition =>
        Room.Get(RoomType.Hcz939)?.WorldPosition(Vector3.up * 0.65f);
    public override RoleVoiceSettings Voice => RoleVoiceSettings.WithProximity();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.SCP1509,
    ];

    public override IReadOnlyList<RoleEffect> Effects =>
    [
        RoleEffect.Of<Fade>(255),
        RoleEffect.Of<DamageReduction>(80),
    ];

    protected override void RegisterEvents()
    {
        PlayerHandlers.Hurting += OnHurting;
        PlayerHandlers.Dying += OnDying;
        Scp1509Handlers.Resurrecting += OnScp1509Resurrecting;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        Scp1509Handlers.Resurrecting -= OnScp1509Resurrecting;
        PlayerHandlers.Dying -= OnDying;
        PlayerHandlers.Hurting -= OnHurting;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        SpecificFlagsManager.TryAddFlag(Player, SpecificFlagType.PickingDisabled);
        SpecificFlagsManager.TryAddFlag(Player, SpecificFlagType.DroppingDisabled);

        Player.Wear("scp-610", new WearOptions
        {
            Slot = "scp610-model",
            Offset = Vector3.down * 1f,
            ReplaceBody = true,
            Hitboxes = [new WearHitboxOptions()],
        });
    }

    protected override void OnRemoved()
    {
        if (Player.IsSafePlayer())
        {
            SpecificFlagsManager.TryRemoveFlag(Player, SpecificFlagType.PickingDisabled);
            SpecificFlagsManager.TryRemoveFlag(Player, SpecificFlagType.DroppingDisabled);
        }
    }

    private void OnScp1509Resurrecting(ResurrectingEventArgs ev)
    {
        if (IsMine(ev.Player))
            ev.IsAllowed = false;
    }

    private void OnHurting(HurtingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Attacker) || !ev.Player.IsSafePlayer() || ev.Player == Player)
            return;

        if (ev.Player.IsInTeam<ScpTeam>())
        {
            ev.IsAllowed = false;
            return;
        }

        if (ev.Player.HasFlag(SpecificFlagType.Infecting610))
        {
            ev.Amount /= AlreadyInfectedDamageDivisor;
            Player.ShowHint("<size=22>相手はすでに SCP-610 に感染しています！</size>", 2f);
            return;
        }

        ev.Amount /= BaseDamageDivisor;

        if (ev.Player.Health - ev.Amount <= InfectionThresholdHealth)
            InfectTarget(ev.Player);
    }

    private void InfectTarget(Player victim)
    {
        if (!victim.IsSafePlayer() || victim.HasFlag(SpecificFlagType.Infecting610))
            return;

        SpecificFlagsManager.TryAddFlag(victim, SpecificFlagType.Infecting610);
        victim.EnableEffect<Concussed>(255);
        victim.EnableEffect<DamageReduction>(60);

        Player.ShowHint("<size=22><color=#ffee66><b>相手を感染させた！約 3 分後に同胞へ変異する！</b></color></size>", 4f);
        victim.ShowHint(
            "<size=22><color=#ff4444><b>SCP-610 に感染してしまった！</b></color>\n" +
            "SCP-500 で治療しなければ約 3 分後に変異してしまう！</size>",
            7f);

        PlayerScope.Of(victim).Delay(InfectionDurationSeconds, target =>
        {
            if (!target.IsSafePlayer() || !target.IsAlive || target.IsInTeam<ScpTeam>())
                return;

            if (!target.HasFlag(SpecificFlagType.Infecting610))
                return;

            SpecificFlagsManager.TryRemoveFlag(target, SpecificFlagType.Infecting610);
            Spawn<Scp610>(target, RoleSpawnFlags.AssignInventory);
        });
    }

    private void OnDying(DyingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Player))
            return;

        CassieHelper.AnnounceTermination(ev, "SCP 6 1 0", $"<color={Team.Color}>{Name}</color>", true);
    }
}

/// <summary>
/// SCP-610 感染者に対する SCP-500 治療と、死亡/役職変更時の感染フラグ後始末を行います。
/// </summary>
public sealed class Scp610InfectionHandler : EventHandlerBase
{
    public override void RegisterEvents()
    {
        PlayerHandlers.UsedItem += OnUsedItem;
        PlayerHandlers.Died += OnDied;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        PlayerHandlers.Died -= OnDied;
        PlayerHandlers.UsedItem -= OnUsedItem;
        base.UnregisterEvents();
    }

    private static void OnUsedItem(UsedItemEventArgs ev)
    {
        if (!ev.Player.IsSafePlayer() || ev.Item?.Type != ItemType.SCP500)
            return;

        if (!ev.Player.HasFlag(SpecificFlagType.Infecting610))
            return;

        SpecificFlagsManager.TryRemoveFlag(ev.Player, SpecificFlagType.Infecting610);
        ev.Player.DisableEffect<Concussed>();
        ev.Player.DisableEffect<DamageReduction>();
        ev.Player.ShowHint("<size=24><color=#88ff88>SCP-500 により SCP-610 の感染が完治した！</color></size>", 4f);
    }

    private static void OnDied(DiedEventArgs ev)
    {
        if (ev.Player is not null && ev.Player.HasFlag(SpecificFlagType.Infecting610))
            SpecificFlagsManager.TryRemoveFlag(ev.Player, SpecificFlagType.Infecting610);
    }
}
