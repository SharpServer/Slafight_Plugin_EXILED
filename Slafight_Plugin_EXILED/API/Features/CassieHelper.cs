using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Extensions;
using Exiled.API.Features;
using PlayerRoles;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// 役職の終了放送をまとめて受け持ちます。呼び名は <see cref="CustomRole.Cassie"/>、
/// 死因は <see cref="CustomRole.ResolveTermination"/> が決めます。
/// </summary>
public static class CassieHelper
{
    /// <summary>同じ死因の終了を 1 つの放送にまとめる待ち時間です。本体と同じ長さにします。</summary>
    private const float MergeSeconds = 1f;

    private static readonly List<(RoleCassie Name, string Color, TerminationCause Cause)> Pending = [];
    private static RoundScope pendingRound;
    private static TerminationCause? killCause;

    /// <summary>
    /// 放送する死因を指定してプレイヤーを終了させます。
    /// 独自の理由で倒すと本体は死因を知らず放送もしないので、SCP を倒しうる仕掛けはこれを使います。
    /// </summary>
    public static void Kill(Player player, string deathReason, TerminationCause cause)
    {
        TerminationCause? previous = killCause;
        killCause = cause;

        try
        {
            player.Kill(deathReason);
        }
        finally
        {
            killCause = previous;
        }
    }

    /// <summary>
    /// 確定した死亡を放送します。こちらで放送を受け持ったら true、本体の放送に任せるなら false。
    /// </summary>
    internal static bool TryAnnounceDeath(ReferenceHub hub, DamageHandlerBase handler)
    {
        if (FilmmakerScenePlayer.TryFindActor(hub, out _, out _) || Player.Get(hub) is not { } player)
            return false;

        CustomRole role = CustomRole.Of(player);
        RoleCassie name = role is not null
            ? role.Cassie
            : killCause is not null && hub.IsSCP(false) && hub.GetRoleId() != RoleTypeId.Scp0492 ? RoleCassie.FromScpName(hub.GetRoleId().ToString()) : null;

        if (name is null) return false;

        ReferenceHub attackerHub = (handler as AttackerDamageHandler)?.Attacker.Hub;
        Player attacker = attackerHub == null || attackerHub == hub ? null : Player.Get(attackerHub);
        TerminationContext context = new(player, attacker, DamageTypeExtensions.GetDamageType(handler), killCause);

        Announce(
            name,
            name.Color ?? CustomTeam.Of(player)?.Color ?? ServerColors.Red,
            role?.ResolveTermination(context) ?? TerminationCause.Resolve(context));

        return true;
    }

    /// <summary>終了放送を予約します。続けて同じ死因で終了した分は 1 つにまとめて読みます。</summary>
    public static void Announce(RoleCassie name, string color, TerminationCause cause)
    {
        RoundScope round = RoundScope.Current;

        if (!ReferenceEquals(round, pendingRound))
        {
            Pending.Clear();
            pendingRound = round;
        }

        Pending.Add((name, color, cause));

        if (Pending.Count == 1)
            round.Delay(MergeSeconds, Flush);
    }

    private static void Flush()
    {
        CustomSeason season = CustomSeason.Current;

        foreach (var group in Pending.GroupBy(entry => entry.Cause).ToList())
        {
            string reading = string.Join(" . ", group.Select(entry => entry.Name.Reading));
            string subtitle = string.Join("、", group.Select(entry => $"<color={entry.Color}>{entry.Name.Subtitle}</color>"));

            Exiled.API.Features.Cassie.MessageTranslated(
                $"{season.LocalizeScpCassie(reading)} {season.LocalizeScpCassie(group.Key.Cassie)}",
                $"{season.LocalizeScpText(subtitle)} {season.LocalizeScpText(group.Key.Translated)}",
                true);
        }

        Pending.Clear();
    }
}

/// <summary>
/// 終了放送のうち、対象名の後ろに続く死因の部分です。
/// </summary>
/// <param name="Cassie">読み上げる死因です。</param>
/// <param name="Translated">字幕に出す死因です。「は、〜されました。」の形で書きます。</param>
public readonly record struct TerminationCause(string Cassie, string Translated)
{
    // C.A.S.S.I.E は知らない単語を黙って飛ばすので、読めない死因は字幕だけで伝える。
    private const string UnspecifiedCassie = "successfully terminated . termination cause unspecified";

    /// <summary>死亡の情報から死因を決めます。明示された死因、倒した相手、死因の種類の順に見ます。</summary>
    public static TerminationCause Resolve(TerminationContext death)
    {
        if (death.Cause is { } explicitCause) return explicitCause;

        // H.I.D Turret はタレット NPC が MicroHID を撃つので、相手の陣営より先に見る。
        if (death.Type is DamageType.MicroHidPrimaryFire or DamageType.MicroHidChargeFire or DamageType.MicroHidBrokenFire &&
            death.Attacker.IsHidTurretNpc())
            return Hid();

        if (death.Attacker is { } attacker)
        {
            if (CustomRole.Of(attacker)?.Cassie is { } killer)
                return new($"terminated by {killer.Reading}", $"は、<color={killer.Color ?? CustomTeam.Of(attacker)?.Color ?? ServerColors.Red}>{killer.Subtitle}</color>によって終了されました。");

            if (CustomTeam.Of(attacker) is { } team) return ByTeam(team);
        }

        return death.Type switch
        {
            DamageType.Warhead => AlphaWarhead(),
            DamageType.Decontamination => new("lost in decontamination sequence", "は、下層の除染手順により失われました。"),
            DamageType.Tesla => new("successfully terminated by automatic security system", "は、テスラゲートによって終了されました。"),
            DamageType.Recontainment => new("contained successfully", "は、正常に再収容されました。"),
            DamageType.Falldown => Unspoken("落下によって終了しました。"),
            DamageType.Crushed => Unspoken("押し潰されて終了しました。"),
            DamageType.PocketDimension => Unspoken("ポケットディメンションで失われました。"),
            DamageType.Bleeding => Unspoken("失血によって終了しました。"),
            DamageType.Poison => Unspoken("毒によって終了しました。"),
            DamageType.Asphyxiation => Unspoken("窒息によって終了しました。"),
            DamageType.Hypothermia => Unspoken("低体温症によって終了しました。"),
            DamageType.CardiacArrest => Unspoken("心停止によって終了しました。"),
            DamageType.Scp207 => Unspoken("SCP-207の過剰摂取によって終了しました。"),
            DamageType.ExplosionGrenade or DamageType.ExplosionCustom => Unspoken("爆発によって終了しました。"),
            _ => Unknown(),
        };
    }

    /// <summary>指定した陣営による正常な収容です。</summary>
    public static TerminationCause ByTeam(CustomTeam team) => new(
        $"contained successfully by {team.CassieName}",
        $"は、<color={team.Color}>{team.SubtitleName}</color>によって正常に収容されました。");

    /// <summary>H.I.D Turret による終了です。</summary>
    public static TerminationCause Hid() => new(
        "successfully terminated by H I D System .",
        "は、<color=yellow>H.I.D Turret</color>によって終了されました。");

    /// <summary>ALPHA WARHEAD による終了です。</summary>
    public static TerminationCause AlphaWarhead() => new(
        "successfully terminated by alpha warhead",
        "は、<color=red>ALPHA WARHEAD</color>によって終了されました。");

    /// <summary>OMEGA WARHEAD による終了です。</summary>
    public static TerminationCause OmegaWarhead() => new(
        "successfully terminated by omega warhead",
        "は、<color=#1E5BFF>OMEGA WARHEAD</color>によって終了されました。");

    /// <summary>アンチミームプロトコルによる無効化です。</summary>
    public static TerminationCause AntiMeme() => new(
        "Successfully neutralized by $pitch_.85 Anti- $pitch_1 Me mu Protocol.",
        $"は、<color={ServerColors.Magenta}>アンチミームプロトコル</color>により正常に無効化されました。");

    /// <summary>原因不明の終了です。</summary>
    public static TerminationCause Unknown() => new(UnspecifiedCassie, "は、不明な原因によって終了されました。");

    private static TerminationCause Unspoken(string translated) => new(UnspecifiedCassie, $"は、{translated}");
}
