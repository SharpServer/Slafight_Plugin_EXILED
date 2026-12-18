using System;
using System.Collections.Generic;
using AdminToys;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using HintServiceMeow.Core.Enum;
using HintServiceMeow.Core.Utilities;
using Interactables;
using Interactables.Verification;
using LabApi.Events.Arguments.ServerEvents;
using MEC;
using PlayerRoles.Voice.LandlinePhones;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Features.DisplayKit;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Hint = HintServiceMeow.Core.Models.Hints.Hint;

namespace Slafight_Plugin_EXILED.Hints;

public sealed class InteractableHints : EventHandlerBase
{
    private const string HintId = "Slafight_InteractablePrompt";
    private const float UpdateInterval = 0.1f;

    private readonly RaycastHit[] _rayHits = new RaycastHit[16];
    private readonly Dictionary<int, PlayerDisplay> _visibleHints = new();
    private CoroutineHandle _loop;

    public override void RegisterEvents()
    {
        Exiled.Events.Handlers.Player.Left += OnLeft;
        _loop = Timing.RunCoroutine(UpdateHints());

        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        Exiled.Events.Handlers.Player.Left -= OnLeft;
        Timing.KillCoroutines(_loop);
        ClearHints();

        base.UnregisterEvents();
    }

    public override void OnServerRoundEnded(RoundEndedEventArgs ev) => ClearHints();
    public override void OnServerRoundRestarted() => ClearHints();

    private IEnumerator<float> UpdateHints()
    {
        while (true)
        {
            if (Round.IsStarted && !Round.IsEnded)
            {
                foreach (Player player in Player.List)
                {
                    if (!player.IsSafePlayer() || !NetGuards.IsReadyClient(player) || !player.IsAlive)
                    {
                        RemoveHint(player);
                        continue;
                    }

                    var label = FindLookTargetLabel(player);
                    if (label == null)
                    {
                        RemoveHint(player);
                        continue;
                    }

                    ShowHint(player, label);
                }
            }

            yield return Timing.WaitForSeconds(UpdateInterval);
        }
    }

    private string? FindLookTargetLabel(Player player)
    {
        var camera = player.CameraTransform;
        if (camera == null)
            return null;

        var hub = player.ReferenceHub;
        var search = hub.searchCoordinator;
        float interactDistance = StandardDistanceVerification.DefaultMaxDistance;
        float searchDistance = search != null ? search.RayDistance : 0f;
        float distance = Mathf.Max(interactDistance, searchDistance);
        var ray = new Ray(camera.position, camera.forward);
        int mask = InteractionCoordinator.RaycastMask;
        RaycastHit[] hits = _rayHits;
        int count = Physics.RaycastNonAlloc(ray, hits, distance, mask, QueryTriggerInteraction.Collide);

        // A full buffer can omit the nearest hit.
        if (count == hits.Length)
        {
            hits = Physics.RaycastAll(ray, distance, mask, QueryTriggerInteraction.Collide);
            count = hits.Length;
        }

        InvisibleInteractableToy? target = null;
        LandlinePhone? phone = null;
        float nearestDistance = float.PositiveInfinity;
        float obstructionDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            Collider collider = hit.collider;
            if (collider == null || collider.transform.IsChildOf(hub.transform))
                continue;

            if (collider.TryGetComponent(out InvisibleInteractableToy toy) && collider == toy._collider)
            {
                if (hit.distance < nearestDistance)
                {
                    if (toy.TryGetComponent<ProximityChat.LandlineTarget>(out var proxy))
                    {
                        if (!ProximityChat.Handler.CanPlayerUseProximityChat(player) || proxy.Collider == null)
                            continue;

                        phone = proxy.Collider.Target as LandlinePhone;
                    }
                    else
                        phone = null;
                    target = toy;
                    nearestDistance = hit.distance;
                }
            }
            else if (hit.distance < nearestDistance && hit.distance < interactDistance &&
                     collider.GetComponentInParent<InteractableCollider>()?.Target is LandlinePhone landline)
            {
                target = null;
                phone = landline;
                nearestDistance = hit.distance;
            }
            else if (!collider.isTrigger && hit.distance < obstructionDistance)
            {
                obstructionDistance = hit.distance;
            }
        }

        if (nearestDistance > obstructionDistance)
            return null;

        // 電話本体と補助の Interactable で同じ操作を案内する。
        if (phone != null && ProximityChat.Handler.CanPlayerUseProximityChat(player))
        {
            return phone.CurState switch
            {
                LandlinePhone.PhoneState.Idle => LandlinePhone.InCallInstances.Count == 0
                    ? "施設内電話で発信" : "通話に参加",
                LandlinePhone.PhoneState.Ringing => "施設内電話に応答",
                LandlinePhone.PhoneState.InCall when LandlineCallManager.ServerGetPhoneUsers(phone) <= 1
                    => "通話を切断",
                _ => null,
            };
        }

        if (target == null || !target.isServer || target.IsLocked ||
            (ObjectPrefabInteractionRouter.TryRouteToy(target, out var handle) && !handle.Enabled))
            return null;

        if (target.InteractionDuration <= 0f)
            return nearestDistance < interactDistance ? GetDisplayName(target) : null;

        return search != null && nearestDistance <= searchDistance &&
            (target.transform.position - hub.transform.position).sqrMagnitude <= search.ServerMaxRayDistanceSqr
            ? GetDisplayName(target) : null;
    }

    private static string GetDisplayName(InvisibleInteractableToy toy) =>
        toy.TryGetComponent(out InteractableHintMetadata metadata) ? metadata.DisplayName : string.Empty;

    private void ShowHint(Player player, string name)
    {
        if (HudBackend.UseDisplayKitPrimary)
        {
            RemoveLegacyHint(player.Id);
            string cleanName = name.Replace('\r', ' ').Replace('\n', ' ').Replace('<', '＜').Replace('>', '＞');
            string action = cleanName.Length == 0 ? "インタラクト" : cleanName;
            string sub = cleanName.Length == 0 ? string.Empty : "インタラクト可能";
            HudBackend.SetInteract(player, new InteractHudState("E", action, sub, true));
            return;
        }

        if (!_visibleHints.TryGetValue(player.Id, out var display))
        {
            display = PlayerDisplay.Get(player.ReferenceHub);
            _visibleHints.Add(player.Id, display);
        }

        string text;
        if (name.Length == 0)
        {
            text = "<color=#C8C8C8>インタラクト可能</color>";
        }
        else
        {
            string label = name.Replace('\r', ' ').Replace('\n', ' ').Replace('<', '＜').Replace('>', '＞');
            text = $"<color=#C8C8C8>{label}\nインタラクト可能</color>";
        }
        if (display.GetHint(HintId) is { } hint)
        {
            if (!string.Equals(hint.Text, text, StringComparison.Ordinal))
                hint.Text = text;
            return;
        }

        display.AddHint(new Hint
        {
            Id = HintId,
            Text = text,
            FontSize = 26,
            Alignment = HintAlignment.Center,
            YCoordinate = 600,
            SyncSpeed = HintSyncSpeed.Fast,
        });
    }

    private void OnLeft(LeftEventArgs ev) => RemoveHint(ev.Player);

    private void RemoveHint(Player? player)
    {
        if (player == null)
            return;

        if (HudBackend.UseDisplayKitPrimary)
            HudBackend.SetInteract(player, InteractHudState.Hidden);

        RemoveLegacyHint(player.Id);
    }

    private void RemoveLegacyHint(int playerId)
    {
        if (!_visibleHints.TryGetValue(playerId, out var display))
            return;

        _visibleHints.Remove(playerId);
        display.RemoveHint(HintId);
    }

    private void ClearHints()
    {
        foreach (Player player in Player.List)
        {
            if (player != null && player.IsSafePlayer())
                HudBackend.SetInteract(player, InteractHudState.Hidden);
        }

        foreach (var display in _visibleHints.Values)
            display.RemoveHint(HintId);
        _visibleHints.Clear();
    }
}
