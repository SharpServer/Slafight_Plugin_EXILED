using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.ForceSystem;

/// <summary>
/// 名札に部隊名と階級を出します。<c>%extrainfo%</c> の中身を返し、バニラの階級表示は消します。
/// </summary>
public static class ForceNameplate
{
    /// <summary>
    /// 名札に差し込む行を返します。部隊システムの対象外なら null。
    /// </summary>
    /// <remarks>色は <see cref="ServerColors"/> だけを使ってください。それ以外は名札ごと弾かれます。</remarks>
    public static string Text(Player player)
    {
        if (player?.Role is null) return null;

        // 変装中は実所属より外見を優先し、他者から見たときの本物の隊員と同等の名札行を出す。
        // 実メンバーではないため階級は常に一般隊員 (または単独) に留める。
        if (DisguiseAppearance.TryGetDisguise(player, out _))
        {
            if (!ForceDisguiseTracker.IsForceDisguised(player, out System.Type forceKind, out ForceBase shadowForce))
                return null;

            if (shadowForce is null)
                return $"<size=20><color={ServerColors.Nickel}>{ForceDisguiseTracker.AloneNameFor(forceKind)}</color></size>";

            string shadowColor = shadowForce.IsMainForce ? ServerColors.Yellow : ServerColors.Cyan;

            return $"<size=20><color={shadowColor}>{shadowForce.Name}</color> " +
                   $"<color={ServerColors.Silver}>{shadowForce.KindName}・{shadowForce.MemberName}</color></size>";
        }

        if (player.GetForceMember() is not { } member) return null;

        ForceBase force = member.Force;
        string rank = member.Level.NameOf(force);

        if (force is null)
        {
            string alone = ForceDisguiseTracker.AloneNameFor(member.Kind);
            string label = member.Level == ForceClassLevel.Alone ? alone : $"{alone}・{rank}";
            return $"<size=20><color={ServerColors.Nickel}>{label}</color></size>";
        }

        string color = force.IsMainForce ? ServerColors.Yellow : ServerColors.Cyan;

        return $"<size=20><color={color}>{force.Name}</color> " +
               $"<color={ServerColors.Silver}>{force.KindName}・{rank}</color></size>";
    }

    /// <summary>
    /// この人の名札を部隊システムの管理下に置いて描き直します。
    /// </summary>
    public static void Refresh(Player player)
    {
        if (player is null) return;

        CustomInfoDisplay.EnsureTracked(player);
        CustomInfoDisplay.Refresh(player);
    }
}
