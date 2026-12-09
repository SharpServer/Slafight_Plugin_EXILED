using System.Collections.Generic;
using InventorySystem.Items;
using InventorySystem.Items.Firearms.Attachments;
using LabApi.Events.Arguments.PlayerEvents;
using PlayerStatsSystem;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Enums;

namespace Slafight_Plugin_EXILED.CustomItems.Weapons;

/// <summary>
/// カオス狙撃手 (Chaos Sniper) が携行する高貫通・消音マークスマンライフルです。
/// </summary>
public sealed class GunSL8 : CustomFirearm
{
    private static readonly IReadOnlyList<AttachmentName> FixedAttachments =
    [
        AttachmentName.ScopeSight,
        AttachmentName.SoundSuppressor,
    ];

    public override string Name => "SL-8 DMR";
    public override string Description =>
        "高貫通・消音仕様に改造されたマークスマンライフル。\n装弾数は 5 発と少ないが、ヘッドショットで致命傷を与える。";
    public override ItemType BaseType => ItemType.GunFRMG0;
    public override Rarity Rarity => Rarity.Epic;

    protected override float? Damage => 36f;
    protected override float? Penetration => 0.75f;
    protected override int? MagazineCapacity => 5;
    protected override bool AttachmentsModifyCapacity => false;
    protected override IReadOnlyList<AttachmentName> Attachments => FixedAttachments;
    protected override bool AllowAttachmentChanges => false;

    protected override void OnHurtingPlayer(PlayerHurtingEventArgs ev)
    {
        if (ev.DamageHandler is StandardDamageHandler { Hitbox: HitboxType.Headshot } standard)
            standard.Damage += 20f;

        base.OnHurtingPlayer(ev);
    }
}
