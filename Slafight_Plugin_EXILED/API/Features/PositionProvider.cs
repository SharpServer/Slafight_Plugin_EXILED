using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features;

public static class PositionProvider
{
    // In 15.0, spawning position is unified.
    public static Vector3 GetForcesSpawnPosition()
    {
        return new Vector3(-18.56f, 295f, -60.50f);
    }
}