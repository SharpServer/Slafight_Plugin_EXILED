using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using PlayerRoles.FirstPersonControl;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

/// <summary>かごに乗っている人を、奈落の即死判定（<see cref="PitKiller"/>）から守ります。</summary>
/// <remarks>
/// 本家の判定は奈落へ入った瞬間の 1 回きりで、高さだけで倒す仕組みも無い。弾いたままにすると、
/// 奈落の中でかごから落ちた人が死なずに落ち続けるので、奈落を抜けるまで見張って判定を出し直す。
/// </remarks>
internal static class ElevatorPitGuard
{
    /// <summary>落ちていると見なす速さ。ジャンプや段差では届かず、約 3 m 落ちると超える。</summary>
    private const float FallSpeed = 8f;

    private static readonly HashSet<ReferenceHub> Shielded = [];

    internal static void Reset() => Shielded.Clear();

    internal static bool Shields(ReferenceHub hub)
    {
        if (CustomElevator.GetAt(hub.GetPosition()) == null)
            return false;

        Shielded.Add(hub);
        return true;
    }

    internal static void Tick()
    {
        foreach (ReferenceHub hub in Shielded.ToArray())
        {
            if (!KeepWatching(hub))
                Shielded.Remove(hub);
        }
    }

    private static bool KeepWatching(ReferenceHub hub)
    {
        if (hub == null || hub.roleManager.CurrentRole is not IFpcRole { FpcModule: { ModuleReady: true } module } || !IsInPit(module.CharController.bounds))
            return false;

        // 実際の移動速度は見ない。立っている人も毎秒 10 m で床へ押し付けられていて、段差を降りた瞬間だけ落下に見える。
        if (module.IsGrounded || module.Motor.MoveDirection.y > -FallSpeed || !PitDeath.ValidatePlayer(hub))
            return true;

        hub.playerEffectsController.GetEffect<PitDeath>().IsEnabled = true;
        return false;
    }

    private static bool IsInPit(Bounds body)
        => Physics.OverlapBox(body.center, body.extents, Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Collide)
            .Any(collider => collider.TryGetComponent(out PitKiller _));
}
