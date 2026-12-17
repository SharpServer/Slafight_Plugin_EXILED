using CustomPlayerEffects;
using Exiled.API.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.CustomMaps.ObjectPrefabs;

public class DrinkableFifthfizz : DrinkableCup
{
    public DrinkableFifthfizz()
    {
        DrinkName = "Fifthfizz";
        LiquidColor = Color.magenta;
        DrinkDuration = 15f;
        Servings = 1;
        RefillTime = 5f;
        DrinkHint = "クセになる第五的な味！";
    }

    protected override void OnDrank(Player player)
    {
        player.EnableEffect<Flashed>(5.55f);
        base.OnDrank(player);
    }
}
