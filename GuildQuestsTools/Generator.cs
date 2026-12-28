using System.Numerics;
using System.Text.Json;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Data.World;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// Writes the mod's data (design §2 "Data") into <c>out/</c>: GuildQuests.mod (records), leveldata/zone.X.Y.zone (one guild house per site) and
/// leveldata/interiors.level (the guild layouts), plus sites.generated.json (where each site ended up and why). Everything is a copy of a BASE-GAME
/// record (2026-11-07): what the data ships never depends on the author's load order, so a player with no other mods gets exactly what the author does.
/// The author's load order (<paramref name="g"/>) is read only where the data must fit around other mods: where each house stands (clear of town mods'
/// buildings, walkable from the town) and the zone files' slot lists (a mod's slot list replaces the earlier layers').
/// </summary>
sealed class Generator(GameData g, GameData vanilla, string outDir, bool vanillaLicence, Dictionary<int, int>? skipSpots = null, bool reuseSpots = false,
    HashSet<int>? placeAgain = null, string? spotsFrom = null, RpgClassesCompat.Plan? rpg = null)
{
    readonly Membership members = new(g), vanillaMembers = new(vanilla);
    const string Player = "204-gamedata.base", Greenlander = "17-gamedata.quack", Scorchlander = "18019-gamedata.base";
    const string ShopTemplate = "50357-rebirth.mod", ShopkeeperCharacter = "50388-rebirth.mod", Mercenary = "1227-gamedata.base",
        MercenaryCaptain = "1289-gamedata.base", MercenaryHeavy = "1292-gamedata.base", NodeGeneral = "1184-gamedata.base", NodeGuardPost = "1186-gamedata.base",
        CampPackage = "98559-rebirth.mod", MercenaryWanderers = "43388-rebirth.mod", NoteItem = "49494-Dialogue.mod", ShelfBuilding = "3470-otto.mod",
        ShelfPart = "3451-otto.mod", BoardMaterial = "651-gamedata.base", NeutralFaction = "1088-gamedata.base";
    const int LicencePriceInData = 800;
    readonly List<FcsRecord> records = [];
    readonly List<object> report = [];
    int instanceCounter = 100001;

    /// <summary>A record of the base game (never the author's load order: a copy of a merged record would carry what the author's mods added to it).</summary>
    GameRecord Need(string id) => vanilla.Db.Find(id) ?? throw new InvalidDataException($"record {id} is not in the base game");

    public void Run()
    {
        Directory.CreateDirectory(Path.Combine(outDir, "leveldata"));
        var placed = PlaceSites();
        ChooseRooms(placed);
        BuildHalls();
        Faction(placed);
        Houses();
        Board();
        Statue();
        Outside();
        WriteArtPlan();
        People();
        WorldActors();
        RankShops();
        Dialogue();
        WriteInteriors();
        WriteZones(placed);
        var towns = TownEdits(placed);
        RpgCompatReport();
        var biomes = BiomeEdits();
        WriteMod([.. records, .. towns, .. biomes]);
        WalkHalls(placed);
        MeasureFloors(placed);
        File.WriteAllText(Path.Combine(outDir, "sites.generated.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"wrote {outDir}: {records.Count + towns.Count + biomes.Count} records ({biomes.Count} biome edits), {placed.Count(p => p.Spot is not null)} houses, sites.generated.json");
    }

    // ---- sites ----

    sealed record Placed(SiteTable.Site Site, (double X, double Z)? Spot, double Moved, List<string> Blockers, string? Town);

    List<Placed> PlaceSites()
    {
        if (reuseSpots) return ReusedSites();
        // 0.4.2: every spot must work in the base game as well as in the author's order (Clearance), and the published spots stay where they are unless
        // they break a rule (--spots-from: the walk-in test answers differently on other Meitou versions, so a full search moves houses nobody asked to move).
        var clear = new Clearance(g, vanilla);
        var paths = new Paths(g);
        var published = spotsFrom is null ? null : PublishedSpots.Read(spotsFrom);
        var list = new List<Placed>();
        foreach (var s in SiteTable.Sites)
        {
            // A site whose house changes shape (0.5: --place=8,20, Shark and Bark) is always searched again: its published spot was checked for the old house.
            if (published?.GetValueOrDefault(s.Number) is { } pub && placeAgain?.Contains(s.Number + 1) != true)
            {
                var house = Need(SiteTable.Houses[s.House].Vanilla);
                var why = clear.Blockers(house.StringId, pub.X, pub.Z, s.Yaw);
                if (why.Count == 0)
                {
                    double moved = Math.Sqrt((pub.X - s.X) * (pub.X - s.X) + (pub.Z - s.Z) * (pub.Z - s.Z));
                    list.Add(new Placed(s, (pub.X, pub.Z), moved, [], members.Of(pub.X, pub.Z, house)?.Name));
                    Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} published spot kept ({pub.X:0}, {pub.Z:0})");
                    continue;
                }
                Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} published spot ({pub.X:0}, {pub.Z:0}) breaks a rule ({why.Count}): {string.Join("; ", why.Take(6))}; searching again from there");
                // 2026-11-12: from the published spot, not the table spot, so a house players know moves as little as it can (the table-spot search
                // moved The Hub's house 150 m into the next map square and Bark's 134 m for a few fences).
                list.Add(PlaceOne(s, clear, paths, moving: true, from: (pub.X, pub.Z)));
                continue;
            }
            list.Add(PlaceOne(s, clear, paths, moving: published is not null));
        }
        return list;
    }

    Paths? basePaths;
    Doors? doors;

    /// <summary>
    /// One site's spot: the clearance search from its table position, with the walk-in path test. <paramref name="moving"/> (0.4.2, a published house that
    /// moves): the walk-in test must pass in the base game too, and spots whose door opens onto the ground are tried first.
    /// </summary>
    Placed PlaceOne(SiteTable.Site s, Clearance clear, Paths paths, bool moving = false, (double X, double Z)? from = null)
    {
        // The search centre: the table spot, or (a published house that breaks a rule) the spot it stands on now.
        var centre = from is { } c ? s with { X = c.X, Z = c.Z } : s;
        var skips = skipSpots ?? [];
        var house = Need(SiteTable.Houses[s.House].Vanilla);
        bool InMeantTown(double x, double z) => members.Of(x, z, house)?.Name.Equals(s.Town, StringComparison.OrdinalIgnoreCase) == true;
        var townFrom = Paths.TownCentre(g, members, s, house);
        // --skip=<site>:<n> passes over the first n spots the path test accepts (the test is optimistic: interiors are not joined as the game
        // joins them, so the game itself has the last word; see guild-quests-plan.md, Task 21).
        int skip = skips.TryGetValue(s.Number + 1, out int k) ? k : 0;
        var baseFrom = moving ? Paths.TownCentre(vanilla, vanillaMembers, s, house) : null;
        Paths.Result Walk(double x, double z, Vector2 f)
        {
            var r = paths.Test(house.StringId, x, z, s.Yaw, f);
            if (!r.Ok || baseFrom is not { } bf) return r;
            var b = (basePaths ??= new Paths(vanilla)).Test(house.StringId, x, z, s.Yaw, bf);
            return b.Ok ? r with { Why = r.Why + "; base game: " + b.Why } : b with { Why = "base game: " + b.Why };
        }
        var spot = clear.Place(centre, InMeantTown, townFrom is { } f ? (x, z) => Walk(x, z, f) : null, skip,
            moving ? (x, z) => (doors ??= new Doors(g)).Problem(house.StringId, x, z, s.Yaw) is null : null, nearestFirst: from is not null);
        string? town = spot is { } v ? members.Of(v.X, v.Z, house)?.Name : null;
        var p = new Placed(s, spot is { } w ? (w.X, w.Z) : null, spot?.Moved ?? -1, spot?.Blockers ?? clear.Blockers(house.StringId, centre.X, centre.Z, s.Yaw), town);
        Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} {(p.Spot is null ? "DROPPED (no clear spot within 150 m)" : p.Moved > 0 ? $"moved {p.Moved / 10:0} m" : "clear")}"
            + (p.Spot is not null && spot?.InTown == false ? $"; the game puts it in {town ?? "no town"}" : "")
            + (p.Blockers.Count > 0 ? $"; in the way: {string.Join(", ", p.Blockers.Take(3))}" : "")
            + (spot is { } sw ? $"; {(townFrom is null ? "walk-in not tested (town centre not found)" : sw.Walk)}" : ""));
        return p;
    }

    /// <summary>
    /// The spots the last full run chose (<c>--reuse-spots</c>, a development shortcut: the spot search with its path tests takes about 3 minutes): each
    /// site's x / z / moved / blockers from <c>out/sites.generated.json</c>; the town is asked again. Only valid while the load order and the site table
    /// are unchanged; the final run of any change is a full one. <c>--place=8,20</c> (0.5, with it): those sites (1-based) are placed again by the full
    /// search (a new house there), every other keeps its spot.
    /// </summary>
    List<Placed> ReusedSites()
    {
        string report = Path.Combine(outDir, "sites.generated.json");
        if (!File.Exists(report)) throw new InvalidDataException($"--reuse-spots: {report} not found (run a full generate first)");
        var rows = JsonDocument.Parse(File.ReadAllText(report)).RootElement.EnumerateArray()
            .Where(e => e.TryGetProperty("x", out _) && e.TryGetProperty("site", out _)).ToDictionary(e => e.GetProperty("site").GetInt32() - 1);
        var list = new List<Placed>();
        Clearance? clear = null;
        Paths? paths = null;
        foreach (var s in SiteTable.Sites)
        {
            if (placeAgain?.Contains(s.Number + 1) == true) { list.Add(PlaceOne(s, clear ??= new Clearance(g, vanilla), paths ??= new Paths(g))); continue; }
            if (!rows.TryGetValue(s.Number, out var e)) { list.Add(new Placed(s, null, -1, ["(dropped in the last full run)"], null)); continue; }
            double x = e.GetProperty("x").GetDouble(), z = e.GetProperty("z").GetDouble();
            var blockers = e.TryGetProperty("blockers", out var bl) ? bl.EnumerateArray().Select(b => b.GetString() ?? "").ToList() : [];
            list.Add(new Placed(s, (x, z), e.GetProperty("moved_m").GetDouble() * 10, blockers, members.Of(x, z, Need(SiteTable.Houses[s.House].Vanilla))?.Name));
            Console.WriteLine($"site {s.Number + 1,2} {s.Town,-16} reused spot ({x:0}, {z:0})");
        }
        return list;
    }

    // ---- halls ----

    /// <summary>Each site's theme and starting room (2026-11-07; <see cref="HallRooms"/>, <see cref="HallPlans.AssignRooms"/>).</summary>
    readonly Dictionary<int, HallTheme> themes = [];
    readonly Dictionary<int, string> rooms = [];

    /// <summary>A house shape: the first row of <see cref="SiteTable.Houses"/> with the same vanilla building (the Swamp Shack has two rows).</summary>
    static int ShapeOf(SiteTable.Site s) => Array.FindIndex(SiteTable.Houses, h => h.Vanilla == SiteTable.Houses[s.House].Vanilla);

    void ChooseRooms(List<Placed> placed)
    {
        var lister = new HallRooms(vanilla);
        var candidates = SiteTable.Sites.Select(ShapeOf).Distinct().ToDictionary(shape => shape, shape => lister.Of(Need(SiteTable.Houses[shape].Vanilla)));
        foreach (var p in placed)
            themes[p.Site.Number] = p.Spot is { } at ? HallRooms.ThemeAt(vanilla, vanillaMembers, at.X, at.Z, Need(SiteTable.Houses[p.Site.House].Vanilla)) : HallTheme.Frontier;
        foreach (var (site, room) in HallPlans.AssignRooms(placed.Select(p => (p.Site.Number, ShapeOf(p.Site), themes[p.Site.Number])), candidates))
            rooms[site] = room;
        foreach (var s in SiteTable.Sites)
        {
            Console.WriteLine($"hall {s.Number + 1,2} {s.Town,-16} {SiteTable.Houses[s.House].VanillaName,-26} {themes[s.Number],-9} starts from \"{rooms[s.Number]}\""
                + $" (of {string.Join(", ", candidates[ShapeOf(s)])})");
            report.Add(new { hall = s.Number + 1, town = s.Town, theme = themes[s.Number].ToString(), room = rooms[s.Number], rooms = candidates[ShapeOf(s)] });
        }
    }

    /// <summary>Each site's built hall (<see cref="HallBuilder"/>).</summary>
    readonly Dictionary<int, HallBuilder.Hall> halls = [];

    /// <summary>
    /// Builds the 20 halls. The statue goes to the rich hall whose starting room holds the most furniture (one statue in the land); every hall must
    /// end up with its own signature (two equal ones would look the same).
    /// </summary>
    void BuildHalls()
    {
        builder = new HallBuilder(vanilla, new HallRooms(vanilla));
        statueSite = SiteTable.Sites.Where(s => themes[s.Number] == HallTheme.Rich)
            .OrderByDescending(s => RoomOf(s).Instances.Count).ThenBy(s => s.Number).Select(s => s.Number).DefaultIfEmpty(-1).First();
        foreach (var s in SiteTable.Sites)
        {
            var hall = builder.Build(s, rooms[s.Number], themes[s.Number], withStatue: s.Number == statueSite);
            halls[s.Number] = hall;
            string Names(IReadOnlyDictionary<string, int> d) =>
                string.Join(", ", d.Where(a => a.Value > 0).Select(a => $"{a.Value} {(a.Key == Ids.GuildStatue ? "statue" : Need(a.Key).Name)}"));
            Console.WriteLine($"hall {s.Number + 1,2} {s.Town,-16} {hall.Pieces.Count} pieces: {hall.Removed} removed; added {Names(hall.Added)}; swapped in {Names(hall.Swapped)};"
                + $" {hall.Stock} stock containers, {hall.Posts} posts, {hall.Signature}");
            report.Add(new { hall = s.Number + 1, pieces = hall.Pieces.Count, removed = hall.Removed, added = hall.Added.ToDictionary(a => a.Key, a => a.Value),
                swapped = hall.Swapped.ToDictionary(a => a.Key, a => a.Value), stock = hall.Stock, posts = hall.Posts, signature = hall.Signature });
        }
        var twins = halls.Values.GroupBy(h => h.Signature).Where(g => g.Count() > 1).Select(g => string.Join(" and ", g.Select(h => h.Site + 1))).ToList();
        if (twins.Count > 0) throw new InvalidDataException($"halls that would look the same: {string.Join("; ", twins)}");
    }

    HallBuilder? builder;
    int statueSite = -1;

    /// <summary>
    /// The walk test (<see cref="HallWalk"/>) on the written data: a hall whose counter, posts or board nobody can reach from the door gets half as many
    /// added pieces, and the data is written again, until every hall passes or has none added (then what is cut off was cut off in its base-game room:
    /// reported, accepted). A hall that, with nothing added, has exactly the cut-offs it had with everything added gets its pieces back: they were not
    /// the cause (confirmed by one more test).
    /// </summary>
    void WalkHalls(List<Placed> placed)
    {
        var walks = new Dictionary<int, HallWalk.Result>();
        var firstCut = new Dictionary<int, HashSet<string>>();
        for (int pass = 1; ; pass++)
        {
            var walk = new HallWalk(GameData.Load(Path.Combine(outDir, Ids.File), baseGame: true));
            var failing = new List<int>();
            foreach (var p in placed.Where(p => p.Spot is not null))
            {
                int n = p.Site.Number;
                walks[n] = walk.Test(n);
                if (pass == 1) firstCut[n] = [.. walks[n].Cut];
                if (!walks[n].Ok && PiecesPlaced(halls[n]) > 0) failing.Add(n);
            }
            Console.WriteLine($"walk test, pass {pass}: {walks.Values.Count(w => w.Ok)} of {walks.Count} halls reach every post, the counter and the board"
                + (failing.Count > 0 ? $"; fewer pieces for {string.Join(", ", failing.Select(n => SiteTable.Sites[n].Town))}" : ""));
            if (failing.Count == 0 || pass == 6) break;
            foreach (int n in failing)
            {
                var s = SiteTable.Sites[n];
                int limit = PiecesPlaced(halls[n]) / 2;
                halls[n] = builder!.Build(s, rooms[n], themes[n], withStatue: n == statueSite, limit: limit);
                Console.WriteLine($"  hall {n + 1,2} {s.Town,-16} cut off: {string.Join("; ", walks[n].Cut)}; now {limit} added, {halls[n].Signature}");
            }
            WriteInteriors();
        }
        // Cut-offs proven to be the base-game room's own: they remain with nothing added.
        var inRoom = walks.Where(w => !w.Value.Ok && PiecesPlaced(halls[w.Key]) == 0).Select(w => w.Key).ToHashSet();
        var innocent = walks.Where(w => !w.Value.Ok && PiecesPlaced(halls[w.Key]) == 0 && firstCut[w.Key].SetEquals(w.Value.Cut)).Select(w => w.Key).ToList();
        if (innocent.Count > 0)
        {
            var bare = innocent.ToDictionary(n => n, n => halls[n]);
            foreach (int n in innocent) halls[n] = builder!.Build(SiteTable.Sites[n], rooms[n], themes[n], withStatue: n == statueSite);
            WriteInteriors();
            var check = new HallWalk(GameData.Load(Path.Combine(outDir, Ids.File), baseGame: true));
            bool rewrite = false;
            foreach (int n in innocent)
            {
                var again = check.Test(n);
                bool same = firstCut[n].SetEquals(again.Cut);
                Console.WriteLine($"  hall {n + 1,2} {SiteTable.Sites[n].Town,-16} its pieces did not cut anything off: {(same ? "given back" : "not given back (the test disagrees)")}");
                if (same) walks[n] = again; else { halls[n] = bare[n]; rewrite = true; }
            }
            if (rewrite) WriteInteriors();
        }
        foreach (var (n, w) in walks.OrderBy(x => x.Key))
        {
            if (!w.Ok) Console.WriteLine($"  hall {n + 1,2} {SiteTable.Sites[n].Town,-16} cut off in its base-game room too (accepted): {string.Join("; ", w.Cut)}");
            report.Add(new { walk = n + 1, spots = w.Spots, cut = w.Cut, cut_in_room = inRoom.Contains(n), placed = PiecesPlaced(halls[n]), signature = halls[n].Signature });
        }
    }

    /// <summary>
    /// 0.5: each hall's trial floor, measured on its final walking mesh (after the walk test: the halls' pieces cut the mesh), written to
    /// out/trialfloors.json. A hall without a trial floor stops the run (every house is two storeys since Shark and Bark became Storm Houses).
    /// </summary>
    void MeasureFloors(List<Placed> placed)
    {
        var floors = new TrialFloors(GameData.Load(Path.Combine(outDir, Ids.File), baseGame: true));
        var measured = new List<TrialFloors.Measured>();
        var bad = new List<string>();
        foreach (var p in placed.Where(p => p.Spot is not null))
        {
            int n = p.Site.Number;
            var f = floors.Measure(n, Ladder.StyleOf(themes[n]), out string? problem);
            Console.WriteLine($"trial floor {n + 1,2} {p.Site.Town,-16} " + (f is null ? $"NONE: {problem}"
                : $"{f.FloorY / 10:0.0} m up, {f.OpenArea:0} m2 open, {f.Style} examiners, stair foot ({f.StairFoot.X:0}, {f.StairFoot.Y:0}, {f.StairFoot.Z:0})"));
            report.Add(new { trialfloor = n + 1, height_m = f is null ? (double?)null : Math.Round(f.FloorY / 10, 1), open_m2 = f?.OpenArea, style = f?.Style.ToString(), problem });
            if (f is not null) measured.Add(f);
            else bad.Add($"{n + 1} {p.Site.Town} ({problem})");
        }
        TrialFloors.Write(outDir, measured);
        if (bad.Count > 0) throw new InvalidDataException($"halls without a trial floor: {string.Join("; ", bad)}");
        // The stair warden turns back whoever is not a fighter at the trial floor's height, so the receptionist must not stand there: a counter spot on
        // or above the trial floor goes when the hall keeps one below (spots have no collision, so the walking mesh and the floors measured stay the same).
        bool rewrite = false;
        foreach (var f in measured)
        {
            var hall = halls[f.Site];
            bool Counter(HallBuilder.Piece p) => vanilla.Db.Find(p.Record) is { } r && r.GetBool("is node") && r.GetInt("node type") == 0;
            var high = hall.Pieces.Where(p => Counter(p) && p.At.Y >= f.FloorY - TrialFloor.Margin).ToList();
            if (high.Count == 0 || hall.Pieces.Count(p => Counter(p) && p.At.Y < f.FloorY - TrialFloor.Margin) == 0) continue;
            halls[f.Site] = hall with { Pieces = [.. hall.Pieces.Where(p => !high.Contains(p))] };
            Console.WriteLine($"  hall {f.Site + 1,2} {SiteTable.Sites[f.Site].Town,-16} {high.Count} counter spot(s) on the trial floor left out (the receptionist stays downstairs)");
            report.Add(new { counters_left_out = f.Site + 1, count = high.Count });
            rewrite = true;
        }
        if (rewrite) WriteInteriors();
    }

    static int PiecesPlaced(HallBuilder.Hall h) => h.Added.Values.Sum() + h.Swapped.Values.Sum();

    /// <summary>The site's starting room record (base game).</summary>
    GameRecord RoomOf(SiteTable.Site s) => vanilla.Layouts.Find(Need(SiteTable.Houses[s.House].Vanilla), rooms[s.Number], exterior: false)
        ?? throw new InvalidDataException($"room '{rooms[s.Number]}' of {SiteTable.Houses[s.House].Vanilla} is not in the base game");

    // ---- records ----

    /// <summary>
    /// How every faction of ours stands with the player and with each other (2026-11-07): the guild houses are friends of the player and of each other,
    /// at war with the rival adventurers; the robbers are neutral to the player (they demand money first), side with the rivals and are disliked by the
    /// guild, but not so much that its guards start a brawl when robbers walk through a town (hostile is -30 and below).
    /// </summary>
    static (string Target, int V0, int V1, int V2)[] GuildRelations() =>
        [(Player, 40, 0, 0), (Ids.FactionGuild, 100, 0, 0), .. Ids.GuildFactions.Select(x => (x, 100, 0, 0)), (Ids.FactionRivals, -80, 0, 0), (Ids.FactionRobbers, -20, 0, 0)];

    void Faction(List<Placed> placed)
    {
        var f = Fcs.Copy(Need(NeutralFaction), Ids.FactionGuild, "Adventurers Guild");
        f.References.Clear();
        f.Ints["default relation"] = 0;
        f.Bools["offers bounties"] = false;
        f.Set("relations", GuildRelations());
        f.Set("races", (Greenlander, 100, 0, 0), (Scorchlander, 100, 0, 0));
        records.Add(f);

        int[] colors = GuildColors;
        for (int i = 0; i < Ids.GuildFactions.Length; i++)
        {
            // The name the player sees on a guild member: the guild's town, as the board names it (the town the game puts the house in, else the
            // nearest real town), so members of different houses read as one guild in different places.
            var site = placed.Find(p => p.Site.Number == i);
            string town = site is { Spot: { } at } ? vanillaMembers.DisplayName(at.X, at.Z, Need(SiteTable.Houses[site.Site.House].Vanilla), site.Site.Town) : SiteTable.Sites[i].Town;
            var uniform = Fcs.Copy(Need(NeutralFaction), Ids.GuildFactions[i], $"Adventurers Guild of {town}");
            uniform.References.Clear();
            uniform.Ints["default relation"] = 0;
            // 0.6.2: the uniform colours as the game reads them, a `color` reference to a COLOR_DATA record of ours (`color 1` the guild's colour, `color 2`
            // a darker shade of it, as the base game's schemes pair two). 0.2 to 0.6.1 wrote an int `color` here, which nothing reads.
            uniform.Ints.Remove("color");
            var scheme = Fcs.New(RecordTypes.COLOR_DATA, Ids.GuildColours[i], $"Adventurers Guild of {town}");
            scheme.Ints["color 1"] = colors[i];
            scheme.Ints["color 2"] = Darker(colors[i]);
            records.Add(scheme);
            uniform.Set("color", (Ids.GuildColours[i], 0, 100, 0));
            uniform.Bools["offers bounties"] = false;
            uniform.Set("relations", GuildRelations());
            uniform.Set("races", (Greenlander, 100, 0, 0), (Scorchlander, 100, 0, 0));
            records.Add(uniform);
        }

        foreach (var (id, name, relation) in new[]
        {
            (Ids.FactionWanderers, "Wandering Adventurers", 40), (Ids.FactionRivals, "Rival Adventurers", -60),
            (Ids.FactionExaminers, "Guild Examiners", 0), (Ids.FactionRobbers, "Adventurer Robbers", 0),
        })
        {
            var actor = Fcs.Copy(Need(NeutralFaction), id, name);
            actor.References.Clear();
            actor.Ints["default relation"] = 0;
            actor.Bools["offers bounties"] = false;
            if (id == Ids.FactionRivals)
                actor.Set("relations", [(Player, relation, 0, 0), (Ids.FactionGuild, -80, 0, 0), .. Ids.GuildFactions.Select(x => (x, -80, 0, 0)), (Ids.FactionRobbers, 60, 0, 0)]);
            else if (id == Ids.FactionRobbers)
                actor.Set("relations", [(Player, relation, 0, 0), (Ids.FactionGuild, -20, 0, 0), .. Ids.GuildFactions.Select(x => (x, -20, 0, 0)), (Ids.FactionRivals, 60, 0, 0)]);
            else actor.Set("relations", (Player, relation, 0, 0));
            actor.Set("races", (Greenlander, 100, 0, 0), (Scorchlander, 100, 0, 0));
            records.Add(actor);
        }
    }

    /// <summary>
    /// The guild houses (2026-11-07): one record per site, a copy of its house type, so each guild has its own interior (<see cref="WriteInteriors"/>);
    /// and 0.2's nine shared records, still defined (older staff templates name them) but placed nowhere.
    /// </summary>
    /// <summary>
    /// Each guild's colour (index = site): its uniforms (COLOR_DATA of its faction), its banner cloth and its board's trim. A general palette, never keyed to
    /// a town; each guild one stable, distinct colour. 2026-11-07: site 19 was a second mid blue (#527FBD, next to site 2's #3F80C4 the banners could not be
    /// told apart): charcoal now.
    /// </summary>
    /// <summary>A guild scheme's second colour: its first at 55 % brightness (0xRRGGBB, as the game reads COLOR_DATA's <c>color 1</c> / <c>color 2</c>).</summary>
    internal static int Darker(int rgb) => (int)((rgb >> 16 & 0xFF) * 0.55) << 16 | (int)((rgb >> 8 & 0xFF) * 0.55) << 8 | (int)((rgb & 0xFF) * 0.55);

    internal static readonly int[] GuildColors = [0xC84C43, 0x3F80C4, 0x55A36B, 0xD49A32, 0x9B68B5, 0x3BA7A0, 0xD56D91, 0x788B43, 0xC56F35, 0x6275C8,
        0x9A5148, 0x4D9B87, 0xA782C4, 0xB2A13B, 0x4977A0, 0xC15C57, 0x6E9A45, 0xB4774E, 0x4A4A4A, 0x8D638D];

    void Houses()
    {
        foreach (var h in SiteTable.Houses) records.Add(House(h.Vanilla, h.Id));
        foreach (var s in SiteTable.Sites) records.Add(House(SiteTable.Houses[s.House].Vanilla, Ids.SiteHouses[s.Number]));
    }

    FcsRecord House(string vanillaHouse, string id)
    {
        var r = Fcs.Copy(Need(vanillaHouse), id, "Adventurers Guild");
        r.References.Remove("shares interiors with");      // else a vanilla squad needing a shared vanilla layout could claim the guild house
        r.Strings["Description"] = "The Adventurers Guild: a receptionist, a licence, a quest board and supplies.";
        r.Bools["creates player town"] = false;
        return r;
    }

    /// <summary>The quest boards: 0.2's shared one (kept, placed nowhere) and one per guild (2026-11-07), each with its own part.</summary>
    void Board()
    {
        AddBoard(Ids.QuestBoard, Ids.QuestBoardPart);
        for (int i = 0; i < Ids.SiteBoards.Length; i++) AddBoard(Ids.SiteBoards[i], Ids.SiteBoardParts[i], i);
    }

    /// <summary>Our art (tools/make_art.py, shipped in the mod's art folder): models and textures are found by their file name in every enabled mod folder,
    /// so the path is only a label.</summary>
    static string Art(string file) => $@".\mods\GuildQuests\art\{file}";

    /// <summary>The shine of our art: the game reads the texture's alpha x this as gloss (default 1); our textures have no gloss in their alpha, so a
    /// low value, near the base game's own (its banner and atlas alphas average 0.06 to 0.21).</summary>
    const float SpecularMult = 0.15f;

    const string VanillaBanner = "43324-changes_otto.mod", VanillaBannerSupport = "43317-changes_otto.mod", VanillaBannerCloth = "43321-changes_otto.mod",
        VanillaBannerMaterial = "43315-changes_otto.mod", VanillaSign = "3443-otto.mod", VanillaSignSupport = "3421-otto.mod", VanillaSignPanel = "3419-otto.mod";

    /// <summary>
    /// BUILDING <c>path mode</c> of our outside decoration: 0, IGNORE (2026-11-10). The base game's banner and sign are obstacles (2): a banner hung on the
    /// wall beside a door cut the street in front of it out of the walking mesh, so the door joined nothing and nobody could walk into 19 of the 20 guild
    /// houses (GuildQuestsTools trial-walk and paths --ours, on the game's own pipeline). On a wall above the street they block nobody; ignored, they are
    /// drawn as before and only leave the walking mesh alone.
    /// </summary>
    internal const int DecorationPathMode = 0;

    /// <summary>
    /// The outside of each guild house (2026-11-07): a banner per guild (the base game's banner bracket with a cloth of ours in the guild's colour) and one
    /// GUILD sign (the base game's sign bracket with a panel of ours). Placed by the zone files beside each house (<see cref="WriteZones"/>).
    /// </summary>
    void Outside()
    {
        for (int i = 0; i < Ids.SiteBanners.Length; i++)
        {
            var material = Fcs.Copy(Need(VanillaBannerMaterial), Ids.SiteBannerMaterials[i], $"guild banner {i + 1:00}");
            material.Filenames["texture map"] = Art($"gq_guild_banner_{i + 1:00}.dds");   // the base game's banner normal map stays: it cuts the cloth's edge
            material.Floats["specular mult"] = SpecularMult;
            records.Add(material);
            var cloth = Fcs.Copy(Need(VanillaBannerCloth), Ids.SiteBannerParts[i], $"guild banner cloth {i + 1:00}");
            cloth.Set("material", (Ids.SiteBannerMaterials[i], 0, 0, 0));
            records.Add(cloth);
            var banner = Fcs.Copy(Need(VanillaBanner), Ids.SiteBanners[i], "Adventurers Guild banner");
            banner.Set("parts", (VanillaBannerSupport, 0, 100, 0), (Ids.SiteBannerParts[i], 0, 100, 0));
            banner.Bools["creates player town"] = false;
            banner.Ints["path mode"] = DecorationPathMode;
            records.Add(banner);
        }
        var signMaterial = Fcs.Copy(Need(Need(VanillaSignPanel).GetReferences("material")[0].TargetStringId), Ids.GuildSignMaterial, "guild sign");
        signMaterial.Filenames["texture map"] = Art("gq_guild_sign.dds");
        signMaterial.Filenames.Remove("normal map");      // the panel's texture coordinates are new: the base game's normal map would not line up
        signMaterial.Floats["specular mult"] = SpecularMult;
        records.Add(signMaterial);
        var panel = Fcs.Copy(Need(VanillaSignPanel), Ids.GuildSignPart, "guild sign panel");
        panel.Filenames["phs or mesh"] = Art("gq_guild_sign.mesh");
        panel.Set("material", (Ids.GuildSignMaterial, 0, 0, 0));
        records.Add(panel);
        var sign = Fcs.Copy(Need(VanillaSign), Ids.GuildSign, "Adventurers Guild sign");
        sign.Set("parts", (Ids.GuildSignPart, 0, 100, 0), (VanillaSignSupport, 0, 100, 0));
        sign.Bools["creates player town"] = false;
        sign.Ints["path mode"] = DecorationPathMode;
        records.Add(sign);
    }

    /// <summary>What tools/make_art.py paints: each guild's colour (out/art-plan.json).</summary>
    void WriteArtPlan()
    {
        var plan = new { guilds = SiteTable.Sites.Select(s => new { site = s.Number + 1, color = $"#{GuildColors[s.Number]:X6}" }) };
        File.WriteAllText(Path.Combine(outDir, "art-plan.json"), JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
    }

    void AddBoard(string id, string partId, int site = -1)
    {
        var part = Fcs.Copy(Need(ShelfPart), partId, "guild quest board part");
        // A guild's own board (2026-11-07): the base game's unused board model with its texture coordinates rewritten for our picture (tools/make_art.py:
        // the face on the top half, the frame on the bottom half) and a material of its own: the bounty poster face in the guild's colour, glowing softly
        // in the evening. The old shared board keeps the plain grey board.
        bool own = site >= 0;
        part.Filenames["phs or mesh"] = own ? Art("gq_quest_board.mesh") : @".\data\buildings\furniture\guild_board.mesh";
        part.Filenames["xml collision"] = @".\data\buildings\furniture\displayboard.xml";
        part.Set("material", (own ? Ids.SiteBoardMaterials[site] : BoardMaterial, 0, 0, 0));
        records.Add(part);
        if (own)
        {
            var material = Fcs.Copy(Need(BoardMaterial), Ids.SiteBoardMaterials[site], $"guild quest board {site + 1:00}");
            material.Filenames["texture map"] = Art($"gq_quest_board_{site + 1:00}.dds");
            material.Filenames["normal map"] = Art("gq_quest_board_n.dds");     // flat normals; its alpha is the glow (posters, the QUESTS plate)
            material.Ints["material type"] = 4;                                 // emissive: albedo x normal-map alpha, while the house's lamps burn
            material.Floats["specular mult"] = SpecularMult;
            records.Add(material);
        }
        var board = Fcs.Copy(Need(ShelfBuilding), id, "Quest Board");
        board.Set("parts", (partId, 0, 100, 0));
        board.Strings["Description"] = "The guild's quest board: click it to see the quests, or ask the receptionist.";
        // A plain board (2026-11-07): a 1 x 1 unlocked container, so the game's own pick finds it (the board click), with no function, so it is no longer
        // the guild shop's stock box (function 13 put the shop's goods in it, lootable) and has no lock to pick. "is sign": the game tints it yellow while
        // Alt is held, like a shop sign.
        board.Bools["has inventory"] = true;
        board.Ints["storage size width"] = 1;
        board.Ints["storage size height"] = 1;
        board.Bools["has lock"] = false;
        board.References.Remove("functionality");
        board.Bools["is sign"] = true;
        records.Add(board);
    }

    /// <summary>The statue of the largest rich hall (2026-11-07): the Emperor Statue made small enough for a room (8.4 m tall in the base game).</summary>
    void Statue()
    {
        var statue = Fcs.Copy(Need(HallBuilder.VanillaStatue), Ids.GuildStatue, "Statue of the Emperor");
        float scale = statue.Floats.TryGetValue("scale", out float sc) && sc > 0 ? sc : 1;
        statue.Floats["scale"] = scale * HallBuilder.StatueScale;
        statue.Bools["is interior furniture"] = true;
        statue.Bools["is feature"] = false;
        records.Add(statue);
    }

    void People()
    {
        var licence = Fcs.Copy(Need(NoteItem), Ids.Licence, "Adventurer Licence");
        licence.Ints["value"] = LicencePriceInData;
        licence.Strings["description"] = "An Adventurers Guild licence. Whoever carries it may take quests from any guild board.";
        records.Add(licence);

        var receptionist = Fcs.Copy(Need(ShopkeeperCharacter), Ids.Receptionist, "Guild Receptionist");
        receptionist.Set("faction", (Ids.FactionGuild, 0, 0, 0));
        receptionist.Set("race", (Greenlander, 100, 0, 0), (Scorchlander, 60, 0, 0));
        receptionist.Set("dialogue", (Ids.DialogueReceptionist, 0, 0, 0));
        receptionist.References.Remove("dialogue package");
        receptionist.Ints["wages"] = 0;                       // a daily wage would overwrite the shop's purse (TradeSystem.cs:224)
        records.Add(receptionist);
        // Every waged member sets the squad's purse to its wage each day (TradeSystem.PayWages: any member, the last one wins), so the guards and the Elite,
        // copied from waged mercenaries (2000), kept the guild shop at 2000 cats however big its stock: no one in a guild house draws a wage.
        foreach (var (id, from, name) in new[]
        {
            (Ids.Guard, Mercenary, "Guild Guard"), (Ids.Elite, MercenaryCaptain, "Guild Elite"),
            (Ids.Adventurer, Mercenary, "Guild Adventurer"), (Ids.Veteran, MercenaryHeavy, "Guild Veteran"),
        })
        {
            var c = Fcs.Copy(Need(from), id, name);
            c.Set("faction", (Ids.FactionGuild, 0, 0, 0));
            c.Set("race", (Greenlander, 100, 0, 0), (Scorchlander, 100, 0, 0));
            c.Ints["wages"] = 0;
            c.References.Remove("dialogue package");        // the mercenary guild's hiring talk is not theirs
            c.Set("dialogue", (Ids.DialogueMember, 0, 0, 0));
            records.Add(c);
        }

        var squad = Fcs.Copy(Need(ShopTemplate), Ids.SquadStaff, "Adventurers Guild staff");
        squad.Set("faction", (Ids.FactionGuild, 0, 0, 0));
        SetStaff(squad, GuildQuests.Core.StaffPlan.Shared);
        squad.References.Remove("dialog leader");              // the receptionist's own dialogue answers her talks
        squad.Set("building", [.. Ids.SiteHouses.Select(h => (h, 0, 0, 0))]);
        squad.Strings["layout interior"] = SiteTable.LayoutName;  // housed only where a guild layout is offered: a guild house
        squad.Strings["layout exterior"] = "";
        squad.Strings["building name"] = "Adventurers Guild";
        squad.Bools["regenerates"] = true;
        records.Add(squad);
        foreach (var site in SiteTable.Sites)
        {
            var guild = Fcs.Copy(Need(ShopTemplate), Ids.GuildStaff[site.Number], $"Adventurers Guild staff {site.Number + 1:00}");
            int posts = PostsOf(site);
            var plan = GuildQuests.Core.StaffPlan.For(posts);
            SetStaff(guild, plan);
            report.Add(new { site = site.Number + 1, town = site.Town, posts, staff = plan.Total, plan.Guards, plan.Elite, plan.Adventurers, plan.Veterans });
            guild.References.Remove("dialog leader");
            guild.Strings["layout interior"] = SiteTable.LayoutName;
            guild.Strings["layout exterior"] = "";
            guild.Strings["building name"] = "Adventurers Guild";
            guild.Bools["regenerates"] = true;
            guild.Set("faction", (Ids.GuildFactions[site.Number], 0, 0, 0));
            guild.Set("building", (Ids.SiteHouses[site.Number], 0, 0, 0));
            records.Add(guild);
        }
    }

    /// <summary>
    /// A staff template's people (2026-11-07): the receptionist leads; guards, adventurers and the veteran are the "squad" role, which the shop package
    /// (Shop-24hr) gives "Static guard - building", so they stand at the house's posts; the Elite are "squad2" as before. Exact counts (never multiplied by
    /// the squad size setting), so the mod can tell an older, smaller staff from this one.
    /// </summary>
    static void SetStaff(FcsRecord t, GuildQuests.Core.StaffPlan plan)
    {
        t.Set("leader", (Ids.Receptionist, 1, 0, 0));
        var squad = new List<(string, int, int, int)> { (Ids.Guard, plan.Guards, plan.Guards, 0) };
        if (plan.Adventurers > 0) squad.Add((Ids.Adventurer, plan.Adventurers, plan.Adventurers, 0));
        if (plan.Veterans > 0) squad.Add((Ids.Veteran, plan.Veterans, plan.Veterans, 0));
        t.Set("squad", [.. squad]);
        t.Set("squad2", (Ids.Elite, plan.Elite, plan.Elite, 0));
        t.Bools["dont multiply"] = true;
    }

    /// <summary>The standing posts of a guild hall: the guard and general nodes it keeps from its starting room (all of them).</summary>
    int PostsOf(SiteTable.Site s) => halls[s.Number].Posts;

    void WorldActors()
    {
        var wanderers = Fcs.Copy(Need("43388-rebirth.mod"), Ids.SquadWanderers, "Wandering Adventurers");
        wanderers.Set("faction", (Ids.FactionWanderers, 0, 0, 0));
        wanderers.Strings["name"] = "Wandering Adventurers";
        records.Add(wanderers);

        var robbers = Fcs.Copy(Need("1302-gamedata.base"), Ids.SquadRobbers, "Adventurer Robbers");
        robbers.Set("faction", (Ids.FactionRobbers, 0, 0, 0));
        robbers.Strings["name"] = "Adventurer Robbers";
        records.Add(robbers);

        var caravan = Fcs.Copy(Need("43388-rebirth.mod"), Ids.SquadCaravan, "Adventurer Caravan");
        caravan.Set("faction", (Ids.FactionWanderers, 0, 0, 0));
        caravan.Strings["name"] = "Adventurer Caravan";
        caravan.References.Remove("dialog leader");            // the mercenary guild's hiring talk (a caravan for hire would walk off with you)
        // Its own package (2026-11-07): defend the squad, nothing else. The wandering mercenaries' package it copied sends them between towns and into bars,
        // which fights the escort's own walking orders.
        caravan.Set("AI packages", (Ids.AiCaravanPackage, 0, 0, 0));
        caravan.Bools["dont multiply"] = true;
        records.Add(caravan);

        var examiner = Fcs.Copy(Need(Mercenary), Ids.Examiner, "Guild Examiner");
        examiner.Set("faction", (Ids.FactionExaminers, 0, 0, 0));
        examiner.References.Remove("weapons");
        examiner.References.Remove("weapon");
        RivalCampData.MarkExaminer(examiner);
        records.Add(examiner);
        var examiners = Fcs.Copy(Need("43388-rebirth.mod"), Ids.SquadExaminers, "Guild Examiners");
        examiners.References.Remove("leader");
        examiners.Set("squad", (Ids.Examiner, 3, 4, 0));
        examiners.References.Remove("squad2");
        examiners.Set("faction", (Ids.FactionExaminers, 0, 0, 0));
        examiners.Set("AI packages", (Ids.AiExaminerPackage, 0, 0, 0));
        examiners.References.Remove("dialog leader");
        examiners.Strings["name"] = "Guild Examiners";
        records.Add(examiners);

        var attack = vanilla.Db.OfType(RecordTypes.AI_TASK).FirstOrDefault(r => r.GetInt("enum") == 16)
            ?? throw new InvalidDataException("AI task 16 (attack enemies) is missing from the game data");
        var package = Fcs.New(RecordTypes.AI_PACKAGE, Ids.AiExaminerPackage, "Guild Examiner AI");
        package.Ints["signal func"] = 0; // plain package; the only added goal is to attack hostiles
        package.Ints["unloaded func"] = 0;
        foreach (var role in new[] { "Squad AI Goals", "Squad2 AI Goals", "Leader AI Goals" })
            package.Set(role, (attack.StringId, 0, 100, 100));
        records.Add(package);

        var protect = vanilla.Db.OfType(RecordTypes.AI_TASK).FirstOrDefault(r => r.GetInt("enum") == 143)
            ?? throw new InvalidDataException("AI task 143 (protect squad) is missing from the game data");
        var caravanAi = Fcs.New(RecordTypes.AI_PACKAGE, Ids.AiCaravanPackage, "Guild caravan AI");
        caravanAi.Ints["signal func"] = 0;
        caravanAi.Ints["unloaded func"] = 0;
        foreach (var role in new[] { "Squad AI Goals", "Squad2 AI Goals", "Leader AI Goals" })
            caravanAi.Set(role, (protect.StringId, 0, 100, 100));
        records.Add(caravanAi);

        // One examiner and one squad per rank trial (2026-11-07): more of them and better fighters at each rank, bare-handed (no weapons to draw: an NPC
        // with none on its back draws the first weapon in its inventory, AiSystem.Weapons.cs). Faction importance 0: their blows move no relations.
        for (int k = 0; k < Ids.ExaminersByRank.Length; k++)
        {
            var next = (GuildQuests.Core.Rank)(k + 1);
            var plan = GuildQuests.Core.ExaminerPlan.For(next);
            var ex = Fcs.Copy(Need(Mercenary), Ids.ExaminersByRank[k], $"Guild Examiner ({next})");
            ex.Set("faction", (Ids.FactionExaminers, 0, 0, 0));
            RivalCampData.MarkExaminer(ex);
            ex.References.Remove("weapons");
            ex.References.Remove("weapon");
            ex.References.Remove("inventory");
            ex.Ints["combat stats"] = plan.Skill;
            ex.Ints["unarmed stats"] = plan.Skill;
            ex.Ints["wages"] = 0;
            // 0.6.2: a float, as the game reads it (CharacterAssembly.FactionImportanceOf). Before, an int 0 sat beside the copied float 1 or 2.
            ex.Ints.Remove("faction importance");
            ex.Floats["faction importance"] = 0f;
            records.Add(ex);
            var sq = Fcs.Copy(Need(MercenaryWanderers), Ids.SquadExaminersByRank[k], $"Guild Examiners (rank {next} trial)");
            sq.References.Remove("leader");
            sq.Set("squad", (Ids.ExaminersByRank[k], plan.Count, plan.Count, 0));
            sq.References.Remove("squad2");
            sq.Set("faction", (Ids.FactionExaminers, 0, 0, 0));
            sq.Set("AI packages", (Ids.AiExaminerPackage, 0, 0, 0));
            sq.References.Remove("dialog leader");
            sq.Strings["name"] = "Guild Examiners";
            sq.Bools["dont multiply"] = true;
            records.Add(sq);
        }

        // The rival adventurers' camp (a board quest from rank E): a captain and two to four fighters of the hostile Rival Adventurers, on the vanilla camp
        // package (combat goals only for a platoon that is no town's, engine-facts §3).
        foreach (var (id, from, name) in new[] { (Ids.Rival, Mercenary, "Rival Adventurer"), (Ids.RivalCaptain, MercenaryCaptain, "Rival Adventurer Captain") })
        {
            var rival = Fcs.Copy(Need(from), id, name);
            RivalCampData.MarkOutlaw(rival);
            rival.Set("faction", (Ids.FactionRivals, 0, 0, 0));
            rival.Set("race", (Greenlander, 100, 0, 0), (Scorchlander, 100, 0, 0));
            rival.Ints["wages"] = 0;
            rival.References.Remove("dialogue package");
            records.Add(rival);
        }
        var camp = Fcs.Copy(Need(MercenaryWanderers), Ids.SquadRivalCamp, "Rival Adventurers' camp");
        camp.Set("leader", (Ids.RivalCaptain, 1, 0, 0));
        camp.Set("squad", (Ids.Rival, 2, 4, 0));
        camp.References.Remove("squad2");
        camp.Set("faction", (Ids.FactionRivals, 0, 0, 0));
        camp.Set("AI packages", (CampPackage, 0, 0, 0));
        camp.References.Remove("dialog leader");              // the mercenary guild's hiring talk
        camp.Strings["name"] = "Rival Adventurers";
        records.Add(camp);

        FloorExaminers();
        TrialStaff();
    }

    /// <summary>
    /// 0.5: the base-game fighters the trial-floor examiners are copied from, per style (index = <see cref="ExaminerStyle"/>) and gear band (light, medium,
    /// heavy: three tiers of the style's own soldiers, so their clothes, weapons and weapon makers are the base game's). Chosen with
    /// <c>inspect-characters</c> / <c>inspect-record</c> (2026-11-09); every one is a base-game CHARACTER.
    /// </summary>
    static readonly string[][] FloorExaminerSources =
    [
        ["1227-gamedata.base", "1292-gamedata.base", "1289-gamedata.base"],                 // Frontier: Mercenary, Mercenary Heavy, Mercenary Captain
        ["51335-rebirth.mod", "14862-Dialogue.mod", "11623-Dialogue (10).mod"],             // Shek: Shek Fighter, Shek Warrior, Hundred Guardian
        ["18880-rebirth.mod", "1408-gamedata.base", "1411-gamedata.base"],                  // Holy Nation: Holy Sentinel, Paladin, High Paladin
        ["54292-rebirth.mod", "54290-rebirth.mod", "59429-rebirth.mod"],                    // United Cities: Samurai Conscript, Samurai, Samurai Elite
        ["51635-rebirth.mod", "51644-rebirth.mod", "51645-rebirth.mod"],                    // Swamp: Swamp Ninja Genin, Chunin, Jonin
    ];

    /// <summary>The crossbow the band-2 leader of a style carries (null: none), with bolts: Swamp the Tooth Pick, United Cities the Ranger.</summary>
    static string? FloorCrossbow(ExaminerStyle s) => s switch { ExaminerStyle.Swamp => "66534-Newwworld.mod", ExaminerStyle.UnitedCities => "66169-Newwworld.mod", _ => null };
    const string Bolts = "95781-rebirth.mod";

    /// <summary>
    /// 0.5: the trial-floor examiners, one squad per style and gear band (<see cref="Ids.FloorExaminerIndex"/>): a leader and two fighters copied from the
    /// style's base-game soldiers of that band. Band 0 fights bare-handed (no weapon to draw: an NPC with none on its back draws the first in its inventory,
    /// so the inventory goes too); the band-2 leader of the Swamp and United Cities styles carries a crossbow. Their stats are the band's middle (25, 50,
    /// 75): the mod sets each fight's exact skill when they spawn. Examiner faction, no wages, faction importance 0 (their blows move no relations),
    /// no talk of their own.
    /// </summary>
    void FloorExaminers()
    {
        foreach (var style in Enum.GetValues<ExaminerStyle>())
            for (int band = 0; band < 3; band++)
            {
                int i = Ids.FloorExaminerIndex(style, band);
                string source = FloorExaminerSources[(int)style][band];
                FcsRecord Examiner(string id, string name)
                {
                    var c = Fcs.Copy(Need(source), id, name);
                    c.Set("faction", (Ids.FactionExaminers, 0, 0, 0));
                    RivalCampData.MarkExaminer(c);
                    foreach (var list in new[] { "dialogue package", "dialogue package player", "AI Goals", "shopping", "inventory", "backpack" }) c.References.Remove(list);
                    if (band == 0) { c.References.Remove("weapons"); c.References.Remove("weapon"); c.References.Remove("crossbows"); }
                    int skill = 25 + 25 * band;
                    c.Ints["combat stats"] = skill;
                    c.Ints["unarmed stats"] = skill;
                    c.Ints["ranged stats"] = c.References.ContainsKey("crossbows") ? skill : 0;
                    c.Ints["wages"] = 0;
                    c.Ints.Remove("faction importance");          // 0.6.2: the game reads the float (see the rank examiners above)
                    c.Floats["faction importance"] = 0f;
                    return c;
                }
                string label = $"{Ladder.StyleName(style)} examiner";
                records.Add(Examiner(Ids.FloorExaminers[i], $"Guild Examiner ({label})"));
                var leader = Examiner(Ids.FloorExaminerLeaders[i], $"Guild Examiner Captain ({label})");
                if (band == 2 && FloorCrossbow(style) is { } bow)
                {
                    leader.Set("crossbows", (bow, 1, 100, 0));
                    leader.Set("inventory", (Bolts, 1, 0, 0));
                    leader.Ints["ranged stats"] = 75;
                }
                records.Add(leader);
                var sq = Fcs.Copy(Need(MercenaryWanderers), Ids.SquadFloorExaminers[i], $"Guild Examiners ({label}, band {band})");
                sq.Set("leader", (Ids.FloorExaminerLeaders[i], 1, 0, 0));
                sq.Set("squad", (Ids.FloorExaminers[i], 2, 2, 0));
                sq.References.Remove("squad2");
                sq.Set("faction", (Ids.FactionExaminers, 0, 0, 0));
                sq.Set("AI packages", (Ids.AiExaminerPackage, 0, 0, 0));
                sq.References.Remove("dialog leader");
                sq.Strings["name"] = "Guild Examiners";
                sq.Bools["dont multiply"] = true;
                records.Add(sq);
            }
    }

    /// <summary>
    /// 0.5: the stair warden (a guild guard at the foot of the stairs) and the trial officiant (on the trial floor, never hurt), their own 2-member
    /// squad. Spawned by the mod (TrialStaffPart) while one of yours is near a guild, with that guild's faction, and walked to their spots; not a staff
    /// template member (a shop post cannot pin a named person to a spot, and growing the staff templates would change every save's staff). They talk
    /// through their own dialogue (event 1); the squad's package only makes them defend themselves.
    /// </summary>
    void TrialStaff()
    {
        var warden = Fcs.Copy(Need(Mercenary), Ids.Warden, "Stair Warden");
        warden.Set("faction", (Ids.FactionGuild, 0, 0, 0));
        warden.Set("race", (Greenlander, 100, 0, 0), (Scorchlander, 100, 0, 0));
        warden.Ints["wages"] = 0;
        warden.References.Remove("dialogue package");
        warden.Set("dialogue", (Ids.DialogueWarden, 0, 0, 0));
        records.Add(warden);
        var officiant = Fcs.Copy(Need(ShopkeeperCharacter), Ids.Officiant, "Trial Officiant");
        officiant.Set("faction", (Ids.FactionGuild, 0, 0, 0));
        officiant.Set("race", (Greenlander, 100, 0, 0), (Scorchlander, 60, 0, 0));
        officiant.Ints["wages"] = 0;
        officiant.References.Remove("dialogue package");
        officiant.References.Remove("weapons");
        officiant.References.Remove("weapon");
        officiant.References.Remove("crossbows");
        officiant.Set("dialogue", (Ids.DialogueOfficiant, 0, 0, 0));
        records.Add(officiant);
        var squad = Fcs.Copy(Need(MercenaryWanderers), Ids.SquadTrialStaff, "Guild trial staff");
        squad.Set("leader", (Ids.Officiant, 1, 0, 0));
        squad.Set("squad", (Ids.Warden, 1, 1, 0));
        squad.References.Remove("squad2");
        squad.Set("faction", (Ids.FactionGuild, 0, 0, 0));
        squad.Set("AI packages", (Ids.AiCaravanPackage, 0, 0, 0));
        squad.References.Remove("dialog leader");
        squad.References.Remove("building");
        squad.Strings["layout interior"] = "";
        squad.Strings["layout exterior"] = "";
        squad.Strings["name"] = "Guild Trial Staff";
        squad.Bools["dont multiply"] = true;
        records.Add(squad);
    }

    /// <summary>Add both new world groups at a small fraction of each base-game biome's homeless-spawn weight (base game only: an edit of a record a
    /// player does not have creates a stray copy of it and a load problem in their game).</summary>
    List<FcsRecord> BiomeEdits()
    {
        var edits = new List<FcsRecord>();
        foreach (var biome in vanilla.Db.OfType(RecordTypes.BIOME_GROUP))
        {
            var spawns = biome.GetReferences("homeless spawns").ToList();
            int total = spawns.Sum(x => Math.Max(0, x.Values.Value0));
            if (total <= 0) continue;
            var edit = Fcs.Edit(biome);
            // FCS spawn weights are integers. Leave very small pools alone when rounding would make either group a much larger share than intended.
            int weight = (int)Math.Round(total * 0.015);
            if (weight < 1) continue;
            edit.Add("homeless spawns", Ids.SquadWanderers, weight);
            edit.Add("homeless spawns", Ids.SquadRobbers, weight);
            edits.Add(edit);
        }
        Console.WriteLine($"added wandering adventurers and robbers to {edits.Count} biome groups at 1.5% of each group's existing spawn weight");
        return edits;
    }

    /// <summary>The vendor lists each rank adds to the guild shop (cumulative: a rank keeps the lower ranks' lists), with their weights.</summary>
    static readonly (string List, int Weight)[][] ShopTiers =
    [
        [("50386-rebirth.mod", 1000), ("50979-rebirth.mod", 200), ("50980-rebirth.mod", 200)],                                    // F: adventure shop, travel
        [("44862-rebirth.mod", 300), ("1027-gamedata.base", 100), ("95784-rebirth.mod", 100)],                                   // E: medical, small weapons
        [("57397-rebirth.mod", 100), ("2247-gamedata.base", 100), ("95774-rebirth.mod", 50)],                                    // D
        [("52318-rebirth.mod", 150), ("vendArmor", 150), ("95775-rebirth.mod", 60), ("95773-rebirth.mod", 50)],                  // C
        [("1026-gamedata.base", 150), ("50319-rebirth.mod", 100), ("51312-rebirth.mod", 50), ("95786-rebirth.mod", 60)],         // B
        [("56183-rebirth.mod", 120), ("52319-rebirth.mod", 100), ("95772-rebirth.mod", 60), ("95783-rebirth.mod", 60)],          // A
        [("56358-rebirth.mod", 100), ("95829-__december17.mod", 60), ("95785-rebirth.mod", 60), ("56149-rebirth.mod", 30)],      // S
    ];

    /// <summary>One data-only template per rank: the staff template with that rank's vendor lists and a bigger fill (never spawned).</summary>
    void RankShops()
    {
        var lists = new List<(string, int, int, int)>();
        for (int r = 0; r < ShopTiers.Length; r++)
        {
            lists.AddRange(ShopTiers[r].Where(x => vanilla.Db.Find(x.List) is not null).Select(x => (x.List, x.Weight, 0, 0)));
            var t = Fcs.Copy(Need(ShopTemplate), Ids.ShopRanks[r], $"Adventurers Guild shop, rank {(GuildQuests.Core.Rank)r}");
            t.Set("vendors", [.. lists]);
            t.Ints["vendors fill total amount"] = 60 + 20 * r;
            t.References.Remove("dialog leader");
            records.Add(t);
            if (r == 0)
            {
                records.Find(x => x.StringId == Ids.SquadStaff)!.Set("vendors", [.. lists]);      // the staff's own stock is rank F's
                foreach (var staff in Ids.GuildStaff)
                    records.Find(x => x.StringId == staff)!.Set("vendors", [.. lists]);
            }
        }
    }

    FcsRecord Line(string id, int speaker, string text, params string[] next)
    {
        var l = Fcs.New(RecordTypes.DIALOGUE_LINE, id, text.Length > 40 ? text[..40] : text);
        l.Ints["speaker"] = speaker;
        l.Strings["text0"] = text;
        if (next.Length > 0) l.Set("lines", [.. next.Select(n => (n, 0, 0, 0))]);
        records.Add(l);
        return l;
    }

    FcsRecord Action(string id, string name, params (string Key, int Value)[] ints)
    {
        var a = Fcs.New(RecordTypes.DIALOG_ACTION, id, name);
        foreach (var (k, v) in ints) a.Ints[k] = v;
        records.Add(a);
        return a;
    }

    void Dialogue()
    {
        var d = Fcs.New(RecordTypes.DIALOGUE, Ids.DialogueReceptionist, "Guild receptionist");
        d.Set("lines", (Ids.LineGreeting, 0, 0, 0));
        records.Add(d);
        string[] menu = [Ids.LineShowBoard, Ids.LineBuyLicence, Ids.LineShort, Ids.LineTrade, Ids.LineHow, Ids.LineBye];
        Line(Ids.LineGreeting, 0, "Welcome to the Adventurers Guild. Licences, quests, supplies: what do you need?", menu);
        Line(Ids.LineShowBoard, 1, "Show me the quest board.");
        var buy = Line(Ids.LineBuyLicence, 1, "I'd like an Adventurer Licence.", Ids.LineGotLicence);
        var shortOf = Line(Ids.LineShort, 1, "I'd like a licence, but I'm short of cats.", Ids.LineComeBack);
        var trade = Line(Ids.LineTrade, 1, "Let me see your supplies.");
        Line(Ids.LineHow, 1, "How does the guild work?", Ids.LineExplain);
        Line(Ids.LineBye, 1, "Goodbye.");
        // 0.6.2: both answers lead back to the menu. A line with no reply after it ends a player conversation without being shown (Meitou
        // docs/game/dialogue.md "Saying a line"), so "I'm short of cats" closed the window with no word, and the licence came with no welcome.
        var got = Line(Ids.LineGotLicence, 0, "Here's your licence. Welcome to the guild, and try not to get yourself killed.", menu);
        Line(Ids.LineComeBack, 0, "The fee is the fee. Come back when you have it.", menu);
        Line(Ids.LineExplain, 0, "Folk pay us to get jobs done; we give them to licensed adventurers. Take up to three quests from the board, do the job, "
            + "hand it in at any guild board. Good work raises your rank, and higher ranks get harder and better-paid work.", menu);
        Action(Ids.ActTrade, "guild trade", ("action name", 1));
        trade.Set("effects", (Ids.ActTrade, 0, 0, 0));
        if (vanillaLicence)
        {
            // Fallback when mod dialogue codes do not fire (the harness decides): the game's own money check, money take and item give; fixed price.
            Action(Ids.CondMoneyMore, "guild money above", ("condition name", 2), ("compare by", 2), ("who", 0));
            Action(Ids.CondMoneyLess, "guild money below", ("condition name", 2), ("compare by", 1), ("who", 0));
            Action(Ids.ActTakeMoney, "guild take licence fee", ("action name", 8));
            buy.Set("conditions", (Ids.CondMoneyMore, LicencePriceInData - 1, 0, 0));
            buy.Set("effects", (Ids.ActTakeMoney, LicencePriceInData, 0, 0));
            got.Set("give item", (Ids.Licence, 1, 0, 0));
            shortOf.Set("conditions", (Ids.CondMoneyLess, LicencePriceInData, 0, 0));
        }
        else
        {
            Action(Ids.ActBuyLicence, "guild buy licence", ("action name", Ids.EffectBuyLicence));
            Action(Ids.CondCanAfford, "guild can afford licence", ("condition name", Ids.ConditionCanAffordLicence), ("compare by", 0), ("who", 0));
            Action(Ids.CondHasLicence, "guild has licence", ("condition name", Ids.ConditionHasLicence), ("compare by", 0), ("who", 0));
            buy.Set("conditions", (Ids.CondCanAfford, 1, 0, 0), (Ids.CondHasLicence, 0, 0, 0));
            buy.Set("effects", (Ids.ActBuyLicence, 0, 0, 0));
            shortOf.Set("conditions", (Ids.CondCanAfford, 0, 0, 0), (Ids.CondHasLicence, 0, 0, 0));
        }
        MemberDialogue();
        TrialStaffDialogue();
    }

    /// <summary>
    /// 0.5: what the stair warden and the trial officiant say (event 1, on each CHARACTER's own dialogue list, as the members' talk). The lines are
    /// static: the mod's effects post the actual answer (who may go up, what is missing, the fight starting).
    /// </summary>
    void TrialStaffDialogue()
    {
        var warden = Fcs.New(RecordTypes.DIALOGUE, Ids.DialogueWarden, "Stair warden");
        warden.Set("lines", (Ids.LineWardenGreeting, 0, 0, 0));
        records.Add(warden);
        Line(Ids.LineWardenGreeting, 0, "The trial floor is upstairs. Only those the guild has tested in work go up, and only three at a time.",
            Ids.LineWardenAsk, Ids.LineWardenSendDown, Ids.LineWardenBye);
        Line(Ids.LineWardenAsk, 1, "I'm here for my trial fight.").Set("effects", (Ids.ActWardenAsk, 0, 0, 0));
        Line(Ids.LineWardenSendDown, 1, "Send my people back down.").Set("effects", (Ids.ActWardenSendDown, 0, 0, 0));
        Line(Ids.LineWardenBye, 1, "Never mind.");
        Action(Ids.ActWardenAsk, "guild ask the stair warden", ("action name", Ids.EffectWardenAsk));
        Action(Ids.ActWardenSendDown, "guild send fighters down", ("action name", Ids.EffectWardenSendDown));

        var officiant = Fcs.New(RecordTypes.DIALOGUE, Ids.DialogueOfficiant, "Trial officiant");
        officiant.Set("lines", (Ids.LineOfficiantGreeting, 0, 0, 0));
        records.Add(officiant);
        Line(Ids.LineOfficiantGreeting, 0, "Fighters to the floor, everyone else downstairs. Tell me when you're ready.",
            Ids.LineOfficiantBegin, Ids.LineOfficiantClear, Ids.LineOfficiantBye);
        Line(Ids.LineOfficiantBegin, 1, "We're ready.").Set("effects", (Ids.ActOfficiantBegin, 0, 0, 0));
        Line(Ids.LineOfficiantClear, 1, "Is the warden letting us up?").Set("effects", (Ids.ActWardenAsk, 0, 0, 0));
        Line(Ids.LineOfficiantBye, 1, "Not yet.");
        Action(Ids.ActOfficiantBegin, "guild begin the trial fight", ("action name", Ids.EffectOfficiantBegin));
    }

    /// <summary>
    /// What the guild's own people say when talked to (2026-11-07): a word on the board, the trials and the contracts. On each member CHARACTER's own
    /// dialogue list (event 1), next to the shop guards' package their template gives them (thieves, intruders, fights).
    /// </summary>
    void MemberDialogue()
    {
        var d = Fcs.New(RecordTypes.DIALOGUE, Ids.DialogueMember, "Guild member");
        d.Set("lines", (Ids.LineMemberGreeting, 0, 0, 0));
        records.Add(d);
        string[] menu = [Ids.LineMemberAdvice, Ids.LineMemberTrials, Ids.LineMemberContracts, Ids.LineMemberBye];
        Line(Ids.LineMemberGreeting, 0, "Looking for work? The quest board is by the counter, and the receptionist sells the licence.", menu);
        Line(Ids.LineMemberAdvice, 1, "Any advice for a new adventurer?", Ids.LineMemberAdviceAnswer);
        Line(Ids.LineMemberTrials, 1, "What happens at a rank trial?", Ids.LineMemberTrialsAnswer);
        Line(Ids.LineMemberContracts, 1, "Where do the big jobs come from?", Ids.LineMemberContractsAnswer);
        Line(Ids.LineMemberBye, 1, "I'll leave you to it.");
        Line(Ids.LineMemberAdviceAnswer, 0, "Start with the jobs near town. A low rank board only posts work a beginner can live through, and the guild "
            + "pays more for targets further out. Carry a first aid kit, and hand the job in before your time runs out.", menu);
        Line(Ids.LineMemberTrialsAnswer, 0, "Every guild has a trial floor upstairs. Do a job for the guild, earn the reputation, and the stair warden lets "
            + "three of yours up. Three examiners from the town, blunted blades, nobody dies. Win at twenty guilds and you're rank S.", menu);
        Line(Ids.LineMemberContractsAnswer, 0, "Contracts. Leviathans, the Crab Queen, the big bosses. Any board posts them once your rank is high enough, "
            + "and the guild doesn't care how far you have to walk.", menu);
    }

    // ---- interiors ----

    readonly List<FcsRecord> interiors = [];

    /// <summary>One interior per guild (2026-11-07), named "Adventurers Guild" and associated with that guild's own house record.</summary>
    void WriteInteriors()
    {
        if (vanilla.World.Interiors is not { } idb) throw new InvalidDataException("the base game has no interiors");
        interiors.Clear();                 // written again after the walk test changes a hall
        instanceCounter = 100001;
        foreach (var site in SiteTable.Sites)
        {
            string house = Ids.SiteHouses[site.Number];
            var source = RoomOf(site);
            var layout = Fcs.Copy(source, $"{house}-{SiteTable.LayoutName}", SiteTable.LayoutName);
            layout.Instances.Clear();
            layout.Strings["associated building"] = house;
            layout.Bools["is exterior"] = false;
            // The hall's pieces, each with the states of the base-game object it came from (its floor and flags: an added piece copies the object whose spot it took).
            foreach (var piece in halls[site.Number].Pieces)
            {
                bool board = piece.Kind == HallBuilder.PieceKind.Board;
                string id = $"{instanceCounter++}-GuildQuests-INGAME";
                var fi = new FcsInstance { Id = id, Target = piece.Record, Position = piece.At, Rotation = piece.Rotation };
                foreach (var st in LastStateOfEachType(idb, piece.Source))
                {
                    string suffix = st.StringId.StartsWith(piece.Source.Id, StringComparison.Ordinal) ? st.StringId[piece.Source.Id.Length..] : $"-S{(int)st.Type:x}";
                    var copy = Fcs.Copy(st, id + suffix, board ? "Quest Board" : st.Name);
                    if (board) copy.Strings["name"] = "Quest Board";
                    interiors.Add(copy);
                    fi.States.Add(copy.StringId);
                }
                layout.Instances.Add(fi);
            }
            interiors.Add(layout);
            report.Add(new { layout = layout.StringId, from = source.StringId, objects = layout.Instances.Count });
        }
        var file = new FcsFile { FileType = FcsFileType.V15, NextId = instanceCounter };
        file.Records.AddRange(interiors);
        FcsWriter.WriteFile(file, Path.Combine(outDir, "leveldata", "interiors.level"));
    }

    /// <summary>An object's state records, the last of each type (later layers append), without container contents (the guild's start empty).</summary>
    static IEnumerable<GameRecord> LastStateOfEachType(GameDatabase idb, GameInstance it) =>
        it.States.Select(idb.Find).OfType<GameRecord>()
            .Where(s => s.Type is not (RecordTypes.INVENTORY_STATE or RecordTypes.INVENTORY_ITEM_STATE))
            .GroupBy(s => s.Type).Select(grp => grp.Last());

    // ---- zones ----

    void WriteZones(List<Placed> placed)
    {
        // Every zone file is written again below: a house that moved into another zone (0.5: Bark's Storm House) must not leave its old file (the
        // placement would then be in the world twice).
        foreach (var old in Directory.GetFiles(Path.Combine(outDir, "leveldata"), "zone.*.zone")) File.Delete(old);
        var outside = new OutsidePlacement(vanilla);
        // 0.6.1: Kenshi RPG Classes' guild houses, cleared in the zone file of the zone each stands in (RpgClassesCompat).
        var clears = (rpg?.Houses ?? []).GroupBy(h => h.Zone).ToDictionary(grp => grp.Key, grp => grp.ToList());
        var written = new HashSet<ZoneCoordinate>();
        foreach (var p in placed)
        {
            var s = p.Site;
            var house = SiteTable.Houses[s.House];
            if (p.Spot is not { } at) { report.Add(new { site = s.Number + 1, town = s.Town, dropped = true, blockers = p.Blockers }); continue; }
            var zone = WorldLayout.ZoneOf(at.X, at.Z);
            // The author's load order on purpose: our zone file's slot list replaces every earlier layer's (WorldLevelData.cs:161), so it must keep the
            // slots of town mods' zone files or their buildings lose their handles; for a player without them the extra numbers are unused.
            g.World.ZoneInfo.TryGetValue(zone, out var info);
            string inst = Sites.InstanceOf(s.Number), state = inst + "-S23";
            int handle = 900001 + s.Number;
            if (info?.Slots.Contains(handle) == true) throw new InvalidDataException($"zone {zone}: handle {handle} is taken");
            var list = Fcs.New(RecordTypes.INSTANCE_COLLECTION, "0-buildinglist", "0");
            var fi = new FcsInstance { Id = inst, Target = Ids.SiteHouses[s.Number], Position = new Vector3((float)at.X, 0, (float)at.Z), Rotation = Fcs.Yaw(s.Yaw) };
            fi.States.Add(state);
            list.Instances.Add(fi);
            // The outside decoration (2026-11-07): sign and banners, free-standing (no state, no handle). A level building stands on the building ground at its
            // own spot plus its instance Y (PlacementHeights.cs), as the house does with Y 0: OutsidePlacement works from the house's building ground and
            // gives each object's instance Y over the building ground under it.
            var centre = Paths.TownCentre(vanilla, vanillaMembers, s, Need(house.Vanilla)) ?? new Vector2((float)at.X, (float)at.Z);
            var things = outside.For(s.Number, house.Vanilla, at.X, at.Z, s.Yaw, centre);
            int banners = 0;
            foreach (var t in things)
            {
                int k = t.Record == Ids.GuildSign ? 0 : ++banners;
                float y = outside.InstanceY(t.At);
                list.Instances.Add(new FcsInstance { Id = Sites.OutsideInstanceOf(s.Number, k), Target = t.Record, Position = new Vector3(t.At.X, y, t.At.Z), Rotation = Fcs.Yaw(t.Yaw) });
            }
            report.Add(new { outside = s.Number + 1, things = things.Select(t => new { record = t.Record, x = Math.Round(t.At.X - at.X), y = Math.Round(t.At.Y - outside.OriginOf(at.X, at.Z).Y),
                z = Math.Round(t.At.Z - at.Z), yaw = Math.Round(t.Yaw), how = t.How }) });
            Console.WriteLine($"outside {s.Number + 1,2} {s.Town,-16} {(things.Any(t => t.Record == Ids.GuildSign) ? "sign" : "NO SIGN")}, {banners} banners"
                + (things.FirstOrDefault(t => t.Record == Ids.GuildSign) is { } sign ? $" (sign: {sign.How})" : ""));
            var st = Fcs.New(RecordTypes.GAMESTATE_BUILDING, state, "0");
            foreach (var b in new[] { "is complete", "is public day" }) st.Bools[b] = true;
            foreach (var b in new[] { "is inside building", "destroyed", "foliage", "pause" }) st.Bools[b] = false;
            st.Floats["world Y pos"] = 0; st.Floats["player furniture Y offset"] = 0;
            st.Ints["version"] = 270; st.Ints["floornum"] = 0; st.Ints["flags"] = 0;
            new Hand(0, zone.Y * 64 + zone.X + 1, 11111, handle, (int)(Meitou.Simulation.Rng.StableHash(inst) & 0x7fffffff)).Write(st, "handle");
            foreach (var h in new[] { "town", "residents", "isInsideBuilding" }) Hand.Null.Write(st, h);   // no town handle: Meitou places by position
            st.Strings["name"] = "Adventurers Guild"; st.Strings["owner faction ID"] = Ids.GuildFactions[s.Number];
            st.Strings["interior layout name"] = SiteTable.LayoutName; st.Strings["exterior layout name"] = "";
            st.Strings["squad template"] = ""; st.Strings["residents template"] = "";
            if (!written.Add(zone)) throw new InvalidDataException($"zone {zone}: two guild houses (the second file would replace the first)");
            foreach (var h in clears.GetValueOrDefault(zone) ?? []) list.Instances.Add(RpgClassesCompat.Cleared(h));
            var file = new FcsFile { FileType = FcsFileType.V15, NextId = Math.Max(info?.NextId ?? 1, 1) };
            file.Records.Add(st);
            file.Records.Add(list);
            // A mod layer's slot list replaces the earlier layers' (WorldLevelData.cs:161): keep theirs and add ours.
            var lf = new LevelFile { Format = 15, Data = file, Trailer = [.. (info?.Slots ?? []).Append(handle).Distinct().Order()] };
            using var fs = File.Create(Path.Combine(outDir, "leveldata", zone.FileName));
            lf.Write(fs);
            report.Add(new { site = s.Number + 1, town = s.Town, zone = zone.ToString(), x = at.X, z = at.Z, yaw = s.Yaw, moved_m = p.Moved / 10, house = house.VanillaName,
                interior = rooms[s.Number], blockers = p.Blockers });
        }
        // A house of that mod in a zone with no house of ours (Bark's: our house stands in the next zone): a zone file of ours with only the clears. Its
        // slot list is the author's, as above (a mod layer's list replaces the earlier ones').
        foreach (var (zone, hs) in clears.Where(kv => !written.Contains(kv.Key)).OrderBy(kv => kv.Key.Y).ThenBy(kv => kv.Key.X))
        {
            g.World.ZoneInfo.TryGetValue(zone, out var info);
            var list = Fcs.New(RecordTypes.INSTANCE_COLLECTION, "0-buildinglist", "0");
            foreach (var h in hs) list.Instances.Add(RpgClassesCompat.Cleared(h));
            var file = new FcsFile { FileType = FcsFileType.V15, NextId = Math.Max(info?.NextId ?? 1, 1) };
            file.Records.Add(list);
            var lf = new LevelFile { Format = 15, Data = file, Trailer = [.. (info?.Slots ?? []).Distinct().Order()] };
            using var fs = File.Create(Path.Combine(outDir, "leveldata", zone.FileName));
            lf.Write(fs);
            Console.WriteLine($"zone {zone}: only clears ({string.Join(", ", hs.Select(h => h.Instance))})");
        }
    }

    void RpgCompatReport()
    {
        if (rpg is null) { report.Add(new { compat_rpg = "off (--no-compat-rpg)" }); Console.WriteLine("compat RPG Classes: off"); return; }
        report.Add(new
        {
            compat_rpg = new
            {
                source = rpg.Folder, sha256 = rpg.ModSha256, written_utc = rpg.ModWritten.ToString("u"),
                houses = rpg.Houses.Select(h => new { site = h.Site + 1, town = SiteTable.Sites[h.Site].Town, zone = h.Zone.ToString(), instance = h.Instance, building = h.TargetName,
                    x = Math.Round(h.X), z = Math.Round(h.Z), from_our_site_m = Math.Round(h.Units / 10, 1) }),
                residents = rpg.Residents.Select(r => new { town = r.Town, town_name = r.TownName, squad = r.Squad, squad_name = r.SquadName }),
                notes = rpg.Notes,
            },
        });
        Console.WriteLine($"compat RPG Classes ({rpg.ModSha256[..12]}, {rpg.ModWritten:u}): {rpg.Houses.Count} houses cleared, {rpg.Residents.Count} residents entries removed"
            + string.Concat(rpg.Notes.Select(n => "\n  note: " + n)));
    }

    void WriteMod(List<FcsRecord> all)
    {
        var file = new FcsFile
        {
            FileType = FcsFileType.V16, Version = 1, Author = "Xillcy2",
            Description = "Guild & Quests: an Adventurers Guild in 20 towns with a quest board, ranks and jobs (Meitou code mod).", NextId = 1000,
        };
        file.Records.AddRange(all);
        FcsWriter.WriteFile(file, Path.Combine(outDir, Ids.File));
    }

    // ---- towns ----

    /// <summary>
    /// The residents edits: the staff squad goes into the residents of the town the house is meant for, of the town the game puts it in with the author's
    /// load order, and of the town it would be in with the base game alone; and into every override TOWN that can replace one of them in a world state
    /// (an override replaces the town's whole record). BASE-GAME towns only (2026-11-07): an edit of a TOWN a player does not have creates a stray town
    /// record and a load problem in their game (184 such edits went out in 0.2, one per town-mod override). A town mod's own override is covered at run
    /// time: the mod adds the staff once to a town that runs without them (Staff.Place). An entry in a town without a guild house places nobody: the staff
    /// only take a building that offers the guild layout.
    /// </summary>
    List<FcsRecord> TownEdits(List<Placed> placed)
    {
        var edits = new Dictionary<string, FcsRecord>(StringComparer.Ordinal);
        foreach (var p in placed)
        {
            if (p.Spot is not { } at) continue;
            var house = Need(SiteTable.Houses[p.Site.House].Vanilla);
            var roots = new[] { members.Named(p.Site.Town, at.X, at.Z)?.Town, members.Of(at.X, at.Z, house), vanillaMembers.Of(at.X, at.Z, house) }
                .OfType<Meitou.Data.Gameplay.TownData>().Select(t => t.Id).Distinct().ToList();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>(roots);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                if (!seen.Add(id) || vanilla.Db.Find(id) is not { Type: RecordTypes.TOWN } t) continue;      // base game only; override lists can form loops
                if (!edits.ContainsKey(id)) { var e = Fcs.Edit(t); e.Add("residents", Ids.GuildStaff[p.Site.Number], 1, 5, 0); edits[id] = e; }
                foreach (var o in t.GetReferences("override town")) queue.Enqueue(o.TargetStringId);
            }
            report.Add(new { site = p.Site.Number + 1, meant = p.Site.Town, game_puts_it_in = p.Town, base_game_puts_it_in = vanillaMembers.Of(at.X, at.Z, house)?.Name,
                residents_edits = seen.Count });
        }
        // 0.6.1: the squads Kenshi RPG Classes adds to a base-game town's residents (its guild staff and Guild Elite), removed in our edit of that town
        // (RpgClassesCompat; the town is a base-game one, so the edit never creates a stray record).
        foreach (var r in rpg?.Residents ?? [])
        {
            if (!edits.TryGetValue(r.Town, out var e)) edits[r.Town] = e = Fcs.Edit(vanilla.Db.Find(r.Town)!);
            if (!e.References.TryGetValue("residents", out var l)) e.References["residents"] = l = [];
            l.RemoveAll(x => x.TargetStringId == r.Squad);
            l.Add(RpgClassesCompat.RemovedResident(r.Squad));
        }
        return [.. edits.Values];
    }
}
