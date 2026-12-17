using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomMaps.Features.Entities;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using PlayerHandlers = Exiled.Events.Handlers.Player;

namespace Slafight_Plugin_EXILED.CustomItems.SCPs;

/// <summary>
/// SCP-513（カウベル）。鳴らす（コイン使用）と使用者が SCP-513-1 のストーキング対象となり、本体は HCZ のどこかへ再配置されます。
/// </summary>
public sealed class Scp513Item : CustomItem
{
    public override string Name => "SCP-513";
    public override string Description => "???";
    public override ItemType BaseType => ItemType.Coin;
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.gray;
    protected override string PickupSchematicName => "SCP513ItemModel";

    protected override void RegisterEvents()
    {
        PlayerHandlers.FlippingCoin += OnFlippingCoin;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        PlayerHandlers.FlippingCoin -= OnFlippingCoin;
        base.UnregisterEvents();
    }

    private void OnFlippingCoin(FlippingCoinEventArgs ev)
    {
        if (ev?.Player == null || !ev.Player.IsSafePlayer() || !Check(ev.Player))
            return;

        Scp513Handler.AddTarget(ev.Player);
        ev.Player.ShowHint("<size=25>何か視線を感じる気がする...</size>", 5f);

        Room? room = Room.Random(ZoneType.HeavyContainment);
        Vector3 spawnPos = room != null
            ? room.WorldPosition(Vector3.up * 0.25f)
            : ev.Player.Position + Vector3.up * 0.25f;

        Spawn<Scp513Item>(spawnPos);
        Destroy();
    }
}
