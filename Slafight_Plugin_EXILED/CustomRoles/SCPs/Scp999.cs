using System.Collections.Generic;
using System.Linq;
using CustomPlayerEffects;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomRoles.SCPs;

/// <summary>
/// 全陣営に対して中立で、勝敗条件に影響しないフレンドリーな異常実体 SCP-999 です。
/// </summary>
public sealed class Scp999 : CustomRole
{
    private const float HealAuraRadius = 2.5f;
    private const float HealAuraAmount = 4f;
    private const string SpawnPointTag = "Scp999SpawnPoint";

    /// <summary>
    /// LczCafe のローカル座標系で見たスポーン時の向き (度)。0 で部屋の +Z 方向を向きます。
    /// </summary>
    private const float SpawnYawInRoom = 0f;

    public override string Name => "SCP-999";
    public override string Description =>
        "くすぐりオバケ。全員とたわむれよう！\n" +
        "※勝敗には影響しません。近づいた相手を少しずつ癒やします。";
    protected override float HintDuration => 8f;
    public override string Objective => "みんなと仲良く遊び、施設に癒やしを与えよう！";
    public override string CustomInfo => "SCP-999";
    public override string HudLabel => $"<color={ServerColors.Pumpkin}>SCP-999</color>";
    // OthersTeam は Victory=null のため、SCP-999 が生存していても勝敗を妨げない。
    public override CustomTeam Team => CustomTeam.Get<OthersTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Tutorial;
    public override IReadOnlyCollection<ItemCategory> BlockedPickupCategories => [ItemCategory.Firearm];
    public override float? MaxHealth => 999f;
    public override Vector3? Scale => new(0.35f, 0.2f, 0.35f);
    public override string DeathSchematic => "Scp999Model";
    public override Vector3? SpawnPosition =>
        CustomTriggerPoint.GetAll().FirstOrDefault(x => x.Tag is SpawnPointTag)?.Position
        ?? Room.Get(RoomType.LczCafe)?.WorldPosition(Vector3.up);
    // 部屋の生成向きはシードごとに変わるため、部屋の回転に相対的な向きを合成する。
    public override Quaternion? SpawnRotation =>
        Room.Get(RoomType.LczCafe) is { } room
            ? room.Rotation * Quaternion.Euler(0f, SpawnYawInRoom, 0f)
            : null;
    public override IReadOnlyList<RoleEffect> Effects =>
    [
        RoleEffect.Of<Fade>(255),
    ];

    protected override void RegisterEvents()
    {
        PlayerHandlers.Dying += OnDying;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Dying -= OnDying;
        base.UnregisterEvents();
    }

    protected override void OnSpawned()
    {
        Player.ClearInventory();

        Player.Wear("Scp999Model", new WearOptions
        {
            Slot = "scp999-model",
            Offset = new (0f, 0f, 0.05f),
            ReplaceBody = true,
            Hitboxes = [new WearHitboxOptions()],
        });

        Scope.RunLoop(2f, HealNearbyPlayers);
    }

    private void HealNearbyPlayers(Player self)
    {
        if (!Check(self) || !self.IsAlive)
            return;

        Vector3 origin = self.Position;
        foreach (Player target in Player.List)
        {
            if (!target.IsSafePlayer() || !target.IsAlive || target == self)
                continue;

            if (Vector3.Distance(origin, target.Position) > HealAuraRadius)
                continue;

            if (target.Health < target.MaxHealth)
                target.Heal(HealAuraAmount);
        }
    }

    private void OnDying(DyingEventArgs ev)
    {
        if (!ev.IsAllowed || !IsMine(ev.Player))
            return;

        CassieHelper.AnnounceTermination(ev, "SCP 9 9 9", $"<color={ServerColors.Pumpkin}>SCP-999</color>", true);
    }
}
