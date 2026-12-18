using System.Collections.Generic;
using System.Linq;
using System;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomItems.Epsilon11;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.CustomRoles.FoundationForces.MTFs.Epsilon11;

public class NtfCaptain : CustomRole
{
    public override string Name => "Nine-tailed Fox Captain";

    public override string Description => "FOXHOUNDで目標地点を指示し、MCB3で経路を確保せよ。";
    public override string CustomInfo => Name;
    public override CustomTeam Team => CustomTeam.Get<FoundationTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.NtfCaptain;
    public override float? MaxHealth => 100f;
    public override int ForceRolePower => 5;
    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardMTFCaptain,
        ItemType.GunFRMG0,
        ItemType.GrenadeHE,
        ItemType.Radio,
        ItemType.ArmorHeavy
    ];
    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(MediHolder),
        typeof(MCB3),
        typeof(Foxhound)
    ];
    public override IReadOnlyDictionary<ItemType, ushort> Ammo =>
        new Dictionary<ItemType, ushort>
        {
            [ItemType.Ammo9x19] = 40,
            [ItemType.Ammo556x45] = 160,
        };
    
    protected override void OnSpawned()
    {
        if (Player.GetCustomItems<MediHolder>().FirstOrDefault() is { } holder)
        {
            holder.AddStartingContents(ItemType.Medkit);
            holder.AddStartingCustomContents(typeof(SerumC));
        }
        base.OnSpawned();
    }
}
