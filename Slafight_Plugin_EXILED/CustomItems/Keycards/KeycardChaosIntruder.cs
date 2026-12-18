using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// カオス先遣侵入班 (Chaos Intruder) が携行するハッキングキーカードです。
/// </summary>
public sealed class KeycardChaosIntruder : CustomKeycard
{
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.15f, 0.8f, 0.3f);

    public override string Name => "Chaos Intruder Keycard";
    public override string Description => "施設ゲート・チェックポイント・武器庫を突破するための先遣侵入用キーカード。";

    protected override CustomKeycardType KeycardType => CustomKeycardType.MetalCase;
    protected override string Label => "CI INTRUDER";
    protected override Color32? LabelColor => new(215, 255, 215, 255);
    protected override Color32? TintColor => new(24, 96, 40, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions =>
        KeycardPermissions.Checkpoints |
        KeycardPermissions.ExitGates |
        KeycardPermissions.ArmoryLevelOne |
        KeycardPermissions.ArmoryLevelTwo |
        KeycardPermissions.ContainmentLevelOne |
        KeycardPermissions.ContainmentLevelTwo;
}
