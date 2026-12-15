namespace GuildQuestsTools;

static class HqCandidates
{
    private const string Hq = "1-cross house kenshi shape.mod";

    public static int Run(string installedGuildFolder)
    {
        var world = GameData.LoadBaseGame();
        var active = GameData.Load();
        var footprints = new Clearance(active, world);
        var activeDoors = new Doors(active);
        var activeMembers = new Membership(active);
        var basePaths = new Paths(world);
        var activePaths = new Paths(active);
        var doors = new Doors(world);
        var members = new Membership(world);
        var building = world.Db.Find(Hq) ?? throw new InvalidDataException("HQ record is missing");
        var published = PublishedSpots.Read(installedGuildFolder);
        foreach (var site in SiteTable.Sites)
        {
            var spot = published[site.Number];
            var hull = footprints.HullAt(Hq, spot.X, spot.Z, spot.Yaw)
                ?? throw new InvalidDataException("HQ collision footprint is missing");
            if (site.Number == 0)
                Console.WriteLine($"Hull: {hull.Length} vertices; extent at first yaw {(hull.Max(v => v.X) - hull.Min(v => v.X))/10:0.0} by {(hull.Max(v => v.Y) - hull.Min(v => v.Y))/10:0.0} m");
            var centre = members.Named(site.Town, spot.X, spot.Z);
            var activeCentre = activeMembers.Named(site.Town, spot.X, spot.Z)?.At
                ?? Paths.TownCentre(active, activeMembers, site, building);
            if (centre is not { } origin || activeCentre is not { } activeOrigin)
            {
                Console.WriteLine($"{site.Number + 1:00} {site.Town}: town centre missing");
                continue;
            }

            var anchor = site with { X = spot.X, Z = spot.Z };
            var candidates = new List<(double X, double Z, double Yaw, double Distance, bool InTown)>();
            foreach (var (x, z, distance) in Clearance.Spots(anchor, 5000))
            {
                var town = members.Of(x, z, building);
                bool inTown = System.Numerics.Vector2.Distance(origin.At, new((float)x, (float)z)) <= origin.Town.Radius;
                if (town?.Name != site.Town && town is { Type: not (Meitou.Data.Gameplay.TownType.Nest or Meitou.Data.Gameplay.TownType.NestMarker or Meitou.Data.Gameplay.TownType.Null) })
                    continue;
                foreach (var yaw in new[] { spot.Yaw, spot.Yaw + 90, spot.Yaw + 180, spot.Yaw + 270 })
                {
                    if (doors.Problem(Hq, x, z, yaw) is not null || activeDoors.Problem(Hq, x, z, yaw) is not null || footprints.Blockers(Hq, x, z, yaw).Count > 0)
                        continue;
                    candidates.Add((x, z, yaw, distance, inTown));

                }
            }

            Console.WriteLine($"{site.Number + 1:00} {site.Town}: {candidates.Count(c => c.InTown)} in town, {candidates.Count(c => !c.InTown)} near town");
            bool found = false;
            foreach (var group in candidates.GroupBy(c => c.InTown).OrderByDescending(g => g.Key))
            {
                foreach (var c in group.Take(18))
                {
                    var a = basePaths.Test(Hq, c.X, c.Z, c.Yaw, origin.At);
                    if (!a.Ok) continue;
                    var b = activePaths.Test(Hq, c.X, c.Z, c.Yaw, activeOrigin);
                    if (!b.Ok) continue;
                    Console.WriteLine(FormattableString.Invariant($"SELECT {site.Number + 1} {c.X:F3} {c.Z:F3} {c.Yaw:F3} {c.Distance / 10:F1} {(c.InTown ? "town" : "edge")}"));
                    found = true;
                    break;
                }
                if (found) break;
            }
            if (!found) Console.WriteLine($"UNRESOLVED {site.Number + 1} {site.Town}");
        }
        return 0;
    }
}
