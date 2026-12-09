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
/// 重度収容区画（HczStraightC）の設備保守を担当するエンジニアです。
/// </summary>
public sealed class Engineer : CustomRole
{
    public override string Name => "Engineer";
    public override string Description => "重度収容区画の保守を担当する施設エンジニア。\n工具箱と S-NAV を使い、ドアや発電機を操作しながら脱出せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ScientistTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Scientist;
    public override float? MaxHealth => 100f;

    public override Vector3? SpawnPosition =>
        Room.Get(RoomType.HczStraightC)?.WorldPosition(Vector3.up);

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardContainmentEngineer,
        ItemType.Radio,
        ItemType.Flashlight,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(Toolbox),
        typeof(SNAV300),
    ];
}
