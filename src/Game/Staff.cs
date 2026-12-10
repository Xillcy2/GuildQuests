using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Trading;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// The guild staff (receptionist, guards, Guild Elite: one squad) in towns the save had already made before the mod (design §4). A new town makes them itself from our TOWN
/// residents edits. A town the save holds never makes residents again (PopulationSystem.cs:492), so for each such guild town with neither squad
/// there, this places the squad once: an unloaded persistent platoon outside the guild house; the tick it loads (our Inputs, before the AI's first
/// look) it is made a town resident of the guild house (HomeBuilding, pinned, stored), moved onto the house's nodes, and remembered in the save.
/// Never in a town that is not held yet (a pinned platoon would stop the town making its residents) and never where the game made one.
/// </summary>
static class Staff
{
    /// <summary>A platoon we added and have not pinned yet: session only (an unloaded platoon is not saved, so a save before it loads places it again).</summary>
    sealed record Pending(int Platoon, int Site, string Template, string Key);
    static readonly List<Pending> pending = [];

    static readonly Dictionary<int, long> shopless = [];
    /// <summary>Planned members of each staff template (fixed counts, never multiplied), and the platoons marked to be made afresh this session.</summary>
    static readonly Dictionary<string, int> planned = new(StringComparer.Ordinal);
    static readonly HashSet<int> marked = [];
    /// <summary>Per guild site: its staff squad's living members and the planned number, for the F10 line (sim thread writes, host thread reads).</summary>
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (int Living, int Planned)> Counts = new();

    internal static void Reset() { pending.Clear(); shopless.Clear(); planned.Clear(); marked.Clear(); Counts.Clear(); }

    /// <summary>Whether the town has made its residents (it never makes them again). A nest marker never makes residents: we always place there.</summary>
    static bool Held(World world, PopulationSystem pop, PopulationData data, int town) =>
        data.Sites[town].Town.Type is TownType.NestMarker || pop.PoolsOf(town) is { Started: true }
        || world.Platoons.All.Any(p => p.Pinned && p.Origin == town && !p.Unmade);

    static bool Present(World world, int town, string template) =>
        world.Squads.All.Any(s => s.Town == town && s.TemplateId == template && s.Members.Count > 0)
        || world.Platoons.All.Any(p => p.Origin == town && p.TemplateId == template && !p.Dead);

    /// <summary>Every 60 ticks (serial): add what is missing.</summary>
    internal static void Step(World world, PopulationSystem? pop, PopulationData data, IReadOnlyList<GuildSite> sites, GuildState state, Action<string> log)
    {
        if (pop is null) return;
        foreach (var site in sites)
        {
            string template = StaffTemplate(site.Index);
            ReassignExistingStaff(world, data, site);
            Place(world, pop, data, site, template, state.StaffPlaced, "staff", log);
            Grow(world, pop, data, site, log);
        }
    }

    /// <summary>The members a staff template plans (its counts are fixed and never multiplied, so this is exact); 0 for a template not in the data.</summary>
    static int Planned(World world, PopulationSystem pop, PopulationData data, string template)
    {
        if (planned.TryGetValue(template, out int n)) return n;
        if (data.Db.Find(template) is not { } rec) return planned[template] = 0;
        return planned[template] = SquadFactory.Plan(data.Db, SquadTemplate.From(rec), pop.Settings.SquadSizeMultiplier, world.Seed, 1, pop.States).TotalMembers;
    }

    /// <summary>The living members of a platoon that is not in the world (its stored characters, or its save's), or -1 when it holds neither.</summary>
    static int Living(Platoon p) =>
        p.Stored is { } stored ? stored.Members.Count(m => m.Cold.Medical is not { Dead: true })
        : p.Saved is { } saved ? saved.Members.Count(m => !m.Dead && !m.Gone) : -1;

    /// <summary>
    /// The guild takes on its rank and file, and replaces its fallen (2026-11-07): a staff squad of this guild's town that is out of the world (no one of
    /// yours is near) and smaller than its template plans (made before the guilds grew), or with half its people or more dead, is marked to be made
    /// afresh from its template the next time it comes into the world: the town's own regeneration (PopulationRoaming.Activate -> Regenerate), which
    /// keeps its home and hands its shop's stock to the new squad. Its old characters are gone (the receptionist is a new face). Never while it is in the
    /// world, never twice in a session for one platoon, never for a save's never-made squad (that one is made from the template already).
    /// </summary>
    static void Grow(World world, PopulationSystem pop, PopulationData data, GuildSite site, Action<string> log)
    {
        foreach (var p in world.Platoons.All)
        {
            if (p.Origin != site.Town || !Ids.IsStaffSquad(p.TemplateId) || p.Dead || p.Unmade) continue;
            int want = Planned(world, pop, data, p.TemplateId);
            if (p.State == PlatoonState.Loaded && world.Squads.Find(p.SquadId) is { } live)
            {
                Counts[site.Index] = (live.Members.Count(m => world.Characters.TryResolveNext(m, out int sl) && world.Characters.Cold(sl)?.Medical is not { Dead: true }), want);
                continue;
            }
            // Only a squad whose home is known: the fresh one is made at its home (a stored one's building, a save's own home record).
            if (p.State != PlatoonState.Unloaded || !p.Pinned || want <= 0 || p.Stored is { HomeBuilding: null } || p.Stored is null && p.Saved is null) continue;
            int living = Living(p);
            Counts[site.Index] = (living, want);
            bool small = p.Size < want, depleted = living >= 0 && living * 2 < want;
            if (!small && !depleted || p.Regenerate || !marked.Add(p.Id)) continue;
            p.Regenerate = true;
            log(small ? $"staff of {site.TownName}: the rank and file join when you next arrive ({p.Size} -> {want} people)"
                : $"staff of {site.TownName}: {want - Math.Max(0, living)} fallen replaced when you next arrive");
        }
    }

    internal static string StaffTemplate(int site) => site >= 0 && site < Ids.GuildStaff.Length ? Ids.GuildStaff[site] : Ids.SquadStaff;

    /// <summary>Apply the site-specific faction to saved residents produced by the older shared staff template.</summary>
    static void ReassignExistingStaff(World world, PopulationData data, GuildSite site)
    {
        int faction = data.Relations.IndexOf(Ids.GuildFactions[site.Index]);
        if (faction < 0) return;
        bool GuildTemplate(string? id) => id == Ids.SquadStaff || Array.IndexOf(Ids.GuildStaff, id) >= 0;
        foreach (var squad in world.Squads.All.Where(s => s.Town == site.Town && GuildTemplate(s.TemplateId)))
        {
            foreach (var member in squad.Members)
                if (world.Characters.TryResolveNext(member, out int slot) && world.Characters.Cold(slot) is { } character)
                    character.Faction = faction;
        }
    }

    static void Place(World world, PopulationSystem pop, PopulationData data, GuildSite site, string template, HashSet<string> placed, string what,
        Action<string> log)
    {
        string key = site.TownRecord;
        if (placed.Contains(key) || pending.Exists(p => p.Site == site.Index && p.Template == template) || !Held(world, pop, data, site.Town)) return;
        if (Present(world, site.Town, template)) { placed.Add(key); return; }       // the game made them (or a load brought ours back)
        if (data.Db.Find(template) is not { } rec) { log($"{what}: record {template} not in the data"); placed.Add(key); return; }
        var t = SquadTemplate.From(rec);
        int id = world.Platoons.NextId();
        ulong planKey = Rng.Mix(Rng.StableHash($"gq:{template}:{key}") ^ (ulong)id << 8);
        var plan = SquadFactory.Plan(data.Db, t, pop.Settings.SquadSizeMultiplier, world.Seed, planKey, pop.States);
        var door = new Vector2(site.Position.X, site.Position.Z) + new Vector2(MathF.Sin(site.House.Yaw), MathF.Cos(site.House.Yaw)) * 120;
        if (!WalkableSpots.Nearest(world.Walkability, door, out var at, 400)) at = door;
        int faction = data.SpawnFactionOf(t, site.Town < data.SiteFactions.Count ? data.SiteFactions[site.Town] : null);
        var (package, job) = PlatoonPackage.For(data, t, faction);
        world.Platoons.Add(NewPlatoon.Make(id, site.Town, t.Id, faction, planKey, plan.TotalMembers, at, package, job, persistent: true));
        pending.Add(new Pending(id, site.Index, template, key));
        log($"{what} added to {site.TownName} (platoon {id}, {plan.TotalMembers} people)");
    }

    /// <summary>
    /// Every tick in the guild system's Inputs: a pending platoon that loaded this tick becomes a resident of its guild house, before the AI's first
    /// look at it (AiSystem.Attach). Its members go to the house's nodes (shopkeeper node first for the leader).
    /// </summary>
    internal static void PinLoaded(World world, PopulationData data, IReadOnlyList<GuildSite> sites, GuildState state, Action<string> log)
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var p = pending[i];
            if (world.Platoons.Find(p.Platoon) is not { } platoon) { pending.RemoveAt(i); continue; }
            if (platoon.State != PlatoonState.Loaded || world.Squads.Find(platoon.SquadId) is not { } sq) continue;
            if (sites.FirstOrDefault(s => s.Index == p.Site) is not { } site) { pending.RemoveAt(i); continue; }
            var house = site.House;
            sq.HomeBuilding = house;
            sq.Pinned = true;
            sq.HomeCentre = new(house.Position.X, house.Position.Z);
            sq.HomeRadius = 40;
            platoon.Stored = new StoredSquad { Name = sq.Name, Pinned = true, HomeBuilding = house };
            if (data.Db.Find(p.Template) is { } rec) world.Fixtures.NoteAssigned(house.Key, SquadTemplate.From(rec));
            Indoors(world, sq, house);
            state.StaffPlaced.Add(p.Key);
            pending.RemoveAt(i);
            log($"staff of {site.TownName} now live in the guild house");
        }
    }

    /// <summary>
    /// Stands the members on the house's posts, one each as far as they go (2026-11-07; before, everyone went down one list and two people could share a
    /// spot while posts stood empty): the leader at the counter (a shopkeeper node), then the others on the guard posts, then the general nodes; more
    /// people than posts share them from the top again.
    /// </summary>
    static void Indoors(World world, Squad sq, Meitou.Data.World.TownBuilding house)
    {
        var counter = house.Spots.Where(s => s.NodeType == NodeShopkeeper).ToList();
        // Not the turret, use or light nodes: those are on roofs, at machines and on walls.
        var posts = house.Spots.Where(s => s.NodeType == NodeGuardPost).Concat(house.Spots.Where(s => s.NodeType == NodeGeneral)).ToList();
        if (posts.Count == 0) posts = counter;
        int k = 0;
        foreach (var member in sq.Members.OrderBy(m => m == sq.Leader ? 0 : 1))
        {
            if (!world.Characters.TryResolveNext(member, out int slot)) continue;
            var at = member == sq.Leader && counter.Count > 0 ? counter[0].Position
                : posts.Count > 0 ? posts[k++ % posts.Count].Position : house.Position;
            TaskStart.Stand(world.Characters, slot);
            world.Characters.Next[slot].Position = new(at.X, world.Walkability.GroundHeight(at.X, at.Z, at.Y + 10), at.Z);
        }
    }

    /// <summary>BUILDING <c>node type</c> values (TownBuildings.cs: 0 shopkeeper, 1 general, 2 guard post).</summary>
    const int NodeShopkeeper = 0, NodeGeneral = 1, NodeGuardPost = 2;

    /// <summary>A trader squad of ours whose house gave it no shop (no stock container in the layout): a squad shop filled from its own template.</summary>
    internal static void EnsureShop(World world, TradeSystem? trade, PopulationData data)
    {
        if (trade is null) return;
        foreach (var sq in world.Squads.All)
        {
            if (!Ids.IsStaffSquad(sq.TemplateId) || sq.Shop is not null || sq.HomeBuilding is null) { shopless.Remove(sq.Id); continue; }
            // The trade system makes a building shop itself within 15 ticks when the house has a stock container: give it 120 ticks first.
            if (!shopless.TryGetValue(sq.Id, out long since)) { shopless[sq.Id] = world.Tick; continue; }
            if (world.Tick - since < 120 || data.Db.Find(sq.TemplateId) is not { } rec) continue;
            var t = SquadTemplate.From(rec);
            if (!t.HasShop) continue;
            sq.Shop = new Shop { Terms = new Trader(sq.Town, sq.Faction, t.BuyMult, t.BuysStolen, t.BuysIllegal) };
            if (ShopFill.Fill(world, sq.Shop, t, trade.Market(world), data, world.Seed, (ulong)sq.Id, specials: true) is { } purse) sq.Money = purse;
            sq.Shop.NextRestockTick = world.Tick + (long)(t.VendorsRefreshTime / BodySystem.HoursPerTick);
        }
    }
}
