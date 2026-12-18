using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;

/// <summary>
/// E-11-SR 斥候支援型による中〜長距離の援護射撃を担う E-11 支援射手二等兵です。
/// </summary>
public sealed class NtfMarksman : CustomRole
{
    public override string Name => "Nine-tailed Fox Marksman";
    public override string Description => "OBSERVERで命中した敵を近くの味方に2秒間共有せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.Painkillers,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems => [typeof(GunE11Support)];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 90,
        [ItemType.Ammo9x19] = 40,
    };
}
