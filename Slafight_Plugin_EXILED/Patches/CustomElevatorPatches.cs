using CustomPlayerEffects;
using HarmonyLib;
using Interactables.Interobjects;
using Mirror;
using Slafight_Plugin_EXILED.API.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>自作エレベーターの扉とかごを、途中参加者にも正しい順番で届けます。</summary>
[HarmonyPatch(typeof(NetworkServer), nameof(NetworkServer.SendSpawnMessage))]
internal static class CustomElevatorSpawnPatch
{
    [HarmonyPrefix]
    private static void Prefix(NetworkIdentity identity, NetworkConnection conn)
    {
        if (CustomElevator.IsActive)
            ElevatorNetwork.BeforeSpawnMessage(identity, conn);
    }

    [HarmonyPostfix]
    private static void Postfix(NetworkIdentity identity, NetworkConnection conn)
    {
        if (CustomElevator.IsActive)
            ElevatorNetwork.AfterSpawnMessage(identity, conn);
    }
}

/// <summary>
/// 自作エレベーターのかご内パネルを引き受けます。本家の処理は「次の階番号」で本家のシャフトへ向かってしまいます。
/// </summary>
[HarmonyPatch(typeof(ElevatorChamber), nameof(ElevatorChamber.ServerInteract))]
internal static class CustomElevatorCabinInteractPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ElevatorChamber __instance, ReferenceHub ply)
        => !CustomElevator.TryHandleCabinPress(__instance, ply);
}

/// <summary>自作エレベーターの外扉にある呼び出しパネルを引き受けます。</summary>
[HarmonyPatch(typeof(ElevatorDoor), nameof(ElevatorDoor.ServerInteract))]
internal static class CustomElevatorDoorInteractPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ElevatorDoor __instance, ReferenceHub ply)
        => !CustomElevator.TryHandleDoorPress(__instance, ply);
}

/// <summary>
/// 自作エレベーターに乗っている人を、奈落の即死判定から外します。
/// 本家は <see cref="PitDeath"/> を付けるときも、付けた人を倒す直前もここを通ります。
/// </summary>
[HarmonyPatch(typeof(PitDeath), nameof(PitDeath.ValidatePlayer))]
internal static class CustomElevatorPitDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(ReferenceHub hub, ref bool __result)
    {
        if (__result && CustomElevator.IsActive && ElevatorPitGuard.Shields(hub))
            __result = false;
    }
}

/// <summary>
/// スポーン直後のスナップを送る前に、クライアントが最初の更新で出発階を読み終えたことを
/// ピン／ポンの往復で確かめます。目印付きのポンは RTT 集計から外します。
/// </summary>
[HarmonyPatch(typeof(NetworkTime), "OnServerPong")]
internal static class CustomElevatorPongPatch
{
    [HarmonyPrefix]
    private static bool Prefix(NetworkConnectionToClient conn, NetworkPongMessage message)
        => !ElevatorNetwork.HandlePong(conn, message.localTime);
}
