using System;
using System.Collections.Generic;
using System.Linq;
using Exiled.API.Enums;
using Exiled.API.Features;
using Newtonsoft.Json;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

public enum SceneBlendMode
{
    Smooth,
    Linear,
    Cut,
}

public sealed class SceneVec3
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }

    public SceneVec3() { }

    public SceneVec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static SceneVec3 From(Vector3 v) => new(v.x, v.y, v.z);
    public Vector3 ToVector3() => new(X, Y, Z);
}

public sealed class SceneEuler
{
    public float Pitch { get; set; }
    public float Yaw { get; set; }
    public float Roll { get; set; }

    public SceneEuler() { }

    public SceneEuler(float pitch, float yaw, float roll = 0f)
    {
        Pitch = pitch;
        Yaw = yaw;
        Roll = roll;
    }

    public static SceneEuler From(Quaternion q)
    {
        Vector3 e = q.eulerAngles;
        return new SceneEuler(NormalizeAngle(e.x), NormalizeAngle(e.y), NormalizeAngle(e.z));
    }

    public Quaternion ToQuaternion() => Quaternion.Euler(Pitch, Yaw, Roll);

    private static float NormalizeAngle(float angle)
    {
        angle %= 360f;
        if (angle > 180f) angle -= 360f;
        if (angle < -180f) angle += 360f;
        return angle;
    }
}

public sealed class SceneRoomCoords
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
}

public sealed class SceneRoomLandmark
{
    public string Type { get; set; } = string.Empty;
    public int Hops { get; set; }
}

public sealed class SceneRoomRef
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Zone { get; set; } = string.Empty;
    public SceneRoomCoords Coords { get; set; } = new();
    public int Yaw { get; set; }
    public List<SceneRoomLandmark> Landmarks { get; set; } = [];
    public List<string> Neighbors { get; set; } = [];
    public string Fallback { get; set; } = "inherit";
    public string Substitute { get; set; } = string.Empty;
    public string OnTie { get; set; } = "nearest";
}

public sealed class SceneMarker
{
    public float Time { get; set; }
    public string Label { get; set; } = string.Empty;
}

public sealed class SceneTransformKey
{
    public float Time { get; set; }
    public SceneVec3 Position { get; set; } = new();
    public SceneEuler Rotation { get; set; } = new();
    public string Blend { get; set; } = nameof(SceneBlendMode.Smooth);
    [JsonProperty("lookAt")]
    public string LookAt { get; set; } = string.Empty;
    [JsonProperty("shake")]
    public float Shake { get; set; }
    // SL 14.2.7 and 15.0 MainCameraController controls local pose, not a synced FOV;
    // FpcStandardRoleBase.TryGetViewmodelFov only selects the local viewmodel FOV.
    // Retained as scene data until a reliable server-controlled camera FOV exists.
    [JsonProperty("fov")]
    public float Fov { get; set; }

    /// <summary>
    /// 座標の基準にする部屋 (<see cref="RoomType"/>)。キャプチャ時にその場の部屋が自動で入ります。
    /// 空ならシーンの <see cref="FilmmakerScene.AnchorRoom"/>、それも空ならワールド座標です。
    /// </summary>
    public string Room { get; set; } = string.Empty;
    public string RoomRef { get; set; } = string.Empty;

    public SceneBlendMode ParsedBlend =>
        Enum.TryParse(Blend, true, out SceneBlendMode mode) ? mode : SceneBlendMode.Smooth;
}

public sealed class SceneActionPin
{
    public float Time { get; set; }
    public string Path { get; set; } = string.Empty;
}

public sealed class SceneActorTrack
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
    public string Name { get; set; } = "Actor";
    public string Role { get; set; } = "ClassD";
    public List<string> Items { get; set; } = [];
    public bool Noclip { get; set; }

    /// <summary>歩いている間は進行方向を向く (止まるとキーの向き)。</summary>
    public bool FaceTravel { get; set; }
    [JsonProperty("gait")]
    public string Gait { get; set; } = "auto";

    public List<SceneTransformKey> Keys { get; set; } = [];
    public List<SceneActionPin> Actions { get; set; } = [];
}

public sealed class SceneLightKey
{
    public float Time { get; set; }
    public SceneVec3 Position { get; set; } = new();
    public string Color { get; set; } = "#ffffff";
    public float Intensity { get; set; } = 300f;
    public float Range { get; set; } = 12f;
    public string Blend { get; set; } = nameof(SceneBlendMode.Smooth);

    /// <summary>
    /// 座標の基準にする部屋 (<see cref="RoomType"/>)。キャプチャ時にその場の部屋が自動で入ります。
    /// 空ならシーンの <see cref="FilmmakerScene.AnchorRoom"/>、それも空ならワールド座標です。
    /// </summary>
    public string Room { get; set; } = string.Empty;
    public string RoomRef { get; set; } = string.Empty;

    public SceneBlendMode ParsedBlend =>
        Enum.TryParse(Blend, true, out SceneBlendMode mode) ? mode : SceneBlendMode.Smooth;
}

public sealed class SceneLightTrack
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
    public string Name { get; set; } = "Key Light";
    public bool Shadows { get; set; } = true;
    public List<SceneLightKey> Keys { get; set; } = [];
}

public sealed class SceneRoomLightEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
    public float Time { get; set; }
    public string Room { get; set; } = string.Empty;
    public bool LightsOn { get; set; } = true;
    public string Color { get; set; } = string.Empty;
}

public sealed class SceneAudioEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
    public float Time { get; set; }
    public string ClipPath { get; set; } = string.Empty;
    public float Volume { get; set; } = 1f;
    public float FadeIn { get; set; }
    public bool Loop { get; set; }
    public bool IsSpatial { get; set; }
    public float MaxDistance { get; set; } = 35f;
    public float MinDistance { get; set; } = 1f;
    public string AttachActorId { get; set; } = string.Empty;
    public SceneVec3 Position { get; set; } = new();
    public float? StopAt { get; set; }

    /// <summary>
    /// 座標の基準にする部屋 (<see cref="RoomType"/>)。キャプチャ時にその場の部屋が自動で入ります。
    /// 空ならシーンの <see cref="FilmmakerScene.AnchorRoom"/>、それも空ならワールド座標です。
    /// </summary>
    public string Room { get; set; } = string.Empty;
    public string RoomRef { get; set; } = string.Empty;
}

public sealed class SceneGameEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 8);
    public float Time { get; set; }

    /// <summary>
    /// イベント種別: Cassie / Hint / Broadcast / Door / Explosion / FlickerLights / Warhead / Schematic / CustomCue
    /// </summary>
    public string Type { get; set; } = "Hint";

    public string Label { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public float Duration { get; set; } = 5f;
    public bool Flag { get; set; }
    public SceneVec3 Position { get; set; } = new();
    public SceneEuler Rotation { get; set; } = new();
    public SceneVec3 Scale { get; set; } = new(1f, 1f, 1f);

    /// <summary>同じイベントで長さだけ変えた複製（途中再生で残り時間だけ実行する用）。</summary>
    public SceneGameEvent WithDuration(float duration)
    {
        var copy = (SceneGameEvent)MemberwiseClone();
        copy.Duration = duration;
        return copy;
    }

    /// <summary>
    /// 座標の基準にする部屋 (<see cref="RoomType"/>)。キャプチャ時にその場の部屋が自動で入ります。
    /// 空ならシーンの <see cref="FilmmakerScene.AnchorRoom"/>、それも空ならワールド座標です。
    /// </summary>
    public string Room { get; set; } = string.Empty;
    public string RoomRef { get; set; } = string.Empty;
}

/// <summary>
/// カメラ・複数ダミー・アクション・ライト・部屋照明・BGM を 1 ファイルで管理するマルチトラック演出シーンです。
/// </summary>
public sealed class FilmmakerScene
{
    /// <summary>2: 各キー・音声・イベントが自分の基準部屋 (<c>Room</c>) を持つ。</summary>
    public int FormatVersion { get; set; } = 3;
    public string RoomFallback { get; set; } = "skip";
    public List<SceneRoomRef> RoomRefs { get; set; } = [];
    public List<SceneMarker> Markers { get; set; } = [];
    public string Name { get; set; } = "UntitledScene";
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// 全体の尺（秒）。キーの最大時刻より小さい場合は自動拡張されます。
    /// </summary>
    public float Duration { get; set; } = 15f;

    public bool Loop { get; set; }

    /// <summary>
    /// 基準にする部屋名 (<see cref="RoomType"/>)。空ならワールド絶対座標として扱います。
    /// </summary>
    public string AnchorRoom { get; set; } = string.Empty;

    public List<SceneTransformKey> CameraKeys { get; set; } = [];
    public List<SceneActorTrack> Actors { get; set; } = [];
    public List<SceneLightTrack> Lights { get; set; } = [];
    public List<SceneRoomLightEvent> RoomLights { get; set; } = [];
    public List<SceneAudioEvent> Audio { get; set; } = [];
    public List<SceneGameEvent> Events { get; set; } = [];

    public bool HasCameraMotion => CameraKeys is { Count: > 0 };

    /// <summary>
    /// 時刻順の安定ソート。List.Sort は不安定なので、同時刻に重ねたキー (到達キー → Cut) の順序が崩れる。
    /// </summary>
    private static void SortByTime<T>(List<T> list, Func<T, float> time)
    {
        List<T> sorted = list.OrderBy(time).ToList();
        list.Clear();
        list.AddRange(sorted);
    }

    public void Normalize()
    {
        FilmmakerRoomResolver.InvalidateScene(this);
        RoomFallback ??= "skip";
        RoomRefs ??= [];
        Markers ??= [];
        RoomRefs.RemoveAll(x => x == null);
        Markers.RemoveAll(x => x == null);
        foreach (SceneRoomRef reference in RoomRefs)
        {
            reference.Id ??= string.Empty;
            reference.Type ??= string.Empty;
            reference.Zone ??= string.Empty;
            reference.Coords ??= new SceneRoomCoords();
            reference.Landmarks ??= [];
            reference.Landmarks.RemoveAll(x => x == null);
            foreach (SceneRoomLandmark landmark in reference.Landmarks) landmark.Type ??= string.Empty;
            reference.Neighbors ??= [];
            reference.Neighbors.RemoveAll(x => x == null);
            reference.Fallback ??= "inherit";
            reference.Substitute ??= string.Empty;
            reference.OnTie ??= "nearest";
        }
        foreach (SceneMarker marker in Markers) { marker.Time = Mathf.Max(0f, marker.Time); marker.Label ??= string.Empty; }
        SortByTime(Markers, x => x.Time);
        CameraKeys ??= [];
        Actors ??= [];
        Lights ??= [];
        RoomLights ??= [];
        Audio ??= [];
        Events ??= [];
        CameraKeys.RemoveAll(x => x == null);
        Actors.RemoveAll(x => x == null);
        Lights.RemoveAll(x => x == null);
        RoomLights.RemoveAll(x => x == null);
        Audio.RemoveAll(x => x == null);
        Events.RemoveAll(x => x == null);

        SortByTime(CameraKeys, x => x.Time);
        foreach (SceneTransformKey key in CameraKeys)
        {
            key.Time = Mathf.Max(0f, key.Time);
            key.Position ??= new SceneVec3();
            key.Rotation ??= new SceneEuler();
            key.Room ??= string.Empty;
            key.RoomRef ??= string.Empty;
            key.LookAt ??= string.Empty;
            key.Shake = float.IsNaN(key.Shake) ? 0f : Mathf.Clamp01(key.Shake);
        }

        foreach (SceneActorTrack actor in Actors)
        {
            actor.Gait = (actor.Gait ?? "auto").Trim().ToLowerInvariant();
            if (actor.Gait != "walk" && actor.Gait != "sprint" && actor.Gait != "sneak") actor.Gait = "auto";
            actor.Keys ??= [];
            actor.Actions ??= [];
            actor.Items ??= [];
            actor.Items.RemoveAll(x => x == null);
            actor.Keys.RemoveAll(x => x == null);
            actor.Actions.RemoveAll(x => x == null);
            SortByTime(actor.Keys, x => x.Time);
            SortByTime(actor.Actions, x => x.Time);
            foreach (SceneTransformKey key in actor.Keys)
            {
                key.Time = Mathf.Max(0f, key.Time);
                key.Position ??= new SceneVec3();
                key.Rotation ??= new SceneEuler();
                key.Room ??= string.Empty;
            key.RoomRef ??= string.Empty;
            }
            foreach (SceneActionPin pin in actor.Actions)
                pin.Time = Mathf.Max(0f, pin.Time);
        }

        foreach (SceneLightTrack light in Lights)
        {
            light.Keys ??= [];
            light.Keys.RemoveAll(x => x == null);
            SortByTime(light.Keys, x => x.Time);
            foreach (SceneLightKey key in light.Keys)
            {
                key.Time = Mathf.Max(0f, key.Time);
                key.Position ??= new SceneVec3();
                key.Room ??= string.Empty;
            key.RoomRef ??= string.Empty;
            }
        }

        SortByTime(RoomLights, x => x.Time);
        SortByTime(Audio, x => x.Time);
        SortByTime(Events, x => x.Time);
        foreach (SceneGameEvent ev in Events)
        {
            ev.Time = Mathf.Max(0f, ev.Time);
            ev.Position ??= new SceneVec3();
            ev.Rotation ??= new SceneEuler();
            ev.Scale ??= new SceneVec3(1f, 1f, 1f);
            ev.Room ??= string.Empty;
            ev.RoomRef ??= string.Empty;
        }
        foreach (SceneAudioEvent a in Audio)
        {
            a.Time = Mathf.Max(0f, a.Time);
            a.Position ??= new SceneVec3();
            a.Room ??= string.Empty;
            a.RoomRef ??= string.Empty;
        }

        float maxTime = 0f;
        if (CameraKeys.Count > 0) maxTime = Mathf.Max(maxTime, CameraKeys[CameraKeys.Count - 1].Time);
        foreach (SceneActorTrack actor in Actors)
        {
            if (actor.Keys.Count > 0) maxTime = Mathf.Max(maxTime, actor.Keys[actor.Keys.Count - 1].Time);
            if (actor.Actions.Count > 0) maxTime = Mathf.Max(maxTime, actor.Actions[actor.Actions.Count - 1].Time);
        }
        foreach (SceneLightTrack light in Lights)
        {
            if (light.Keys.Count > 0) maxTime = Mathf.Max(maxTime, light.Keys[light.Keys.Count - 1].Time);
        }
        if (RoomLights.Count > 0) maxTime = Mathf.Max(maxTime, RoomLights[RoomLights.Count - 1].Time);
        if (Audio.Count > 0) maxTime = Mathf.Max(maxTime, Audio.Max(a => a.StopAt ?? a.Time));
        if (Events.Count > 0) maxTime = Mathf.Max(maxTime, Events[Events.Count - 1].Time);

        Duration = Mathf.Max(1f, Mathf.Max(Duration, maxTime));
    }

    /// <summary>
    /// <see cref="AnchorRoom"/> が指定されている場合、その部屋の基準位置と回転を解決します。
    /// </summary>
    public bool TryResolveAnchor(out Vector3 anchorPos, out Quaternion anchorRot)
        => TryResolveRoom(AnchorRoom, out anchorPos, out anchorRot);

    /// <summary>
    /// 部屋名 (<see cref="RoomType"/>) からこのラウンドの位置と回転を引きます。同種の部屋が複数あるときは最初の 1 つです。
    /// </summary>
    public static bool TryResolveRoom(string roomName, out Vector3 roomPos, out Quaternion roomRot)
    {
        roomPos = Vector3.zero;
        roomRot = Quaternion.identity;

        if (string.IsNullOrWhiteSpace(roomName) ||
            !Enum.TryParse(roomName, true, out RoomType roomType) ||
            roomType == RoomType.Unknown)
            return false;

        Room room = Room.Get(roomType);
        if (room == null)
            return false;

        roomPos = room.Position;
        roomRot = room.Rotation;
        return true;
    }

    /// <summary>
    /// その種類の部屋がこのマップに 1 つしかないか。複数あると別シードでどれを指すか決まらない。
    /// </summary>
    public static bool IsUniqueRoom(RoomType roomType)
        => roomType != RoomType.Unknown && Room.List.Count(r => r.Type == roomType) == 1;

    /// <summary>
    /// キャプチャした地点の基準部屋を決めます。今いる部屋がマップに 1 つだけならその部屋、
    /// そうでなければ空文字（= シードをまたいで再現できないので <see cref="AnchorRoom"/> かワールド座標）。
    /// </summary>
    public static string PickCaptureRoom(Room current, out bool unique)
    {
        unique = current != null && IsUniqueRoom(current.Type);
        return unique ? current.Type.ToString() : string.Empty;
    }

    /// <summary>
    /// 要素ごとの基準部屋 <paramref name="room"/>（空ならシードの <see cref="AnchorRoom"/>）からワールド座標へ変換します。
    /// </summary>
    public void ToWorld(Vector3 localPos, Quaternion localRot, string room, out Vector3 worldPos, out Quaternion worldRot)
    {
        if (TryResolveRoom(string.IsNullOrWhiteSpace(room) ? AnchorRoom : room, out Vector3 anchorPos, out Quaternion anchorRot))
        {
            worldPos = anchorPos + anchorRot * localPos;
            worldRot = anchorRot * localRot;
            return;
        }

        worldPos = localPos;
        worldRot = localRot;
    }

    public bool TryToWorld(Vector3 localPos, Quaternion localRot, string room, string roomRef, out Vector3 worldPos, out Quaternion worldRot)
    {
        if (string.IsNullOrWhiteSpace(roomRef))
        {
            ToWorld(localPos, localRot, room, out worldPos, out worldRot);
            return true;
        }
        Room resolved = FilmmakerRoomResolver.Resolve(this, roomRef).Room;
        if (resolved == null)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;
            return false;
        }
        worldPos = resolved.Position + resolved.Rotation * localPos;
        worldRot = resolved.Rotation * localRot;
        return true;
    }

    public bool TryToLocal(Vector3 worldPos, Quaternion worldRot, string room, string roomRef, out Vector3 localPos, out Quaternion localRot)
    {
        if (string.IsNullOrWhiteSpace(roomRef))
        {
            ToLocal(worldPos, worldRot, room, out localPos, out localRot);
            return true;
        }
        Room resolved = FilmmakerRoomResolver.Resolve(this, roomRef).Room;
        if (resolved == null)
        {
            localPos = Vector3.zero;
            localRot = Quaternion.identity;
            return false;
        }
        Quaternion inv = Quaternion.Inverse(resolved.Rotation);
        localPos = inv * (worldPos - resolved.Position);
        localRot = inv * worldRot;
        return true;
    }

    public void ToWorld(Vector3 localPos, Quaternion localRot, out Vector3 worldPos, out Quaternion worldRot)
        => ToWorld(localPos, localRot, null, out worldPos, out worldRot);

    /// <summary>
    /// ワールド座標を基準部屋 <paramref name="room"/>（空ならシーンの <see cref="AnchorRoom"/>）のローカル座標へ変換します。
    /// </summary>
    public void ToLocal(Vector3 worldPos, Quaternion worldRot, string room, out Vector3 localPos, out Quaternion localRot)
    {
        if (TryResolveRoom(string.IsNullOrWhiteSpace(room) ? AnchorRoom : room, out Vector3 anchorPos, out Quaternion anchorRot))
        {
            Quaternion inv = Quaternion.Inverse(anchorRot);
            localPos = inv * (worldPos - anchorPos);
            localRot = inv * worldRot;
            return;
        }

        localPos = worldPos;
        localRot = worldRot;
    }

    public void ToLocal(Vector3 worldPos, Quaternion worldRot, out Vector3 localPos, out Quaternion localRot)
        => ToLocal(worldPos, worldRot, null, out localPos, out localRot);
}
