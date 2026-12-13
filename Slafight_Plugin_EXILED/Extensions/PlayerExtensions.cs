using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Items;
using Exiled.API.Features.Pickups;
using InventorySystem;
using InventorySystem.Items;
using MEC;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Extensions;

/// <summary>
/// EXILED <see cref="Player"/> 向けの汎用拡張です。カスタム役職・チーム・アイテムに関わるものは
/// <c>API.Core.Extensions</c> 側にあります。
/// </summary>
public static class PlayerExtensions
{
    private const float SavedItemPickupRadius = 1.05f;
    private const float SavedItemPickupRadiusSqr = SavedItemPickupRadius * SavedItemPickupRadius;

    /// <summary>
    /// 安全に扱える (<see cref="PlayerSafetyExtensions.IsSafePlayer"/>) プレイヤーの一覧です。
    /// </summary>
    public static IReadOnlyCollection<Player> ConnectedList()
    {
        return [.. Player.List.Where(p => p.IsSafePlayer())];
    }

    /// <summary>
    /// まだ役職が割り当てられていない (観戦者または未設定) か。
    /// </summary>
    public static bool IsRoleUnassigned(this Player player)
    {
        return player.Role.Type is RoleTypeId.Spectator or RoleTypeId.None;
    }

    /// <summary>
    /// ネットワーク ID です。参照できないプレイヤーなら 0。
    /// </summary>
    public static uint GetNetId(this Player? player)
    {
        if (player == null || player.ReferenceHub == null) return 0;
        return player.NetId;
    }

    /// <summary>
    /// バニラ役職を割り当てます。カスタム役職は <c>CustomRole.Spawn&lt;T&gt;(player)</c> を使ってください。
    /// </summary>
    public static void SetRole(this Player player, RoleTypeId roleTypeId,
        RoleSpawnFlags roleSpawnFlags = RoleSpawnFlags.All)
    {
        if (!CanSetRoleSafely(player, roleTypeId))
            return;

        player.Role.Set(roleTypeId, roleSpawnFlags);
    }

    private static bool CanSetRoleSafely(Player player, object role)
    {
        try
        {
            if (player == null)
            {
                Log.Warn($"[SetRole] Skipped {role}: player is null.");
                return false;
            }

            if (player.ReferenceHub == null)
            {
                Log.Warn($"[SetRole] Skipped {role} for {player.Nickname}: ReferenceHub is null.");
                return false;
            }

            if (!player.IsNPC && !player.IsConnected)
            {
                Log.Warn($"[SetRole] Skipped {role} for {player.Nickname}: player is not connected.");
                return false;
            }

            if (player.Role.Type == RoleTypeId.Destroyed)
            {
                Log.Warn($"[SetRole] Skipped {role} for {player.Nickname}: current role is Destroyed.");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"[SetRole] Skipped {role}: invalid player target ({ex.Message}).");
            return false;
        }
    }

    // ===== インベントリ =====

    /// <summary>
    /// アイテムを渡します。インベントリが満杯なら足元に落とします。
    /// カスタムアイテムは <c>CustomItemExtensions.GiveOrDrop</c> を使ってください。
    /// </summary>
    public static void GiveOrDrop(this Player player, ItemType itemType)
    {
        if (player.IsInventoryFull)
            Pickup.CreateAndSpawn(itemType, player.Position + Vector3.up * 0.5f);
        else
            player.AddItem(itemType);
    }

    /// <summary>
    /// 予備弾薬の数を設定します。
    /// </summary>
    public static void SetAmmo(this Player player, ItemType ammoType, ushort amount)
    {
        if (ammoType == ItemType.None)
            return;

        player.Inventory.ServerSetAmmo(ammoType, amount);
    }

    /// <summary>
    /// 所持品をすべて落とし、少し後に今の位置へ寄せ直します。役職変更や転送で持ち物を引き継がせるときに使います。
    /// </summary>
    public static void SaveItems(this Player player)
    {
        int playerId = player.Id;
        Vector3 droppedAt = player.Position;
        player.DropItems();

        List<Pickup> savedItems = Pickup.List
            .Where(p => p != null && p.PreviousOwner == player && (p.Position - droppedAt).sqrMagnitude <= SavedItemPickupRadiusSqr)
            .ToList();

        if (savedItems.Count == 0) return;

        Timing.CallDelayed(0.5f, () =>
        {
            Player currentPlayer = Player.Get(playerId);
            if (currentPlayer?.ReferenceHub == null) return;

            Vector3 newPos = currentPlayer.Position + new Vector3(0f, 0.15f, 0f);
            foreach (Pickup item in savedItems)
                if (item?.IsSpawned == true) item.Position = newPos;
        });
    }

    /// <summary>
    /// 所持しているキーカードのどれかが <paramref name="permissions"/> を満たすか。
    /// </summary>
    /// <param name="requireAll">true なら 1 枚で全権限を満たす必要があります。</param>
    public static bool HasPermission(this Player player, KeycardPermissions permissions, bool requireAll = false)
    {
        if (permissions == KeycardPermissions.None) return true;

        foreach (Item item in player.Items.ToList())
        {
            if (!item.IsKeycard || item is not Keycard keycard) continue;

            if (requireAll
                    ? (keycard.Permissions & permissions) == permissions
                    : (keycard.Permissions & permissions) != 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// キーカード読み取り機の成功音・失敗音をプレイヤーの位置で鳴らします。
    /// </summary>
    public static void PlayKeycardInteractSound(this Player? player, bool isSuccess)
    {
        if (player is null) return;

        SpeakerApi.Play(
            isSuccess ? AudioPaths.Objects.DoorKeycardAllow : AudioPaths.Objects.DoorKeycardDeny,
            "KeycardDoor",
            player.Position,
            true);
    }

    // ===== 位置 =====

    /// <inheritdoc cref="UnityExtensions.GetRandomSquarePosition"/>
    public static Vector3 GetRandomSquarePosition(this Player player, float halfSize, float fixedY = float.NaN) =>
        player.Position.GetRandomSquarePosition(halfSize, fixedY);
}
