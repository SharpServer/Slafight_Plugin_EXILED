using System.Linq;
using Exiled.API.Enums;
using Exiled.Events.EventArgs.Player;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Keycards;

public sealed class KeycardHimself : CustomKeycard
{
    public override string Name => "なぞのキーカード";
    public override string Description => "死体が持っていたと思われるなぞのキーカード\n" +
                                          "<color=yellow>独自の認証チップが埋め込まれている・・・？</color>";

    protected override CustomKeycardType KeycardType => CustomKeycardType.Site02;
    protected override string Label => "HEAD RESEARCHER";
    protected override Color32? LabelColor => new(238, 246, 255, 255);
    protected override string HolderName => "Hrs. Redheart";
    protected override Color32? TintColor => new(255, 0, 0, 255);
    protected override Color32? PermissionsColor => new(0, 0, 0, 255);

    protected override KeycardPermissions Permissions =>
        KeycardPermissions.ContainmentLevelOne |
        KeycardPermissions.ContainmentLevelTwo |
        KeycardPermissions.ContainmentLevelThree |
        KeycardPermissions.ArmoryLevelOne |
        KeycardPermissions.Checkpoints |
        KeycardPermissions.Intercom;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.45f, 0.65f, 1f);

    protected override void RegisterEvents()
    {
        PlayerHandlers.UnlockingGenerator += OnUnlockingGenerator;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.UnlockingGenerator -= OnUnlockingGenerator;
        base.UnregisterEvents();
    }

    private void OnUnlockingGenerator(UnlockingGeneratorEventArgs ev)
    {
        if (ev.Player == null)
            return;

        if (Check(ev.Player) || ev.Player.Items.Any(Check))
            ev.IsAllowed = true;
    }
}
