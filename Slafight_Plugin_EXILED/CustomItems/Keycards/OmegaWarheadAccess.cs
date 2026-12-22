using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// OMEGA WARHEAD サイロの入室および認証スロット挿入に使用するアクセスパスです。
/// </summary>
public sealed class OmegaWarheadAccess : CustomKeycard
{
    public override string Name => "OMEGA WARHEAD アクセスパス";
    public override string Description =>
        "<color=#1E5BFF>OMEGA WARHEAD</color> サイロの入室および起爆認証スロットに使用するアクセスパス。隊長級以上のキーカードの代わりになる。\n" +
        "起爆許可には2名の職員による同時認証が必要です。";

    protected override CustomKeycardType KeycardType => CustomKeycardType.Management;
    protected override string Label => "OMEGA WARHEAD";
    protected override Color32? LabelColor => new(235, 244, 255, 255);
    protected override Color32? TintColor => new(30, 91, 255, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions => KeycardPermissions.ContainmentLevelThree;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(30f / 255f, 91f / 255f, 1f);
}
