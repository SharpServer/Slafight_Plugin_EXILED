using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;

/// <summary>
/// S-NAV と軽装機動力を活かし、先行索敵・情報共有を担う E-11 偵察二等兵です。
/// </summary>
public sealed class NtfRecon : CustomRole
{
    public override string Name => "Nine-tailed Fox Recon";
    public override string Description =>
        "軽装・高機動で先行偵察を担う E-11 偵察二等兵。\n" +
        "S-NAV 300 と FSP-18 を活かし、SCP や敵部隊の位置を本隊へ報告せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.ArmorLight,
        ItemType.Medkit,
        ItemType.GrenadeFlash,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(GunFSP18),
        typeof(SNAV300),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 144,
    };
}
