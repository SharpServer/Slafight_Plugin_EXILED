using System.Collections.Generic;
using System.Linq;
using Exiled.API.Features;
using MEC;
using Slafight_Plugin_EXILED.Extensions;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

/// <summary>
/// Studio の「歩いて録る」: ビューアの動きをアクターの経路として記録します。
/// 開始するとビューアが動き出すまで待ち、動いた瞬間にシーンを頭出し再生して、その間の位置と向きを
/// 部屋基準で一定間隔に記録します。Studio 側で間引いてキーにします。
/// </summary>
internal static class FilmmakerStudioRecorder
{
    /// <summary>この距離 (m) 動いたら録画を始める。</summary>
    private const float StartDistance = 0.05f;

    /// <summary>シーン時間での記録間隔 (秒)。</summary>
    private const float SampleInterval = 0.05f;

    internal enum RecordPhase
    {
        Idle,
        Armed,
        Recording,
        Done,
    }

    internal sealed class Sample
    {
        public float Time { get; set; }
        public SceneVec3 Position { get; set; }
        public SceneEuler Rotation { get; set; }
        public string Room { get; set; }
        public string RoomKey { get; set; }
    }

    private static readonly List<Sample> Samples = [];
    private static readonly Dictionary<string, SceneRoomRef> Rooms = new();
    private static CoroutineHandle loop;
    private static FilmmakerScenePlayer session;

    internal static RecordPhase Phase { get; private set; }

    internal static string PhaseName => Phase.ToString().ToLowerInvariant();

    /// <summary>
    /// 録画を待機状態にします。<paramref name="player"/> が動き出したら <paramref name="fromTime"/> から再生しつつ記録します。
    /// </summary>
    internal static void Arm(FilmmakerScenePlayer preview, Player player, string actorId, float fromTime)
    {
        Cancel();
        session = preview;
        Samples.Clear();
        Phase = RecordPhase.Armed;
        loop = Timing.RunCoroutine(Run(preview, player.GetNetId(), player.Position, actorId, fromTime));
    }

    /// <summary>録画を終えて記録を返します (待機中に止めた場合は空)。</summary>
    internal static List<Sample> Finish(out Dictionary<string, SceneRoomRef> rooms)
    {
        List<Sample> result = [.. Samples];
        rooms = new Dictionary<string, SceneRoomRef>(Rooms);
        Cancel();
        return result;
    }

    /// <summary>記録を捨てて、プレビューを通常の状態に戻します。</summary>
    internal static void Cancel()
    {
        if (loop.IsRunning)
            Timing.KillCoroutines(loop);
        loop = default;

        if (session is { IsDisposed: false })
        {
            if (Phase == RecordPhase.Recording)
                session.Pause();
            session.ApplyCamera = true;
            session.HeldActorId = null;
        }

        session = null;
        Samples.Clear();
        Rooms.Clear();
        Phase = RecordPhase.Idle;
    }

    private static IEnumerator<float> Run(FilmmakerScenePlayer preview, uint netId, Vector3 origin, string actorId, float fromTime)
    {
        // 録る対象のアクターはその場で止めておく (ビューアと重ならないように動かさない)。
        preview.HeldActorId = actorId;
        Find(netId)?.ShowHint(
            "<size=24><color=#ffaa33>● 経路録画 待機中</color></size>\n<size=19>動き出すと録画開始 / 中クリック or Y で終了</size>",
            4f);

        while (Phase == RecordPhase.Armed)
        {
            yield return Timing.WaitForOneFrame;
            Player player = Find(netId);
            if (player == null || preview.IsDisposed)
            {
                Phase = RecordPhase.Done;
                yield break;
            }

            if ((player.Position - origin).sqrMagnitude >= StartDistance * StartDistance)
                break;
        }

        Phase = RecordPhase.Recording;
        preview.ApplyCamera = false;
        preview.SetMovementLock(false);
        preview.Play(fromTime);
        Find(netId)?.ShowHint(
            "<size=24><color=#ff4444>● 経路録画中…</color></size>\n<size=19>中クリック or Y で録画終了</size>",
            3f);

        float nextSample = float.NegativeInfinity;
        while (Phase == RecordPhase.Recording)
        {
            Player player = Find(netId);
            if (player == null || preview.IsDisposed)
                break;

            float time = preview.CurrentTime;
            if (time >= nextSample)
            {
                Record(preview.Scene, player, time);
                nextSample = time + SampleInterval;
            }

            // シーンの最後まで来たら終わり。
            if (!preview.IsPlaying)
                break;

            yield return Timing.WaitForOneFrame;
        }

        Phase = RecordPhase.Done;
    }

    private static void Record(FilmmakerScene scene, Player player, float time)
    {
        if (scene == null)
            return;

        Room current = player.CurrentRoom;
        SceneRoomRef descriptor = FilmmakerRoomResolver.Describe(current);
        string room = current?.Type.ToString() ?? string.Empty;
        string roomKey = string.Empty;
        Vector3 localPos = player.Position;
        Quaternion localRot = player.CameraTransform.rotation;
        if (descriptor != null)
        {
            roomKey = $"{descriptor.Type}:{descriptor.Coords.X}:{descriptor.Coords.Y}:{descriptor.Coords.Z}:{descriptor.Yaw}";
            if (!Rooms.ContainsKey(roomKey)) Rooms[roomKey] = descriptor;
            Quaternion inverse = Quaternion.Inverse(current.Rotation);
            localPos = inverse * (localPos - current.Position);
            localRot = inverse * localRot;
        }
        Samples.Add(new Sample
        {
            Time = time,
            Position = SceneVec3.From(localPos),
            Rotation = SceneEuler.From(localRot),
            Room = room,
            RoomKey = roomKey,
        });
    }

    private static Player Find(uint netId)
        => Player.List.FirstOrDefault(p => p.IsSafePlayer() && p.GetNetId() == netId);
}
