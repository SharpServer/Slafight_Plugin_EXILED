using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Armors;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;

/// <summary>
/// 歩兵用コンバットアーマーと複数の閃光弾で分隊の先頭を切る E-11 先導二等兵です。
/// </summary>
public sealed class NtfPointman : CustomRole
{
    public override string Name => "Nine-tailed Fox Pointman";
    public override string Description =>
        "分隊の先頭で接敵・突入を担う E-11 先導二等兵。\n" +
        "歩兵用コンバットアーマーと複数の閃光弾で敵の初動を崩せ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunCrossvec,
        ItemType.Medkit,
        ItemType.GrenadeFlash,
        ItemType.GrenadeFlash,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(ArmorInfantry),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 160,
    };
}
