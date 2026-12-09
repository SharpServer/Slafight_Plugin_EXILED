using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomItems.Armors;

/// <summary>
/// 施設管理官などの要人向けに軽量化された重装甲ボディアーマーです。
/// </summary>
public sealed class ArmorVip : CustomArmor
{
    public override string Name => "VIP重装防弾ベスト";
    public override string Description => "重要職員向けに軽量・高防御化を施した特注ボディアーマー。";
    public override ItemType BaseType => ItemType.ArmorHeavy;
    public override Rarity Rarity => Rarity.Rare;

    protected override int? VestEfficacy => 85;
    protected override int? HelmetEfficacy => 85;
    protected override float? Weight => 1.35f;
    protected override float? StaminaUseMultiplier => 0.65f;
}
