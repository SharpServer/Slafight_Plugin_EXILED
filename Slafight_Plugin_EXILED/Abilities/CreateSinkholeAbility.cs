using Exiled.API.Enums;
using Exiled.API.Features;
using Mirror;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Slafight_Plugin_EXILED.Abilities;

public sealed class CreateSinkholeAbility : AbilityBase
{
    public override string Name => "陥没穴生成";
    public override string Description => "前方に陥没穴を生成します。";
    public override float Cooldown => 60f;

    protected override void OnUsed()
    {
        var position = Player.Position + Player.CameraTransform.forward * 3.5f;
        if (Player.TryGetRaycast(12f, LayerMasks.OnlyWorldCollision, out var hit))
        {
            position = Physics.Raycast(hit.point + Vector3.up * 3f, Vector3.down, out var ground, 10f, (int)LayerMasks.OnlyWorldCollision)
                ? ground.point + Vector3.up * 0.01f : hit.point + Vector3.up * 0.01f;
        }
        var sinkhole = PrefabHelper.Spawn(PrefabType.Sinkhole, position, Quaternion.identity, spawn: false);
        if (sinkhole == null) return;
        NetworkServer.Spawn(sinkhole);
        var scope = RoundScope.Current;
        void Destroy() { if (sinkhole != null) NetworkServer.Destroy(sinkhole); }
        scope.Delay(10f, Destroy);
        scope.OnEnd(Destroy);
    }
}
