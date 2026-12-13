using Exiled.API.Features;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// アドレナリンの効果に加えて大きく回復する注射器型メディキットです。
/// </summary>
/// <remarks>
/// master 版は落ちているときに "Alienisolation_medkit" を表示していましたが、現行の MapWorks に
/// 該当スキマティックが無いため指定していません。用意できたら <see cref="CustomItem"/> の
/// PickupSchematicName を override してください。
/// </remarks>
public sealed class Medicine : CustomUsableItem
{
    private const float HealAmount = 75f;
    private const float AhpAmount = 60f;

    public override string Name => "注射器型メディキット";
    public override string Description =>
        "セラムをベースに、医務室のニーズに合わせて開発された即時医療薬。\n" +
        "激務の財団職員をだいたい一発で治せる優れモノ。";
    public override ItemType BaseType => ItemType.Adrenaline;
    public override Rarity Rarity => Rarity.Uncommon;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.yellow;

    // バニラのアドレナリン効果は残し、消費もバニラに任せる。
    protected override void OnCustomUse()
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer())
            return;

        owner.Heal(HealAmount);
        owner.AddAhp(AhpAmount);
    }
}
