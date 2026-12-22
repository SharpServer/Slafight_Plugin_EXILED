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

    private const string MutedColor = "#9a9a9a";

    /// <summary>
    /// このプレイヤーが見る味方一覧を組みます。一覧を出す陣営に載っていなければ null。
    /// </summary>
    public static SquadHudState? Build(Player viewer)
    {
        if (!viewer.IsAlive) return null;

        List<CustomTeam> teams = [.. CustomTeam.All.Where(team => team.ShowsRoster && team.IsRosterMember(viewer))];

        if (teams.Count == 0) return null;

        // 複数の陣営に載る役職 (SCP-3005) は、2 つ目からを小見出しで続ける。
        string header = string.Empty;
        List<string> lines = [];

        foreach (CustomTeam team in teams)
        {
            List<Player> members =
            [
                .. Player.List
                    .Where(player => player.IsSafePlayer() && player.IsAlive && team.IsRosterMember(player))
                    .OrderByDescending(player => player.MaxHealth)
                    .ThenBy(player => player.Id)
            ];

            string title = $"{team.HudName} <color={MutedColor}>{members.Count}</color>";

            if (header.Length == 0)
                header = title;
            else
                lines.Add($"<b>{title}</b>");

            lines.AddRange(members.Take(MaxMembers).Select(member => MemberLine(viewer, member, team)));

            if (members.Count > MaxMembers)
                lines.Add($"<color={MutedColor}>他 {members.Count - MaxMembers} 名</color>");

            if (team.RosterFooter(viewer) is { Length: > 0 } footer)
                lines.AddRange(footer.Split('\n'));
        }

        return new SquadHudState(header, lines, isVisible: true);
    }

    private static string MemberLine(Player viewer, Player member, CustomTeam team)
    {
        string name = CustomSeason.Current.LocalizeScpText(CustomRole.Of(member)?.Name ?? member.Role.Name).RemoveUnityRichTextTag();
        string line = $"<color={team.Color}>{name}</color>  {Status(member)}";

        if (member == viewer) return line;

        int distance = Mathf.RoundToInt(Vector3.Distance(PositionOf(viewer), PositionOf(member)));

        return $"{line}  <color={MutedColor}>{distance}m</color>";
    }

    private static string Status(Player player)
    {
        if (player.Role is Scp079Role computer)
            return $"Lv.{computer.Level}  {Gauge(computer.Energy, computer.MaxEnergy)} <color={MutedColor}>AP</color>";

        string health = $"{Gauge(player.Health, player.MaxHealth)} <color={MutedColor}>HP</color>";

        return player.MaxHumeShield > 0f
            ? $"{health}  {Gauge(player.HumeShield, player.MaxHumeShield)} <color={MutedColor}>HS</color>"
            : health;
    }

    private static string Gauge(float value, float maximum)
    {
        string color = ColorExtensions.ToGradientColor(maximum > 0f ? value / maximum : 0f, redToGreen: true).ToHex();

        return $"<color={color}>{Mathf.CeilToInt(value).ToString(CultureInfo.InvariantCulture)}</color>";
    }

    private static Vector3 PositionOf(Player player) =>
        player.Role is Scp079Role computer ? computer.CameraPosition : player.Position;
}
