using System;
using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Scp1509;
using InventorySystem.Items;
using MEC;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using Scp1509Handlers = Exiled.Events.Handlers.Scp1509;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 攻撃入力で前方へ投げナイフの Schematic を射出し、命中相手へ出血とダメージを与える投擲武器です。
/// </summary>
public sealed class ThrowKnife : CustomItem
{
    public const float BaseDamage = 50f;
    private const float FlightDuration = 0.8f;
    private const float MaxRange = 25f;
    private const float HitRadius = 1.05f;

    public override string Name => "投げナイフ";
    public override string Description => "左クリックで前方へ投擲し、命中した敵へ大ダメージと出血を与える。";
    public override ItemType BaseType => ItemType.SCP1509;
    public override Rarity Rarity => Rarity.Rare;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.red;

    protected override void RegisterEvents()
    {
        Scp1509Handlers.Resurrecting += OnResurrecting;
        Scp1509Handlers.TriggeringAttack += OnTriggeringAttack;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        Scp1509Handlers.Resurrecting -= OnResurrecting;
        Scp1509Handlers.TriggeringAttack -= OnTriggeringAttack;
        base.UnregisterEvents();
    }

    private void OnResurrecting(ResurrectingEventArgs ev)
    {
        if (ev.Item != null && Check(ev.Item.Serial))
            ev.IsAllowed = false;
    }

    private void OnTriggeringAttack(TriggeringAttackEventArgs ev)
    {
        if (ev.Item == null || !Check(ev.Item.Serial) || !ev.Player.IsSafePlayer())
            return;

        ev.IsAllowed = false;

        Vector3 forward = ev.Player.CameraTransform.forward.normalized;
        Vector3 startPos = ev.Player.CameraTransform.position + forward * 0.65f;
        Quaternion rotation = Quaternion.LookRotation(forward);

        if (ObjectSpawner.TrySpawnSchematic("ThrowKnife", startPos, rotation, out SchematicObject schematic))
        {
            uint throwerNetId = ev.Player.GetNetId();
            RoundScope.Current.Track(Timing.RunCoroutine(FlyCoroutine(schematic, throwerNetId, startPos, forward)));
        }

        Destroy();
    }

    private static IEnumerator<float> FlyCoroutine(
        SchematicObject schematic,
        uint throwerNetId,
        Vector3 startPos,
        Vector3 direction)
    {
        HashSet<uint> hitNetIds = [];
        float elapsed = 0f;
        Vector3 previousPos = startPos;

        try
        {
            while (elapsed < FlightDuration)
            {
                if (Round.IsLobby || Round.IsEnded || schematic == null || schematic.transform == null)
                    yield break;

                Player thrower = Player.Get(throwerNetId);
                if (!thrower.IsSafePlayer())
                    yield break;

                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / FlightDuration);
                Vector3 nextPos = startPos + direction * (MaxRange * progress);

                // 壁に当たったらそこで止める。
                Vector3 segment = nextPos - previousPos;
                float segDist = segment.magnitude;
                if (segDist > 0.01f &&
                    Physics.Raycast(previousPos, segment / segDist, segDist, LayerMask.GetMask("Default", "Door"), QueryTriggerInteraction.Ignore))
                {
                    yield break;
                }

                schematic.transform.position = nextPos;
                previousPos = nextPos;

                foreach (Player target in Player.List)
                {
                    if (!target.IsSafePlayer() || !target.IsAlive || target.GetNetId() == throwerNetId)
                        continue;

                    if (CustomTeam.AreAllies(thrower, target))
                        continue;

                    if (Vector3.Distance(nextPos, target.Position) > HitRadius)
                        continue;

                    if (!hitNetIds.Add(target.GetNetId()))
                        continue;

                    try
                    {
                        target.EnableEffect<Bleeding>(20, 12f);
                        target.Hurt(thrower, BaseDamage, DamageType.Scp1509, null, "投げナイフに貫かれた");
                        thrower.ShowHitMarker();
                    }
                    catch (Exception exception)
                    {
                        Log.Debug($"[ThrowKnife] 命中処理で例外: {exception.Message}");
                    }
                }

                yield return Timing.WaitForOneFrame;
            }
        }
        finally
        {
            if (schematic != null)
            {
                try { schematic.Destroy(); }
                catch { /* ignored */ }
            }
        }
    }
}
