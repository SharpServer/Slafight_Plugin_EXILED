using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Sequences;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>施設制御による一度限りの強制起爆です。</summary>
public sealed class AlphaWarheadOverrideAbility : AbilityBase
{
    public static bool IsActivated { get; private set; }
    public override string Name => "ALPHA WARHEAD OVERRIDE";
    public override string Description => "アルファ弾頭を強制起爆します。";
    public override int MaxUses => 1;

    protected override bool CanUse(out string failureReason)
    {
        if (!base.CanUse(out failureReason)) return false;
        if (IsActivated || Warhead.IsInProgress || Warhead.IsDetonated || SequenceManager.CurrentSequence is OmegaWarheadSequence ||
            GameMode.Current is { AllowsWarhead: false })
        {
            failureReason = "現在はALPHA WARHEAD OVERRIDEを実行できません。";
            return false;
        }
        return true;
    }

    protected override void OnUsed()
    {
        IsActivated = true;
        RoundScope scope = RoundScope.Current;
        scope.OnEnd(() => IsActivated = false);
        foreach (Room room in Room.List)
            if (room != null) room.Color = Color.red;
        Exiled.API.Features.Cassie.MessageTranslated(
            "$PITCH_0.2 .g4 .g4 BY $PITCH_0.8 BY ORDER OF FACILITY SYSTEM CONTROL, ALPHA WARHEAD FORCE OPERATION ACTIVATED. DETONATE IN T MINUS 90 SECONDS.",
            "<color=red><b>BY ORDER OF FACILITY SYSTEM CONTROL, ALPHA WARHEAD FORCE OPERATION ACTIVATED. DETONATE IN T-90 SECONDS. </b></color>");
        scope.Delay(5f, () => SpeakerApi.Play(AudioPaths.Sequences.AlphaWarhead079, "AlphaWarhead", Vector3.zero, destroyOnEnd: true, maxDistance: 999999999f));
        scope.Delay(95f, () =>
        {
            // 待機中に通常起爆やオメガ弾頭が先行した場合は二重に起爆しない。
            if (!Warhead.IsDetonated && SequenceManager.CurrentSequence is not OmegaWarheadSequence)
                Warhead.Detonate();
        });
        Revoke<AlphaWarheadOverrideAbility>(Player);
    }
}
