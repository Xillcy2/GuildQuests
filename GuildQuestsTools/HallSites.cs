using System.Numerics;
using GuildQuests;
using GuildQuests.Game;
using Meitou.Data.World;

namespace GuildQuestsTools;

/// <summary>
/// "hall-sites &lt;site&gt; [radius] [--worst=units]" (0.8.1): flat, clear places in the site's town for the hall that is really built (the Bounty Hunter HQ,
/// not the vanilla house flatspots knows): the terrain under its whole ground plan against the height it would stand at, every footprint of the load order
/// and the gates' approaches, the town the game puts it in; the flattest are then walked into from the town's centre.
/// </summary>
static class HallSites
{
    const string Hq = "1-cross house kenshi shape.mod";
    /// <summary>The headings tried (degrees): --yaw=lo,hi,step.</summary>
    public static (int Lo, int Hi, int Step) Yaws = (0, 359, 30);

    public static int Run(int number, double radius, float worst, int walks, string? also)
    {
        var g = GameData.Load();
        var site = SiteTable.Sites[number - 1];
        var record = g.Db.Find(Hq) ?? throw new InvalidDataException("HQ record is missing");
        GameData? other = null;
        if (also is not null) { string? was = GameData.ModsCfg; GameData.ModsCfg = also; other = GameData.Load(); GameData.ModsCfg = was; }
        var clear = new Clearance(g, other);
        var members = new Membership(g);
        var otherMembers = other is null ? null : new Membership(other);
        var doors = new Doors(g);
        var home = WorldLayout.ZoneOf(site.X, site.Z);
        if (members.Named(site.Town, site.X, site.Z) is { } t) Console.WriteLine($"{site.Town}: centre ({t.At.X:0}, {t.At.Y:0}); zone {home}");
        var flat = new List<(double X, double Z, double Yaw, float Lo, float Hi, double R)>();
        for (double x = site.X - radius; x <= site.X + radius; x += 40)
            for (double z = site.Z - radius; z <= site.Z + radius; z += 40)
            {
                double r = Math.Sqrt((x - site.X) * (x - site.X) + (z - site.Z) * (z - site.Z));
                if (r > radius || WorldLayout.ZoneOf(x, z) != home) continue;
                float y = g.Terrain.BuildingGroundAt((float)x, (float)z);
                for (int a = Yaws.Lo; a <= Yaws.Hi; a += Yaws.Step)
                {
                    float lo = 0, hi = 0;
                    for (int lx = -150; lx <= 150 && hi <= worst && lo >= -worst; lx += 30)
                        for (int lz = -190; lz <= 130; lz += 32)
                        {
                            var p = GuildQuests.Core.TrialFloorSpots.ToWorld(new Vector3(lx, 0, lz), new Vector3((float)x, 0, (float)z), a * MathF.PI / 180);
                            float h = g.Terrain.HeightAt(p.X, p.Z) - y; lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                        }
                    if (hi <= worst && lo >= -worst) flat.Add((x, z, a, lo, hi, r));
                }
            }
        Console.WriteLine($"{flat.Count} flat places (terrain within {worst} of the floor)");
        var town = flat.Where(f => members.Of(f.X, f.Z, record)?.Name == site.Town && (otherMembers is null || otherMembers.Of(f.X, f.Z, record)?.Name == site.Town)).ToList();
        Console.WriteLine($"{town.Count} of them in {site.Town}");
        var free = town.Where(f => clear.Blockers(Hq, f.X, f.Z, f.Yaw).Count == 0).OrderBy(f => MathF.Max(f.Hi, -f.Lo)).ThenBy(f => f.R).ToList();
        Console.WriteLine($"{free.Count} of those clear of every building and gate");
        foreach (var b in town.SelectMany(f => clear.Blockers(Hq, f.X, f.Z, f.Yaw)).GroupBy(b => b).OrderByDescending(b => b.Count()).Take(8)) Console.WriteLine($"  blocked at {b.Count()} by {b.Key}");
        // One yaw per place, places at least 6 m apart.
        var pick = new List<(double X, double Z, double Yaw, float Lo, float Hi, double R)>();
        foreach (var f in free) if (pick.All(p => Math.Abs(p.X - f.X) + Math.Abs(p.Z - f.Z) > 60)) pick.Add(f);
        var paths = new Paths(g);
        var from = Paths.TownCentre(g, members, site, record);
        foreach (var f in pick.Take(walks))
        {
            var w = from is { } c ? paths.Test(Hq, f.X, f.Z, f.Yaw, c) : null;
            Console.WriteLine($"{(w is { Ok: true } ? "WALK" : "no  ")} x {f.X:0} z {f.Z:0} yaw {f.Yaw:0} terrain {f.Lo:0}..{f.Hi:0}, {f.R / 10:0} m from the table spot; {doors.Problem(Hq, f.X, f.Z, f.Yaw) ?? "door at grade"}; {w?.Why}");
        }
        return 0;
    }
}
