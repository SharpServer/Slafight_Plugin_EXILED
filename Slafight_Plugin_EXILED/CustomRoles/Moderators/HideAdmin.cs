using System;
using System.Collections.Generic;
using CustomPlayerEffects;
using Exiled.API.Enums;
using InventorySystem.Items;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomItems.Utils;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.CustomRoles.Moderators;

/// <summary>
/// 透明化・観戦不可・暗視状態で不正監視を行う隠密管理者ロールです。
/// </summary>
public sealed class HideAdmin : CustomRole
{
    private bool hadNoclipPermitted;

    public override string Name => "Hide Admin";
    public override string Description => "完全隠密でサーバー内を監視する管理者ロール。\n透明化・観戦除外・暗視が自動で適用されます。";
    public override string CustomInfo => "<color=#88ccff>[HIDE ADMIN]</color>";
    public override CustomTeam Team => CustomTeam.Get<ModeratorsTeam>();
    public override RoleTypeId BaseRole => RoleTypeId.Tutorial;

    public override IReadOnlyList<ItemType> Items =>
    [
        ItemType.KeycardO5,
    ];

    public override IReadOnlyList<Type> CustomItems =>
    [
        typeof(ModeratorUtil),
        typeof(CloakGenerator),
    ];

    public override IReadOnlyList<RoleEffect> Effects =>
    [
        RoleEffect.Of<Invisible>(1),
        RoleEffect.Of<NightVision>(200),
    ];

    protected override void OnSpawned()
    {
        hadNoclipPermitted = Player.IsNoclipPermitted;

        Player.IsGodModeEnabled = true;
        Player.IsBypassModeEnabled = true;
        Player.IsNoclipPermitted = true;
        Player.IsSpectatable = false;
        PlayerVisibilitySyncProvider.SetInvisible(Player, true);
        SpecificFlagsManager.TryAddFlag(Player, SpecificFlagType.RPNameDisabled);
    }

    protected override void OnRemoved()
    {
        if (!Player.IsSafePlayer())
            return;

        Player.IsGodModeEnabled = false;
        Player.IsBypassModeEnabled = false;
        Player.IsNoclipPermitted = hadNoclipPermitted;
        Player.IsSpectatable = true;
        PlayerVisibilitySyncProvider.SetInvisible(Player, false);
        Player.DisableEffect(EffectType.Invisible);
        Player.DisableEffect(EffectType.NightVision);
        SpecificFlagsManager.TryRemoveFlag(Player, SpecificFlagType.RPNameDisabled);
    }
}
