using System.Numerics;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using Meitou.Simulation.Locks;

namespace GuildQuestsTools;

/// <summary>
/// Whether a guild house's doors open onto ground a character can walk onto (found on the real engine, 2026-11-05: The Hub's house, moved 20 m to
/// clear another mod's building, stood on a slope with its only door 3 m above the ground outside, so nobody could walk in or out). Per door: its
/// collision box as the game finds it (<see cref="NavDoorGeometry.Spot"/>, the box's bottom = the sill), turned and placed like the house, and the
/// terrain at the door's outer point (<see cref="DoorPoints.Outer"/>, 4.8 m out: where the game's own door logic stands people). A door is usable
/// when that ground is within <see cref="MaxStep"/> of the sill.
/// </summary>
sealed class Doors(GameData g)
{
    /// <summary>The largest sill-to-ground difference a usable door may have (world units; 10 = 1 m). From the game's own placements: see the
    /// "doors" command's calibration lines.</summary>
    public const float MaxStep = 15;
    const int MaxDoors = 12;

    readonly NavDoorGeometry geometry = new(g.Install, g.Db);

    /// <param name="Away">The horizontal unit way out through the door (DoorPoints.Away); <paramref name="HalfWidth"/> its half width (2026-11-07, the outside decoration).</param>
    public sealed record Door(int Index, Vector3 Centre, Vector2 Outer, float Sill, float Ground, Vector2 Away = default, float HalfWidth = 0)
    {
        public float Step => Math.Abs(Ground - Sill);
    }

    /// <summary>Every door of <paramref name="house"/> (a BUILDING record id) placed at (x, z) turned by <paramref name="yaw"/> degrees, standing on the
    /// terrain at its origin.</summary>
    public List<Door> At(string house, double x, double z, double yaw) =>
        At(house, new Vector3((float)x, g.Terrain.HeightAt(x, z), (float)z), Fcs.Yaw(yaw));

    public List<Door> At(string house, Vector3 origin, Quaternion turn)
    {
        var list = new List<Door>();
        for (int i = 0; i < MaxDoors; i++)
        {
            if (geometry.Spot(house, i) is not { } local) continue;
            var centre = origin + Vector3.Transform(local.Centre, turn);
            var spot = local with { Centre = centre, Normal = Vector3.Transform(local.Normal, turn) };
            var outer = DoorPoints.Outer(spot, origin);
            list.Add(new Door(i, centre, outer, centre.Y - local.HalfHeight, g.Terrain.HeightAt(outer.X, outer.Y), DoorPoints.Away(spot, origin), local.HalfWidth));
        }
        return list;
    }

    /// <summary>Null when at least one door is usable; else why not ("door 0: 3.1 m above the ground").</summary>
    public string? Problem(string house, double x, double z, double yaw)
    {
        var doors = At(house, x, z, yaw);
        if (doors.Count == 0) return "the house has no doors the game can find";
        if (doors.Exists(d => d.Step <= MaxStep)) return null;
        return string.Join(", ", doors.Select(d => $"door {d.Index}: {(d.Ground < d.Sill ? $"{d.Step / 10:0.0} m above" : $"{d.Step / 10:0.0} m below")} the ground"));
    }

    /// <summary>The "doors" command: our 20 houses as placed, then the same house types where the load order itself places them (calibration).</summary>
    public static int Run(string outDir)
    {
        var g = GameData.Load();
        var doors = new Doors(g);
        Console.WriteLine($"usable = the ground 4.8 m outside a door within {MaxStep / 10:0.0} m of its sill");
        var sites = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "sites.generated.json"))).RootElement;
        int bad = 0;
        foreach (var s in sites.EnumerateArray().Where(e => e.TryGetProperty("x", out _)))
        {
            int n = s.GetProperty("site").GetInt32();
            var house = SiteTable.Houses[SiteTable.Sites[n - 1].House];
            var list = doors.At(house.Vanilla, s.GetProperty("x").GetDouble(), s.GetProperty("z").GetDouble(), s.GetProperty("yaw").GetDouble());
            bool ok = list.Exists(d => d.Step <= MaxStep);
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "ok  " : "BAD ")} site {n,2} {s.GetProperty("town").GetString(),-16} {house.VanillaName,-26} moved {s.GetProperty("moved_m").GetDouble(),3:0} m: "
                + string.Join(", ", list.Select(d => $"door {d.Index} step {(d.Ground - d.Sill) / 10:+0.0;-0.0} m")));
        }
        Console.WriteLine($"{bad} of 20 houses have no usable door");
        var types = SiteTable.Houses.Select(h => h.Vanilla).ToHashSet();
        var steps = new List<(float Best, string What)>();
        int raised = 0;
        foreach (var b in g.World.Buildings())
        {
            if (BuildingPlacements.Resolve(b, g.Db, g.World, g.Terrain.HeightAt) is not { Destroyed: false } r || !types.Contains(r.Record.StringId)) continue;
            // Only houses standing on the bare terrain, as ours do (many town houses stand on another mod's platform or street).
            if (Math.Abs(r.Position.Y - g.Terrain.HeightAt(r.Position.X, r.Position.Z)) > 3) { raised++; continue; }
            var list = doors.At(r.Record.StringId, r.Position, b.Rotation);
            if (list.Count == 0) continue;
            steps.Add((list.Min(d => d.Step), $"{r.Record.Name} {b.InstanceId} at {r.Position.X:0},{r.Position.Z:0}"));
        }
        steps.Sort((a, b) => a.Best.CompareTo(b.Best));
        if (steps.Count > 0)
        {
            float P(double q) => steps[Math.Min(steps.Count - 1, (int)(q * steps.Count))].Best / 10;
            Console.WriteLine($"calibration: {steps.Count} placements of these house types on bare terrain ({raised} raised ones left out); best door's step: median {P(0.5):0.00} m, "
                + $"90% {P(0.9):0.00} m, 95% {P(0.95):0.00} m, max {steps[^1].Best / 10:0.00} m; within {MaxStep / 10:0.0} m: {steps.Count(x => x.Best <= MaxStep)}");
            foreach (var x in steps.TakeLast(5)) Console.WriteLine($"     worst: {x.Best / 10:0.00} m {x.What}");
        }
        return bad == 0 ? 0 : 1;
    }
}
