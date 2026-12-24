using System.Numerics;
using Meitou.Simulation;
using GuildQuests.Game;

namespace GuildQuests.Tests;

/// <summary>
/// The spot outside a guild door where the examiners, the trial staff and a caravan are put (2026-11-10). Real run d3 at Mongrel: the old spot (a point
/// 70 m out, moved to the nearest walkable X/Z) was on top of the town wall, where the game makes a squad's people (the highest walkable surface), with no
/// way down. The fake world here has the game's two height rules: the highest surface for <c>GroundHeight(x, z)</c>, the surface within 12 of a height for
/// a walker's step.
/// </summary>
public class DoorApproachTests
{
    /// <summary>The ground at height 0, walkable except inside <see cref="Solid"/> boxes; raised walkable surfaces (wall tops, walkways) over boxes.</summary>
    sealed class FakeWalk : IWalkability
    {
        public readonly List<(float X0, float Z0, float X1, float Z1)> Solid = [];
        public readonly List<(float X0, float Z0, float X1, float Z1, float Y)> Raised = [];
        const float Limit = 12;

        IEnumerable<float> Surfaces(float x, float z)
        {
            if (!Solid.Exists(b => x >= b.X0 && x <= b.X1 && z >= b.Z0 && z <= b.Z1)) yield return 0;
            foreach (var r in Raised) if (x >= r.X0 && x <= r.X1 && z >= r.Z0 && z <= r.Z1) yield return r.Y;
        }

        public float GroundHeight(float x, float z) => Surfaces(x, z).DefaultIfEmpty(0).Max();
        public bool IsWalkable(float x, float z) => Surfaces(x, z).Any();
        public float GroundHeight(float x, float z, float nearY) =>
            Surfaces(x, z).Where(h => h <= nearY + Limit && h >= nearY - Limit).DefaultIfEmpty(0).Max();
        public bool IsWalkable(float x, float z, float nearY) => Surfaces(x, z).Any(h => h <= nearY + Limit && h >= nearY - Limit);
        public PathResult FindPath(Vector3 from, Vector3 to) => PathResult.NotFound;
    }

    static readonly Vector3 Door = Vector3.Zero;
    static readonly Vector2 Out = Vector2.UnitY;

    [Fact]
    public void On_open_ground_the_spot_is_the_full_distance_straight_out()
    {
        var spot = DoorApproach.Spot(new FakeWalk(), Door, Out, metres: 70);
        Assert.NotNull(spot);
        Assert.Equal(0, spot.Value.X, 1);
        Assert.Equal(700, spot.Value.Y, 1);
    }

    [Fact]
    public void A_wall_with_a_walkable_top_is_never_crossed_or_stood_on()
    {
        // Mongrel's case: the street ends at a wall 40 m out whose top (12 m up) is walkable; the old spot, 70 m out, was on it.
        var walk = new FakeWalk();
        walk.Solid.Add((-5000, 400, 5000, 5000));
        walk.Raised.Add((-5000, 400, 5000, 800, 120));
        var spot = DoorApproach.Spot(walk, Door, Out, metres: 70)!.Value;
        Assert.True(spot.Y < 400, $"spot {spot} is past the wall");
        Assert.Equal(0, walk.GroundHeight(spot.X, spot.Y));
        Assert.Equal(0, DoorApproach.Ground(walk, spot).Y);
    }

    [Fact]
    public void A_spot_under_a_walkway_is_never_chosen()
    {
        // The street goes on under a walkway 4 m up: a squad made there would be put on the walkway.
        var walk = new FakeWalk();
        walk.Raised.Add((-5000, 650, 5000, 750, 40));
        var spot = DoorApproach.Spot(walk, Door, Out, metres: 70)!.Value;
        Assert.Equal(0, walk.GroundHeight(spot.X, spot.Y));
        Assert.True(Vector2.Distance(spot, Vector2.Zero) > 600, "the ground before the walkway is still used");
    }

    [Fact]
    public void An_obstacle_in_front_of_the_door_turns_the_way_out()
    {
        var walk = new FakeWalk();
        walk.Solid.Add((-50, 20, 50, 60));
        var spot = DoorApproach.Spot(walk, Door, Out, metres: 70)!.Value;
        Assert.Equal(700, Vector2.Distance(spot, Vector2.Zero), 1);
        Assert.True(MathF.Abs(spot.X) > 50, $"spot {spot} goes through the obstacle");
    }

    [Fact]
    public void A_door_shut_in_gives_its_own_point_and_a_door_off_the_ground_gives_none()
    {
        var walk = new FakeWalk();
        foreach (var box in new[] { (-5000f, 3f, 5000f, 5000f), (-5000f, -5000f, 5000f, -3f), (3f, -5000f, 5000f, 5000f), (-5000f, -5000f, -3f, 5000f) })
            walk.Solid.Add(box);
        Assert.Equal(Vector2.Zero, DoorApproach.Spot(walk, Door, Out, metres: 70));
        Assert.Null(DoorApproach.Spot(new FakeWalk(), new Vector3(0, 300, 0), Out, metres: 70));
    }

    [Fact]
    public void A_door_on_a_raised_street_walks_out_on_that_street()
    {
        // The door opens onto a raised street (a plateau 12 m up), not the ground below it: the walk out stays up there.
        var walk = new FakeWalk();
        walk.Solid.Add((-5000, -5000, 5000, 5000));
        walk.Raised.Add((-5000, -5000, 5000, 300, 120));
        var spot = DoorApproach.Spot(walk, new Vector3(0, 120, 0), Out, metres: 70)!.Value;
        Assert.Equal(120, walk.GroundHeight(spot.X, spot.Y));
        Assert.True(spot.Y <= 300);
    }

    /// <summary>
    /// 0.7.8, Clownsteady: the door's recorded ground is the terrain under a landing 4.6 m up (the hall's own step on a slope). Every straight walk out
    /// falls off the landing; the way down is a ramp at its side. The fallback spreads from the landing with the step test and finds open ground.
    /// </summary>
    static FakeWalk Ledge()
    {
        var walk = new FakeWalk();
        walk.Solid.Add((-100, -50, 100, 50));
        walk.Raised.Add((-100, -50, 100, 50, 46));
        // The ramp: 10-unit strips from the landing's east edge down to the ground, 5 lower each (the walker steps 12).
        for (int k = 0; k < 9; k++)
        {
            float x0 = 100 + 10 * k;
            walk.Solid.Add((x0, -10, x0 + 10, 10));
            walk.Raised.Add((x0, -10, x0 + 10, 10, 41 - 5 * k));
        }
        return walk;
    }

    [Fact]
    public void A_door_on_a_ledge_over_a_slope_finds_open_ground_down_its_stair()
    {
        var walk = Ledge();
        // Without the house height (the old rule): nothing.
        Assert.Null(DoorApproach.Spot(walk, Door, Out, metres: 70));
        var spot = DoorApproach.Spot(walk, Door, Out, metres: 70, houseY: 60)!.Value;
        // On the ground (nothing over it), well away from the hall, within the asked distance.
        Assert.Equal(0, walk.GroundHeight(spot.X, spot.Y));
        Assert.InRange(Vector2.Distance(spot, Vector2.Zero), 300, 701);
    }

    [Fact]
    public void A_ledge_with_no_way_down_gives_no_spot_on_the_ground()
    {
        var walk = Ledge();
        walk.Raised.RemoveAll(r => r.X0 >= 100);
        // Only the landing itself is left: the spot is on it (open, nothing over it), never on the ground below.
        var spot = DoorApproach.Spot(walk, Door, Out, metres: 70, houseY: 60);
        Assert.NotNull(spot);
        Assert.Equal(46, walk.GroundHeight(spot!.Value.X, spot.Value.Y));
    }

    [Fact]
    public void No_surface_at_the_door_up_to_the_house_floor_gives_none()
    {
        var walk = new FakeWalk();
        walk.Solid.Add((-100, -100, 100, 100));
        Assert.Null(DoorApproach.Spot(walk, new Vector3(0, 0, 1), Out, metres: 70, houseY: 60));
    }

    /// <summary>0.8.1: a street 10 m below the hall's floor (0 against 100) with the hall's basement floor (42) reaching past the door, as at Clownsteady.</summary>
    sealed class SlopeWalk(bool streetAtDoor) : IWalkability
    {
        static bool Basement(float x, float z) => MathF.Abs(x) <= 100 && z is >= -50 and <= 100;
        IEnumerable<float> Surfaces(float x, float z)
        {
            if (streetAtDoor || !Basement(x, z)) yield return 30;
            if (Basement(x, z)) yield return 42;
        }
        public float TerrainHeight(float x, float z) => 30;
        // Over a hall's basement the game answers the basement's floor.
        public float GroundHeight(float x, float z) => Basement(x, z) ? 42 : 30;
        public bool IsWalkable(float x, float z) => true;
        public float GroundHeight(float x, float z, float nearY) => Surfaces(x, z).OrderBy(h => MathF.Abs(h - nearY)).First();
        public bool IsWalkable(float x, float z, float nearY) => Surfaces(x, z).Any(h => MathF.Abs(h - nearY) <= 12);
        public PathResult FindPath(Vector3 from, Vector3 to) => PathResult.NotFound;
    }

    [Theory]
    [InlineData(70)]
    [InlineData(8)]
    public void Nobody_is_put_on_the_halls_own_basement_floor(float metres)
    {
        var walk = new SlopeWalk(streetAtDoor: true);
        var spot = DoorApproach.Spot(walk, new Vector3(0, 30, 0), Out, metres, houseY: 100);
        if (spot is { } s) Assert.False(DoorApproach.Buried(walk, s.X, s.Y, walk.GroundHeight(s.X, s.Y), 100), $"spot {s} is on the basement floor");
        if (metres > 10) Assert.NotNull(spot);
        Assert.Null(DoorApproach.Spot(new SlopeWalk(streetAtDoor: false), new Vector3(0, 30, 0), Out, 8, houseY: 100));
    }

    [Fact]
    public void A_spot_the_game_would_answer_with_a_floor_below_is_not_open_ground()
    {
        // Black Scratch: the walk stands on the street (100), the game would make the squad 40 lower.
        var walk = new LowerWalk();
        var spot = DoorApproach.Spot(walk, new Vector3(0, 100, 0), Out, 30)!.Value;
        Assert.True(spot.Y > 200, $"spot {spot}");
    }

    sealed class LowerWalk : IWalkability
    {
        public float TerrainHeight(float x, float z) => 100;
        public float GroundHeight(float x, float z) => z <= 200 ? 60 : 100;
        public bool IsWalkable(float x, float z) => true;
        public float GroundHeight(float x, float z, float nearY) => 100;
        public bool IsWalkable(float x, float z, float nearY) => MathF.Abs(nearY - 100) <= 12;
        public PathResult FindPath(Vector3 from, Vector3 to) => PathResult.NotFound;
    }
}
