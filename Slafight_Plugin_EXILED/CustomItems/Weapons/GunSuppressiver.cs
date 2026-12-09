using System.Collections.Generic;
using InventorySystem.Items;
using InventorySystem.Items.Firearms.Attachments;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;
using Slafight_Plugin_EXILED.API.Structs;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// カオス通信兵・隠密要員向けに開発された特殊消音サブマシンガンです。
/// </summary>
public sealed class GunSuppressiver : CustomFirearm
{
    private static readonly IReadOnlyList<AttachmentName> FixedAttachments =
    [
        AttachmentName.DotSight,
        AttachmentName.SoundSuppressor,
        AttachmentName.AmmoCounter,
        AttachmentName.RetractedStock,
    ];

    public override string Name => "Suppressiver";
    public override string Description => "独自の静音機構を備えたカオス製消音サブマシンガン。";
    public override ItemType BaseType => ItemType.GunFSP9;
    public override Rarity Rarity => Rarity.Rare;

    protected override float? Damage => 22f;
    protected override float? Penetration => 0.25f;
    protected override int? MagazineCapacity => 36;
    protected override IReadOnlyList<AttachmentName> Attachments => FixedAttachments;
    protected override bool AllowAttachmentChanges => false;

    protected override IReadOnlyDictionary<GunSoundSelector, GunSoundOverride> GunSounds =>
        new Dictionary<GunSoundSelector, GunSoundOverride>
        {
            [GunSoundKind.Gunshot] = AudioPaths.Weapons.Suppressiver,
        };
}
