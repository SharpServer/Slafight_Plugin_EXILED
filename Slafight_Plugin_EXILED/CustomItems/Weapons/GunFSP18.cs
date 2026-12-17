using System.Collections.Generic;
using InventorySystem.Items;
using InventorySystem.Items.Firearms.Attachments;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// 保安部長・警備幹部向けに調整された FSP-9 改良型サブマシンガンです。
/// </summary>
public sealed class GunFSP18 : CustomFirearm
{
    private static readonly IReadOnlyList<AttachmentName> DefaultAttachments =
    [
        AttachmentName.HoloSight,
        AttachmentName.Laser,
        AttachmentName.AmmoCounter,
        AttachmentName.MuzzleBrake,
        AttachmentName.RetractedStock,
    ];

    public override string Name => "FSP-18";
    public override string Description => "FSP-9 を基盤に高貫通・大容量化した保安幹部用サブマシンガン。";
    public override ItemType BaseType => ItemType.GunFSP9;
    public override Rarity Rarity => Rarity.Uncommon;

    protected override float? Damage => 22f;
    protected override float? Penetration => 0.25f;
    protected override int? MagazineCapacity => 36;
    protected override IReadOnlyList<AttachmentName> Attachments => DefaultAttachments;
}
