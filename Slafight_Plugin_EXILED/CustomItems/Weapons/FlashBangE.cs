using Exiled.API.Features.Items;
using Exiled.Events.EventArgs.Map;
using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.CustomTeams;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using MapHandlers = Exiled.Events.Handlers.Map;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// SCP 陣営にだけ閃光が効く短信管のフラッシュバンです。
/// </summary>
public sealed class FlashBangE : CustomItem
{
    private const float FuseTime = 0.5f;

    private ushort thrownProjectileSerial;

    public override string Name => "Flashbang-E";
    public override string Description => "SCPオブジェクトにのみ当たるように改良されたフラッシュバン。";
    public override ItemType BaseType => ItemType.GrenadeFlash;
    public override Rarity Rarity => Rarity.Uncommon;

    // master では拾得・投棄時にグレネード上限を ±1 していた。現行はカテゴリ上限の対象外にする。
    public override bool IgnoreCategoryLimits => true;

    protected override string PickupSchematicName => "E11_FLASH_E";
    protected override bool UseSchematicPickupProxy => true;
    protected override bool UseSchematicPickupInteractable => true;
    protected override bool ForcePickupUprightOnLanding => true;
    protected override Vector3 PickupSchematicOffset => Vector3.up * 0.084f;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.green;

    protected override void RegisterEvents()
    {
        MapHandlers.ExplodingGrenade += OnExploding;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        MapHandlers.ExplodingGrenade -= OnExploding;
        base.UnregisterEvents();
    }

    protected override void OnTrackingStopped()
    {
        thrownProjectileSerial = 0;
        base.OnTrackingStopped();
    }

    protected override void OnProjectileThrowStarting(PlayerThrowingProjectileEventArgs ev)
    {
        if (Exiled.API.Features.Items.Item.Get(ev.ThrowableItem.Serial) is FlashGrenade grenade)
            grenade.FuseTime = FuseTime;
    }

    protected override void OnProjectileThrown(PlayerThrewProjectileEventArgs ev)
    {
        thrownProjectileSerial = ev.Projectile?.Serial ?? Serial;
    }

    private void OnExploding(ExplodingGrenadeEventArgs ev)
    {
        if (ev.Projectile == null)
            return;

        ushort projectileSerial = ev.Projectile.Serial;
        if (!Check(projectileSerial) && (thrownProjectileSerial == 0 || projectileSerial != thrownProjectileSerial))
            return;

        // 人間ベースのカスタム SCP にも効くよう、陣営で判定する。
        ev.TargetsToAffect.RemoveWhere(player => !player.IsSafePlayer() || !player.IsInTeam<ScpTeam>());
    }
}
