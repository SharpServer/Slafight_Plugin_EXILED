using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.IO.Compression;
using Exiled.API.Enums;
using Exiled.API.Features;
using InventorySystem.Items;
using MEC;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using PlayerRoles;
using PlayerRoles.FirstPersonControl;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.Extensions;
using Slafight_Plugin_EXILED.Handlers;
using UnityEngine;

using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// 開発時限定で <c>127.0.0.1</c> にローカル HTTP ブリッジを開き、ブラウザ上のタイムラインエディターと
/// 実機 SCP:SL クライアント（カメラ・ダミー・ライト・アクション）をリアルタイム連動させます。
/// </summary>
public static class FilmmakerStudioServer
{
    public const int DefaultPort = 7799;

    private const string EmbeddedHtmlResourceName = "Slafight_Plugin_EXILED.StudioUi.FilmmakerStudio.html";

    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Ignore,
    };

    private static readonly ConcurrentQueue<Action> MainThreadQueue = new();
    private static readonly object RemoteLock = new();
    private static readonly List<RemoteEventPayload> RemoteEvents = [];

    private static HttpListener listener;
    private static CancellationTokenSource cts;
    private static CoroutineHandle mainThreadPump;
    private static FilmmakerScenePlayer previewSession;
    private static uint targetPlayerNetId;
    private static int activePort;
    private static string cachedStudioHtml;
    private static long nextRemoteEventId;
    private static bool remoteControlEnabled = true;
    private static string remoteArmedLabel = "Camera";
    private static bool remoteArmedIsActor;
    private static bool remoteCamPreview = true;
    private static float remotePlayhead;
    private static float remoteDuration = 15f;
    private static float remoteAutoStep = 1f;
    private static bool remoteStudioPlaying;

    public static bool IsRunning => listener is { IsListening: true };
    public static int Port => activePort;
    public static string Url => IsRunning ? $"http://127.0.0.1:{activePort}/" : string.Empty;

    public static bool TryStart(int port, Player initialTarget, out string response)
    {
        if (IsRunning)
        {
            if (initialTarget.IsSafePlayer())
                targetPlayerNetId = initialTarget.GetNetId();

            response = $"Filmmaker Studio は既に起動しています: {Url}";
            return true;
        }

        if (port < 1024 || port > 65535)
        {
            response = "ポート番号は 1024〜65535 の範囲で指定してください。";
            return false;
        }

        try
        {
            var http = new HttpListener();
            http.Prefixes.Add($"http://127.0.0.1:{port}/");
            http.Prefixes.Add($"http://localhost:{port}/");
            http.Start();

            listener = http;
            activePort = port;
            CleanupLegacyTokenFile();
            ResetRemoteState();
            cts = new CancellationTokenSource();

            if (initialTarget.IsSafePlayer())
                targetPlayerNetId = initialTarget.GetNetId();

            if (!mainThreadPump.IsRunning)
                mainThreadPump = Timing.RunCoroutine(MainThreadPumpLoop());

            Task.Run(() => AcceptLoopAsync(http, cts.Token));

            response =
                $"Filmmaker Studio を起動しました: {Url}\n" +
                "デスクトップ版 Filmmaker Studio (AppImage) を開くと自動で接続します（認証不要 / ブラウザ版は上記 URL）。\n" +
                "ゲーム内リモコン: K=キー / G=カット / Y=ホールド / 中クリック=再生・録画終了 / ←→=シーク / V=視点切替\n" +
                "停止: slc cs studio stop";
            return true;
        }
        catch (Exception exception)
        {
            Stop();
            response = $"Filmmaker Studio の起動に失敗しました (port {port}): {exception.Message}";
            return false;
        }
    }

    public static void Stop()
    {
        CleanupLegacyTokenFile();
        ResetRemoteState();
        try { cts?.Cancel(); } catch { /* ignored */ }
        try { listener?.Stop(); } catch { /* ignored */ }
        try { listener?.Close(); } catch { /* ignored */ }

        listener = null;
        cts?.Dispose();
        cts = null;
        activePort = 0;

        if (mainThreadPump.IsRunning)
            Timing.KillCoroutines(mainThreadPump);
        mainThreadPump = default;

        while (MainThreadQueue.TryDequeue(out _)) { }

        FilmmakerStudioRecorder.Cancel();
        previewSession?.Dispose();
        previewSession = null;
    }

    private static IEnumerator<float> MainThreadPumpLoop()
    {
        while (IsRunning)
        {
            int processed = 0;
            while (processed < 32 && MainThreadQueue.TryDequeue(out Action work))
            {
                processed++;
                try
                {
                    work();
                }
                catch (Exception exception)
                {
                    Log.Error($"[FilmmakerStudio] メインスレッド処理で例外: {exception}");
                }
            }

            yield return Timing.WaitForOneFrame;
        }
    }

    private static Task<T> RunOnMainThreadAsync<T>(Func<T> func, CancellationToken token)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThreadQueue.Enqueue(() =>
        {
            if (token.IsCancellationRequested)
            {
                tcs.TrySetCanceled();
                return;
            }

            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception exception)
            {
                tcs.TrySetException(exception);
            }
        });

        return tcs.Task;
    }

    private static async Task AcceptLoopAsync(HttpListener http, CancellationToken token)
    {
        while (!token.IsCancellationRequested && http.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await http.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(context, token), token);
        }
    }

    private static async Task HandleRequestAsync(HttpListenerContext context, CancellationToken token)
    {
        HttpListenerRequest req = context.Request;
        HttpListenerResponse res = context.Response;

        res.Headers["Cache-Control"] = "no-store";

        try
        {
            string path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/";
            string method = req.HttpMethod.ToUpperInvariant();

            if (method == "OPTIONS")
            {
                res.Headers["Access-Control-Allow-Origin"] = "*";
                res.Headers["Access-Control-Allow-Methods"] = "GET, POST, DELETE, OPTIONS";
                res.Headers["Access-Control-Allow-Headers"] = "Content-Type";
                res.StatusCode = 204;
                return;
            }

            if (method == "GET" && (path == "/" || path == "/index.html"))
            {
                WriteText(res, 200, "text/html; charset=utf-8", LoadStudioHtml());
                return;
            }

            if (method == "GET" && path == "/api/status")
            {
                long.TryParse(req.QueryString["since"], out long sinceId);
                object payload = await RunOnMainThreadAsync(() => BuildStatusPayload(sinceId), token).ConfigureAwait(false);
                WriteJson(res, 200, payload);
                return;
            }

            if (method == "POST" && path == "/api/studio/state")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<StudioStateRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => ApplyStudioState(reqDto), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "GET" && path == "/api/catalog")
            {
                object payload = await RunOnMainThreadAsync(BuildCatalogPayload, token).ConfigureAwait(false);
                WriteJson(res, 200, payload);
                return;
            }

            if (method == "GET" && path == "/api/scenes")
            {
                object payload = await RunOnMainThreadAsync(BuildSceneListPayload, token).ConfigureAwait(false);
                WriteJson(res, 200, payload);
                return;
            }

            if (path == "/api/templates" && method == "GET")
            {
                WriteJson(res, 200, new { ok = true, templates = GetTemplateNames() });
                return;
            }

            if (path.StartsWith("/api/templates/", StringComparison.Ordinal))
            {
                string templateName = Uri.UnescapeDataString(path.Substring("/api/templates/".Length));
                string templatePath;
                if (!TryGetTemplatePath(templateName, out templatePath, out string nameError))
                {
                    WriteJson(res, 400, new { ok = false, error = nameError });
                    return;
                }
                if (method == "GET")
                {
                    if (!File.Exists(templatePath)) { WriteJson(res, 404, new { ok = false, error = "Template not found." }); return; }
                    FilmmakerScene template = JsonConvert.DeserializeObject<FilmmakerScene>(File.ReadAllText(templatePath), JsonSettings);
                    if (template == null) { WriteJson(res, 400, new { ok = false, error = "Invalid template." }); return; }
                    template.Normalize();
                    WriteJson(res, 200, new { ok = true, scene = template });
                    return;
                }
                if (method == "POST")
                {
                    var dto = JsonConvert.DeserializeObject<SceneRequest>(await ReadBodyAsync(req).ConfigureAwait(false), JsonSettings);
                    if (dto?.Scene == null) { WriteJson(res, 400, new { ok = false, error = "Invalid scene JSON." }); return; }
                    dto.Scene.Normalize();
                    StudioFileIO.WriteAtomic(templatePath, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(dto.Scene, JsonSettings)));
                    WriteJson(res, 200, new { ok = true, name = Path.GetFileName(templatePath).Substring(0, Path.GetFileName(templatePath).Length - FilmmakerSceneStorage.FileSuffix.Length) });
                    return;
                }
                if (method == "DELETE")
                {
                    if (!File.Exists(templatePath)) { WriteJson(res, 404, new { ok = false, error = "Template not found." }); return; }
                    File.Delete(templatePath);
                    WriteJson(res, 200, new { ok = true });
                    return;
                }
            }

            if (path.StartsWith("/api/scenes/", StringComparison.Ordinal) && path.EndsWith("/export", StringComparison.Ordinal) && method == "GET")
            {
                string exportName = Uri.UnescapeDataString(path.Substring("/api/scenes/".Length, path.Length - "/api/scenes/".Length - "/export".Length));
                if (!FilmmakerSceneStorage.TryLoad(exportName, out FilmmakerScene exportScene, out string exportError))
                { WriteJson(res, 404, new { ok = false, error = exportError }); return; }
                byte[] zip = CreateSceneBundle(exportName, exportScene);
                res.StatusCode = 200; res.ContentType = "application/zip"; res.ContentLength64 = zip.Length; res.OutputStream.Write(zip, 0, zip.Length);
                return;
            }

            if (path == "/api/scenes/import" && method == "POST")
            {
                byte[] zipBytes = await ReadBodyBytesAsync(req, 64L * 1024 * 1024).ConfigureAwait(false);
                object imported = ImportSceneBundle(req.QueryString["name"], zipBytes);
                WriteJson(res, 200, imported);
                return;
            }

            if (path.StartsWith("/api/scenes/", StringComparison.Ordinal))
            {
                string rest = Uri.UnescapeDataString(path.Substring("/api/scenes/".Length));

                if (method == "POST" && rest.EndsWith("/rename", StringComparison.Ordinal))
                {
                    string oldName = rest.Substring(0, rest.Length - "/rename".Length);
                    string body = await ReadBodyAsync(req).ConfigureAwait(false);
                    var renameDto = JsonConvert.DeserializeObject<RenameRequest>(body, JsonSettings);
                    object result = await RunOnMainThreadAsync(() =>
                    {
                        if (!FilmmakerSceneStorage.TryRename(oldName, renameDto?.NewName ?? string.Empty, out string newName, out string e))
                            return (object)new { ok = false, error = e };

                        // 待機画面で使っていたシーンなら、新しい名前で使い続ける。
                        if (string.Equals(WaitingForPlayersLobbyHandler.ActiveAnimationName, oldName, StringComparison.OrdinalIgnoreCase))
                            WaitingForPlayersLobbyHandler.TrySwitchAnimation(newName, out _);

                        // 改名でファイルの中身 (Name) が変わるので、続けて保存する Studio に新しい revision を渡す。
                        return new { ok = true, name = newName, revision = FilmmakerSceneStorage.GetRevision(newName) };
                    }, token).ConfigureAwait(false);
                    WriteJson(res, 200, result);
                    return;
                }

                if (method == "POST" && rest.EndsWith("/set-lobby", StringComparison.Ordinal))
                {
                    string sceneName = rest.Substring(0, rest.Length - "/set-lobby".Length);
                    (bool ok, string msg) = await RunOnMainThreadAsync(() =>
                    {
                        bool switched = WaitingForPlayersLobbyHandler.TrySwitchAnimation(sceneName, out string m);
                        return (switched, m);
                    }, token).ConfigureAwait(false);
                    WriteJson(res, ok ? 200 : 400, new { ok, message = msg });
                    return;
                }

                if (method == "GET")
                {
                    (bool ok, FilmmakerScene scene, string err) = await RunOnMainThreadAsync(() =>
                    {
                        bool loaded = FilmmakerSceneStorage.TryLoad(rest, out FilmmakerScene s, out string e);
                        return (loaded, s, e);
                    }, token).ConfigureAwait(false);

                    if (!ok)
                        WriteJson(res, 404, new { ok = false, error = err });
                    else
                        WriteJson(res, 200, new { ok = true, scene, revision = FilmmakerSceneStorage.GetRevision(rest) });
                    return;
                }

                if (method == "POST")
                {
                    string body = await ReadBodyAsync(req).ConfigureAwait(false);
                    SceneSaveRequest saveRequest = JsonConvert.DeserializeObject<SceneSaveRequest>(body, JsonSettings);
                    FilmmakerScene incoming = saveRequest?.Scene ?? JsonConvert.DeserializeObject<FilmmakerScene>(body, JsonSettings);
                    if (incoming == null)
                    {
                        WriteJson(res, 400, new { ok = false, error = "Invalid scene JSON." });
                        return;
                    }

                    incoming.Name = rest;
                    (bool ok, string savedPath, string err) = await RunOnMainThreadAsync(() =>
                    {
                        bool saved = FilmmakerSceneStorage.TrySave(incoming, saveRequest?.BaseRevision, saveRequest?.Force ?? false, out string p, out string e);
                        return (saved, p, e);
                    }, token).ConfigureAwait(false);

                    if (!ok && err != null && err.StartsWith("conflict:", StringComparison.Ordinal))
                    {
                        WriteJson(res, 409, new { ok = false, error = "conflict", revision = err.Substring("conflict:".Length) });
                        return;
                    }
                    WriteJson(res, ok ? 200 : 400, new { ok, path = savedPath, error = err, scene = incoming, revision = ok ? FilmmakerSceneStorage.GetRevision(incoming.Name) : null });
                    return;
                }

                if (method == "DELETE")
                {
                    (bool ok, string err) = await RunOnMainThreadAsync(() =>
                    {
                        bool deleted = FilmmakerSceneStorage.TryDelete(rest, out string e);
                        return (deleted, e);
                    }, token).ConfigureAwait(false);

                    WriteJson(res, ok ? 200 : 404, new { ok, error = err });
                    return;
                }
            }

            if (method == "POST" && path == "/api/studio/target")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<TargetRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() =>
                {
                    Player found = Player.List.FirstOrDefault(p => p.IsSafePlayer() && !p.IsNPC && p.Id == (reqDto?.PlayerId ?? -1));
                    if (found == null)
                        return (object)new { ok = false, error = "対象プレイヤーが見つかりません。" };

                    targetPlayerNetId = found.GetNetId();
                    return new { ok = true, playerId = found.Id, nickname = found.Nickname };
                }, token).ConfigureAwait(false);

                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/check")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var request = JsonConvert.DeserializeObject<CheckRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => CheckScene(request?.Scene), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/capture")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<CaptureRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => CaptureTargetPose(reqDto?.AnchorRoom, reqDto?.Aim ?? false), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/teleport")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<TeleportRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => TeleportTarget(reqDto), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/scrub")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<ScrubRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => HandleScrub(reqDto), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/play")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<PlayRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => HandlePlay(reqDto), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/seek")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<SeekRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() =>
                {
                    // シーンを持っていないときは Studio が scrub で送り直す。
                    if (previewSession == null || previewSession.IsDisposed)
                        return (object)new { ok = false, error = "no-session" };

                    bool applyCam = reqDto?.ApplyCamera ?? true;
                    previewSession.ApplyCamera = applyCam;
                    previewSession.SetMovementLock(false);
                    previewSession.Seek(reqDto?.Time ?? 0f, applyCam);
                    return new { ok = true, time = previewSession.CurrentTime };
                }, token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/waveform")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<WaveformRequest>(body, JsonSettings);
                float[] samples = await RunOnMainThreadAsync(
                    () => SpeakerApi.TryGetClipSamples(reqDto?.Clip, out float[] s) ? s : null, token).ConfigureAwait(false);
                if (samples == null)
                {
                    WriteJson(res, 200, new { ok = false, error = $"Clip not found: {reqDto?.Clip}" });
                    return;
                }

                int pps = Mathf.Clamp(reqDto?.PointsPerSecond ?? 50, 5, 200);
                WriteJson(res, 200, new { ok = true, duration = samples.Length / 48000f, pointsPerSecond = pps, peaks = BuildPeaks(samples, pps) });
                return;
            }

            if (method == "POST" && path == "/api/studio/record/start")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<RecordStartRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => StartRecording(reqDto), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/record/stop")
            {
                object result = await RunOnMainThreadAsync(() =>
                {
                    bool started = FilmmakerStudioRecorder.Phase is FilmmakerStudioRecorder.RecordPhase.Recording or FilmmakerStudioRecorder.RecordPhase.Done;
                    var samples = FilmmakerStudioRecorder.Finish(out var rooms);
                    return (object)new { ok = true, started, samples, rooms };
                }, token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/pause")
            {
                object result = await RunOnMainThreadAsync(() =>
                {
                    previewSession?.Pause();
                    return (object)new { ok = true, time = previewSession?.CurrentTime ?? 0f };
                }, token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/stop")
            {
                object result = await RunOnMainThreadAsync(() =>
                {
                    FilmmakerStudioRecorder.Cancel();
                    previewSession?.Dispose();
                    previewSession = null;
                    return (object)new { ok = true };
                }, token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/actor-actions")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<ActorActionListRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() => ListActorActions(reqDto), token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/fire-action")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<FireActionRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() =>
                {
                    if (previewSession == null || previewSession.IsDisposed)
                        return (object)new { ok = false, error = "ライブセッションが起動していません。タイムラインを一度スクラブしてください。" };

                    bool ok = previewSession.TryFireActorAction(reqDto?.ActorId, reqDto?.Path, out string msg);
                    return new { ok, message = msg };
                }, token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            if (method == "POST" && path == "/api/studio/test-event")
            {
                string body = await ReadBodyAsync(req).ConfigureAwait(false);
                var reqDto = JsonConvert.DeserializeObject<TestEventRequest>(body, JsonSettings);
                object result = await RunOnMainThreadAsync(() =>
                {
                    if (reqDto?.Scene == null || reqDto.Event == null)
                        return (object)new { ok = false, error = "Scene または Event が空です。" };

                    Player target = ResolveTargetPlayer();
                    EnsurePreviewSession(reqDto.Scene, target, lockMovement: false, applyCamera: false);
                    previewSession.ExecuteGameEvent(reqDto.Event);
                    return new { ok = true, message = $"イベント '{reqDto.Event.Type}' をテスト発火しました。" };
                }, token).ConfigureAwait(false);
                WriteJson(res, 200, result);
                return;
            }

            WriteJson(res, 404, new { ok = false, error = $"Unknown route: {method} {path}" });
        }
        catch (Exception exception)
        {
            try
            {
                if (exception is StudioRequestException requestException)
                    WriteJson(res, requestException.StatusCode, new { ok = false, error = requestException.Error });
                else
                    WriteJson(res, 500, new { ok = false, error = exception.Message });
            }
            catch { /* ignored */ }
        }
        finally
        {
            try { res.OutputStream.Close(); } catch { /* ignored */ }
        }
    }

    // ───────────────────────────────
    // メインスレッド実行ハンドラ
    // ───────────────────────────────

    private static Player ResolveTargetPlayer()
    {
        if (targetPlayerNetId != 0)
        {
            Player exact = Player.List.FirstOrDefault(p => p.IsSafePlayer() && !p.IsNPC && p.GetNetId() == targetPlayerNetId);
            if (exact != null)
                return exact;
        }

        Player fallback = Player.List.FirstOrDefault(p => p.IsSafePlayer() && !p.IsNPC && p.IsVerified);
        if (fallback != null)
            targetPlayerNetId = fallback.GetNetId();

        return fallback;
    }

    private static object BuildStatusPayload(long sinceEventId)
    {
        Player target = ResolveTargetPlayer();
        List<object> players =
        [
            .. Player.List
                .Where(p => p.IsSafePlayer() && !p.IsNPC && p.IsVerified)
                .Select(p => (object)new
                {
                    id = p.Id,
                    nickname = p.Nickname,
                    role = p.Role.Type.ToString(),
                    room = p.CurrentRoom?.Type.ToString() ?? "Unknown",
                })
        ];

        object targetPose = null;
        if (target != null)
        {
            targetPose = new
            {
                id = target.Id,
                nickname = target.Nickname,
                role = target.Role.Type.ToString(),
                room = target.CurrentRoom?.Type.ToString() ?? "Unknown",
                roomUnique = target.CurrentRoom != null && FilmmakerScene.IsUniqueRoom(target.CurrentRoom.Type),
                position = SceneVec3.From(target.Position),
                rotation = SceneEuler.From(target.CameraTransform.rotation),
            };
        }

        List<RemoteEventPayload> pendingRemoteEvents;
        lock (RemoteLock)
        {
            if (sinceEventId > 0)
                RemoteEvents.RemoveAll(e => e.Id <= sinceEventId);

            pendingRemoteEvents = [.. RemoteEvents];
        }

        return new
        {
            ok = true,
            protocol = 3,
            url = Url,
            roundState = Round.IsLobby ? "Lobby" : Round.IsStarted ? "InProgress" : "Ended",
            activeLobbyAnimation = WaitingForPlayersLobbyHandler.ActiveAnimationName,
            previewPlaying = previewSession is { IsDisposed: false, IsPlaying: true },
            previewTime = previewSession is { IsDisposed: false } ? previewSession.CurrentTime : 0f,
            recording = FilmmakerStudioRecorder.PhaseName,
            target = targetPose,
            players,
            remoteEvents = pendingRemoteEvents,
        };
    }

    private static object ApplyStudioState(StudioStateRequest req)
    {
        if (req == null)
            return new { ok = true };

        remoteControlEnabled = req.RemoteEnabled;
        remoteArmedLabel = string.IsNullOrWhiteSpace(req.ArmedLabel) ? "Camera" : req.ArmedLabel;
        remoteArmedIsActor = req.ArmedIsActor;
        remoteCamPreview = req.CamPreview;
        remotePlayhead = req.Time;
        remoteDuration = req.Duration > 0f ? req.Duration : 15f;
        remoteAutoStep = req.AutoStep;
        remoteStudioPlaying = req.Playing;

        if (!string.IsNullOrWhiteSpace(req.Hint))
        {
            Player target = ResolveTargetPlayer();
            target?.ShowHint($"<size=22>{req.Hint}</size>", 2.2f);
        }

        return new { ok = true };
    }

    /// <summary>
    /// Studio 稼働中にゲーム内から直接キーフレーム操作・再生・シークを行うリモコン入力。
    /// Noclip の既定キー (LeftAlt) には干渉しません。
    /// </summary>
    internal static bool TryHandleRemoteKeybind(Player player, int settingId)
    {
        if (!IsRunning || !remoteControlEnabled || !player.IsSafePlayer() || player.IsNPC)
            return false;

        Player target = ResolveTargetPlayer();
        if (target == null || target.GetNetId() != player.GetNetId())
            return false;

        bool isRecording = FilmmakerStudioRecorder.Phase is FilmmakerStudioRecorder.RecordPhase.Armed
            or FilmmakerStudioRecorder.RecordPhase.Recording;

        string action = null;
        object capture = null;
        string feedback = null;

        if (settingId == ServerSpecifics.SuicideButtonKeybindSettingId)
        {
            action = "key";
            capture = CaptureTargetPose(string.Empty, remoteArmedIsActor);
            feedback = $"<color=#8fdcff>● Key</color> ({remoteArmedLabel})";
        }
        else if (settingId == ServerSpecifics.ItemModeSwitchKeybindSettingId)
        {
            action = "cut";
            capture = CaptureTargetPose(string.Empty, remoteArmedIsActor);
            feedback = $"<color=#ffaa33>✂ Cut</color> ({remoteArmedLabel})";
        }
        else if (settingId == ServerSpecifics.CannedChatKeybindSettingId)
        {
            if (isRecording)
            {
                action = "stop_record";
                feedback = "<color=#ff6666>■ 録画停止</color>";
            }
            else
            {
                action = "hold";
                feedback = $"<color=#cccccc>⏸ Hold</color> ({remoteArmedLabel})";
            }
        }
        else if (settingId == ServerSpecifics.AbilitySwitchKeybindSettingId)
        {
            if (isRecording)
            {
                action = "stop_record";
                feedback = "<color=#ff6666>■ 録画停止</color>";
            }
            else
            {
                action = "play_toggle";
                feedback = remoteStudioPlaying ? "<color=#cccccc>⏸ 一時停止</color>" : "<color=#55dd77>▶ 再生</color>";
            }
        }
        else if (settingId == ServerSpecifics.AbilityOptionPreviousKeybindSettingId)
        {
            action = "step_back";
        }
        else if (settingId == ServerSpecifics.AbilityOptionNextKeybindSettingId)
        {
            action = "step_fwd";
        }
        else if (settingId == ServerSpecifics.ProximityChatKeybindSettingId)
        {
            action = "toggle_cam_preview";
            feedback = remoteCamPreview ? "<color=#8fdcff>✈ Fly Free</color>" : "<color=#55dd77>🎥 Camera Preview</color>";
        }

        if (action == null)
            return false;

        lock (RemoteLock)
        {
            nextRemoteEventId++;
            RemoteEvents.Add(new RemoteEventPayload
            {
                Id = nextRemoteEventId,
                Action = action,
                Capture = capture,
            });
            if (RemoteEvents.Count > 64)
                RemoteEvents.RemoveRange(0, RemoteEvents.Count - 64);
        }

        if (!string.IsNullOrEmpty(feedback))
            player.ShowHint($"<size=23>[Studio] {feedback}</size>", 1.8f);

        return true;
    }

    private static void ResetRemoteState()
    {
        lock (RemoteLock)
        {
            RemoteEvents.Clear();
            nextRemoteEventId = 0;
        }
        remoteControlEnabled = true;
        remoteArmedLabel = "Camera";
        remoteArmedIsActor = false;
        remoteCamPreview = true;
        remotePlayhead = 0f;
        remoteDuration = 15f;
        remoteAutoStep = 1f;
        remoteStudioPlaying = false;
    }

    private static void CleanupLegacyTokenFile()
    {
        try
        {
            string legacyPath = Path.Combine(FilmmakerAnimationStorage.DirectoryPath, ".studio-token");
            if (File.Exists(legacyPath))
                File.Delete(legacyPath);
        }
        catch { /* ignored */ }
    }

    private static object BuildCatalogPayload()
    {
        string[] roles =
        [
            "ClassD", "Scientist", "FacilityGuard", "Tutorial",
            "NtfPrivate", "NtfSergeant", "NtfSpecialist", "NtfCaptain",
            "ChaosConscript", "ChaosRifleman", "ChaosMarauder", "ChaosRepressor",
            "Scp173", "Scp049", "Scp0492", "Scp096", "Scp106", "Scp939", "Scp3114",
        ];

        string[] rooms =
        [
            .. Enum.GetNames(typeof(RoomType))
                .Where(n => n != nameof(RoomType.Unknown))
                .OrderBy(n => n, StringComparer.Ordinal)
        ];

        // Studio がアクターの Items の綴りを確かめるのに使う。
        string[] items =
        [
            .. Enum.GetNames(typeof(ItemType))
                .Where(n => n != nameof(ItemType.None))
                .OrderBy(n => n, StringComparer.Ordinal)
        ];

        List<string> audioFiles = [];
        try
        {
            string audioRoot = SpeakerApi.AudioDirectory;
            if (Directory.Exists(audioRoot))
            {
                foreach (string file in Directory.GetFiles(audioRoot, "*.ogg", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(audioRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Replace('\\', '/');
                    audioFiles.Add(rel);
                }

                audioFiles.Sort(StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { /* ignored */ }

        string[] doors =
        [
            .. Enum.GetNames(typeof(DoorType))
                .Where(n => !n.StartsWith("Unknown", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.Ordinal)
        ];

        string[] eventTypes =
        [
            "Cassie", "Hint", "Broadcast", "Door", "Explosion", "FlickerLights", "Warhead", "Schematic", "CustomCue",
            "Title", "Fade", "Flash", "Letterbox", "Punch", "ViewerEffect", "Mix", "Vehicle", "Tesla", "Smoke", "Clear",
        ];

        return new
        {
            ok = true,
            roles,
            rooms,
            doors,
            eventTypes,
            items,
            audioFiles,
        };
    }

    private static object BuildSceneListPayload()
    {
        return new
        {
            ok = true,
            scenes = FilmmakerSceneStorage.GetSceneNames(),
            legacyClips = FilmmakerAnimationStorage.GetAnimationNames(),
            codeAnimations = FilmmakerAnimation.GetNames(),
            activeLobby = WaitingForPlayersLobbyHandler.ActiveAnimationName,
        };
    }

    /// <summary>
    /// ビューアの姿勢を取ります。<paramref name="aim"/> なら見ている床の上に人が立つ位置と、そこから
    /// ビューアの方を向いた向きを返します (アクターの配置用。床に当たらなければビューアの足元)。
    /// </summary>
    private static object CaptureTargetPose(string anchorRoom, bool aim)
    {
        Player target = ResolveTargetPlayer();
        if (target == null)
            return new { ok = false, error = "操作対象のプレイヤーがサーバーに接続されていません。" };

        Vector3 position = target.Position;
        Quaternion rotation = target.CameraTransform.rotation;
        Room current = target.CurrentRoom;
        bool aimed = false;
        float distance = 0f;
        if (aim)
        {
            Transform cam = target.CameraTransform;
            if (TryAimFloor(cam, out Vector3 floor, out distance))
            {
                position = floor + Vector3.up * StandHeight(target);
                current = Room.Get(floor) ?? current;
                aimed = true;
            }

            Vector3 toViewer = cam.position - position;
            toViewer.y = 0f;
            rotation = toViewer.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(toViewer.normalized, Vector3.up)
                : Quaternion.Euler(0f, cam.eulerAngles.y, 0f);
        }

        // マップに 1 つしかない部屋にいれば、その部屋を基準に保存する（別シードでも同じ場所になる）。
        string room = current?.Type.ToString() ?? string.Empty;
        bool unique = current != null && FilmmakerScene.IsUniqueRoom(current.Type);
        SceneRoomRef roomRef = FilmmakerRoomResolver.Describe(current);
        Vector3 localPos = position;
        Quaternion localRot = rotation;
        if (roomRef != null)
        {
            Quaternion inverse = Quaternion.Inverse(current.Rotation);
            localPos = inverse * (position - current.Position);
            localRot = inverse * rotation;
        }

        return new
        {
            ok = true,
            room,
            roomRef,
            currentRoom = current?.Type.ToString() ?? "Unknown",
            roomUnique = unique,
            anchorResolved = roomRef != null,
            position = SceneVec3.From(localPos),
            rotation = SceneEuler.From(localRot),
            aimed,
            distance,
        };
    }

    /// <summary>視線の先の床。壁に当たったら壁から少し離れて真下の床を探す。</summary>
    private static bool TryAimFloor(Transform cam, out Vector3 floor, out float distance)
    {
        floor = default;
        distance = 0f;
        if (!Physics.Raycast(cam.position, cam.forward, out RaycastHit hit, 80f, FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore))
            return false;

        distance = hit.distance;
        if (hit.normal.y >= 0.6f)
        {
            floor = hit.point;
            return true;
        }

        Vector3 probe = hit.point + hit.normal * 0.4f + Vector3.up * 0.2f;
        if (Physics.Raycast(probe, Vector3.down, out RaycastHit down, 6f, FpcStateProcessor.Mask, QueryTriggerInteraction.Ignore) && down.normal.y >= 0.6f)
        {
            floor = down.point;
            return true;
        }

        return false;
    }

    /// <summary>立っている人の足元から <see cref="Player.Position"/> までの高さ。</summary>
    private static float StandHeight(Player player)
    {
        if (player.ReferenceHub.roleManager.CurrentRole is IFpcRole fpc && fpc.FpcModule?.CharController is { } controller)
            return controller.height * 0.5f - controller.center.y;

        return 0.96f;
    }

    private static object StartRecording(RecordStartRequest req)
    {
        if (req?.Scene == null || string.IsNullOrWhiteSpace(req.ActorId))
            return new { ok = false, error = "Scene または ActorId が空です。" };

        if (req.Scene.Actors?.Any(a => a.Id == req.ActorId) != true)
            return new { ok = false, error = $"アクター '{req.ActorId}' がシーンにありません。" };

        Player target = ResolveTargetPlayer();
        if (target == null)
            return new { ok = false, error = "操作対象のプレイヤーがサーバーに接続されていません。" };

        EnsurePreviewSession(req.Scene, target, lockMovement: false, applyCamera: false);
        previewSession.ApplyCamera = false;
        previewSession.SetMovementLock(false);
        previewSession.Scrub(req.Scene, req.FromTime, applyCamera: false);
        FilmmakerStudioRecorder.Arm(previewSession, target, req.ActorId, req.FromTime);
        return new { ok = true };
    }

    private static object TeleportTarget(TeleportRequest req)
    {
        Player target = ResolveTargetPlayer();
        if (target == null || req?.Position == null)
            return new { ok = false, error = "対象プレイヤーまたは座標が不正です。" };

        var tempScene = new FilmmakerScene { AnchorRoom = req.AnchorRoom ?? string.Empty };
        Vector3 lp = req.Position.ToVector3();
        Quaternion lr = (req.Rotation ?? new SceneEuler()).ToQuaternion();
        Vector3 wp;
        Quaternion wr;
        if (req.RoomRef != null)
        {
            if (string.IsNullOrWhiteSpace(req.RoomRef.Id))
                return new { ok = false, error = "That room is not in this map" };
            tempScene.RoomRefs = [req.RoomRef];
            tempScene.RoomFallback = "skip";
            if (!tempScene.TryToWorld(lp, lr, req.Room, req.RoomRef.Id, out wp, out wr))
                return new { ok = false, error = "That room is not in this map" };
        }
        else tempScene.ToWorld(lp, lr, req.Room, out wp, out wr);

        target.IsNoclipEnabled = true;
        FilmmakerScenePlayer.ApplyPoseToPlayer(target, wp, wr);

        return new { ok = true };
    }

    private static object HandleScrub(ScrubRequest req)
    {
        if (req?.Scene == null)
            return new { ok = false, error = "Scene payload is missing." };

        Player target = ResolveTargetPlayer();
        EnsurePreviewSession(req.Scene, target, lockMovement: false, applyCamera: req.ApplyCamera);
        previewSession.ApplyCamera = req.ApplyCamera;
        previewSession.SetMovementLock(false);
        previewSession.Scrub(req.Scene, req.Time, applyCamera: req.ApplyCamera);

        return new { ok = true, time = previewSession.CurrentTime };
    }

    private static object HandlePlay(PlayRequest req)
    {
        if (req?.Scene == null)
            return new { ok = false, error = "Scene payload is missing." };

        Player target = ResolveTargetPlayer();
        FilmmakerStudioRecorder.Cancel();
        bool shouldLock = req.LockCamera && req.ApplyCamera;
        EnsurePreviewSession(req.Scene, target, lockMovement: shouldLock, applyCamera: req.ApplyCamera);
        previewSession.ApplyCamera = req.ApplyCamera;
        previewSession.SetMovementLock(shouldLock);
        previewSession.Scrub(req.Scene, req.FromTime, applyCamera: req.ApplyCamera);
        previewSession.Play(req.FromTime);

        return new { ok = true, time = previewSession.CurrentTime };
    }

    private static void EnsurePreviewSession(FilmmakerScene scene, Player target, bool lockMovement, bool applyCamera)
    {
        if (previewSession != null && !previewSession.IsDisposed)
        {
            if (target != null)
            {
                if (!target.IsNoclipEnabled)
                    target.IsNoclipEnabled = true;
                previewSession.AddViewer(target, applyCamera);
            }
            return;
        }

        if (target != null && !target.IsNoclipEnabled)
            target.IsNoclipEnabled = true;

        previewSession = FilmmakerScenePlayer.Start(
            scene,
            [],
            loop: scene.Loop,
            lockMovement: lockMovement,
            autoPlay: false);
        previewSession.ApplyCamera = applyCamera;
        if (target != null)
            previewSession.AddViewer(target, applyCamera);
    }

    private static object ListActorActions(ActorActionListRequest req)
    {
        if (previewSession == null || previewSession.IsDisposed)
            return new { ok = false, error = "先にタイムラインを 1 回クリックしてダミーをスポーンさせてください。", actions = Array.Empty<string>() };

        if (!previewSession.TryGetSpawnedActor(req?.ActorId, out Npc npc))
            return new { ok = false, error = "対象アクターのダミーがまだ準備中です（1 秒後に再試行してください）。", actions = Array.Empty<string>() };

        string[] paths = [.. DummyActions.List(npc).Select(entry => entry.Path)];
        return new { ok = true, actions = paths };
    }

    // ───────────────────────────────
    // HTTP ユーティリティ
    // ───────────────────────────────

    /// <summary>48kHz サンプルから 1 秒あたり <paramref name="pointsPerSecond"/> 個のピーク (0〜255) を作ります。</summary>
    private static int[] BuildPeaks(float[] samples, int pointsPerSecond)
    {
        int bucket = Mathf.Max(1, 48000 / pointsPerSecond);
        int count = (samples.Length + bucket - 1) / bucket;
        var peaks = new int[count];
        for (int i = 0; i < count; i++)
        {
            float peak = 0f;
            int end = Mathf.Min(samples.Length, (i + 1) * bucket);
            for (int j = i * bucket; j < end; j++)
            {
                float v = Mathf.Abs(samples[j]);
                if (v > peak)
                    peak = v;
            }

            // 平方根で小さな音も見えるようにする。
            peaks[i] = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(Mathf.Clamp01(peak)) * 255f), 0, 255);
        }

        return peaks;
    }

    private static string LoadStudioHtml()
    {
        if (!string.IsNullOrEmpty(cachedStudioHtml))
            return cachedStudioHtml;

        Assembly asm = Assembly.GetExecutingAssembly();
        using Stream stream = asm.GetManifestResourceStream(EmbeddedHtmlResourceName);
        if (stream == null)
            return "<!doctype html><html><body><h1>Filmmaker Studio UI resource not found.</h1></body></html>";

        using var reader = new StreamReader(stream, Encoding.UTF8);
        cachedStudioHtml = reader.ReadToEnd();
        return cachedStudioHtml;
    }

    private static async Task<string> ReadBodyAsync(HttpListenerRequest req)
    {
        byte[] bytes = await ReadBodyBytesAsync(req, 8L * 1024 * 1024).ConfigureAwait(false);
        return (req.ContentEncoding ?? Encoding.UTF8).GetString(bytes);
    }

    private static async Task<byte[]> ReadBodyBytesAsync(HttpListenerRequest req, long limit)
    {
        if (req.ContentLength64 > limit) throw new StudioRequestException(413, "body-too-large");
        using (var output = new MemoryStream())
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await req.InputStream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > limit) throw new StudioRequestException(413, "body-too-large");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
    }

    private static string TemplatesDirectory => Path.Combine(FilmmakerAnimationStorage.DirectoryPath, "templates");

    private static bool TryGetTemplatePath(string input, out string path, out string error)
    {
        path = null;
        if (!FilmmakerAnimationStorage.TryNormalizeName(input, out string name, out error)) return false;
        Directory.CreateDirectory(TemplatesDirectory);
        path = Path.GetFullPath(Path.Combine(TemplatesDirectory, name + FilmmakerSceneStorage.FileSuffix));
        string root = Path.GetFullPath(TemplatesDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { error = "Template path escaped directory."; return false; }
        return true;
    }

    private static string[] GetTemplateNames()
    {
        if (!Directory.Exists(TemplatesDirectory)) return Array.Empty<string>();
        return Directory.GetFiles(TemplatesDirectory, "*" + FilmmakerSceneStorage.FileSuffix)
            .Select(Path.GetFileName).Select(file => file.Substring(0, file.Length - FilmmakerSceneStorage.FileSuffix.Length))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static byte[] CreateSceneBundle(string name, FilmmakerScene scene)
    {
        var clipBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        string audioRoot = Path.GetFullPath(SpeakerApi.AudioDirectory);
        foreach (string clip in scene.Audio.Select(a => a.ClipPath).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsSafeClipPath(clip)) { missing.Add(clip); continue; }
            string full = Path.GetFullPath(Path.Combine(audioRoot, clip.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsWithin(audioRoot, full) || !File.Exists(full)) { missing.Add(clip); continue; }
            clipBytes[clip.Replace('\\', '/')] = File.ReadAllBytes(full);
        }

        using (var memory = new MemoryStream())
        {
            using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
            {
                WriteZipEntry(archive, "manifest.json", JsonConvert.SerializeObject(new { formatVersion = scene.FormatVersion, name, clips = clipBytes.Keys.OrderBy(x => x).ToArray(), missingClips = missing }, JsonSettings));
                WriteZipEntry(archive, "scene.json", JsonConvert.SerializeObject(scene, JsonSettings));
                foreach (var clip in clipBytes) WriteZipEntry(archive, "audio/" + clip.Key, clip.Value);
            }
            return memory.ToArray();
        }
    }

    private static object ImportSceneBundle(string requestedName, byte[] bytes)
    {
        if (!FilmmakerAnimationStorage.TryNormalizeName(requestedName, out string baseName, out string nameError))
            return new { ok = false, error = nameError };
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (var input = new MemoryStream(bytes))
        using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
        {
            long total = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string entryName = entry.FullName;
                if (!IsValidBundleEntry(entryName) || entries.ContainsKey(entryName))
                    return new { ok = false, error = "Invalid or duplicate zip entry." };
                // Count what is actually inflated: a crafted archive can understate entry.Length.
                using (var stream = entry.Open())
                using (var output = new MemoryStream())
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                        if (total > 64L * 1024 * 1024) return new { ok = false, error = "Bundle expands beyond the import limit." };
                        output.Write(buffer, 0, read);
                    }
                    entries.Add(entryName, output.ToArray());
                }
            }
        }
        if (!entries.TryGetValue("scene.json", out byte[] sceneData) || !entries.ContainsKey("manifest.json"))
            return new { ok = false, error = "Bundle must contain manifest.json and scene.json." };
        FilmmakerScene scene;
        try { scene = JsonConvert.DeserializeObject<FilmmakerScene>(Encoding.UTF8.GetString(sceneData), JsonSettings); }
        catch { return new { ok = false, error = "Invalid scene JSON." }; }
        if (scene == null) return new { ok = false, error = "Invalid scene JSON." };
        scene.Normalize();
        string unique = baseName;
        int suffix = 2;
        while (FilmmakerSceneStorage.Exists(unique)) unique = baseName + " " + suffix++;
        scene.Name = unique;
        if (!FilmmakerSceneStorage.TrySave(scene, out _, out string saveError)) return new { ok = false, error = saveError };

        var added = new List<string>(); var skipped = new List<string>(); var conflicts = new List<string>();
        string audioRoot = Path.GetFullPath(SpeakerApi.AudioDirectory);
        foreach (var entry in entries.Where(e => e.Key.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)))
        {
            string clip = entry.Key.Substring("audio/".Length);
            if (!IsSafeClipPath(clip)) { TryDeleteImportedScene(unique); return new { ok = false, error = "Invalid audio path." }; }
            string full = Path.GetFullPath(Path.Combine(audioRoot, clip.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsWithin(audioRoot, full)) { TryDeleteImportedScene(unique); return new { ok = false, error = "Invalid audio path." }; }
            if (!File.Exists(full))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                StudioFileIO.WriteAtomic(full, entry.Value); added.Add(clip);
            }
            else if (StudioFileIO.Sha256(File.ReadAllBytes(full)) == StudioFileIO.Sha256(entry.Value)) skipped.Add(clip);
            else conflicts.Add(clip);
        }
        return new { ok = true, name = unique, addedClips = added, skippedClips = skipped, conflicts };
    }

    private static void TryDeleteImportedScene(string name) { FilmmakerSceneStorage.TryDelete(name, out _); }
    private static bool IsSafeClipPath(string path) => !string.IsNullOrWhiteSpace(path) && !path.Contains("\\") && !Path.IsPathRooted(path) &&
        path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) && path.Split('/').All(part => part.Length > 0 && part != "." && part != "..");
    private static bool IsValidBundleEntry(string path) => path == "manifest.json" || path == "scene.json" ||
        (path.StartsWith("audio/", StringComparison.Ordinal) && IsSafeClipPath(path.Substring("audio/".Length)));
    private static bool IsWithin(string root, string path) => path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static void WriteZipEntry(ZipArchive archive, string name, string value) => WriteZipEntry(archive, name, Encoding.UTF8.GetBytes(value));
    private static void WriteZipEntry(ZipArchive archive, string name, byte[] bytes)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
        using (Stream stream = entry.Open()) stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteJson(HttpListenerResponse res, int statusCode, object payload)
        => WriteText(res, statusCode, "application/json; charset=utf-8", JsonConvert.SerializeObject(payload, JsonSettings));

    private static void WriteText(HttpListenerResponse res, int statusCode, string contentType, string body)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(body ?? string.Empty);
        res.StatusCode = statusCode;
        res.ContentType = contentType;
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes, 0, bytes.Length);
    }

    private sealed class StudioRequestException : Exception { public int StatusCode { get; } public string Error { get; } public StudioRequestException(int statusCode, string error) { StatusCode = statusCode; Error = error; } }
    private sealed class SceneRequest { public FilmmakerScene Scene { get; set; } }
    private sealed class SceneSaveRequest { public FilmmakerScene Scene { get; set; } public string BaseRevision { get; set; } public bool? Force { get; set; } }
    private sealed class TargetRequest { public int PlayerId { get; set; } }
    internal static object CheckScene(FilmmakerScene scene)
    {
        if (scene == null) return new { ok = false, protocol = 3, error = "missing-scene" };
        scene.Normalize();
        var refs = scene.RoomRefs.Select(reference =>
        {
            SceneRoomResolution result = FilmmakerRoomResolver.Resolve(scene, reference.Id);
            SceneRoomRef resolved = FilmmakerRoomResolver.Describe(result.Room);
            return new { id = reference.Id, status = result.Status, resolvedType = resolved?.Type, coords = resolved?.Coords, candidates = result.Candidates };
        }).ToArray();
        string[] missingClips = scene.Audio.Select(x => x.ClipPath).Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct().Where(x => SpeakerApi.GetClipDuration(x) <= 0f && !SpeakerApi.TryLoadClip(x)).ToArray();
        string[] unknownItems = scene.Actors.SelectMany(a => a.Items).Where(x => !Enum.TryParse(x, true, out ItemType item) || !Enum.IsDefined(typeof(ItemType), item) || item == ItemType.None).Distinct().ToArray();
        string[] unknownRoles = scene.Actors.Select(a => a.Role).Where(x => !Enum.TryParse(x, true, out RoleTypeId role) || !Enum.IsDefined(typeof(RoleTypeId), role) || role == RoleTypeId.None).Distinct().ToArray();
        return new { ok = true, protocol = 3, refs, missingClips, unknownItems, unknownRoles };
    }

    private sealed class CheckRequest { public FilmmakerScene Scene { get; set; } }
    private sealed class CaptureRequest { public string AnchorRoom { get; set; } public bool Aim { get; set; } }
    private sealed class RecordStartRequest { public FilmmakerScene Scene { get; set; } public string ActorId { get; set; } public float FromTime { get; set; } }
    private sealed class TeleportRequest { public string AnchorRoom { get; set; } public string Room { get; set; } public SceneRoomRef RoomRef { get; set; } public SceneVec3 Position { get; set; } public SceneEuler Rotation { get; set; } }
    private sealed class SeekRequest { public float Time { get; set; } public bool ApplyCamera { get; set; } = true; }
    private sealed class RenameRequest { public string NewName { get; set; } }
    private sealed class WaveformRequest { public string Clip { get; set; } public int PointsPerSecond { get; set; } = 50; }
    private sealed class ScrubRequest { public FilmmakerScene Scene { get; set; } public float Time { get; set; } public bool ApplyCamera { get; set; } = true; }
    private sealed class PlayRequest { public FilmmakerScene Scene { get; set; } public float FromTime { get; set; } public bool ApplyCamera { get; set; } = true; public bool LockCamera { get; set; } = true; }
    private sealed class ActorActionListRequest { public string ActorId { get; set; } }
    private sealed class FireActionRequest { public string ActorId { get; set; } public string Path { get; set; } }
    private sealed class TestEventRequest { public FilmmakerScene Scene { get; set; } public SceneGameEvent Event { get; set; } }
    private sealed class StudioStateRequest
    {
        public bool RemoteEnabled { get; set; } = true;
        public string ArmedLabel { get; set; }
        public bool ArmedIsActor { get; set; }
        public bool CamPreview { get; set; } = true;
        public float Time { get; set; }
        public float Duration { get; set; } = 15f;
        public float AutoStep { get; set; } = 1f;
        public bool Playing { get; set; }
        public string Hint { get; set; }
    }
    private sealed class RemoteEventPayload
    {
        public long Id { get; set; }
        public string Action { get; set; }
        public object Capture { get; set; }
    }
}

/// <summary>
/// プラグイン終了時にローカル Studio サーバーを必ず停止します。
/// </summary>
public sealed class FilmmakerStudioLifecycle : EventHandlerBase
{
    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += OnRestartingRound;
        base.RegisterEvents();
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= OnRestartingRound;
        FilmmakerStudioServer.Stop();
        base.UnregisterEvents();
    }

    private static void OnRestartingRound()
    {
        // Studio HTTP サーバー自体は生かしつつ、前ラウンドのプレビュー実体だけ片付ける。
        FilmmakerScenePlayer.StopAll();
    }
}
