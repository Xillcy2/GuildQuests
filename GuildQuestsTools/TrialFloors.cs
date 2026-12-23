using System.Numerics;
using System.Text.Json;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// Each guild hall's trial floor (0.5), measured on the interior walking mesh the engine builds from the generated data (as <see cref="HallWalk"/> builds
/// it): its height, the warden's spot at the foot of the stairs, the officiant's spot, arena spots and the examiners' start spots, all in house space
/// (<see cref="TrialFloorSpots.ToHouse"/>: from the house's placement, before its yaw). Written to out/trialfloors.json, read by the mod.
/// </summary>
/// <remarks>
/// The method is the 2026-11-09 floor probe's (GQFloorProbe): polygons whose vertex heights spread at most <see cref="FlatSpread"/> are floor, the rest
/// stairs and ramps; floor polygons are grouped by height (a gap over <see cref="LevelGap"/> starts a new level); the lowest level with some area is the
/// ground floor; the trial floor is the largest connected open region on any level above it. The mesh is in world space: every result is turned back to
/// house space with the placement's own position and yaw (<see cref="Meitou.Data.World.TownBuildings.YawOf"/>, as the game reads a building's yaw), so the
/// mod turns it to world with the same numbers it finds on the placed house (GuildSite.Position, House.Yaw).
/// </remarks>
sealed class TrialFloors
{
    public sealed record Measured(int Site, float FloorY, Vector3 StairFoot, Vector3 Officiant, List<Vector3> Arena, List<Vector3> Examiners, float OpenArea,
        ExaminerStyle Style, Vector3? Door = null, Vector2? DoorAway = null)
    {
        /// <summary>0.7.7: the floor's lowest point (house space height: the lowest corner of its walking mesh).</summary>
        public float Low { get; init; }
        /// <summary>0.7.7: the height the game stands the house at (building ground + instance Y), which puts the floor in or out of the water.</summary>
        public float StandY { get; init; }
        /// <summary>0.7.7: the hall's other usable floors (reachable, with room), in order of preference after this one: shipped as "others".</summary>
        public List<Measured> Others { get; init; } = [];
        public bool Dry => StandY + Low >= TrialWater.Level;
        /// <summary>The game's own water state of a stander on the floor's lowest point (Speed.WaterState: 0 dry, 1 shallows, 2 waist-deep, 3 deep).</summary>
        public int WaterState => Meitou.Simulation.Bodies.Speed.WaterState(StandY + Low, 1, swims: true);
    }

    /// <summary>The game's water state in words (<see cref="Measured.WaterState"/>).</summary>
    public static string WaterWords(int state) => state switch { 0 => "dry", 1 => "in the shallows", 2 => "waist-deep", _ => "deep: no melee" };

    /// <summary>Smallest open area a trial floor may have (m²): 3 against 3 needs about 8 x 8 m.</summary>
    public const float MinArea = 60;
    /// <summary>World units (10 = 1 m): a polygon is floor when its vertex heights spread at most this; a new level starts above a gap of <see cref="LevelGap"/>.</summary>
    const float FlatSpread = 4, LevelGap = 15;
    /// <summary>The ground floor is the lowest level with at least this much floor (m²): a step or a sill is not a floor.</summary>
    const float GroundArea = 5;
    /// <summary>Spacing of the spots (world units): examiners 2 m from each other and from the officiant, arena spots 3 m apart.</summary>
    const float ExaminerGap = 20, ArenaGap = 30, FootStep = 10, OnMesh = 8;
    const int ArenaSpots = 12;

    readonly GameData g;
    readonly ZoneGeometryGatherer gatherer;
    readonly NavBuildSettings settings = new();
    readonly Doors doors;

    public TrialFloors(GameData g)
    {
        this.g = g;
        gatherer = new ZoneGeometryGatherer(g.Install, g.Db, g.World, new CollisionCache(g.Install), new NavRuntimeBuildings());
        doors = new Doors(g);
    }

    /// <summary>The hall's interior mesh, the house's placement position (the mesh's frame) and its yaw (radians); null with a problem.</summary>
    internal (ZoneNavMesh Mesh, Vector3 House, float Yaw, Quaternion Rotation, string Shape)? MeshOf(int site, out string? problem)
    {
        problem = null;
        var placement = g.World.Buildings().FirstOrDefault(b => b.InstanceId == Sites.InstanceOf(site));
        if (placement is null) { problem = "the house is not placed"; return null; }
        return MeshOf(placement, out problem);
    }

    /// <summary>
    /// Where the game stands site <paramref name="site"/>'s house (0.7.7): its building ground plus its instance Y (the height above the ground), as the
    /// game does for an outdoor level building (WorldLevelData.PlaceOnGround; docs/formats/zones.md "Placement height"). Not the placement's WorldY:
    /// before PlaceOnGround that is the state's stored "world Y pos", which the game never reads and the generator writes as 0.
    /// </summary>
    internal float StandY(int site)
    {
        var placement = g.World.Buildings().First(b => b.InstanceId == Sites.InstanceOf(site));
        return g.Terrain.BuildingGroundAt(placement.Position.X, placement.Position.Z) + placement.Position.Y;
    }

    internal (ZoneNavMesh Mesh, Vector3 House, float Yaw, Quaternion Rotation, string Shape)? MeshOf(Meitou.Data.World.BuildingPlacement placement, out string? problem)
    {
        problem = null;
        var interior = gatherer.InteriorSites(placement.Zone).FirstOrDefault(s => s.Placement.Key == placement.Key);
        if (interior is null) { problem = "the house has no interior the engine builds"; return null; }
        var geometry = gatherer.GatherInterior(interior, NavMeshPipeline.InteriorTileStep * settings.CellSize, agentHeight: settings.AgentHeight);
        if (geometry is null) { problem = "the interior has no walking mesh"; return null; }
        var mesh = ZoneNavMeshBuilder.Build(geometry, NavMeshPipeline.InteriorSettings(settings, geometry), out _);
        return (mesh, interior.Position, Meitou.Data.World.TownBuildings.YawOf(placement.Rotation), placement.Rotation, interior.Record.StringId);
    }

    sealed record Poly(int P, Vector3 Centre, float Area);

    public Measured? Measure(int site, ExaminerStyle style, out string? problem)
    {
        if (MeshOf(site, out problem) is not { } m) return null;
        var (mesh, house, yaw, rotation, shape) = m;
        float standY = StandY(site);
        var flat = Split(mesh);
        var levels = Levels(flat);
        int groundIndex = levels.FindIndex(l => l.Sum(p => p.Area) >= GroundArea && l.Average(p => p.Centre.Y) >= house.Y - LevelGap);
        if (groundIndex < 0) { problem = "no ground floor"; return null; }
        var ground = levels[groundIndex].Select(p => p.P).ToHashSet();
        var basement = levels.Take(groundIndex).Reverse().FirstOrDefault(l => l.Sum(p => p.Area) >= MinArea);
        var upstairs = levels.Skip(groundIndex + 1).FirstOrDefault(l => l.Sum(p => p.Area) >= MinArea);
        var candidates = new[] { basement, upstairs }.OfType<List<Poly>>()
            .Select(level => LargestRegion(mesh, [level]))
            .OfType<List<Poly>>()
            .Select(area => (Region: area, Open: area.Sum(p => p.Area), Stairs: StairsDown(mesh, area, ground, house, rotation, shape),
                Low: area.Min(p => mesh.Polygons[p.P].Min(i => mesh.Vertices[i].Y)) - house.Y))
            .OrderByDescending(option => option.Open).ToList();
        string Water(float low) => $"{WaterWords(Meitou.Simulation.Bodies.Speed.WaterState(standY + low, 1, swims: true))} at {(standY + low) / 10:0.0} m";
        Console.WriteLine($"trial {site + 1:00} floor comparison (house stands at {standY / 10:0.0} m, water at {TrialWater.Level / 10:0.0} m): {string.Join(", ", candidates.Select(c =>
            $"{(c.Region.Average(p => p.Centre.Y) < house.Y ? "basement" : "upstairs")} {c.Open:0} m² {(c.Stairs.HasValue ? "reachable" : "disconnected")} {Water(c.Low)}"))}");
        // Usable: room for 3 against 3 and a way down to the ground floor. Of those a DRY one first (0.7.7: the world has one water level, and a
        // basement under it is flooded, where nobody can be hit in melee: Bad Teeth), then the largest; the rest ship as the hall's other floors.
        var usable = candidates.Where(option => option.Open >= MinArea && option.Stairs.HasValue)
            .OrderByDescending(option => standY + option.Low >= TrialWater.Level).ThenBy(option => option.Low).ToList();      // 0.8: the basement has the dojo
        if (usable.Count == 0) { problem = "no connected trial floor with enough room"; return null; }

        Vector3 H(Vector3 w) => TrialFloorSpots.ToHouse(w, house, yaw);
        // The main door (where the trial staff and the examiners walk in): the one with the smallest step, then the nearest the (first floor's) stairs.
        var firstFoot = usable[0].Stairs!.Value.Foot;
        var door = doors.At(shape, house, rotation)
            .OrderBy(d => d.Step).ThenBy(d => Flat(new Vector3(d.Centre.X, 0, d.Centre.Z) - new Vector3(firstFoot.X, 0, firstFoot.Z))).FirstOrDefault();
        // The door's ground is the real terrain, but here the house stands at the placement's own Y (the tools load the world without the game's
        // ground placement, PlaceOnGround): its height is kept over the house's real building ground, as the game stands the house.
        float groundUnder = g.Terrain.BuildingGroundAt(house.X, house.Z);
        Vector3? doorAt = door is null ? null : H(new Vector3(door.Outer.X, house.Y + door.Ground - groundUnder, door.Outer.Y));
        Vector2? away = null;
        if (door is not null)
        {
            var a = TrialFloorSpots.ToHouse(new Vector3(door.Away.X, 0, door.Away.Y), Vector3.Zero, yaw);
            away = Vector2.Normalize(new Vector2(a.X, a.Z));
        }

        var floors = new List<Measured>();
        foreach (var (region, open, stairsOrNull, low) in usable)
        {
            var stairs = stairsOrNull!.Value;
            var top = stairs.Top;
            // 0.8: the designed halls keep a fighting ground (the dojo's mats, the upper hall's crossing): every spot is on it when it has room.
            var ids = region.Select(p => p.P).ToHashSet();
            float level = region.Average(p => p.Centre.Y);
            var ring = new List<Vector3>();
            for (int gx = -50; gx <= 105; gx += 10)
                for (int gz = -135; gz <= 5; gz += 10)
                {
                    var at = TrialFloorSpots.ToWorld(new Vector3(gx, 0, gz), house, yaw) with { Y = level };
                    int poly = mesh.Nearest(at.X, at.Y, at.Z, 2, out _);
                    if (poly >= 0 && ids.Contains(poly)) ring.Add(at);
                }
            if (Spread(ring, ArenaGap, 6, []).Count >= 6)
            {
                var judge = ring.MaxBy(p => H(p).X - Math.Abs(H(p).Z + 65))!;
                var line = Spread(ring.OrderBy(p => Math.Abs(H(p).X - 65) + Math.Abs(H(p).Z + 65)), ExaminerGap, 3, [judge]);
                var spread = Spread(ring.OrderBy(p => Math.Abs(H(p).X + 5) + Math.Abs(H(p).Z + 65)), ArenaGap, ArenaSpots, []);
                float ringY = H(new Vector3(judge.X, level, judge.Z)).Y;
                floors.Add(new Measured(site, ringY, H(stairs.Foot), H(judge), [.. spread.Select(H)], [.. line.Select(H)], open, style, doorAt, away)
                    { Low = low, StandY = standY });
                continue;
            }
            var officiant = region.MaxBy(p => Flat(p.Centre - top))!.Centre;
            var examiners = Spread(region.OrderBy(p => Flat(p.Centre - (top + (officiant - top) * (2f / 3)))).Select(p => p.Centre), ExaminerGap, 3, [officiant]);
            if (examiners.Count < 3) continue;
            var arena = Spread(region.OrderByDescending(p => p.Area).ThenBy(p => p.P).Select(p => p.Centre), ArenaGap, ArenaSpots, []);
            float floorY = region.Average(p => p.Centre.Y) - house.Y;
            floors.Add(new Measured(site, floorY, H(stairs.Foot), H(officiant), [.. arena.Select(H)], [.. examiners.Select(H)], open, style, doorAt, away)
                { Low = low, StandY = standY });
        }
        if (floors.Count == 0) { problem = "the trial floor has no room for three examiners"; return null; }
        if (!floors[0].Dry)
        {
            problem = $"every trial floor is under the water where the game stands this house ({string.Join(", ", floors.Select(f =>
                $"{(f.FloorY < 0 ? "basement" : "upstairs")} {Water(f.Low)}"))})";
            return null;
        }
        return floors[0] with { Others = floors.Skip(1).ToList() };
    }

    static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    /// <summary>
    /// Task 9's search: every building with an interior placed within <paramref name="radius"/> of (x, z) in the loaded world, one line per building
    /// record (its first placement there): its levels above the ground floor and each one's largest open region (m²).
    /// </summary>
    public IEnumerable<string> Scan(double x, double z, double radius)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in g.World.Buildings().Where(b => Math.Abs(b.Position.X - x) <= radius && Math.Abs(b.Position.Z - z) <= radius)
                     .OrderBy(b => (b.Position.X - x) * (b.Position.X - x) + (b.Position.Z - z) * (b.Position.Z - z)))
        {
            if (!seen.Add(b.BuildingId)) continue;
            if (MeshOf(b, out _) is not { } m) continue;
            var levels = Levels(Split(m.Mesh));
            int ground = levels.FindIndex(l => l.Sum(p => p.Area) >= GroundArea);
            if (ground < 0) continue;
            var upper = levels.Skip(ground + 1).Select(l => (Y: (l.Average(p => p.Centre.Y) - m.House.Y) / 10, Open: LargestRegion(m.Mesh, [l])!.Sum(p => p.Area)))
                .Where(l => l.Open >= 5).ToList();
            yield return $"{b.BuildingId,-26} {g.Db.Find(b.BuildingId)?.Name,-34} at ({b.Position.X:0}, {b.Position.Z:0}) ground {levels[ground].Sum(p => p.Area):0} m2; "
                + (upper.Count == 0 ? "no upper floor" : string.Join(", ", upper.Select(u => $"{u.Y:0.0} m: {u.Open:0} m2")));
        }
    }

    /// <summary>The kept floor polygons (flat, with centre and area in m²); the sloped rest are stairs and ramps.</summary>
    static Dictionary<int, Poly> Split(ZoneNavMesh mesh)
    {
        var flat = new Dictionary<int, Poly>();
        for (int p = 0; p < mesh.PolygonCount; p++)
        {
            if (!mesh.Kept[p]) continue;
            var vs = mesh.Polygons[p].Select(i => mesh.Vertices[i]).ToArray();
            float ymin = vs.Min(v => v.Y), ymax = vs.Max(v => v.Y);
            if (ymax - ymin > FlatSpread) continue;
            float area = 0;
            for (int i = 0; i < vs.Length; i++) { var a = vs[i]; var b = vs[(i + 1) % vs.Length]; area += a.X * b.Z - b.X * a.Z; }
            flat[p] = new Poly(p, mesh.Centre(p), MathF.Abs(area) / 2 / 100f);
        }
        return flat;
    }

    /// <summary>Floor polygons grouped by height, lowest first: sorted by height, a new level after a gap over <see cref="LevelGap"/>.</summary>
    static List<List<Poly>> Levels(Dictionary<int, Poly> flat)
    {
        var levels = new List<List<Poly>>();
        foreach (var f in flat.Values.OrderBy(f => f.Centre.Y).ThenBy(f => f.P))
        {
            if (levels.Count == 0 || f.Centre.Y - levels[^1][^1].Centre.Y > LevelGap) levels.Add([]);
            levels[^1].Add(f);
        }
        return levels;
    }

    /// <summary>The largest connected region (by area) on any of <paramref name="levels"/>; null when there is none.</summary>
    static List<Poly>? LargestRegion(ZoneNavMesh mesh, IEnumerable<List<Poly>> levels)
    {
        List<Poly>? best = null;
        float bestArea = 0;
        foreach (var level in levels)
        {
            var byP = level.ToDictionary(p => p.P);
            var seen = new HashSet<int>();
            foreach (var start in level.OrderBy(p => p.P))
            {
                if (!seen.Add(start.P)) continue;
                var region = new List<Poly>();
                var queue = new Queue<int>([start.P]);
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue();
                    region.Add(byP[p]);
                    foreach (int nb in mesh.NeighboursOf(p).Order()) if (byP.ContainsKey(nb) && seen.Add(nb)) queue.Enqueue(nb);
                }
                float area = region.Sum(p => p.Area);
                if (area > bestArea) { best = region; bestArea = area; }
            }
        }
        return best;
    }

    /// <summary>
    /// The way down from the trial floor: a breadth-first walk from the region over every kept polygon that is not ground floor (stairs, landings, other
    /// floors) to one that touches the ground floor. <see cref="Top"/>: the centre of the region polygon the way leaves from; <see cref="Foot"/>: the
    /// ground polygon at its foot, moved <see cref="FootStep"/> away from the last step (so the warden does not stand on it). Of several, the foot nearest
    /// a door of the house.
    /// </summary>
    (Vector3 Top, Vector3 Foot)? StairsDown(ZoneNavMesh mesh, List<Poly> region, HashSet<int> ground, Vector3 house, Quaternion rotation, string shape)
    {
        var inRegion = region.Select(p => p.P).ToHashSet();
        var parent = new Dictionary<int, int>();
        var queue = new Queue<int>();
        foreach (var p in region.OrderBy(p => p.P)) { parent[p.P] = -1; queue.Enqueue(p.P); }
        var feet = new List<(int Ground, int Last)>();
        while (queue.Count > 0)
        {
            int p = queue.Dequeue();
            foreach (int nb in mesh.NeighboursOf(p).Order())
            {
                if (!mesh.Kept[nb] || parent.ContainsKey(nb)) continue;
                if (ground.Contains(nb)) { if (!inRegion.Contains(p)) feet.Add((nb, p)); continue; }
                parent[nb] = p;
                queue.Enqueue(nb);
            }
        }
        if (feet.Count == 0) return null;
        var doorAt = doors.At(shape, house, rotation).Select(d => new Vector2(d.Centre.X, d.Centre.Z)).ToList();
        float DoorDistance(int poly)
        {
            var c = mesh.Centre(poly);
            return doorAt.Count == 0 ? 0 : doorAt.Min(d => Vector2.Distance(d, new(c.X, c.Z)));
        }
        var (foot, last) = feet.OrderBy(f => DoorDistance(f.Ground)).ThenBy(f => f.Ground).First();
        // The region polygon the way down leaves from.
        int step = last;
        while (parent.TryGetValue(step, out int up) && up >= 0 && !inRegion.Contains(step)) step = up;
        var top = mesh.Centre(step);
        var footCentre = mesh.Centre(foot);
        var away = new Vector3(footCentre.X - mesh.Centre(last).X, 0, footCentre.Z - mesh.Centre(last).Z);
        var spot = footCentre;
        if (away.LengthSquared() > 1e-6f)
        {
            var moved = footCentre + Vector3.Normalize(away) * FootStep;
            int q = mesh.Nearest(moved.X, moved.Y, moved.Z, OnMesh, out _);
            if (q >= 0 && ground.Contains(q)) spot = moved with { Y = mesh.HeightAt(q, moved.X, moved.Z) is var y && float.IsFinite(y) ? y : moved.Y };
        }
        return (top, spot);
    }

    /// <summary>Up to <paramref name="count"/> of <paramref name="candidates"/> in order, each at least <paramref name="gap"/> from the others and from <paramref name="avoid"/>.</summary>
    static List<Vector3> Spread(IEnumerable<Vector3> candidates, float gap, int count, List<Vector3> avoid)
    {
        var chosen = new List<Vector3>();
        foreach (var c in candidates)
        {
            if (chosen.Count >= count) break;
            if (chosen.Concat(avoid).Any(x => Flat(x - c) < gap)) continue;
            chosen.Add(c);
        }
        return chosen;
    }

    /// <summary>
    /// How far the game's own placement of the hall's nodes (counter, posts) lands from where <see cref="TrialFloorSpots.ToWorld"/> puts their layout
    /// positions, at most (world units, XZ): 0 when this file's yaw convention is the engine's. Null when the hall has no node.
    /// </summary>
    internal float? ConventionError(int site)
    {
        var placement = g.World.Buildings().FirstOrDefault(b => b.InstanceId == Sites.InstanceOf(site));
        if (placement is null) return null;
        var interior = gatherer.InteriorSites(placement.Zone).FirstOrDefault(s => s.Placement.Key == placement.Key);
        if (interior is null) return null;
        float yaw = Meitou.Data.World.TownBuildings.YawOf(placement.Rotation);
        float? worst = null;
        foreach (var item in g.Layouts.Items(g.Layouts.Find(interior.Record, SiteTable.LayoutName, exterior: false)!, placement))
        {
            if (!item.Building.GetBool("is node")) continue;
            var (at, _) = Meitou.Data.World.BuildingLayouts.Place(interior.Position, placement.Rotation, item);
            var mine = TrialFloorSpots.ToWorld(item.Position, interior.Position, yaw);
            float e = Flat(at - mine);
            worst = Math.Max(worst ?? 0, e);
        }
        return worst;
    }

    public static void Write(string outDir, IEnumerable<Measured> floors)
    {
        static float[] A(Vector3 v) => [MathF.Round(v.X, 1), MathF.Round(v.Y, 1), MathF.Round(v.Z, 1)];
        // 0.7.7: each floor's lowest point ("low") and the hall's other floors ("others", same fields; site, style and door are the hall's).
        var doc = new
        {
            version = 1,
            sites = floors.OrderBy(f => f.Site).Select(f => new
            {
                site = f.Site, floorY = MathF.Round(f.FloorY, 1), stairFoot = A(f.StairFoot), officiant = A(f.Officiant),
                arena = f.Arena.Select(A).ToArray(), examinerSpots = f.Examiners.Select(A).ToArray(), openArea = MathF.Round(f.OpenArea, 1), style = f.Style.ToString(),
                door = f.Door is { } d ? A(d) : null, doorAway = f.DoorAway is { } w ? new[] { MathF.Round(w.X, 3), MathF.Round(w.Y, 3) } : null,
                low = MathF.Round(f.Low, 1),
                others = f.Others.Select(o => new
                {
                    floorY = MathF.Round(o.FloorY, 1), low = MathF.Round(o.Low, 1), stairFoot = A(o.StairFoot), officiant = A(o.Officiant),
                    arena = o.Arena.Select(A).ToArray(), examinerSpots = o.Examiners.Select(A).ToArray(), openArea = MathF.Round(o.OpenArea, 1),
                }).ToArray(),
            }),
        };
        File.WriteAllText(Path.Combine(outDir, TrialFloorSpots.File), JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Each site's examiner style from the generator's report (its hall theme), for the commands that measure without generating.</summary>
    public static Dictionary<int, ExaminerStyle> StylesFromReport(string outDir)
    {
        var rows = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "sites.generated.json"))).RootElement.EnumerateArray();
        return rows.Where(e => e.TryGetProperty("hall", out _) && e.TryGetProperty("theme", out _))
            .ToDictionary(e => e.GetProperty("hall").GetInt32() - 1, e => Ladder.StyleOf(Enum.Parse<HallTheme>(e.GetProperty("theme").GetString()!)));
    }
}
