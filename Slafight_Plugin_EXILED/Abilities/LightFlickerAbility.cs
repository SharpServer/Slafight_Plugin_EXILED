using System.Linq;
using Exiled.API.Features;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.Abilities;

/// <summary>
/// 自分のいる部屋の照明を数回瞬かせます。SCP-173 が使用します。
/// </summary>
/// <remarks>
/// 暗い部屋では、ライトも暗視も無い人はバニラの判定で SCP-173 を見ていない扱いになります。
/// </remarks>
public sealed class LightFlickerAbility : AbilityBase
{
    private const int Pulses = 3;
    private const float DarkSeconds = 0.6f;
    private const float PulseInterval = 1.4f;

    public override string Name => "明滅";
    public override string Description => "自分のいる部屋の照明を 3 回瞬かせます。灯りを持たない人間は、暗い間こちらを見失います。";
    public override float Cooldown => 60f;

    protected override bool CanUse(out string failureReason)
    {
        if (!base.CanUse(out failureReason)) return false;
        if (IsLit(Player.CurrentRoom)) return true;

        failureReason = "ここには落とせる照明がありません。";
        return false;
    }

    protected override void OnUsed()
    {
        Pulse(Player);
        for (int i = 1; i < Pulses; i++)
            Scope.Delay(i * PulseInterval, Pulse);
    }

    /// <summary>移動していれば、移動先の部屋が瞬きます。</summary>
    private static void Pulse(Player player)
    {
        Room room = player.CurrentRoom;

        // 停電中の部屋に短い暗転を重ねると、元の停電まで早く明けてしまう。
        if (IsLit(room))
            room.TurnOffLights(DarkSeconds);
    }

    private static bool IsLit(Room room) =>
        room != null && room.RoomLightControllers.Any() && !room.AreLightsOff;
}
