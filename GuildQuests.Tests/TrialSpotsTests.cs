using GuildQuests.Core;

namespace GuildQuests.Tests;

public class TrialSpotsTests
{
    [Fact]
    public void An_examiner_is_set_on_the_nearest_fighter()
    {
        Assert.Equal(1, FloorRules.Nearest(new(0, 0, 0), [new(50, 0, 0), new(-20, 0, 0), new(0, 0, 30)]));
        Assert.Equal(-1, FloorRules.Nearest(new(0, 0, 0), []));
    }

    const string Json = """
    { "version": 1, "sites": [
      { "site": 0, "floorY": 72, "stairFoot": [10, 5, -30], "officiant": [0, 72, 40], "arena": [[ -20, 72, 0 ], [20, 72, 0], [0, 72, -20]],
        "examinerSpots": [[-15, 72, 30], [0, 72, 30], [15, 72, 30]], "style": "Shek" }
    ] }
    """;

    [Fact]
    public void A_basement_gate_does_not_restrict_the_public_ground_floor()
    {
        var upper = TrialFloorSpots.Parse(Json, out _)[0];
        Assert.Equal(float.MaxValue, upper.GateHeight);
        foreach (float depth in new[] { -22f, -34f, -64f })
        {
            var basement = upper with { FloorY = depth };
            Assert.InRange(basement.GateHeight, 0, 45);
            Assert.True(basement.FloorY + basement.GateHeight < 0);
        }
    }

    [Fact]
    public void Parses_a_site()
    {
        var spots = TrialFloorSpots.Parse(Json, out var problems);
        Assert.Empty(problems);
        var s = spots[0];
        Assert.Equal(72, s.FloorY);
        Assert.Equal(new System.Numerics.Vector3(10, 5, -30), s.StairFoot);
        Assert.Equal(3, s.ExaminerSpots.Count);
        Assert.Equal(ExaminerStyle.Shek, s.Style);
    }

    [Fact]
    public void The_door_is_optional_and_the_outside_spot_follows_it()
    {
        Assert.Null(TrialFloorSpots.Parse(Json, out _)[0].Door);
        var json = Json.Replace("\"style\": \"Shek\"", "\"style\": \"Shek\", \"door\": [0, 0, 50], \"doorAway\": [0, 2]");
        var f = TrialFloorSpots.Parse(json, out var problems)[0];
        Assert.Empty(problems);
        Assert.Equal(new System.Numerics.Vector2(0, 1), f.DoorAway);
        // House at the origin, unturned: 10 m out of a door at z 50 is z 150.
        Assert.Equal(new System.Numerics.Vector2(0, 150), TrialFloorSpots.OutsideDoor(f, System.Numerics.Vector3.Zero, 0, 10));
        // Turned a quarter: the door and the way out turn with the house.
        var turned = TrialFloorSpots.OutsideDoor(f, System.Numerics.Vector3.Zero, MathF.PI / 2, 10);
        Assert.Equal(150, turned.X, 2);
        Assert.Equal(0, turned.Y, 2);
    }

    [Fact]
    public void A_site_missing_a_field_is_skipped_with_a_problem()
    {
        var spots = TrialFloorSpots.Parse("""{ "version": 1, "sites": [ { "site": 2, "floorY": 70 } ] }""", out var problems);
        Assert.Empty(spots);
        Assert.Single(problems);
    }

    [Fact]
    public void World_to_house_space_and_back_turns_with_the_yaw()
    {
        var house = new System.Numerics.Vector3(100, 10, 200);
        var p = TrialFloorSpots.ToWorld(new(10, 0, 0), house, yaw: MathF.PI / 2);
        Assert.Equal(new System.Numerics.Vector3(10, 0, 0), TrialFloorSpots.ToHouse(p, house, MathF.PI / 2), new Vec3Comparer(0.01f));
    }

    sealed class Vec3Comparer(float eps) : IEqualityComparer<System.Numerics.Vector3>
    {
        public bool Equals(System.Numerics.Vector3 a, System.Numerics.Vector3 b) => System.Numerics.Vector3.Distance(a, b) <= eps;
        public int GetHashCode(System.Numerics.Vector3 v) => 0;
    }
}
