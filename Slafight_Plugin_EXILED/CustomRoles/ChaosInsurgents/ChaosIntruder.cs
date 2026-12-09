using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Keycards;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// カオス陣営の初回ウェーブ（先遣隊）として地上から投入される侵入班です。
/// </summary>
public sealed class ChaosIntruder : CustomRole
{
    public override string Name => "Chaos Intruder";
    public override string Description =>
        "施設制圧の先陣を切るカオス先遣侵入班。\n" +
        "侵入用ハッキングカードと機動力を活かし、Dクラス職員を救出せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosConscript;
    public override Vector3? SpawnPosition => PositionProvider.GetChaosSpawnPosition();
    public override float? MaxHealth => 105f;
    public override int ForceRolePower => 2;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.GunCrossvec,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.Adrenaline,
        ItemType.GrenadeFlash,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(KeycardChaosIntruder),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 160,
    };
}
