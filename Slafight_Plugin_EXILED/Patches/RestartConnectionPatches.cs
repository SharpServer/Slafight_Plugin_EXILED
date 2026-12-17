using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using HarmonyLib;
using MEC;
using Mirror;
using NetworkSceneManagement;
using RoundRestarting;
using Slafight_Plugin_EXILED.API.Core.Features;

namespace Slafight_Plugin_EXILED.Patches;

/// <summary>
/// 認証途中やシーン切替中は conn.identity が無いことがある。該当するハブの検索だけを空振りさせ、
/// 本体のアドレス解放、Mirror の所有権・監視解除、トランスポートの切断まで通す。
/// </summary>
[HarmonyPatch(typeof(CustomNetworkManager), nameof(CustomNetworkManager.OnServerDisconnect))]
internal static class DisconnectIdentityPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        => instructions.MethodReplacer(
            AccessTools.PropertyGetter(typeof(NetworkIdentity), nameof(NetworkIdentity.netId)),
            AccessTools.Method(typeof(DisconnectIdentityPatch), nameof(GetNetId)));

    private static uint GetNetId(NetworkIdentity identity) => identity == null ? 0u : identity.netId;
}

[HarmonyPatch(typeof(RoundRestart), nameof(RoundRestart.ServerRestartRound))]
internal static class RestartConnectionPatch
{
    private const float GraceSeconds = 3f;
    private const byte RetrySeconds = 25; // DelayedResponse.Read の上限
    private static CoroutineHandle pendingQuit;
    private static byte? originalDelay;

    [HarmonyPrefix]
    private static bool Prefix()
    {
        if (originalDelay.HasValue || ServerShutdown.ShutdownState != ServerShutdown.ServerShutdownState.NotInitiated)
            return false;

        // rr の連打で読み込み中のシーンを再度破棄しない。sr / 停止への切り替えは許可する。
        if (ServerStatic.StopNextRound == ServerStatic.NextRoundAction.DoNothing &&
            (NetworkSceneManager.CurOperation is ServerRoundRestartOperation ||
             NetworkSceneManager.NextOperation is ServerRoundRestartOperation))
        {
            Log.Warn("[Restart] ラウンドの再読み込み中のため重複した再起動を無視しました。");
            return false;
        }

        return true;
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        // このビルドの ClientRoundRestartOperation は再接続待ちを Min(1f, delay) に丸める。
        if (GameCore.Version.VersionString != "15.0.0-public-beta-1-0b66881b")
            return instructions;

        return instructions.MethodReplacer(
            AccessTools.Method(typeof(Shutdown), nameof(Shutdown.Quit)),
            AccessTools.Method(typeof(RestartConnectionPatch), nameof(QuitAfterRestartMessage)));
    }

    private static void QuitAfterRestartMessage(bool quit, bool suppressShutdownBroadcast)
    {
        try
        {
            // ServerRestartRound で Complete を先にセットするのはプロセス再起動だけ。
            // 通常の停止と別ポートへのリダイレクトはそのまま通す。
            if (quit && suppressShutdownBroadcast &&
                ServerShutdown.ShutdownState == ServerShutdown.ServerShutdownState.Complete &&
                CustomLiteNetLib4MirrorTransport.DelayConnections && HasReadyClient())
            {
                // 旧プロセスでチャレンジと標準の Delay 応答を返す時間を確保する。
                // 接続許可、認証、レート制限は変更しない。
                originalDelay = CustomLiteNetLib4MirrorTransport.DelayTime;
                CustomLiteNetLib4MirrorTransport.DelayTime = RetrySeconds;
                pendingQuit = Timing.CallDelayed(GraceSeconds, Segment.RealtimeUpdate, QuitForRestart);
                if (pendingQuit.IsRunning)
                {
                    Log.Info($"[Restart] 再接続受付を {GraceSeconds} 秒維持します。再試行待ちは {RetrySeconds} 秒です。");
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[Restart] 再接続の猶予を設定できないため直ちに再起動します。{ex}");
        }

        Shutdown.Quit(quit, suppressShutdownBroadcast);
    }

    private static bool HasReadyClient()
        => ReferenceHub.AllHubs.Any(NetGuards.IsReadyClient);

    private static void QuitForRestart()
    {
        // Quit からソケットが閉じるまでの間も長い Delay 応答を維持する。
        pendingQuit = default;
        Shutdown.Quit(quit: true, suppressShutdownBroadcast: true);
    }

    internal static void OnDisabled()
    {
        if (originalDelay is not { } delay)
            return;

        originalDelay = null;
        CustomLiteNetLib4MirrorTransport.DelayTime = delay;
        // プラグイン再読み込みでも、LocalAdmin に通知済みの再起動を取り消さない。
        if (pendingQuit.IsRunning)
        {
            Timing.KillCoroutines(pendingQuit);
            QuitForRestart();
        }
    }
}
