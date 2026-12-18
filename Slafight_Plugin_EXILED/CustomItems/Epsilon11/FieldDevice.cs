using InventorySystem.Items;
using LabApi.Events.Arguments.PlayerEvents;
using Slafight_Plugin_EXILED.API.Core.Enums;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using Player = Exiled.API.Features.Player;

namespace Slafight_Plugin_EXILED.CustomItems.Epsilon11;

/// <summary>即時起動する機器。拾い直しによるシリアル変更でも消費数を維持する。</summary>
public abstract class FieldDevice : CustomUsableItem
{
    private PlayerWear held;
    private int spent;
    private float nextUse;
    protected abstract float HalfHeight { get; }
    protected override Vector3 PickupSchematicOffset => Vector3.up * HalfHeight;
    protected override string SelectedHint => Charges > 0
        ? $"<size=23>{Name}  •  残り {Charges - spent} 回\n{Description}</size>"
        : base.SelectedHint;

    protected override void OnSelected(PlayerChangedItemEventArgs ev)
    {
        RemoveModel();
        held = Owner.Wear(PickupSchematicName, new WearOptions
        {
            Slot = "E11_FieldDevice",
            Anchor = WearAnchor.LeftHand,
            OffsetIsBoneLocal = true,
            FollowAnimationRotation = false,
            Offset = new Vector3(0, 0.02f, 0.1f),
            RotationOffset = Quaternion.Euler(0f, 180f, 0f),
            Scale = PickupSchematicScale,
        });
    }

    protected override void OnDeselected(PlayerChangedItemEventArgs ev) => RemoveModel();
    protected override void OnDropCompleted(PlayerDroppedItemEventArgs ev) => RemoveModel();
    protected override void OnTrackingStopped() => RemoveModel();

    private void RemoveModel()
    {
        held?.Remove();
        held = null;
    }

    protected abstract int Charges { get; }
    protected virtual float Cooldown => 0.5f;
    public override ItemType BaseType => ItemType.Medkit;
    public override bool IgnoreCategoryLimits => true;
    protected override string PickupSchematicName => "E11_" + Name;
    protected override bool UseSchematicPickupProxy => true;
    protected override bool UseSchematicPickupInteractable => true;
    protected override bool ForcePickupUprightOnLanding => true;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.22f, 0.8f, 1f);

    protected sealed override void OnUseStarting(PlayerUsingItemEventArgs ev)
    {
        if (!ev.IsAllowed) return;
        ev.IsAllowed = false;
        Player player = Owner;
        if (!player.IsSafePlayer() || !player.IsAlive || player.CurrentItem?.Serial != Serial) return;
        if (Time.time < nextUse)
        {
            Notice(player, $"再使用まで {Mathf.CeilToInt(nextUse - Time.time)} 秒");
            return;
        }

        if (!Activate(player)) return;
        nextUse = Time.time + Cooldown;
        if (Charges > 0 && ++spent >= Charges) Destroy();
    }

    protected abstract bool Activate(Player player);
    protected void Notice(Player player, string message) =>
        player.ShowHint($"<size=23><color=#76dcff>{Name}</color>  {message}</size>", 2f);

    protected static Quaternion Facing(Player player) => Quaternion.Euler(0, player.CameraTransform.eulerAngles.y, 0);
    protected static readonly int WorldMask = LayerMask.GetMask("Default", "Door", "Glass");
}
