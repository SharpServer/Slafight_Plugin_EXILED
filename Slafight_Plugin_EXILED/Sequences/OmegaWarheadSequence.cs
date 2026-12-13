using System;
using Exiled.API.Enums;
using Exiled.API.Features;
using Exiled.API.Features.Doors;
using Slafight_Plugin_EXILED.API.Constants;
using Slafight_Plugin_EXILED.API.Core.Features;
using Slafight_Plugin_EXILED.API.Features;
using Slafight_Plugin_EXILED.API.Structs;
using Slafight_Plugin_EXILED.CustomMaps.Features.Warhead;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.Sequences;

public class OmegaWarheadSequence : SequenceBase
{
    private const string OmegaSpeakerName = "OmegaWarhead";
    // SpeakerApi.WatchClipEnd が自然終了時に挟む最終パケット送出待機時間と合わせる。
    private const float SpeakerEndTailSeconds = 0.75f;
    private const float BoomFallbackGraceSeconds = 0.5f;

    private readonly float? _previewCountdownSeconds;
    private SequenceRun? _activeRun;
    private float _detonationRealtime;
    private bool _boomTriggered;

    public OmegaWarheadSequence()
    {
    }

    /// <summary>
    /// 短縮カウントダウンや殺害抑止を指定して OMEGA WARHEAD を起動するデバッグ・プレビュー用コンストラクターです。
    /// </summary>
    public OmegaWarheadSequence(float? previewCountdownSeconds, bool suppressDetonationKill = false)
    {
        _previewCountdownSeconds = previewCountdownSeconds;
        SuppressDetonationKill = suppressDetonationKill;
    }

    public override string Name => "OMEGA WARHEAD";
    public override string Description => "全施設を爆破するぜYEAH";
    public override byte Priority { get; set; } = 255;

    public Playback Playback { get; private set; }

    /// <summary>今回の起動における起爆までの総カウントダウン秒数（プレビュー短縮時は短縮後の尺）。</summary>
    public float CountdownDuration { get; private set; }

    /// <summary>デバッグプレビュー用：起爆時にプレイヤーを殺害しないかどうか。</summary>
    public bool SuppressDetonationKill { get; }

    /// <summary>OMEGA WARHEAD シーケンスの起動直後に通知されます（サイロ照明の青色化等に使用）。</summary>
    internal static event Action<OmegaWarheadSequence, SequenceRun>? Started;

    /// <summary>起爆（T=0）までの推定残り秒数を返します。</summary>
    public float GetRemainingSeconds()
    {
        if (_boomTriggered)
            return 0f;

        if (Playback.IsValid && Playback.Speaker != null)
        {
            float clipRemaining = Playback.Speaker.RemainingClipTime;
            if (clipRemaining > 0f)
                _detonationRealtime = Time.realtimeSinceStartup + clipRemaining + SpeakerEndTailSeconds;
        }

        return Mathf.Max(0f, _detonationRealtime - Time.realtimeSinceStartup);
    }

    protected override void RegisterEvents()
    {
        SpeakerApi.PlaybackStopped += Boom;
        base.RegisterEvents();
    }

    protected override void UnregisterEvents()
    {
        SpeakerApi.PlaybackStopped -= Boom;
        base.UnregisterEvents();
    }

    protected override void OnTrigger(SequenceRun scope)
    {
        _activeRun = scope;
        _boomTriggered = false;

        Warhead.Stop();
        WarheadBoomEffectHandler.Instance?.StopPreviewOrActiveEffects();

        foreach (var room in Room.List)
        {
            if (room == null) continue;
            room.Color = Color.blue;
        }
        foreach (Door door in Door.List)
        {
            if (door.Type != DoorType.ElevatorGateA &&
                door.Type != DoorType.ElevatorGateB &&
                door.Type != DoorType.ElevatorLczA &&
                door.Type != DoorType.ElevatorLczB &&
                door.Type != DoorType.ElevatorNuke &&
                door.Type != DoorType.ElevatorScp049 &&
                door.Type != DoorType.ElevatorServerRoom)
            {
                door.IsOpen = true;
                door.PlaySound(DoorBeepType.InteractionAllowed);
                door.Lock(DoorLockType.Warhead);
            }
        }

        SpeakerApi.TryLoadClip(AudioPaths.Sequences.OmegaWarhead);
        float fullDuration = SpeakerApi.GetClipDuration(AudioPaths.Sequences.OmegaWarhead);
        float startAt = 0f;
        if (_previewCountdownSeconds.HasValue && fullDuration > 0f)
        {
            float desired = Mathf.Clamp(_previewCountdownSeconds.Value, 4f, fullDuration);
            startAt = Mathf.Max(0f, fullDuration - desired);
        }

        SpeakerApi.TryDestroy(OmegaSpeakerName);
        Playback = SpeakerApi.Play(
            AudioPaths.Sequences.OmegaWarhead,
            OmegaSpeakerName,
            Vector3.zero,
            destroyOnEnd: true,
            maxDistance: 99999f,
            startAt: startAt);

        if (!Playback.IsValid)
            throw new InvalidOperationException($"OMEGA WARHEAD could not start {AudioPaths.Sequences.OmegaWarhead}.");

        float resolvedClipDuration = fullDuration > 0f ? fullDuration : Playback.Speaker.ClipDuration;
        CountdownDuration = Mathf.Max(1f, resolvedClipDuration - startAt) + SpeakerEndTailSeconds;
        _detonationRealtime = Time.realtimeSinceStartup + CountdownDuration;

        var seconds = Mathf.CeilToInt(CountdownDuration);
        Log.Debug($"[Slafight] OMEGA WARHEAD audio started (controller {Playback.ControllerId}, countdown {seconds}s, startAt {startAt:0.0}s, nokill={SuppressDetonationKill}).");
        Exiled.API.Features.Cassie.MessageTranslated(
            $"$PITCH_.95 EMERGENCY OMEGA WARHEAD DETONATION SEQUENCE, ACTIVATED. THE ALL FACILITY SECTOR IS _SUFFIX_EST TO SELF DESTRUCT IN T MINUS {seconds} SECONDS.",
            $"<color=blue><b>緊急OMEGA WARHEAD起爆システム起動。</b></color><split>全施設は{seconds}秒後に爆破されます。");

        scope.OnEnd(() =>
        {
            bool endedNormally = scope.EndReason == SequenceEndReason.Completed;
            bool roundEnding = scope.EndReason == SequenceEndReason.RoundEnded;

            if (!endedNormally)
            {
                if (Playback.IsValid)
                    SpeakerApi.Stop(Playback);
                else
                    SpeakerApi.TryDestroy(OmegaSpeakerName);

                OmegaWarheadFxController.StopImmediate(destroyActiveSmoke: !roundEnding);
            }

            if (scope.EndReason is SequenceEndReason.Cancelled or SequenceEndReason.Overridden)
            {
                foreach (Room room in Room.List)
                {
                    if (room != null)
                        room.ResetColor();
                }
            }

            _activeRun = null;
        });

        // 再生終了通知（PlaybackStopped/Completed）が届かない環境（途中再生・LabAPI の挙動差）でも
        // 予定時刻には必ず起爆する。通知が先に来た場合は _boomTriggered で二重実行を防ぐ。
        scope.Delay(CountdownDuration + BoomFallbackGraceSeconds, () =>
        {
            if (!_boomTriggered)
                Log.Debug("[Slafight] OMEGA WARHEAD: 再生終了通知が届かなかったためタイマーで起爆します。");
            Detonate();
        });

        OmegaWarheadFxController.Start(this, scope);

        try
        {
            Started?.Invoke(this, scope);
        }
        catch (Exception ex)
        {
            Log.Error($"[Slafight] [OmegaWarheadSequence] Started 通知中に例外が発生しました: {ex}");
        }
    }

    private void Boom(SpeakerPlaybackStoppedEventArgs ev)
    {
        if (_boomTriggered) return;
        if (ev.Playback.AudioPlayerName != Playback.AudioPlayerName || ev.Playback.ControllerId != Playback.ControllerId) return;
        if (ev.Reason != SpeakerPlaybackEndReason.Completed) return;

        Detonate();
    }

    private void Detonate()
    {
        if (_boomTriggered || _activeRun is not { IsActive: true }) return;

        _boomTriggered = true;
        OmegaWarheadFxController.OnDetonation();

        foreach (var player in Player.List)
        {
            if (!player.IsSafePlayer()) continue;
            player.SendWarheadExplosionEffect();
            player.ExplodeEffect(ProjectileType.FragGrenade);
            if (!SuppressDetonationKill)
                player.Kill("OMEGA WARHEADに爆破された");
        }

        if (SuppressDetonationKill && _activeRun is { IsActive: true } previewRun)
        {
            // プレビュー（nokill）時はフラッシュ余韻と衝撃波リング終了後に自動でシーケンスを完了させる。
            previewRun.Delay(6.2f, () =>
            {
                foreach (Room room in Room.List)
                {
                    if (room != null)
                        room.ResetColor();
                }

                previewRun.Complete();
            });
        }
    }
}
