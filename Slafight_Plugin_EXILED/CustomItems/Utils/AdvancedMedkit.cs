using CustomPlayerEffects;
using Exiled.API.Features;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// 通常より回復量が多く、AHP 付与と状態異常治療を同時に行う高度救急キットです。
/// </summary>
public sealed class AdvancedMedkit : CustomUsableItem
{
    public override string Name => "高度救急キット";
    public override string Description => "通常より高性能な救急キット。体力を 85 回復し、軽度の AHP 付与と主要状態異常の治療を行う。";
    public override ItemType BaseType => ItemType.Medkit;
    public override Rarity Rarity => Rarity.Uncommon;

    protected override bool SuppressVanillaEffects => true;
    protected override int MaximumUses => 1;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.green;

    protected override void OnCustomUse()
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer())
            return;

        owner.Heal(85f);
        owner.AddAhp(25f, 75f, 1.5f);
        owner.DisableEffect<Bleeding>();
        owner.DisableEffect<Concussed>();
        owner.DisableEffect<Burned>();
        owner.DisableEffect<Poisoned>();

        owner.ShowHint("<size=22><color=#88ff88>高度救急キットで重傷を処置した。</color></size>", 3f);
    }
}
