using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using GuildQuests;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// 0.6.1 release check for <see cref="RpgClassesCompat"/>, on the generated out/ and that mod's installed files, with Meitou's own loaders:
/// (1) base game + Kenshi RPG Classes + ours: none of its houses stands near a guild site, none of its squads is in a town's residents, our 20 houses
/// stand, and the mod's own rule (GuildQuests.Core.RpgClassesCompat) says nothing; (2) base game + ours + Kenshi RPG Classes (it loads after us): its
/// houses and squads are all back, and the mod's rule tells the player to move us below it; (3) base game + ours (a player without it): our 20 houses,
/// and no load problem names our file; (4) the author's whole load order with ours last: as (1) (the world with town mods).
/// </summary>
static class RpgCompatCheck
{
    public static int Run(string outDir, string[] args)
    {
        int bad = 0;
        void Pass(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) bad++; }
        var install = GameInstall.Open(GameData.KenshiFolder());
        string? folder = args.FirstOrDefault(a => a.StartsWith("--compat-rpg=", StringComparison.Ordinal))?[13..] ?? RpgClassesCompat.Locate(install);
        if (folder is null) { Console.WriteLine($"{RpgClassesCompat.ModName} is not installed: give --compat-rpg=<its folder>"); return 2; }
        var them = new LoadOrderEntry(RpgClassesCompat.ModName + ".mod", Path.Combine(folder, RpgClassesCompat.ModName + ".mod"));
        var us = new LoadOrderEntry(Ids.File, Path.Combine(outDir, Ids.File));
        // Its houses and squads as the generate read them (the same rule), so this checks every one of them, not just the ones found again.
        var plan = RpgClassesCompat.Read(folder, GameData.LoadBaseGame());
        Console.WriteLine($"{RpgClassesCompat.ModName} ({plan.ModSha256[..12]}): {plan.Houses.Count} houses, {plan.Residents.Count} residents entries");
        Pass(plan.Houses.Count > 0 && plan.Residents.Count > 0, $"its guild houses ({plan.Houses.Count}) and staff entries ({plan.Residents.Count}) are found in its files");

        var before = World(install, [them, us]);
        var a = Count(before, plan);
        Pass(a.Houses == 0, $"loaded before us: none of its {plan.Houses.Count} guild houses stands ({a.Houses} do{a.Where})");
        Pass(a.Residents == 0, $"loaded before us: none of its squads is in a town's residents ({a.Residents} entries)");
        Pass(a.Ours == SiteTable.Sites.Length, $"loaded before us: our {a.Ours} of {SiteTable.Sites.Length} guild houses stand");
        Pass(a.Notice is null, "loaded before us: the mod says nothing to the player" + (a.Notice is null ? "" : $" (it says: {a.Notice})"));

        var after = World(install, [us, them]);
        var b = Count(after, plan);
        Pass(b.Houses == plan.Houses.Count && b.Residents == plan.Residents.Count,
            $"loaded after us: its layer puts back all {b.Houses} houses and {b.Residents} entries (the order rule the mod reports)");
        Pass(b.Notice?.Contains("below Kenshi RPG Classes", StringComparison.Ordinal) == true, "loaded after us: the player is told to move Guild & Quests below it");

        var alone = World(install, [us]);
        var c = Count(alone, plan);
        var issues = alone.Db.Issues.Concat(alone.World.Issues).Where(i => i.File.StartsWith(Ids.File, StringComparison.OrdinalIgnoreCase)
            || i.File.StartsWith("GuildQuests", StringComparison.OrdinalIgnoreCase)).Where(i => i.Kind != GameDataIssueKind.RecordAlreadyDefined).ToList();
        Pass(c.Ours == SiteTable.Sites.Length && c.Notice is null, $"without it: our {c.Ours} guild houses stand and nothing is said");
        Pass(issues.Count == 0, $"without it: no load problem names our files ({issues.Count}{string.Concat(issues.Take(3).Select(i => $"; {i.Kind} {i.StringId} {i.Message}"))})");

        var author = GameData.Load(Path.Combine(outDir, Ids.File));
        var d = Count((author.Db, author.World), plan);
        bool themIn = author.Order.Entries.Any(e => e.Name.Equals(them.Name, StringComparison.OrdinalIgnoreCase));
        if (themIn)
        {
            Pass(d.Houses == 0 && d.Residents == 0 && d.Ours == SiteTable.Sites.Length,
                $"the author's order ({author.Order.Entries.Count} files, ours last): its houses {d.Houses}, squads {d.Residents}, our houses {d.Ours}");
        }
        else Console.WriteLine($"note: the author's order ({author.Order.Entries.Count} files) has no {them.Name} (left out with --without, or not enabled): (4) skipped");
        return bad == 0 ? 0 : 1;
    }

    static (GameDatabase Db, WorldLevelData World) World(GameInstall install, IEnumerable<LoadOrderEntry> mods)
    {
        var order = LoadOrder.BaseGame(install);
        order.Entries.AddRange(mods);
        var db = GameDatabase.Load(order);
        var world = WorldLevelData.Load(Path.Combine(install.DataDirectory, WorldLevelData.RelativeDirectory), order.Entries, includeInteriors: false);
        return (db, world);
    }

    sealed record Found(int Houses, string Where, int Residents, int Ours, string? Notice);

    static Found Count((GameDatabase Db, WorldLevelData World) w, RpgClassesCompat.Plan plan)
    {
        var placed = w.World.Buildings().ToList();
        var houses = plan.Houses.Where(h => placed.Any(p => p.InstanceId == h.Instance && p.BuildingId == h.Target)).ToList();
        int residents = 0;
        foreach (var town in w.Db.OfType(RecordTypes.TOWN))
            foreach (var r in town.GetReferences("residents"))
                if (w.Db.Find(r.TargetStringId) is { } squad && squad.DefinedBy.Equals(RpgClassesCompat.ModName + ".mod", StringComparison.OrdinalIgnoreCase)) residents++;
        int ours = SiteTable.Sites.Count(s => placed.Any(p => p.InstanceId == Sites.InstanceOf(s.Number) && p.BuildingId == Ids.SiteHouses[s.Number]));
        var order = GuildQuests.Core.RpgClassesCompat.OrderOf(w.Db.Files, Ids.File);
        string where = houses.Count == 0 ? "" : ": " + string.Join(", ", houses.Take(4).Select(h => SiteTable.Sites[h.Site].Town));
        return new Found(houses.Count, where, residents, ours, GuildQuests.Core.RpgClassesCompat.Notice(order, residents));
    }
}
