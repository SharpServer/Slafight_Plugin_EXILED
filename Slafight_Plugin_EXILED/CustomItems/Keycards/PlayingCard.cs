using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

public sealed class PlayingCard : CustomKeycard
{
    public override string Name => "Playing Card";
    public override string Description => "ただのトランプ。何にも使えない";

    protected override string Label => "Playing Card";
    protected override Color32? LabelColor => new(255, 255, 255, 255);
    protected override string HolderName => "Role. Joker";
    protected override Color32? TintColor => new(0, 0, 0, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions => KeycardPermissions.None;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.white;
}
