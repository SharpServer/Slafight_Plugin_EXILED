using CustomPlayerEffects;
using Exiled.API.Features;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// 戦闘力・機動力・射撃精度を一時的に引き上げる攻撃系血清（Serum-C）です。
/// </summary>
public sealed class SerumC : CustomUsableItem
{
    public override string Name => "Serum-C";
    public override string Description =>
        "戦闘特化型の特殊血清。\n使用すると一時的に移動速度・攻撃力・銃器操作性が上昇し、視覚妨害を解除する。";
    public override ItemType BaseType => ItemType.Adrenaline;
    public override Rarity Rarity => Rarity.Rare;

    protected override bool SuppressVanillaEffects => true;
    protected override int MaximumUses => 1;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(1f, 0.35f, 0.35f);

    protected override void OnCustomUse()
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer())
            return;

        owner.AddAhp(30f, 75f, 1.5f);
        owner.EnableEffect<MovementBoost>(15, 20f);
        owner.EnableEffect<DamageBoost>(5, 18f);
        owner.EnableEffect<Scp1853>(1, 20f);

        owner.DisableEffect<Concussed>();
        owner.DisableEffect<Flashed>();
        owner.DisableEffect<Blindness>();
        owner.DisableEffect<Exhausted>();

        owner.ShowHint("<size=22><color=#ff7766>Serum-C 投与: 戦闘能力が上昇した！</color></size>", 3f);
    }
}
