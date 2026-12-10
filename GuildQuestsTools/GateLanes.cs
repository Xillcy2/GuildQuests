using System.Numerics;
using Meitou.Data;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using Meitou.Simulation.Locks;

namespace GuildQuestsTools;

/// <summary>
/// The way through every town gate (0.4.2; a player: a guild house "RIGHT in front of the gate, like in Stoat, feels weird / jarring"). A guild house
/// may not stand in front of a gate: outside the town, in the gate's approach (from its outer face out to <see cref="ReachOut"/>, as wide as the
/// gatehouse plus <see cref="Margin"/> each side at the gate and widening by <see cref="SpreadDegrees"/> each side, the view ahead as one walks out);
/// inside, on the gate's landing (<see cref="ReachIn"/> past its inner face). A house beside a gate, along the wall, or out of the gate's sight behind
/// another wall, is fine.
/// <para>A gate is what the game's town AI takes for one (<see cref="TownBuildings.IsGate"/>: a wall gate, or a building that works as a gate), ruined
/// or not (a ruined gate is still the way in). The way through is its door's facing (<see cref="NavDoorGeometry"/>; measured on the base game: for every
/// wall gate near a guild the door faces along the gate model's local X and its walls run along local Z, while the gatehouse is longer through than
/// across, so its outline's long side says nothing). A gate without a door has no known way through: its two model axes both count. Outside is the
/// side away from the centre of the gate's own town (the game's town membership); a gate of no town, or level with its town's centre, is "outside"
/// both ways.</para>
/// </summary>
sealed class GateLanes
{
    /// <summary>World units (10 per metre) and degrees: the approach runs 120 m out of the gate and widens 25 degrees each side; the landing runs 25 m in;
    /// both are the gatehouse's width plus 10 m each side at the gate. Settable only by the measuring tools (<c>gates --study</c>).</summary>
    public static float ReachOut = 1200, ReachIn = 250, Margin = 100, SpreadDegrees = 25;

    /// <summary>
    /// A gate: its outline, its ways through (unit vectors) and for each whether it points out of town (+1), into it (-1) or is unknown (0).
    /// </summary>
    public sealed record Gate(string InstanceId, string Name, Vector2[] Hull, IReadOnlyList<(Vector2 Way, int Out)> Through, bool Ruined, bool Doors)
    {
        public Vector2 Centre => Hull.Aggregate(Vector2.Zero, (a, p) => a + p) / Hull.Length;

        /// <summary>
        /// The areas a house may not stand in, each convex: per way through, the approach on the outside side (both sides when unknown) as a widening
        /// trapezoid that starts at the gatehouse's far face on the inside (so the landing and the gatehouse are in it too).
        /// </summary>
        public IEnumerable<Vector2[]> Lanes() => Views().Select(v => v.Area);

        /// <summary>
        /// Each lane with where it is seen from: the middle of the gatehouse's face on that side (outside: its outer face; on the landing: its inner face),
        /// so a wall between that face and a house hides the house from the gate.
        /// </summary>
        public IEnumerable<(Vector2[] Area, Vector2 Outer, Vector2 Inner)> Views()
        {
            float spread = MathF.Tan(SpreadDegrees * MathF.PI / 180);
            foreach (var (way, outward) in Through)
                foreach (var t in outward == 0 ? new[] { way, -way } : [outward > 0 ? way : -way])
                {
                    var u = new Vector2(-t.Y, t.X);
                    float h0 = Hull.Min(p => Vector2.Dot(p, u)), h1 = Hull.Max(p => Vector2.Dot(p, u));
                    float u0 = h0 - Margin, u1 = h1 + Margin;
                    float inner = Hull.Min(p => Vector2.Dot(p, t)), front = Hull.Max(p => Vector2.Dot(p, t));
                    float back = inner - (outward == 0 ? 0 : ReachIn);
                    float far = front + ReachOut, wide = ReachOut * spread;
                    var mid = u * ((h0 + h1) / 2);
                    yield return ([u * u0 + t * back, u * u1 + t * back, u * (u1 + wide) + t * far, u * (u0 - wide) + t * far], mid + t * front, mid + t * inner);
                }
        }

        /// <summary>Where a point is from the gate (world units): to the side of the way through, and out (positive: on the outside) along it.</summary>
        public (float Side, float Out) Local(Vector2 p)
        {
            var (t, o) = Through[0];
            if (o < 0) t = -t;
            var u = new Vector2(-t.Y, t.X);
            var c = Centre;
            return (Vector2.Dot(p - c, u), Vector2.Dot(p - c, t));
        }
    }

    readonly GameData g;
    readonly Membership members;
    readonly TownWalls walls;
    readonly Dictionary<ZoneCoordinate, List<Gate>> byZone = [];
    readonly Dictionary<string, GameRecord?> functions = new(StringComparer.Ordinal);
    readonly NavDoorGeometry doors;

    public GateLanes(GameData g, TownWalls? walls = null)
    {
        this.g = g;
        members = new Membership(g);
        this.walls = walls ?? new TownWalls(g);
        doors = new NavDoorGeometry(g.Install, g.Db);
    }

    /// <summary>The gates placed in a zone (our own houses are never gates).</summary>
    List<Gate> In(ZoneCoordinate z)
    {
        if (byZone.TryGetValue(z, out var list)) return list;
        list = [];
        foreach (var b in g.World.Buildings().Where(b => b.Zone == z))
        {
            if (BuildingPlacements.Resolve(b, g.Db, g.World, g.Terrain.HeightAt) is not { } r) continue;
            if (!TownBuildings.IsGate(g.Db, r.Record, functions)) continue;
            if (g.Footprints.Wait(r.Record.StringId) is not { } f) continue;
            var hull = f.Place(r.Position, b.Rotation);
            if (hull.Length < 3) continue;
            var turn = b.Rotation.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.Normalize(b.Rotation);
            var ways = new List<Vector2>();
            for (int i = 0; i < 12; i++)
                if (doors.Spot(r.Record.StringId, i) is { } d && Flat(Vector3.Transform(d.Normal, turn)) is { } n && !ways.Any(w => Math.Abs(Vector2.Dot(w, n)) > 0.95f))
                    ways.Add(n);
            bool hasDoor = ways.Count > 0;
            if (!hasDoor)
                foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitZ })
                    if (Flat(Vector3.Transform(axis, turn)) is { } n) ways.Add(n);
            if (ways.Count == 0) continue;
            // The gate's own town: the side away from its centre is outside.
            var centre = hull.Aggregate(Vector2.Zero, (a, p) => a + p) / hull.Length;
            Vector2? town = members.Of(centre.X, centre.Y, r.Record) is { } td ? members.Named(td.Name, centre.X, centre.Y)?.At : null;
            var through = ways.Select(w =>
            {
                if (town is not { } tc) return (w, 0);
                float side = Vector2.Dot(centre - tc, w);
                return (w, Math.Abs(side) < 50 ? 0 : side > 0 ? 1 : -1);
            }).ToList();
            list.Add(new Gate(b.InstanceId, r.Record.Name, hull, through, r.Destroyed, hasDoor));
        }
        return byZone[z] = list;
    }

    static Vector2? Flat(Vector3 v) => new Vector2(v.X, v.Z) is var f && f.LengthSquared() > 1e-6f ? Vector2.Normalize(f) : null;

    /// <summary>The gates in a zone and the 8 around it (an approach reaches 120 m past a gatehouse; a zone is 460 m across).</summary>
    public List<Gate> Around(double x, double z)
    {
        var c = WorldLayout.ZoneOf(x, z);
        var all = new List<Gate>();
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
                if (new ZoneCoordinate(c.X + dx, c.Y + dz) is { IsInsideGrid: true } n) all.AddRange(In(n));
        return all;
    }

    /// <summary>
    /// The gates the outline (already grown by the caller's gap) stands in front of: in one of the gate's lanes, with no other wall piece or gate between
    /// the gate and the house's centre (a wall hides the house from that gate).
    /// </summary>
    public List<Gate> Blocking(Vector2[] hull, double x, double z)
    {
        var centre = new Vector2((float)x, (float)z);
        return [.. Around(x, z).Where(gate => gate.Views().Any(v => Clearance.Overlap(hull, v.Area) && Seen(gate, v, centre)))];
    }

    /// <summary>
    /// Whether a house centred at <paramref name="centre"/> is in sight of the gate's face on its side of the gate (the outer face for a house out in front,
    /// the inner one for a house on the landing): no wall piece or other gate between them, the gate's own pieces and those joined to it aside.
    /// </summary>
    bool Seen(Gate gate, (Vector2[] Area, Vector2 Outer, Vector2 Inner) view, Vector2 centre)
    {
        var face = Vector2.DistanceSquared(centre, view.Outer) <= Vector2.DistanceSquared(centre, view.Inner) ? view.Outer : view.Inner;
        return walls.Crossing(face, centre, gate.Hull).Count == 0;
    }

    /// <summary>
    /// The smallest box round a convex outline (one of its sides lies along an edge of the outline): centre, its two unit axes and half sizes along them.
    /// </summary>
    public static (Vector2 C, Vector2 U, Vector2 V, float HalfU, float HalfV) OrientedBox(Vector2[] hull)
    {
        (Vector2 C, Vector2 U, Vector2 V, float HalfU, float HalfV) best = default;
        float bestArea = float.MaxValue;
        for (int i = 0; i < hull.Length; i++)
        {
            var e = hull[(i + 1) % hull.Length] - hull[i];
            if (e.LengthSquared() < 1e-6f) continue;
            var u = Vector2.Normalize(e);
            var v = new Vector2(-u.Y, u.X);
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (var p in hull)
            {
                float a = Vector2.Dot(p, u), b = Vector2.Dot(p, v);
                u0 = Math.Min(u0, a); u1 = Math.Max(u1, a); v0 = Math.Min(v0, b); v1 = Math.Max(v1, b);
            }
            float area = (u1 - u0) * (v1 - v0);
            if (area < bestArea)
            {
                bestArea = area;
                best = (u * ((u0 + u1) / 2) + v * ((v0 + v1) / 2), u, v, (u1 - u0) / 2, (v1 - v0) / 2);
            }
        }
        return best;
    }
}
