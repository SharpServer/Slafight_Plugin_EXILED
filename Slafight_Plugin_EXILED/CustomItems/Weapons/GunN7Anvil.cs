using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 機動部隊 Nu-7 の元帥が運用する分隊支援火器です。
/// </summary>
public sealed class GunN7Anvil : CustomFirearm
{
    public override string Name => "MTF-N7-SAW \"Anvil\"";
    public override string Description =>
        "Nu-7 の戦線を支える分隊支援火器。\n" +
        "一発の威力は控えめだが、大容量の弾倉で敵を受け止め続ける。";
    public override ItemType BaseType => ItemType.GunFRMG0;
    public override Rarity Rarity => Rarity.Rare;
    protected override Vector3 PickupScale => new(1.1f, 1.15f, 1.2f);
    protected override float? Damage => 24f;
    protected override int? MagazineCapacity => 100;
}
