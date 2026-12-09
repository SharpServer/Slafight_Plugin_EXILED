using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomItems.Armors;

/// <summary>
/// 機動性を重視して再設計された歩兵用コンバットアーマーです。
/// </summary>
public sealed class ArmorInfantry : CustomArmor
{
    public override string Name => "歩兵用コンバットアーマー";
    public override string Description => "従来の戦闘用ベストより機動性と保護性能のバランスを高めた強化アーマー。";
    public override ItemType BaseType => ItemType.ArmorCombat;
    public override Rarity Rarity => Rarity.Uncommon;

    protected override int? VestEfficacy => 70;
    protected override int? HelmetEfficacy => 75;
    protected override float? Weight => 1.15f;
    protected override float? StaminaUseMultiplier => 0.55f;
}
