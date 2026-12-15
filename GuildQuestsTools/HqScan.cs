namespace GuildQuestsTools;

static class HqScan
{
    private const string Hq = "1-cross house kenshi shape.mod";

    public static int Run(string installedGuildFolder)
    {
        var world = GameData.LoadBaseGame();
        var footprints = new Clearance(world);
        var doors = new Doors(world);
        var members = new Membership(world);
        var paths = new Paths(world);
        var building = world.Db.Find(Hq) ?? throw new InvalidDataException("HQ record is missing");
        var published = PublishedSpots.Read(installedGuildFolder);
        int clear = 0, pass = 0;
        foreach (var site in SiteTable.Sites)
        {
            var spot = published[site.Number];
            var hull = footprints.HullAt(Hq, spot.X, spot.Z, spot.Yaw)
                ?? throw new InvalidDataException("HQ collision footprint is missing");
            if (site.Number == 0)
                Console.WriteLine($"Hull: {hull.Length} vertices; extent at first yaw {(hull.Max(v => v.X) - hull.Min(v => v.X))/10:0.0} by {(hull.Max(v => v.Y) - hull.Min(v => v.Y))/10:0.0} m");
            var blockers = footprints.Blockers(Hq, spot.X, spot.Z, spot.Yaw);
            var door = doors.Problem(Hq, spot.X, spot.Z, spot.Yaw);
            string verdict;
            if (blockers.Count > 0) verdict = string.Join(", ", blockers.Take(3));
            else
            {
                clear++;
                var centre = Paths.TownCentre(world, members, site, building);
                if (centre is not { } start) verdict = "town centre missing";
                else
                {
                    var walk = paths.Test(Hq, spot.X, spot.Z, spot.Yaw, start);
                    verdict = walk.Why;
                    if (walk.Ok) pass++;
                }
            }
            Console.WriteLine($"{site.Number + 1:00} {site.Town}: {(door ?? "door at grade")}; {verdict}");
        }
        Console.WriteLine($"Original spots: {clear}/{published.Count} clear; {pass}/{published.Count} walkable");
        return 0;
    }
}
