using System.Linq;
using Exiled.API.Features.Doors;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>
/// 至近距離の破壊可能ドアを強制破壊する SCP-076-2 の剛力アビリティです。
/// </summary>
public sealed class AbsolutePowerAbility : AbilityBase
{
    private const float Range = 3.5f;

    public override string Name => "Absolute Power";
    public override string Description => "周囲 3.5m 以内で最も近い破壊可能なドアを粉砕します。";
    public override float Cooldown => 120f;

    protected override bool CanUse(out string failureReason)
    {
        if (!base.CanUse(out failureReason))
            return false;

        if (FindTargetDoor() is null)
        {
            failureReason = "周囲に破壊できるドアがありません。";
            return false;
        }

        return true;
    }

    protected override void OnUsed()
    {
        BreakableDoor target = FindTargetDoor();
        if (target is null)
            return;

        target.Break();
        Player.ShowHint("<size=24><color=#ff6666>ドアを力ずくで粉砕した！</color></size>", 2.5f);
    }

    private BreakableDoor FindTargetDoor()
    {
        Vector3 origin = Player.Position;
        return Door.List
            .OfType<BreakableDoor>()
            .Where(d => !d.IsDestroyed && Vector3.Distance(d.Position, origin) <= Range)
            .OrderBy(d => Vector3.Distance(d.Position, origin))
            .FirstOrDefault();
    }
}
