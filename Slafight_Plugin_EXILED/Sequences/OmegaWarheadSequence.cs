using System;
using System.Collections.Generic;
using System.Linq;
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
    private const float AftermathSeconds = 6.2f;

    private readonly float? _previewCountdownSeconds;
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

    // 表示・演出・起爆は同じ期限を使う。音声の停止や最終パケットの待機に依存しない。
    public float GetRemainingSeconds() =>
        _boomTriggered ? 0f : Mathf.Max(0f, _detonationRealtime - Time.realtimeSinceStartup);

    protected override void OnTrigger(SequenceRun scope)
    {
        _boomTriggered = false;
        Playback = default;
        var doors = new List<(Door Door, bool WasOpen, bool WasLocked)>();
        scope.OnEnd(() => RestoreFacility(doors, scope.EndReason));

        Warhead.Stop();
        WarheadBoomEffectHandler.Instance?.StopPreviewOrActiveEffects();

        foreach (var room in Room.List)
        {
            if (room == null) continue;
            room.Color = Color.blue;
        }
        foreach (Door door in Door.List)
        {
            if (door?.Base == null) continue;
            if (!door.IsElevator)
            {
                doors.Add((door, door.IsOpen, door.DoorLockType.HasFlag(DoorLockType.Warhead)));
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
        CountdownDuration = Mathf.Max(1f, resolvedClipDuration - startAt);
        _detonationRealtime = Time.realtimeSinceStartup + CountdownDuration;

        scope.Delay(CountdownDuration, () => Detonate(scope));

        var seconds = Mathf.CeilToInt(CountdownDuration);
        Log.Debug($"[Slafight] OMEGA WARHEAD audio started (controller {Playback.ControllerId}, countdown {seconds}s, startAt {startAt:0.0}s, nokill={SuppressDetonationKill}).");
        Exiled.API.Features.Cassie.MessageTranslated(
            $"$PITCH_.95 EMERGENCY OMEGA WARHEAD DETONATION SEQUENCE, ACTIVATED. THE ALL FACILITY SECTOR IS _SUFFIX_EST TO SELF DESTRUCT IN T MINUS {seconds} SECONDS. PLEASE EVACUATE FROM THIS FACILITY IMMEDIATELY.",
            $"<color=blue><b>緊急OMEGA WARHEAD起爆システム起動。</b></color><split>全施設は{seconds}秒後に爆破されます。<split><b>直ちに脱出口から施設外へ避難してください。</b>");

        OmegaEvacuation.Begin(this, scope);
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

    private void RestoreFacility(List<(Door Door, bool WasOpen, bool WasLocked)> doors, SequenceEndReason? reason)
    {
        if (Playback.IsValid)
            TryEffect("音声停止", () => SpeakerApi.Stop(Playback));

        bool roundEnding = reason == SequenceEndReason.RoundEnded;
        TryEffect("演出停止", () => OmegaWarheadFxController.StopImmediate(destroyActiveSmoke: !roundEnding));
        if (roundEnding)
            return;

        foreach (var (door, wasOpen, wasLocked) in doors)
        {
            if (door?.Base == null) continue;
            TryEffect("ドア復元", () =>
            {
                if (!wasLocked && door.DoorLockType.HasFlag(DoorLockType.Warhead))
                    door.ChangeLock(DoorLockType.Warhead);
                door.IsOpen = wasOpen;
            });
        }

        foreach (Room room in Room.List)
        {
            if (room != null)
                TryEffect("照明復元", () => room.ResetColor());
        }
    }

    private void Detonate(SequenceRun run)
    {
        if (_boomTriggered || !run.IsActive)
            return;

        _boomTriggered = true;
        run.Delay(AftermathSeconds, () => run.Complete());
        TryEffect("閃光", OmegaWarheadFxController.OnDetonation);

        // 15.0 では EXILED の偽装 RPC 名解決が失敗するため、本体の全体演出を一度だけ送る。
        if (AlphaWarheadController.SingletonSet)
            TryEffect("爆発音", () => AlphaWarheadController.Singleton.RpcDetonate(false));

        int targets = 0;
        int deaths = 0;
        foreach (Player player in Player.List.ToArray())
        {
            if (!player.IsSafePlayer() || !player.HasInitializedRole())
                continue;

            try
            {
                if (!player.IsAlive) continue;
                targets++;
                TryEffect("爆発", () => player.ExplodeEffect(ProjectileType.FragGrenade));
                if (SuppressDetonationKill) continue;

                CassieHelper.Kill(player, "OMEGA WARHEADに爆破された", TerminationCause.OmegaWarhead());
                if (!player.IsAlive)
                    deaths++;
                else
                    Log.Warn($"[OMEGA] 起爆後も生存中 netId={player.ReferenceHub.netId}");
            }
            catch (Exception ex)
            {
                Log.Error($"[OMEGA] 起爆対象の処理に失敗しました: {ex}");
            }
        }

        Log.Debug($"[OMEGA] 起爆完了 targets={targets}, deaths={deaths}, nokill={SuppressDetonationKill}");
    }

    private static void TryEffect(string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error($"[OMEGA] {name}に失敗しました: {ex}");
        }
    }
}
