using System.Numerics;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// The stair warden and the trial officiant (0.5): their own 2-member squad (<see cref="Ids.SquadTrialStaff"/>), put into the world while one of yours is
/// within 300 m of a guild with trial rules on, and taken out again when nobody of yours is within 400 m (as robbers and camps are). They come into the
/// world outside the hall's main door (a squad loaded inside a house can be stood on any storey) and are walked to their spots: the warden to the foot of
/// the stairs, the officiant onto the trial floor (trialfloors.json, made by GuildQuestsTools). The officiant is protected by <see cref="FightRules"/>.
/// No save state: a dead warden is simply back on the next visit. Their talk (dialogue effects) goes to <see cref="FloorTrialPart"/>.
/// </summary>
sealed class TrialStaffPart(GuildSystem sys) : IGuildPart
{
    /// <summary>World units: put in within 300 m of one of yours, taken out beyond 400 m; a member counts as at its spot within 2 m.</summary>
    const float SpawnUnits = 3000, LeaveUnits = 4000, AtSpot = 20;
    /// <summary>Metres out of the door where they come into the world.</summary>
    const float ArriveMetres = 25;
    /// <summary>A walk order is sent again after this many ticks if the member is still not at its spot.</summary>
    const long ReorderTicks = 300;

    Dictionary<int, TrialFloor> floors = [];
    readonly Dictionary<CharacterId, long> ordered = [];
    int spawned;
    bool warnedTemplate;
    /// <summary>Guilds already logged as having no open ground outside the door (said once a session).</summary>
    readonly HashSet<int> noGround = [];

    internal static TrialStaffPart? Current;

    public void Start(World world)
    {
        Current = this;
        floors = Load();
        var without = sys.Sites.Where(s => !floors.ContainsKey(s.Index)).Select(s => s.TownName).ToList();
        GuildQuestsMod.Log($"trial floors: {floors.Count} halls" + (without.Count > 0 ? $"; no trial floor at {string.Join(", ", without)}" : ""));
    }

    static Dictionary<int, TrialFloor> Load()
    {
        if (GuildQuestsMod.Context is not { } c) return [];
        string path = Path.Combine(c.Folder, TrialFloorSpots.File);
        if (!File.Exists(path)) { c.LogError($"{TrialFloorSpots.File} not found: no trial floors (reinstall the mod)"); return []; }
        try
        {
            var got = TrialFloorSpots.Parse(File.ReadAllText(path), out var problems);
            foreach (var p in problems) c.LogError(p);
            return got;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            c.LogError($"{TrialFloorSpots.File} unreadable ({e.Message}): no trial floors");
            return [];
        }
    }

    /// <summary>
    /// The trial floor of <paramref name="site"/> to fight on (0.7.7): the first DRY one of the hall's floors at the height the house stands at now
    /// (<see cref="TrialWater.Choose"/>; the game stands a house on its ground, another mod's ground or the level editor can move it), null when the hall
    /// has none or every one is under water (<see cref="Flooded"/>). A basement under the world's one water level is flooded, and in deep water nobody can
    /// be hit in melee (0.7.7: Bad Teeth, player report 2026-12-16).
    /// </summary>
    internal TrialFloor? FloorOf(int site)
    {
        if (!floors.TryGetValue(site, out var floor)) return null;
        // The site by index without a lambda (asked in the guild's steps; allocates nothing).
        GuildSite? at = null;
        var all = sys.Sites;
        for (int i = 0; i < all.Count; i++)
            if (all[i].Index == site) { at = all[i]; break; }
        if (at is null) return floor;
        var chosen = TrialWater.Choose(floor, at.Position.Y);
        if (ReferenceEquals(chosen, floor)) { told.Remove(site); return floor; }
        if (!told.TryGetValue(site, out var said) || !ReferenceEquals(said, chosen))
        {
            told[site] = chosen;
            GuildQuestsMod.Log(chosen is null
                ? $"trial floors: every trial floor of the {at.TownName} guild is under water (house at {at.Position.Y / 10:0.0} m, water at {TrialWater.Level / 10:0.0} m): no trial there"
                : $"trial floors: the {(floor.FloorY < 0 ? "basement" : "upper floor")} of the {at.TownName} guild is under water by {TrialWater.Depth(floor, at.Position.Y) / 10:0.0} m "
                  + $"(house at {at.Position.Y / 10:0.0} m): the trial is on its {(chosen.FloorY < 0 ? "basement" : "upper floor")}");
        }
        return chosen;
    }

    /// <summary>The hall has trial floors, but every one is under water where its house stands now (<see cref="FloorOf"/> is null for it).</summary>
    internal bool Flooded(int site) => floors.ContainsKey(site) && FloorOf(site) is null;

    /// <summary>What <see cref="FloorOf"/> last logged for a hall whose first floor is wet (logged again only when it changes).</summary>
    readonly Dictionary<int, TrialFloor?> told = [];

    /// <summary>A trial floor spot of <paramref name="site"/> in the world.</summary>
    internal static Vector3 World(GuildSite site, Vector3 local) => TrialFloorSpots.ToWorld(local, site.Position, site.House.Yaw);

    IEnumerable<Platoon> StaffAt(World world, GuildSite site) =>
        world.Platoons.All.Where(p => Ids.IsTrialStaffSquad(p.TemplateId) && p.Origin == site.Town).OrderBy(p => p.Id);

    /// <summary>A loaded member of the site's trial staff with record <paramref name="record"/>, alive and not knocked out (null: none).</summary>
    CharacterId? Member(World world, GuildSite site, string record)
    {
        foreach (var p in StaffAt(world, site))
        {
            if (Spawned.SquadOf(world, p) is not { } squad) continue;
            foreach (var id in squad.Members)
                if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { Medical.Incapacitated: false } c && c.RecordId == record)
                    return id;
        }
        return null;
    }

    internal CharacterId? WardenAt(World world, GuildSite site) => Member(world, site, Ids.Warden);
    internal CharacterId? OfficiantAt(World world, GuildSite site) => Member(world, site, Ids.Officiant);

    /// <summary>The guild whose trial staff holds <paramref name="npc"/> (the one talking), or null.</summary>
    internal GuildSite? SiteOfTalker(World world, CharacterId npc)
    {
        foreach (var site in sys.Sites)
            foreach (var p in StaffAt(world, site))
                if (Spawned.SquadOf(world, p) is { } squad && squad.Members.Contains(npc)) return site;
        return null;
    }

    public void Slow(World world)
    {
        var officiants = new List<CharacterId>();
        foreach (var site in sys.Sites)
        {
            var staff = StaffAt(world, site).ToList();
            if (FloorOf(site.Index) is not { } floor || !sys.Tuning.Trials)
            {
                foreach (var p in staff.Where(p => Spawned.Unseen(world, p))) Spawned.Remove(world, sys.Population, p);
                continue;
            }
            float near = Spawned.PlayerDistance(world, new Vector2(site.Position.X, site.Position.Z));
            // A second squad for one guild (a save brought one back while another was put in): the extra goes once out of sight.
            foreach (var extra in staff.Skip(1).Where(p => Spawned.Unseen(world, p)).ToList()) Spawned.Remove(world, sys.Population, extra);
            var own = staff.FirstOrDefault();
            if (own is null)
            {
                if (near <= SpawnUnits) Put(world, site, floor);
                continue;
            }
            if (near > LeaveUnits && Spawned.PlayerDistance(world, own.Position) > LeaveUnits) { Spawned.Remove(world, sys.Population, own); continue; }
            if (Spawned.SquadOf(world, own) is not { } squad) continue;
            foreach (var id in squad.Members)
            {
                if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } c || c.Medical is not { Incapacitated: false }) continue;
                bool officiant = c.RecordId == Ids.Officiant;
                if (officiant) officiants.Add(id);
                if (c.InCombat) continue;
                var spot = World(site, officiant ? floor.Officiant : floor.StairFoot);
                if (Vector3.Distance(world.Characters.Next[slot].Position, spot) <= AtSpot) continue;
                if (ordered.TryGetValue(id, out long tick) && world.Tick - tick < ReorderTicks) continue;
                ordered[id] = world.Tick;
                world.Defer(new MoveOrder([id], spot) { Tick = world.Tick + 1 });
            }
        }
        FightRules.SetProtected(world, officiants);
        foreach (var gone in ordered.Keys.Where(id => !world.Characters.TryResolveNext(id, out _)).ToList()) ordered.Remove(gone);
    }

    /// <summary>Puts the site's trial staff into the world outside its main door, with the guild's own faction (their blows and its reputation rules).</summary>
    void Put(World world, GuildSite site, TrialFloor floor)
    {
        if (sys.Data.Db.Find(Ids.SquadTrialStaff) is null)
        {
            if (!warnedTemplate) { warnedTemplate = true; GuildQuestsMod.LogError("trial staff unavailable: the trial staff squad is not in the data (is GuildQuests.mod up to date?)"); }
            return;
        }
        int faction = sys.Data.Relations.IndexOf(Ids.GuildFactions[site.Index]);
        if (faction < 0) faction = sys.Data.Relations.IndexOf(Ids.FactionGuild);
        // Out of the main door on open ground (DoorApproach, 2026-11-10): the old spot could be a wall top or a roof, where the game makes a squad's
        // people with no way down to the door.
        if (DoorApproach.Outside(world.Walkability, site, floor, ArriveMetres) is not { } at)
        {
            if (noGround.Add(site.Index)) GuildQuestsMod.LogError($"trial staff of {site.TownName}: no open ground outside the guild's door; not put in");
            return;
        }
        ulong key = Rng.Mix(Rng.StableHash($"gq:trialstaff:{site.Index}") ^ (ulong)world.Platoons.NextId() << 8);
        if (Spawned.Add(world, sys, Ids.SquadTrialStaff, site.Town, faction, at, key, hold: true) is not null) spawned++;
    }

    public string? Describe(World world)
    {
        int out_ = sys.Sites.Count(s => StaffAt(world, s).Any());
        return $"trial staff at {out_} guilds ({spawned} put in this session), {floors.Count} trial floors; {FightRules.Describe()}";
    }

    public void Hash(ref StateHasher h) => h.Add(floors.Count);

    // ---- their talk (DIALOG_ACTION codes, serial dialogue step; the speaker is the NPC, the target the player character) ----

    internal static void OnAsk(DialogueAct a) => Talk(a, (part, site) => part.Ask(a.World, site));
    internal static void OnSendDown(DialogueAct a) => Talk(a, (part, site) => part.SendDown(a.World, site));
    internal static void OnBegin(DialogueAct a) => Talk(a, (part, site) => part.Begin(a.World, site));

    static void Talk(DialogueAct a, Action<FloorTrialPart, GuildSite> act)
    {
        try
        {
            if (GuildSystem.Current is not { } sys || Current is not { } staff || sys.Part<FloorTrialPart>() is not { } floors) return;
            if (staff.SiteOfTalker(a.World, a.Speaker) is not { } site) { a.World.Post("This one isn't a guild's trial staff."); return; }
            act(floors, site);
        }
        catch (Exception e) { GuildQuestsMod.LogError($"trial staff talk: {e.GetBaseException().Message}"); }
    }
}
