using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// カオス下級工作員・懲罰兵向けの制限アクセスハッキングデバイスです。
/// </summary>
public sealed class KeycardConscripts : CustomKeycard
{
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.5f, 0.85f, 0.5f);

    public override string Name => "Chaos Conscript Access Device";
    public override string Description => "カオス下級兵士向けに最小限のアクセス権限のみを書き込んだ簡易ハッキングカード。";

    protected override CustomKeycardType KeycardType => CustomKeycardType.MetalCase;
    protected override string Label => "CI CONSCRIPT";
    protected override Color32? LabelColor => new(200, 255, 200, 255);
    protected override Color32? TintColor => new(32, 74, 38, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions =>
        KeycardPermissions.Checkpoints |
        KeycardPermissions.ArmoryLevelOne |
        KeycardPermissions.ContainmentLevelOne;
}
