using System.Numerics;
using Meitou.Data;
using Meitou.Data.World;
using GuildQuests;

namespace GuildQuestsTools;

/// <summary>Finds nearby clear, in-town placements with modest terrain variation and a usable exterior door.</summary>
static class FlatSiteScan
{
    public static int Run(int number, double radius = 3000, int pathChecks = 6)
    {
        if (number < 1 || number > SiteTable.Sites.Length) throw new ArgumentOutOfRangeException(nameof(number));
        var g = GameData.Load();
        var site = SiteTable.Sites[number - 1];
        var house = SiteTable.Houses[site.House];
        var record = g.Db.Find(house.Vanilla) ?? throw new InvalidDataException($"missing {house.Vanilla}");
        var members = new Membership(g);
        var clearance = new Clearance(g);
        var doors = new Doors(g);
        var paths = new Paths(g);
        var from = Paths.TownCentre(g, members, site, record);
        if (from is null) throw new InvalidDataException($"town centre not found for {site.Town}");
        var found = new List<(double X, double Z, float Spread, float DoorStep, double Distance)>();
        const int grid = 100, sample = 50;
        for (double x = site.X - radius; x <= site.X + radius; x += grid)
        for (double z = site.Z - radius; z <= site.Z + radius; z += grid)
        {
            double distance = Math.Sqrt((x - site.X) * (x - site.X) + (z - site.Z) * (z - site.Z));
            if (distance > radius || members.Of(x, z, record)?.Name != site.Town) continue;
            if (clearance.Blockers(house.Vanilla, x, z, site.Yaw).Count != 0) continue;
            if (clearance.HullAt(house.Vanilla, x, z, site.Yaw) is not { Length: > 0 } hull) continue;
            float minX = hull.Min(p => p.X), maxX = hull.Max(p => p.X), minZ = hull.Min(p => p.Y), maxZ = hull.Max(p => p.Y);
            float lo = float.MaxValue, hi = float.MinValue;
            for (float sx = minX; sx <= maxX; sx += sample)
            for (float sz = minZ; sz <= maxZ; sz += sample)
            {
                float h = g.Terrain.HeightAt(sx, sz); lo = Math.Min(lo, h); hi = Math.Max(hi, h);
            }
            float spread = hi - lo;
            float doorStep = doors.At(house.Vanilla, x, z, site.Yaw).Select(d => d.Step).DefaultIfEmpty(float.MaxValue).Min();
            found.Add((x, z, spread, doorStep, distance));
        }
        var ranked = found.OrderBy(s => s.Spread).ThenBy(s => s.DoorStep).ThenBy(s => s.Distance).ToList();
        Console.WriteLine($"{ranked.Count} clear spots in {site.Town} within {radius / 10:0} m; terrain spread is sampled over the house footprint");
        foreach (var s in ranked.Take(30))
            Console.WriteLine($"terrain {s.Spread / 10:0.0} m; door {s.DoorStep / 10:0.0} m; distance {s.Distance / 10:0} m; x {s.X:0.0} z {s.Z:0.0}");
        Console.WriteLine($"path-checking the best {Math.Min(pathChecks, ranked.Count)} candidates");
        foreach (var s in ranked.Take(pathChecks))
        {
            var r = paths.Test(house.Vanilla, s.X, s.Z, site.Yaw, from.Value);
            Console.WriteLine($"{(r.Ok ? "PASS" : "FAIL")} terrain {s.Spread / 10:0.0} m; door {s.DoorStep / 10:0.0} m; distance {s.Distance / 10:0} m; x {s.X:0.0} z {s.Z:0.0}; {r.Why}");
        }
        return 0;
    }
}
