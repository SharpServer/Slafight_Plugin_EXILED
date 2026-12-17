using System;
using System.Collections.Generic;
using Exiled.API.Enums;
using Exiled.API.Features.Doors;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomItems.Weapons;
using Slafight_Plugin_EXILED.CustomTeams;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomRoles.Neutrals.ClassD;

/// <summary>
/// SCP-173 収容室付近の清掃に駆り出されていた用務員（Dクラス枠）です。
/// </summary>
public sealed class Janitor : CustomRole
{
    public override string Name => "用務員";
    public override string Description => "SCP-173 収容室の清掃を命じられていた作業員。\n訓練用グレネードの爆風は汚物の掃除にも使える。用務員カードを手に脱出を目指せ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<ClassDTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.ClassD;
    public override float? MaxHealth => 100f;

    public override Vector3? SpawnPosition => Resolve173ConnectorPosition();

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardJanitor,
        ItemType.Flashlight,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(FakeGrenade),
        typeof(FakeGrenade),
        typeof(FakeGrenade),
        typeof(FakeGrenade),
        typeof(FakeGrenade),
        typeof(FakeGrenade),
    ];

    internal static Vector3? Resolve173ConnectorPosition()
    {
        Door connector = Door.Get(DoorType.Scp173Connector);
        return connector != null ? connector.Position + Vector3.up * 0.35f : null;
    }
}
