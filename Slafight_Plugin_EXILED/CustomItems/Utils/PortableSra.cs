using System;
using System.Collections.Generic;
using System.Linq;
using AdminToys;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using MEC;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.PlayableScps.HumeShield;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>携帯型SRAの影響を受け、能力を抑制される現実改変者が実装します。</summary>
/// <remarks>呪われたセルゲイ・マカロフ役職を移植するときに実装してください。</remarks>
public interface IRealityAnchorSusceptible
{
}

/// <summary>設置した地点の現実を安定させ、SCPのヒュームシールドを削る装置です。</summary>
public sealed class PortableSra : CustomUsableItem
{
    internal const string DeploySchematicName = "Deploy_PortableSra";
    internal const string PickupModelSchematicName = "Item_PortableSra";

    private const float PreviewOpacity = 0.35f;
    private const float PreviewUpdateInterval = 0.05f;
    private const float PlacementDistance = 1.6f;
    private const float MinPlacementDistance = 0.9f;
    private const float PlacementStep = 0.1f;

    // Deploy_PortableSra の BaseCollision に合わせた占有範囲。床の小さな段差に触れないよう下端だけ浮かせる。
    private static readonly Vector3 BodyCenter = new(0f, 0.55f, -0.126f);
    private static readonly Vector3 BodyHalfExtents = new(0.51f, 0.43f, 0.45f);
    private static readonly Vector3 PlayerHalfExtents = new(0.4f, 0.96f, 0.4f);

    private SchematicObject? preview;
    private CoroutineHandle previewCoroutine;
    private Vector3 placementPosition;
    private Quaternion placementRotation = Quaternion.identity;
    private bool placementValid;

    public override string Name => "携帯型SRA";
    protected override string PickupSchematicName => PickupModelSchematicName;
    // 本体の Medkit ピックアップ (26.6×9.2×19.5 cm) は SRA 筐体 (46.6×26.6×31.5 cm) に完全に収まるため、
    // Coin 差し替えを使わず通常の Medkit ピックアップ当たり判定をそのまま使う。
    protected override bool UseSchematicPickupProxy => false;
    protected override Vector3 PickupSchematicOffset => new(0f, -0.052f, 0f);
    protected override bool ForcePickupUprightOnLanding => true;
    public override string Description =>
        "設置地点から半径 8 m の SCP のヒュームシールドを急速に減衰させる携帯型スクラントン現実錨です。\n" +
        "1 回目の使用で設置位置をプレビューし、もう一度使用すると設置します（30 秒間稼働）。";
    public override ItemType BaseType => ItemType.Medkit;
    public override Rarity Rarity => Rarity.Rare;

    protected override bool SuppressVanillaEffects => true;
    protected override int MaximumUses => 1;

    public static bool IsSuppressed(Player player) => PortableSraManager.IsSuppressed(player);

    protected override void OnUseStarting(PlayerUsingItemEventArgs ev)
    {
        // Medkit の誤使用を防ぎ、1回目で設置位置プレビュー・2回目で確定設置にする。
        ev.IsAllowed = false;

        Player owner = Owner;
        if (!owner.IsSafePlayer() || !owner.IsAlive)
            return;

        if (preview == null)
        {
            BeginPlacementPreview(owner);
            return;
        }

        ConfirmPlacement(owner);
    }

    protected override void OnDeselected(PlayerChangedItemEventArgs ev) => ClearPreview();
    protected override void OnDropStarting(PlayerDroppingItemEventArgs ev) => ClearPreview();
    protected override void OnTrackingStopped() => ClearPreview();

    private void BeginPlacementPreview(Player owner)
    {
        placementValid = TryResolvePlacement(owner, out placementPosition, out placementRotation, out string? reason);
        if (!placementValid)
        {
            owner.ShowHint($"<color=orange>{reason ?? "ここには設置できません。"}</color>", 2.5f);
            return;
        }

        preview = ObjectSpawner.SpawnSchematicPreview(
            DeploySchematicName,
            placementPosition,
            placementRotation,
            Vector3.one,
            PreviewOpacity);

        // Schematic が未配置のサーバーではプレビューを出せないので、そのまま設置する。
        if (preview == null)
        {
            ConfirmPlacement(owner);
            return;
        }

        preview.SetCollidable(false);
        foreach (Collider col in preview.GetComponentsInChildren<Collider>(true))
            col.enabled = false;

        var visibility = new NetworkShowState
        {
            OwnerId = owner.Id,
            ShowToOwner = true,
            SpectatorVisibility = SpectatorVisibility.Hide,
        };
        preview.NetworkIdentities.InitShowState(visibility);
        previewCoroutine = RoundScope.Current.Track(Timing.RunCoroutine(UpdatePreviewLoop()));

        owner.ShowHint("<color=#70C3FF>携帯型SRAの設置位置を確認中...\nもう一度使用で設置確定（アイテム切替でキャンセル）</color>", 4f);
    }

    private void ConfirmPlacement(Player owner)
    {
        placementValid = TryResolvePlacement(owner, out Vector3 finalPos, out Quaternion finalRot, out string? reason);
        if (!placementValid)
        {
            owner.ShowHint($"<color=orange>{reason ?? "ここには設置できません。"}</color>", 2.5f);
            return;
        }

        ClearPreview();
        PortableSraManager.DeployAt(finalPos, finalRot);
        owner.ShowHint("<color=#70E0FF>携帯型SRAを展開しました（30秒間稼働）。</color>", 3.5f);
        Destroy();
    }

    private IEnumerator<float> UpdatePreviewLoop()
    {
        while (preview != null)
        {
            Player owner = Owner;
            if (!owner.IsSafePlayer() || !owner.IsAlive || !Check(owner.CurrentItem))
            {
                ClearPreview();
                yield break;
            }

            if (TryResolvePlacement(owner, out Vector3 pos, out Quaternion rot, out _))
            {
                placementPosition = Vector3.Lerp(placementPosition, pos, 0.35f);
                placementRotation = Quaternion.Slerp(placementRotation, rot, 0.4f);
                placementValid = true;
                preview.Position = placementPosition;
                preview.Rotation = placementRotation;
            }
            else
            {
                placementValid = false;
            }

            yield return Timing.WaitForSeconds(PreviewUpdateInterval);
        }
    }

    private void ClearPreview()
    {
        if (previewCoroutine.IsRunning)
            Timing.KillCoroutines(previewCoroutine);
        previewCoroutine = default;

        if (preview != null)
        {
            preview.NetworkIdentities.RemoveShowState();
            preview.Destroy();
            preview = null;
        }

        placementValid = false;
    }

    private static bool TryResolvePlacement(Player owner, out Vector3 position, out Quaternion rotation, out string? reason)
    {
        position = owner.Position;
        float yaw = owner.CameraTransform.eulerAngles.y;
        rotation = Quaternion.Euler(0f, yaw, 0f);
        reason = null;

        Vector3 horizontalForward = owner.CameraTransform.forward;
        horizontalForward.y = 0f;
        if (horizontalForward.sqrMagnitude < 0.001f)
            horizontalForward = rotation * Vector3.forward;
        else
            horizontalForward.Normalize();

        // 壁貫通を防ぐため、プレイヤー胸元から前方へレイキャストして障害物の手前で止める。
        Vector3 chestOrigin = owner.Position + Vector3.up * 0.35f;
        float maxDistance = PlacementDistance;
        if (Physics.Raycast(chestOrigin, horizontalForward, out RaycastHit wallHit, PlacementDistance,
                FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore))
        {
            maxDistance = wallHit.distance - 0.35f;
        }

        // 斜めの壁や床の端では、本体が収まる位置まで手前へ寄せる。
        for (float distance = maxDistance; distance >= MinPlacementDistance; distance -= PlacementStep)
        {
            if (!Physics.Raycast(chestOrigin + horizontalForward * distance, Vector3.down, out RaycastHit floorHit, 3.2f,
                    FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore) ||
                floorHit.normal.y < 0.65f)
            {
                reason ??= "平坦な床に向けて設置してください。";
                continue;
            }

            // 本体には当たり判定があるため、壁や人（設置者を含む）に重ねると挟まって動けなくなる。
            Vector3 bodyCenter = floorHit.point + rotation * BodyCenter;
            if (Physics.CheckBox(bodyCenter, BodyHalfExtents, rotation,
                    FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore) ||
                OverlapsPlayer(bodyCenter, rotation))
            {
                reason ??= "設置する場所が狭すぎます。壁や人から離れてください。";
                continue;
            }

            if (PortableSraManager.HasNearbyAnchor(floorHit.point, 3.5f))
            {
                reason ??= "近くに稼働中の携帯型SRAがあるため重ねて設置できません。";
                continue;
            }

            position = floorHit.point;
            reason = null;
            return true;
        }

        reason ??= "設置する場所が狭すぎます。壁や人から離れてください。";
        return false;
    }

    // プレイヤーのコライダーは Ignore Raycast レイヤーにいて移動用マスクでは拾えないため、位置で判定する。
    private static bool OverlapsPlayer(Vector3 bodyCenter, Quaternion rotation)
    {
        Quaternion toLocal = Quaternion.Inverse(rotation);
        Vector3 limit = BodyHalfExtents + PlayerHalfExtents;
        foreach (Player player in Player.List)
        {
            if (!player.IsSafePlayer() || !player.IsAlive)
                continue;

            Vector3 offset = toLocal * (player.Position - bodyCenter);
            if (Mathf.Abs(offset.x) < limit.x && Mathf.Abs(offset.y) < limit.y && Mathf.Abs(offset.z) < limit.z)
                return true;
        }

        return false;
    }
}

public sealed class PortableSraManager : EventHandlerBase
{
    private const float Radius = 8f;
    private const float AnchorLifetime = 30f;
    private const float TickInterval = 0.5f;
    private const float VisualInterval = 0.05f;
    private const float ShieldDrainPerSecond = 40f;
    private const float RealityBenderDamagePerSecond = 25f;
    private const float RingRotationPerSecond = 45f;
    private const float Epsilon = 0.001f;

    private sealed class Anchor
    {
        public Vector3 Position;
        public float ExpiresAt;
        public SchematicObject Schematic;
        public Transform Ring;
        public PrimitiveObjectToy[] StatusLights = [];
        public readonly HashSet<uint> InitiallyCaught = new();
    }

    private sealed class RegenerationBlocker(float expiresAt) : IHumeShieldBlocker
    {
        public bool HumeShieldBlocked => Time.time < expiresAt;
    }

    private static readonly List<Anchor> Anchors = new();
    private static CoroutineHandle loop;

    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += Clear;
        ServerHandlers.WaitingForPlayers += Clear;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= Clear;
        ServerHandlers.WaitingForPlayers -= Clear;
        Clear();
        base.UnregisterEvents();
    }

    internal static bool HasNearbyAnchor(Vector3 point, float minDistance)
    {
        float sqr = minDistance * minDistance;
        float now = Time.time;
        return Anchors.Any(a => now < a.ExpiresAt && (a.Position - point).sqrMagnitude <= sqr);
    }

    internal static void DeployAt(Vector3 position, Quaternion rotation)
    {
        Anchor anchor = new() { Position = position, ExpiresAt = Time.time + AnchorLifetime };
        // Schematic が未配置のサーバーでは、装置の効果だけを動かして見た目を省略します。
        if (SchematicSpawner.TrySpawnMovable(PortableSra.DeploySchematicName, position, rotation.eulerAngles, out SchematicObject schematic))
        {
            anchor.Schematic = schematic;
            // Ring / StatusLight は入れ子の名前付きグループ（Empty）なので、ブロック名で探して子のトイを動かす。
            anchor.Ring = schematic.FindBlock("Ring", allowPartial: false)?.transform;
            if (anchor.Ring != null)
            {
                foreach (AdminToyBase toy in anchor.Ring.GetComponentsInChildren<AdminToyBase>(true))
                {
                    toy.NetworkIsStatic = false;
                    toy.NetworkMovementSmoothing = 60;
                }
            }

            anchor.StatusLights = schematic.FindBlock("StatusLight", allowPartial: false)?
                .GetComponentsInChildren<PrimitiveObjectToy>(true) ?? [];
        }

        Anchors.Add(anchor);
        // IsValid は止まったコルーチンでも true のままなので、生死は IsRunning で見る。
        if (loop.IsRunning)
            return;

        loop = RoundScope.Current.Track(Timing.RunCoroutine(ApplyField()));
        RoundScope.Current.OnEnd(Clear);
    }

    internal static bool IsSuppressed(Player player)
    {
        if (!player.IsSafePlayer() || CustomRole.Of(player) is not IRealityAnchorSusceptible)
            return false;

        Vector3 position = player.Position;
        return Anchors.Any(anchor =>
            Time.time < anchor.ExpiresAt &&
            (position - anchor.Position).sqrMagnitude <= Radius * Radius);
    }

    private static System.Collections.Generic.IEnumerator<float> ApplyField()
    {
        float nextTick = Time.time;
        while (Anchors.Count > 0)
        {
            float now = Time.time;
            bool isFieldTick = now >= nextTick;
            if (isFieldTick)
                nextTick += TickInterval;

            foreach (Anchor anchor in Anchors.ToArray())
            {
                if (now >= anchor.ExpiresAt)
                {
                    Remove(anchor);
                    continue;
                }

                UpdateVisual(anchor, now);
                if (!isFieldTick)
                    continue;

                foreach (Player player in Player.List.ToArray())
                {
                    if (!player.IsSafePlayer() || !player.IsAlive || !player.IsInTeam<ScpTeam>() ||
                        (player.Position - anchor.Position).sqrMagnitude > Radius * Radius)
                        continue;

                    BlockShieldRegeneration(player, now);

                    uint netId = player.GetNetId();
                    if (anchor.InitiallyCaught.Add(netId))
                        DrainShield(player, CurrentShield(player) * 0.5f);

                    DrainShield(player, ShieldDrainPerSecond * TickInterval);

                    if (CustomRole.Of(player) is IRealityAnchorSusceptible)
                    {
                        player.Hurt(RealityBenderDamagePerSecond * TickInterval, DamageType.Unknown);
                        player.EnableEffect(EffectType.Slowness, 50, TickInterval + 0.25f);
                        player.EnableEffect(EffectType.Concussed, 1, TickInterval + 0.25f);
                    }
                }
            }

            yield return Timing.WaitForSeconds(VisualInterval);
        }

        loop = default;
    }

    // 直接の減算は被弾扱いにならず、回復が減衰を打ち消してしまう。バニラの低体温症と同じ仕組みで回復自体を止める。
    private static void BlockShieldRegeneration(Player player, float now)
    {
        if (player.ReferenceHub.roleManager.CurrentRole is IHumeShieldedRole { HumeShieldModule: DynamicHumeShieldController shield })
            shield.AddBlocker(new RegenerationBlocker(now + TickInterval + 0.25f));
    }

    private static float CurrentShield(Player player)
    {
        float shield = Mathf.Max(0f, player.HumeShield);
        if (CustomShieldState.TryGet(player, out CustomShieldState customShield))
            shield += Mathf.Max(0f, customShield.Value);
        return shield;
    }

    private static void DrainShield(Player player, float amount)
    {
        float remaining = Mathf.Max(0f, amount);
        if (CustomShieldState.TryGet(player, out CustomShieldState customShield) && customShield.CanAcceptDamage)
        {
            float fromCustomShield = Mathf.Min(remaining, customShield.Value);
            customShield.Damage(fromCustomShield);
            remaining -= fromCustomShield;
        }

        if (remaining > 0f)
            player.HumeShield = Mathf.Max(0f, player.HumeShield - remaining);
    }

    private static void UpdateVisual(Anchor anchor, float now)
    {
        if (anchor.Schematic == null)
            return;

        if (anchor.Ring != null)
            anchor.Ring.Rotate(Vector3.up, RingRotationPerSecond * VisualInterval, Space.Self);

        Color color = anchor.ExpiresAt - now <= 5f ? Color.red : Color.blue;
        foreach (PrimitiveObjectToy light in anchor.StatusLights)
        {
            if (light == null) continue;
            Color current = light.NetworkMaterialColor;
            if (Mathf.Abs(current.r - color.r) > Epsilon ||
                Mathf.Abs(current.g - color.g) > Epsilon ||
                Mathf.Abs(current.b - color.b) > Epsilon)
                light.NetworkMaterialColor = color;
        }
    }

    private static void Remove(Anchor anchor)
    {
        Anchors.Remove(anchor);
        if (anchor.Schematic != null)
            anchor.Schematic.Destroy();
    }

    private static void Clear()
    {
        Timing.KillCoroutines(loop);
        loop = default;
        foreach (Anchor anchor in Anchors.ToArray())
            Remove(anchor);
        Anchors.Clear();
    }
}
