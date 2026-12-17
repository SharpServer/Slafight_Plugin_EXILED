using CustomPlayerEffects;
using Exiled.API.Features;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class PapsiCola : CustomUsableItem
{
    public override string Name => "Papsi Cola";
    public override string Description => "「パプシの力で生き生きと」";
    public override ItemType BaseType => ItemType.AntiSCP207;

    protected override bool SuppressVanillaEffects => true;
    // バニラ効果を止めると消費もされないため、1 回で破棄させる。
    protected override int MaximumUses => 1;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.cyan;

    protected override void OnCustomUse()
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer()) return;

        owner.DisableEffect<AntiScp207>();
        owner.AddAhp(25f, decay: 3.5f);
        owner.EnableEffect<DamageBoost>(25, 10f);
        owner.EnableEffect<NaturalHeal>(5, 5f);
    }
}
