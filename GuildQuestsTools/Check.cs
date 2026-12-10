using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// The offline check (design §11.2): the player's whole load order with the generated data loaded through Meitou's own loader. Every reference of
/// ours resolves; every site is placed, clear of other buildings and in a town with the staff as residents; every guild layout has the board;
/// every contract's target exists and is of the right kind. Later milestones add the offer pools per guild and rank.
/// </summary>
static class Check
{
    static int failed;
    static void Pass(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failed++; }

    public static int Run(string outDir, string contractsPath)
    {
        string mod = Path.Combine(outDir, Ids.File);
        if (!File.Exists(mod)) { Console.WriteLine($"FAIL {mod} not found: run generate first"); return 1; }
        var g = GameData.Load(mod);
        var ours = FcsReader.ReadFile(mod).Records;

        // A removed entry (0.6.1: Kenshi RPG Classes' squads taken out of a town's residents) points at nothing: it only acts when that mod is loaded.
        var dangling = ours.SelectMany(r => r.References.SelectMany(l => l.Value.Where(x => !x.IsRemoved).Select(x => (r, l.Key, x.TargetStringId))))
            .Where(x => g.Db.Find(x.TargetStringId) is null).Select(x => $"{x.r.Name}.{x.Key} -> {x.TargetStringId}").ToList();
        int removals = ours.Sum(r => r.References.Sum(l => l.Value.Count(x => x.IsRemoved)));
        Pass(dangling.Count == 0, $"every reference of our {ours.Count} records resolves ({removals} removal entries not counted)"
            + (dangling.Count > 0 ? ": " + string.Join("; ", dangling.Take(5)) : ""));
        var foreignRemovals = ours.SelectMany(r => r.References.SelectMany(l => l.Value.Where(x => x.IsRemoved).Select(x => $"{r.Name}.{l.Key} -> {x.TargetStringId}")))
            .Where(x => !x.EndsWith("-" + RpgClassesCompat.ModName + ".mod", StringComparison.Ordinal)).ToList();
        Pass(foreignRemovals.Count == 0, $"every removal entry of ours is a Kenshi RPG Classes squad ({removals})"
            + (foreignRemovals.Count > 0 ? ": " + string.Join("; ", foreignRemovals.Take(5)) : ""));
        var issues = g.Db.Issues.Where(i => i.File == Ids.File).ToList();
        Pass(issues.Count == 0, $"no load issue names {Ids.File}{(issues.Count > 0 ? ": " + string.Join("; ", issues.Take(3).Select(i => i.Kind)) : "")}");

        // 0.6.2: what the game reads. A faction's uniform scheme is its first `color` reference to a COLOR_DATA record (Meitou ItemColours.Of); 0.2 to
        // 0.6.1 wrote an int `color`, which nothing reads, and this check read that int back, so it passed.
        var guildColors = Ids.GuildFactions.Select(id => g.Db.Find(id)).ToList();
        var schemes = guildColors.Select(r => r?.GetReferences("color") is [var first, ..] ? g.Db.Find(first.TargetStringId) : null).ToList();
        var colorValues = schemes.Where(c => c is { Type: RecordTypes.COLOR_DATA }).Select(c => c!.GetInt("color 1")).ToList();
        bool ownSchemes = guildColors.All(r => r is not null)
            && schemes.Select((c, i) => c is { Type: RecordTypes.COLOR_DATA } && c.StringId == Ids.GuildColours[i]).All(x => x);
        bool noIntColor = ours.Where(r => Ids.GuildFactions.Contains(r.StringId)).All(r => !r.Ints.ContainsKey("color"));
        Pass(ownSchemes && colorValues.Distinct().Count() == 20 && noIntColor,
            $"20 guild factions point at their own COLOR_DATA uniform scheme ({colorValues.Distinct().Count()} distinct colours{(noIntColor ? "" : ", an int color left")})");
        // 0.6.2: faction importance is a float to the game (Meitou CharacterAssembly.FactionImportanceOf); an int beside it is never read.
        var examiners = Ids.ExaminersByRank.Concat(Ids.FloorExaminers).Concat(Ids.FloorExaminerLeaders).ToList();
        var notZero = examiners.Where(id => g.Db.Find(id) is not { } e || e.GetFloat("faction importance", -1) != 0).ToList();
        bool noIntImportance = ours.Where(r => examiners.Contains(r.StringId)).All(r => !r.Ints.ContainsKey("faction importance"));
        Pass(notZero.Count == 0 && noIntImportance,
            $"all {examiners.Count} examiners have faction importance 0 as the game reads it{(notZero.Count > 0 ? ": not 0 on " + string.Join(", ", notZero) : "")}{(noIntImportance ? "" : ", an int left")}");
        // 0.6.2: a line with no reply after it ends a player conversation without being shown (Meitou docs/game/dialogue.md "Saying a line").
        var unseen = ours.Where(r => r.Type == (int)RecordTypes.DIALOGUE_LINE && r.Ints.GetValueOrDefault("speaker") == 0
            && !(r.References.TryGetValue("lines", out var next) && next.Any(x => !x.IsRemoved))).Select(r => r.StringId).ToList();
        Pass(unseen.Count == 0, $"every line our people say leads on to a reply ({unseen.Count} would end the talk unseen{(unseen.Count > 0 ? ": " + string.Join(", ", unseen) : "")})");
        Pass(g.Db.Find(Ids.SquadWanderers)?.Type == RecordTypes.SQUAD_TEMPLATE
            && g.Db.Find(Ids.SquadRobbers)?.Type == RecordTypes.SQUAD_TEMPLATE
            && g.Db.Find(Ids.SquadCaravan)?.Type == RecordTypes.SQUAD_TEMPLATE,
            "wandering adventurer, robber and caravan squad templates resolve");
        // 2026-11-10: the outside decoration leaves the walking mesh alone (a banner beside a door, an obstacle, cut the door off the street).
        var decoration = Ids.SiteBanners.Append(Ids.GuildSign).Select(id => g.Db.Find(id)).ToList();
        Pass(decoration.All(r => r is { Type: RecordTypes.BUILDING } && r.GetInt("path mode", 2) == Generator.DecorationPathMode),
            $"the guild signs and banners are ignored by the walking mesh (path mode {Generator.DecorationPathMode}), so they never cut a door off the street");
        var examinerAi = g.Db.Find(Ids.AiExaminerPackage);
        Pass(examinerAi is { Type: RecordTypes.AI_PACKAGE }
            && examinerAi.GetReferences("Squad AI Goals").Any(x => g.Db.Find(x.TargetStringId)?.GetInt("enum") == 16),
            "rank examiners have the attack-enemies goal in their own package");
        // 2026-11-07: the rank and file, wages, talk, trials by rank, the camp squad, names.
        var staffPeople = new[] { Ids.Receptionist, Ids.Guard, Ids.Elite, Ids.Adventurer, Ids.Veteran }.Select(id => g.Db.Find(id)).ToList();
        Pass(staffPeople.All(r => r is { Type: RecordTypes.CHARACTER } && r.GetInt("wages") == 0),
            "no one in a guild house draws a wage (a waged member resets the shop's purse every day)");
        Pass(new[] { Ids.Guard, Ids.Elite, Ids.Adventurer, Ids.Veteran }.All(id => g.Db.Find(id)?.GetReferences("dialogue").Any(x => x.TargetStringId == Ids.DialogueMember) == true)
            && g.Db.Find(Ids.DialogueMember) is { Type: RecordTypes.DIALOGUE } && g.Db.Find(Ids.LineMemberAdviceAnswer) is not null,
            "guards, adventurers, the veteran and the Elite answer with the guild members' talk");
        Pass(new[] { Ids.Guard, Ids.Elite, Ids.Adventurer, Ids.Veteran }.All(id => g.Db.Find(id)?.GetReferences("dialogue package").Any() != true),
            "no guild member offers the mercenary guild's hiring talk");
        for (int k = 0; k < Ids.SquadExaminersByRank.Length; k++)
        {
            var next = (Rank)(k + 1);
            var plan = ExaminerPlan.For(next);
            var t = g.Db.Find(Ids.SquadExaminersByRank[k]);
            var who = g.Db.Find(Ids.ExaminersByRank[k]);
            var squadRef = t?.GetReferences("squad").Select(x => (x.TargetStringId, x.Values.Value0)).FirstOrDefault() ?? default;
            Pass(t is { Type: RecordTypes.SQUAD_TEMPLATE } && squadRef.TargetStringId == Ids.ExaminersByRank[k] && squadRef.Value0 == plan.Count
                && who is not null && who.GetInt("unarmed stats") == plan.Skill && !who.GetReferences("weapons").Any(),
                $"rank {next} trial: {plan.Count} bare-handed examiners at skill {plan.Skill}");
        }
        var caravanT = g.Db.Find(Ids.SquadCaravan);
        Pass(caravanT is not null && caravanT.GetReferences("AI packages").Select(x => x.TargetStringId).SequenceEqual([Ids.AiCaravanPackage])
            && !caravanT.GetReferences("dialog leader").Any(), "the caravan runs its own defend-the-squad package and offers no hiring talk");
        var campT = g.Db.Find(Ids.SquadRivalCamp);
        int rivals = g.Db.Find(Ids.FactionRivals) is { } rf ? rf.GetReferences("relations").Where(x => x.TargetStringId == "204-gamedata.base").Select(x => x.Values.Value0).FirstOrDefault() : 0;
        Pass(campT is { Type: RecordTypes.SQUAD_TEMPLATE } && campT.GetReferences("AI packages").Any(x => g.Db.Find(x.TargetStringId) is { Type: RecordTypes.AI_PACKAGE })
            && campT.GetReferences("leader").Any(x => x.TargetStringId == Ids.RivalCaptain) && rivals <= -30,
            $"rival camp squad resolves with its camp package; Rival Adventurers are hostile to the player ({rivals})");
        var names = Ids.GuildFactions.Select(id => g.Db.Find(id)?.Name ?? "").ToList();
        Pass(names.All(n => n.StartsWith("Adventurers Guild of ", StringComparison.Ordinal)) && names.Distinct().Count() >= 18,
            $"guild factions are named after their towns ({string.Join(", ", names.Take(4))}, ...)");

        var biomeRecords = ours.Where(r => r.Type == (int)RecordTypes.BIOME_GROUP).ToList();
        Pass(biomeRecords.Count > 0 && biomeRecords.All(r => r.References.GetValueOrDefault("homeless spawns")?.Any(x => x.TargetStringId == Ids.SquadWanderers) == true
            && r.References.GetValueOrDefault("homeless spawns")?.Any(x => x.TargetStringId == Ids.SquadRobbers) == true),
            $"world adventurer and robber spawns added to {biomeRecords.Count} biome groups");

        var placed = g.World.Buildings().Where(b => Sites.NumberOf(b.InstanceId) >= 0).ToList();
        Pass(placed.Count == SiteTable.Sites.Length, $"{placed.Count} of {SiteTable.Sites.Length} guild houses placed in the world");
        // 0.4.2: in the base game too (every player's world), and in front of no town gate in either (Clearance, GateLanes).
        var clear = new Clearance(g, GameData.Load(mod, baseGame: true));
        foreach (var b in placed)
        {
            var s = SiteTable.Sites[Sites.NumberOf(b.InstanceId)];
            var blockers = clear.Blockers(SiteTable.Houses[s.House].Vanilla, b.Position.X, b.Position.Z, Fcs.YawOf(b.Rotation));
            Pass(blockers.Count == 0, $"site {s.Number + 1} ({s.Town}) clear of other buildings and town gates, with the author's mods and in the base game"
                + (blockers.Count > 0 ? ": " + string.Join(", ", blockers.Take(3)) : ""));
        }

        var byPlacement = TownBuildings.Build(g.Db, g.World, g.Layouts, g.Terrain.HeightAt, contents: true);
        // Residents edits go only to base-game towns (2026-11-07): a house the author's load order puts in a town-mod town gets its staff from the mod at
        // run time (Staff.Place), as a house claimed by a mission marker always did.
        var baseGame = GameData.LoadBaseGame().Db;
        var townOf = g.World.Towns().ToDictionary(t => t.InstanceId, t => t.TownId);
        foreach (var b in placed)
        {
            var s = SiteTable.Sites[Sites.NumberOf(b.InstanceId)];
            var hit = byPlacement.FirstOrDefault(kv => kv.Value.Any(x => x.InstanceId == b.InstanceId));
            var town = hit.Key is not null && townOf.TryGetValue(hit.Key, out var tid) ? g.Db.Find(tid) : null;
            string staffTemplate = Ids.GuildStaff[s.Number];
            bool staffed = town is not null && town.GetReferences("residents").Any(r => r.TargetStringId == staffTemplate);
            var staff = g.Db.Find(staffTemplate);
            Pass(staff is not null && staff.GetReferences("faction").Any(r => r.TargetStringId == Ids.GuildFactions[s.Number]),
                $"site {s.Number + 1} staff inherit their guild's uniform faction");
            int people = staff is null ? 0 : staff.GetReferences("leader").Concat(staff.GetReferences("squad")).Concat(staff.GetReferences("squad2")).Sum(r => r.Values.Value0);
            int posts = hit.Value?.FirstOrDefault(x => x.InstanceId == b.InstanceId) is { } tb ? tb.Spots.Count(x => x.Kind is HomeSpotKind.Guard or HomeSpotKind.General) : -1;
            var want = StaffPlan.For(posts);
            Pass(staff is not null && people == want.Total && staff.GetBool("dont multiply"),
                $"site {s.Number + 1} staff: {people} people for {posts} posts (receptionist, {want.Guards} guards, {want.Elite} Elite, {want.Adventurers} adventurers, {want.Veterans} veteran)");
            bool modTown = town is not null && baseGame.Find(town.StringId) is null;
            Pass(town is not null && (staffed || modTown), $"site {s.Number + 1} belongs to {town?.Name ?? "no town"}{(town is not null && town.Name != s.Town ? $" (meant for {s.Town})" : "")}, "
                + (modTown ? "a town only a mod adds: the staff are added at run time" : $"unique staff template as residents: {staffed}"));
        }

        HallCheck.Run(outDir, Pass);           // the 20 guild halls (2026-11-07)

        var problems = new List<string>();
        var contracts = File.Exists(contractsPath) ? Contracts.Parse(File.ReadAllText(contractsPath), problems) : [];
        Pass(problems.Count == 0 && contracts.Count > 0, $"contracts.json: {contracts.Count} contracts{(problems.Count > 0 ? ", " + string.Join("; ", problems) : "")}");
        foreach (var c in contracts)
        {
            var want = c.Kind switch
            {
                QuestKind.KillFaction => RecordTypes.FACTION, QuestKind.HuntAnimal => RecordTypes.RACE, QuestKind.BringItems => RecordTypes.ITEM,
                _ => RecordTypes.CHARACTER,
            };
            var r = g.Db.Find(c.Target);
            Pass(r?.Type == want, $"contract {c.Id}: {c.Target} is {(r is null ? "missing" : $"{r.Type} '{r.Name}'")}, wants {want}");
        }

        VanillaCheck.Run(outDir, Pass);       // the data works for a player with no other mods (2026-11-07)
        Pools(g);
        Paths.Run(outDir, Pass);       // every house walkable from its town on the game's navmesh (~2 min)
        Console.WriteLine(failed == 0 ? "ALL PASS" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Every guild's offer pool per rank, from the same <see cref="WorldSources"/> the game builds (design §11.2), e.g. "The Hub, rank F: kill Dust Bandits,
    /// ...; hunt goats; bring 6": at rank F every guild must have at least 3 local kinds (something to kill, to hunt and to bring).
    /// </summary>
    static void Pools(GameData g)
    {
        var buildings = TownBuildings.Build(g.Db, g.World, g.Layouts, g.Terrain.HeightAt, contents: false);
        var biomes = Meitou.Data.Gameplay.BiomeMap.Create(g.Db, WeatherAreas.Load(g.Install));
#if MEITOU_CLASSIC
        var data = Meitou.Simulation.PopulationData.Create(g.Db, g.World.Towns(), biomes: biomes, buildings: buildings);
#else
        var data = Meitou.Simulation.Population.PopulationData.Create(g.Db, g.World.Towns(), biomes: biomes, buildings: buildings);
#endif
        int player = data.Relations.IndexOf("204-gamedata.base");
        var sources = new WorldSources(data, player);
        Console.WriteLine($"     world sources: {sources.Summary}");
        var tuning = new Tuning();
        foreach (var b in g.World.Buildings().Where(b => Sites.NumberOf(b.InstanceId) >= 0).OrderBy(b => Sites.NumberOf(b.InstanceId)))
        {
            var s = SiteTable.Sites[Sites.NumberOf(b.InstanceId)];
            foreach (var rank in Enum.GetValues<Rank>())
            {
                var c = sources.For(b.Position.X, b.Position.Z, rank, tuning.ReachOf(rank), _ => true).Where(x => OfferBuilder.Allowed(x, rank)).ToList();
                string Names(QuestKind k) => string.Join(", ", c.Where(x => x.Kind == k).Select(x => x.Name).Take(6)) + (c.Count(x => x.Kind == k) > 6 ? $" +{c.Count(x => x.Kind == k) - 6}" : "");
                int kinds = new[] { QuestKind.KillFaction, QuestKind.HuntAnimal, QuestKind.BringItems }.Count(k => c.Any(x => x.Kind == k));
                if (rank == Rank.F) Pass(kinds >= 3, $"{s.Town}, rank F: {kinds} local kinds");
                if (rank is Rank.F or Rank.C or Rank.S)
                    Console.WriteLine($"     {s.Town}, rank {rank}: kill [{Names(QuestKind.KillFaction)}]; hunt [{Names(QuestKind.HuntAnimal)}]; "
                        + $"bring {c.Count(x => x.Kind == QuestKind.BringItems)}; bosses [{Names(QuestKind.Boss)}]");
            }
        }
    }
}
