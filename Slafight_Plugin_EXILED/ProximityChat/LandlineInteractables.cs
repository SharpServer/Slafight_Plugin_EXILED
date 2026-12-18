using System.Collections.Generic;
using AdminToys;
using Interactables;
using Interactables.Verification;
using LabApi.Events.Arguments.PlayerEvents;
using InteractableToy = LabApi.Features.Wrappers.InteractableToy;
using PlayerRoles.Voice.LandlinePhones;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;
using Player = Exiled.API.Features.Player;

namespace Slafight_Plugin_EXILED.ProximityChat;

// クライアントが電話に命中しない場合でも、通常の操作キーで要求を送れるようにする。
public sealed class LandlineInteractables : EventHandlerBase
{
    private readonly List<InteractableToy> _toys = [];

    public override void OnServerRoundStarted()
    {
        Clear();
        foreach (var phone in LandlinePhone.AllInstances)
        {
            if (phone == null || !InteractableCollider.AllInstances.TryGetValue(phone, out var colliders))
                continue;

            foreach (var collider in colliders.Values)
            {
                if (collider == null || collider.GetComponentInChildren<Collider>() is not { } shape)
                    continue;

                var bounds = shape.bounds;
                bounds.Expand(0.08f);
                var toy = InteractableToy.Create(bounds.center, Quaternion.identity, bounds.size,
                    parent: null, networkSpawn: false);
                toy.Shape = InvisibleInteractableToy.ColliderShape.Box;
                toy.InteractionDuration = 0f;
                toy.Base.gameObject.AddComponent<LandlineTarget>().Collider = collider;
                toy.Spawn();
                _toys.Add(toy);
                toy.Base.netIdentity.InitShowState(new NetworkShowState
                {
                    VisibilityPredicate = Handler.CanPlayerUseProximityChat,
                });
            }
        }
    }

    public override void OnPlayerInteractedToy(PlayerInteractedToyEventArgs ev)
    {
        var toy = ev.Interactable?.Base;
        if (toy == null || !toy.TryGetComponent<LandlineTarget>(out var target))
            return;

        var hub = ev.Player.ReferenceHub;
        var player = Player.Get(hub);
        if (!Handler.CanPlayerUseProximityChat(player) || !player.IsAlive)
            return;

        var collider = target.Collider;
        var camera = player.CameraTransform;
        if (collider == null || collider.Target is not LandlinePhone phone || camera == null ||
            !Physics.Raycast(camera.position, camera.forward, out var hit,
                StandardDistanceVerification.DefaultMaxDistance, InteractionCoordinator.RaycastMask,
                QueryTriggerInteraction.Collide))
            return;

        if (hit.collider != toy._collider && hit.collider.GetComponentInParent<InteractableCollider>() != collider)
            return;

        if (phone.VerificationRule.ServerCanInteract(hub, collider))
            phone.ServerInteract(hub, collider.ColliderId);
    }

    public override void OnServerRoundRestarted() => Clear();
    protected override void OnDisposed() => Clear();

    private void Clear()
    {
        foreach (var toy in _toys)
        {
            if (toy.Base == null)
                continue;

            toy.Base.netIdentity.RemoveShowState();
            toy.Destroy();
        }
        _toys.Clear();
    }
}

internal sealed class LandlineTarget : MonoBehaviour
{
    public InteractableCollider Collider;
}
