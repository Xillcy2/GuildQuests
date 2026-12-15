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

    static float Across(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);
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
                var floor = new TrialFloor(site, e.GetProperty("floorY").GetSingle(), V(e.GetProperty("stairFoot")), V(e.GetProperty("officiant")),
                    [.. e.GetProperty("arena").EnumerateArray().Select(V)], [.. e.GetProperty("examinerSpots").EnumerateArray().Select(V)],
                    Enum.Parse<ExaminerStyle>(e.GetProperty("style").GetString() ?? throw new InvalidDataException("no style")))
                {
                    Door = e.TryGetProperty("door", out var d) && d.ValueKind == JsonValueKind.Array ? V(d) : null,
                    DoorAway = e.TryGetProperty("doorAway", out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 2
                        ? Vector2.Normalize(new(a[0].GetSingle(), a[1].GetSingle())) : null,
                };
                if (site is < 0 or >= CharterRules.Guilds || floor.ExaminerSpots.Count < 3 || floor.Arena.Count == 0)
                    throw new InvalidDataException("bad site number or too few spots");
                got[site] = floor;
            }
            catch (Exception x) when (x is KeyNotFoundException or InvalidOperationException or InvalidDataException or FormatException or ArgumentException)
            {
                problems.Add($"{File}: site {site + 1} skipped ({x.Message})");
            }
        }
        return got;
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
