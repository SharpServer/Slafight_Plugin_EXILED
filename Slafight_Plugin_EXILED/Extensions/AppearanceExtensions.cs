using System.Collections.Generic;
using System.Linq;
using CentralAuth;
using Exiled.API.Features;
using Mirror;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.PlayableScps.Scp049.Zombies;
using PlayerRoles.PlayableScps.Scp1507;
using PlayerRoles.Spectating;
using RelativePositioning;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Extensions;

/// <summary>
/// SCP:SL 15.0 の <see cref="RoleSyncInfo"/> ワイヤ形式に準拠した外観変更ヘルパーです。
/// 本人受信時の <see cref="RoleSpawnFlags.ShowIntroScreen"/> 制御を含めて安全に送信します。
/// </summary>
public static class AppearanceExtensions
{
    /// <summary>
    /// 対象プレイヤーの外観を指定ロールとして他プレイヤー（必要に応じて本人含む）へ同期します。
    /// 既定では <paramref name="showIntroScreen"/> = <c>false</c> とし、バニラのロール紹介画面をスキップします。
    /// </summary>
    public static void SetAppearance(
        this Player player,
        RoleTypeId targetRole,
        bool showIntroScreen = false,
        bool skipJump = true,
        byte? unitId = null,
        bool includeSelf = false)
    {
        if (!player.IsSafePlayer())
            return;

        IEnumerable<Player> targets = includeSelf
            ? Player.List
            : Player.List.Where(p => p != null && p != player);

        player.SetAppearance(targetRole, targets, showIntroScreen, skipJump, unitId);
    }

    /// <summary>
    /// 対象プレイヤーの外観を指定ロールとして <paramref name="targets"/> へ同期します。
    /// 15.0 の <see cref="PlayerRoleBase.Serialize(NetworkWriter, bool)"/> に従い、本人向けパケットにのみ
    /// <see cref="RoleSpawnFlags"/>（1 バイト）を付与します。
    /// </summary>
    public static void SetAppearance(
        this Player player,
        RoleTypeId targetRole,
        IEnumerable<Player> targets,
        bool showIntroScreen = false,
        bool skipJump = true,
        byte? unitId = null)
    {
        if (!player.IsSafePlayer() || targets == null || !targetRole.TryGetRoleTemplate(out PlayerRoleBase targetRoleBase))
            return;

        PlayerRoleBase currentRoleBase = player.Role.Base;
        bool targetIsDeadOrNone = targetRole.GetTeam() == Team.Dead || targetRole == RoleTypeId.None;
        bool selfIncompatible =
            targetIsDeadOrNone ||
            player.IsDead ||
            (targetRoleBase is HumanRole { UsesUnitNames: true } && currentRoleBase is not HumanRole) ||
            (targetRoleBase is ZombieRole && currentRoleBase is not ZombieRole) ||
            (targetRoleBase is Scp1507Role && currentRoleBase is not Scp1507Role) ||
            (targetRoleBase is FpcStandardRoleBase && currentRoleBase is not FpcStandardRoleBase);

        byte resolvedUnitId = unitId ?? (currentRoleBase is HumanRole currentHuman ? currentHuman.UnitNameId : (byte)0);
        RoleSpawnFlags selfFlags = showIntroScreen ? RoleSpawnFlags.ShowIntroScreen : RoleSpawnFlags.None;

        NetworkWriterPooled? observerWriter = null;
        NetworkWriterPooled? selfWriter = null;

        try
        {
            foreach (Player recipient in targets)
            {
                if (!CanReceiveRoleSync(recipient))
                    continue;

                bool isSelf = recipient == player;
                if (isSelf)
                {
                    if (selfIncompatible)
                    {
                        Log.Warn(
                            $"[Slafight] [Appearance] 本人への非互換外観同期をスキップしました: " +
                            $"{player.Nickname} ({player.Role.Type} -> {targetRole})");
                        continue;
                    }

                    selfWriter ??= BuildRoleSyncPacket(
                        player,
                        targetRole,
                        targetRoleBase,
                        currentRoleBase,
                        resolvedUnitId,
                        isReceiverOwner: true,
                        selfSpawnFlags: selfFlags);

                    recipient.Connection.Send(selfWriter.ToArraySegment());
                    continue;
                }

                observerWriter ??= BuildRoleSyncPacket(
                    player,
                    targetRole,
                    targetRoleBase,
                    currentRoleBase,
                    resolvedUnitId,
                    isReceiverOwner: false,
                    selfSpawnFlags: RoleSpawnFlags.None);

                recipient.Connection.Send(observerWriter.ToArraySegment());
            }
        }
        finally
        {
            if (observerWriter != null)
                NetworkWriterPool.Return(observerWriter);
            if (selfWriter != null)
                NetworkWriterPool.Return(selfWriter);
        }

        if (!skipJump && !player.IsDead)
            player.Position += Vector3.up * 0.25f;
    }

    private static NetworkWriterPooled BuildRoleSyncPacket(
        Player player,
        RoleTypeId targetRole,
        PlayerRoleBase targetRoleBase,
        PlayerRoleBase currentRoleBase,
        byte unitId,
        bool isReceiverOwner,
        RoleSpawnFlags selfSpawnFlags)
    {
        NetworkWriterPooled writer = NetworkWriterPool.Get();
        writer.WriteUShort(NetworkMessageId<RoleSyncInfo>.Id);
        writer.WriteUInt(player.NetId);
        writer.WriteRoleType(targetRole);

        // SCP:SL 15.0: PlayerRoleBase.Serialize は isReceiverOwner == true のときだけ
        // ServerSpawnFlags（RoleSpawnFlags.ShowIntroScreen 等）を 1 byte 書き込む。
        if (isReceiverOwner)
            writer.WriteByte((byte)selfSpawnFlags);

        // IPublicSpawnDataWriter 互換シリアライズ（各ロールの継承順に準拠）
        if (targetRoleBase is HumanRole { UsesUnitNames: true })
            writer.WriteByte(unitId);

        if (targetRoleBase is ZombieRole)
        {
            ushort clampedMaxHp = (ushort)Mathf.Clamp(Mathf.CeilToInt(player.MaxHealth), 0, ushort.MaxValue);
            writer.WriteUShort(clampedMaxHp);
            writer.WriteBool(false); // 確認ダイアログは出さない
        }

        if (targetRoleBase is Scp1507Role)
            writer.WriteByte((byte)player.Role.SpawnReason);

        if (targetRoleBase is FpcStandardRoleBase)
        {
            ushort syncH = 0;
            if (currentRoleBase is FpcStandardRoleBase currentFpc)
                currentFpc.FpcModule.MouseLook.GetSyncValues(0, out syncH, out _);

            writer.WriteRelativePosition(player.RelativePosition);
            writer.WriteUShort(syncH);
        }

        // IPrivateSpawnDataWriter（本人受信時のみ）
        if (isReceiverOwner && targetRoleBase is SpectatorRole)
            writer.WriteSpawnReason(SpectatorSpawnReason.None);

        return writer;
    }

    private static bool CanReceiveRoleSync(Player? recipient)
    {
        if (recipient == null || !recipient.IsSafePlayer())
            return false;

        ReferenceHub hub = recipient.ReferenceHub;
        if (hub == null || hub.isLocalPlayer || hub.IsDummy)
            return false;

        if (hub.Mode != ClientInstanceMode.ReadyClient)
            return false;

        return hub.connectionToClient is { isReady: true };
    }
}
