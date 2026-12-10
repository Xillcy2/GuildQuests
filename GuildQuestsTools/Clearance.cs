using System.Numerics;
using Meitou.Data;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif

namespace GuildQuestsTools;

/// <summary>
/// Whether a guild house fits where it is meant to stand (design §3 "Rules"), in every world the one shipped spot must work in: the author's load order
/// (<paramref name="g"/>) and, given <paramref name="baseGame"/>, the base game every player has (0.4.2: Bark's house, clear in the author's order, stood
/// in Bark's own walls for a player without its town mod, which replaces them). Per world: its footprint (the vanilla house's collision, as the navmesh
/// gatherer places it) against every placed building in its zone and the 8 around, kept 1 m apart; and not in front of a town gate (<see cref="GateLanes"/>,
/// 0.4.2). A blocked site moves to the nearest clear spot within 150 m in the meant town (rings of 10 m, spots 10 m apart along each), or is dropped.
/// </summary>
sealed class Clearance
{
    internal const float Gap = 10;
    const float MaxMove = 1500, Ring = 100, WideMove = 3000;

    /// <summary>One world: its buildings by zone and its gates.</summary>
    sealed class World(GameData g, string tag)
    {
        public readonly GameData G = g;
        public readonly string Tag = tag;
        public readonly GateLanes Gates = new(g);
        readonly Dictionary<ZoneCoordinate, List<(string Id, string Name, Vector2[] Hull)>> others = [];

        public List<(string Id, string Name, Vector2[] Hull)> Around(ZoneCoordinate z)
        {
            var all = new List<(string, string, Vector2[])>();
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var k = new ZoneCoordinate(z.X + dx, z.Y + dy);
                    if (!others.TryGetValue(k, out var list))
                    {
                        list = [];
                        foreach (var b in G.World.Buildings().Where(b => b.Zone == k && !b.InstanceId.EndsWith(GuildQuests.Game.Sites.InstanceSuffix, StringComparison.Ordinal)))
                        {
                            // 2026-11-12 (Cactus review R4): a ruin counts. Meitou draws a destroyed building with its ruin meshes, keeps the
                            // intact collision of parts without a destroyed one and houses squads in it (The Hub's Adventure shop lives in the
                            // ruined Storm House 32-Newwworld-INGAME, docs/game/pathfinding.md "Destroyed interiors"); skipping ruins put The
                            // Hub's house over two of them.
                            if (BuildingPlacements.Resolve(b, G.Db, G.World, G.Terrain.HeightAt) is not { } r) continue;
                            // Skip only what paths ignore: `path mode` 0 is IGNORE (Meitou PathMode: 0 IGNORE, 1 projected, 2 OBSTACLE, 3 WALKABLE;
                            // our own signs and banners are 0). Until 2026-11-12 this skipped 2, every obstacle (fences, market stalls, wind
                            // generators), which left The Hub's house over three market stalls and Bark's over its swamp fences.
                            if (r.Record.GetBool("is node") || r.Record.GetBool("is foliage") || r.Record.GetInt("path mode", (int)ObstacleMode) == IgnoreMode) continue;
                            if (G.Footprints.Wait(r.Record.StringId) is { } f) list.Add((b.InstanceId, r.Record.Name, f.Place(r.Position, b.Rotation)));
                        }
                        others[k] = list;
                    }
                    all.AddRange(list);
                }
            return all;
        }
    }

    readonly World[] worlds;
    readonly GameData g;

    public Clearance(GameData g, GameData? baseGame = null)
    {
        this.g = g;
        worlds = baseGame is null ? [new World(g, "")] : [new World(g, ""), new World(baseGame, " (base game)")];
    }

    /// <summary>The house's footprint at (x, z, yaw).</summary>
    public Vector2[]? HullAt(string vanillaHouse, double x, double z, double yaw) =>
        g.Footprints.Wait(vanillaHouse)?.Place(new Vector3((float)x, 0, (float)z), Fcs.Yaw(yaw));

    /// <summary>
    /// Why the house can't stand at (x, z, yaw), in every world: the buildings it would overlap ("Name (instance)") and the gates it would stand in front
    /// of ("in front of Name (instance)"); a world other than the author's is named after each. Empty: it can.
    /// </summary>
    public List<string> Blockers(string vanillaHouse, double x, double z, double yaw) => Blockers(vanillaHouse, x, z, yaw, 0);

    /// <summary>As <see cref="Blockers(string, double, double, double)"/>, keeping <paramref name="room"/> more (world units) from every gate's approach.</summary>
    List<string> Blockers(string vanillaHouse, double x, double z, double yaw, float room)
    {
        if (HullAt(vanillaHouse, x, z, yaw) is not { } hull) return ["(the house has no footprint)"];
        var grown = Grow(hull, Gap);
        var wide = room > 0 ? Grow(hull, Gap + room) : grown;
        var zone = WorldLayout.ZoneOf(x, z);
        var list = new List<string>();
        foreach (var w in worlds)
        {
            list.AddRange(w.Around(zone).Where(o => Overlap(grown, o.Hull)).Select(o => $"{o.Name} ({o.Id}){w.Tag}"));
            list.AddRange(w.Gates.Blocking(wide, x, z).Select(gt => $"in front of {gt.Name} ({gt.InstanceId}){w.Tag}"));
        }
        return [.. list.Distinct()];
    }

    /// <summary>
    /// How much more room (world units) a moved house keeps from every gate's approach when it can (0.4.2): the nearest spot that only just clears an
    /// approach still reads as "by the gate" (Squin's first move was 10 m, still beside the gate). Spots with this room are preferred (after a door at
    /// ground level, <see cref="Place"/>); the strict rule only when none within 150 m has it.
    /// </summary>
    public const float Room = 150;

    /// <summary>BUILDING <c>path mode</c> values (Meitou's internal PathMode, ZoneGeometryGatherer): IGNORE, and OBSTACLE, the default of a record without one.</summary>
    internal const int IgnoreMode = 0, ObstacleMode = 2;

    /// <summary>Path tests per site and pass before the nearest clear spot is taken anyway (each one builds the zones the house reaches).</summary>
    const int MaxWalkTests = 48;

    /// <summary>
    /// The site's final spot: the nearest spot within 150 m (the meant spot first, then rings of 10 m, spots 10 m apart along each) that is clear, that the
    /// game puts in the meant town, and (with <paramref name="walk"/>) that people can walk into from the town. When no clear spot is in the meant town, the
    /// nearest clear walkable one anywhere (the generator reports which town it is in). When no clear spot is walkable, the nearest clear one with the reason
    /// in <c>Walk</c>. Null when nothing within 150 m is clear (dropped).
    /// </summary>
    public (double X, double Z, double Moved, List<string> Blockers, bool InTown, string Walk)? Place(SiteTable.Site s, Func<double, double, bool> inMeantTown,
        Func<double, double, Paths.Result>? walk = null, int skip = 0, Func<double, double, bool>? goodDoor = null, bool nearestFirst = false)
    {
        string house = SiteTable.Houses[s.House].Vanilla;
        var blocked = Blockers(house, s.X, s.Z, s.Yaw);
        var clear = Spots(s).Where(p => (p.R == 0 ? blocked : Blockers(house, p.X, p.Z, s.Yaw)).Count == 0).ToList();
        if (clear.Count == 0) return null;
        // 0.4.2: spots whose door opens onto the ground and that keep Room from every approach first, then those with a good door, then those with room,
        // then the rest; nearest first in each. The door comes first: a moved house must not trade a door at ground level for one in the air (Bad Teeth's
        // room-first move put its door 2 m up; door-first kept 0.4 m and still clears every approach).
        var roomy = clear.Where(p => Blockers(house, p.X, p.Z, s.Yaw, Room).Count == 0).ToHashSet();
        var door = goodDoor is null ? [] : clear.Where(p => goodDoor(p.X, p.Z)).ToHashSet();
        // 2026-11-12: a house that moves must not trade a door on the ground for one in the air (0.4.2). When no clear spot of the meant town within
        // MaxMove has one (The Hub: wall pieces, ruins and gate lanes all round; the only clear spots within 150 m had doors 5-16 m off the ground),
        // look out to WideMove before giving that up.
        if (nearestFirst && goodDoor is not null && !clear.Any(p => door.Contains(p) && inMeantTown(p.X, p.Z)))
        {
            clear = [.. Spots(s, WideMove).Where(p => (p.R == 0 ? blocked : Blockers(house, p.X, p.Z, s.Yaw)).Count == 0)];
            roomy = clear.Where(p => Blockers(house, p.X, p.Z, s.Yaw, Room).Count == 0).ToHashSet();
            door = clear.Where(p => goodDoor(p.X, p.Z)).ToHashSet();
        }
        // 2026-11-12, nearestFirst (a published house searched again from where it stands): door, then distance, room only between equals. With room
        // first, Bad Teeth's house went 140 m for a street torch and Bark's 140 m out of the town walls for its fences; a house players know moves as
        // little as it can (the gate lanes themselves stay a hard rule in Blockers).
        clear = nearestFirst
            ? [.. clear.OrderBy(p => door.Contains(p) || goodDoor is null ? 0 : 1).ThenBy(p => p.R).ThenBy(p => roomy.Contains(p) ? 0 : 1)]
            : [.. clear.OrderBy(p => (roomy.Contains(p) ? 0 : 1) + (door.Contains(p) || goodDoor is null ? 0 : 2)).ThenBy(p => p.R)];
        var inTown = clear.Where(p => inMeantTown(p.X, p.Z)).ToList();
        var pool = inTown.Count > 0 ? inTown : clear;
        if (walk is null) return (pool[0].X, pool[0].Z, pool[0].R, blocked, inTown.Count > 0, "not tested");
        string first = "";
        foreach (var p in pool.Take(MaxWalkTests))
        {
            var w = walk(p.X, p.Z);
            if (w.Ok && skip-- <= 0) return (p.X, p.Z, p.R, blocked, inTown.Count > 0, w.Why);
            if (first.Length == 0) first = w.Why;
        }
        return (pool[0].X, pool[0].Z, pool[0].R, blocked, inTown.Count > 0, $"NOT WALKABLE ({first}; {Math.Min(pool.Count, MaxWalkTests)} spots tried)");
    }

    /// <summary>The meant spot, then rings of 10 m out to 150 m with spots about 10 m apart along each ring (at least 16), nearest first.</summary>
    internal static IEnumerable<(double X, double Z, double R)> Spots(SiteTable.Site s, float maxMove = MaxMove)
    {
        yield return (s.X, s.Z, 0);
        for (float r = Ring; r <= maxMove; r += Ring)
        {
            int n = Math.Max(16, (int)Math.Ceiling(2 * Math.PI * r / Ring));
            for (int a = 0; a < n; a++) yield return (s.X + r * Math.Cos(a * 2 * Math.PI / n), s.Z + r * Math.Sin(a * 2 * Math.PI / n), r);
        }
    }

    internal static Vector2[] Grow(Vector2[] hull, float by)
    {
        var c = hull.Aggregate(Vector2.Zero, (a, p) => a + p) / hull.Length;
        return [.. hull.Select(p => p + (p - c is var d && d.LengthSquared() > 0 ? Vector2.Normalize(d) * by : Vector2.Zero))];
    }

    /// <summary>Two convex polygons overlap (separating axis test).</summary>
    internal static bool Overlap(Vector2[] a, Vector2[] b)
    {
        foreach (var poly in new[] { a, b })
            for (int i = 0; i < poly.Length; i++)
            {
                var e = poly[(i + 1) % poly.Length] - poly[i];
                var axis = new Vector2(-e.Y, e.X);
                if (axis.LengthSquared() < 1e-6f) continue;
                (float min, float max) Project(Vector2[] p) { float lo = float.MaxValue, hi = float.MinValue; foreach (var v in p) { float d = Vector2.Dot(v, axis); lo = Math.Min(lo, d); hi = Math.Max(hi, d); } return (lo, hi); }
                var (amin, amax) = Project(a); var (bmin, bmax) = Project(b);
                if (amax < bmin || bmax < amin) return false;
            }
        return true;
    }
}
