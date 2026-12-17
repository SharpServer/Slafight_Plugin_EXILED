using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

public sealed class MasterCard : CustomKeycard
{
    public override string Name => "MasterCard";
    public override string Description => "ただのMasterCard。何にも使えない";

    protected override CustomKeycardType KeycardType => CustomKeycardType.Site02;
    protected override string Label => "MasterCard";
    protected override Color32? LabelColor => new(255, 255, 255, 255);
    protected override string HolderName => "MasterCard";
    protected override Color32? TintColor => new(0, 56, 170, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions => KeycardPermissions.None;
    protected override string SerialNumber => "1234567890";

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.blue;
}
