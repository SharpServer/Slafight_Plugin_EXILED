using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Roles;
using InventorySystem.Items;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

/// <summary>
/// 管理者向けに透明化の ON/OFF を安全に切り替える光学迷彩ジェネレーターです。
/// </summary>
public sealed class CloakGenerator : CustomUsableItem
{
    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => Color.cyan;

    public override string Name => "光学迷彩ジェネレーター";
    public override string Description => "使用すると自分の透明化状態（ON / OFF）を切り替えます。";
    public override ItemType BaseType => ItemType.SCP268;
    protected override bool SuppressVanillaEffects => true;

    protected override void OnCustomUse()
    {
        Player owner = Owner;
        if (!owner.IsSafePlayer())
            return;

        bool currentlyInvisible = owner.Role is FpcRole { IsInvisible: true } || owner.IsEffectActive<CustomPlayerEffects.Invisible>();
        bool nextState = !currentlyInvisible;

        PlayerVisibilitySyncProvider.SetInvisible(owner, nextState);
        if (nextState)
            owner.EnableEffect(EffectType.Invisible, 1, 0f);
        else
            owner.DisableEffect(EffectType.Invisible);

        string label = nextState
            ? "<color=#88ff88>透明化 ON</color>"
            : "<color=#ffbb66>透明化 OFF</color>";
        owner.ShowHint($"<size=24>光学迷彩: {label}</size>", 2.5f);
    }
}
