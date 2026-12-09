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
/// 防御・持続回復・出血/毒治療を行う耐久系血清（Serum-D）です。
/// </summary>
public sealed class SerumD : CustomUsableItem
{
    public override string Name => "Serum-D";
    public override string Description =>
        "耐久・回復特化型の特殊血清。\n体力を回復し、一時的な被ダメージ軽減と自然治癒を付与する。";
    public override ItemType BaseType => ItemType.Adrenaline;
    public override Rarity Rarity => Rarity.Rare;

    protected override bool SuppressVanillaEffects => true;
    protected override int MaximumUses => 1;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.35f, 0.78f, 1f);

    protected override void OnCustomUse()
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer())
            return;

        owner.Heal(35f);
        owner.AddAhp(40f, 80f, 1.2f);
        owner.EnableEffect<DamageReduction>(25, 18f);
        owner.EnableEffect<NaturalHeal>(1, 10f);

        owner.DisableEffect<Bleeding>();
        owner.DisableEffect<Poisoned>();
        owner.DisableEffect<Burned>();

        owner.ShowHint("<size=22><color=#66ccff>Serum-D 投与: 防御力と再生力が強化された！</color></size>", 3f);
    }
}
