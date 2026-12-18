using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// 保安部長 (Security Chief) に支給される上位保安権限キーカードです。
/// </summary>
public sealed class KeycardSecurityChief : CustomKeycard
{
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.35f, 0.65f, 1f);

    public override string Name => "Security Chief Keycard";
    public override string Description => "施設警備部門の最上位権限を付与されたキーカード。";

    protected override CustomKeycardType KeycardType => CustomKeycardType.MetalCase;
    protected override string Label => "SECURITY CHIEF";
    protected override Color32? LabelColor => new(235, 245, 255, 255);
    protected override Color32? TintColor => new(56, 98, 134, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions =>
        KeycardPermissions.ContainmentLevelOne |
        KeycardPermissions.ContainmentLevelTwo |
        KeycardPermissions.ArmoryLevelOne |
        KeycardPermissions.ArmoryLevelTwo |
        KeycardPermissions.ArmoryLevelThree |
        KeycardPermissions.Checkpoints |
        KeycardPermissions.Intercom |
        KeycardPermissions.ExitGates;
}
