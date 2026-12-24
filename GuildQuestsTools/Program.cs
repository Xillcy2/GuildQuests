using System.Reflection;
using GuildQuestsTools;

// The game folder: MEITOU_GAME_DIR, else the game this build was made against (its GameDir, Directory.Build.props: the classic and the modern build
// need a game of their own layout), else the newest version the launcher installed. Every Meitou assembly comes from there, so the tools read and
// write exactly what this game version does.
string meitou = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou");
string? builtFor = typeof(GuildQuestsTools.Fcs).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GameDir")?.Value;
string gameDir = Environment.GetEnvironmentVariable("MEITOU_GAME_DIR") is { Length: > 0 } env ? env
    : builtFor is { Length: > 0 } && File.Exists(Path.Combine(builtFor, "MeitouClient.dll")) ? builtFor
    : Directory.GetDirectories(Path.Combine(meitou, "versions")).Order(StringComparer.OrdinalIgnoreCase).Last();
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string f = Path.Combine(gameDir, new AssemblyName(e.Name).Name + ".dll");
    return File.Exists(f) ? Assembly.LoadFrom(f) : null;
};
Console.WriteLine($"game: {gameDir}");
// The mod folder: the one above this build's output that holds GuildQuests.csproj (GuildQuestsTools/bin/<layout>/Release/net10.0).
string root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "GuildQuests.csproj")) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) is { } up) root = up;
root = Path.GetFullPath(root);
string outDir = Path.Combine(root, "out");
foreach (var w in args.Where(a => a.StartsWith("--without=", StringComparison.Ordinal)).SelectMany(a => a[10..].Split(',', StringSplitOptions.RemoveEmptyEntries)))
    GameData.Without.Add(w.EndsWith(".mod", StringComparison.OrdinalIgnoreCase) ? w : w + ".mod");
if (GameData.Without.Count > 0) Console.WriteLine($"left out of the load order: {string.Join(", ", GameData.Without)}");
if (args.FirstOrDefault(a => a.StartsWith("--mods-cfg=", StringComparison.Ordinal)) is { } cfgArg)
{
    GameData.ModsCfg = cfgArg[11..];
    if (!File.Exists(GameData.ModsCfg)) { Console.WriteLine($"--mods-cfg: {GameData.ModsCfg} not found"); return 2; }
    Console.WriteLine($"load order from {GameData.ModsCfg}");
}
string command = args.FirstOrDefault() ?? "";
switch (command)
{
    case "hq-candidates":
        return HqCandidates.Run(args[1]);
    case "rival-camp-hotfix":
        return RivalCampData.Update(args[1]);
    case "hq-package":
        return HqPackage.Run(args[1], args[2], args[3], args.Contains("--draft"));
    case "hq-scan":
        return HqScan.Run(args[1]);
    case "generate":
    {
        var author = GameData.Load();
        var baseGame = GameData.LoadBaseGame();
        // 0.6.1: Kenshi RPG Classes' guild houses and staff are taken out (RpgClassesCompat), read from that mod's files: --compat-rpg=<its folder>, else
        // wherever it is installed; a release must not silently go without it, so a missing mod stops the generate unless --no-compat-rpg says so.
        RpgClassesCompat.Plan? rpg = null;
        if (!args.Contains("--no-compat-rpg"))
        {
            string? folder = args.FirstOrDefault(a => a.StartsWith("--compat-rpg=", StringComparison.Ordinal))?[13..] ?? RpgClassesCompat.Locate(author.Install);
            if (folder is null) { Console.WriteLine($"{RpgClassesCompat.ModName} is not installed: give --compat-rpg=<its folder>, or --no-compat-rpg"); return 2; }
            rpg = RpgClassesCompat.Read(folder, baseGame);
        }
        new Generator(author, baseGame, outDir, vanillaLicence: args.Contains("--licence=vanilla"),
            args.Where(a => a.StartsWith("--skip=")).Select(a => a[7..].Split(':')).ToDictionary(p => int.Parse(p[0]), p => int.Parse(p[1])),
            reuseSpots: args.Contains("--reuse-spots"),
            placeAgain: args.Where(a => a.StartsWith("--place=")).SelectMany(a => a[8..].Split(',')).Select(int.Parse).ToHashSet(),
            spotsFrom: args.FirstOrDefault(a => a.StartsWith("--spots-from="))?[13..], rpg: rpg).Run();
        return 0;
    }
    case "compat-rpg":
        // 0.6.1 release check: Kenshi RPG Classes' houses and staff gone when it loads before us, back when it loads after (the order rule the mod reports),
        // and nothing changed for a player without it (RpgCompatCheck.cs).
        return RpgCompatCheck.Run(outDir, args);
    case "check":
        return Check.Run(outDir, Path.Combine(root, GuildQuests.GuildQuestsMod.ContractsFile));
    case "vanilla":
    {
        int bad = 0;
        VanillaCheck.Run(outDir, (ok, what) => { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) bad++; });
        return bad == 0 ? 0 : 1;
    }
    case "halls":
    {
        int bad = 0;
        HallCheck.Run(outDir, (ok, what) => { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) bad++; });
        return bad == 0 ? 0 : 1;
    }
    case "paths":
        return Paths.Run(outDir, null, args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : 0).FirstOrDefault(v => v > 0), args.Contains("--ours"), args.Contains("--no-decoration"));
    case "published-spots":
        // Dev aid: the house spots in a mod folder's zone files (an installed release, or out/), to compare a regenerate with what is published.
        foreach (var (n, spot) in PublishedSpots.Read(args.ElementAtOrDefault(1) ?? outDir).OrderBy(kv => kv.Key))
            Console.WriteLine($"site {n + 1,2} {SiteTable.Sites[n].Town,-16} ({spot.X:0.0}, {spot.Z:0.0}) yaw {spot.Yaw:0.0} {spot.Target}");
        return 0;
    case "trial-floors":
        // 0.7.7 release check: every hall's trial floor measured again on a built package (its .mod and leveldata, without generating anything), with the
        // game's water state of each floor where the game stands the house; --write puts the result in that package's trialfloors.json. Fails when a hall
        // has no dry trial floor (the world's one water level floods a basement: Bad Teeth).
        return TrialFloorWater.Run(args[1], args.Contains("--write"), args.Contains("--fresh"));
    case "hall-map":
        foreach (var line in new HallWalk(GameData.Load(Path.Combine(args[1], GuildQuests.Ids.File))).Map(int.Parse(args[2]) - 1, float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture))) Console.WriteLine(line);
        return 0;
    case "hall-walk":
    {
        // 0.8 release check on a built package: every post and quest board of every hall can be walked to (HallWalk.cs).
        var walk = new HallWalk(GameData.Load(Path.Combine(args[1], GuildQuests.Ids.File)));
        int cut = 0;
        for (int site = 0; site < GuildQuests.Game.Sites.Count; site++)
        {
            var r = walk.Test(site);
            if (!r.Ok) cut++;
            Console.WriteLine($"{(r.Ok ? "PASS" : "FAIL")} hall {site + 1,2} {SiteTable.Sites[site].Town,-16} {r.Spots} spots{(r.Ok ? "" : "; cut off: " + string.Join(", ", r.Cut))}");
        }
        return cut == 0 ? 0 : 1;
    }
    case "trial-walk":
        // 0.5 dev aid: where the examiners are made outside a guild door and which walks the game can path from there (TrialWalk.cs).
        return TrialWalk.Run(outDir, args);
    case "hall-sites":
        if (args.FirstOrDefault(a => a.StartsWith("--yaw=", StringComparison.Ordinal))?[6..].Split(',').Select(int.Parse).ToArray() is { } yw) HallSites.Yaws = (yw[0], yw[1], yw[2]);
        return HallSites.Run(int.Parse(args[1]), double.Parse(args[2]), float.Parse(args[3]), int.Parse(args[4]), args.FirstOrDefault(a => a.StartsWith("--also=", StringComparison.Ordinal))?[7..]);
    case "ground":
    {
        // The height the game stands a building at (its ground), for each x,z given (move_hall.py).
        var gd = GameData.Load();
        foreach (var q in args.Skip(1).Where(q => q.Contains(',') && !q.StartsWith("--")).Select(q => q.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()))
            Console.WriteLine(FormattableString.Invariant($"GROUND {q[0]} {q[1]} {gd.Terrain.BuildingGroundAt(q[0], q[1])}"));
        return 0;
    }
    case "hall-reach":
        return TrialWalk.Reach(args[1], args);
    case "gate-axes":
        return GateAxesProbe.Run(args.Contains("--base"));
    case "gates":
        // 0.4.2: every house against the town gates near it (GateLanes), in the author's order or (--base) the base game; out/plans/*.json for tools/draw_plans.py.
        return GateReport.Run(outDir, args.Contains("--base"), args.FirstOrDefault(a => a.StartsWith("--spots-from="))?[13..], args.Contains("--study"));
    case "doors":
        return Doors.Run(outDir);
    case "spot-report":
        return SpotReport.Run(int.Parse(args[1]), args.FirstOrDefault(a => a.StartsWith("--spots-from="))?[13..], outDir,
            args.FirstOrDefault(a => a.StartsWith("--max-move=")) is { } mm ? float.Parse(mm[11..]) : 1500);
    case "flatspots":
        return FlatSiteScan.Run(args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : 0).FirstOrDefault(v => v > 0),
            args.Skip(2).Select(a => double.TryParse(a, out double v) ? v : 0).FirstOrDefault(v => v > 0) is var radius && radius > 0 ? radius : 3000);
    case "preview-board":
    {
        // The board window as the game would lay it out, from a sample board (0.4): tools/draw_board.py paints the JSON.
        string file = args.Skip(1).FirstOrDefault(a => a.EndsWith(".json")) ?? Path.Combine(outDir, "board-preview.json");
        var size = args.Skip(1).FirstOrDefault(a => a.Contains('x') && !a.EndsWith(".json"))?.Split('x') ?? ["1920", "1080"];
        Assembly.LoadFrom(Path.Combine(gameDir, "MeitouClient.dll"));
        return BoardPreview.Run(root, GameData.KenshiFolder(), file, int.Parse(size[0]), int.Parse(size[1]));
    }
    case "hooks":
        Assembly.LoadFrom(Path.Combine(gameDir, "MeitouClient.dll"));
        return HookCheck.Run(root);
    case "inspect-floors":
    {
        // 0.5: each hall's trial floor as the generator measures it (TrialFloors), from the generated data; a site number limits it to that site.
        int only = args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : 0).FirstOrDefault(v => v > 0);
        var floors = new TrialFloors(GameData.Load(Path.Combine(outDir, GuildQuests.Ids.File), baseGame: true));
        var styles = TrialFloors.StylesFromReport(outDir);
        foreach (var s in SiteTable.Sites.Where(s => only == 0 || s.Number + 1 == only))
        {
            var f = floors.Measure(s.Number, styles.GetValueOrDefault(s.Number), out string? problem);
            Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} {SiteTable.Houses[s.House].VanillaName,-26} " + (f is null ? $"no trial floor: {problem}"
                : $"{f.FloorY / 10:0.0} m up, {f.OpenArea:0} m2 open, {f.Style}; stair foot ({f.StairFoot.X:0}, {f.StairFoot.Y:0}, {f.StairFoot.Z:0}), "
                + $"officiant ({f.Officiant.X:0}, {f.Officiant.Y:0}, {f.Officiant.Z:0}), {f.Arena.Count} arena spots, convention error {floors.ConventionError(s.Number):0.00}"));
        }
        return 0;
    }
    case "inspect-buildings":
    {
        // 0.5 Task 9: the base game's buildings with an interior around a point (x z [radius]) and their floors (TrialFloors.Scan).
        double x = double.Parse(args[1]), z = double.Parse(args[2]), within = args.Length > 3 ? double.Parse(args[3]) : 20000;
        foreach (var line in new TrialFloors(GameData.LoadBaseGame()).Scan(x, z, within)) Console.WriteLine(line);
        return 0;
    }
    case "try-yaws":
    {
        // 0.5 Task 9: a site's house at every facing (15 degree steps): the spot the generator's search would take and whether people walk in.
        var site = SiteTable.Sites[int.Parse(args[1]) - 1];
        var g = GameData.Load();
        var members = new Membership(g);
        var clear = new Clearance(g);
        var paths = new Paths(g);
        var house = GameData.LoadBaseGame().Db.Find(SiteTable.Houses[site.House].Vanilla)!;
        var from = Paths.TownCentre(g, members, site, house);
        Console.WriteLine($"town centre {from}");
        foreach (int yaw in Enumerable.Range(0, 24).Select(i => i * 15 - 180))
        {
            var s = site with { Yaw = yaw };
            var spot = clear.Place(s, (x, z) => members.Of(x, z, house)?.Name.Equals(s.Town, StringComparison.OrdinalIgnoreCase) == true,
                from is { } f ? (x, z) => paths.Test(house.StringId, x, z, s.Yaw, f) : null);
            Console.WriteLine($"yaw {yaw,5}: " + (spot is { } p ? $"({p.X:0}, {p.Z:0}) moved {p.Moved / 10:0} m, in town {p.InTown}, {p.Walk}" : "no clear spot"));
        }
        return 0;
    }
    case "door-facing":
    {
        // 0.5 Task 9: how well a site's house door faces a point (the town centre) at each yaw, house at (x, z): cosine of door-out vs the way to the point.
        var site = SiteTable.Sites[int.Parse(args[1]) - 1];
        double hx = double.Parse(args[2]), hz = double.Parse(args[3]), tx = double.Parse(args[4]), tz = double.Parse(args[5]);
        var v = GameData.LoadBaseGame();
        foreach (int yaw in Enumerable.Range(0, 24).Select(i => i * 15 - 180))
        {
            var ds = new Doors(v).At(SiteTable.Houses[site.House].Vanilla, hx, hz, yaw);
            var to = System.Numerics.Vector2.Normalize(new((float)(tx - hx), (float)(tz - hz)));
            Console.WriteLine($"yaw {yaw,5}: " + string.Join("; ", ds.Select(d => $"door {d.Index} step {d.Step:0} faces {System.Numerics.Vector2.Dot(d.Away, to):0.00}")));
        }
        return 0;
    }
    case "inspect-characters":
    {
        // 0.5 Task 10: the base game's CHARACTER records of a faction (a FACTION string id), optionally only names with a word: weapons, armour, stats.
        var v = GameData.LoadBaseGame();
        string faction = args[1], word = args.Length > 2 ? args[2] : "";
        string Names(Meitou.Data.GameRecord r, string list) => string.Join(", ", r.GetReferences(list).Select(x => $"{v.Db.Find(x.TargetStringId)?.Name ?? x.TargetStringId} [{x.TargetStringId}] {x.Values.Value0}"));
        foreach (var r in v.Db.OfType(RecordTypes.CHARACTER).Where(r => (faction == "*" || r.GetReferences("faction").Any(f => f.TargetStringId == faction))
                     && (word.Length == 0 || r.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).OrderBy(r => r.Name))
            Console.WriteLine($"{r.StringId}\t{r.Name}\tcombat {r.GetInt("combat stats")} unarmed {r.GetInt("unarmed stats")} ranged {r.GetInt("ranged stats")}"
                + $"\n    weapons: {Names(r, "weapons")}\n    clothing: {Names(r, "clothing")}\n    inventory: {Names(r, "inventory")}");
        return 0;
    }
    case "inspect-record":
    {
        // 0.5 Task 10: every field and reference list of base-game records (string ids).
        var v = GameData.LoadBaseGame();
        foreach (string id in args.Skip(1))
        {
            if (v.Db.Find(id) is not { } r) { Console.WriteLine($"{id}: not in the base game"); continue; }
            Console.WriteLine($"== {id} {r.Name} ({r.Type})");
            if (args.Contains("--fields"))
            {
                foreach (var (k, b) in r.Bools.Where(kv => kv.Value)) Console.WriteLine($"  bool {k} = true");
                foreach (var (k, i) in r.Ints.Where(kv => kv.Value != 0)) Console.WriteLine($"  int {k} = {i}");
                foreach (var (k, f) in r.Floats.Where(kv => kv.Value != 0)) Console.WriteLine($"  float {k} = {f}");
                foreach (var (k, f) in r.Filenames.Where(kv => kv.Value.Length > 0)) Console.WriteLine($"  file {k} = {f}");
            }
            foreach (var list in r.ReferenceLists)
                Console.WriteLine($"  {list}: " + string.Join(", ", r.GetReferences(list).Select(x => $"{v.Db.Find(x.TargetStringId)?.Name ?? "?"} [{x.TargetStringId}] {x.Values.Value0}/{x.Values.Value1}/{x.Values.Value2}")));
        }
        return 0;
    }
    case "inspect-heights":
    {
        // 0.5: a hall's counter spots, posts and board by height (house space), against its trial floor.
        var g = GameData.Load(Path.Combine(outDir, GuildQuests.Ids.File), baseGame: true);
        var spots = GuildQuests.Core.TrialFloorSpots.Parse(File.ReadAllText(Path.Combine(outDir, GuildQuests.Core.TrialFloorSpots.File)), out _);
        foreach (int n in args.Skip(1).Select(int.Parse))
        {
            var layout = g.Layouts.Find(g.Db.Find(GuildQuests.Ids.SiteHouses[n - 1])!, SiteTable.LayoutName, exterior: false)!;
            Console.WriteLine($"site {n} trial floor {spots[n - 1].FloorY / 10:0.0} m");
            foreach (var i in layout.Instances.Values.Where(i => !i.IsCleared))
                if (g.Db.Find(i.Target) is { } r && (r.GetBool("is node") || GuildQuests.Ids.IsQuestBoard(r.StringId)))
                    Console.WriteLine($"  {r.Name,-24} type {r.GetInt("node type"),2} at ({i.Position.X:0}, {i.Position.Y / 10:0.0} m, {i.Position.Z:0})");
        }
        return 0;
    }
    case "inspect-nodes":
    {
        var g = GameData.Load(Path.Combine(outDir, GuildQuests.Ids.File));
        var byPlacement = Meitou.Data.World.TownBuildings.Build(g.Db, g.World, g.Layouts, g.Terrain.HeightAt, contents: true);
        foreach (var b in byPlacement.Values.SelectMany(x => x).Where(b => GuildQuests.Game.Sites.NumberOf(b.InstanceId) >= 0).OrderBy(b => GuildQuests.Game.Sites.NumberOf(b.InstanceId)))
        {
            var s = SiteTable.Sites[GuildQuests.Game.Sites.NumberOf(b.InstanceId)];
            Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} {SiteTable.Houses[s.House].VanillaName,-26} nodes: "
                + string.Join(", ", b.Spots.GroupBy(x => x.Kind).OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Count()}")) + $"; seats+furniture {b.SeatCount}");
        }
        foreach (var r in g.Db.OfType(RecordTypes.BUILDING).Where(r => r.GetBool("is node")).OrderBy(r => r.GetInt("node type")).Take(40))
            Console.WriteLine($"node record {r.StringId}\t{r.Name}\ttype {r.GetInt("node type")}");
        return 0;
    }
    case "inspect-rooms":
    {
        // Every base-game room of each guild house shape: counter spots, posts, furniture by build-menu category, functions (for choosing hall rules).
        var v = GameData.LoadBaseGame();
        foreach (var vanillaHouse in SiteTable.Houses.Select(h => h.Vanilla).Distinct())
        {
            var shape = v.Db.Find(vanillaHouse)!;
            Console.WriteLine($"== {shape.Name} ({vanillaHouse})");
            foreach (string name in v.Layouts.Names(shape, false).Distinct())
            {
                var pieces = v.Layouts.Find(shape, name, false)!.Instances.Values.Where(i => !i.IsCleared).Select(i => v.Db.Find(i.Target))
                    .OfType<Meitou.Data.GameRecord>().Where(r => r.Type == RecordTypes.BUILDING).ToList();
                var nodes = pieces.Where(r => r.GetBool("is node")).GroupBy(r => r.GetInt("node type")).Select(g => $"n{g.Key}:{g.Count()}");
                var cats = pieces.Where(r => !r.GetBool("is node")).GroupBy(r => r.GetString("building category")).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}:{g.Count()}");
                Console.WriteLine($"  {name,-20} {string.Join(" ", nodes),-22} {string.Join(" ", cats)}");
            }
        }
        return 0;
    }
    case "inspect-outside":
    {
        // One site's doors as placed (base game), and what the outside decoration found: for tuning OutsidePlacement.
        int n = int.Parse(args[1]) - 1;
        var v = GameData.LoadBaseGame();
        var row = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir, "sites.generated.json"))).RootElement.EnumerateArray()
            .First(e => e.TryGetProperty("x", out _) && e.GetProperty("site").GetInt32() == n + 1);
        double x = row.GetProperty("x").GetDouble(), z = row.GetProperty("z").GetDouble();
        var site = SiteTable.Sites[n];
        string house = SiteTable.Houses[site.House].Vanilla;
        var origin = new OutsidePlacement(v).OriginOf(x, z);
        foreach (var d in new Doors(v).At(house, origin, Fcs.Yaw(site.Yaw)))
            Console.WriteLine($"door {d.Index}: centre ({d.Centre.X - x:0}, {d.Centre.Y - origin.Y:0}, {d.Centre.Z - z:0}) away ({d.Away.X:0.00}, {d.Away.Y:0.00}) half width {d.HalfWidth:0} sill {d.Sill - origin.Y:0} ground {d.Ground - origin.Y:0} step {d.Step:0}");
        var placement = new OutsidePlacement(v) { Log = [] };
        foreach (var t in placement.For(n, house, x, z, site.Yaw, new System.Numerics.Vector2((float)x, (float)z) + new System.Numerics.Vector2(0, 1)))
            Console.WriteLine($"{t.Record}: ({t.At.X - x:0}, {t.At.Y - origin.Y:0}, {t.At.Z - z:0}) yaw {t.Yaw:0} - {t.How}");
        foreach (var line in placement.Log) Console.WriteLine($"refused: {line}");
        foreach (var b in new OutsidePlacement(v).VanillaSpots(house, origin, Fcs.Yaw(site.Yaw), OutsidePlacement.BannerSupport))
            Console.WriteLine($"base-game banner spot: ({b.At.X - x:0}, {b.At.Y - origin.Y:0}, {b.At.Z - z:0}) yaw {b.Yaw:0} - {b.From}");
        if (args.Contains("--bounds"))
            foreach (string id in new[] { "43324-changes_otto.mod", OutsidePlacement.BannerSupport, "3437-otto.mod", "3421-otto.mod" })
                Console.WriteLine($"{id} {v.Db.Find(id)?.Name}: {new OutsidePlacement(v).Bounds(id)}");
        if (args.Contains("--bounds"))
            foreach (var m in Meitou.Data.World.WorldObjectLayout.Building(v.Db, v.Db.Find("43324-changes_otto.mod")!, "b", System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity)
                .Concat(Meitou.Data.World.WorldObjectLayout.Building(v.Db, v.Db.Find("3437-otto.mod")!, "b", System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity)))
                Console.WriteLine($"  part {m.Source.Name} {m.MeshPath}: {v.Footprints.PartBounds(m.MeshPath)} offset {m.Transform.Translation} collision '{m.CollisionPath(false)}'");
        if (args.Contains("--backs"))
            foreach (string part in new[] { OutsidePlacement.BannerSupport, "3421-otto.mod" })
                foreach (var line in new OutsidePlacement(v).Backs(house, x, z, site.Yaw, part)) Console.WriteLine(line);
        if (args.Contains("--sweep")) foreach (var line in new OutsidePlacement(v).Sweep(house, x, z, site.Yaw)) Console.WriteLine(line);
        return 0;
    }
    case "inspect-squads":
        foreach (var r in GameData.Load().Db.OfType(RecordTypes.SQUAD_TEMPLATE)
            .Where(r => new[] { "wander", "adventur", "dust bandit", "mercenary", "nomad" }.Any(w => r.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(r => r.Name).ThenBy(r => r.StringId))
            Console.WriteLine($"{r.StringId}\t{r.Name}");
        return 0;
    case "inspect-members":
    {
        // Dev aid (0.5 real runs): every game type whose members match a name, e.g. inspect-members SaveRequestedFolder (the host's save requests).
        string want = args.ElementAtOrDefault(1) ?? "";
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var file in Directory.GetFiles(gameDir, "Meitou*.dll"))
        {
            Type?[] types;
            try { types = Assembly.LoadFrom(file).GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; } catch { continue; }
            foreach (var t in types.OfType<Type>())
                foreach (var m in t.GetMembers(all).Where(m => m.Name.Contains(want, StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine($"{Path.GetFileName(file)}\t{t.FullName}\t{m.MemberType} {m.Name}" + (m is FieldInfo f ? $" : {f.FieldType.Name}" : m is PropertyInfo pr ? $" : {pr.PropertyType.Name}" : ""));
        }
        return 0;
    }
    default:
        Console.WriteLine("usage: GuildQuestsTools generate [--licence=vanilla] [--skip=<site>:<n>] [--reuse-spots [--place=8,20]] [--spots-from=<published mod folder>] [--without=<mod>] | check | vanilla | halls | paths | doors | gates [--base] [--spots-from=...] [--study] | gate-axes [--base] | flatspots <site> [radius-world-units] | hooks | inspect-floors [site]");
        return 2;
}
