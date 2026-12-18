using Exiled.API.Enums;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// 補給責任者 (Supply Manager) に支給される武装・補給区画向けキーカードです。
/// </summary>
public sealed class KeycardSupplyManager : CustomKeycard
{
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(1f, 0.7f, 0.2f);

    public override string Name => "Supply Manager Keycard";
    public override string Description => "レベル2までの武器庫・チェックポイント・ゲート・インターコムへのアクセス権限を持つ補給責任者用キーカード。";

    protected override CustomKeycardType KeycardType => CustomKeycardType.Management;
    protected override string Label => "SUPPLY MANAGER";
    protected override Color32? LabelColor => new(255, 255, 255, 255);
    protected override Color32? TintColor => new(196, 132, 34, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);
    protected override KeycardPermissions Permissions =>
        KeycardPermissions.ArmoryLevelOne |
        KeycardPermissions.ArmoryLevelTwo |
        KeycardPermissions.Checkpoints |
        KeycardPermissions.ExitGates |
        KeycardPermissions.Intercom;
}
