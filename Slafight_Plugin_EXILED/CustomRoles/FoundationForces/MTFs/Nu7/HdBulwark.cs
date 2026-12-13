using System;
using System.Collections.Generic;
using Exiled.Events.EventArgs.Scp049;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

using Scp049Handlers = Exiled.Events.Handlers.Scp049;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Nu7;

/// <summary>
/// 機動部隊 Nu-7 "Hammer Down" の盾兵です。回復しないシールドで部隊の前に立ちます。
/// </summary>
public sealed class HdBulwark : HdRole
{
    private const float ShieldValue = 75f;

    public override string Name => "Nu-7 Bulwark";
    public override string Description =>
        "機動部隊 Nu-7 \"Hammer Down\" の盾兵。\n" +
        "回復しないシールド 75 を持つ。SCP の即死攻撃もシールドが残っていれば一度だけ防ぐ。";
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 2;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunFSP18),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 144,
    };

    protected override void RegisterEvents()
    {
        CustomShieldState.AbsorbingDamage += OnShieldAbsorbingDamage;
        Scp049Handlers.Attacking += OnScp049Attacking;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        CustomShieldState.AbsorbingDamage -= OnShieldAbsorbingDamage;
        Scp049Handlers.Attacking -= OnScp049Attacking;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        // 通常の被ダメージは全量をシールドで受け、溢れた分だけ体力に通す。
        CustomShieldState.GetOrCreate(Player).Configure(ShieldValue, ShieldValue, damageReduction: 1f);
        base.OnSpawned();
    }

    protected override void OnRemoved()
    {
        CustomShieldState.Clear(Player);
        base.OnRemoved();
    }

    private void OnShieldAbsorbingDamage(CustomShieldAbsorbingDamageEventArgs ev)
    {
        if (!IsMine(ev.Player) || !ev.HurtingEvent.IsInstantKill)
            return;

        if (ev.Attacker is null || !ev.Attacker.IsScp)
            return;

        // SCP の即死攻撃は、残っているシールドをすべて失う代わりに一度だけ防ぐ。
        ev.HurtingEvent.IsAllowed = false;
        ev.IsAllowed = false;
        ev.State.ConsumeAll();
    }

    private void OnScp049Attacking(AttackingEventArgs ev)
    {
        if (ev?.Target is null || !ev.IsAllowed || !IsMine(ev.Target))
            return;

        if (!CustomShieldState.TryGet(ev.Target, out var state) || !state.CanAcceptDamage)
            return;

        ev.IsAllowed = false;
        state.ConsumeAll();
    }
}
