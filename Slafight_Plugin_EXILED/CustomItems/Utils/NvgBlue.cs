using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class NvgBlue : CustomNvg
{
    public override string Name => "ナイトビジョンゴーグル - 青";
    public override string Description => "暗所視界と周囲の生命体探知を兼ね備えた高性能暗視ゴーグル。電池の消費が早い。";

    protected override float DrainPerSecond => 2.5f;
    protected override Color LightColor => new(0.45f, 0.78f, 1.0f);
    protected override float LightRange => 36f;
    protected override float LightIntensity => 2.2f;
    protected override byte NightVisionMaxIntensity => 120;
    protected override byte NightVisionMinIntensity => 65;
    protected override bool KeepScp1344Vision => true;

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.45f, 0.78f, 1.0f);
}
