using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;

/// <summary>
/// E-11-SR による中〜長距離の援護射撃を担う E-11 支援射手二等兵です。
/// </summary>
public sealed class NtfMarksman : CustomRole
{
    public override string Name => "Nine-tailed Fox Marksman";
    public override string Description =>
        "中距離援護射撃を担う E-11 支援射手二等兵。\n" +
        "長い通路や地上戦での精密射撃により、前衛部隊の前進を支えよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunE11SR,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.Painkillers,
        ItemType.Radio,
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo556x45] = 90,
        [ItemType.Ammo9x19] = 40,
    };
}
