using System.Numerics;
using Meitou.Data;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif

namespace GuildQuestsTools;

/// <summary>
/// A town's walls (0.4.2): every placed wall piece (<c>links together</c>) and gate (<see cref="TownBuildings.IsGate"/>), ruined or not, as outlines.
/// <see cref="Between"/> lists the ones a straight line crosses: from the town's centre to a house, none means the house stands inside the same walls as
/// the town's centre (or the town has no walls there); any means it stands outside them.
/// </summary>
sealed class TownWalls(GameData g)
{
    readonly Dictionary<ZoneCoordinate, List<(string Name, Vector2[] Hull)>> byZone = [];
    readonly Dictionary<string, GameRecord?> functions = new(StringComparer.Ordinal);

    List<(string Name, Vector2[] Hull)> In(ZoneCoordinate z)
    {
        if (byZone.TryGetValue(z, out var list)) return list;
        list = [];
        foreach (var b in g.World.Buildings().Where(b => b.Zone == z))
        {
            if (BuildingPlacements.Resolve(b, g.Db, g.World, g.Terrain.HeightAt) is not { } r) continue;
            if (!r.Record.GetBool("links together") && !TownBuildings.IsGate(g.Db, r.Record, functions)) continue;
            if (g.Footprints.Wait(r.Record.StringId) is not { } f) continue;
            var hull = f.Place(r.Position, b.Rotation);
            if (hull.Length >= 3) list.Add(($"{r.Record.Name} {b.InstanceId}", hull));
        }
        return byZone[z] = list;
    }

    /// <summary>The wall pieces and gates the straight line from <paramref name="a"/> to <paramref name="b"/> crosses (by name and instance).</summary>
    public List<string> Between(Vector2 a, Vector2 b) => [.. Crossing(a, b, null).Select(w => w.Name)];

    /// <summary>
    /// The wall pieces and gates the line from <paramref name="a"/> to <paramref name="b"/> crosses, leaving out <paramref name="skip"/> itself and every
    /// piece that touches it (a gate's own towers and the wall pieces joined to it are not "between" the gate and anything).
    /// </summary>
    public List<(string Name, Vector2[] Hull)> Crossing(Vector2 a, Vector2 b, Vector2[]? skip)
    {
        var grown = skip is null ? null : Clearance.Grow(skip, 30);
        var za = WorldLayout.ZoneOf(a.X, a.Y);
        var zb = WorldLayout.ZoneOf(b.X, b.Y);
        var found = new List<(string, Vector2[])>();
        for (int x = Math.Min(za.X, zb.X) - 1; x <= Math.Max(za.X, zb.X) + 1; x++)
            for (int y = Math.Min(za.Y, zb.Y) - 1; y <= Math.Max(za.Y, zb.Y) + 1; y++)
                if (new ZoneCoordinate(x, y) is { IsInsideGrid: true } z)
                    foreach (var (name, hull) in In(z))
                        if ((grown is null || !Clearance.Overlap(grown, hull)) && Crosses(a, b, hull)) found.Add((name, hull));
        return found;
    }

    /// <summary>Whether a segment touches a convex outline: an end inside it, or the segment crossing one of its edges.</summary>
    internal static bool Crosses(Vector2 a, Vector2 b, Vector2[] hull)
    {
        if (Inside(a, hull) || Inside(b, hull)) return true;
        for (int i = 0; i < hull.Length; i++)
            if (SegmentsMeet(a, b, hull[i], hull[(i + 1) % hull.Length])) return true;
        return false;
    }

    static float Cross(Vector2 o, Vector2 p, Vector2 q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);

    static bool Inside(Vector2 p, Vector2[] hull)
    {
        bool pos = false, neg = false;
        for (int i = 0; i < hull.Length; i++)
        {
            float c = Cross(hull[i], hull[(i + 1) % hull.Length], p);
            if (c > 0) pos = true; else if (c < 0) neg = true;
            if (pos && neg) return false;
        }
        return true;
    }

    static bool SegmentsMeet(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
    {
        float d1 = Cross(q1, q2, p1), d2 = Cross(q1, q2, p2), d3 = Cross(p1, p2, q1), d4 = Cross(p1, p2, q2);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }
}
