using System.Numerics;
using Meitou.Data;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using Meitou.Simulation.Locks;

namespace GuildQuestsTools;

/// <summary>
/// <c>gate-axes [--base]</c> (0.4.2): for every gate near a site, its way through three ways (its doors' facing, the gate model's own axes, its outline's
/// box) and the wall pieces joined to it. What it showed on the base game: the door faces along the model's local X, the walls run along local Z,
/// and the gatehouse is longer through than across, so <see cref="GateLanes"/> takes the door's facing, never the outline's long side. Re-run it
/// when a Meitou update changes door geometry.
/// </summary>
static class GateAxesProbe
{
    public static int Run(bool baseGame)
    {
        var g = baseGame ? GameData.LoadBaseGame() : GameData.Load();
        var geometry = new NavDoorGeometry(g.Install, g.Db);
        var functions = new Dictionary<string, GameRecord?>(StringComparer.Ordinal);
        var seen = new HashSet<string>();
        static double Deg(Vector2 v) => Math.Atan2(v.Y, v.X) * 180 / Math.PI;
        foreach (var s in SiteTable.Sites)
        {
            var c = WorldLayout.ZoneOf(s.X, s.Z);
            foreach (var b in g.World.Buildings().Where(b => Math.Abs(b.Zone.X - c.X) <= 1 && Math.Abs(b.Zone.Y - c.Y) <= 1))
            {
                if (!seen.Add(b.Key)) continue;
                if (BuildingPlacements.Resolve(b, g.Db, g.World, g.Terrain.HeightAt) is not { } r) continue;
                if (!TownBuildings.IsGate(g.Db, r.Record, functions)) continue;
                if (Vector2.Distance(new Vector2(r.Position.X, r.Position.Z), new Vector2((float)s.X, (float)s.Z)) > 3000) continue;
                var q = Quaternion.Normalize(b.Rotation);
                var lx = Vector3.Transform(Vector3.UnitX, q); var lz = Vector3.Transform(Vector3.UnitZ, q);
                var f = g.Footprints.Wait(r.Record.StringId);
                string bounds = f is null ? "no outline" : $"local {(f.Bounds.Max.X - f.Bounds.Min.X) / 10:0.0} x {(f.Bounds.Max.Y - f.Bounds.Min.Y) / 10:0.0} m (X x Z)";
                string box = "";
                if (f is not null) { var (_, u, _, hu, hv) = GateLanes.OrientedBox(f.Place(r.Position, b.Rotation)); box = $"box long axis {(hu >= hv ? Deg(u) : Deg(new Vector2(-u.Y, u.X))):0} deg"; }
                var doors = new List<string>();
                for (int i = 0; i < 12; i++)
                    if (geometry.Spot(r.Record.StringId, i) is { } d)
                    {
                        var n = Vector3.Transform(d.Normal, q);
                        doors.Add($"door {i} normal {Deg(new Vector2(n.X, n.Z)):0} deg, half width {d.HalfWidth / 10:0.0} m, local centre ({d.Centre.X / 10:0.0}, {d.Centre.Z / 10:0.0})");
                    }
                Console.WriteLine($"site {s.Number + 1,2} {s.Town,-14} {r.Record.Name} [{r.Record.StringId}] {b.InstanceId}{(r.Destroyed ? " RUIN" : "")}: {bounds}; "
                    + $"local X {Deg(new Vector2(lx.X, lx.Z)):0} deg, local Z {Deg(new Vector2(lz.X, lz.Z)):0} deg; {box}");
                if (f is not null)
                {
                    var gh = f.Place(r.Position, b.Rotation);
                    foreach (var w in g.World.Buildings().Where(w => Math.Abs(w.Zone.X - b.Zone.X) <= 1 && Math.Abs(w.Zone.Y - b.Zone.Y) <= 1))
                    {
                        if (BuildingPlacements.Resolve(w, g.Db, g.World, g.Terrain.HeightAt) is not { } wr || !wr.Record.GetBool("links together")) continue;
                        if (g.Footprints.Wait(wr.Record.StringId) is not { } wf) continue;
                        var wh = wf.Place(wr.Position, w.Rotation);
                        if (!Clearance.Overlap(Clearance.Grow(gh, 30), wh)) continue;
                        var (_, wu, _, whu, whv) = GateLanes.OrientedBox(wh);
                        var wq = Quaternion.Normalize(w.Rotation); var wx = Vector3.Transform(Vector3.UnitX, wq);
                        Console.WriteLine($"      wall {wr.Record.Name}: long axis {(whu >= whv ? Deg(wu) : Deg(new Vector2(-wu.Y, wu.X))):0} deg ({Math.Max(whu, whv) * 2 / 10:0} m), its local X {Deg(new Vector2(wx.X, wx.Z)):0} deg");
                    }
                }
                foreach (var d in doors) Console.WriteLine($"      {d}");
                if (doors.Count == 0) Console.WriteLine("      no doors");
            }
        }
        return 0;
    }
}
