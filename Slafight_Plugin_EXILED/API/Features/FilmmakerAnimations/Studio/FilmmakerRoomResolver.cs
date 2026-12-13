using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Exiled.API.Enums;
using Exiled.API.Features;
using UnityEngine;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

internal readonly struct SceneRoomResolution
{
    internal SceneRoomResolution(Room room, string status, int candidates) { Room = room; Status = status; Candidates = candidates; }
    internal Room Room { get; }
    internal string Status { get; }
    internal int Candidates { get; }
}

// All operations are called on the game thread. The index and graph belong to one map.
internal static class FilmmakerRoomResolver
{
    private static List<Room> rooms;
    private static Dictionary<string, List<Room>> byType;
    private static Dictionary<Room, Dictionary<Room, int>> landmarkHops;
    // Descriptors never change within one map; the recorder asks 20 times a second.
    private static Dictionary<Room, SceneRoomRef> described;
    private static ConditionalWeakTable<FilmmakerScene, Dictionary<string, SceneRoomResolution>> cache = new();

    internal static void Invalidate()
    {
        rooms = null;
        byType = null;
        landmarkHops = null;
        described = null;
        cache = new ConditionalWeakTable<FilmmakerScene, Dictionary<string, SceneRoomResolution>>();
    }

    internal static void InvalidateScene(FilmmakerScene scene) => cache.Remove(scene);

    private static bool Alive(Room room) => room != null && room.Identifier != null && room.Transform != null;

    private static void EnsureIndex()
    {
        if (rooms != null) return;
        Invalidate();
        rooms = Room.List.Where(Alive).ToList();
        described = new Dictionary<Room, SceneRoomRef>();
        byType = rooms.GroupBy(r => r.Type.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        landmarkHops = new Dictionary<Room, Dictionary<Room, int>>();
        foreach (List<Room> group in byType.Values)
        {
            if (group.Count != 1) continue;
            Room root = group[0];
            var distances = new Dictionary<Room, int> { [root] = 0 };
            var queue = new List<Room> { root };
            for (int index = 0; index < queue.Count; index++)
            {
                Room current = queue[index];
                foreach (var id in current.Identifier.ConnectedRooms)
                {
                    Room next = Room.Get(id);
                    if (!Alive(next) || distances.ContainsKey(next)) continue;
                    distances[next] = distances[current] + 1;
                    queue.Add(next);
                }
            }
            landmarkHops[root] = distances;
        }
    }

    private static SceneRoomCoords Coords(Room room)
    {
#if SCPSL_15
        Vector3Int coords = room.Identifier.MainCoords ?? default;
#else
        Vector3Int coords = room.Identifier.MainCoords;
#endif
        return new SceneRoomCoords { X = coords.x, Y = coords.y, Z = coords.z };
    }

    internal static SceneRoomRef Describe(Room room)
    {
        if (!Alive(room)) return null;
        EnsureIndex();
        if (described.TryGetValue(room, out SceneRoomRef known)) return known;
        var result = new SceneRoomRef
        {
            Type = room.Type.ToString(), Zone = room.Zone.ToString(), Coords = Coords(room),
            Yaw = Mathf.RoundToInt(room.Rotation.eulerAngles.y),
            Neighbors = room.Identifier.ConnectedRooms.Select(Room.Get).Where(Alive)
                .Select(r => r.Type.ToString()).OrderBy(x => x, StringComparer.Ordinal).ToList(),
        };
        result.Landmarks = landmarkHops.Where(p => p.Key != room && p.Value.ContainsKey(room))
            .OrderBy(p => p.Value[room]).ThenBy(p => (p.Key.Position - room.Position).sqrMagnitude)
            .ThenBy(p => p.Key.Type.ToString(), StringComparer.Ordinal)
            .Take(3).Select(p => new SceneRoomLandmark { Type = p.Key.Type.ToString(), Hops = p.Value[room] }).ToList();
        described[room] = result;
        return result;
    }

    internal static SceneRoomResolution Resolve(FilmmakerScene scene, string id)
    {
        EnsureIndex();
        Dictionary<string, SceneRoomResolution> results = cache.GetOrCreateValue(scene);
        if (results.TryGetValue(id, out SceneRoomResolution cached))
        {
            if (cached.Room == null || Alive(cached.Room)) return cached;
            Invalidate();
            EnsureIndex();
            results = cache.GetOrCreateValue(scene);
        }
        SceneRoomRef reference = scene.RoomRefs?.FirstOrDefault(r => r != null && r.Id == id);
        SceneRoomResolution resolution = ResolveUncached(scene, reference);
        results[id] = resolution;
        return resolution;
    }

    private static SceneRoomResolution ResolveUncached(FilmmakerScene scene, SceneRoomRef reference)
    {
        if (reference == null) return Fallback(scene, null, 0);
        byType.TryGetValue(reference.Type ?? "", out List<Room> candidates);
        candidates ??= new List<Room>();
        RoomScoreDescriptor target = ScoreReference(reference);
        var descriptors = candidates.Select(r => ScoreCandidate(r, reference)).ToList();
        RoomScoreResult scored = FilmmakerRoomScoring.Resolve(target, descriptors, reference.OnTie);
        return scored.Index >= 0 ? new SceneRoomResolution(candidates[scored.Index], scored.Status, scored.Candidates)
            : Fallback(scene, reference, scored.Candidates);
    }

    private static RoomScoreDescriptor ScoreReference(SceneRoomRef reference)
    {
        var c = reference.Coords ?? new SceneRoomCoords();
        return new RoomScoreDescriptor { Type = reference.Type, Zone = reference.Zone, X = c.X, Y = c.Y, Z = c.Z, Yaw = reference.Yaw,
            LandmarkHops = (reference.Landmarks ?? new List<SceneRoomLandmark>()).Select(x => (int?)x.Hops).ToList(),
            Neighbors = reference.Neighbors ?? new List<string>() };
    }

    private static RoomScoreDescriptor ScoreCandidate(Room room, SceneRoomRef reference)
    {
        SceneRoomRef description = Describe(room);
        var result = new RoomScoreDescriptor { Type = description.Type, Zone = description.Zone, X = description.Coords.X,
            Y = description.Coords.Y, Z = description.Coords.Z, Yaw = description.Yaw, Neighbors = description.Neighbors };
        bool first = true;
        foreach (SceneRoomLandmark landmark in reference.Landmarks ?? new List<SceneRoomLandmark>())
        {
            if (byType.TryGetValue(landmark.Type ?? "", out List<Room> roots) && roots.Count == 1 && landmarkHops.TryGetValue(roots[0], out var hops))
            {
                if (first) { result.LandmarkDistance = Vector3.Distance(room.Position, roots[0].Position); first = false; }
                result.LandmarkHops.Add(hops.TryGetValue(room, out int distance) ? (int?)distance : null);
            }
            else result.LandmarkHops.Add(null);
        }
        return result;
    }

    private static SceneRoomResolution Fallback(FilmmakerScene scene, SceneRoomRef reference, int candidates)
    {
        string policy = FilmmakerRoomScoring.EffectiveFallback(reference?.Fallback, scene.RoomFallback);
        Room room = null;
        if (policy == "anchor" && Enum.TryParse(scene.AnchorRoom, true, out RoomType anchor)) room = Room.Get(anchor);
        if (policy == "substitute")
        {
            // The first listed type this map has; of several rooms of it, the one nearest the landmark.
            foreach (string type in FilmmakerRoomScoring.Substitutes(reference?.Substitute))
            {
                if (!byType.TryGetValue(type, out List<Room> substitutes) || substitutes.Count == 0) continue;
                room = substitutes.OrderBy(r => ScoreCandidate(r, reference).LandmarkDistance).First();
                break;
            }
        }
        return Alive(room) ? new SceneRoomResolution(room, policy, candidates) : new SceneRoomResolution(null, "skipped", candidates);
    }
}
