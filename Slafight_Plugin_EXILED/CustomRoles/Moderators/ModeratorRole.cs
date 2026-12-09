using System;
using System.Collections.Generic;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomRoles.Moderators;

/// <summary>
/// 表立って対応・裁定を行う公開モデレーターロールです。
/// </summary>
public sealed class ModeratorRole : CustomRole
{
    private string previousDisplayName;
    private bool hadNoclipPermitted;

    public override string Name => "Moderator";
    public override string Description => "サーバー秩序を維持する公開モデレーター。\nGodMode / Bypass / Noclip および Moderator Utility を使用できます。";
    public override string CustomInfo => "<color=#c0c0c0>[MODERATOR]</color>";
    public override CustomTeam Team => CustomTeam.Get<ModeratorsTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Tutorial;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardO5,
        ItemType.Flashlight,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(ModeratorUtil),
        typeof(CloakGenerator),
    ];

    protected override void OnSpawned()
    {
        previousDisplayName = Player.DisplayNickname;
        hadNoclipPermitted = Player.IsNoclipPermitted;

        Player.IsGodModeEnabled = true;
        Player.IsBypassModeEnabled = true;
        Player.IsNoclipPermitted = true;
        Player.DisplayNickname = $"[MOD] {Player.Nickname}";
        SpecificFlagsManager.TryAddFlag(Player, SpecificFlagType.RPNameDisabled);
    }

    protected override void OnRemoved()
    {
        if (!Player.IsSafePlayer())
            return;

        Player.IsGodModeEnabled = false;
        Player.IsBypassModeEnabled = false;
        Player.IsNoclipPermitted = hadNoclipPermitted;
        Player.DisplayNickname = previousDisplayName;
        PlayerVisibilitySyncProvider.SetInvisible(Player, false);
        SpecificFlagsManager.TryRemoveFlag(Player, SpecificFlagType.RPNameDisabled);
    }
}
