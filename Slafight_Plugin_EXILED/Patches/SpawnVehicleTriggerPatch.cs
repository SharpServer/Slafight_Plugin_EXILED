using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Exiled.API.Features;
using HarmonyLib;
using Respawning;
using Respawning.Waves;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// バニラのウェーブ入場演出 (15.0 ヘリ降下・カオス車両・ミニウェーブ搬入) を
/// <see cref="SpawnSystem"/> の事前選定結果に合わせて通過または抑止します。
/// </summary>
/// <remarks>
/// バニラ演出に乗るウェーブ (NTF / Hammer Down / SNE / Chaos 等) は <see cref="WaveManager.OnWaveAnimation"/> と
/// <see cref="UpdateMessageFlags.Trigger"/> をそのまま通して正しいタイミングで入場させます。
/// バニラ演出を使わないウェーブ (第五教会・別地点スポーン・一時停止中など) だけ両方を抑止し、
/// 幽霊ヘリや空のカオス車両が飛来しないようにします。
/// </remarks>
[HarmonyPatch(typeof(WaveManager), nameof(WaveManager.RefreshNextWave))]
internal static class SpawnVehicleTriggerPatch
{
    [ThreadStatic]
    private static SpawnableWaveBase suppressedWave;

    [ThreadStatic]
    private static SpawnableWaveBase suppressingUpdateWave;

    internal static bool IsTriggerUpdateSuppressed(SpawnableWaveBase wave) =>
        SpawnSystem.ControlsVehicleEffects && ReferenceEquals(suppressingUpdateWave, wave);

    [HarmonyPrefix]
    private static void Prefix()
    {
        suppressedWave = null;
        suppressingUpdateWave = null;

        if (!SpawnSystem.ControlsVehicleEffects)
            return;

        if (WaveManager.State == WaveQueueState.WaveSpawning || !WaveSpawner.AnyPlayersAvailable)
            return;

        SpawnableWaveBase nextWave = WaveManager._nextWave;
        if (nextWave is null)
            return;

        bool allowVanillaIntro = SpawnSystem.PrepareIncomingWave(nextWave);
        if (!allowVanillaIntro)
            suppressedWave = nextWave;
    }

    [HarmonyFinalizer]
    private static void Finalizer()
    {
        suppressedWave = null;
        suppressingUpdateWave = null;
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo invoke = AccessTools.Method(typeof(Action<SpawnableWaveBase>), nameof(Action<SpawnableWaveBase>.Invoke));
        MethodInfo animationReplacement = AccessTools.Method(typeof(SpawnVehicleTriggerPatch), nameof(InvokeWaveAnimation));
        MethodInfo triggerReplacement = AccessTools.Method(typeof(SpawnVehicleTriggerPatch), nameof(InvokeWaveTrigger));

        int callIndex = 0;

        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(invoke))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = callIndex == 0 ? animationReplacement : triggerReplacement;
                callIndex++;
            }

            yield return instruction;
        }

        if (callIndex < 2)
            Log.Error($"[SpawnVehicleTriggerPatch] バニラのウェーブ演出トリガーを想定どおり検出できませんでした (検出数: {callIndex})。");
    }

    private static void InvokeWaveAnimation(Action<SpawnableWaveBase> callback, SpawnableWaveBase wave)
    {
        if (SpawnSystem.ControlsVehicleEffects && ReferenceEquals(suppressedWave, wave))
            return;

        callback.Invoke(wave);
    }

    private static void InvokeWaveTrigger(Action<SpawnableWaveBase> callback, SpawnableWaveBase wave)
    {
        if (!SpawnSystem.ControlsVehicleEffects || !ReferenceEquals(suppressedWave, wave))
        {
            callback.Invoke(wave);
            return;
        }

        SpawnableWaveBase previous = suppressingUpdateWave;
        suppressingUpdateWave = wave;

        try
        {
            callback.Invoke(wave);
        }
        finally
        {
            suppressingUpdateWave = previous;
        }
    }
}

[HarmonyPatch(typeof(WaveUpdateMessage), nameof(WaveUpdateMessage.ServerSendUpdate))]
internal static class SpawnVehicleUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(SpawnableWaveBase wave, ref UpdateMessageFlags flags)
    {
        if (!SpawnVehicleTriggerPatch.IsTriggerUpdateSuppressed(wave))
            return true;

        // Timer / Pause / Tokens / Spawn などの同期は妨げない。
        flags &= ~UpdateMessageFlags.Trigger;
        return flags != 0;
    }
}
