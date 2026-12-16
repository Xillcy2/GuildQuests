using System.Numerics;
using GuildQuests.Core;
using Meitou.Simulation.Bodies;

namespace GuildQuests.Tests;

/// <summary>
/// 0.7.7: a trial floor under the world's one water level (Bad Teeth's basement, player report 2026-12-16: nobody could be hit, the fight could not be
/// won). The rule (<see cref="TrialWater"/>), its agreement with the game's own water states, the file's new fields and the shipped data.
/// </summary>
public class WaterTests
{
    // Bad Teeth as measured on Meitou 0.32.0 (GuildQuestsTools trial-floors): the game stands the house at 138 (13.8 m); the basement's lowest point is
    // 58.2 under the house, the upper floor's 67.2 over it.
    const float BadTeethHouse = 138.0f;

    static TrialFloor Floor(float y, float? low = null) =>
        new TrialFloor(9, y, new Vector3(0, 5, 0), new Vector3(10, y, 10), [new(0, y, 0), new(20, y, 0)], [new(-5, y, 5), new(0, y, 5), new(5, y, 5)],
            ExaminerStyle.HolyNation) { Low = low ?? y };

    [Fact]
    public void The_water_level_is_the_games()
    {
        Assert.Equal(Meitou.Data.World.WorldWater.Height, TrialWater.Level);
    }

    [Fact]
    public void Bad_teeths_basement_is_deep_water_for_the_game_and_the_trial_goes_upstairs()
    {
        var basement = Floor(-58.2f) with { Others = [Floor(67.3f, 67.2f)] };
        // The game itself: a stander on that basement is in deep water (state 3), where melee is barred (CombatSystem.SwimBarred).
        Assert.Equal(3, Speed.WaterState(BadTeethHouse + basement.Low, 1, swims: true));
        Assert.False(TrialWater.Dry(basement, BadTeethHouse));
        var chosen = TrialWater.Choose(basement, BadTeethHouse);
        Assert.NotNull(chosen);
        Assert.Equal(67.3f, chosen!.FloorY);
        Assert.Equal(0, Speed.WaterState(BadTeethHouse + chosen.Low, 1, swims: true));
    }

    [Fact]
    public void A_dry_first_floor_is_kept_and_a_house_with_every_floor_under_water_has_none()
    {
        var basement = Floor(-58.2f) with { Others = [Floor(67.3f, 67.2f)] };
        Assert.Same(basement, TrialWater.Choose(basement, 200));
        Assert.Null(TrialWater.Choose(basement, 0));
        // No other floor (a file from before 0.7.7): wet means none.
        Assert.Null(TrialWater.Choose(Floor(-58.2f), BadTeethHouse));
    }

    [Fact]
    public void A_floor_the_rule_calls_dry_is_dry_for_the_game_too()
    {
        // Every height in 0.1-unit steps around the water: the rule never calls a floor dry that the game would put in any water state.
        for (float stand = 60; stand <= 140; stand += 0.1f)
        {
            var f = Floor(0, 0);
            if (TrialWater.Dry(f, stand)) Assert.Equal(0, Speed.WaterState(stand, 1, swims: true));
        }
    }

    [Fact]
    public void The_file_reads_the_lowest_point_and_the_other_floors()
    {
        const string json = """
        { "version": 1, "sites": [
          { "site": 9, "floorY": 67.3, "low": 67.2, "stairFoot": [1, 5, 2], "officiant": [0, 67, 40], "arena": [[ -20, 67, 0 ], [20, 67, 0]],
            "examinerSpots": [[-15, 67, 30], [0, 67, 30], [15, 67, 30]], "style": "HolyNation", "door": [-137.5, 0, -65.5], "doorAway": [0, 1],
            "others": [
              { "floorY": -58.2, "low": -58.3, "stairFoot": [3, 5, 4], "officiant": [0, -58, 40], "arena": [[0, -58, 0]],
                "examinerSpots": [[-15, -58, 30], [0, -58, 30], [15, -58, 30]], "openArea": 1825 },
              { "floorY": 1, "stairFoot": [3, 5, 4], "officiant": [0, 1, 40], "arena": [], "examinerSpots": [] }
            ] }
        ] }
        """;
        var spots = TrialFloorSpots.Parse(json, out var problems);
        var f = spots[9];
        Assert.Equal(67.2f, f.Low);
        var other = Assert.Single(f.Others);
        Assert.Equal(-58.3f, other.Low);
        Assert.Equal(9, other.Site);
        Assert.Equal(ExaminerStyle.HolyNation, other.Style);
        Assert.Equal(f.Door, other.Door);
        Assert.Equal(f.DoorAway, other.DoorAway);
        // The broken second other floor (no spots) is left out alone, with a problem; the hall keeps its floor.
        Assert.Single(problems);
    }

    [Fact]
    public void An_older_file_takes_the_lowest_spot_as_the_lowest_point()
    {
        const string json = """
        { "version": 1, "sites": [
          { "site": 0, "floorY": -58.2, "stairFoot": [10, 5, -30], "officiant": [0, -58.1, 40], "arena": [[ -20, -58.4, 0 ], [20, -58.2, 0]],
            "examinerSpots": [[-15, -58.2, 30], [0, -58.2, 30], [15, -58.3, 30]], "style": "Shek" }
        ] }
        """;
        var f = TrialFloorSpots.Parse(json, out var problems)[0];
        Assert.Empty(problems);
        Assert.Equal(-58.4f, f.Low);
        Assert.Empty(f.Others);
    }

    /// <summary>Where the game stands each hall (world units), measured on Meitou 0.32.0 with the base game and Bounty Hunter Hq (GuildQuestsTools
    /// trial-floors, 2026-12-16): building ground plus instance Y.</summary>
    static readonly float[] HouseY =
        [1002, 1478, 167, 532, 339, 936, 1785, 744, 513, 138, 1812, 164, 247, 973, 953, 864, 944, 1184, 832, 356];

    [Fact]
    public void Every_shipped_trial_floor_is_dry_where_the_game_stands_its_hall()
    {
        var floors = TrialFloorSpots.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", TrialFloorSpots.File)), out var problems);
        Assert.Empty(problems);
        Assert.Equal(CharterRules.Guilds, floors.Count);
        // The shipped first floor is the one fought on (no fallback needed at the measured heights), and it is dry for the game.
        var wet = Enumerable.Range(0, CharterRules.Guilds)
            .Where(site => !ReferenceEquals(floors[site], TrialWater.Choose(floors[site], HouseY[site]))
                || Speed.WaterState(HouseY[site] + floors[site].Low, 1, swims: true) != 0)
            .Select(site => site + 1).ToList();
        Assert.Empty(wet);
        // Every hall ships its other floor, for a house the game stands lower than measured.
        Assert.All(floors.Values, f => Assert.NotEmpty(f.Others));
        // Bad Teeth (hall 10): upstairs, its flooded basement kept only as the other floor.
        Assert.True(floors[9].FloorY > 0);
        Assert.False(TrialWater.Dry(floors[9].Others[0], HouseY[9]));
    }
}
