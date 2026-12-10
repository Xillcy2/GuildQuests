using System.Text.Json;
using Meitou.Data;

namespace GuildQuestsTools;

/// <summary>
/// <c>spot-report &lt;site&gt; [--spots-from=&lt;mod folder&gt;]</c> (2026-11-12, read-only): every spot the placement search would look at for one site
/// (rings of 10 m to 150 m round the published spot, else the table spot), with what blocks it in the author's order and in the base game, the town
/// the game puts it in for each, and whether its door opens onto the ground. Writes out/spot-report-NN.json for drawing; no walk test (slow).
/// </summary>
static class SpotReport
{
    public static int Run(int site, string? spotsFrom, string outDir, float maxMove = 1500)
    {
        var g = GameData.Load();
        var vanilla = GameData.LoadBaseGame();
        var s = SiteTable.Sites[site - 1];
        var house = g.Db.Find(SiteTable.Houses[s.House].Vanilla) ?? throw new InvalidDataException("house record missing");
        var centre = s;
        if (spotsFrom is not null && PublishedSpots.Read(spotsFrom).GetValueOrDefault(s.Number) is { } p) centre = s with { X = p.X, Z = p.Z };
        var clearA = new Clearance(g);
        var clearB = new Clearance(vanilla);
        var townA = new Membership(g);
        var townB = new Membership(vanilla);
        var doors = new Doors(g);
        var rows = new List<object>();
        int bothClear = 0;
        foreach (var (x, z, r) in Clearance.Spots(centre, maxMove))
        {
            var a = clearA.Blockers(house.StringId, x, z, s.Yaw);
            var b = clearB.Blockers(house.StringId, x, z, s.Yaw);
            string? ta = townA.Of(x, z, house)?.Name, tb = townB.Of(x, z, house)?.Name;
            bool clear = a.Count == 0 && b.Count == 0;
            string? door = clear ? doors.Problem(house.StringId, x, z, s.Yaw) : null;
            if (clear) bothClear++;
            rows.Add(new { r = Math.Round(r / 10), x = Math.Round(x), z = Math.Round(z), clear, author = a.Take(3), authorCount = a.Count, baseGame = b.Take(3), baseCount = b.Count,
                townAuthor = ta, townBase = tb, door });
            if (clear) Console.WriteLine($"{r / 10,4:0} m  ({x:0}, {z:0})  town {ta ?? "-"} / base {tb ?? "-"}  door {door ?? "on the ground"}");
        }
        Console.WriteLine($"site {site} {s.Town}: centre ({centre.X:0}, {centre.Z:0}), {rows.Count} spots, {bothClear} clear in both worlds");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, $"spot-report-{site:00}.json"), JsonSerializer.Serialize(new { site, town = s.Town, cx = centre.X, cz = centre.Z, yaw = s.Yaw, rows },
            new JsonSerializerOptions { WriteIndented = false }));
        return 0;
    }
}
