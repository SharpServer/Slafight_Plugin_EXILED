using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class NvgRed : CustomNvg
{
    public override string Name => "ナイトビジョンゴーグル - 赤";
    public override string Description => "電池を消費せず永久稼働する暗視ゴーグル。";

    protected override float DrainPerSecond => 0f;
    protected override Color LightColor => new(1.0f, 0.42f, 0.38f);
    protected override float LightRange => 30f;
    protected override float LightIntensity => 2.0f;
    protected override byte NightVisionMaxIntensity => 130;
    protected override byte NightVisionMinIntensity => 130;
    protected override bool UseBlackout => false;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(1.0f, 0.42f, 0.38f);
}
