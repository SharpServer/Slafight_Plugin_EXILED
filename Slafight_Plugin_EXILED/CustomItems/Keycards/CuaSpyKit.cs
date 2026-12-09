using Exiled.API.Enums;
using Exiled.API.Extensions;
using Exiled.API.Features;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerRoles;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

/// <summary>
/// カオス潜入諜報員 (Chaos Undercover Agent) が持つ偽装用スパイキットです。
/// カードを調べる (Inspect) ことで外見を 科学者 / 施設警備員 / カオス本来の姿 へ切り替えられます。
/// </summary>
public sealed class CuaSpyKit : CustomKeycard
{
    private const float SwitchCooldownSeconds = 12f;

    private static readonly RoleTypeId[] DisguiseCycle =
    [
        RoleTypeId.FacilityGuard,
        RoleTypeId.Scientist,
        RoleTypeId.ChaosConscript,
    ];

    private int disguiseIndex;
    private float nextSwitchAt;

    public override string Name => "C.U.A Spy Kit";
    public override string Description =>
        "潜入工作員用の偽装カード。\nカードを確認（Inspect）すると外見を 警備員 / 科学者 / カオス へ切り替えられる。";
    public override Rarity Rarity => Rarity.Rare;

    protected override CustomKeycardType KeycardType => CustomKeycardType.Site02;
    protected override string Label => "SITE-02 STAFF";
    protected override Color32? LabelColor => new(230, 235, 240, 255);
    protected override Color32? TintColor => new(76, 94, 108, 255);
    protected override Color32? PermissionsColor => new(160, 210, 255, 255);
    protected override KeycardPermissions Permissions =>
        KeycardPermissions.Checkpoints |
        KeycardPermissions.ArmoryLevelOne |
        KeycardPermissions.ContainmentLevelOne |
        KeycardPermissions.ContainmentLevelTwo |
        KeycardPermissions.Intercom;

    protected override void OnTrackingStopped()
    {
        disguiseIndex = 0;
        nextSwitchAt = 0f;
        base.OnTrackingStopped();
    }

    protected override void OnKeycardInspected(PlayerInspectedKeycardEventArgs ev)
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer())
            return;

        if (Time.time < nextSwitchAt)
        {
            float remain = Mathf.Ceil(nextSwitchAt - Time.time);
            owner.ShowHint($"<size=22><color=#ffaa66>偽装装置クールダウン中 (残り {remain:0} 秒)</color></size>", 2f);
            return;
        }

        disguiseIndex = (disguiseIndex + 1) % DisguiseCycle.Length;
        RoleTypeId targetAppearance = DisguiseCycle[disguiseIndex];
        nextSwitchAt = Time.time + SwitchCooldownSeconds;

        owner.ChangeAppearance(targetAppearance);
        string label = targetAppearance switch
        {
            RoleTypeId.FacilityGuard => "施設警備員",
            RoleTypeId.Scientist => "科学者",
            _ => "カオス・インサージェンシー (素顔)",
        };
        owner.ShowHint($"<size=23><color=#88ffaa>偽装切替: {label}</color></size>", 3f);

        base.OnKeycardInspected(ev);
    }
}
