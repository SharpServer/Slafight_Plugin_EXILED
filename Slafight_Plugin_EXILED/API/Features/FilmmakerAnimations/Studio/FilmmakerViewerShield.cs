using System;
using CustomPlayerEffects;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Arguments.Scp096Events;
using LabApi.Events.Arguments.ServerEvents;
using LabApi.Events.Handlers;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// 見ている人の体はカメラの位置に実在するので、放っておくと役者の能力や死に巻き込まれます。
/// 台本にない画面効果・SCP-096 の標的化・CASSIE の放送と、出番前の役者の姿を見ている人から隠します。
/// </summary>
internal sealed class FilmmakerViewerShield : IDisposable
{
    private readonly FilmmakerScenePlayer owner;

    public FilmmakerViewerShield(FilmmakerScenePlayer owner)
    {
        this.owner = owner;
        PlayerEvents.UpdatingEffect += OnUpdatingEffect;
        PlayerEvents.ValidatedVisibility += OnValidatedVisibility;
        Scp096Events.AddingTarget += OnAddingTarget;
        ServerEvents.CassieQueuingScpTermination += OnQueuingScpTermination;
    }

    public void Dispose()
    {
        PlayerEvents.UpdatingEffect -= OnUpdatingEffect;
        PlayerEvents.ValidatedVisibility -= OnValidatedVisibility;
        Scp096Events.AddingTarget -= OnAddingTarget;
        ServerEvents.CassieQueuingScpTermination -= OnQueuingScpTermination;
    }

    /// <summary>SCP-953 の狩りの霧や爆風の難聴など。台本の ViewerEffect と、消える方向の変化は通す。</summary>
    private void OnUpdatingEffect(PlayerEffectUpdatingEventArgs ev)
    {
        if (ev.Intensity == 0 || owner.Stage.IsApplyingViewerEffect || !owner.IsViewer(ev.Player?.ReferenceHub))
            return;

        if (ev.Effect.Classification is StatusEffectBase.EffectClassification.Negative or StatusEffectBase.EffectClassification.Mixed)
            ev.IsAllowed = false;
    }

    private void OnValidatedVisibility(PlayerValidatedVisibilityEventArgs ev)
    {
        if (ev.IsVisible && owner.IsViewer(ev.Player?.ReferenceHub) &&
            owner.TryGetDriver(ev.Target?.ReferenceHub, out FilmmakerActorDriver actor) && actor.IsHidden)
            ev.IsVisible = false;
    }

    /// <summary>カメラが顔を映しただけで 096 が怒り出し、見ている人にチェイス曲と遭遇音が鳴るのを防ぐ。</summary>
    private void OnAddingTarget(Scp096AddingTargetEventArgs ev)
    {
        if (owner.IsViewer(ev.Target?.ReferenceHub))
            ev.IsAllowed = false;
    }

    private void OnQueuingScpTermination(CassieQueuingScpTerminationEventArgs ev)
    {
        if (owner.TryGetDriver(ev.Player?.ReferenceHub, out _))
            ev.IsAllowed = false;
    }
}
