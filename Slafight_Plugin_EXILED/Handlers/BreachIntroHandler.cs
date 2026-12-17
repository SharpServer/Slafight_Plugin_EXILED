using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features.Doors;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Handlers;

/// <summary>
/// ラウンド開始直後の収容違反アナウンス、全館の明滅、ゲート封鎖です。
/// </summary>
public sealed class BreachIntroHandler : EventHandlerBase
{
    /// <summary>ゲームモードの起動 (0.75 秒) より後にして、モードの指定を見てから始めます。</summary>
    private const float StartDelay = 1f;

    private const float FlickerSeconds = 3f;
    private const float GateLockdownSeconds = 120f;

    /// <inheritdoc />
    public override void OnServerRoundStarted() => RoundScope.Current.Delay(StartDelay, Play);

    private static void Play()
    {
        foreach (RoomLightController light in RoomLightController.Instances)
            light.ServerFlickerLights(FlickerSeconds);

        if (GameMode.Current is not { AllowsBreachAnnouncement: false })
        {
            Exiled.API.Features.Cassie.MessageTranslated(
                "Attention All personnel . Containment breach detected . All personnel must evacuate immediately .",
                "全職員へ通達。収容違反の発生を確認しました。全職員は警備隊の指示に従い、避難を開始してください。",
                true);
        }

        if (GameMode.Current is not { AllowsGateLockdown: false })
            LockGates();
    }

    private static void LockGates()
    {
        // SL 15.0 では、Gate A の扉 2 枚にも GATE_B の名札が付いている。
        foreach (Door gate in Door.List.Where(door => door.Type is DoorType.GateA or DoorType.GateB))
        {
            gate.Lock(GateLockdownSeconds, DoorLockType.AdminCommand);
            DoorAccessManager.SetDenialMessage(gate.Base, "収容違反への対応として、しばらくロックされているようだ……");
            RoundScope.Current.Delay(GateLockdownSeconds, () => DoorAccessManager.SetDenialMessage(gate.Base, null));
        }
    }
}
