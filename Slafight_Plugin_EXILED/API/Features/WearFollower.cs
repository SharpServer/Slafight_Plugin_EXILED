using System;
using AdminToys;
using Exiled.API.Features;
using Mirror;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Thirdperson;
using PlayerRoles.FirstPersonControl.Thirdperson.Subcontrollers;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>
/// Schematic や AdminToy をプレイヤーや対象 Transform へ追従させる MonoBehaviour。
/// 可能な場合は AdminToyBase のネイティブネットワーク親子付け（<see cref="AdminToyBase.OnTransformParentChanged"/>）を併用して
/// 歩行・走行・旋回時のクライアント補間遅れを解消しつつ、プレイヤー装着時は実ボーンのアニメーション（待機・歩き・走り・しゃがみ・視線）
/// またはキネマティック補正へ自動追従します。
/// </summary>
public class WearFollower : MonoBehaviour
{
    private const float IdleAnimatedSyncInterval = 1f / 30f;
    private const float PositionEpsilonSqr = 0.0012f * 0.0012f;
    private const float RotationEpsilonDegrees = 0.35f;
    private const float StrideRadiansPerMeter = 1.95f;
    private const byte TargetMovementSmoothing = 105;

    // 実ボーン追従時は横揺れ（X軸）は増幅せず、上下・前後のみ控えめに追従余白を持たせる。
    private const float LiveBoneVerticalBoost = 0.12f;
    private const float LiveBoneForwardBoost = 0.14f;
    private const float LiveBonePosBoostMax = 0.035f;
    private const float LiveBoneRotBoost = 1.04f;
    private const float YawLeadDeadzoneDegPerSec = 35f;
    private const float ParentedYawLeadSeconds = 0.032f;
    private const float ParentedMaxYawLeadDegrees = 10f;

    // 親子付けできない場合（ReplaceBody 等）のワールド空間先読み補正。
    private const float WorldVelocityLeadSeconds = 0.085f;
    private const float WorldMaxHorizLead = 0.45f;
    private const float WorldVerticalLeadSeconds = 0.03f;
    private const float WorldMaxVerticalLead = 0.15f;
    private const float WorldYawLeadSeconds = 0.075f;
    private const float WorldMaxYawLeadDegrees = 22f;

    private static readonly Quaternion FlipY180 = Quaternion.Euler(0f, 180f, 0f);

    private Transform _target;
    private Vector3 _offset;
    private Quaternion _rotationOffset = Quaternion.identity;

    private Player _owner;
    private WearAnchor _requestedAnchor = WearAnchor.None;
    private WearAnchor _resolvedAnchor = WearAnchor.None;
    private bool _followAnimationRotation = true;
    private bool _offsetIsBoneLocal;
    private bool _allowNetworkParenting = true;
    private bool _isNetworkParented;

    private AdminToyBase _rootToy;
    private CharacterModel _cachedModel;
    private AnimatedCharacterModel _cachedAnimatedModel;
    private CullingSubcontroller _cachedCulling;
    private Transform _cachedBone;
    private bool _boneForwardFlip;

    private float _crouchWeight;
    private float _sprintWeight;
    private float _stridePhase;
    private float _landingDip;
    private bool _wasGrounded = true;
    private float _nextAnimatedSyncTime;

    private Vector3 _prevTargetPos;
    private float _prevTargetYaw;
    private bool _hasMotionPrev;
    private Vector3 _currentVelocity;
    private float _currentHorizSpeed;
    private float _smoothedYawRate;
    private int _lastMotionFrame = -1;
    private int _lastAnimatorAppliedFrame = -1;

    private Vector3 _lastPosition;
    private Quaternion _lastRotation;
    private bool _hasLastTransform;

    public void Initialize(Transform target, Vector3 offset = default, Quaternion? rotationOffset = null)
    {
        DetachParent();
        _owner = null;
        _target = target;
        _offset = offset;
        _rotationOffset = rotationOffset ?? Quaternion.identity;
        _requestedAnchor = WearAnchor.None;
        _resolvedAnchor = WearAnchor.None;
        _followAnimationRotation = false;
        _offsetIsBoneLocal = false;
        _allowNetworkParenting = true;
        _rootToy = GetComponent<AdminToyBase>();
        ClearBoneCache();
        ResetTrackingState();
        ConfigureNetworkParenting();
        ApplyPose(forceSync: true);
    }

    public void InitializeForPlayer(
        Player owner,
        Transform target,
        Vector3 offset,
        Quaternion? rotationOffset,
        WearAnchor anchor,
        bool followAnimationRotation,
        bool offsetIsBoneLocal,
        bool allowNetworkParenting = true)
    {
        DetachParent();
        _owner = owner;
        _target = target != null ? target : owner?.Transform;
        _offset = offset;
        _rotationOffset = rotationOffset ?? Quaternion.identity;
        _requestedAnchor = anchor;
        _followAnimationRotation = followAnimationRotation;
        _offsetIsBoneLocal = offsetIsBoneLocal;
        _allowNetworkParenting = allowNetworkParenting;
        _resolvedAnchor = ResolveEffectiveAnchor(owner, _target, offset, anchor);
        _rootToy = GetComponent<AdminToyBase>();
        ClearBoneCache();
        ResetTrackingState();
        BoostSmoothingIfNeeded();
        ConfigureNetworkParenting();
        ApplyPose(forceSync: true);
    }

    /// <summary>
    /// ReplaceBody の切り替えなどに応じてネットワーク親子付けの許可状態を更新します。
    /// </summary>
    public void SetNetworkParentingAllowed(bool allowed)
    {
        if (_allowNetworkParenting == allowed)
            return;

        _allowNetworkParenting = allowed;
        _hasLastTransform = false;
        ConfigureNetworkParenting();
        ApplyPose(forceSync: true);
    }

    /// <summary>
    /// 追従のために設定した親 Transform から安全に切り離します。
    /// </summary>
    public void DetachParent()
    {
        if (_isNetworkParented && this != null && gameObject != null && transform.parent == _target)
            transform.SetParent(null, true);

        _isNetworkParented = false;
    }

    internal static WearAnchor ResolveEffectiveAnchor(Player owner, Transform target, Vector3 offset, WearAnchor anchor)
    {
        if (anchor != WearAnchor.Auto)
            return anchor;

        if (owner == null || target == null || target != owner.Transform)
            return WearAnchor.None;

        if (offset.y >= 0.42f)
            return WearAnchor.Head;

        if (offset.y >= 0.10f)
            return WearAnchor.Chest;

        if (offset.y >= -0.25f)
            return WearAnchor.Spine;

        return WearAnchor.None;
    }

    private void OnDestroy()
    {
        ClearBoneCache();
    }

    private void LateUpdate()
    {
        if (_target == null)
        {
            Destroy(this);
            return;
        }

        // このフレームで既に CullingSubcontroller.OnAnimatorUpdated 経由の最新ボーン同期が終わっていれば重複処理しない。
        if (_lastAnimatorAppliedFrame == Time.frameCount)
            return;

        ApplyPose(forceSync: false);
    }

    private void OnBoneAnimatorUpdated()
    {
        if (this == null || !isActiveAndEnabled || _target == null)
            return;

        // Animator.Update() + LookatSubcontroller.OnAnimatorIK() の直後に実ボーンを採取することで
        // 1フレーム遅れのない同期を行う。
        _lastAnimatorAppliedFrame = Time.frameCount;
        ApplyPose(forceSync: false);
    }

    private void ApplyPose(bool forceSync)
    {
        if (_target == null)
            return;

        bool animated = _owner != null && _resolvedAnchor != WearAnchor.None;
        UpdateMotionTracking();

        if (!animated)
        {
            if (_isNetworkParented)
            {
                if (!forceSync && _hasLastTransform && _lastPosition == _offset && _lastRotation == _rotationOffset)
                    return;

                CommitLocalTransform(_offset, _rotationOffset);
                return;
            }

            ComputeStaticWorldPose(out Vector3 staticPos, out Quaternion staticRot);
            if (!forceSync && _hasLastTransform && staticPos == _lastPosition && staticRot == _lastRotation)
                return;

            CommitWorldTransform(staticPos, staticRot);
            return;
        }

        // 移動中・旋回中は毎フレーム同期し、静止中のみ 30Hz へ間引いて通信量を抑える。
        bool activeMotion = _currentHorizSpeed > 0.2f || Mathf.Abs(_smoothedYawRate) > 15f;
        if (!forceSync && !activeMotion && _hasLastTransform && Time.time < _nextAnimatedSyncTime)
            return;

        if (!ComputeAnimatedWorldPose(out Vector3 worldPos, out Quaternion worldRot))
            ComputeStaticWorldPose(out worldPos, out worldRot);

        _nextAnimatedSyncTime = Time.time + IdleAnimatedSyncInterval;

        if (_isNetworkParented)
        {
            Vector3 localPos = _target.InverseTransformPoint(worldPos);
            Quaternion localRot = Quaternion.Inverse(_target.rotation) * worldRot;

            if (!forceSync && _hasLastTransform &&
                (localPos - _lastPosition).sqrMagnitude < PositionEpsilonSqr &&
                Quaternion.Angle(localRot, _lastRotation) < RotationEpsilonDegrees)
                return;

            CommitLocalTransform(localPos, localRot);
        }
        else
        {
            if (!forceSync && _hasLastTransform &&
                (worldPos - _lastPosition).sqrMagnitude < PositionEpsilonSqr &&
                Quaternion.Angle(worldRot, _lastRotation) < RotationEpsilonDegrees)
                return;

            CommitWorldTransform(worldPos, worldRot);
        }
    }

    private void CommitLocalTransform(Vector3 localPos, Quaternion localRot)
    {
        _hasLastTransform = true;
        _lastPosition = localPos;
        _lastRotation = localRot;

        transform.SetLocalPositionAndRotation(localPos, localRot);
        if (_rootToy != null && !_rootToy.IsStatic && NetworkServer.active)
            _rootToy.UpdatePositionServer();
    }

    private void CommitWorldTransform(Vector3 worldPos, Quaternion worldRot)
    {
        _hasLastTransform = true;
        _lastPosition = worldPos;
        _lastRotation = worldRot;

        transform.SetPositionAndRotation(worldPos, worldRot);
        if (_rootToy != null && !_rootToy.IsStatic && NetworkServer.active)
            _rootToy.UpdatePositionServer();
    }

    private void ConfigureNetworkParenting()
    {
        bool canParent = _allowNetworkParenting &&
                         _target != null &&
                         _rootToy != null &&
                         _target.TryGetComponent(out NetworkIdentity targetNetId) &&
                         targetNetId.netId != 0;

        if (canParent)
        {
            if (transform.parent != _target)
                transform.SetParent(_target, worldPositionStays: false);

            _isNetworkParented = true;
        }
        else
        {
            DetachParent();
        }
    }

    private void BoostSmoothingIfNeeded()
    {
        if (_rootToy != null && _rootToy.NetworkMovementSmoothing > 0 && _rootToy.NetworkMovementSmoothing < TargetMovementSmoothing)
            _rootToy.NetworkMovementSmoothing = TargetMovementSmoothing;
    }

    private void ResetTrackingState()
    {
        _hasLastTransform = false;
        _hasMotionPrev = false;
        _currentVelocity = Vector3.zero;
        _currentHorizSpeed = 0f;
        _smoothedYawRate = 0f;
        _lastMotionFrame = -1;
        _lastAnimatorAppliedFrame = -1;
        _nextAnimatedSyncTime = 0f;
    }

    private void UpdateMotionTracking()
    {
        int frame = Time.frameCount;
        if (_lastMotionFrame == frame || _target == null)
            return;

        _lastMotionFrame = frame;
        float dt = Mathf.Clamp(Time.deltaTime, 0.004f, 0.1f);
        Vector3 curPos = _target.position;
        float curYaw = _target.eulerAngles.y;

        if (!_hasMotionPrev)
        {
            _prevTargetPos = curPos;
            _prevTargetYaw = curYaw;
            _hasMotionPrev = true;
            _currentVelocity = Vector3.zero;
            _currentHorizSpeed = 0f;
            _smoothedYawRate = 0f;
            return;
        }

        Vector3 deltaPos = curPos - _prevTargetPos;
        Vector3 fallbackVel = deltaPos.sqrMagnitude > 25f ? Vector3.zero : deltaPos / dt;
        Vector3 vel = fallbackVel;

        if (_owner != null && _owner.IsSafePlayer() &&
            _owner.ReferenceHub.roleManager.CurrentRole is IFpcRole fpcRole &&
            fpcRole.FpcModule?.Motor is { } motor)
        {
            vel = motor.Velocity;
            // Motor.Velocity が 0 でも実座標が動いているケース（エレベーター等）は差分速度を補完する。
            if (vel.sqrMagnitude < 0.01f && fallbackVel.sqrMagnitude > 0.04f)
                vel = fallbackVel;
        }

        _currentVelocity = vel;
        _currentHorizSpeed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);

        float rawYawRate = Mathf.Clamp(Mathf.DeltaAngle(_prevTargetYaw, curYaw) / dt, -720f, 720f);
        float yawLerp = Mathf.Clamp01(dt * 18f);
        _smoothedYawRate = Mathf.Lerp(_smoothedYawRate, rawYawRate, yawLerp);

        _prevTargetPos = curPos;
        _prevTargetYaw = curYaw;
    }

    private void ComputeStaticWorldPose(out Vector3 position, out Quaternion rotation)
    {
        position = _target.position + _target.TransformDirection(_offset);
        rotation = _target.rotation * _rotationOffset;
    }

    private bool ComputeAnimatedWorldPose(out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = default;

        if (!_owner.IsSafePlayer() || !_owner.IsAlive)
            return false;

        if (_owner.ReferenceHub.roleManager.CurrentRole is not IFpcRole fpcRole ||
            fpcRole.FpcModule is not { } fpcModule)
            return false;

        EnsureBoneCache(fpcModule);

        // 1) サーバー側の実 Animator ボーンが生きていれば、待機・歩き・走り・しゃがみ・首振り・アイテム構えへ追従する。
        if (IsLiveBoneActive())
        {
            ComputeLiveBoneWorldPose(out position, out rotation);
            return true;
        }

        // 2) Animator がカリング中・非 Humanoid 役職の場合は、FpcModule の状態からキネマティック補正する。
        ComputeKinematicFallbackWorldPose(fpcModule, out position, out rotation);
        return true;
    }

    private void ComputeLiveBoneWorldPose(out Vector3 position, out Quaternion rotation)
    {
        Vector3 restBoneLocal = GetRestBoneLocalOffset(_owner.Role.Type, _resolvedAnchor);
        Vector3 offsetFromBone = _offsetIsBoneLocal ? _offset : _offset - restBoneLocal;

        // 実ボーンの静止姿勢からの変位は上下・前後のみ軽く増幅し、横揺れ（X）は増幅しない。
        Vector3 boneLocal = _target.InverseTransformPoint(_cachedBone.position);
        Vector3 boneDeltaLocal = boneLocal - restBoneLocal;
        Vector3 extraDelta = new(
            0f,
            boneDeltaLocal.y * LiveBoneVerticalBoost,
            boneDeltaLocal.z * LiveBoneForwardBoost);
        Vector3 boostedBoneLocal = boneLocal + Vector3.ClampMagnitude(extraDelta, LiveBonePosBoostMax);
        Vector3 bonePosWorld = _target.TransformPoint(boostedBoneLocal);

        Quaternion boneRotWorld = _boneForwardFlip ? _cachedBone.rotation * FlipY180 : _cachedBone.rotation;
        Quaternion orientation;
        if (_followAnimationRotation)
        {
            Quaternion boneLocalRot = Quaternion.Inverse(_target.rotation) * boneRotWorld;
            boneLocalRot = BoostLocalRotation(boneLocalRot, LiveBoneRotBoost, 75f);
            orientation = _target.rotation * boneLocalRot;
        }
        else
        {
            orientation = _target.rotation;
        }

        // 旋回時は気持ち早回りさせ、歩行・走行時はごくわずかな前方クリアランスを確保する。
        Quaternion yawLead = ComputeYawLeadRotation();
        orientation = yawLead * orientation;

        Vector3 clearance = ComputeForwardClearance(orientation);
        Vector3 worldLead = ComputeWorldVelocityLead();

        position = bonePosWorld + orientation * offsetFromBone + clearance + worldLead;
        rotation = orientation * _rotationOffset;
    }

    private void ComputeKinematicFallbackWorldPose(FirstPersonMovementModule fpcModule, out Vector3 position, out Quaternion rotation)
    {
        float dt = Mathf.Clamp(Time.deltaTime, 0.005f, 0.1f);
        PlayerMovementState state = fpcModule.CurrentMovementState;
        float horizSpeed = _currentHorizSpeed;
        bool grounded = fpcModule.IsGrounded;

        if (!_wasGrounded && grounded)
            _landingDip = -0.055f;
        _wasGrounded = grounded;
        _landingDip = Mathf.MoveTowards(_landingDip, 0f, 0.26f * dt);

        float targetCrouch = state == PlayerMovementState.Crouching ? 1f : 0f;
        float targetSprint = state == PlayerMovementState.Sprinting && horizSpeed > 1.5f ? 1f : 0f;
        _crouchWeight = Mathf.MoveTowards(_crouchWeight, targetCrouch, 9f * dt);
        _sprintWeight = Mathf.MoveTowards(_sprintWeight, targetSprint, 7f * dt);

        if (grounded && horizSpeed > 0.2f)
            _stridePhase += horizSpeed * StrideRadiansPerMeter * dt;

        AnchorMotionProfile profile = GetAnchorProfile(_resolvedAnchor);
        float moveWeight = grounded ? Mathf.Clamp01(horizSpeed / 3.6f) : 0f;
        float idleWeight = 1f - moveWeight;

        // 待機時の呼吸・重心揺れ（横揺れは控えめ）
        float t = Time.time;
        float idleBobY = Mathf.Sin(t * 2.15f) * 0.010f * profile.BobWeight * idleWeight;
        float idleSwayX = Mathf.Cos(t * 1.05f) * 0.0045f * profile.SwayWeight * idleWeight;
        float idlePitch = Mathf.Sin(t * 2.15f - 0.5f) * 1.2f * profile.RotWeight * idleWeight;
        float idleRoll = Mathf.Cos(t * 1.05f) * 0.6f * profile.RotWeight * idleWeight;

        // 歩行・走行時の上下バウンス＆控えめな左右揺れ＆前傾
        float bobAmp = Mathf.Lerp(0.026f, 0.050f, _sprintWeight) * profile.BobWeight * moveWeight;
        float swayAmp = Mathf.Lerp(0.006f, 0.012f, _sprintWeight) * profile.SwayWeight * moveWeight;
        float strideBobY = -Mathf.Abs(Mathf.Sin(_stridePhase)) * bobAmp;
        float strideSwayX = Mathf.Sin(_stridePhase) * swayAmp;
        float strideRoll = -Mathf.Sin(_stridePhase) * Mathf.Lerp(0.5f, 1.2f, _sprintWeight) * profile.RotWeight * moveWeight;
        float sprintLeanZ = 0.052f * profile.LeanWeight * _sprintWeight;
        float sprintPitch = 7.5f * profile.RotWeight * _sprintWeight;

        // しゃがみ沈み込み＆前傾
        float crouchY = -profile.CrouchDrop * _crouchWeight;
        float crouchZ = profile.CrouchForward * _crouchWeight;
        float crouchPitch = profile.CrouchPitch * _crouchWeight;

        // 視線ピッチ（頭部・首アンカー向け）
        float lookPitch = 0f;
        if (profile.LookPitchScale > 0f && _owner.CameraTransform != null)
        {
            float rawPitch = NormalizePitch(_owner.CameraTransform.eulerAngles.x);
            lookPitch = Mathf.Clamp(rawPitch * profile.LookPitchScale, -profile.MaxLookPitch, profile.MaxLookPitch);
        }

        Vector3 animTranslation = new(
            idleSwayX + strideSwayX,
            idleBobY + strideBobY + crouchY + _landingDip * profile.BobWeight,
            crouchZ + sprintLeanZ);

        Quaternion animRotation = Quaternion.Euler(
            lookPitch + crouchPitch + sprintPitch + idlePitch,
            0f,
            idleRoll + strideRoll);

        Vector3 restPivot = GetRestBoneLocalOffset(_owner.Role.Type, _resolvedAnchor);
        Vector3 offsetFromPivot = _offsetIsBoneLocal ? _offset : _offset - restPivot;
        Quaternion rootRot = ComputeYawLeadRotation() * _target.rotation;
        Quaternion finalBoneRot = rootRot * animRotation;

        Vector3 pivotWorld = _target.position + rootRot * (restPivot + animTranslation);
        Quaternion orientation = _followAnimationRotation ? finalBoneRot : rootRot;

        Vector3 clearance = ComputeForwardClearance(orientation);
        Vector3 worldLead = ComputeWorldVelocityLead();

        position = pivotWorld + orientation * offsetFromPivot + clearance + worldLead;
        rotation = orientation * _rotationOffset;
    }

    private Quaternion ComputeYawLeadRotation()
    {
        float absRate = Mathf.Abs(_smoothedYawRate);
        if (absRate <= YawLeadDeadzoneDegPerSec)
            return Quaternion.identity;

        float effectiveRate = Mathf.Sign(_smoothedYawRate) * (absRate - YawLeadDeadzoneDegPerSec);
        float leadSeconds = _isNetworkParented ? ParentedYawLeadSeconds : WorldYawLeadSeconds;
        float maxDeg = _isNetworkParented ? ParentedMaxYawLeadDegrees : WorldMaxYawLeadDegrees;
        float yawLeadDeg = Mathf.Clamp(effectiveRate * leadSeconds, -maxDeg, maxDeg);
        if (Mathf.Abs(yawLeadDeg) < 0.05f)
            return Quaternion.identity;

        return Quaternion.AngleAxis(yawLeadDeg, Vector3.up);
    }

    private Vector3 ComputeForwardClearance(Quaternion orientation)
    {
        float maxClearance = _resolvedAnchor switch
        {
            WearAnchor.Head => 0.024f,
            WearAnchor.Neck => 0.016f,
            WearAnchor.Chest => 0.012f,
            _ => 0f,
        };

        if (maxClearance <= 0f || _currentHorizSpeed <= 0.25f)
            return Vector3.zero;

        float speedFactor = Mathf.Clamp01((_currentHorizSpeed - 0.25f) / 4.8f);
        return orientation * Vector3.forward * (maxClearance * speedFactor);
    }

    private Vector3 ComputeWorldVelocityLead()
    {
        if (_isNetworkParented)
            return Vector3.zero;

        Vector3 horiz = new(_currentVelocity.x, 0f, _currentVelocity.z);
        Vector3 horizLead = Vector3.ClampMagnitude(horiz * WorldVelocityLeadSeconds, WorldMaxHorizLead);
        float vertLead = Mathf.Clamp(_currentVelocity.y * WorldVerticalLeadSeconds, -WorldMaxVerticalLead, WorldMaxVerticalLead);
        return new Vector3(horizLead.x, vertLead, horizLead.z);
    }

    private static Quaternion BoostLocalRotation(Quaternion localRot, float scale, float maxAngleDeg)
    {
        localRot.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f)
            angle -= 360f;

        if (Mathf.Abs(angle) < 0.01f || axis.sqrMagnitude < 0.001f)
            return localRot;

        return Quaternion.AngleAxis(Mathf.Clamp(angle * scale, -maxAngleDeg, maxAngleDeg), axis.normalized);
    }

    private void EnsureBoneCache(FirstPersonMovementModule fpcModule)
    {
        CharacterModel model = fpcModule.CharacterModelInstance;
        if (model == null)
        {
            ClearBoneCache();
            return;
        }

        if (ReferenceEquals(model, _cachedModel) && _cachedBone != null)
            return;

        ClearBoneCache();
        _cachedModel = model;

        if (model is not AnimatedCharacterModel animatedModel)
            return;

        _cachedAnimatedModel = animatedModel;
#if SCPSL_15
        if (animatedModel.AllSubcontrollers != null)
        {
            foreach (IModelSubcontroller sub in animatedModel.AllSubcontrollers)
            {
                if (sub is CullingSubcontroller culling)
                {
                    _cachedCulling = culling;
                    break;
                }
            }
        }
#else
        if (animatedModel._subcontrollers != null)
        {
            foreach (IAnimatedModelSubcontroller sub in animatedModel._subcontrollers)
            {
                if (sub is CullingSubcontroller culling)
                {
                    _cachedCulling = culling;
                    _cachedCulling.OnAnimatorUpdated += OnBoneAnimatorUpdated;
                    break;
                }
            }
        }
#endif

        _cachedBone = ResolveBoneTransform(animatedModel, _resolvedAnchor);
        if (_cachedBone != null && _resolvedAnchor is not (WearAnchor.LeftHand or WearAnchor.RightHand))
        {
            Transform modelRoot = animatedModel.CachedTransform != null ? animatedModel.CachedTransform : _target;
            Vector3 boneFwd = _cachedBone.forward;
            boneFwd.y = 0f;
            Vector3 rootFwd = modelRoot.forward;
            rootFwd.y = 0f;
            _boneForwardFlip = boneFwd.sqrMagnitude > 0.01f && rootFwd.sqrMagnitude > 0.01f &&
                               Vector3.Dot(boneFwd.normalized, rootFwd.normalized) < -0.5f;
        }
    }

    private bool IsLiveBoneActive()
    {
        if (_cachedBone == null || _cachedAnimatedModel == null)
            return false;

        Animator animator = _cachedAnimatedModel.Animator;
        if (animator == null || !animator.gameObject.activeInHierarchy)
            return false;

        if (_cachedCulling != null)
        {
            // SCP:SL の CullingSubcontroller は Animator.enabled = false にして
            // LateUpdate から手動で Animator.Update(dt) を回すため、AnimCulled と最終更新経過時間で判定する。
            if (_cachedCulling.AnimCulled)
                return false;

            if (!animator.enabled && _cachedCulling.LastUpdateElapsed > 0.35f)
                return false;

            return true;
        }

        return animator.enabled && animator.isActiveAndEnabled;
    }

    private void ClearBoneCache()
    {
#if !SCPSL_15
        if (_cachedCulling != null)
            _cachedCulling.OnAnimatorUpdated -= OnBoneAnimatorUpdated;
#endif
        _cachedModel = null;
        _cachedAnimatedModel = null;
        _cachedCulling = null;
        _cachedBone = null;
        _boneForwardFlip = false;
    }

    private static Transform ResolveBoneTransform(AnimatedCharacterModel model, WearAnchor anchor)
    {
        Animator animator = model.Animator;
        if (animator != null && animator.isHuman)
        {
            Transform bone = anchor switch
            {
                WearAnchor.Head => animator.GetBoneTransform(HumanBodyBones.Head),
                WearAnchor.Neck => animator.GetBoneTransform(HumanBodyBones.Neck)
                                   ?? animator.GetBoneTransform(HumanBodyBones.Head),
                WearAnchor.Chest => animator.GetBoneTransform(HumanBodyBones.UpperChest)
                                    ?? animator.GetBoneTransform(HumanBodyBones.Chest)
                                    ?? animator.GetBoneTransform(HumanBodyBones.Spine),
                WearAnchor.Spine => animator.GetBoneTransform(HumanBodyBones.Spine)
                                    ?? animator.GetBoneTransform(HumanBodyBones.Chest),
                WearAnchor.Hips => animator.GetBoneTransform(HumanBodyBones.Hips),
                WearAnchor.LeftHand => animator.GetBoneTransform(HumanBodyBones.LeftHand),
                WearAnchor.RightHand => animator.GetBoneTransform(HumanBodyBones.RightHand),
                _ => null,
            };

            if (bone != null)
                return bone;
        }

        // Humanoid で取得できなかった場合、頭部のみ Headshot Hitbox の親ボーンをフォールバック検索する。
        if (anchor == WearAnchor.Head && model.Hitboxes != null)
        {
            foreach (HitboxIdentity hitbox in model.Hitboxes)
            {
                if (hitbox != null && hitbox.HitboxType == HitboxType.Headshot)
                    return hitbox.transform;
            }
        }

        return null;
    }

    /// <summary>
    /// SL_14_1 の実 Avatar データから抽出した立ち姿勢ボーン位置（FPC カプセル中心 y=0.98m 基準）。
    /// 既存のプレイヤー中心基準 Offset からボーン基準オフセットへ無縫変換するために使用します。
    /// </summary>
    internal static Vector3 GetRestBoneLocalOffset(RoleTypeId role, WearAnchor anchor)
    {
        bool isTallRig = role is
            RoleTypeId.NtfPrivate or
            RoleTypeId.NtfSergeant or
            RoleTypeId.NtfSpecialist or
            RoleTypeId.NtfCaptain or
            RoleTypeId.ChaosConscript or
            RoleTypeId.ChaosRifleman or
            RoleTypeId.ChaosRepressor or
            RoleTypeId.ChaosMarauder;

        return anchor switch
        {
            WearAnchor.Head => isTallRig ? new Vector3(0f, 0.639f, -0.007f) : new Vector3(0f, 0.541f, -0.015f),
            WearAnchor.Neck => isTallRig ? new Vector3(0f, 0.532f, -0.035f) : new Vector3(0f, 0.477f, -0.027f),
            WearAnchor.Chest => isTallRig ? new Vector3(0f, 0.380f, -0.042f) : new Vector3(0f, 0.251f, -0.012f),
            WearAnchor.Spine => isTallRig ? new Vector3(0f, 0.133f, -0.012f) : new Vector3(0f, 0.069f, -0.004f),
            WearAnchor.Hips => isTallRig ? new Vector3(0f, 0.035f, 0f) : new Vector3(0f, -0.132f, 0f),
            WearAnchor.LeftHand => new Vector3(-0.32f, 0.05f, 0.12f),
            WearAnchor.RightHand => new Vector3(0.32f, 0.05f, 0.12f),
            _ => Vector3.zero,
        };
    }

    private static float NormalizePitch(float eulerX) => eulerX > 180f ? eulerX - 360f : eulerX;

    private readonly struct AnchorMotionProfile(
        float bobWeight,
        float swayWeight,
        float rotWeight,
        float leanWeight,
        float crouchDrop,
        float crouchForward,
        float crouchPitch,
        float lookPitchScale,
        float maxLookPitch)
    {
        public readonly float BobWeight = bobWeight;
        public readonly float SwayWeight = swayWeight;
        public readonly float RotWeight = rotWeight;
        public readonly float LeanWeight = leanWeight;
        public readonly float CrouchDrop = crouchDrop;
        public readonly float CrouchForward = crouchForward;
        public readonly float CrouchPitch = crouchPitch;
        public readonly float LookPitchScale = lookPitchScale;
        public readonly float MaxLookPitch = maxLookPitch;
    }

    private static AnchorMotionProfile GetAnchorProfile(WearAnchor anchor) => anchor switch
    {
        WearAnchor.Head => new(1.0f, 1.0f, 1.0f, 1.0f, 0.38f, 0.09f, 8f, 0.95f, 60f),
        WearAnchor.Neck => new(0.95f, 0.9f, 0.85f, 0.9f, 0.34f, 0.07f, 6.5f, 0.50f, 32f),
        WearAnchor.Chest => new(0.85f, 0.8f, 0.7f, 0.75f, 0.27f, 0.055f, 5.5f, 0.20f, 16f),
        WearAnchor.Spine => new(0.7f, 0.65f, 0.5f, 0.5f, 0.18f, 0.035f, 4f, 0.10f, 9f),
        WearAnchor.Hips => new(0.55f, 0.5f, 0.35f, 0.25f, 0.14f, 0.015f, 2f, 0f, 0f),
        WearAnchor.LeftHand or WearAnchor.RightHand => new(0.95f, 1.15f, 0.85f, 0.65f, 0.26f, 0.055f, 4.5f, 0.28f, 22f),
        _ => new(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f),
    };
}
