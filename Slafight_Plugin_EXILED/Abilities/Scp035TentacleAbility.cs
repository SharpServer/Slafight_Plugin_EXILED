using System;
using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>
/// SCP-035 の触手召喚アビリティ。
/// 周囲に敵がいる場合は対象 1 名を 4 本の高速触手で 3 秒間拘束し、いない場合は視線先の地面へ触手を召喚します。
/// </summary>
public sealed class Scp035TentacleAbility : AbilityBase
{
    public const float NormalCooldown = 10f;
    public const float AwakenedCooldown = 2.5f;

    private const float ForwardDistance = 12f;
    private const float DefaultForwardFallbackDistance = 4f;
    private const float WallPullbackDistance = 0.45f;
    private const float ProbeAboveReferenceY = 0.25f;
    private const float GroundProbeDistance = 6f;
    private const float MaxWalkableHeightDelta = 3.5f;
    private const float MinWalkableNormalY = 0.55f;
    private const float PlayerCenterToFloorFallback = 0.96f;
    private const float GroundSpawnOffset = 0.002f;
    private const float NormalTentacleLifetime = 30f;

    private static readonly int GroundLayerMask = ResolveGroundLayerMask();

    private const float RestraintSearchRadius = 5.5f;
    private const float RestraintMaxVerticalDelta = 2.5f;
    private const float RestraintDuration = 3.0f;
    private const float RestraintRingRadius = 0.85f;
    private const float RestraintTickInterval = 0.3f;
    private const float RestraintDamagePerTick = 5f;
    private const int RestraintTentacleCount = 4;

    public override string Name => "触手";

    public override string Description =>
        "向いている方向の地面に触手を召喚する。周囲に敵がいる場合は4本の触手で対象を3秒間拘束する。";

    public override float Cooldown =>
        CustomRole.Of(Player) is Scp035 { IsAwakened: true } ? AwakenedCooldown : NormalCooldown;

    internal void ApplyAwakenedCooldown()
    {
        if (RemainingCooldown > AwakenedCooldown)
            RestartCooldown(AwakenedCooldown);
    }

    protected override void OnUsed()
    {
        try
        {
            if (FindNearestRestraintTarget(Player) is { } target)
            {
                ExecuteRestraint(Player, target);
                return;
            }

            Vector3 spawnPosition = ResolveLookGroundPosition(Player);
            Vector3 flatForward = Player.CameraTransform.forward;
            flatForward.y = 0f;
            Quaternion rotation = flatForward.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(flatForward.normalized, Vector3.up)
                : Quaternion.identity;

            SpawnGroundTentacle(spawnPosition, rotation, Player, NormalTentacleLifetime, alreadySnapped: true);
        }
        catch (Exception ex)
        {
            Log.Error($"[Scp035TentacleAbility] Failed to execute tentacle ability:\n{ex}");
        }
    }

    internal static Scp035Tentacle SpawnGroundTentacle(
        Vector3 worldPosition,
        Quaternion rotation,
        Player? owner,
        float lifetimeSeconds,
        bool alreadySnapped = false)
    {
        Vector3 snapped = alreadySnapped
            ? worldPosition
            : SnapToGround(worldPosition, worldPosition.y, owner);
        var tentacle = new Scp035Tentacle
        {
            Position = snapped,
            Rotation = rotation,
            Mode = TentacleBehaviorMode.Normal,
            Owner = owner,
            Destructible = true,
            AutoDestroyEnabled = true,
            AutoDestroyTime = lifetimeSeconds,
        };
        tentacle.Create();
        return tentacle;
    }

    internal static Vector3 SnapToGround(Vector3 position, float referenceY, Player? referencePlayer = null)
    {
        if (TryProbeFloor(position.x, position.z, referenceY + ProbeAboveReferenceY, out Vector3 floorPoint))
            return floorPoint + Vector3.up * GroundSpawnOffset;

        // 目標点の真下に床が無い場合は、基準プレイヤー足元の床 Y をフォールバックに使う。
        if (referencePlayer != null && referencePlayer.IsSafePlayer() &&
            TryProbeFloor(referencePlayer.Position.x, referencePlayer.Position.z, referencePlayer.Position.y + ProbeAboveReferenceY, out Vector3 ownerFloor))
        {
            return new Vector3(position.x, ownerFloor.y + GroundSpawnOffset, position.z);
        }

        return new Vector3(position.x, referenceY - PlayerCenterToFloorFallback + GroundSpawnOffset, position.z);
    }

    private static Vector3 ResolveLookGroundPosition(Player player)
    {
        Vector3 eyePos = player.CameraTransform.position;
        Vector3 lookDir = player.CameraTransform.forward;
        Vector3 horizontalForward = Vector3.ProjectOnPlane(lookDir, Vector3.up);
        if (horizontalForward.sqrMagnitude < 0.001f)
            horizontalForward = Vector3.ProjectOnPlane(player.Transform.forward, Vector3.up);
        horizontalForward = horizontalForward.sqrMagnitude > 0.001f ? horizontalForward.normalized : Vector3.forward;

        float ownerY = player.Position.y;
        Vector3 targetXZ;
        float probeReferenceY = ownerY;

        if (Physics.Raycast(eyePos, lookDir, out RaycastHit hit, ForwardDistance, GroundLayerMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.normal.y >= MinWalkableNormalY && Mathf.Abs(hit.point.y - ownerY) <= MaxWalkableHeightDelta)
            {
                // 歩ける床（段差・階段含む）に直接当たった場合は、その床の少し上から再スナップして正確に着地させる。
                targetXZ = hit.point;
                probeReferenceY = Mathf.Max(hit.point.y + 0.35f, Mathf.Min(ownerY, hit.point.y + 1.1f));
            }
            else
            {
                // 壁や天井に当たった場合は法線側へ少し引き戻し、035 と同じ Y から真下へ床 Raycast する。
                Vector3 horizontalNormal = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
                Vector3 pullback = horizontalNormal.sqrMagnitude > 0.001f
                    ? horizontalNormal.normalized * WallPullbackDistance
                    : -horizontalForward * WallPullbackDistance;
                targetXZ = hit.point + pullback;
                probeReferenceY = ownerY;
            }
        }
        else
        {
            // 遠方の空間を見ていた場合は 035 の正面＋同じ Y を基準に床 Raycast する。
            targetXZ = player.Position + horizontalForward * DefaultForwardFallbackDistance;
            probeReferenceY = ownerY;
        }

        // 035 の足元高さから目標 XZ までの間に壁があれば手前へ押し戻す。
        Vector3 horizStart = new(player.Position.x, ownerY, player.Position.z);
        Vector3 horizEnd = new(targetXZ.x, ownerY, targetXZ.z);
        Vector3 horizDelta = horizEnd - horizStart;
        float horizDist = horizDelta.magnitude;
        if (horizDist > 0.25f &&
            Physics.Raycast(horizStart, horizDelta / horizDist, out RaycastHit wallHit, horizDist, GroundLayerMask, QueryTriggerInteraction.Ignore) &&
            wallHit.normal.y < MinWalkableNormalY)
        {
            float clampedDist = Mathf.Max(0.35f, wallHit.distance - WallPullbackDistance);
            Vector3 clamped = horizStart + (horizDelta / horizDist) * clampedDist;
            targetXZ = clamped;
            probeReferenceY = ownerY;
        }

        return SnapToGround(targetXZ, probeReferenceY, player);
    }

    private static bool TryProbeFloor(float x, float z, float startY, out Vector3 floorPoint)
    {
        floorPoint = default;
        Vector3 origin = new(x, startY, z);
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, GroundProbeDistance, GroundLayerMask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0)
            return false;

        float bestDistance = float.PositiveInfinity;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit candidate = hits[i];
            if (candidate.collider == null || candidate.normal.y < MinWalkableNormalY)
                continue;

            if (candidate.distance < bestDistance)
            {
                bestDistance = candidate.distance;
                floorPoint = candidate.point;
                found = true;
            }
        }

        return found;
    }

    private static int ResolveGroundLayerMask()
    {
        int mask = LayerMask.GetMask("Default", "Glass");
        return mask != 0 ? mask : (int)LayerMasks.OnlyWorldCollision;
    }

    private static Player? FindNearestRestraintTarget(Player source)
    {
        if (!source.IsSafePlayer())
            return null;

        Vector3 sourcePos = source.Position;
        Vector3 sourceEye = source.CameraTransform.position;
        float bestSqr = RestraintSearchRadius * RestraintSearchRadius;
        Player? best = null;

        foreach (Player candidate in Player.List)
        {
            if (candidate == null || candidate == source || !candidate.IsSafePlayer() || !candidate.IsAlive)
                continue;

            if (InternalNpcRegistry.IsManaged(candidate.Id) || candidate.IsInTeam<ScpTeam>())
                continue;

            Vector3 delta = candidate.Position - sourcePos;
            if (Mathf.Abs(delta.y) > RestraintMaxVerticalDelta)
                continue;

            float sqr = delta.x * delta.x + delta.z * delta.z;
            if (sqr >= bestSqr)
                continue;

            // 壁越し拘束を避けるため視線が通る相手のみ対象にする。
            Vector3 targetChest = candidate.Position + Vector3.up * 0.4f;
            if (Physics.Linecast(sourceEye, targetChest, (int)LayerMasks.OnlyWorldCollision))
                continue;

            bestSqr = sqr;
            best = candidate;
        }

        return best;
    }

    private static void ExecuteRestraint(Player owner, Player target)
    {
        Vector3 center = SnapToGround(target.Position, target.Position.y, target);
        target.EnableEffect<Ensnared>(1, RestraintDuration);
        target.ShowHint("<size=22><color=red>SCP-035の触手に拘束された！</color></size>", RestraintDuration);
        owner.ShowHint($"<size=22><color=red>{target.Nickname} を触手で拘束した！</color></size>", 2.5f);

        float baseAngle = UnityEngine.Random.Range(0f, 90f);
        var tentacles = new List<Scp035Tentacle>(RestraintTentacleCount);

        for (int i = 0; i < RestraintTentacleCount; i++)
        {
            float rad = (baseAngle + i * (360f / RestraintTentacleCount)) * Mathf.Deg2Rad;
            Vector3 radial = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            float radius = RestraintRingRadius;

            // 壁際の対象でも壁の中に埋まらないよう半径を詰める。
            Vector3 wallProbeOrigin = new(target.Position.x, target.Position.y, target.Position.z);
            if (Physics.Raycast(wallProbeOrigin, radial, out RaycastHit wallHit, radius + 0.25f, GroundLayerMask, QueryTriggerInteraction.Ignore) &&
                wallHit.normal.y < MinWalkableNormalY)
            {
                radius = Mathf.Max(0.25f, wallHit.distance - 0.25f);
            }

            Vector3 ringPos = new(center.x + radial.x * radius, target.Position.y, center.z + radial.z * radius);
            Vector3 spawnPos = SnapToGround(ringPos, target.Position.y, target);
            Vector3 inward = center - spawnPos;
            inward.y = 0f;
            Quaternion facing = inward.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(inward.normalized, Vector3.up)
                : Quaternion.identity;

            var tentacle = new Scp035Tentacle
            {
                Position = spawnPos,
                Rotation = facing,
                Mode = TentacleBehaviorMode.Restraint,
                Owner = owner,
                Destructible = false,
                RestraintPhaseOffset = i / (float)RestraintTentacleCount,
                AutoDestroyEnabled = true,
                AutoDestroyTime = RestraintDuration,
            };
            tentacle.Create();
            tentacles.Add(tentacle);
        }

        RoundScope.Current.Track(Timing.RunCoroutine(
            RunRestraintDamageCoroutine(owner.GetNetId(), target.GetNetId(), tentacles)));
    }

    private static IEnumerator<float> RunRestraintDamageCoroutine(
        uint ownerNetId,
        uint targetNetId,
        List<Scp035Tentacle> tentacles)
    {
        float endTime = Time.time + RestraintDuration;

        while (Time.time < endTime)
        {
            yield return Timing.WaitForSeconds(RestraintTickInterval);

            if (Player.Get(targetNetId) is not { } target || !target.IsSafePlayer() || !target.IsAlive)
            {
                RetractAll(tentacles);
                yield break;
            }

            // 触手拘束ダメージ単体では HP 1 で必ず耐える。
            float available = Mathf.Max(0f, target.Health - 1f);
            float damage = Mathf.Min(RestraintDamagePerTick, available);
            if (damage > 0.01f)
            {
                target.Hurt(damage, "SCP-035の触手に拘束された");
                if (Player.Get(ownerNetId) is { } owner && owner.IsSafePlayer() && owner.IsAlive)
                    owner.ShowHitMarker();
            }
        }

        RetractAll(tentacles);
    }

    private static void RetractAll(List<Scp035Tentacle> tentacles)
    {
        foreach (Scp035Tentacle tentacle in tentacles)
            tentacle.TryRetract();
    }
}
