using System.Numerics;
using System.Text.Json;
using Meitou.Data;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif

namespace GuildQuestsTools;

/// <summary>
/// <c>gates [--base]</c> (0.4.2): where every guild house stands against the town gates near it, in the author's load order (or the base game): the
/// gates within 150 m, the house's centre in each gate's frame (metres along the wall, metres out through the passage) and whether the house is in
/// its lane (<see cref="GateLanes"/>). For the site table's spot and the last generate's spot (out/sites.generated.json). Writes
/// out/plans/site-NN-&lt;world&gt;.json (every outline within 150 m, the gates' lanes, the house at both spots) for tools/draw_plans.py.
/// </summary>
static class GateReport
{
    const double Near = 2000;

    public static int Run(string outDir, bool baseGame, string? spotsFrom = null, bool study = false)
    {
        var g = baseGame ? GameData.LoadBaseGame() : GameData.Load();
        string world = baseGame ? "base" : "author";
        var walls = new TownWalls(g);
        var lanes = new GateLanes(g, walls);
        var clear = new Clearance(g);
        var members = new Membership(g);
        var generated = spotsFrom is null ? Generated(outDir) : PublishedSpots.Read(spotsFrom).ToDictionary(kv => kv.Key, kv => (kv.Value.X, kv.Value.Z));
        if (study) Study(lanes, clear, generated);
        string spotLabel = spotsFrom is null ? "generated" : "published";
        Directory.CreateDirectory(Path.Combine(outDir, "plans"));
        int inLane = 0;
        foreach (var s in SiteTable.Sites)
        {
            string house = SiteTable.Houses[s.House].Vanilla;
            var spots = new List<(string Label, double X, double Z)> { ("table", s.X, s.Z) };
            if (generated.TryGetValue(s.Number, out var at)) spots.Add((spotLabel, at.X, at.Z));
            var plan = new Dictionary<string, object>
            {
                ["site"] = s.Number + 1, ["town"] = s.Town, ["world"] = world, ["house"] = SiteTable.Houses[s.House].VanillaName, ["yaw"] = s.Yaw,
            };
            var houses = new List<object>();
            foreach (var (label, x, z) in spots)
            {
                if (clear.HullAt(house, x, z, s.Yaw) is not { } hull) { Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} {label}: no footprint"); continue; }
                var grown = Clearance.Grow(hull, Clearance.Gap);
                var blocking = lanes.Blocking(grown, x, z);
                if (label == spotLabel || !generated.ContainsKey(s.Number)) inLane += blocking.Count > 0 ? 1 : 0;
                var centre = new Vector2((float)x, (float)z);
                var near = lanes.Around(x, z).Where(gt => Vector2.Distance(gt.Centre, centre) <= Near).OrderBy(gt => Vector2.Distance(gt.Centre, centre)).ToList();
                var overlaps = clear.Blockers(house, x, z, s.Yaw).Where(b => !b.StartsWith("in front of ", StringComparison.Ordinal)).ToList();
                var town = Paths.TownCentre(g, members, s, g.Db.Find(house)!);
                var crossed = town is { } tc ? walls.Between(tc, centre) : null;
                Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} {label,-9} ({x:0}, {z:0}): "
                    + (blocking.Count > 0 ? $"IN THE LANE of {string.Join(", ", blocking.Select(b => b.Name).Distinct())}" : "clear of gate lanes")
                    + (near.Count == 0 ? "; no gate within 200 m" : "")
                    + (overlaps.Count > 0 ? $"; OVERLAPS {string.Join(", ", overlaps.Take(3))}" : "")
                    + (crossed is null ? "; town centre not found" : crossed.Count == 0 ? "; no wall between it and the town centre"
                        : $"; WALLS BETWEEN it and the town centre ({town!.Value.X:0}, {town!.Value.Y:0}): {crossed.Count} ({string.Join(", ", crossed.Take(2))})"));
                foreach (var gt in near)
                {
                    var (side, outward) = gt.Local(centre);
                    // the gap between the house's outline and the gate's: how far apart they really are
                    float gap = Gap(hull, gt.Hull);
                    float laneGap = gt.Lanes().Select(l => Gap(hull, l)).DefaultIfEmpty(float.MaxValue).Min();
                    Console.WriteLine($"      {gt.Name} {gt.InstanceId}{(gt.Ruined ? " (ruin)" : "")}{(gt.Doors ? "" : " (no door: both ways)")}: "
                        + $"centre {Vector2.Distance(gt.Centre, centre) / 10:0} m away, {outward / 10:0} m {(gt.Through[0].Out == 0 ? "along its way through (side unknown)" : "out of town")}, {Math.Abs(side) / 10:0} m to the side, outlines {gap / 10:0} m apart, {laneGap / 10:0} m from its approach"
                        + (blocking.Contains(gt) ? "  <- in its lane" : ""));
                }
                houses.Add(new { spot = label, x, z, hull = Points(hull), blocking = blocking.Select(b => b.InstanceId).ToList() });
            }
            plan["houses"] = houses;
            var c0 = new Vector2((float)s.X, (float)s.Z);
            plan["buildings"] = Outlines(g, s.X, s.Z);
            plan["gates"] = lanes.Around(s.X, s.Z).Where(gt => Vector2.Distance(gt.Centre, c0) <= Near * 2)
                .Select(gt => new { id = gt.InstanceId, name = gt.Name, ruined = gt.Ruined, box = Points(gt.Hull),
                    through = gt.Through.Select(w => new { x = w.Way.X, z = w.Way.Y, @out = w.Out }).ToList(),
                    lanes = gt.Lanes().Select(Points).ToList() }).ToList();
            File.WriteAllText(Path.Combine(outDir, "plans", $"site-{s.Number + 1:00}-{world}.json"), JsonSerializer.Serialize(plan));
        }
        Console.WriteLine($"{inLane} of {SiteTable.Sites.Length} houses in a gate's lane ({world}, the generated spot where there is one)");
        return 0;
    }

    /// <summary>
    /// <c>--study</c>: how many of the spots stand in front of a gate under other approach sizes (reach out, spread, landing), to choose them from the
    /// whole world rather than one town. Restores the defaults after.
    /// </summary>
    static void Study(GateLanes lanes, Clearance clear, Dictionary<int, (double X, double Z)> spots)
    {
        var keep = (GateLanes.ReachOut, GateLanes.SpreadDegrees, GateLanes.ReachIn);
        Console.WriteLine("study: reach out m / spread deg / landing m -> sites in front of a gate");
        foreach (float reach in new[] { 600f, 900f, 1200f, 1500f })
            foreach (float spread in new[] { 0f, 15f, 25f, 35f })
                foreach (float landing in new[] { 250f, 600f })
                {
                    (GateLanes.ReachOut, GateLanes.SpreadDegrees, GateLanes.ReachIn) = (reach, spread, landing);
                    var hit = new List<string>();
                    foreach (var s in SiteTable.Sites)
                    {
                        if (!spots.TryGetValue(s.Number, out var at)) continue;
                        if (clear.HullAt(SiteTable.Houses[s.House].Vanilla, at.X, at.Z, s.Yaw) is not { } hull) continue;
                        if (lanes.Blocking(Clearance.Grow(hull, Clearance.Gap), at.X, at.Z).Count > 0) hit.Add($"{s.Number + 1} {s.Town}");
                    }
                    Console.WriteLine($"study {reach / 10,4:0} {spread,3:0} {landing / 10,3:0}: {hit.Count,2} {string.Join(", ", hit)}");
                }
        (GateLanes.ReachOut, GateLanes.SpreadDegrees, GateLanes.ReachIn) = keep;
    }

    /// <summary>The spots the last generate chose, by site number (0-based).</summary>
    static Dictionary<int, (double X, double Z)> Generated(string outDir)
    {
        string f = Path.Combine(outDir, "sites.generated.json");
        if (!File.Exists(f)) return [];
        return JsonDocument.Parse(File.ReadAllText(f)).RootElement.EnumerateArray()
            .Where(e => e.TryGetProperty("site", out _) && e.TryGetProperty("x", out _))
            .ToDictionary(e => e.GetProperty("site").GetInt32() - 1, e => (e.GetProperty("x").GetDouble(), e.GetProperty("z").GetDouble()));
    }

    /// <summary>Every placed building's outline within 300 m of a spot (kind: gate, wall, ours or other), for the drawings.</summary>
    static List<object> Outlines(GameData g, double x, double z)
    {
        var list = new List<object>();
        var functions = new Dictionary<string, GameRecord?>(StringComparer.Ordinal);
        var c = WorldLayout.ZoneOf(x, z);
        var centre = new Vector2((float)x, (float)z);
        foreach (var b in g.World.Buildings().Where(b => Math.Abs(b.Zone.X - c.X) <= 1 && Math.Abs(b.Zone.Y - c.Y) <= 1))
        {
            if (BuildingPlacements.Resolve(b, g.Db, g.World, g.Terrain.HeightAt) is not { } r) continue;
            if (Vector2.Distance(new Vector2(r.Position.X, r.Position.Z), centre) > Near * 2) continue;
            if (r.Record.GetBool("is node") || r.Record.GetBool("is foliage")) continue;
            if (g.Footprints.Wait(r.Record.StringId) is not { } f) continue;
            var hull = f.Place(r.Position, b.Rotation);
            if (hull.Length < 3) continue;
            string kind = b.InstanceId.EndsWith(GuildQuests.Game.Sites.InstanceSuffix, StringComparison.Ordinal) ? "ours"
                : TownBuildings.IsGate(g.Db, r.Record, functions) ? "gate" : r.Record.GetBool("links together") ? "wall" : "other";
            list.Add(new { name = r.Record.Name, kind, ruined = r.Destroyed, hull = Points(hull) });
        }
        return list;
    }

    static List<float[]> Points(Vector2[] hull) => [.. hull.Select(p => new[] { p.X, p.Y })];

    /// <summary>The distance between two convex outlines (0 when they touch or overlap): the least over each one's corners to the other's edges.</summary>
    static float Gap(Vector2[] a, Vector2[] b)
    {
        if (Clearance.Overlap(a, b)) return 0;
        float best = float.MaxValue;
        foreach (var (p, q) in new[] { (a, b), (b, a) })
            foreach (var v in p)
                for (int i = 0; i < q.Length; i++)
                    best = Math.Min(best, ToSegment(v, q[i], q[(i + 1) % q.Length]));
        return best;
    }

    static float ToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }
}
