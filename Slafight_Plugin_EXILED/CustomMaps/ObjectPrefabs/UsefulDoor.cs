using System;
using System.Collections.Generic;
using AdminToys;
using Exiled.API.Features;
using Interactables.Interobjects.DoorUtils;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Interface;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

/// <summary>Behavior bound to an authored block; never owns the surrounding schematic.</summary>
public abstract class UsefulDoorObject : ObjectPrefab, IObjectPrefabMarkerReceiver, IDoorPermissionRequester
{
    protected SchematicObjectPrefabObject? Marker;
    private InteractableHandle? interaction;

    public int AuthoringId { get; set; }
    public Vector3 InteractionCenter { get; set; }
    public Vector3 InteractionSize { get; set; } = Vector3.one;
    public float InteractionDuration { get; set; }
    public bool InteractionEnabled { get; set; } = true;
    public string HintDisplayName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public DoorPermissionFlags RequiredPermissions { get; set; }
    public bool RequireAll { get; set; } = true;
    public string AccessDeniedMessage { get; set; } = string.Empty;
    public string SecretCode { get; set; } = string.Empty;
    public override bool IsSaveable { get; set; } = false;
    protected override float SetupDelay => 0f;

    public void BindMarker(SchematicObjectPrefabObject marker) => Marker = marker;
    public Transform? MarkerTransform => Marker != null ? Marker.transform : null;
    internal bool IsInSchematic(SchematicObject? schematic)
        => Marker != null && schematic != null && ReferenceEquals(Marker.Schematic, schematic);
    public override bool FollowMarkerTransform => false;

    protected override void OnSetup()
    {
        if (Marker == null || !InteractionEnabled)
            return;
        interaction = AddInteractable(duration: InteractionDuration, offset: InteractionCenter, scale: InteractionSize);
        InteractableHintMetadata.SetDisplayName(interaction.Toy.Base, HintDisplayName);
        interaction.Interacting += OnInteracting;
        interaction.Interacted += OnInteracted;
        SyncManagedObjects();
    }

    private void OnInteracting(Player player, PlayerSearchingToyEventArgs ev)
    {
        if (ev.IsAllowed && !CanPlayerInteract(player))
            ev.IsAllowed = false;
    }

    private void OnInteracted(Player player, PlayerSearchedToyEventArgs ev)
    {
        if (CanPlayerInteract(player))
            Interact(player);
    }

    private bool CanPlayerInteract(Player player)
    {
        if (!player.IsSafePlayer() || Marker == null)
            return false;

        if (AccessDenial(player) is { } reason)
        {
            DoorAccessManager.Show(player, this, reason);
            return false;
        }

        return CanInteract;
    }

    internal DoorAccessDenialReason? AccessDenial(Player player)
    {
        if (IsLocked)
            return DoorAccessDenialReason.Locked;

        if (RequiredPermissions != DoorPermissionFlags.None &&
            !PermissionsPolicy.CheckPermissions(DoorAccessManager.AvailablePermissions(player.ReferenceHub, this)))
            return DoorAccessDenialReason.MissingPermissions;

        return DoorAccessManager.HasCorrectCode(player.ReferenceHub, SecretCode) ? null : DoorAccessDenialReason.IncorrectCode;
    }

    private DoorPermissionsPolicy PermissionsPolicy => new(RequiredPermissions, RequireAll);
    DoorPermissionsPolicy IDoorPermissionRequester.PermissionsPolicy => PermissionsPolicy;
    string IDoorPermissionRequester.RequesterLogSignature => Marker != null ? Marker.name : "UDoor";

    protected virtual bool CanInteract => true;
    protected abstract void Interact(Player player);

    public override void SyncManagedObjects()
    {
        if (Marker == null)
            return;
        foreach (InteractableHandle handle in Interactables)
        {
            if (handle.Toy.IsDestroyed)
                continue;
            Transform root = Marker.transform;
            // Keep toys unparented: network coordinates are world coordinates.
            handle.Toy.Transform.SetParent(null, true);
            handle.Toy.Transform.SetPositionAndRotation(root.TransformPoint(InteractionCenter), root.rotation);
            // LossyScale alone drops shear caused by rotated, non-uniformly scaled parents.
            // Project all three transformed half-axes onto the toy's rotation basis.
            Quaternion inverse = Quaternion.Inverse(root.rotation);
            Vector3 x = inverse * root.TransformVector(Vector3.right * InteractionSize.x);
            Vector3 y = inverse * root.TransformVector(Vector3.up * InteractionSize.y);
            Vector3 z = inverse * root.TransformVector(Vector3.forward * InteractionSize.z);
            handle.Toy.Transform.localScale = new Vector3(
                Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            handle.Toy.Base.NetworkMovementSmoothing = 0;
            handle.Toy.Base.NetworkPosition = handle.Toy.Transform.position;
            handle.Toy.Base.NetworkRotation = handle.Toy.Transform.rotation;
            handle.Toy.Base.NetworkScale = handle.Toy.Transform.localScale;
        }
    }

    protected void ReleaseInteraction()
    {
        if (interaction != null)
        {
            interaction.Interacting -= OnInteracting;
            interaction.Interacted -= OnInteracted;
            interaction = null;
        }
        Marker = null;
    }

    protected override void OnDestroy() => ReleaseInteraction();
    protected override void OnRoundRestarting() => ReleaseInteraction();
}

/// <summary>A sliding or custom animated door authored using UDoorComponent in Unity.</summary>
public sealed class UsefulDoor : UsefulDoorObject
{
    private CoroutineHandle animation;
    private Vector3 closedPosition;
    private float currentProgress;
    private bool targetOpen;
    private bool warheadHold;
    private AdminToyBase[] movingToys = [];
    private Animator? overrideAnimator;
    private bool overrideAnimatorWasEnabled;
    private AnimatorCullingMode overrideAnimatorCulling;
    private bool overrideReady;

    public Vector3 SlideOffset { get; set; } = new(1.5f, 0f, 0f);
    public float AnimationDuration { get; set; } = 0.7f;
    public bool StartOpen { get; set; }
    public UDoorActionPolicy ActionPolicy { get; set; } = UDoorActionPolicy.Toggle;
    public int OverrideAnimatorId { get; set; }
    public string OpenAnimationState { get; set; } = "Open";
    public string CloseAnimationState { get; set; } = "Close";
    public int AnimationLayer { get; set; }
    public bool IsOpen { get; private set; }
    public bool IsTransitioning { get; private set; }
    protected override bool CanInteract => !IsTransitioning && (OverrideAnimatorId == 0 || overrideReady);

    protected override void OnSetup()
    {
        if (Marker != null)
        {
            closedPosition = Marker.transform.localPosition;
            movingToys = Marker.GetComponentsInChildren<AdminToyBase>(true);
            foreach (AdminToyBase toy in movingToys)
            {
                toy.NetworkIsStatic = false;
                toy.NetworkMovementSmoothing = 60;
            }
            targetOpen = IsOpen = StartOpen;
            if (OverrideAnimatorId != 0)
            {
                overrideAnimator = Marker.Schematic?.GetBlockById(OverrideAnimatorId)?.GetComponent<Animator>();
                if (overrideAnimator != null && overrideAnimator.runtimeAnimatorController != null)
                {
                    overrideAnimatorWasEnabled = overrideAnimator.enabled;
                    overrideAnimatorCulling = overrideAnimator.cullingMode;
                    // UDoor samples the requested state itself; avoid a second Animator clock.
                    overrideAnimator.enabled = false;
                    overrideAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    overrideAnimator.Rebind();
                    overrideAnimator.Update(0f);
                    overrideReady = AnimationLayer >= 0 && AnimationLayer < overrideAnimator.layerCount &&
                        overrideAnimator.HasState(AnimationLayer, Animator.StringToHash(OpenAnimationState)) &&
                        overrideAnimator.HasState(AnimationLayer, Animator.StringToHash(CloseAnimationState));
                }
                if (!overrideReady)
                    Log.Warn($"[UDoor] '{Marker.name}' の独自Animatorまたは開閉ステートが見つかりません。Layer={AnimationLayer}, Open='{OpenAnimationState}', Close='{CloseAnimationState}'");
                else SetAnimationProgress(IsOpen, 1f);
            }
            else SetProgress(IsOpen ? 1f : 0f);
        }
        base.OnSetup();
        SetWarheadHold(RoundHazardController.HoldDoorsOpen);
    }

    // 避難中も収容室の封鎖・解除指示は記録し、中断後に最後の指示へ戻す。
    internal void SetWarheadHold(bool active)
    {
        if (warheadHold == active || Marker == null) return;
        warheadHold = active;
        if (active)
            OpenDoor(instant: false);
        else if (!targetOpen)
            ForceClose();
    }

    protected override void Interact(Player player) => Request(ActionPolicy switch
    {
        UDoorActionPolicy.Open => UDoorAction.Open,
        UDoorActionPolicy.Close => UDoorAction.Close,
        _ => UDoorAction.Toggle,
    });

    public UDoorInteractionResult Request(UDoorAction action = UDoorAction.Toggle)
    {
        if (Marker == null) return UDoorInteractionResult.InvalidContext;
        if (warheadHold || IsLocked) return UDoorInteractionResult.Locked;
        if (IsTransitioning) return UDoorInteractionResult.Transitioning;
        if (OverrideAnimatorId != 0 && (!overrideReady || overrideAnimator == null)) return UDoorInteractionResult.Failed;
        bool open = action == UDoorAction.Toggle ? !IsOpen : action == UDoorAction.Open;
        if (open == IsOpen)
            return open ? UDoorInteractionResult.AlreadyOpen : UDoorInteractionResult.AlreadyClosed;
        IsTransitioning = true;
        targetOpen = open;
        animation = Timing.RunCoroutine(Animate(open));
        return UDoorInteractionResult.Success;
    }

    /// <summary>ロック状態や開閉中にかかわらず扉を強制的に開きます。</summary>
    public void ForceOpen(bool instant = false)
    {
        targetOpen = true;
        OpenDoor(instant);
    }

    private void OpenDoor(bool instant)
    {
        if (Marker == null)
            return;

        if (animation.IsRunning)
        {
            Timing.KillCoroutines(animation);
            animation = default;
        }

        if (IsOpen && !IsTransitioning && currentProgress >= 0.9999f)
            return;

        if (OverrideAnimatorId != 0 && (!overrideReady || overrideAnimator == null))
        {
            IsTransitioning = false;
            IsOpen = true;
            return;
        }

        if (instant || AnimationDuration <= 0f)
        {
            IsTransitioning = false;
            IsOpen = true;
            SetAnimationProgress(true, 1f);
            return;
        }

        IsTransitioning = true;
        animation = Timing.RunCoroutine(AnimateForceOpen(Mathf.Clamp01(currentProgress)));
    }

    private IEnumerator<float> AnimateForceOpen(float startProgress)
    {
        float duration = Mathf.Max(0f, AnimationDuration) * (OverrideAnimatorId == 0 ? (1f - startProgress) : 1f);
        float start = Time.time;
        while (Marker != null && duration > 0f && Time.time - start < duration)
        {
            float t = Mathf.Clamp01((Time.time - start) / duration);
            if (OverrideAnimatorId == 0)
            {
                float eased = Mathf.SmoothStep(0f, 1f, t);
                SetProgress(Mathf.Lerp(startProgress, 1f, eased));
            }
            else
            {
                SetAnimationProgress(true, t);
            }

            yield return Timing.WaitForOneFrame;
        }

        if (Marker != null)
        {
            IsOpen = true;
            SetAnimationProgress(true, 1f);
        }

        IsTransitioning = false;
        animation = default;
    }

    /// <summary>ロック状態や開閉中にかかわらず扉を強制的に閉じます。</summary>
    public void ForceClose()
    {
        targetOpen = false;
        if (warheadHold || Marker == null)
            return;

        if (animation.IsRunning)
        {
            Timing.KillCoroutines(animation);
            animation = default;
        }

        if (!IsOpen && !IsTransitioning && currentProgress <= 0.0001f)
            return;

        if (OverrideAnimatorId != 0 && (!overrideReady || overrideAnimator == null))
        {
            IsTransitioning = false;
            IsOpen = false;
            return;
        }

        IsTransitioning = true;
        animation = Timing.RunCoroutine(AnimateForceClose(Mathf.Clamp01(currentProgress)));
    }

    private IEnumerator<float> AnimateForceClose(float startProgress)
    {
        float duration = Mathf.Max(0f, AnimationDuration) * (OverrideAnimatorId == 0 ? startProgress : 1f);
        float start = Time.time;
        while (Marker != null && duration > 0f && Time.time - start < duration)
        {
            float t = Mathf.Clamp01((Time.time - start) / duration);
            if (OverrideAnimatorId == 0)
            {
                float eased = Mathf.SmoothStep(0f, 1f, t);
                SetProgress(Mathf.Lerp(startProgress, 0f, eased));
            }
            else
            {
                SetAnimationProgress(false, t);
            }

            yield return Timing.WaitForOneFrame;
        }

        if (Marker != null)
        {
            IsOpen = false;
            SetAnimationProgress(false, 1f);
        }

        IsTransitioning = false;
        animation = default;
    }

    private IEnumerator<float> Animate(bool open)
    {
        float duration = Mathf.Max(0f, AnimationDuration);
        float start = Time.time;
        while (Marker != null && duration > 0f && Time.time - start < duration)
        {
            SetAnimationProgress(open, (Time.time - start) / duration);
            yield return Timing.WaitForOneFrame;
        }
        if (Marker != null)
        {
            IsOpen = open;
            SetAnimationProgress(open, 1f);
        }
        IsTransitioning = false;
        animation = default;
    }

    private void SetProgress(float progress)
    {
        if (Marker == null) return;
        currentProgress = Mathf.Clamp01(progress);
        // SlideOffset is in the door's own axes, including authored scale/rotation.
        Marker.transform.localPosition = closedPosition +
            Marker.transform.localRotation * Vector3.Scale(Marker.transform.localScale, SlideOffset) * currentProgress;
        SyncAnimationObjects();
    }

    private void SetAnimationProgress(bool open, float progress)
    {
        if (OverrideAnimatorId == 0)
        {
            float eased = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress));
            SetProgress(open ? eased : 1f - eased);
            return;
        }
        if (overrideAnimator == null || !overrideReady) return;
        currentProgress = open ? Mathf.Clamp01(progress) : 1f - Mathf.Clamp01(progress);
        string state = open ? OpenAnimationState : CloseAnimationState;
        // Keep looping states just below the next cycle at the final pose.
        overrideAnimator.Play(Animator.StringToHash(state), AnimationLayer, Mathf.Min(Mathf.Clamp01(progress), 0.999999f));
        overrideAnimator.Update(0f);
        SyncAnimationObjects();
    }

    private void SyncAnimationObjects()
    {
        foreach (AdminToyBase toy in movingToys)
        {
            if (toy == null) continue;
            toy.UpdatePositionServer();
        }
        SyncManagedObjects();
    }

    private void StopAnimation(bool restore)
    {
        warheadHold = false;
        if (animation.IsRunning) Timing.KillCoroutines(animation);
        animation = default;
        IsTransitioning = false;
        if (restore)
        {
            SetAnimationProgress(false, 1f);
            if (overrideAnimator != null)
            {
                overrideAnimator.cullingMode = overrideAnimatorCulling;
                overrideAnimator.enabled = overrideAnimatorWasEnabled;
            }
        }
        overrideAnimator = null;
        overrideReady = false;
        movingToys = [];
        ReleaseInteraction();
    }

    protected override void OnDestroy() => StopAnimation(restore: true);
    protected override void OnRoundRestarting() => StopAnimation(restore: false);
}
