using System.Collections.Generic;
using System;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Epsilon11;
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
    public override string Description => "FIREFLYを投げ、周囲の敵の数を確認して本隊に報告せよ。";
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
        typeof(Firefly),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo9x19] = 144,
    };
}
