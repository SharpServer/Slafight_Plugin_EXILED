using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Exiled.API.Features;
using HarmonyLib;
using Respawning;
using Respawning.Waves;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>増援キューが実際に開始した演出だけを、選ばれた SpawnSet に渡します。</summary>
[HarmonyPatch(typeof(WaveManager), nameof(WaveManager.RefreshNextWave))]
internal static class SpawnVehicleTriggerPatch
{
    [ThreadStatic]
    private static SpawnableWaveBase suppressingUpdateWave;

    internal static bool IsTriggerUpdateSuppressed(SpawnableWaveBase wave) =>
        ReferenceEquals(suppressingUpdateWave, wave);

    [HarmonyPostfix]
    private static void Postfix()
    {
        if (SpawnSystem.ControlsVehicleEffects)
            SpawnSystem.CancelEmptyIntro();
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        List<CodeInstruction> code = instructions.ToList();
        MethodInfo invoke = AccessTools.Method(typeof(Action<SpawnableWaveBase>), nameof(Action<SpawnableWaveBase>.Invoke));
        FieldInfo animation = AccessTools.Field(typeof(WaveManager), nameof(WaveManager.OnWaveAnimationStart));
        FieldInfo trigger = AccessTools.Field(typeof(WaveManager), nameof(WaveManager.OnWaveTrigger));

        CodeInstruction FindInvoke(FieldInfo field)
        {
            int fieldIndex = code.FindIndex(instruction => instruction.LoadsField(field));
            return fieldIndex < 0 ? null : code.Skip(fieldIndex + 1).FirstOrDefault(instruction => instruction.Calls(invoke));
        }

        CodeInstruction animationCall = FindInvoke(animation);
        CodeInstruction triggerCall = FindInvoke(trigger);
        if (animationCall is null || triggerCall is null || animationCall == triggerCall)
        {
            Log.Error("[SpawnVehicleTriggerPatch] 増援キューの演出開始処理を検出できませんでした。");
            return code;
        }

        animationCall.opcode = OpCodes.Call;
        animationCall.operand = AccessTools.Method(typeof(SpawnVehicleTriggerPatch), nameof(InvokeWaveAnimation));
        triggerCall.opcode = OpCodes.Call;
        triggerCall.operand = AccessTools.Method(typeof(SpawnVehicleTriggerPatch), nameof(InvokeWaveTrigger));
        return code;
    }

    private static void InvokeWaveAnimation(Action<SpawnableWaveBase> callback, SpawnableWaveBase wave)
    {
        if (!SpawnSystem.ControlsVehicleEffects || SpawnSystem.PrepareIncomingWave(wave))
            callback.Invoke(wave);
    }

    private static void InvokeWaveTrigger(Action<SpawnableWaveBase> callback, SpawnableWaveBase wave)
    {
        if (!SpawnSystem.ControlsVehicleEffects || !SpawnSystem.IsIntroSuppressed(wave))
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

[HarmonyPatch(typeof(WaveManager), nameof(WaveManager.Spawn))]
internal static class WaveSpawnParticipantsPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        return instructions.MethodReplacer(
            AccessTools.Method(typeof(WaveSpawner), nameof(WaveSpawner.SpawnWave)),
            AccessTools.Method(typeof(SpawnSystem), nameof(SpawnSystem.SpawnVanillaWave)));
    }
}
