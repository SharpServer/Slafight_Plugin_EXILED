using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using ProjectMER.Features;
using ProjectMER.Features.Objects;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Extensions;

/// <summary>
/// EXILED <see cref="Room"/> の部屋ローカル座標を扱う拡張です。
/// 位置だけなら EXILED の <see cref="Room.WorldPosition"/> / <see cref="Room.LocalPosition"/> を直接使ってください。
/// </summary>
public static class RoomExtensions
{
    private static readonly HashSet<RoomType> SafeRoomTypes =
    [
        RoomType.EzCrossing,
        RoomType.EzPcs,
        RoomType.Hcz127,
        RoomType.HczStraight,
        RoomType.LczClassDSpawn,
        RoomType.LczAirlock,
        RoomType.LczPlants,
    ];

    /// <summary>
    /// 避難・転送先として安全に使える部屋の一覧です。
    /// </summary>
    public static List<Room> GetSafeRooms() => [.. Room.List.Where(room => room != null && SafeRoomTypes.Contains(room.Type))];

    /// <summary>
    /// 部屋ローカルの位置・角度を、ワールドの位置・回転へ変換します。
    /// </summary>
    public static (Vector3 position, Quaternion rotation) WorldPose(this Room room, Vector3 localPosition, Vector3 localEulerAngles = default) =>
        (room.WorldPosition(localPosition), room.Rotation * Quaternion.Euler(localEulerAngles));

    /// <summary>
    /// ワールドの位置・回転を、部屋ローカルの位置・角度へ変換します。
    /// </summary>
    public static (Vector3 position, Vector3 eulerAngles) LocalPose(this Room room, Vector3 worldPosition, Quaternion worldRotation) =>
        (room.LocalPosition(worldPosition), (Quaternion.Inverse(room.Rotation) * worldRotation).eulerAngles);

    /// <summary>
    /// プレイヤーを部屋ローカルの位置・角度へ移動させます。
    /// </summary>
    public static void TeleportTo(this Player player, Room room, Vector3 localPosition, Vector3 localEulerAngles = default)
    {
        (Vector3 position, Quaternion rotation) = room.WorldPose(localPosition, localEulerAngles);
        player.Position = position;
        player.Rotation = rotation;
    }

    /// <summary>
    /// 部屋ローカルの位置・角度にスキーマティックを出します。失敗したら null。
    /// </summary>
    public static SchematicObject? SpawnSchematic(this Room room, string schematicName, Vector3 localPosition, Vector3 localEulerAngles = default)
    {
        try
        {
            (Vector3 position, Quaternion rotation) = room.WorldPose(localPosition, localEulerAngles);
            SchematicObject schematic = ObjectSpawner.SpawnSchematic(schematicName, position);
            schematic.Rotation = rotation;

            return schematic;
        }
        catch (Exception ex)
        {
            Log.Error($"[RoomExtensions] スキーマティック '{schematicName}' を {room.Type} に出せませんでした: {ex.Message}");

            return null;
        }
    }
}
