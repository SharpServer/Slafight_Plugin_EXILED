using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class Quarter : CustomItem
{
    public override string Name => "Quarter";
    public override string Description => "25セント硬貨。特に意味はない";
    public override ItemType BaseType => ItemType.Coin;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.white;
}
