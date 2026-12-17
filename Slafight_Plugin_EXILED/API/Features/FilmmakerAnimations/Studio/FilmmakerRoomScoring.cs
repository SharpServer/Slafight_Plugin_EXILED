using System;
using System.Collections.Generic;

namespace Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;

// Deliberately independent of game assemblies so the matching policy is testable.
public sealed class RoomScoreDescriptor
{
    public string Type { get; set; } = "";
    public string Zone { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    public int Yaw { get; set; }
    public List<string> LandmarkTypes { get; set; } = new List<string>();
    public List<int?> LandmarkHops { get; set; } = new List<int?>();
    public List<string> Neighbors { get; set; } = new List<string>();
    public float LandmarkDistance { get; set; } = float.PositiveInfinity;
}

public readonly struct RoomScoreResult
{
    public RoomScoreResult(string status, int index, int candidates) { Status = status; Index = index; Candidates = candidates; }
    public string Status { get; }
    public int Index { get; }
    public int Candidates { get; }
}

public static class FilmmakerRoomScoring
{
    public static string EffectiveFallback(string roomFallback, string sceneFallback)
    {
        string value = (roomFallback ?? "inherit").ToLowerInvariant();
        if (value == "inherit") value = (sceneFallback ?? "skip").ToLowerInvariant();
        return value == "anchor" || value == "substitute" ? value : "skip";
    }

    /// <summary>Substitute room types, tried in order ("HczStraightC, HczStraightPipeRoom").</summary>
    public static List<string> Substitutes(string substitute)
    {
        var result = new List<string>();
        foreach (string part in (substitute ?? "").Split(','))
        {
            string type = part.Trim();
            if (type.Length > 0 && !result.Exists(x => string.Equals(x, type, StringComparison.OrdinalIgnoreCase))) result.Add(type);
        }
        return result;
    }

    public static RoomScoreResult Resolve(RoomScoreDescriptor reference, IReadOnlyList<RoomScoreDescriptor> candidates, string onTie)
    {
        int best = -1, bestScore = int.MaxValue, count = 0, exact = -1;
        for (int i = 0; i < candidates.Count; i++)
        {
            RoomScoreDescriptor c = candidates[i];
            if (!string.Equals(reference.Type, c.Type, StringComparison.OrdinalIgnoreCase)) continue;
            int yaw = Math.Abs((reference.Yaw - c.Yaw) % 360);
            yaw = Math.Min(yaw, 360 - yaw);
            if (reference.X == c.X && reference.Y == c.Y && reference.Z == c.Z && yaw < 2 && exact < 0) exact = i;
            if (string.IsNullOrWhiteSpace(reference.Zone) || string.Equals(reference.Zone, c.Zone, StringComparison.OrdinalIgnoreCase)) count++;
        }
        if (exact >= 0) return new RoomScoreResult("exact", exact, count);
        // A type-only reference (converted from a legacy key) has nothing to compare: every candidate
        // ties and the first one wins, exactly like the legacy first-of-type lookup.
        bool described = reference.LandmarkHops.Count > 0 || reference.Neighbors.Count > 0;
        bool tied = false;
        for (int i = 0; i < candidates.Count; i++)
        {
            RoomScoreDescriptor c = candidates[i];
            if (!string.Equals(reference.Type, c.Type, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(reference.Zone) && !string.Equals(reference.Zone, c.Zone, StringComparison.OrdinalIgnoreCase))) continue;
            int score = 0;
            for (int j = 0; j < reference.LandmarkHops.Count; j++)
                score += j >= c.LandmarkHops.Count || !c.LandmarkHops[j].HasValue || !reference.LandmarkHops[j].HasValue
                    ? 4 : Math.Abs(c.LandmarkHops[j].Value - reference.LandmarkHops[j].Value);
            var remaining = new List<string>(c.Neighbors);
            foreach (string n in reference.Neighbors)
            {
                int at = remaining.FindIndex(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
                if (at < 0) score++; else remaining.RemoveAt(at);
            }
            if (described) score += remaining.Count;
            if (score < bestScore) { best = i; bestScore = score; tied = false; }
            else if (score == bestScore)
            {
                tied = true;
                if (c.LandmarkDistance < candidates[best].LandmarkDistance) best = i;
            }
        }
        if (best < 0 || (tied && string.Equals(onTie, "fallback", StringComparison.OrdinalIgnoreCase)))
            return new RoomScoreResult("missing", -1, count);
        return new RoomScoreResult(tied ? "approximate" : "matched", best, count);
    }
}
