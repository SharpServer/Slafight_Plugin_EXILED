using Slafight_Plugin_EXILED.API.Core.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomItems.Utils;

public sealed class NvgNormal : CustomNvg
{
    public override string Name => "ナイトビジョンゴーグル";
    public override string Description => "暗所や遠方までクリアに見通せる暗視ゴーグル。電池を消費する。";

    protected override bool PickupLightEnabled => true;
    protected override Color PickupLightColor => new(0.55f, 0.95f, 0.65f);
}
