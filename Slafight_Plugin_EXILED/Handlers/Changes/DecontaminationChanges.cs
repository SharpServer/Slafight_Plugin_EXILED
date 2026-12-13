using Exiled.API.Features;
using LightContainmentZoneDecontamination;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.Handlers.Changes;

/// <summary>
/// LCZ 除染の実行時刻を <see cref="DecontaminationMinutes"/> に合わせます。
/// </summary>
/// <remarks>
/// フェーズの TimeTrigger はクライアントにも同じ値があり、アナウンス音声も「残り N 分」で固定のため書き換えません。
/// 代わりに除染タイマー自体をずらし、全フェーズを同期したまま最終フェーズが指定時刻に来るようにします。
/// </remarks>
public class DecontaminationChanges : EventHandlerBase
{
    /// <summary>
    /// ラウンド開始から LCZ 除染が実行されるまでの分数。0 以下でバニラのまま変更しません。
    /// 次のラウンド開始時から反映されます。
    /// </summary>
    public static float DecontaminationMinutes = 15f;

    public override void OnServerRoundStarted()
    {
        ApplyDecontaminationTime(DecontaminationMinutes);
        base.OnServerRoundStarted();
    }

    private static void ApplyDecontaminationTime(float minutes)
    {
        if (minutes <= 0f)
            return;

        var controller = DecontaminationController.Singleton;
        if (controller == null)
        {
            Log.Warn("[DecontaminationChanges] DecontaminationController.Singleton is null; decontamination time unchanged.");
            return;
        }

        if (!TryGetFinalTrigger(controller, out var finalTrigger))
        {
            Log.Warn("[DecontaminationChanges] Final decontamination phase not found; decontamination time unchanged.");
            return;
        }

        // タイマーを shift 秒進めると、最終フェーズ (finalTrigger 秒) が target 秒に来る。
        var shift = finalTrigger - minutes * 60f;
#if SCPSL_15
        DecontaminationController.ElapsedTime += shift;
#else
        controller.TimeOffset += shift;
#endif
        Log.Debug($"[DecontaminationChanges] LCZ decontamination: vanilla {finalTrigger:0}s -> {minutes * 60f:0}s (shift {shift:+0;-0}s).");
    }

    private static bool TryGetFinalTrigger(DecontaminationController controller, out float trigger)
    {
        foreach (var phase in controller.DecontaminationPhases)
        {
#if SCPSL_15
            if (phase.Function != PhaseFunction.Final)
#else
            if (phase.Function != DecontaminationController.DecontaminationPhase.PhaseFunction.Final)
#endif
                continue;

            trigger = phase.TimeTrigger;
            return true;
        }

        trigger = 0f;
        return false;
    }
}
