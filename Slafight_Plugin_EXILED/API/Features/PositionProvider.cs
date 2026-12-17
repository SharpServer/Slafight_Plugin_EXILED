using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.FirstPersonControl.Spawnpoints;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

public static class PositionProvider
{
    // 15.0 で NTF・Chaos の主力ウェーブは地上の同じ地点に出る。座標を決め打ちせず、
    // ゲーム本体の NTF スポーン地点を使う (地上レイアウトの変更に追従させるため)。
    private static readonly Vector3 FallbackForcesSpawnPosition = new(-18.56f, 295f, -60.50f);

    public static Vector3 GetForcesSpawnPosition()
    {
        if (RoleTypeId.NtfPrivate.TryGetRoleTemplate(out PlayerRoleBase template) &&
            template is IFpcRole { SpawnpointHandler: StandardSpawnpointHandler handler } &&
            StandardSpawnpointHandler.GetValidSpawnpoints(handler.Spawnpoints) is { Length: > 0 } spawnpoints &&
            spawnpoints.RandomItem().TryGetSpawnpoint(out Vector3 position, out _))
        {
            return position;
        }

        return FallbackForcesSpawnPosition;
    }
}
