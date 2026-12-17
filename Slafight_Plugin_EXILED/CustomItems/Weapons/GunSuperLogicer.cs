using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// カオス・コマンドーが運用する大容量強化型軽機関銃です。
/// </summary>
public sealed class GunSuperLogicer : CustomFirearm
{
    public override string Name => "Super Logicer";
    public override string Description => "給弾機構と銃身を強化し、150 発の制圧射撃を可能にした改良型 Logicer。";
    public override ItemType BaseType => ItemType.GunLogicer;
    public override Rarity Rarity => Rarity.Epic;

    protected override Vector3 PickupScale => new(1.1f, 1.1f, 1.15f);
    protected override float? Damage => 25f;
    protected override int? MagazineCapacity => 150;
    protected override bool AttachmentsModifyCapacity => false;
}
