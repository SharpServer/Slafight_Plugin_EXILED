using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;

/// <summary>
/// ショットガンと工具箱で閉鎖区画・籠城拠点をこじ開ける E-11 突入二等兵です。
/// </summary>
public sealed class NtfBreacher : CustomRole
{
    public override string Name => "Nine-tailed Fox Breacher";
    public override string Description =>
        "近距離制圧と進路啓開を担う E-11 突入二等兵。\n" +
        "工具箱とショットガン・閃光弾で封鎖ドアや籠城拠点を突破せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfPrivate;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 1;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFOperative,
        ItemType.GunShotgun,
        ItemType.ArmorCombat,
        ItemType.Medkit,
        ItemType.GrenadeFlash,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(Toolbox),
    ];

    public override IReadOnlyDictionary<ItemType, ushort> Ammo => new Dictionary<ItemType, ushort>
    {
        [ItemType.Ammo12gauge] = 28,
    };
}
