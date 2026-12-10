using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Economy;
using Meitou.Data.World;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// The world's quest sources (design §6 "Offer kinds"), read from the merged data once per world: which squads and animals spawn in each zone (the
/// zone's biome group: its homeless spawns and its nests' roaming squads), what each town's shops sell, and where each hostile unique lives. Works on
/// <see cref="PopulationData"/> alone, so the offline check builds exactly the lists the game will.
/// </summary>
public sealed class WorldSources
{
    /// <summary>A squad that spawns in a biome group: its faction, whether it is animals (and their race), how dangerous.</summary>
    public sealed record Spawn(string Template, int Faction, bool Animal, string Race, string RaceName, double Danger);

    /// <summary>The items an item quest may ask for, from the lowest rank that may get it (rank-tiered, design §6).</summary>
    public static readonly (string Item, Rank Rank)[] Goods =
    [
        ("1965-gamedata.base", Rank.F), ("42158-gamedata.base", Rank.F), ("584-gamedata.base", Rank.F), ("2292-gamedata.base", Rank.F),
        ("1946-gamedata.base", Rank.F), ("1016-gamedata.base", Rank.F), ("42159-gamedata.base", Rank.E), ("580-gamedata.base", Rank.E),
        ("209-gamedata.base", Rank.E), ("1515-gamedata.base", Rank.E), ("2289-gamedata.base", Rank.D), ("42164-gamedata.base", Rank.D),
        ("1015-gamedata.base", Rank.D), ("2288-gamedata.base", Rank.C), ("1359-gamedata.base", Rank.B),
    ];

    readonly PopulationData data;
    readonly GameDatabase db;
    readonly int player;
    readonly HashSet<int> ours;
    readonly Dictionary<int, List<Spawn>> byGroup = [];
    readonly Dictionary<string, SquadTemplate?> templates = new(StringComparer.Ordinal);
    readonly List<(string Id, string Name, Vector2 Home, int Faction, double Danger)> uniques = [];
    readonly List<(Vector2 At, HashSet<string> Items)> shops = [];

    public WorldSources(PopulationData data, int playerFaction)
    {
        this.data = data;
        db = data.Db;
        player = playerFaction;
        ours = [.. new[] { Ids.FactionGuild, Ids.FactionWanderers, Ids.FactionRivals, Ids.FactionExaminers, Ids.FactionRobbers }
            .Concat(Ids.GuildFactions)
            .Select(data.Relations.IndexOf).Where(i => i >= 0)];
        foreach (var site in data.Sites) ReadSite(site);
    }

    /// <summary>A record by id; null for an empty id (some data lists carry links with no target).</summary>
    GameRecord? Find(string? id) => string.IsNullOrEmpty(id) ? null : db.Find(id);

    SquadTemplate? Template(string? id) =>
#if MEITOU_CLASSIC
        string.IsNullOrEmpty(id) ? null : templates.TryGetValue(id, out var t) ? t : templates[id] = db.Find(id) is { Type: FcsRecordType.SQUAD_TEMPLATE or FcsRecordType.UNIQUE_SQUAD_TEMPLATE } r
#else
        string.IsNullOrEmpty(id) ? null : templates.TryGetValue(id, out var t) ? t : templates[id] = db.Find(id) is { Type: FcsRecordType.SquadTemplate or FcsRecordType.UniqueSquadTemplate } r
#endif
            ? SquadTemplate.From(r) : null;

    static IEnumerable<RecordLink> People(SquadTemplate t) =>
        (t.Leader is { } l ? [l] : Array.Empty<RecordLink>()).Concat(t.Squad).Concat(t.Squad2).Concat(t.ChooseFrom);

    double Danger(IEnumerable<string> characters)
    {
        var levels = characters.Select(Find).OfType<GameRecord>().Select(c => c.GetInt("combat stats", 20)).ToList();
        return Rewards.DangerOf(levels.Count > 0 ? levels.Average() : 20);
    }

    /// <summary>The town's shops (for item quests) and the hostile uniques living there (for bosses).</summary>
    void ReadSite(TownSite site)
    {
        int f = site.Index < data.SiteFactions.Count ? data.SiteFactions[site.Index] : -1;
        var faction = f >= 0 && f < data.Factions.Count ? data.Factions[f] : null;
        var links = ResidentHomes.Entries(site.Town, faction).Concat(PopulationSystem.BarEntries(site.Town, faction)).Concat(site.Town.RoamingSquads);
        var at = new Vector2(site.Position.X, site.Position.Z);
        var sold = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            if (Template(link.Id) is not { } t) continue;
            if (t.IsTrader)
                foreach (var v in t.Vendors)
#if MEITOU_CLASSIC
                    if (Find(v.Id) is { Type: FcsRecordType.VENDOR_LIST } vl)
#else
                    if (Find(v.Id) is { Type: FcsRecordType.VendorList } vl)
#endif
                        foreach (var e in VendorList.From(db, vl).Entries) sold.Add(e.Id);
            int tf = data.SpawnFactionOf(t, f >= 0 ? f : null);
            foreach (var p in People(t))
                if (Find(p.Id) is { } c && UniqueCharacters.IsUnique(c) && !uniques.Exists(u => u.Id == c.StringId))
                    uniques.Add((c.StringId, c.Name, at, tf, Danger([c.StringId])));
        }
        if (sold.Count > 0) shops.Add((at, sold));
    }

    List<Spawn> SpawnsOf(int group)
    {
        if (byGroup.TryGetValue(group, out var list)) return list;
        list = byGroup[group] = [];
        if (data.Biomes is not { } map || group < 0 || group >= map.Groups.Count) return list;
        var g = map.Groups[group];
        foreach (var link in g.HomelessSpawns) Add(list, link.Id, null);
        foreach (var nest in g.Nests)
#if MEITOU_CLASSIC
            if (Find(nest.Id) is { Type: FcsRecordType.TOWN } nr)
#else
            if (Find(nest.Id) is { Type: FcsRecordType.Town } nr)
#endif
            {
                var town = TownData.From(nr);
                int nf = town.Faction is { } id ? data.Relations.IndexOf(id) : -1;
                foreach (var rs in town.RoamingSquads) Add(list, rs.Id, nf >= 0 ? nf : null);
            }
        return list;
    }

    void Add(List<Spawn> list, string? templateId, int? nestFaction)
    {
        if (Template(templateId) is not { } t) return;
        int f = data.SpawnFactionOf(t, nestFaction);
        var people = People(t).Select(p => p.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
        if (people.Count > 0) { list.Add(new Spawn(t.Id, f, false, "", "", Danger(people))); return; }
        foreach (var a in t.Animals.Concat(t.Animals2))
            if (Find(a.Id) is { } animal && animal.GetReferences("race").FirstOrDefault(r => r.Values.Value0 > 0) is { } race && Find(race.TargetStringId) is { } rr)
                list.Add(new Spawn(t.Id, f, true, rr.StringId, rr.Name, Rewards.DangerOf(animal.GetInt("combat stats", 25))));
    }

    static Vector2 CentreOf((int X, int Z) zone) => new((zone.X - 32 + 0.5f) * Zones.Size, (zone.Z - 32 + 0.5f) * Zones.Size);

    /// <summary>
    /// The candidates of a guild at (x, z) for <paramref name="rank"/> within <paramref name="reach"/> zones: each hostile faction and each animal race
    /// that spawns there (at the nearest zone where it does), every hostile unique whose home is there and who is still alive, and the rank's goods
    /// (twice as likely when a shop within reach sells them).
    /// </summary>
    public List<Candidate> For(float x, float z, Rank rank, int reach, Func<string, bool> alive)
    {
        var home = Zones.Of(x, z);
        int r = Math.Min(reach, 64);
        var zones = new List<(int X, int Z)>();
        for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
                if (home.X + dx is >= 0 and < 64 && home.Z + dz is >= 0 and < 64) zones.Add((home.X + dx, home.Z + dz));
        zones.Sort((a, b) => Zones.Distance(home, a).CompareTo(Zones.Distance(home, b)) is var c and not 0 ? c : (a.Z * 64 + a.X).CompareTo(b.Z * 64 + b.X));
        var kill = new Dictionary<int, Candidate>();
        var hunt = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        foreach (var zone in zones)
        {
            int g = data.Biomes?.GroupOf(zone.X, zone.Z) ?? -1;
            if (g < 0) continue;
            var at = CentreOf(zone);
            foreach (var s in SpawnsOf(g))
            {
                // Where: the nearest zone it spawns in. How dangerous: its easiest squad within reach (any member counts toward the quest).
                if (s.Animal)
                {
                    if (!hunt.TryGetValue(s.Race, out var h)) hunt[s.Race] = new Candidate(QuestKind.HuntAnimal, s.Race, s.RaceName, at.X, at.Y, s.Danger);
                    else if (s.Danger < h.Danger) hunt[s.Race] = h with { Danger = s.Danger };
                }
                else if (s.Faction >= 0 && s.Faction != player && !ours.Contains(s.Faction) && data.Relations.IsHostile(s.Faction, player))
                {
                    if (!kill.TryGetValue(s.Faction, out var k))
                        kill[s.Faction] = new Candidate(QuestKind.KillFaction, data.Factions[s.Faction].Id, data.Factions[s.Faction].Name, at.X, at.Y, s.Danger);
                    else if (s.Danger < k.Danger) kill[s.Faction] = k with { Danger = s.Danger };
                }
            }
        }
        var list = new List<Candidate>(kill.Values.Concat(hunt.Values));
        foreach (var u in uniques)
            if (alive(u.Id) && u.Faction >= 0 && data.Relations.IsHostile(u.Faction, player) && Zones.Distance(home, Zones.Of(u.Home.X, u.Home.Y)) <= reach)
                list.Add(new Candidate(QuestKind.Boss, u.Id, u.Name, u.Home.X, u.Home.Y, u.Danger, Rank.C));
        foreach (var (item, min) in Goods)
        {
            if (min > rank || Find(item) is not { } rec) continue;
            bool local = shops.Exists(s => s.Items.Contains(item) && Zones.Distance(home, Zones.Of(s.At.X, s.At.Y)) <= reach);
            list.Add(new Candidate(QuestKind.BringItems, item, rec.Name, x, z, MinRank: min, Anywhere: true, Value: Math.Max(1, rec.GetInt("value", 10)),
                Weight: local ? 2 : 1));
        }
        return list;
    }

    /// <summary>The log line. Biome groups are read when a board first asks for them, so at the world's start their count is still 0 (it read as "0 biome groups read").</summary>
    public string Summary => $"{uniques.Count} uniques with a home, {shops.Count} towns with shops, {data.Biomes?.Groups.Count ?? 0} biome groups"
        + (byGroup.Count > 0 ? $" ({byGroup.Count} read so far)" : " (read as boards ask)");
}
