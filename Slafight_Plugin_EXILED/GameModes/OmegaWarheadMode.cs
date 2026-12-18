using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomEffects;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Sequences;

namespace Slafight_Plugin_EXILED.GameModes;

public class OmegaWarheadMode : GameMode
{
    /// <summary>開始からOMEGAプロトコル宣言までの秒数です。</summary>
    private const float ProtocolAnnouncementDelay = 120f;

    /// <summary>宣言から起動までの秒数です。開始から起動までは合計 15 分 45 秒になります。</summary>
    private const float ActivationDelay = 825f;

    public override string Name => "OMEGA WARHEAD";

    public override int MinimumPlayers => 6;

    public override int Weight => 5;

    public override bool AllowsBreachAnnouncement => false;

    /// <inheritdoc />
    /// <remarks>起動を待つあいだに ALPHA WARHEAD で先に吹き飛ばさせません。</remarks>
    public override bool AllowsWarhead => false;

    protected override void OnStarted()
    {
        RoundHazardController.SetDeadmanSwitchBlocked(true);

        Exiled.API.Features.Cassie.MessageTranslated("ATTENTION, ALL PERSONNEL. SCP _SUFFIX_PLURAL_REGULAR ANOMALY POWER UP AND BREACH IS CONFIRMED FOR EVERY. PLEASE EVACUATE NOW FROM THIS FACILITY IMMEDIATELY. THINKING APPROACH _SUFFIX_PLURAL_SYLLABIC . . .",
            "全職員に通達。全SCPの異常な能力向上および収容違反が確認されました。<split>直ちに施設からの避難を行ってください。<split>現在対応策を検討中です…",
            true);
        foreach (var player in Player.List.Where(p => p.IsSafePlayer() && p.IsInTeam<ScpTeam>()))
        {
            player.MaxHealth += 2000f;
            player.EnableEffect<NaturalHeal>(duration: 20f,intensity: 100);
            player.EnableEffect<DamageBoost>(duration: 300f, intensity: 10);
        }
        var coroutine = Timing.RunCoroutine(Coroutine());
        Scope.Track(coroutine);
    }

    protected override void OnStopped() => RoundHazardController.SetDeadmanSwitchBlocked(false);

    private IEnumerator<float> Coroutine()
    {
        if (IsCanceled) yield break;
        yield return Timing.WaitForSeconds(ProtocolAnnouncementDelay);
        if (IsCanceled) yield break;
        Exiled.API.Features.Cassie.MessageTranslated("ATTENTION, ALL PERSONNEL. STATUS IS CRITICAL. OVER SEER COMMAND DECIDED OMEGA PROTOCOL. PLEASE EVACUATE FROM THIS FACILITY NOW.",
            "全職員に通達。事態は深刻であることが確認され、監督委員会は<color=blue><b>OMEGAプロトコル</b></color>の実施を決定しました。<split>繰り返しますが職員は直ちにこの施設から避難してください。",
            true);
        yield return Timing.WaitForSeconds(ActivationDelay);
        if (IsCanceled) yield break;
        if (!SequenceManager.TryStart(new OmegaWarheadSequence(),true))
            Log.Warn("[Slafight] OMEGA WARHEAD sequence did not start.");
    }
}