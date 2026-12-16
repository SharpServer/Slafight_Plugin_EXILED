using Slafight_Plugin_EXILED.API.Structs;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CentralAuth;
using Exiled.API.Features;
using HarmonyLib;
using LabApi.Features.Audio;
using MEC;
using Mirror;
using UnityEngine;
using VoiceChat;
using VoiceChat.Codec;
using VoiceChat.Codec.Enums;
using VoiceChat.Networking;
using VoiceChat.Playbacks;
using LabSpeakerToy = LabApi.Features.Wrappers.SpeakerToy;

namespace Slafight_Plugin_EXILED.API.Features;

public static class SpeakerApi
{
    private const int PacketSize = VoiceChatSettings.PacketSizePerChannel;
    private const float MinimumAudibleDistance = 1f;
    private const int MaxOneShotVoices = 8;
    private const float PlaybackEndTailSeconds = 0.75f;

    /// <summary>クライアントの受信バッファ (0.5 秒) をあふれさせない上限。</summary>
    private const float MaxLeadSeconds = 0.3f;
    private static readonly Dictionary<string, CachedClip> ClipCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<Playback>> PlaybacksByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<LivePlayback>> LivePlaybacksByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, int> OneShotCursors = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<byte, CoroutineHandle> PlaybackStreams = new();
    private static readonly HashSet<byte> AllocatedControllerIds = [];
    private static readonly HashSet<long> EndingPlaybacks = [];
    private static readonly AccessTools.FieldRef<AudioTransmitter, double> TransmitTargetTime =
        AccessTools.FieldRefAccess<AudioTransmitter, double>("_targetTime");
    private static byte[]? silentFrame;

    private sealed class CachedClip
    {
        private float[]? oneShotSamples;

        public CachedClip(string name, float[] samples)
        {
            Name = name;
            Samples = samples;
            Duration = samples.Length * VoiceChatSettings.SampleToDuartionRate;
        }

        public string Name { get; }
        public float[] Samples { get; }
        public float Duration { get; }

        public float[] GetSamples(bool loop) => loop ? Samples : (oneShotSamples ??= PadFinalPacket(Samples));
    }

    public static string AudioDirectory => Plugin.Singleton.Config.AudioReferences;

    /// <summary>サンプルを送る直前に起きます。<see cref="SpeakerPlaybackStartingEventArgs.IsAllowed"/> で止められます。</summary>
    public static event Action<SpeakerPlaybackStartingEventArgs> PlaybackStarting;

    /// <summary>再生が始まり、<see cref="ExtendedSpeaker.CurrentPlayback"/> が入った直後に起きます。</summary>
    public static event Action<SpeakerPlaybackStartedEventArgs> PlaybackStarted;

    /// <summary>再生を片付ける直前に起きます。<see cref="SpeakerPlaybackStoppingEventArgs.IsAllowed"/> で止められます。</summary>
    public static event Action<SpeakerPlaybackStoppingEventArgs> PlaybackStopping;

    /// <summary>再生が終了した直後に起きます。自然終了した場合はスピーカーを残す設定でも発火します。</summary>
    public static event Action<SpeakerPlaybackStoppedEventArgs> PlaybackStopped;

    public static LivePlayback CreateLiveSpeaker(
        string audioPlayerName,
        Vector3 position,
        Transform? parent = null,
        string? speakerName = null,
        bool isSpatial = true,
        float maxDistance = 5f,
        float minDistance = MinimumAudibleDistance,
        float volume = 1f,
        Predicate<Player>? listeners = null)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName))
            throw new ArgumentException("Audio player name cannot be empty.", nameof(audioPlayerName));

        ExtendedSpeaker? speaker = null;
        var playback = default(LivePlayback);
        try
        {
            speaker = CreateSpeaker(position, parent, isSpatial, maxDistance, minDistance, volume, listeners);
            playback = new LivePlayback(audioPlayerName, speaker, speaker.ControllerId);
            AddLivePlayback(playback);
            return playback;
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] CreateLiveSpeaker failed for {audioPlayerName}: {ex.Message}");
            if (speaker != null)
            {
                var failedPlayback = playback.ControllerId == 0
                    ? new LivePlayback(audioPlayerName, speaker, speaker.ControllerId)
                    : playback;
                DestroyLiveSpeaker(failedPlayback);
            }

            return default;
        }
    }

    /// <param name="lead">
    /// 先に送っておく秒数。クライアントは届いた分をすぐ鳴らし、途切れた分だけ以後ずっと遅れるので、
    /// 映像と合わせる長い曲では 0.2 秒ほど渡す。鳴り始める時刻は変わらない。
    /// </param>
    public static Playback Play(
        string fileName,
        string audioPlayerName,
        Vector3 position,
        bool destroyOnEnd = false,
        Transform? parent = null,
        bool isSpatial = false,
        float maxDistance = 5f,
        float minDistance = 0.1f,
        bool loadClip = true,
        string? speakerName = null,
        string? clipName = null,
        float volume = 1f,
        Predicate<Player>? listeners = null,
        float startAt = 0f,
        float lead = 0f)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName))
            throw new ArgumentException("Audio player name cannot be empty.", nameof(audioPlayerName));

        return PlayCore(fileName, audioPlayerName, position, parent, isSpatial, maxDistance, minDistance, volume, listeners, loadClip, clipName, loop: false, destroyOnEnd, startAt, lead);
    }

    public static Playback PlayLoop(
        string fileName,
        string audioPlayerName,
        Vector3 position,
        Transform? parent = null,
        bool isSpatial = false,
        float maxDistance = 5f,
        float minDistance = 0.1f,
        bool loadClip = true,
        string? speakerName = null,
        string? clipName = null,
        bool restartIfAlreadyPlaying = true,
        float volume = 1f,
        Predicate<Player>? listeners = null,
        float startAt = 0f,
        float lead = 0f)
    {
        if (restartIfAlreadyPlaying)
            TryDestroy(audioPlayerName);

        return PlayCore(fileName, audioPlayerName, position, parent, isSpatial, maxDistance, minDistance, volume, listeners, loadClip, clipName, loop: true, destroyOnEnd: false, startAt, lead);
    }

    /// <summary>
    /// 短い SFX を高頻度で鳴らす再生。<paramref name="audioPlayerName"/> ごとに最大 <paramref name="voices"/> 個のスピーカーを使い回す。
    /// </summary>
    /// <remarks>スピーカーは自動で破棄されないので、呼び出し側が <see cref="TryDestroy(string)"/> すること。</remarks>
    public static Playback PlayOneShot(
        string fileName,
        string audioPlayerName,
        Vector3 position,
        int voices = 1,
        Transform? parent = null,
        bool isSpatial = true,
        float maxDistance = 5f,
        float minDistance = 0.1f,
        string? clipName = null,
        float volume = 1f,
        Predicate<Player>? listeners = null)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("Audio file name cannot be empty.", nameof(fileName));

        if (string.IsNullOrWhiteSpace(audioPlayerName))
            throw new ArgumentException("Audio player name cannot be empty.", nameof(audioPlayerName));

        clipName ??= fileName;
        if (!ClipCache.ContainsKey(clipName) && !TryLoadClipCore(fileName, clipName))
            return default;

        if (!ClipCache.TryGetValue(clipName, out var clip))
        {
            Log.Warn($"[SpeakerApi] Audio clip is not loaded: {clipName}");
            return default;
        }

        var speakers = GetLiveOneShotSpeakers(audioPlayerName);
        if (speakers.Count < Mathf.Clamp(voices, 1, MaxOneShotVoices))
        {
            // まだボイス数に達していないので新しいスピーカーを生成して鳴らす。
            var created = PlayCore(fileName, audioPlayerName, position, parent, isSpatial, maxDistance, minDistance, volume, listeners, loadClip: false, clipName, loop: false, destroyOnEnd: false);
            if (created.IsValid)
                OneShotCursors[audioPlayerName] = 0;

            return created;
        }

        // 一番古く使ったスピーカーから順に使い回す。
        int cursor = OneShotCursors.TryGetValue(audioPlayerName, out var stored) ? stored % speakers.Count : 0;
        var playback = speakers[cursor];
        OneShotCursors[audioPlayerName] = (cursor + 1) % speakers.Count;

        SetTransform(playback, position, parent);
        return PlayClip(playback.Speaker, audioPlayerName, clipName, clip.GetSamples(loop: false), loop: false, destroyOnEnd: false, ownsNewSpeaker: false);
    }

    /// <summary>破棄済みスピーカーを掃除したうえで、その audioPlayerName の生存中 Playback を返す。</summary>
    private static List<Playback> GetLiveOneShotSpeakers(string audioPlayerName)
    {
        if (!PlaybacksByName.TryGetValue(audioPlayerName, out var list))
            return [];

        foreach (var dead in list.Where(p => !p.IsValid).ToArray())
            Stop(dead);

        return PlaybacksByName.TryGetValue(audioPlayerName, out var live) ? live : [];
    }

    private static Playback PlayCore(
        string fileName,
        string audioPlayerName,
        Vector3 position,
        Transform? parent,
        bool isSpatial,
        float maxDistance,
        float minDistance,
        float volume,
        Predicate<Player>? listeners,
        bool loadClip,
        string? clipName,
        bool loop,
        bool destroyOnEnd,
        float startAt = 0f,
        float lead = 0f)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("Audio file name cannot be empty.", nameof(fileName));

        if (string.IsNullOrWhiteSpace(audioPlayerName))
            throw new ArgumentException("Audio player name cannot be empty.", nameof(audioPlayerName));

        clipName ??= fileName;
        if ((loadClip || !ClipCache.ContainsKey(clipName)) && !TryLoadClipCore(fileName, clipName))
            return default;

        if (!ClipCache.TryGetValue(clipName, out var clip))
        {
            Log.Warn($"[SpeakerApi] Audio clip is not loaded: {clipName}");
            return default;
        }

        ExtendedSpeaker? speaker = null;
        var playback = default(Playback);
        try
        {
            speaker = CreateSpeaker(position, parent, isSpatial, maxDistance, minDistance, volume, listeners);
            return PlayClip(speaker, audioPlayerName, clipName, clip.GetSamples(loop), loop, destroyOnEnd, ownsNewSpeaker: true, startAt, lead);
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] Play failed for {audioPlayerName}/{clipName}: {ex.Message}");
            if (speaker != null)
            {
                var failedPlayback = playback.ControllerId == 0
                    ? new Playback(audioPlayerName, clipName, speaker, speaker.ControllerId)
                    : playback;
                Stop(failedPlayback);
            }

            return default;
        }
    }

    public static Playback PlaySamples(
        string audioPlayerName,
        float[] samples,
        Vector3 position,
        Transform? parent = null,
        bool isSpatial = true,
        float maxDistance = 10f,
        float minDistance = MinimumAudibleDistance,
        float volume = 1f,
        bool loop = false,
        IEnumerable<Player>? targets = null,
        bool destroyOnEnd = true,
        Predicate<Player>? listeners = null)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName))
            throw new ArgumentException("Audio player name cannot be empty.", nameof(audioPlayerName));

        if (samples == null || samples.Length == 0)
            throw new ArgumentException("Samples cannot be empty.", nameof(samples));

        var targetIds = targets?
            .Where(player => player?.ReferenceHub != null && !string.IsNullOrEmpty(player.UserId))
            .Select(player => player.UserId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (targetIds != null)
        {
            var existingListeners = listeners;
            listeners = player =>
                targetIds.Contains(player.UserId) &&
                (existingListeners == null || existingListeners(player));
        }

        ExtendedSpeaker? speaker = null;
        var playback = default(Playback);
        try
        {
            speaker = CreateSpeaker(position, parent, isSpatial, maxDistance, minDistance, volume, listeners);
            return PlayClip(speaker, audioPlayerName, audioPlayerName, loop ? samples : PadFinalPacket(samples), loop, destroyOnEnd, ownsNewSpeaker: true);
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] PlaySamples failed for {audioPlayerName}: {ex.Message}");
            if (speaker != null)
            {
                var failedPlayback = playback.ControllerId == 0
                    ? new Playback(audioPlayerName, audioPlayerName, speaker, speaker.ControllerId)
                    : playback;
                Stop(failedPlayback);
            }

            return default;
        }
    }

    /// <summary>プリロード済みクリップの再生時間(秒)。未ロードなら 0。</summary>
    public static float GetClipDuration(string clipName)
    {
        if (string.IsNullOrWhiteSpace(clipName))
            return 0f;

        return ClipCache.TryGetValue(clipName, out var clip) ? clip.Duration : 0f;
    }

    /// <summary>ファイル名で読み込んだクリップの 48kHz モノラルサンプル。未ロードなら読み込む(波形表示用、書き換え禁止)。</summary>
    public static bool TryGetClipSamples(string fileName, out float[] samples)
    {
        samples = [];
        if (string.IsNullOrWhiteSpace(fileName) || !TryLoadClipCore(fileName, fileName))
            return false;

        if (!ClipCache.TryGetValue(fileName, out var clip))
            return false;

        samples = clip.Samples;
        return true;
    }

    public static void LoadClip(string fileName, string? clipName = null)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("Audio file name cannot be empty.", nameof(fileName));

        clipName ??= fileName;
        TryLoadClipCore(fileName, clipName);
    }

    public static bool TryLoadClip(string fileName, string? clipName = null)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        clipName ??= fileName;
        return TryLoadClipCore(fileName, clipName);
    }

    private static bool TryLoadClipCore(string fileName, string clipName)
    {
        if (ClipCache.ContainsKey(clipName))
            return true;

        try
        {
            var fullPath = Path.Combine(AudioDirectory, fileName);
            if (!File.Exists(fullPath))
            {
                Log.Warn($"[SpeakerApi] Audio file not found: {fullPath}");
                return false;
            }

            var samples = FfmpegAudioDecoder.DecodeToMono48k(fullPath);
            if (samples == null || samples.Length == 0)
            {
                Log.Warn($"[SpeakerApi] Audio file produced no samples: {fullPath}");
                return false;
            }

            ClipCache[clipName] = new CachedClip(clipName, samples);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] Failed to load audio clip '{fileName}' as '{clipName}': {ex.Message}");
            return false;
        }
    }

    public static bool Stop(Playback playback)
        => Stop(playback, SpeakerPlaybackEndReason.Stopped);

    private static bool Stop(Playback playback, SpeakerPlaybackEndReason reason, bool destroySpeaker = true)
    {
        if (playback.ControllerId == 0)
            return false;

        var speaker = playback.Speaker;
        bool announce = speaker != null && speaker.IsAnnounced(playback);
        long key = PlaybackKey(playback);
        if (announce && !EndingPlaybacks.Add(key))
            return false;

        SpeakerPlaybackStoppedEventArgs stopped = null;
        if (announce)
        {
            float duration = speaker.ClipDuration;
            bool loop = speaker.Loop;
            var stopping = new SpeakerPlaybackStoppingEventArgs(playback, loop, duration, reason);
            Raise(PlaybackStopping, stopping);
            if (!stopping.IsAllowed && reason != SpeakerPlaybackEndReason.Completed)
            {
                EndingPlaybacks.Remove(key);
                return false;
            }

            destroySpeaker &= stopping.IsAllowed;
            speaker.MarkEnded();
            stopped = new SpeakerPlaybackStoppedEventArgs(playback, loop, duration, reason);
        }

        if (!destroySpeaker)
        {
            EndingPlaybacks.Remove(key);
            Raise(PlaybackStopped, stopped);
            return true;
        }

        playback.Speaker?.ClearCurrentPlayback(playback.ControllerId);

        var trackedBeforeStop = IsPlaybackTracked(playback);
        var ownsController = trackedBeforeStop || playback.IsValid;
        var removedStream = false;
        if (ownsController && PlaybackStreams.TryGetValue(playback.ControllerId, out var stream) && stream.IsRunning)
        {
            Timing.KillCoroutines(stream);
            removedStream = true;
        }

        if (ownsController)
            PlaybackStreams.Remove(playback.ControllerId);

        var destroyed = false;
        try
        {
            if (playback.Speaker != null && !playback.Speaker.IsDestroyed)
            {
                playback.Speaker.Base.netIdentity.RemoveShowState();
                playback.Speaker.Stop();
                playback.Speaker.Destroy();
                destroyed = true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] Stop failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
        }

        var removedPlayback = RemovePlayback(playback);
        var releasedId = !IsControllerTracked(playback.ControllerId) && AllocatedControllerIds.Remove(playback.ControllerId);
        if (announce)
        {
            EndingPlaybacks.Remove(key);
            Raise(PlaybackStopped, stopped);
        }

        return destroyed || releasedId || removedPlayback || removedStream;
    }

    public static bool StopClip(string audioPlayerName, string clipName)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName) || string.IsNullOrWhiteSpace(clipName))
            return false;

        if (!PlaybacksByName.TryGetValue(audioPlayerName, out var playbacks))
            return false;

        var targets = playbacks.Where(p => string.Equals(p.ClipName, clipName, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var playback in targets)
            Stop(playback);

        return targets.Length > 0;
    }

    public static int StopClip(string clipName)
    {
        if (string.IsNullOrWhiteSpace(clipName))
            return 0;

        int stopped = 0;
        foreach (var playback in PlaybacksByName.Values.SelectMany(p => p).Where(p => string.Equals(p.ClipName, clipName, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            if (Stop(playback))
                stopped++;
        }

        return stopped;
    }

    public static int StopClips(params Playback[]? playbacks)
    {
        if (playbacks == null || playbacks.Length == 0)
            return 0;

        int stopped = 0;
        foreach (var playback in playbacks)
        {
            if (Stop(playback))
                stopped++;
        }

        return stopped;
    }

    public static int StopClips(string audioPlayerName, params string[]? clipNames)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName) || clipNames == null || clipNames.Length == 0)
            return 0;

        int stopped = 0;
        foreach (var clipName in clipNames)
        {
            if (StopClip(audioPlayerName, clipName))
                stopped++;
        }

        return stopped;
    }

    public static bool TryDestroy(string audioPlayerName)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName))
            return false;

        var destroyed = false;
        if (PlaybacksByName.TryGetValue(audioPlayerName, out var playbacks))
        {
            foreach (var playback in playbacks.ToArray())
                destroyed |= Stop(playback);
        }

        if (LivePlaybacksByName.TryGetValue(audioPlayerName, out var livePlaybacks))
        {
            foreach (var playback in livePlaybacks.ToArray())
                destroyed |= DestroyLiveSpeaker(playback);
        }

        OneShotCursors.Remove(audioPlayerName);
        return destroyed;
    }

    public static int DestroyAll()
    {
        var playbacks = PlaybacksByName.Values.SelectMany(p => p).ToArray();
        foreach (var playback in playbacks)
            Stop(playback);

        var livePlaybacks = LivePlaybacksByName.Values.SelectMany(p => p).ToArray();
        foreach (var playback in livePlaybacks)
            DestroyLiveSpeaker(playback);

        PlaybacksByName.Clear();
        LivePlaybacksByName.Clear();
        PlaybackStreams.Clear();
        AllocatedControllerIds.Clear();
        OneShotCursors.Clear();
        return playbacks.Length + livePlaybacks.Length;
    }

    public static int PruneInvalid()
    {
        var removed = 0;

        foreach (var playback in PlaybacksByName.Values.SelectMany(p => p).Where(p => !p.IsValid).ToArray())
        {
            if (Stop(playback))
                removed++;
        }

        foreach (var playback in LivePlaybacksByName.Values.SelectMany(p => p).Where(p => !p.IsValid).ToArray())
        {
            if (DestroyLiveSpeaker(playback))
                removed++;
        }

        return removed;
    }

    public static void SetTransform(Playback playback, Vector3 position, Transform? parent = null)
    {
        if (!playback.IsValid)
            return;

        try
        {
            SetTransform(playback.Speaker, position, parent);
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] SetTransform failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
        }
    }

    public static void SetTransform(LivePlayback playback, Vector3 position, Transform? parent = null)
    {
        if (!playback.IsValid)
            return;

        try
        {
            SetTransform(playback.Speaker, position, parent);
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] SetTransform failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
        }
    }

    /// <summary>
    /// 途中から聴き始めた人の音を、<paramref name="lead"/> を付けて始めたときの進み具合に合わせ直します。
    /// 受信バッファを空にし、先に送ってある分と同じ長さの無音を挟みます。
    /// </summary>
    public static void Resync(Playback playback, Player listener, float lead)
    {
        if (!playback.IsValid || !IsReadyClient(listener?.ReferenceHub))
            return;

        NetworkIdentity identity = playback.Speaker.Base.netIdentity;
        NetworkConnectionToClient connection = listener.ReferenceHub.connectionToClient;
        NetworkServer.HideForConnection(identity, connection);
        NetworkServer.SendSpawnMessage(identity, connection);

        silentFrame ??= EncodeSilence();
        int frames = Mathf.RoundToInt(Mathf.Min(lead, MaxLeadSeconds) / AudioTransmitter.FramePeriod);
        for (int i = 0; i < frames; i++)
            connection.Send(new AudioMessage(playback.ControllerId, silentFrame, silentFrame.Length));
    }

    private static byte[] EncodeSilence()
    {
        using var encoder = new OpusEncoder(OpusApplicationType.Audio);
        byte[] buffer = new byte[VoiceChatSettings.MaxEncodedSize];
        int length = encoder.Encode(new float[PacketSize], buffer);
        Array.Resize(ref buffer, length);
        return buffer;
    }

    public static void SetVolume(Playback playback, float volume)
    {
        if (playback.IsValid)
        {
            try
            {
                SetVolume(playback.Speaker, volume);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpeakerApi] SetVolume failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
            }
        }
    }

    public static void SetVolume(LivePlayback playback, float volume)
    {
        if (playback.IsValid)
        {
            try
            {
                SetVolume(playback.Speaker, volume);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpeakerApi] SetVolume failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
            }
        }
    }

    public static void SetListeners(Playback playback, Predicate<Player>? listeners)
    {
        if (playback.IsValid)
        {
            try
            {
                ApplyListeners(playback.Speaker, listeners);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpeakerApi] SetListeners failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
            }
        }
    }

    public static void SetListeners(LivePlayback playback, Predicate<Player>? listeners)
    {
        if (playback.IsValid)
        {
            try
            {
                ApplyListeners(playback.Speaker, listeners);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpeakerApi] SetListeners failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
            }
        }
    }

    public static bool DestroyLiveSpeaker(LivePlayback playback)
    {
        if (playback.ControllerId == 0)
            return false;

        var trackedBeforeDestroy = IsLivePlaybackTracked(playback);
        var ownsController = trackedBeforeDestroy || playback.IsValid;
        var destroyed = false;
        try
        {
            if (playback.Speaker != null && !playback.Speaker.IsDestroyed)
            {
                playback.Speaker.Base.netIdentity.RemoveShowState();
                playback.Speaker.Destroy();
                destroyed = true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] DestroyLiveSpeaker failed for {playback.AudioPlayerName}/{playback.ControllerId}: {ex.Message}");
        }

        var removedPlayback = RemoveLivePlayback(playback);
        var releasedId = ownsController && !IsControllerTracked(playback.ControllerId) && AllocatedControllerIds.Remove(playback.ControllerId);
        return destroyed || releasedId || removedPlayback;
    }

    public static int SendAudioFrame(LivePlayback playback, byte[]? data, int dataLength, IEnumerable<ReferenceHub>? targets)
    {
        if (!playback.IsValid)
        {
            DestroyLiveSpeaker(playback);
            return 0;
        }

        if (data == null || dataLength <= 0 || dataLength > data.Length || targets == null)
        {
            Log.Debug($"[SpeakerApi] SendAudioFrame: Validation failed. Data null: {data == null}, DataLength: {dataLength}, targets null: {targets == null}");
            return 0;
        }

        var audioMessage = new AudioMessage(playback.ControllerId, data, dataLength);
        int sent = 0;
        foreach (var target in targets)
        {
            try
            {
                if (!IsReadyClient(target))
                    continue;

                var validPlayers = playback.Speaker.ValidPlayers;
                if (validPlayers != null)
                {
                    var labPlayer = LabApi.Features.Wrappers.Player.Get(target);
                    if (labPlayer == null || !validPlayers(labPlayer))
                        continue;
                }

                target.connectionToClient.Send(audioMessage);
                sent++;
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpeakerApi] SendAudioFrame failed for controller {playback.ControllerId}: {ex.Message}");
            }
        }

        return sent;
    }

    public static int SendAudioFrame(string audioPlayerName, byte[]? data, int dataLength, IEnumerable<ReferenceHub>? targets)
    {
        if (string.IsNullOrWhiteSpace(audioPlayerName) || data == null || dataLength <= 0 || dataLength > data.Length || targets == null)
            return 0;

        if (!LivePlaybacksByName.TryGetValue(audioPlayerName, out var playbacks))
            return 0;

        int sent = 0;
        foreach (var playback in playbacks.ToArray())
        {
            if (!playback.IsValid)
            {
                RemoveLivePlayback(playback);
                continue;
            }

            sent += SendAudioFrame(playback, data, dataLength, targets);
        }

        return sent;
    }

    public static IEnumerable<string> GetAudioPlayerNames()
        => [.. PlaybacksByName.Keys.Concat(LivePlaybacksByName.Keys).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static ExtendedSpeaker CreateSpeaker(
        Vector3 position,
        Transform? parent,
        bool isSpatial,
        float maxDistance,
        float minDistance,
        float volume,
        Predicate<Player>? listeners)
    {
        minDistance = Mathf.Max(MinimumAudibleDistance, minDistance);
        maxDistance = Mathf.Max(minDistance, maxDistance);

        LabSpeakerToy? speaker = null;
        var controllerId = AllocateControllerId();
        try
        {
            // LabAPI 2.0 の Create は親付きでも座標をワールドとして扱う。ゼロを渡すとマップ原点に置かれ、距離カリングで聞こえなくなる。
            speaker = LabSpeakerToy.Create(position, Quaternion.identity, Vector3.one, parent, networkSpawn: false);
            if (parent)
                speaker.Transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            speaker.ControllerId = controllerId;
            speaker.IsSpatial = isSpatial;
            speaker.MaxDistance = maxDistance;
            speaker.MinDistance = minDistance;
            speaker.Volume = volume;
            speaker.ValidPlayers = IsReadyAudioClient;

            // Force SyncVar values on the base NetworkBehaviour so they are synchronized to clients during Spawn
            speaker.Base.NetworkControllerId = speaker.ControllerId;
            speaker.Base.NetworkIsSpatial = isSpatial;
            speaker.Base.NetworkMaxDistance = maxDistance;
            speaker.Base.NetworkMinDistance = minDistance;
            speaker.Base.NetworkVolume = volume;

            if (parent == null)
            {
                speaker.Base.NetworkPosition = position;
            }

            speaker.Spawn();
            var extended = new ExtendedSpeaker(speaker);
            ApplyListeners(extended, listeners);
            return extended;
        }
        catch
        {
            AllocatedControllerIds.Remove(controllerId);
            try
            {
                if (speaker != null && !speaker.IsDestroyed)
                    speaker.Destroy();
            }
            catch
            {
                // ignored
            }

            throw;
        }
    }

    private static void SetTransform(ExtendedSpeaker speaker, Vector3 position, Transform? parent)
    {
        if (parent)
        {
            speaker.Transform.SetParent(parent);
            speaker.Transform.localPosition = Vector3.zero;
            speaker.Transform.localRotation = Quaternion.identity;
            return;
        }

        speaker.Base.NetworkPosition = position;
        speaker.Position = position;
    }

    private static void SetVolume(ExtendedSpeaker speaker, float volume)
    {
        speaker.Volume = volume;
        speaker.Base.NetworkVolume = volume;
    }

    private static void ApplyListeners(ExtendedSpeaker speaker, Predicate<Player>? listeners)
    {
        if (speaker == null)
            return;

        if (listeners == null)
        {
            // LabAPI's null predicate broadcasts to every non-unverified hub, including the
            // dedicated-server hub and dummy/NPC hubs. One invalid connection then terminates the
            // AudioTransmitter coroutine, silencing this speaker for every real client.
            speaker.ValidPlayers = IsReadyAudioClient;
            var identity = speaker.Base.netIdentity;
            if (identity.GetShowState() != null)
            {
                identity.RemoveShowState();
                foreach (var player in Player.List)
                    player?.ShowNetworkIdentity(identity);
            }

            return;
        }

        speaker.ValidPlayers = labPlayer =>
        {
            if (!IsReadyAudioClient(labPlayer))
                return false;

            var player = labPlayer == null ? null : Player.Get(labPlayer.ReferenceHub);
            return player != null && MatchesListener(listeners, player);
        };

        speaker.Base.netIdentity.InitShowState(new NetworkShowState
        {
            VisibilityPredicate = player => MatchesListener(listeners, player),
        });
    }

    private static bool IsReadyAudioClient(LabApi.Features.Wrappers.Player? player)
        => player != null && IsReadyClient(player.ReferenceHub);

    private static bool IsReadyClient(ReferenceHub? hub)
    {
        try
        {
            return hub != null &&
                   hub.Mode == ClientInstanceMode.ReadyClient &&
                   hub.netId != 0 &&
                   hub.connectionToClient is { isReady: true };
        }
        catch
        {
            return false;
        }
    }

    private static bool MatchesListener(Predicate<Player> listeners, Player player)
    {
        try
        {
            return listeners(player);
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] Listener predicate failed: {ex.Message}");
            return false;
        }
    }

    private static byte AllocateControllerId()
    {
        PruneInvalid();
        var used = new HashSet<byte>(AllocatedControllerIds);

        foreach (var speaker in LabSpeakerToy.List)
            used.Add(speaker.ControllerId);

        foreach (var playback in SpeakerToyPlaybackBase.AllInstances)
            used.Add(playback.ControllerId);

        for (byte id = 1; id < byte.MaxValue; id++)
        {
            if (used.Contains(id))
                continue;

            AllocatedControllerIds.Add(id);
            return id;
        }

        throw new InvalidOperationException("No available SpeakerToy controller IDs.");
    }

    private static float[] PadFinalPacket(float[] samples)
    {
        int remainder = samples.Length % PacketSize;
        if (remainder == 0)
            return samples;

        // LabAPI は端数のある最終パケットの後、無音バッファを送り続けてしまう。
        var padded = new float[checked(samples.Length + PacketSize - remainder)];
        Array.Copy(samples, padded, samples.Length);
        return padded;
    }

    private static IEnumerator<float> WatchClipEnd(Playback playback, bool destroyOnEnd)
    {
        // 短いクリップでも Play の戻り値が呼び出し側に渡ってから終了を通知する。
        yield return Timing.WaitForOneFrame;

        var speaker = playback.Speaker;
        while (playback.IsValid && speaker.IsAnnounced(playback))
        {
            if (!speaker.IsClipActive)
            {
                // 破棄する場合は、最後のパケットがクライアントへ届くまで待つ。
                if (destroyOnEnd)
                    yield return Timing.WaitForSeconds(PlaybackEndTailSeconds);

                if (playback.IsValid && speaker.IsAnnounced(playback) && !speaker.IsClipActive)
                {
                    Stop(playback, SpeakerPlaybackEndReason.Completed, destroyOnEnd);
                    yield break;
                }
            }

            yield return Timing.WaitForSeconds(0.05f);
        }
    }

    private static Playback PlayClip(
        ExtendedSpeaker speaker,
        string audioPlayerName,
        string clipName,
        float[] samples,
        bool loop,
        bool destroyOnEnd,
        bool ownsNewSpeaker,
        float startAt = 0f,
        float lead = 0f)
    {
        if (speaker == null || samples == null || samples.Length == 0)
            return default;

        var playback = new Playback(audioPlayerName, clipName, speaker, speaker.ControllerId, speaker.TakeGeneration());
        float duration = samples.Length * VoiceChatSettings.SampleToDuartionRate;
        var starting = new SpeakerPlaybackStartingEventArgs(playback, loop, duration, destroyOnEnd);
        Raise(PlaybackStarting, starting);
        if (!starting.IsAllowed)
        {
            if (ownsNewSpeaker)
                Stop(playback, SpeakerPlaybackEndReason.Stopped);

            return speaker.TryGetAnnounced(out var existing) ? existing : default;
        }

        Playback? replaced = null;
        float replacedDuration = 0f;
        bool replacedLoop = false;
        if (speaker.TryGetAnnounced(out var current))
        {
            replacedDuration = speaker.ClipDuration;
            replacedLoop = speaker.Loop;
            long key = PlaybackKey(current);
            if (!EndingPlaybacks.Add(key))
            {
                if (ownsNewSpeaker)
                    Stop(playback, SpeakerPlaybackEndReason.Stopped);

                return current;
            }

            var stopping = new SpeakerPlaybackStoppingEventArgs(current, replacedLoop, replacedDuration, SpeakerPlaybackEndReason.Replaced);
            Raise(PlaybackStopping, stopping);
            if (!stopping.IsAllowed)
            {
                EndingPlaybacks.Remove(key);
                if (ownsNewSpeaker)
                    Stop(playback, SpeakerPlaybackEndReason.Stopped);

                return current;
            }

            speaker.MarkEnded();
            EndingPlaybacks.Remove(key);
            replaced = current;
        }

        try
        {
            speaker.Play(samples, queue: false, loop, startAt);

            // 新しいスピーカーの送信時刻は Play の中で今に合わせてあるので、戻した分が次のフレームでまとめて送られる。
            if (lead > 0f && ownsNewSpeaker)
                TransmitTargetTime(speaker.LabSpeaker.Transmitter) -= Mathf.Min(lead, MaxLeadSeconds);
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpeakerApi] Play failed for {audioPlayerName}/{clipName}: {ex.Message}");
            if (replaced is { } failedPrevious)
                Raise(PlaybackStopped, new SpeakerPlaybackStoppedEventArgs(failedPrevious, replacedLoop, replacedDuration, SpeakerPlaybackEndReason.Replaced));

            Stop(playback, SpeakerPlaybackEndReason.Stopped);
            return default;
        }

        if (replaced is { } previous)
            Raise(PlaybackStopped, new SpeakerPlaybackStoppedEventArgs(previous, replacedLoop, replacedDuration, SpeakerPlaybackEndReason.Replaced));

        PublishPlayback(playback);
        speaker.MarkAnnounced(playback);
        Raise(PlaybackStarted, new SpeakerPlaybackStartedEventArgs(playback, loop, duration, destroyOnEnd));

        if (!loop && speaker.IsAnnounced(playback))
            Timing.RunCoroutine(WatchClipEnd(playback, destroyOnEnd));

        return playback;
    }

    private static void PublishPlayback(Playback playback)
    {
        if (!PlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list))
        {
            AddPlayback(playback);
            return;
        }

        int index = list.FindIndex(p => p.ControllerId == playback.ControllerId);
        if (index < 0)
            list.Add(playback);
        else
            list[index] = playback;
    }

    private static long PlaybackKey(Playback playback)
        => ((long)playback.ControllerId << 32) | (uint)playback.Generation;

    private static void Raise<TArgs>(Action<TArgs> handlers, TArgs args)
    {
        if (handlers == null)
            return;

        foreach (Action<TArgs> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(args);
            }
            catch (Exception ex)
            {
                Log.Error($"[SpeakerApi] {typeof(TArgs).Name} の購読者で例外が発生しました: {ex}");
            }
        }
    }

    private static void AddPlayback(Playback playback)
    {
        if (!PlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list))
        {
            list = [];
            PlaybacksByName[playback.AudioPlayerName] = list;
        }

        list.Add(playback);
    }

    private static bool RemovePlayback(Playback playback)
    {
        if (!PlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list))
            return false;

        var removed = list.RemoveAll(p => p.ControllerId == playback.ControllerId) > 0;
        if (list.Count == 0)
            PlaybacksByName.Remove(playback.AudioPlayerName);

        return removed;
    }

    private static void AddLivePlayback(LivePlayback playback)
    {
        if (!LivePlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list))
        {
            list = [];
            LivePlaybacksByName[playback.AudioPlayerName] = list;
        }

        list.Add(playback);
    }

    private static bool RemoveLivePlayback(LivePlayback playback)
    {
        if (!LivePlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list))
            return false;

        var removed = list.RemoveAll(p => p.ControllerId == playback.ControllerId) > 0;
        if (list.Count == 0)
            LivePlaybacksByName.Remove(playback.AudioPlayerName);

        return removed;
    }

    private static bool IsPlaybackTracked(Playback playback)
        => PlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list) &&
           list.Any(p => p.ControllerId == playback.ControllerId);

    private static bool IsLivePlaybackTracked(LivePlayback playback)
        => LivePlaybacksByName.TryGetValue(playback.AudioPlayerName, out var list) &&
           list.Any(p => p.ControllerId == playback.ControllerId);

    private static bool IsControllerTracked(byte controllerId)
        => PlaybacksByName.Values.SelectMany(p => p).Any(p => p.ControllerId == controllerId) ||
           LivePlaybacksByName.Values.SelectMany(p => p).Any(p => p.ControllerId == controllerId);

}
