using System.Collections.Generic;
using Slafight_Plugin_EXILED.API.Features.FilmmakerAnimations;
using Xunit;

public class RoomScoringTests
{
    private static RoomScoreDescriptor Room(int x, int? hops = 2, float distance = 1) => new RoomScoreDescriptor
    { Type = "Straight", Zone = "Heavy", X = x, LandmarkHops = new List<int?> { hops }, LandmarkDistance = distance };
    [Fact] public void Exact() => Assert.Equal("exact", FilmmakerRoomScoring.Resolve(Room(1), new[] { Room(1) }, "nearest").Status);
    [Fact] public void LandmarkMatch() => Assert.Equal(1, FilmmakerRoomScoring.Resolve(Room(1), new[] { Room(2, 5), Room(3, 2) }, "nearest").Index);
    [Fact] public void NearestTie() { var r = FilmmakerRoomScoring.Resolve(Room(1), new[] { Room(2, 2, 8), Room(3, 2, 3) }, "nearest"); Assert.Equal("approximate", r.Status); Assert.Equal(1, r.Index); }
    [Fact] public void FallbackTie() => Assert.Equal("missing", FilmmakerRoomScoring.Resolve(Room(1), new[] { Room(2), Room(3) }, "fallback").Status);
    [Fact] public void MissingType() => Assert.Equal("missing", FilmmakerRoomScoring.Resolve(Room(1), new[] { new RoomScoreDescriptor { Type = "Other" } }, "nearest").Status);
    [Fact] public void AbsentLandmarkPenalty() => Assert.Equal(1, FilmmakerRoomScoring.Resolve(Room(1), new[] { Room(2, null), Room(3, 3) }, "nearest").Index);
    private static RoomScoreDescriptor TypeOnly() => new RoomScoreDescriptor { Type = "Straight", X = -10000, Y = -10000, Z = -10000 };
    private static RoomScoreDescriptor WithNeighbors(int x, params string[] neighbors) => new RoomScoreDescriptor { Type = "Straight", X = x, Neighbors = new List<string>(neighbors) };
    [Fact] public void TypeOnlySingleCandidateMatches() => Assert.Equal("matched", FilmmakerRoomScoring.Resolve(TypeOnly(), new[] { WithNeighbors(4, "A", "B") }, "nearest").Status);
    [Fact] public void TypeOnlyPicksFirstLikeLegacy()
    {
        // The neighbor count must not decide: the first instance wins, as Room.Get(type) did.
        var r = FilmmakerRoomScoring.Resolve(TypeOnly(), new[] { WithNeighbors(1, "A", "B", "C"), WithNeighbors(2, "A") }, "nearest");
        Assert.Equal("approximate", r.Status);
        Assert.Equal(0, r.Index);
    }
    [Fact] public void TypeOnlyTieCanFallBack() => Assert.Equal("missing", FilmmakerRoomScoring.Resolve(TypeOnly(), new[] { WithNeighbors(1), WithNeighbors(2) }, "fallback").Status);
    [Fact] public void SubstituteList() => Assert.Equal(new[] { "HczStraightC", "HczStraightPipeRoom" }, FilmmakerRoomScoring.Substitutes(" HczStraightC, ,HczStraightPipeRoom,hczstraightc "));
    [Theory] [InlineData("inherit", "skip", "skip")] [InlineData("inherit", "anchor", "anchor")] [InlineData("skip", "anchor", "skip")] [InlineData("anchor", "skip", "anchor")] [InlineData("substitute", "skip", "substitute")]
    public void Fallback(string room, string scene, string expected) => Assert.Equal(expected, FilmmakerRoomScoring.EffectiveFallback(room, scene));
}
