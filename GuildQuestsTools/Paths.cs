using System.Diagnostics;
using System.Numerics;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using GuildQuests;

namespace GuildQuestsTools;

/// <summary>
/// Whether people can walk from the town into a guild house standing at a spot, on the game's own navmesh (found on the real engine, 2026-11-05:
/// The Hub's house, moved 20 m to clear another mod's building, stood on a slope with its door above the ground, and nobody could walk in; the house's
/// own steps bridge some slopes, so only a real navmesh can tell). The house is put at the spot through <see cref="NavRuntimeBuildings"/> (the seam the
/// game uses for buildings the player places), the zones it reaches and their neighbours are built with Meitou's pipeline as the game bakes them, and a
/// path is asked from the town's centre to the house's floor. Zones the house does not reach are built once and kept.
/// </summary>
sealed class Paths
{
    readonly GameData g;
    readonly NavRuntimeBuildings runtime = new();
    readonly ZoneGeometryGatherer gatherer;
    readonly NavBuildSettings settings = new();
    readonly Dictionary<ZoneCoordinate, ZoneNavMesh> plain = [];
    readonly Dictionary<ZoneCoordinate, IReadOnlyList<InteriorMesh>> interiorsByZone = [];
    readonly Doors doors;
    const string TestId = "GuildQuestsPathTest";
    public long Builds, BuildMs;

    public Paths(GameData g)
    {
        this.g = g;
        gatherer = new ZoneGeometryGatherer(g.Install, g.Db, g.World, new CollisionCache(g.Install), runtime);
        doors = new Doors(g);
    }

    ZoneNavMesh Build(ZoneCoordinate z)
    {
        var sw = Stopwatch.StartNew();
        var mesh = NavMeshPipeline.BuildZone(gatherer, gatherer.Gather(z), settings, out _, out var interiors);
        interiorsByZone[z] = interiors;
        Builds++; BuildMs += sw.ElapsedMilliseconds;
        return mesh;
    }

    /// <summary>The result: a path found from <paramref name="from"/> to the house's floor, or why not.</summary>
    public sealed record Result(bool Ok, string Why, float Length = 0);

    /// <summary>Tests the house <paramref name="house"/> (a BUILDING record) at (x, z) turned <paramref name="yaw"/> degrees, from the town point <paramref name="from"/> (X/Z).</summary>
    public Result Test(string house, double x, double z, double yaw, Vector2 from, bool placed = false)
    {
        float ground = g.Terrain.HeightAt(x, z);
        var origin = new Vector3((float)x, ground, (float)z);
        var zone = WorldLayout.ZoneOf(x, z);
        if (!placed) runtime.Add(new BuildingPlacement(zone, TestId, house, origin, Fcs.Yaw(yaw), null, ground));
        try
        {
            var reached = NavRuntimeBuildings.ZonesReached(origin).ToHashSet();
            var full = new Dictionary<ZoneCoordinate, ZoneNavMesh>();
            var want = new HashSet<ZoneCoordinate>();
            foreach (var c in new[] { zone, WorldLayout.ZoneOf(from.X, from.Y) })
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (new ZoneCoordinate(c.X + dx, c.Y + dz) is { IsInsideGrid: true } n) want.Add(n);
            foreach (var c in want)
                full[c] = reached.Contains(c) ? Build(c) : plain.TryGetValue(c, out var kept) ? kept : plain[c] = BuildWithoutUs(c);
            var resolved = ZoneKeptClosure.Resolve(full, settings);
            var world = NavWorld.Empty;
            foreach (var (c, keep) in resolved) world = world.With(full[c].WithKept(keep).WithoutPruned());
            var start = new Vector3(from.X, Math.Max(g.Terrain.HeightAt(from.X, from.Y), WorldWater.Height), from.Y);
            if (!world.TryFindPolygon(start, NavQuery.StartSnap, out _, out _)) return new Result(false, "the town's centre is off the navmesh");
            var floor = origin + new Vector3(0, 5, 0);
            var path = new NavQuery(world).FindPath(start, floor);
            if (!path.Found) return new Result(false, "no path from the town into the house");
            // A path to the floor's X/Z can snap to outdoor ground under the shell. Require the engine's own interior-join traversal to
            // reach this building's interior before treating that path as a valid walk-in.
            string interiorKey = placed
                ? g.World.Buildings().Where(b => b.BuildingId == house && Math.Abs(b.Position.X - x) < 1 && Math.Abs(b.Position.Z - z) < 1)
                    .Select(b => b.Key).FirstOrDefault() ?? ""
                : new BuildingPlacement(zone, TestId, house, origin, Fcs.Yaw(yaw), null, ground).Key;
            if (interiorKey.Length == 0 || !interiorsByZone.TryGetValue(zone, out var interiors))
                return new Result(false, $"the house interior mesh was not built (key '{interiorKey}', meshes {interiorsByZone.GetValueOrDefault(zone)?.Count ?? 0})");
            var reachedInteriors = InteriorJoinSweep.Reached(zone, full[zone], interiors, settings, resolved[zone]);
            if (!reachedInteriors.Contains(interiorKey))
                return new Result(false, $"the house interior is not joined to the town's walkable navmesh (key '{interiorKey}'; built keys: {string.Join(", ", interiors.Select(i => i.Key))}; joined: {string.Join(", ", reachedInteriors)})");
            var end = path.Points[^1];
            if (Vector2.Distance(new(end.X, end.Z), new(floor.X, floor.Z)) > 15 || Math.Abs(end.Y - floor.Y) > 15)
                return new Result(false, $"the path ends {Vector2.Distance(new(end.X, end.Z), new(floor.X, floor.Z)) / 10:0.0} m from the house's floor");
            // A real way in goes through a door at the door's height (a path to the ground under the house, or round its walls, does not count).
            var ways = doors.At(house, x, z, yaw);
            bool through = ways.Exists(d => PassesNear(path.Points, d.Centre, 20, 25));
            if (!through) return new Result(false, $"the path does not go through a door ({ways.Count} doors; it ends at {(end.Y - origin.Y) / 10:+0.0;-0.0} m)");
            float length = 0;
            for (int i = 1; i < path.Points.Count; i++) length += Vector3.Distance(path.Points[i - 1], path.Points[i]);
            return new Result(true, "walkable", length);
        }
        finally { runtime.Remove(TestId); }
    }

    /// <summary>Whether the polyline passes within <paramref name="flat"/> (X/Z) of <paramref name="at"/> at a height within <paramref name="high"/> of it.</summary>
    static bool PassesNear(IReadOnlyList<Vector3> points, Vector3 at, float flat, float high)
    {
        var q = new Vector2(at.X, at.Z);
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 a = points[i - 1], b = points[i];
            var ab = new Vector2(b.X - a.X, b.Z - a.Z);
            float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(q - new Vector2(a.X, a.Z), ab) / ab.LengthSquared(), 0, 1);
            var p = Vector3.Lerp(a, b, t);
            if (Vector2.Distance(new(p.X, p.Z), q) <= flat && Math.Abs(p.Y - (at.Y - 10)) <= high) return true;
        }
        return false;
    }

    /// <summary>A zone the house does not reach: built with the test house taken out (it is in the overlay only during a test).</summary>
    ZoneNavMesh BuildWithoutUs(ZoneCoordinate c)
    {
        var held = runtime.Remove(TestId);
        try { return Build(c); }
        finally { if (held is not null) runtime.Add(held); }
    }

    /// <summary>The "paths" command: every house at its generated spot (out/sites.generated.json), tested from its meant town's centre.</summary>
    public static int Run(string outDir, Action<bool, string>? pass = null, int only = 0, bool ours = false, bool noDecoration = false)
    {
        // ours: the generated data itself (our records, our placements, our layouts) instead of the vanilla house put in for the test.
        var g = ours ? GameData.Load(Path.Combine(outDir, Ids.File)) : GameData.Load();
        // Our generated house is placed at instance height 0 and stood on the ground by the game (WorldLevelData.PlaceOnGround, 2026-11-10): without
        // this its interior was built 160+ m under the terrain and "not joined" for every site.
        if (ours) g.World.PlaceOnGround(g.Terrain.BuildingGroundAt);
        var paths = new Paths(g);
        // Diagnosis (2026-11-10): the same check with our outside decoration (sign, banners) taken out of the world.
#if MEITOU_MODERN
        if (noDecoration)
            foreach (var list in paths.gatherer.BuildingsByZone.Values)
                list.RemoveAll(b => b.InstanceId.EndsWith(GuildQuests.Game.Sites.InstanceSuffix, StringComparison.Ordinal) && GuildQuests.Game.Sites.NumberOf(b.InstanceId) < 0);
#endif
        var members = new Membership(g);
        var sites = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "sites.generated.json"))).RootElement;
        int bad = 0;
        var sw = Stopwatch.StartNew();
        foreach (var s in sites.EnumerateArray().Where(e => e.TryGetProperty("x", out _)))
        {
            int n = s.GetProperty("site").GetInt32();
            if (only > 0 && n != only) continue;
            var site = SiteTable.Sites[n - 1];
            var house = SiteTable.Houses[site.House];
            if (TownCentre(g, members, site, g.Db.Find(house.Vanilla)!) is not { } centre)
            {
                if (pass is null) Console.WriteLine($"?    site {n,2} {site.Town}: town not found"); else pass(false, $"site {n} ({site.Town}): town centre not found for the walk-in test");
                bad++; continue;
            }
            var r = paths.Test(ours ? GuildQuests.Ids.SiteHouses[site.Number] : house.Vanilla, s.GetProperty("x").GetDouble(), s.GetProperty("z").GetDouble(), s.GetProperty("yaw").GetDouble(), centre, ours);
            if (!r.Ok) bad++;
            string line = $"site {n,2} {site.Town,-16} {house.VanillaName,-26}: {r.Why}{(r.Ok ? $", path {r.Length / 10:0} m" : "")}";
            if (pass is null) Console.WriteLine($"{(r.Ok ? "ok  " : "BAD ")} {line}"); else pass(r.Ok, $"walk-in from the town: {line}");
        }
        Console.WriteLine($"{bad} of 20 houses can't be walked into; {paths.Builds} zone builds, {paths.BuildMs / 1000.0:0} s building, {sw.Elapsed.TotalSeconds:0} s in all");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>Where the path test starts: the centre of the site's meant town, else of the town the game puts its spot in (an overhaul may rename the
    /// meant town: Universal Wasteland Expansion's Tiny Settlement).</summary>
    public static Vector2? TownCentre(GameData g, Membership members, SiteTable.Site site, Meitou.Data.GameRecord house) =>
        members.Named(site.Town, site.X, site.Z)?.At
        ?? (members.Of(site.X, site.Z, house)?.Name is { } other ? members.Named(other, site.X, site.Z)?.At : null);
}
