using System;
using Exiled.API.Features;
using Exiled.API.Features.Hazards;
using Exiled.API.Features.Roles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>
/// 周囲に複数の汚物 (Tantrum) を撒く能力です。SCP-173 が使用します。
/// </summary>
public sealed class PlaceTantrumAbility : AbilityBase
{
    public override string Name => "汚物生成";
    public override string Description => "周囲 5m に 5 個の汚物を展開します。";
    public override float Cooldown => 80f;

    protected override bool CanUse(out string failureReason)
    {
        if (!base.CanUse(out failureReason)) return false;
        if (Player.Role is not Scp173Role { IsObserved: true }) return true;

        failureReason = "見られている間は使えません。";
        return false;
    }

    protected override void OnUsed()
    {
        PlaceAround(Player.Position);
    }

    /// <summary>
    /// 指定座標の周囲へ汚物を複数配置します。
    /// </summary>
    public static void PlaceAround(Vector3 origin, int count = 5, float radius = 5f)
    {
        for (int i = 0; i < count; i++)
        {
            try
            {
                TantrumHazard.PlaceTantrum(origin.GetRandomSquarePosition(radius));
            }
            catch (Exception exception)
            {
                Log.Error($"[PlaceTantrumAbility] 汚物の配置に失敗しました: {exception}");
                return;
            }
        }
    }
}
