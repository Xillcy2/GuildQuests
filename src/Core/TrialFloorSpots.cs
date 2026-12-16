using System.Numerics;
using System.Text.Json;

namespace GuildQuests.Core;

/// <summary>
/// Where a guild hall's trial floor is (0.5), in house space (x, height, z from the house's placement, before its yaw): the trial floor's height, the
/// spot at the foot of the stairs (warden), the officiant's spot, spots across the floor (the arena), and where the three examiners stand at the start.
/// Written by GuildQuestsTools (TrialFloors.cs, measured on the engine's own walking mesh), shipped as trialfloors.json.
/// </summary>
public sealed record TrialFloor(int Site, float FloorY, Vector3 StairFoot, Vector3 Officiant, IReadOnlyList<Vector3> Arena, IReadOnlyList<Vector3> ExaminerSpots,
    ExaminerStyle Style)
{
    /// <summary>Margin under the floor height that still counts as on it (world units): 1.5 m.</summary>
    public const float Margin = 15;

    // Basement bounds stop below the entry level, even when the basement ceiling is low.
    internal float GateHeight => FloorY < 0 ? Math.Clamp(-FloorY - Margin, 0, 45) : float.MaxValue;

    /// <summary>The main door's outer point (house space, on the ground outside) and the way out through it (house space, unit X/Z); null in an older
    /// file. The trial staff and the examiners come into the world outside it and walk in (a squad loaded inside a house can be put on any storey).</summary>
    public Vector3? Door { get; init; }
    public Vector2? DoorAway { get; init; }

    /// <summary>How far from the house's centre (across, world units) the floor reaches: its farthest measured spot (officiant, arena, examiner spots)
    /// plus 1.5 m. Used where the game's sight map puts nobody in a building on an upper storey (0.17.2, real run 2026-11-09).</summary>
    public float Reach => Math.Max(Across(Officiant), Arena.Concat(ExaminerSpots).Select(Across).DefaultIfEmpty(0).Max()) + Margin;

    /// <summary>
    /// The lowest point of the floor (house space height, 0.7.7): from the generator (the lowest corner of the floor's walking mesh); for a file
    /// without it, the lowest of the floor's measured spots (<see cref="TrialFloorSpots.Parse"/> fills it, so it is never asked again).
    /// </summary>
    public float Low { get; init; }

    /// <summary>
    /// The hall's other trial floors, in the generator's order of preference (0.7.7): another storey the trial can be fought on. The mod fights on the
    /// first dry one (<see cref="TrialWater.Choose"/>) where the game stands the house lower than the generator did (another mod's ground, a house moved
    /// in the level editor). Each has this floor's site, style and door.
    /// </summary>
    public IReadOnlyList<TrialFloor> Others { get; init; } = [];

    /// <summary>The lowest of the floor's measured spots (house space height), with its average height: the fallback for <see cref="Low"/>.</summary>
    internal float LowestSpot()
    {
        float low = Math.Min(FloorY, Officiant.Y);
        foreach (var v in Arena) low = Math.Min(low, v.Y);
        foreach (var v in ExaminerSpots) low = Math.Min(low, v.Y);
        return low;
    }

    static float Across(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);
}

/// <summary>
/// Kenshi's water and the trial floors (0.7.7). The world has ONE water level, everywhere (Meitou.Data.World.WorldWater.Height, Verified in the
/// original: set once when the water is made), so a basement under it is flooded whatever the ground around the house: the Bounty Hunter HQ halls'
/// basement is 5.8 m below their ground floor, and the game stands a house on its building ground, at least the water level itself (TerrainHeightmap
/// .BuildingGroundAt). In the water the game slows a fighter's footwork, and in deep water (15 units, 1.5 m) nobody can be hit in melee or melee
/// anyone else (CombatSystem.SwimBarred): a trial fought there cannot be won (Bad Teeth, player report 2026-12-16).
/// </summary>
public static class TrialWater
{
    /// <summary>The world's water surface (world units): Meitou.Data.World.WorldWater.Height (a test keeps the two equal).</summary>
    public const float Level = 100;

    /// <summary>
    /// Dry: the floor's lowest point is at or above the water's surface. The game counts a stander as dry above <see cref="Level"/> - 2
    /// (Meitou.Simulation.Bodies.Speed.WaterSlack) and waist-deep from 6 units under it; the 2 units are this rule's margin.
    /// </summary>
    public static bool Dry(TrialFloor floor, float houseY) => houseY + floor.Low >= Level;

    /// <summary>
    /// The floor to fight on for a house that stands at <paramref name="houseY"/> (its live height): <paramref name="floor"/> when it is dry, else the
    /// first dry one of its <see cref="TrialFloor.Others"/>; null when every one is under water. Allocates nothing (asked every tick).
    /// </summary>
    public static TrialFloor? Choose(TrialFloor floor, float houseY)
    {
        if (Dry(floor, houseY)) return floor;
        foreach (var other in floor.Others)
            if (Dry(other, houseY)) return other;
        return null;
    }

    /// <summary>How far under the water <paramref name="floor"/>'s lowest point is for a house at <paramref name="houseY"/> (world units; 0 or less: dry).</summary>
    public static float Depth(TrialFloor floor, float houseY) => Level - (houseY + floor.Low);
}

public static class TrialFloorSpots
{
    public const string File = "trialfloors.json";

    public static Dictionary<int, TrialFloor> Parse(string json, out List<string> problems)
    {
        problems = [];
        var got = new Dictionary<int, TrialFloor>();
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.GetProperty("sites").EnumerateArray())
        {
            int site = e.TryGetProperty("site", out var sp) ? sp.GetInt32() : -1;
            try
            {
                var style = Enum.Parse<ExaminerStyle>(e.GetProperty("style").GetString() ?? throw new InvalidDataException("no style"));
                var floor = Floor(e, site, style) with
                {
                    Door = e.TryGetProperty("door", out var d) && d.ValueKind == JsonValueKind.Array ? V(d) : null,
                    DoorAway = e.TryGetProperty("doorAway", out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 2
                        ? Vector2.Normalize(new(a[0].GetSingle(), a[1].GetSingle())) : null,
                };
                if (site is < 0 or >= CharterRules.Guilds) throw new InvalidDataException("bad site number");
                // 0.7.7: the hall's other floors (another storey), each with this floor's site, style and door; a broken one is left out alone.
                var others = new List<TrialFloor>();
                if (e.TryGetProperty("others", out var list) && list.ValueKind == JsonValueKind.Array)
                {
                    int n = 0;
                    foreach (var o in list.EnumerateArray())
                    {
                        n++;
                        try { others.Add(Floor(o, site, style) with { Door = floor.Door, DoorAway = floor.DoorAway }); }
                        catch (Exception x) when (x is KeyNotFoundException or InvalidOperationException or InvalidDataException or FormatException or ArgumentException)
                        {
                            problems.Add($"{File}: site {site + 1}, other floor {n} skipped ({x.Message})");
                        }
                    }
                }
                got[site] = floor with { Others = others };
            }
            catch (Exception x) when (x is KeyNotFoundException or InvalidOperationException or InvalidDataException or FormatException or ArgumentException)
            {
                problems.Add($"{File}: site {site + 1} skipped ({x.Message})");
            }
        }
        return got;
    }

    /// <summary>One floor's height and spots; its lowest point from "low", else the lowest measured spot (an older file).</summary>
    static TrialFloor Floor(JsonElement e, int site, ExaminerStyle style)
    {
        var floor = new TrialFloor(site, e.GetProperty("floorY").GetSingle(), V(e.GetProperty("stairFoot")), V(e.GetProperty("officiant")),
            [.. e.GetProperty("arena").EnumerateArray().Select(V)], [.. e.GetProperty("examinerSpots").EnumerateArray().Select(V)], style);
        if (floor.ExaminerSpots.Count < 3 || floor.Arena.Count == 0) throw new InvalidDataException("too few spots");
        return floor with { Low = e.TryGetProperty("low", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetSingle() : floor.LowestSpot() };
    }

    static Vector3 V(JsonElement a) => new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());

    /// <summary>House space to world: turned by the house yaw (as the game turns its layout pieces), then moved to the house.</summary>
    public static Vector3 ToWorld(Vector3 local, Vector3 house, float yaw)
    {
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        return house + new Vector3(local.X * c + local.Z * s, local.Y, -local.X * s + local.Z * c);
    }

    /// <summary>
    /// The world X/Z <paramref name="metres"/> out of the floor's main door (world units = metres x 10), for a house at <paramref name="house"/> turned by
    /// <paramref name="yaw"/>; without door data, that far in front of the house (its forward, as 0.4's trial used).
    /// </summary>
    public static Vector2 OutsideDoor(TrialFloor f, Vector3 house, float yaw, float metres)
    {
        var (door, away) = Door(f, house, yaw);
        var p = new Vector2(door.X, door.Z) + away * metres * 10;
        return new Vector2(p.X, p.Y);
    }

    /// <summary>
    /// The floor's main door in the world: its outer point (on the ground outside, with that ground's height) and the way out through it (unit X/Z), for a
    /// house at <paramref name="house"/> turned by <paramref name="yaw"/>; without door data, the house itself and its forward.
    /// </summary>
    public static (Vector3 At, Vector2 Away) Door(TrialFloor f, Vector3 house, float yaw)
    {
        var door = f.Door is { } d ? ToWorld(d, house, yaw) : house;
        var away = f.DoorAway is { } a ? ToWorld(new Vector3(a.X, 0, a.Y), Vector3.Zero, yaw) : new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        return (door, Vector2.Normalize(new Vector2(away.X, away.Z)));
    }

    public static Vector3 ToHouse(Vector3 world, Vector3 house, float yaw)
    {
        var d = world - house;
        float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
        return new Vector3(d.X * c - d.Z * s, d.Y, d.X * s + d.Z * c);
    }
}
