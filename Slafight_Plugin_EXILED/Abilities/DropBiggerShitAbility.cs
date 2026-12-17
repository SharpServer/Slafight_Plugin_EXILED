using System.Collections.Generic;
using Exiled.API.Features.Hazards;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;

namespace Slafight_Plugin_EXILED.Abilities;

public sealed class DropBiggerShitAbility : AbilityBase
{
    public override string Name => "汚物の道";
    public override string Description => "移動しながら8個の汚物を配置します。";
    public override float Cooldown => 120f;
    protected override void OnUsed() => Scope.Track(Timing.RunCoroutine(Place()));
    private IEnumerator<float> Place()
    {
        int life = Player.LifeIdentifier;
        for (int i = 0; i < 8; i++)
        {
            if (!Player.IsSafePlayer() || !Player.IsAlive || Player.LifeIdentifier != life) yield break;
            TantrumHazard.PlaceTantrum(Player.Position);
            yield return Timing.WaitForSeconds(0.55f);
        }
    }
}
