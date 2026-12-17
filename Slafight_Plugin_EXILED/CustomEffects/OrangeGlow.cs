using CustomPlayerEffects;
using Effects.Outlines;
using Exiled.API.Features;
using Mirror;
using PlayerRoles.FirstPersonControl;
using PlayerRoles.PlayableScps;
using RemoteAdmin.Interfaces;
using Slafight_Plugin_EXILED.API.Core.Extensions;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Core.Structs;
using Slafight_Plugin_EXILED.API.Features;
using UnityEngine;

using Light = Exiled.API.Features.Toys.Light;

namespace Slafight_Plugin_EXILED.CustomEffects;

/// <summary>
/// ハロウィンのオレンジの飴と同じく体を橙に光らせ、近くで直視した敵の目をくらませます。
/// </summary>
/// <remarks>
/// バニラの <see cref="OrangeCandy"/> はハロウィン以外では本体が読み込まない。光は同じ値のライトで、
/// 体の色は輪郭線の塗りつぶしで代わりに出す。
/// </remarks>
public sealed class OrangeGlow : CustomEffectBase, ICustomDisplayName
{
    private const string LightSlot = "orange-glow";
    private const int OutlinePriority = 100;
    private const float OutlineThickness = 10f;

    private const float FlashDistance = 4.4f;
    private const float FlashPersistence = 1.0333333f;
    private const float VisionRadius = 0.3f;
    private const float VisionRange = 60f;

    // 値はバニラの OrangeCandy のライトと、体に貼る Bright マテリアルの発光色。
    private static readonly Color LightColor = new(1f, 0.669f, 0f);
    private static readonly Color BodyColor = new(1f, 0.657f, 0f);
    private const float LightRange = 11f;

    /// <summary>光り始めてからの秒数とライトの強さ (cd) です。消えるときは同じ曲線を逆にたどる。</summary>
    private static readonly AnimationCurve LightCurve = new(
        new Keyframe(0f, 0f, 163.8f, 163.8f),
        new Keyframe(0.82f, 406.66f, 1441.5f, 1441.5f),
        new Keyframe(1f, 1000f, 2878.1f, 2878.1f));

    private static readonly float LightRampSeconds = LightCurve.keys[LightCurve.length - 1].time;

    private OutlineEffect outline;
    private PlayerWear lightWear;
    private Light light;
    private float elapsed;

    public bool CanBeDisplayed => true;
    public string DisplayName => "Orange Glow";
    public override EffectClassification Classification => EffectClassification.Positive;

    public override void Enabled()
    {
        base.Enabled();

        if (!NetworkServer.active || Player is null)
            return;

        outline = new OutlineEffect(OutlinePriority, BodyColor, OutlineThickness, 0f, false, true, null);
        Hub.TryAddOutlineEffect(outline);

        if (lightWear is { IsWorn: true })
            return;

        light = Light.Create(position: Player.Position, color: LightColor, spawn: true);
        light.Range = LightRange;
        light.Intensity = 0f;
        lightWear = Player.Wear(light, new WearOptions
        {
            Slot = LightSlot,
            ShowToWearer = true,
            IgnoreInvisibility = true,
            Visibility = viewer => !ServerSpecificUserSettings.IsAccessibilityModeEnabled(viewer),
        });
    }

    public override void Disabled()
    {
        base.Disabled();

        if (outline is not null)
            Hub.TryRemoveOutlineEffect(outline);

        outline = null;
    }

    public override void Update()
    {
        base.Update();

        if (!NetworkServer.active)
            return;

        if (IsEnabled)
            BlindOnlookers();

        UpdateLight();
    }

    private void UpdateLight()
    {
        // 役職が変わると装着物ごと外れる。
        if (lightWear is not { IsWorn: true })
        {
            lightWear = null;
            light = null;
            elapsed = 0f;
            return;
        }

        elapsed = Mathf.Clamp(elapsed + (IsEnabled ? Time.deltaTime : -Time.deltaTime), 0f, LightRampSeconds);
        float intensity = LightCurve.Evaluate(elapsed);
        if (!Mathf.Approximately(light.Intensity, intensity))
            light.Intensity = intensity;

        if (!IsEnabled && elapsed <= 0f)
        {
            lightWear.Remove();
            lightWear = null;
            light = null;
        }
    }

    /// <summary>バニラと同じく、近くからこちらを直視している敵を毎フレームくらませ続けます。</summary>
    private void BlindOnlookers()
    {
        if (Hub.roleManager.CurrentRole is not IFpcRole glowing || Exiled.API.Features.Player.Get(Hub) is not { } owner)
            return;

        Vector3 position = glowing.FpcModule.Position;

        foreach (ReferenceHub other in ReferenceHub.AllHubs)
        {
            if (other == Hub || other.roleManager.CurrentRole is not IFpcRole viewer ||
                (viewer.FpcModule.Position - position).sqrMagnitude > FlashDistance * FlashDistance)
                continue;

            if (!VisionInformation.GetVisionInformation(
                    other, other.PlayerCameraReference, position, VisionRadius, VisionRange,
                    checkFog: true, checkLineOfSight: true, maskLayer: 0, checkInDarkness: false).IsLooking)
                continue;

            if (Exiled.API.Features.Player.Get(other) is { } target && target.IsEnemyOf(owner))
                other.playerEffectsController.EnableEffect<Flashed>(Time.deltaTime * FlashPersistence, addDuration: true);
        }
    }
}
