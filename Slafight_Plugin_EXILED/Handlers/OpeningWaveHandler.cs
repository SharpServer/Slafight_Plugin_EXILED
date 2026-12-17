using Exiled.API.Features;
using PlayerRoles;
using Respawning;
using Respawning.Waves;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.CustomTeams;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// ラウンド開始から 4 分で、生存者の多い側に最初の増援を呼びます。
/// </summary>
/// <remarks>出てくる部隊は、初回だけ必ず選ばれる <see cref="SpawnSet.IsGuaranteed"/> の波が決めます。</remarks>
public sealed class OpeningWaveHandler : EventHandlerBase
{
    private const float ArrivalSeconds = 240f;

    /// <inheritdoc />
    public override void OnServerRoundStarted() => RoundScope.Current.Delay(ArrivalSeconds, CallOpeningWave);

    private static void CallOpeningWave()
    {
        // 部隊の功績でタイマーが早まり、もう来ているか向かっている途中なら何もしない。
        if (!SpawnSet.IsOpeningWave || WaveManager.State != WaveQueueState.Idle)
            return;

        Faction faction = FoundationOutnumbersChaos() ? Faction.FoundationStaff : Faction.FoundationEnemy;

        if (WaveManager.TryGet(faction, out SpawnableWaveBase wave) && wave is TimeBasedWave { Timer: { } timer })
            timer.SetTime(timer.SpawnIntervalSeconds);
    }

    private static bool FoundationOutnumbersChaos()
    {
        int foundation = 0;
        int chaos = 0;

        foreach (Player player in Player.List)
        {
            switch (CustomTeam.Of(player))
            {
                case FoundationTeam or ScientistTeam or GuardTeam:
                    foundation++;
                    break;
                case ChaosTeam or ClassDTeam:
                    chaos++;
                    break;
            }
        }

        return foundation > chaos;
    }
}
