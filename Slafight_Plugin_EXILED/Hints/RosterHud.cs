#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Exiled.API.Features;
using Exiled.API.Features.Roles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Hints;

/// <summary>
/// 右上に出す味方一覧です。<see cref="CustomTeam.ShowsRoster"/> の陣営の生存者を、体力と距離を添えて並べます。
/// </summary>
public static class RosterHud
{
    /// <summary>1 つの陣営で並べる人数の上限です。体力の多い順に出し、残りは人数だけ示します。</summary>
    private const int MaxMembers = 8;

    /// <summary>
    /// このプレイヤーが見る味方一覧を組みます。一覧を出す陣営に載っていなければ null。
    /// </summary>
    /// <remarks>本人の体力は左下に出ているので載せません。複数の陣営に載る人 (SCP-3005) も 1 度だけ出します。</remarks>
    public static SquadHudState? Build(Player viewer)
    {
        if (!viewer.IsAlive) return null;

        List<CustomTeam> teams = [.. CustomTeam.All.Where(team => team.ShowsRoster && team.IsRosterMember(viewer))];

        if (teams.Count == 0) return null;

        HashSet<Player> listed = [viewer];
        List<RosterSection> sections = [];

        foreach (CustomTeam team in teams)
        {
            List<Player> members =
            [
                .. Player.List
                    .Where(player => player.IsSafePlayer() && player.IsAlive && !listed.Contains(player) && team.IsRosterMember(player))
                    .OrderByDescending(player => player.MaxHealth)
                    .ThenBy(player => player.Id)
            ];

            listed.UnionWith(members);

            string footer = team.RosterFooter(viewer);

            sections.Add(new RosterSection(
                team.Name,
                team.Color,
                [.. members.Take(MaxMembers).Select(member => Entry(viewer, member))],
                Mathf.Max(0, members.Count - MaxMembers),
                string.IsNullOrEmpty(footer) ? [] : footer.Split('\n')));
        }

        return new SquadHudState(sections);
    }

    private static RosterEntry Entry(Player viewer, Player member)
    {
        string name = CustomSeason.Current.LocalizeScpText(CustomRole.Of(member)?.Name ?? member.Role.Name).RemoveUnityRichTextTag();
        string distance = $"{Mathf.RoundToInt(Vector3.Distance(PositionOf(viewer), PositionOf(member)))}m";

        if (member.Role is Scp079Role computer)
            return new RosterEntry(name, $"Lv.{computer.Level}", string.Empty, distance, Ratio(computer.Energy, computer.MaxEnergy), null);

        bool hasShield = member.MaxHumeShield > 0f;

        return new RosterEntry(
            name,
            Number(member.Health),
            hasShield && member.HumeShield >= 1f ? $"+{Number(member.HumeShield)}" : string.Empty,
            distance,
            Ratio(member.Health, member.MaxHealth),
            hasShield ? Ratio(member.HumeShield, member.MaxHumeShield) : null);
    }

    private static string Number(float value) => Mathf.CeilToInt(value).ToString(CultureInfo.InvariantCulture);

    private static float Ratio(float value, float maximum) => maximum > 0f ? Mathf.Clamp01(value / maximum) : 0f;

    private static Vector3 PositionOf(Player player) =>
        player.Role is Scp079Role computer ? computer.CameraPosition : player.Position;
}
