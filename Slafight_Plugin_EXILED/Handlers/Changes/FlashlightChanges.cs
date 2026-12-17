using Exiled.API.Features;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// 人間役職に懐中電灯を配ります。灯りを既に持っているか、所持品が満杯なら配りません。
/// </summary>
public sealed class FlashlightChanges : EventHandlerBase
{
    /// <summary>役職固有の所持品が揃うのを待ちます。先に配ると、その 1 枠が奪われます。</summary>
    private const float GiveDelay = 0.2f;

    /// <inheritdoc />
    public override void OnPlayerChangedRole(PlayerChangedRoleEventArgs ev)
    {
        Player player = Player.Get(ev.Player.ReferenceHub);

        // 変装などの一時的な差し替えは、新しく出現したわけではない。
        if (!player.IsSafePlayer() || RoleHold.IsSwapping(player))
            return;

        RoundScope.Current.Delay(GiveDelay, () =>
        {
            if (!player.IsSafePlayer() || !Round.InProgress || !player.IsHuman || player.IsInventoryFull ||
                player.HasItem(ItemType.Flashlight) || player.HasItem(ItemType.Lantern) ||
                player.IsInTeam<ScpTeam>() || CustomRole.Of(player) is { CanPickUpItems: false })
                return;

            player.AddItem(ItemType.Flashlight);
        });
    }
}
