using System;
using Exiled.API.Enums;
using Exiled.API.Features.Items;
using Exiled.API.Features;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Epsilon11;

public sealed class Relay : FieldDevice
{
    public override string Name => "RELAY";
    protected override float HalfHeight => 0.105f;
    public override string Description => "足元に弾薬箱を設置。銃を手に調べると対応弾を補給する。合計5回。";
    protected override string PickupSchematicName => "E11_RELAY_CASE";
    protected override int Charges => 1;
    protected override Color PickupLightColor => new(1f, 0.75f, 0.19f);

    protected override bool Activate(Player player)
    {
        Quaternion rotation = Facing(player);
        Vector3 origin = player.Position + rotation * Vector3.forward * 0.85f;
        if (Physics.Linecast(player.Position, origin, WorldMask, QueryTriggerInteraction.Ignore) ||
            !Physics.Raycast(origin, Vector3.down, out RaycastHit floor, 2f, WorldMask, QueryTriggerInteraction.Ignore) ||
            floor.normal.y < 0.8f)
        {
            Notice(player, "前方に平らな床が必要です");
            return false;
        }
        var crate = new AmmoCrate { IsSaveable = false, Position = floor.point + Vector3.up * 0.196f, Rotation = rotation };
        crate.Create();
        if (crate.Schematic == null || !crate.HasInteractables)
        {
            crate.Destroy();
            return false;
        }
        RoundScope.Current.OnEnd(crate.Destroy);
        Notice(player, "設置完了  •  銃を手に調べて補給");
        return true;
    }

    private sealed class AmmoCrate : ObjectPrefab
    {
        protected override string SchematicName => "E11_RELAY";
        protected override float SetupDelay => 0f;
        private int remaining = 5;
        private InteractableHandle control;

        protected override void OnSetup()
        {
            if (Schematic == null) return;
            control = AddInteractable(0.7f, Vector3.up * 0.105f, new Vector3(0.78f, 0.63f, 0.54f));
            control.Interacted += Supply;
        }

        protected override void OnDestroy() => Unsubscribe();
        protected override void OnRoundRestarting() => Unsubscribe();

        private void Unsubscribe()
        {
            if (control != null) control.Interacted -= Supply;
            control = null;
        }

        private void Supply(Player player, PlayerSearchedToyEventArgs ev)
        {
            if (remaining == 0 || !player.IsSafePlayer() || !player.IsAlive || player.IsCuffed ||
                (player.Position - Position).sqrMagnitude > 9f) return;
            if (player.CurrentItem is not Firearm gun || gun.AmmoType is AmmoType.None or AmmoType.Custom)
            {
                player.ShowHint("RELAY  •  補給する銃を手に持ってください", 2f);
                return;
            }
            AmmoType type = gun.AmmoType;
            int before = player.GetAmmo(type);
            int amount = Math.Min(type is AmmoType.Ammo12Gauge or AmmoType.Ammo44Cal ? 12 : 40,
                player.GetAmmoLimit(type, false) - before);
            if (amount > 0) player.AddAmmo(type, (ushort)amount);
            int supplied = player.GetAmmo(type) - before;
            if (supplied <= 0)
            {
                player.ShowHint("RELAY  •  弾薬をこれ以上持てません", 2f);
                return;
            }
            remaining--;
            player.ShowHint($"RELAY  •  +{supplied} 発  /  残り {remaining} 回", 2f);
            if (remaining == 0) Destroy();
        }
    }
}
