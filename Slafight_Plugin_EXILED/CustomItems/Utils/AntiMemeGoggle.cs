using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.CustomRoles.SCPs;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// 機動部隊 Eta-10 "See No Evil" に支給される対反ミーム保護ゴーグルです。
/// 装着中は反ミーム攻撃を無効化し、第五教会および SCP-3005 への与ダメージを 1.1 倍に強化します。
/// </summary>
public sealed class AntiMemeGoggle : CustomNvg
{
    private const float FifthistDamageMultiplier = 1.1f;

    public override string Name => "対反ミーム・フィルターゴーグル";
    public override string Description =>
        "装着している間、反ミーム影響を遮断し、第五教会および SCP-3005 への与ダメージを強化する。";
    public override Rarity Rarity => Rarity.Epic;

    protected override float DrainPerSecond => 0f;
    protected override Color LightColor => new(0.84f, 0.58f, 0.92f);
    protected override float LightRange => 18f;
    protected override float LightIntensity => 0.85f;
    protected override byte NightVisionMaxIntensity => 90;
    protected override byte NightVisionMinIntensity => 90;
    protected override bool UseBlackout => false;
    protected override float EquipDuration => 1.8f;
    protected override float RemoveDuration => 1.0f;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.magenta;

    protected override void RegisterEvents()
    {
        PlayerHandlers.Hurting += OnHurting;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.Hurting -= OnHurting;
        base.UnregisterEvents();
    }

    protected override void OnActivated(Player owner)
    {
        if (owner.IsSafePlayer())
            SpecificFlagsManager.TryAddFlag(owner, SpecificFlagType.AntiMemeEffectDisabled);
    }

    protected override void OnDeactivated(Player? owner)
    {
        if (owner.IsSafePlayer())
            SpecificFlagsManager.TryRemoveFlag(owner, SpecificFlagType.AntiMemeEffectDisabled);
    }

    private void OnHurting(HurtingEventArgs ev)
    {
        if (!IsActive || !ev.IsAllowed || ev.Attacker is null || ev.Player is null)
            return;

        if (!ReferenceEquals(ev.Attacker, Owner))
            return;

        if (ev.Player.IsInTeam<FifthistTeam>() || CustomRole.Is<Scp3005>(ev.Player))
            ev.Amount *= FifthistDamageMultiplier;
    }
}
