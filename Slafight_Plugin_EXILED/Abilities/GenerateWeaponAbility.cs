using System.Collections.Generic;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Weapons;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>
/// SCP-076-2 が任意の近接・投擲武器を具現化する選択式アビリティです。
/// </summary>
public sealed class GenerateWeaponAbility : AbilityBase
{
    public override string Name => "武器生成";
    public override string Description => "バトルアックスまたは投げナイフを具現化します。";
    public override float Cooldown => 120f;

    public override IReadOnlyList<AbilityOption> Options =>
    [
        new BattleAxeOption(),
        new ThrowKnifeOption(),
    ];

    protected override void OnUsed() => SelectedOption?.Use(Player);

    private sealed class BattleAxeOption : AbilityOption
    {
        public override string Name => "バトルアックス";
        public override string Description => "高威力の重戦斧を生成します。";

        public override bool CanUse(Player player, out string failureReason)
        {
            if (player.IsInventoryFull)
            {
                failureReason = "インベントリに空きがありません。";
                return false;
            }

            failureReason = null;
            return true;
        }

        public override void Use(Player player)
        {
            CustomItem.Give<BattleAxe>(player);
            player.ShowHint("<size=24><color=#ff6666>バトルアックスを具現化した！</color></size>", 2.5f);
        }
    }

    private sealed class ThrowKnifeOption : AbilityOption
    {
        public override string Name => "投げナイフ";
        public override string Description => "投擲用の出血ナイフを生成します。";

        public override bool CanUse(Player player, out string failureReason)
        {
            if (player.IsInventoryFull)
            {
                failureReason = "インベントリに空きがありません。";
                return false;
            }

            failureReason = null;
            return true;
        }

        public override void Use(Player player)
        {
            CustomItem.Give<ThrowKnife>(player);
            player.ShowHint("<size=24><color=#ff6666>投げナイフを具現化した！</color></size>", 2.5f);
        }
    }
}
