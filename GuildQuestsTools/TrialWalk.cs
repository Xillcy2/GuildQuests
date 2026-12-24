using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// Dev aid for the 0.5 examiners (real run d3, 2026-11-09: they appeared outside Mongrel's guild and never took a step). Replays, offline, what the game
/// does with a squad the mod puts outside a guild door: the spot (<see cref="TrialFloorSpots.OutsideDoor"/>, then the game's own
/// <see cref="WalkableSpots.Nearest"/>), the height a loading squad's people are made at (the game's <c>GroundHeight(x, z)</c>: the HIGHEST walkable
/// surface there), and the path the game asks for each walk the mod orders (open ground, the door, the stair foot, the trial floor). Everything runs
/// through the game's own <see cref="NavmeshWalkability"/> over the zones built with Meitou's pipeline, as <see cref="Paths"/> builds them.
/// </summary>
sealed partial class TrialWalk
{
    readonly GameData g;
    readonly ZoneGeometryGatherer gatherer;
    readonly NavBuildSettings settings = new();
    readonly Dictionary<ZoneCoordinate, ZoneNavMesh> built = [];

    TrialWalk(GameData g)
    {
        this.g = g;
        gatherer = new ZoneGeometryGatherer(g.Install, g.Db, g.World, new CollisionCache(g.Install), new NavRuntimeBuildings());
    }

    /// <summary>The game's walkability over the zones round the points (each zone and its neighbours), built as the game builds them.</summary>
    NavmeshWalkability Walkability(params Vector2[] around)
    {
        var want = new HashSet<ZoneCoordinate>();
        foreach (var p in around)
        {
            var c = WorldLayout.ZoneOf(p.X, p.Y);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (new ZoneCoordinate(c.X + dx, c.Y + dz) is { IsInsideGrid: true } n) want.Add(n);
        }
        foreach (var c in want)
            if (!built.ContainsKey(c)) built[c] = NavMeshPipeline.BuildZone(gatherer, gatherer.Gather(c), settings, out _, out _);
        var full = want.ToDictionary(c => c, c => built[c]);
        var world = NavWorld.Empty;
        foreach (var (c, keep) in ZoneKeptClosure.Resolve(full, settings)) world = world.With(full[c].WithKept(keep).WithoutPruned());
        var nav = new NavmeshWalkability((x, z) => g.Terrain.HeightAt(x, z));
        nav.SetWorld(world);
        return nav;
    }

    static string P(Vector3 v) => $"<{v.X:0}, {v.Y:0.0}, {v.Z:0}>";

    /// <summary>MovementSystem.FloorSlack (both layouts): how far above or below an order's height the floor its walk goes onto may be.</summary>
    const float FloorSlack = 20;

    /// <summary>A walkability over the same meshes with nothing remembered: the game keeps a goal found unreachable for 10 s and answers the next walker
    /// to it from that (NavmeshWalkability.FindPath), which would make each answer here depend on the queries before it.</summary>
    NavmeshWalkability FreshOf(NavmeshWalkability nav) { var f = new NavmeshWalkability((x, z) => g.Terrain.HeightAt(x, z)); f.SetWorld(nav.World); return f; }
    static TrialWalk? current;
    static NavmeshWalkability Fresh(NavmeshWalkability nav) => current is { } t ? t.FreshOf(nav) : nav;

    /// <summary>The walker asked for (--radius=r: a thinner one than a human's 4, to tell a gap too narrow from no way at all).</summary>
    static NavAgent Agent = NavAgent.Human;

    /// <summary>
    /// "trial-walk &lt;site&gt; [--house=x,y,z,yaw] [--from=x,y,z;x,y,z...] [--metres=70]": site 1-based; the house's position and yaw as the game logged
    /// them (default: the placement in the generated data); extra start points (the positions a real run logged).
    /// </summary>
    public static int Run(string outDir, string[] args)
    {
        int site = args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : 0).FirstOrDefault(v => v > 0) - 1;
        if (args.FirstOrDefault(a => a.StartsWith("--radius=", StringComparison.Ordinal)) is { } r) Agent = NavAgent.Human with { Radius = float.Parse(r[9..]) };
        if (site < 0) return All(outDir, args);
        var g = GameData.Load(Path.Combine(outDir, Ids.File));
        // The tools load the world as it is in the files; the game stands every outdoor building on the ground (WorldLevelData.PlaceOnGround) before
        // it builds its walking mesh. Without this a generated house sits at its instance height (0), deep under the terrain.
        if (!args.Contains("--no-ground")) g.World.PlaceOnGround(g.Terrain.BuildingGroundAt);
        var tw = current = new TrialWalk(g);
        var floors = TrialFloorSpots.Parse(File.ReadAllText(Path.Combine(outDir, TrialFloorSpots.File)), out var problems);
        foreach (var p in problems) Console.WriteLine(p);
        var floor = floors[site];
        var placement = g.World.Buildings().First(b => b.InstanceId == Sites.InstanceOf(site));
        // The game's house position: X/Z of the placement, the height it stands at (WorldY, set by PlaceOnGround: building ground + instance Y).
        Vector3 house = placement.Position with { Y = placement.WorldY ?? g.Terrain.BuildingGroundAt(placement.Position.X, placement.Position.Z) + placement.Position.Y };
        float yaw = TownBuildings.YawOf(placement.Rotation);
        if (args.FirstOrDefault(a => a.StartsWith("--house=", StringComparison.Ordinal)) is { } h)
        {
            var v = h[8..].Split(',').Select(float.Parse).ToArray();
            (house, yaw) = (new Vector3(v[0], v[1], v[2]), v[3]);
        }
        float metres = args.FirstOrDefault(a => a.StartsWith("--metres=", StringComparison.Ordinal)) is { } m ? float.Parse(m[9..]) : 70;
        Console.WriteLine($"site {site + 1}: placement {P(placement.Position)} yaw {TownBuildings.YawOf(placement.Rotation):0.00}; using house {P(house)} yaw {yaw:0.00}; "
            + $"terrain under the house {g.Terrain.HeightAt(house.X, house.Z):0.0}");

        Vector3 W(Vector3 local) => TrialFloorSpots.ToWorld(local, house, yaw);
        var doorOut = floor.Door is { } d ? W(d) : house;
        var spot = TrialFloorSpots.OutsideDoor(floor, house, yaw, metres);
        if (args.Contains("--joins"))
        {
            // The pipeline's own listing of the house zone's interiors and their door joins (NavMeshPipeline.BuildZone log).
            var zone = WorldLayout.ZoneOf(house.X, house.Z);
            NavMeshPipeline.BuildZone(tw.gatherer, tw.gatherer.Gather(zone), tw.settings, out _, out var interiors, log: line =>
            {
                if (args.Contains("--all-joins") || line.Contains("GuildQuests", StringComparison.Ordinal) || line.StartsWith(' ')) Console.WriteLine($"join log: {line}");
            });
            foreach (var i in interiors.Where(i => i.Key.Contains("GuildQuests", StringComparison.Ordinal)))
                Console.WriteLine($"interior {i.Key}: {i.Mesh.PolygonCount} polygons, doors {string.Join(", ", i.Mesh.DoorIds ?? [])}");
        }
#if MEITOU_MODERN
        if (args.Contains("--compare"))
        {
            // The same house as the passing "paths" check puts it in (the base game's record as a run-time building, no state, no layouts), and ours
            // with its state but without its layouts: which difference breaks the door join.
            var zone = WorldLayout.ZoneOf(house.X, house.Z);
            var v = GameData.Load();
            v.World.PlaceOnGround(v.Terrain.BuildingGroundAt);
            var runtime = new NavRuntimeBuildings();
            string vanillaHouse = SiteTable.Houses[SiteTable.Sites[site].House].Vanilla;
            runtime.Add(new BuildingPlacement(zone, "GuildQuestsPathTest", vanillaHouse, house, placement.Rotation, null, house.Y));
            var vg = new ZoneGeometryGatherer(v.Install, v.Db, v.World, new CollisionCache(v.Install), runtime);
            NavMeshPipeline.BuildZone(vg, vg.Gather(zone), tw.settings, out _, out _, log: line =>
            {
                if (line.Contains("GuildQuestsPathTest", StringComparison.Ordinal)) Console.WriteLine($"vanilla overlay: {line}");
            });
            tw.gatherer.InteriorLayoutOverrides[placement.Key] = "";
            NavMeshPipeline.BuildZone(tw.gatherer, tw.gatherer.Gather(zone), tw.settings, out _, out _, log: line =>
            {
                if (line.Contains("GuildQuests-INGAME", StringComparison.Ordinal)) Console.WriteLine($"ours, no interior layout: {line}");
            });
            tw.gatherer.InteriorLayoutOverrides.Remove(placement.Key);
            // Without the outside decoration (sign and banners, free-standing level placements beside the door), then without the house's state.
            var list = tw.gatherer.BuildingsByZone[zone];
            var saved = list.ToList();
            list.RemoveAll(b => b.InstanceId.EndsWith(Sites.InstanceSuffix, StringComparison.Ordinal) && Sites.NumberOf(b.InstanceId) < 0);
            Console.WriteLine($"removed {saved.Count - list.Count} decoration placements");
            NavMeshPipeline.BuildZone(tw.gatherer, tw.gatherer.Gather(zone), tw.settings, out _, out _, log: line =>
            {
                if (line.Contains("GuildQuests-INGAME", StringComparison.Ordinal) && line.Contains("door", StringComparison.Ordinal)) Console.WriteLine($"ours, no decoration: {line}");
            });
            list.Clear(); list.AddRange(saved);
            // One decoration at a time.
            foreach (var deco in saved.Where(b => b.InstanceId.EndsWith(Sites.InstanceSuffix, StringComparison.Ordinal) && Sites.NumberOf(b.InstanceId) < 0
                         && Vector2.Distance(new(b.Position.X, b.Position.Z), new(house.X, house.Z)) < 400).ToList())
            {
                list.Remove(deco);
                bool joined = false;
                NavMeshPipeline.BuildZone(tw.gatherer, tw.gatherer.Gather(zone), tw.settings, out _, out _, log: line =>
                {
                    if (line.Contains("door join 13", StringComparison.Ordinal) && line.Contains("GuildQuests-INGAME", StringComparison.Ordinal)) joined = true;
                });
                Console.WriteLine($"ours without {deco.InstanceId} ({v.Db.Find(deco.BuildingId)?.Name ?? deco.BuildingId} at {deco.Position.X - house.X:0}, {deco.Position.Y:0}, {deco.Position.Z - house.Z:0} rel): door {(joined ? "JOINS" : "joins nothing")}");
                list.Clear(); list.AddRange(saved);
            }
            int at0 = list.FindIndex(b => b.Key == placement.Key);
            list[at0] = list[at0] with { StateId = null };
            NavMeshPipeline.BuildZone(tw.gatherer, tw.gatherer.Gather(zone), tw.settings, out _, out _, log: line =>
            {
                if (line.Contains("GuildQuests-INGAME", StringComparison.Ordinal) && line.Contains("door", StringComparison.Ordinal)) Console.WriteLine($"ours, no state: {line}");
            });
            list.Clear(); list.AddRange(saved);
        }
        if (args.Contains("--no-decoration"))
            foreach (var list in tw.gatherer.BuildingsByZone.Values)
                list.RemoveAll(b => b.InstanceId.EndsWith(Sites.InstanceSuffix, StringComparison.Ordinal) && Sites.NumberOf(b.InstanceId) < 0);
#endif
        var nav = tw.Walkability(new(house.X, house.Z), spot);

        Console.WriteLine($"door (outer point) {P(doorOut)}; {metres:0} m out: ({spot.X:0}, {spot.Y:0})");
        bool found = WalkableSpots.Nearest(nav, spot, out var at, 1200);
        Console.WriteLine($"WalkableSpots.Nearest: {(found ? "found" : "NONE")} ({at.X:0}, {at.Y:0}), {Vector2.Distance(at, spot) / 10:0.0} m from the asked spot");

        var starts = new List<(string Name, Vector3 At)>();
        // A loading squad's member is made at GroundHeight(x, z): the highest walkable surface (PopulationSystem.SpawnSquad, NearY null for a roamer).
        starts.Add(("platoon point (game height)", new Vector3(at.X, nav.GroundHeight(at.X, at.Y), at.Y)));
        starts.Add(("platoon point (terrain)", new Vector3(at.X, nav.TerrainHeight(at.X, at.Y), at.Y)));
        // The street at the door: the walk in, once the spawn spot is out of the question.
        starts.Add(("door outer point (street)", new Vector3(doorOut.X, nav.GroundHeight(doorOut.X, doorOut.Z, doorOut.Y), doorOut.Z)));
        if (args.FirstOrDefault(a => a.StartsWith("--from=", StringComparison.Ordinal)) is { } from)
            foreach (var (s, k) in from[7..].Split(';').Select((s, k) => (s, k)))
            {
                var v = s.Split(',').Select(float.Parse).ToArray();
                starts.Add(($"logged start {k + 1}", new Vector3(v[0], v[1], v[2])));
            }

        var targets = new List<(string Name, Vector3 At)>
        {
            ("door outer point", doorOut),
            ("stair foot (inside)", W(floor.StairFoot)),
        };
        for (int k = 0; k < floor.ExaminerSpots.Count; k++) targets.Add(($"examiner spot {k + 1} (trial floor)", W(floor.ExaminerSpots[k])));

        if (args.Contains("--gap"))
        {
            // Where a human's way up is too narrow: walk the thin walker's path from the first start to examiner spot 1 and find the first of its points a
            // human can no longer reach (the gap is on the leg before it).
            var from0 = starts[^1].At;
            var goal = W(floor.ExaminerSpots[0]);
            var thin = nav.FindPath(from0, goal, NavAgent.Human with { Radius = 0.5f });
            Console.WriteLine($"thin path: {string.Join(" ", thin.Points.Select(P))}");
            for (int k = 1; k < thin.Points.Count; k++)
            {
                var pt = thin.Points[k];
                var human = nav.FindPath(from0, pt, NavAgent.Human);
                bool reach = human.Found && !human.IsProvisional && Vector3.Distance(human.Points[^1], pt) < 15;
                Console.WriteLine($"  point {k} {P(pt)} (house space {P(TrialFloorSpots.ToHouse(pt, house, yaw))}): human {(reach ? "reaches" : "does NOT reach")}");
                if (!reach) break;
            }
            foreach (var b in g.World.Buildings().Where(b => b.Key.StartsWith(placement.Key + "/", StringComparison.Ordinal))) Console.WriteLine($"  layout {b.Key}");
        }
        foreach (var (name, s) in starts)
        {
            bool onMesh = nav.World.TryFindPolygon(s, NavQuery.StartSnap, out _, out var snapped);
            Console.WriteLine();
            Console.WriteLine($"FROM {name} {P(s)}: terrain {nav.TerrainHeight(s.X, s.Z):0.0}, highest surface {nav.GroundHeight(s.X, s.Z):0.0}, "
                + $"walkable here {nav.IsWalkable(s.X, s.Z, s.Y)}, start polygon {(onMesh ? $"at {P(snapped)} ({Vector3.Distance(s, snapped) / 10:0.0} m away)" : "NONE within 6 m")}");
            // An open-ground walk 20 m toward the house first: does ordering work at all from here.
            var toward = Vector2.Normalize(new Vector2(house.X - s.X, house.Z - s.Z));
            var near = new Vector2(s.X, s.Z) + toward * 200;
            Walk(nav, s, "20 m toward the house", new Vector3(near.X, s.Y, near.Y));
            foreach (var (tn, t) in targets) Walk(nav, s, tn, t);
        }
        return 0;
    }

    /// <summary>
    /// "trial-walk" with no site (the release check, 2026-11-10): every guild with a trial floor, on the generated data stood on the ground as the game
    /// stands it. For each of the mod's walk-ins (the examiners 70 m out, the trial staff 25 m, an escort's caravan 18 m) the spot the mod now picks
    /// (<see cref="DoorApproach"/>) must be open ground, and the game's pathfinder must give a whole path (not the reachable part of one) from where the
    /// game makes them there to every place they are sent: each examiner spot, the stair foot and the officiant's spot, the door. Exit 1 on any failure.
    /// </summary>
    static int All(string outDir, string[] args)
    {
        var g = GameData.Load(Path.Combine(outDir, Ids.File));
        g.World.PlaceOnGround(g.Terrain.BuildingGroundAt);
        var tw = current = new TrialWalk(g);
        var floors = TrialFloorSpots.Parse(File.ReadAllText(Path.Combine(outDir, TrialFloorSpots.File)), out var problems);
        foreach (var p in problems) Console.WriteLine($"FAIL {p}");
        int bad = problems.Count;
        var pointsFile = args.FirstOrDefault(a => a.StartsWith("--points=", StringComparison.Ordinal))?[9..];
        var points = pointsFile is null ? null : new List<string>();
        int only = args.FirstOrDefault(a => a.StartsWith("--site=", StringComparison.Ordinal)) is { } os ? int.Parse(os[7..]) - 1 : -1;
        foreach (var (site, floor) in floors.OrderBy(kv => kv.Key))
        {
            if (only >= 0 && site != only) continue;
            var placement = g.World.Buildings().FirstOrDefault(b => b.InstanceId == Sites.InstanceOf(site));
            if (placement is null) { Console.WriteLine($"FAIL site {site + 1,2}: the house is not placed"); bad++; continue; }
            var house = placement.Position with { Y = placement.WorldY ?? g.Terrain.BuildingGroundAt(placement.Position.X, placement.Position.Z) };
            float yaw = TownBuildings.YawOf(placement.Rotation);
            Vector3 W(Vector3 local) => TrialFloorSpots.ToWorld(local, house, yaw);
            var (door, away) = TrialFloorSpots.Door(floor, house, yaw);
            var far = new Vector2(door.X, door.Z) + away * 700;
            var nav = tw.Walkability(new(house.X, house.Z), far);
            string town = SiteTable.Sites[site].Town;
            // Where the old rule put the examiners (70 m out, nearest walkable X/Z, made on the highest surface there): for the record.
            var old = TrialFloorSpots.OutsideDoor(floor, house, yaw, 70);
            WalkableSpots.Nearest(nav, old, out var oldAt, 1200);
            float oldOver = nav.GroundHeight(oldAt.X, oldAt.Y) - nav.TerrainHeight(oldAt.X, oldAt.Y);
            var doorGround = new Vector3(door.X, nav.GroundHeight(door.X, door.Z, door.Y), door.Z);
            var roles = new (string Name, float Metres, (string Name, Vector3 At)[] To)[]
            {
                ("examiners", 70, [.. floor.ExaminerSpots.Select((e, k) => ($"examiner spot {k + 1}", W(e))), ("stair foot", W(floor.StairFoot))]),
                ("trial staff", 25, [("stair foot (warden)", W(floor.StairFoot)), ("officiant's spot", W(floor.Officiant))]),
                ("caravan", 18, [("the door", doorGround)]),
            };
            // --points=<file>: one line per guild for in-game checks (the game's agent channel takes X/Z): site, town, house, door street, stair foot,
            // examiner spot 1, the examiners' spot.
            if (points is not null)
            {
                var ex = W(floor.ExaminerSpots[0]);
                var foot = W(floor.StairFoot);
                var sp = DoorApproach.Spot(nav, door, away, 70, house.Y) ?? new Vector2(door.X, door.Z);
                points.Add($"{site + 1} {town.Replace(' ', '_')} {house.X:0} {house.Z:0} {door.X:0} {door.Z:0} {foot.X:0} {foot.Z:0} {ex.X:0} {ex.Z:0} {sp.X:0} {sp.Y:0}");
            }
            if (args.Contains("--door-steps"))
            {
                // Dev aid (0.7.8): what the door's ground looks like to DoorApproach: the step test at the recorded door height and out of the door.
                foreach (float mm in new[] { 70f, 25f, 18f })
                {
                    var fresh = Fresh(nav);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var sp = DoorApproach.SpotAround(fresh, door, away, mm, house.Y);
                    Console.WriteLine($"SpotAround {mm} m: {(sp is { } v ? $"({v.X:0}, {v.Y:0})" : "none")} in {clock.Elapsed.TotalMilliseconds:0.0} ms (first call)");
                }
                bool st = nav.TryStand(door.X, door.Z, door.Y, out float sy);
                Console.WriteLine($"door {P(door)}: TryStand {st} at {sy:0.0}; terrain {nav.TerrainHeight(door.X, door.Z):0.0}; highest {nav.GroundHeight(door.X, door.Z):0.0}");
                for (float d = 0; d <= 200; d += 10)
                {
                    var q = new Vector2(door.X, door.Z) + away * d;
                    Console.WriteLine($"  {d / 10,4:0} m out: terrain {nav.TerrainHeight(q.X, q.Y):0.0}, highest {nav.GroundHeight(q.X, q.Y):0.0}, near door height {nav.GroundHeight(q.X, q.Y, door.Y):0.0}, walkable there {nav.IsWalkable(q.X, q.Y, door.Y)}");
                }
            }
            var fails = new List<string>();
            var notes = new List<string>();
            foreach (var (role, metres, to) in roles)
            {
                if (DoorApproach.Spot(nav, door, away, metres, house.Y) is not { } spot) { fails.Add($"{role}: no open ground out of the door"); continue; }
                var start = DoorApproach.Ground(nav, spot);
                notes.Add($"{role} {Vector2.Distance(spot, new(door.X, door.Z)) / 10:0} m out{(DoorApproach.SpotStraight(nav, door, away, metres, house.Y) is null ? " (around)" : "")}");
                foreach (var (name, target) in to)
                    if (Whole(nav, start, target) is { } why) fails.Add($"{role} to {name}: {why}");
            }
            string line = $"site {site + 1,2} {town,-16}: {string.Join(", ", notes)}; old examiner spot {(oldOver > DoorApproach.Stacked ? $"{oldOver / 10:0.0} m UP (on a wall top or roof)" : "on the ground")}";
            if (fails.Count == 0) Console.WriteLine($"ok   {line}");
            else { bad++; Console.WriteLine($"FAIL {line}"); foreach (var f in fails) Console.WriteLine($"       {f}"); }
        }
        if (pointsFile is not null && points is not null) File.WriteAllLines(pointsFile, points);
        Console.WriteLine($"{bad} problem(s); {tw.built.Count} zones built");
        return bad == 0 ? 0 : 1;
    }

    /// <summary>Null when the game gives a whole path from <paramref name="from"/> to <paramref name="target"/> as a walk is asked (see <see cref="Walk"/>); else why not.</summary>
    static string? Whole(NavmeshWalkability nav, Vector3 from, Vector3 target)
    {
        var floor = nav.FloorNear(target.X, target.Z, target.Y, FloorSlack) ?? target;
        var to = new Vector3(floor.X, nav.GroundHeight(floor.X, floor.Z, floor.Y), floor.Z);
        var path = Fresh(nav).FindPath(from, to, NavAgent.Human);
        if (!path.Found) return "no path at all";
        if (path.IsProvisional)
        {
            var exactEnd = path.Points[Math.Min(path.Exact, path.Points.Count) - 1];
            return $"only part of the way (ends {Vector3.Distance(exactEnd, to) / 10:0.0} m short, at {P(exactEnd)})";
        }
        float miss = Vector3.Distance(path.Points[^1], to);
        return miss > 15 ? $"ends {miss / 10:0.0} m from the goal" : null;
    }

    /// <summary>A walk as the game asks it: the goal moved onto its floor (MovementSystem.GoToFloor), its height by GroundHeight near it, then FindPath.</summary>
    static void Walk(NavmeshWalkability nav, Vector3 from, string name, Vector3 target)
    {
        var floor = nav.FloorNear(target.X, target.Z, target.Y, FloorSlack) ?? target;
        var to = new Vector3(floor.X, nav.GroundHeight(floor.X, floor.Z, floor.Y), floor.Z);
        var path = Fresh(nav).FindPath(from, to, Agent);
        if (!path.Found) { Console.WriteLine($"  to {name} {P(to)}: NO PATH (the walker stands where it is)"); return; }
        var end = path.Points[^1];
        float length = 0;
        for (int i = 1; i < path.Points.Count; i++) length += Vector3.Distance(path.Points[i - 1], path.Points[i]);
        var exactEnd = path.Points[Math.Min(path.Exact, path.Points.Count) - 1];
        Console.WriteLine($"  to {name} {P(to)}: path of {path.Points.Count} points, {length / 10:0.0} m, "
            + (path.IsProvisional ? $"PROVISIONAL after {path.Exact} points (exact part ends {P(exactEnd)}, {Vector3.Distance(exactEnd, to) / 10:0.0} m short)"
                : $"ends {P(end)} ({Vector3.Distance(end, to) / 10:0.0} m from the goal)"));
    }
}
