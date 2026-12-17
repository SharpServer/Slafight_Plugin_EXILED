using Exiled.API.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Extensions;

/// <summary>
/// Unity の型 (<see cref="Vector3"/>・<see cref="Transform"/>) 向けの汎用拡張です。
/// </summary>
public static class UnityExtensions
{
    /// <summary>
    /// <paramref name="center"/> を中心とした XZ 平面の正方形範囲から、ランダムな位置を返します。
    /// </summary>
    /// <param name="halfSize">正方形の一辺の半分。</param>
    /// <param name="fixedY">Y 座標。省略すると中心の Y。</param>
    public static Vector3 GetRandomSquarePosition(this Vector3 center, float halfSize, float fixedY = float.NaN)
    {
        float y = float.IsNaN(fixedY) ? center.y : fixedY;
        float x = Random.Range(center.x - halfSize, center.x + halfSize);
        float z = Random.Range(center.z - halfSize, center.z + halfSize);

        return new Vector3(x, y, z);
    }

    /// <summary>
    /// <paramref name="root"/> 以下の階層をデバッグログへ書き出します。
    /// </summary>
    public static void LogHierarchy(this Transform root, int level = 0)
    {
        Log.Debug($"{new string(' ', level * 2)}{root.name}, {root.gameObject}");

        for (int i = 0; i < root.childCount; i++)
            root.GetChild(i).LogHierarchy(level + 1);
    }
}
