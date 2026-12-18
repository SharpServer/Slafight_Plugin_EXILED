using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.Sequences;

/// <summary>
/// OMEGA WARHEAD のカウントダウン中に施設外へ逃げ切った人間と、その決着を扱います。
/// </summary>
internal static class OmegaEvacuation
{
    private const float TrackInterval = 0.25f;

    /// <summary>脱出ゾーンの外に出たことのある命です。</summary>
    /// <remarks>NTF の到着地点は脱出ゾーンの中にあるので、外から入り直した人だけを脱出と数えます。</remarks>
    private static readonly HashSet<int> SeenOutside = [];

    /// <summary>入り直しの案内を出し終えた命です。</summary>
    private static readonly HashSet<int> Reminded = [];

    private static readonly HashSet<uint> Escapees = [];

    private static OmegaWarheadSequence sequence;
    private static SequenceRun run;

    /// <summary>
    /// 脱出者が出たときに勝つ陣営です。最初に逃げ切った人の側になります。まだ居なければ null。
    /// </summary>
    public static CustomTeam Winner { get; private set; }

    /// <summary>脱出者が居て、残った人の結末がまだ決まっていないかどうか。</summary>
    public static bool IsAwaitingOutcome => Winner is not null && run is { IsActive: true };

    /// <summary>起爆までのカウントダウン中で、脱出を受け付けているかどうか。</summary>
    public static bool IsOpen => run is { IsActive: true } && sequence.GetRemainingSeconds() > 0f;

    /// <summary>カウントダウンに合わせて脱出の受付を始めます。</summary>
    public static void Begin(OmegaWarheadSequence omega, SequenceRun scope)
    {
        Clear();
        sequence = omega;
        run = scope;

        // 起爆で終わったときだけ、ラウンドの決着が付くまで脱出の結果を残す。
        scope.OnEnd(() =>
        {
            if (scope.EndReason != SequenceEndReason.Completed || omega.SuppressDetonationKill)
                Clear();
        });
        RoundScope.Current.OnEnd(Clear);

        scope.RunCoroutine(TrackOutside());
    }

    /// <summary>この人を施設外へ逃がすかどうか。脱出ゾーンの中に居る人について呼びます。</summary>
    public static bool Accepts(in EscapeContext escape)
    {
        if (!IsOpen || !escape.Player.IsHuman || WinnerFor(escape.Team) is null) return false;

        int life = escape.Player.LifeIdentifier;
        if (SeenOutside.Contains(life)) return true;

        if (Reminded.Add(life))
            HudBackend.ShowToast(
                escape.Player,
                new ToastHudPayload("OMEGA WARHEAD", "ここは脱出地点です。一度離れて入り直すと、施設外へ脱出できます。", 7f),
                "omega-evacuation");

        return false;
    }

    /// <summary>逃げ切った人を記録します。渡すのは脱出する前の状況です。</summary>
    public static void Record(in EscapeContext escape)
    {
        Escapees.Add(escape.Player.GetNetId());
        Winner ??= WinnerFor(escape.Team);

        HudBackend.ShowToast(
            escape.Player,
            new ToastHudPayload("脱出成功", "OMEGA WARHEADの爆発圏外へ逃げ切りました。", 8f),
            "omega-evacuation");
    }

    /// <summary>逃げ切った人かどうか。カウントダウン中の増援に混ぜて爆心地へ戻さないために使います。</summary>
    public static bool HasEscaped(Player player) =>
        run is { IsActive: true } && Escapees.Contains(player.GetNetId());

    /// <summary>脱出を勝ちとして数える側の陣営です。SCP と、勝敗に関わらない役職は null。</summary>
    private static CustomTeam WinnerFor(CustomTeam team) =>
        team is null or ScpTeam
            ? null
            : CustomTeam.All
                .Where(other => other.Victory is not null && other.IsSameSide(team))
                .OrderByDescending(other => other.Victory.Priority)
                .FirstOrDefault();

    private static IEnumerator<float> TrackOutside()
    {
        while (true)
        {
            foreach (Player player in Player.List)
            {
                if (player.IsSafePlayer() && player.IsAlive && !Escape.CanEscape(player.ReferenceHub, out _, out _))
                    SeenOutside.Add(player.LifeIdentifier);
            }

            yield return Timing.WaitForSeconds(TrackInterval);
        }
    }

    private static void Clear()
    {
        SeenOutside.Clear();
        Reminded.Clear();
        Escapees.Clear();
        Winner = null;
        sequence = null;
        run = null;
    }
}
