using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommandSystem;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Structs;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;
using ServerHandlers = Exiled.Events.Handlers.Server;

namespace Slafight_Plugin_EXILED.API.Core.Commands;

/// <summary>音声の再生、停止、一覧表示を行います。</summary>
public sealed class AudioCommand : CommandBase
{
    private static readonly Dictionary<string, string> ActivePlaybacks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PendingPlaybacks = new(StringComparer.OrdinalIgnoreCase);
    private static int _nextId;

    public override Type Parent => typeof(RootCommand);
    public override string Command => "audio";
    public override string[] Aliases { get; } = ["sound"];
    public override string Usage => "audio <play <file|url> [here|player <id>|global] [volume] [loop] [range]|stop <id|all>|list>";
    public override string Description => "音声を再生し、再生中の音声を停止・一覧表示します。";

    protected override bool OnExecute(out string response)
    {
        if (Arguments.Count == 0)
        {
            response = "使い方: slc audio <play <file|url> [here|player <id>|global] [volume] [loop] [range]|stop <id|all>|list>";
            return false;
        }

        switch (Arguments.At(0).ToLowerInvariant())
        {
            case "play": return Play(out response);
            case "stop": return Stop(out response);
            case "list": return List(out response);
            default:
                response = "使用できる操作: play / stop / list";
                return false;
        }
    }

    private bool Play(out string response)
    {
        if (Sender is null || !Sender.IsSafePlayer())
        {
            response = "この操作は安全なゲーム内プレイヤーから実行してください。";
            return false;
        }

        if (!TryGetArgument(1, out string source))
        {
            response = "使い方: slc audio play <file|url> [here|player <id>|global] [volume] [loop] [range]";
            return false;
        }

        int index = 2;
        string mode = "here";
        Player target = null;
        if (TryGetArgument(index, out string modeArg) &&
            (modeArg.Equals("here", StringComparison.OrdinalIgnoreCase) ||
             modeArg.Equals("global", StringComparison.OrdinalIgnoreCase) ||
             modeArg.Equals("player", StringComparison.OrdinalIgnoreCase)))
        {
            mode = modeArg.ToLowerInvariant();
            index++;
            if (mode == "player")
            {
                if (!TryGetPlayer(index++, out target) || target is null || !target.IsSafePlayer())
                {
                    response = "指定したプレイヤーが見つからないか、安全な対象ではありません。";
                    return false;
                }
            }
        }

        float volume = 1f;
        float range = 20f;
        bool hasVolume = false;
        bool loop = false;
        for (; index < Arguments.Count; index++)
        {
            string option = Arguments.At(index);
            if (option.Equals("loop", StringComparison.OrdinalIgnoreCase) || option.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                loop = true;
                continue;
            }

            if (option.Equals("once", StringComparison.OrdinalIgnoreCase) || option.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                loop = false;
                continue;
            }

            if (!float.TryParse(option, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            {
                response = $"不明な音声オプションです: {option}";
                return false;
            }

            if (!hasVolume)
            {
                volume = value;
                hasVolume = true;
            }
            else
            {
                range = value;
            }
        }

        if (volume < 0f || volume > 10f || range < 1f || range > 500f)
        {
            response = "音量は 0〜10、範囲は 1〜500 の値を指定してください。";
            return false;
        }

        bool isUrl = YtDlpApi.IsSupportedUrl(source);
        if (!isUrl && !IsSafeAudioFile(source))
        {
            response = $"音声ファイルが見つからないか、音声フォルダー外を指定しています: {source}";
            return false;
        }

        string id = $"SlcAudio_{++_nextId}_{DateTime.UtcNow.Ticks}";
        Vector3 position = mode == "player" ? target.Position : Sender.Position;
        bool spatial = mode != "global";
        IEnumerable<Player> targets = mode == "player" ? [target] : null;
        if (isUrl)
        {
            PendingPlaybacks.Add(id);
            RoundScope.Current.OnEnd(() => CancelPending(id));
            RoundScope.Current.Track(Timing.RunCoroutine(DownloadAndPlay(source, id, position, spatial, range, volume, loop, targets, InterfaceSender)));
            response = $"音声を取得しています。ID: {id}";
            return true;
        }

        Predicate<Player> listenerFilter = targets is null ? null : player => targets.Contains(player);
        Playback playback = loop
            ? SpeakerApi.PlayLoop(source, id, position, isSpatial: spatial, maxDistance: range, minDistance: 1f,
                volume: volume, listeners: listenerFilter)
            : SpeakerApi.Play(source, id, position, destroyOnEnd: true, isSpatial: spatial, maxDistance: range,
                minDistance: 1f, volume: volume, listeners: listenerFilter);
        if (!playback.IsValid)
        {
            response = "音声を再生できませんでした。ファイル形式とサーバーログを確認してください。";
            return false;
        }

        ActivePlaybacks[id] = source;
        RoundScope.Current.OnEnd(() => ForgetAndStop(id));
        response = $"再生を開始しました。ID: {id} / モード: {mode} / 音量: {volume:0.##} / 範囲: {range:0.##}m / ループ: {(loop ? "あり" : "なし")}";
        return true;
    }

    private static IEnumerator<float> DownloadAndPlay(string url, string id, Vector3 position, bool spatial, float range, float volume, bool loop, IEnumerable<Player> targets, ICommandSender sender)
    {
        Task<float[]> task = Task.Run(() => MediaProcessingApi.GetAudioSamplesFromUrl(url));
        while (!task.IsCompleted)
            yield return Timing.WaitForOneFrame;

        PendingPlaybacks.Remove(id);
        if (task.IsFaulted || task.IsCanceled)
        {
            sender?.Respond($"音声の取得に失敗しました: {task.Exception?.GetBaseException().Message ?? "処理がキャンセルされました"}", false);
            yield break;
        }

        if (!ActivePlaybacks.ContainsKey(id) && !PendingPlaybacks.Contains(id))
            yield break;

        Playback playback = SpeakerApi.PlaySamples(id, task.Result, position,
            isSpatial: spatial, maxDistance: range, minDistance: 1f, volume: volume,
            loop: loop, targets: targets, destroyOnEnd: !loop);
        if (!playback.IsValid)
        {
            sender?.Respond("取得した音声を再生できませんでした。", false);
            yield break;
        }

        ActivePlaybacks[id] = url;
        RoundScope.Current.OnEnd(() => ForgetAndStop(id));
        sender?.Respond($"音声を再生しています。ID: {id}", false);
    }

    private bool Stop(out string response)
    {
        if (!TryGetArgument(1, out string id))
        {
            response = "使い方: slc audio stop <id|all>";
            return false;
        }

        if (id.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            int count = ActivePlaybacks.Count + PendingPlaybacks.Count;
            foreach (string playbackId in ActivePlaybacks.Keys.Concat(PendingPlaybacks).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
                ForgetAndStop(playbackId);
            response = $"管理中の音声 {count} 件を停止しました。";
            return true;
        }

        bool existed = ActivePlaybacks.ContainsKey(id) || PendingPlaybacks.Contains(id);
        ForgetAndStop(id);
        response = existed ? $"音声を停止しました: {id}" : $"管理中の音声 ID が見つかりません: {id}";
        return existed;
    }

    private static bool List(out string response)
    {
        if (ActivePlaybacks.Count == 0 && PendingPlaybacks.Count == 0)
        {
            response = "再生中または取得中の管理音声はありません。";
            return true;
        }

        response = "<b>管理中の音声</b>\n" + string.Join("\n", ActivePlaybacks.Select(pair => $"{pair.Key}: 再生中 ({pair.Value})")
            .Concat(PendingPlaybacks.Select(id => $"{id}: 取得中")));
        return true;
    }

    private static bool IsSafeAudioFile(string source)
    {
        try
        {
            string root = Path.GetFullPath(SpeakerApi.AudioDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(root, source));
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static void CancelPending(string id) => PendingPlaybacks.Remove(id);

    private static void ForgetAndStop(string id)
    {
        PendingPlaybacks.Remove(id);
        ActivePlaybacks.Remove(id);
        SpeakerApi.TryDestroy(id);
    }

    internal static void CleanupRound()
    {
        foreach (string id in ActivePlaybacks.Keys.Concat(PendingPlaybacks).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
            ForgetAndStop(id);
    }

    internal static void OnPlaybackStopped(SpeakerPlaybackStoppedEventArgs ev)
    {
        if (ev is not null && ev.Reason == SpeakerPlaybackEndReason.Completed)
            ActivePlaybacks.Remove(ev.AudioPlayerName);
    }
}

/// <summary>ラウンド終了時に管理音声をすべて停止します。</summary>
public sealed class AudioCommandLifecycle : EventHandlerBase
{
    public override void RegisterEvents()
    {
        ServerHandlers.RestartingRound += OnRestartingRound;
        SpeakerApi.PlaybackStopped += OnPlaybackStopped;
    }

    public override void UnregisterEvents()
    {
        ServerHandlers.RestartingRound -= OnRestartingRound;
        SpeakerApi.PlaybackStopped -= OnPlaybackStopped;
    }

    private static void OnRestartingRound() => AudioCommand.CleanupRound();
    private static void OnPlaybackStopped(SpeakerPlaybackStoppedEventArgs ev) => AudioCommand.OnPlaybackStopped(ev);
}
