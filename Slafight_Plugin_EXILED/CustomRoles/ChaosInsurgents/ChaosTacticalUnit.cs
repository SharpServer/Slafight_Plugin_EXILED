using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.ChaosInsurgents;

/// <summary>
/// 戦術リボルバーと突撃銃を併用するカオス戦術部隊員です。
/// </summary>
public sealed class ChaosTacticalUnit : CustomRole
{
    public override string Name => "Chaos Tactical Unit";
    public override string Description =>
        "近〜中距離制圧に特化したカオス戦術部隊員。\n" +
        "AK と Tactical Revolver、閃光手榴弾を駆使して防衛線を突破せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ChaosTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ChaosRifleman;
    public override Vector3? SpawnPosition => PositionProvider.GetChaosSpawnPosition();
    public override float? MaxHealth => 110f;
    public override int ForceRolePower => 2;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardChaosInsurgency,
        ItemType.GunAK,
        ItemType.Medkit,
        ItemType.Painkillers,
        ItemType.GrenadeFlash,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunTacticalRevolver),
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo762x39] = 120,
        [ItemType.Ammo44cal] = 24,
    };
}
