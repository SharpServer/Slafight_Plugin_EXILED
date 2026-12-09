using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.Neutrals.Scientists;

/// <summary>
/// 下層または中層の区画管理を担うゾーンマネージャーです。
/// </summary>
public sealed class ZoneManager : CustomRole
{
    public override string Name => "Zone Manager";
    public override string Description => "施設の区画管理を担当する管理職研究員。\nゾーン管理カードとナビゲーターを活用し、生存者を誘導せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScientistTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scientist;
    public override float? MaxHealth => 100f;

    public override Vector3? SpawnPosition => ResolveSpawnPosition();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardZoneManager,
        ItemType.Medkit,
        ItemType.Radio,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(SNAV300),
    ];

    private static Vector3? ResolveSpawnPosition()
    {
        RoomType chosen = UnityEngine.Random.value < 0.5f ? RoomType.LczCafe : RoomType.HczHid;
        return Room.Get(chosen)?.WorldPosition(Vector3.up);
    }
}
