using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using GuildQuests.Core;
using GuildQuests.Ui;

namespace GuildQuests.Game;

/// <summary>
/// The trial fight upstairs (0.5). The stair warden clears you (<see cref="Ask"/>: <see cref="FloorRules.Check"/>), the first three of yours to reach the
/// trial floor become the fighters (<see cref="StairGate"/> turns back the rest), the officiant starts the fight (<see cref="Begin"/>): three examiners of
/// the town's style, fight n's skill and gear, come in by the door and walk up; when they are on the floor the examiners' faction turns hostile and only
/// the participants may fight (<see cref="FightRules"/>). A fighter or examiner who goes down, or leaves the floor, is out for the rest of the fight
/// (benched: still protected, no fight with them allowed; review 2026-11-09: a knock-out is short when no blow lands on the downed, so "all down at
/// once" could stall to the time limit). All examiners out: won (the guild's seal, a win, the rank by wins). All your fighters out: lost (that guild
/// waits <see cref="Tuning.RetryHours"/>). Called off (no loss, no wait) when the examiners never arrive, the fight runs too long, or a save is loaded
/// mid-fight. The end is one serial step, as 0.4's trial ended: relation back, fight memory cleared, everyone who fought stopped and healed next tick,
/// examiners walked out and removed out of sight, boards and map published again; then a short cool-down (<see cref="CoolDownHours"/>) in which all
/// of them stay benched and are stopped each tick, so an attack decided before the end cannot restart the fight unprotected.
/// </summary>
/// <remarks>
/// Timings in game hours (World.SecondsPerGameHour is 109 s of simulation): the spec's "5 game minutes" to arrive and "60 game seconds" to gather would be
/// 9 s and 2 s, too short to walk 70 m and climb the stairs; here 1 h to arrive (about 110 s), a quarter hour to gather the rest after the first is up,
/// and 3 h for the fight itself. A running fight is written into the save's "trial" section (site, the relation before, the start), so a load puts the
/// relation back (it is the world's own state and is saved at -100) and calls the fight off.
/// </remarks>
sealed class FloorTrialPart(GuildSystem sys) : IGuildPart
{
    enum Phase { None, Arriving, Fighting }

    const double ArriveHours = 1, GatherHours = 0.25, FightLimitHours = 3, OffFloorGraceHours = 0.1, LeaveLimitHours = 1;
    /// <summary>The cool-down after a fight: 5 s of simulation (a game hour is 109 s).</summary>
    const double CoolDownHours = 5.0 / 109;
    /// <summary>The examiner faction's relation to the player in the generated data (GuildQuestsTools Generator, "Guild Examiners"): put back whenever it
    /// reads hostile while no fight runs (a save without the mod's data, or a broken section, would otherwise leave it at -100 for good).</summary>
    const float ExaminersDefaultRelation = 0;
    /// <summary>Metres out of the door the examiners come into the world at most (0.4's trial: 70 m outside the house); less where the open ground out of
    /// the door ends sooner (<see cref="DoorApproach"/>).</summary>
    const float ExaminersOutMetres = 70;
    const long ReorderTicks = 300;

    int examinerFaction = -1;
    Phase phase;
    int fightSite = -1, fightNumber, examinerPlatoon = -1;
    /// <summary>Where the running fight's examiners came into the world (they walk back there at the end); null when no fight runs.</summary>
    Vector2? examinersFrom;
    double startedHour = double.NaN, firstArrival = double.NaN, fightStart = double.NaN;
    bool skillsSet;
    readonly List<CharacterId> fightersIn = [];
    readonly List<CharacterId> examiners = [];
    /// <summary>Ticks between two looks for examiners who are not fighting (<see cref="SetOn"/>).</summary>
    const int SetOnTicks = 20;
    long nextSetOn;
    readonly Dictionary<CharacterId, double> examinerOffSince = [];
    readonly Dictionary<CharacterId, long> ordered = [];
    readonly List<(int Platoon, double Hour)> leaving = [];
    readonly StairGate gate = new();
    /// <summary>Everyone who took part in the running fight (never shrinks while it runs) and those out of it: the end's cleanup covers all of them.</summary>
    readonly HashSet<CharacterId> everFought = [], bench = [];
    double coolUntil = double.NaN;

    GuildState State => sys.State;
    internal bool FightRunning => phase != Phase.None;
    /// <summary>The guild whose trial floor has a fight on now (-1: none), for the board's floor line.</summary>
    internal int FightSite => phase != Phase.None ? fightSite : -1;

    /// <summary>A character's key in <see cref="GuildState.Fighters"/> (slot and generation; never saved).</summary>
    internal static long Key(CharacterId id) => ((long)id.Slot << 32) | (uint)id.Generation;
    internal static CharacterId IdOf(long key) => new((int)(key >> 32), (int)(uint)key);

    static TrialStaffPart? Staff => TrialStaffPart.Current;
    static TrialFloor? FloorOf(int site) => Staff?.FloorOf(site);

    /// <summary>Why <paramref name="site"/> has no trial: no floor at all, or every floor under water where its house stands (0.7.7).</summary>
    static string NoFloor(GuildSite site) => Staff?.Flooded(site.Index) == true ? Words.FloorFlooded(site.TownName) : $"The guild of {site.TownName} has no trial floor.";

    // ---- where people are ----

    /// <summary>On <paramref name="site"/>'s trial floor (or the storey just above it): inside that house by the sight map and at the floor's height.</summary>
    internal static bool OnFloor(World world, int slot, GuildSite site, TrialFloor floor) => InHouseAbove(world, slot, site, floor, Math.Min(45, floor.GateHeight));

    /// <summary>
    /// Inside <paramref name="site"/>'s house at or above its trial floor (at most <paramref name="above"/> units over it; float.MaxValue: any floor above).
    /// Inside = the sight map's building of the character (null outdoors or on a roof); while the sight map has no room for the house, within 25 m of it.
    /// </summary>
    internal static bool InHouseAbove(World world, int slot, GuildSite site, TrialFloor floor, float above, bool sightOnly = false)
    {
        var at = world.Characters.Next[slot].Position;
        float floorY = site.Position.Y + floor.FloorY;
        if (at.Y < floorY - TrialFloor.Margin || at.Y > floorY + above) return false;
        if (world.Sight.BuildingOf(slot) is { } key) return key == site.Key;
        float across = Vector2.Distance(new(at.X, at.Z), new(site.Position.X, site.Position.Z));
        // The sight map puts nobody in a building on an upper storey (0.17.2, real run 2026-11-09: three fighters on the floor, walked up or put there,
        // all "no building"), so at the floor's height within the floor's own reach counts as in the house. Close enough that no neighbouring roof is in it.
        if (across <= floor.Reach) return true;
        // While the sight map has no room for the house, within 25 m at the floor's height: only for the fight's own tests. The stair gate passes
        // sightOnly (review 2026-11-09: on a slope or a neighbouring roof the fallback walked people indoors every 2 s).
        return !sightOnly && !world.Sight.HasRoom(site.Key) && across <= 250 && at.Y <= floorY + 35;
    }

    static bool Up(World world, CharacterId id, out int slot) =>
        world.Characters.TryResolveNext(id, out slot) && world.Characters.Cold(slot) is { Medical: { Incapacitated: false, Dead: false } };

    static bool Down(World world, CharacterId id) => !Up(world, id, out _);

    // ---- the warden and the officiant ----

    /// <summary>The warden's check (his dialogue, or the officiant's "is the warden letting us up?"): the answer, and on yes the guild is cleared.</summary>
    internal void Ask(World world, GuildSite site)
    {
        if (!Parts.On(Parts.FightRulesPart))
        {
            world.Post("The trial floor is closed: the mod could not install its trial fight rules on this game version (see the game's log).");
            return;
        }
        if (FloorOf(site.Index) is null) { world.Post(NoFloor(site)); return; }
        double hour = world.GameHours;
        var t = sys.Tuning;
        var r = FloorRules.Check(State, site.Index, hour, t, FightRunning);
        int n = FloorRules.FightNumber(State);
        string say = Words.Floor(r, Ladder.BarOf(n), State.Standing.Reputation, FloorRules.WaitLeft(State, site.Index, hour, t), site.TownName,
            FightRunning ? sys.TownOf(fightSite) : "");
        // 0.6: when he can't let you up here, he names the nearest guild whose trial floor is open to you now.
        if (r is FloorRefusal.AlreadyWon or FloorRefusal.NoQuestHere or FloorRefusal.Waiting
            && FloorRows.NearestOpen(State, sys.CharterGuilds, site.Index, hour, t) is { } open)
            say += " " + Words.OpenElsewhere(open.Town, Words.Direction(site.Position.X, site.Position.Z, open.X, open.Z));
        world.Post(say);
        if (r != FloorRefusal.None) return;
        bool again = State.ClearedSite == site.Index;
        if (!again) FloorRules.Clear(State, site.Index, hour);
        else State.ClearedHour = hour;
        GuildQuestsMod.Log($"trial floors: cleared at {site.TownName} for fight {n}");
    }

    /// <summary>"Send my people back down": the fighter list starts again (only while no fight runs).</summary>
    internal void SendDown(World world, GuildSite site)
    {
        if (State.ClearedSite != site.Index) { world.Post("You aren't cleared for the trial floor here. Ask me first."); return; }
        if (FightRunning) { world.Post("Not while the trial fight is on."); return; }
        if (FloorOf(site.Index) is not { } floor) return;
        var foot = TrialStaffPart.World(site, floor.StairFoot);
        var ids = State.Fighters.Select(IdOf).Where(id => world.Characters.TryResolveNext(id, out _)).ToList();
        if (ids.Count > 0) world.Defer(new MoveOrder(ids, foot) { Tick = world.Tick + 1 });
        State.Fighters.Clear();
        world.Post("The warden sends them back to the entrance. Send the three you want.");
    }

    /// <summary>The officiant's "We're ready": the fight begins (the examiners come in and walk up).</summary>
    internal void Begin(World world, GuildSite site)
    {
        if (FightRunning) { world.Post("There's a trial fight going on already."); return; }
        if (!Parts.On(Parts.FightRulesPart)) { world.Post("The officiant can't start a fight: the mod's trial fight rules are not installed on this game version."); return; }
        if (FloorOf(site.Index) is not { } floor) { world.Post(NoFloor(site)); return; }
        if (State.ClearedSite != site.Index || !FloorRules.Cleared(State, site.Index, world.GameHours))
        {
            world.Post("The stair warden hasn't cleared you yet. Talk to him at the foot of the stairs.");
            return;
        }
        var fighters = OnFloorNow(world, site, floor);
        if (fighters.Count == 0) { world.Post("None of your fighters is on the trial floor yet."); return; }
        int n = FloorRules.FightNumber(State);
        var style = floor.Style;
        string template = Ids.SquadFloorExaminers[Ids.FloorExaminerIndex(style, Ladder.GearBandOf(n))];
        if (sys.Population is null || sys.Data.Db.Find(template) is null || examinerFaction < 0)
        {
            GuildQuestsMod.LogError($"trial fight unavailable: examiner squad {template}, the population system or the examiner faction is missing");
            world.Post("The examiners are not available right now.");
            return;
        }
        // Out of the main door on open ground (DoorApproach): never a wall top or a roof, where the game would make them with no way down (run d3).
        if (DoorApproach.Outside(world.Walkability, site, floor, ExaminersOutMetres) is not { } at)
        {
            GuildQuestsMod.LogError($"trial fight at {site.TownName}: no open ground outside the guild's door for the examiners");
            world.Post("There is no clear ground outside for the examiners. Try another guild.");
            return;
        }
        // Examiners of an earlier fight still walking out (a call-off has no wait) would be non-participants of the hostile faction once this fight
        // turns it hostile: take them out of the world first (review 2026-11-09). And the relation must start from peace.
        foreach (var old in world.Platoons.All.Where(p => Ids.IsFloorExaminerSquad(p.TemplateId) || Ids.IsExaminerSquad(p.TemplateId)).ToList())
            Spawned.Remove(world, sys.Population, old);
        leaving.Clear();
        RelationBackIfStuck(world);
        // A cool-down still running from the last fight ends now (its second memory clear included), so its people are not benched through this one.
        if (double.IsFinite(coolUntil)) { coolUntil = double.NaN; ClearTrialMemory(world, FightRules.Benched); FightRules.Set(world, []); }
        ulong key = Rng.Mix(Rng.StableHash($"gq:floor:{n}:{site.Index}") ^ (ulong)world.Platoons.NextId() << 8);
        if (Spawned.Add(world, sys, template, site.Town, examinerFaction, at, key, hold: true) is not { } platoon)
        {
            world.Post("The examiners are not available right now.");
            return;
        }
        double hour = world.GameHours;
        examinerPlatoon = platoon.Id;
        examinersFrom = at;
        everFought.Clear();
        bench.Clear();
        fightSite = site.Index;
        fightNumber = n;
        phase = Phase.Arriving;
        startedHour = hour;
        firstArrival = double.NaN;
        fightStart = double.NaN;
        skillsSet = false;
        examiners.Clear();
        examinerOffSince.Clear();
        fightersIn.Clear();
        // The relation is written into the save's trial section: a load mid-fight puts it back (the relation itself is saved at -100).
        State.TrialSite = site.Index;
        State.TrialPreviousRelation = RelationToExaminers(world);
        State.TrialStartedHour = hour;
        world.Defer(new DebugHeal(fighters) { Tick = world.Tick + 1 });
        world.Post(Words.FightStarts(n, Ladder.StyleName(style), site.TownName));
        GuildSystem.PublishedTrial = new TrialMapPin($"Trial fight {n} at the guild of {site.TownName}", site.Position.X, site.Position.Z);
        GuildQuestsMod.Log($"trial fight {n} at {site.TownName}: {Ladder.StyleName(style)} examiners (band {Ladder.GearBandOf(n)}, skill {Ladder.SkillOf(n)}), "
            + $"{fighters.Count} fighters");
    }

    /// <summary>The cleared fighters standing on the floor now (alive and up).</summary>
    List<CharacterId> OnFloorNow(World world, GuildSite site, TrialFloor floor) =>
        [.. State.Fighters.Select(IdOf).Where(id => Up(world, id, out int s) && OnFloor(world, s, site, floor))];

    // ---- the steps ----

    public void Start(World world)
    {
        examinerFaction = sys.Data.Relations.IndexOf(Ids.FactionExaminers);
        FightRules.Reset();
        FightRules.ExaminerFaction = examinerFaction;
        phase = Phase.None;
        // A fight (0.5) or a rank trial (0.4) running when the game was saved is never resumed: the relation back, your people there healed, examiners out.
        if (State.TrialSite >= 0)
        {
            var site = sys.SiteOf(State.TrialSite);
            SetRelation(world, State.TrialPreviousRelation);
            if (site is not null)
            {
                var near = PlayersNear(world, site.Position, 600);
                if (near.Count > 0) world.Defer(new DebugHeal(near) { Tick = world.Tick + 1 });
            }
            world.Post(Words.FightCalledOff("the game was loaded"));
            GuildQuestsMod.Log($"trial at {site?.TownName ?? $"guild {State.TrialSite + 1}"} called off on load: relation back to {State.TrialPreviousRelation}");
            State.TrialSite = -1;
            State.TrialPreviousRelation = 0;
            State.TrialStartedHour = double.NaN;
        }
        foreach (var p in world.Platoons.All.Where(p => Ids.IsExaminerSquad(p.TemplateId) || Ids.IsFloorExaminerSquad(p.TemplateId)).ToList())
            Spawned.Remove(world, sys.Population, p);
        RelationBackIfStuck(world);
        FloorRules.EndClearance(State);
        GuildSystem.PublishedTrial = null;
    }

    /// <summary>
    /// Every tick (serial): the benched (out of the fight, or everyone after it) are stopped when they fight; the cool-down ends after
    /// <see cref="CoolDownHours"/> with the fight memory cleared once more and the rules off.
    /// </summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        var benched = FightRules.Benched;
        if (benched.Count > 0)
            foreach (var id in benched)
                if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { InCombat: true })
                    TaskStart.End(world, slot, TaskEnd.Stopped);
        if (double.IsFinite(coolUntil) && world.GameHours >= coolUntil && !FightRunning)
        {
            coolUntil = double.NaN;
            ClearTrialMemory(world, benched);
            FightRules.Set(world, []);
        }
    }

    public void Slow(World world)
    {
        double hour = world.GameHours;
        foreach (var (id, h) in leaving.ToList())
            if (world.Platoons.Find(id) is not { } p) leaving.Remove((id, h));
            else if (Spawned.Unseen(world, p) || hour - h > LeaveLimitHours) { Spawned.Remove(world, sys.Population, p); leaving.Remove((id, h)); }

        if (State.ClearedSite >= 0 && phase == Phase.None && !sys.Tuning.Trials) FloorRules.EndClearance(State);
        if (State.ClearedSite >= 0 && phase == Phase.None && !FloorRules.Cleared(State, State.ClearedSite, hour))
        {
            world.Post($"The stair warden of {sys.TownOf(State.ClearedSite)}: \"Time's up. Ask me again if you still want your fight.\"");
            FloorRules.EndClearance(State);
        }
        if (State.ClearedSite >= 0 && phase != Phase.Fighting && sys.SiteOf(State.ClearedSite) is { } cleared && FloorOf(cleared.Index) is { } floor)
            UpdateFighters(world, cleared, floor);
        gate.Step(world, State, sys.Sites, FloorOf, sys.Tuning, phase == Phase.Fighting);

        if (phase == Phase.None) return;
        // 0.6: rank trials turned off in mod settings during a fight: it is called off (no loss, no wait); before, it ran on with no warden.
        if (!sys.Tuning.Trials) { CallOff(world, "rank trials were turned off"); return; }
        if (sys.SiteOf(fightSite) is not { } site || FloorOf(fightSite) is not { } f) { CallOff(world, "the guild is gone"); return; }
        if (world.Platoons.Find(examinerPlatoon) is not { } platoon || !Ids.IsFloorExaminerSquad(platoon.TemplateId)) { CallOff(world, "the examiners are gone"); return; }
        if (phase == Phase.Arriving) Arriving(world, site, f, platoon, hour);
        else Fighting(world, site, f, platoon, hour);
    }

    /// <summary>While cleared and no fight runs: the first three of yours on the floor (slot order within a step) are the fighters; one who leaves is dropped.</summary>
    void UpdateFighters(World world, GuildSite site, TrialFloor floor)
    {
        State.Fighters.RemoveAll(k => !Up(world, IdOf(k), out int s) || !OnFloor(world, s, site, floor));
        var table = world.Characters;
        for (int i = 0; i < table.HighWater && State.Fighters.Count < FloorRules.FightersPerSide; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true, Animal: null } c || c.Medical is not { Incapacitated: false, Dead: false }
                || !c.CarriedBy.IsNone) continue;
            long k = Key(table.IdOf(i));
            if (State.Fighters.Contains(k) || !OnFloor(world, i, site, floor)) continue;
            State.Fighters.Add(k);
        }
    }

    void Arriving(World world, GuildSite site, TrialFloor floor, Platoon platoon, double hour)
    {
        if (Spawned.SquadOf(world, platoon) is { } squad)
        {
            if (!skillsSet)
            {
                examiners.Clear();
                examiners.AddRange(squad.Members);
                SetSkills(world, fightNumber);
                skillsSet = true;
            }
            int k = 0;
            foreach (var id in examiners)
            {
                var spot = TrialStaffPart.World(site, floor.ExaminerSpots[k++ % floor.ExaminerSpots.Count]);
                if (!Up(world, id, out int slot) || OnFloor(world, slot, site, floor)) continue;
                if (ordered.TryGetValue(id, out long tick) && world.Tick - tick < ReorderTicks) continue;
                ordered[id] = world.Tick;
                world.Defer(new MoveOrder([id], spot) { Tick = world.Tick + 1 });
            }
            var living = examiners.Where(id => Up(world, id, out _)).ToList();
            int up = living.Count(id => Up(world, id, out int s) && OnFloor(world, s, site, floor));
            if (up > 0 && double.IsNaN(firstArrival)) firstArrival = hour;
            if (living.Count > 0 && (up == living.Count || up > 0 && hour - firstArrival >= GatherHours))
            {
                StartFight(world, site, floor, hour);
                return;
            }
        }
        if (hour - startedHour > ArriveHours && double.IsNaN(firstArrival)) CallOff(world, "the examiners couldn't reach the floor");
        else if (hour - startedHour > ArriveHours + GatherHours) CallOff(world, "the examiners couldn't all reach the floor");
    }

    /// <summary>The examiners' combat skills set to fight n's (the leader a few points higher): every melee, weapon and body stat a fight reads.</summary>
    void SetSkills(World world, int n)
    {
        int skill = Ladder.SkillOf(n);
        foreach (var id in examiners)
        {
            if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { Stats: { } stats } c) continue;
            float v = c.RecordId is { } r && Array.IndexOf(Ids.FloorExaminerLeaders, r) >= 0 ? skill + 5 : skill;
            foreach (var stat in new[]
            {
                StatsEnumerated.MeleeAttack, StatsEnumerated.MeleeDefence, StatsEnumerated.Dodge, StatsEnumerated.MartialArts, StatsEnumerated.Katanas,
                StatsEnumerated.Sabres, StatsEnumerated.Hackers, StatsEnumerated.HeavyWeapons, StatsEnumerated.Blunt, StatsEnumerated.Polearms,
                StatsEnumerated.Crossbows, StatsEnumerated.Strength, StatsEnumerated.Dexterity, StatsEnumerated.Toughness,
            })
                stats[stat] = v;
        }
    }

    void StartFight(World world, GuildSite site, TrialFloor floor, double hour)
    {
        fightersIn.Clear();
        fightersIn.AddRange(OnFloorNow(world, site, floor));
        if (fightersIn.Count == 0) { CallOff(world, "your fighters left the floor"); return; }
        State.Fighters.Clear();
        State.Fighters.AddRange(fightersIn.Select(Key));
        everFought.Clear();
        everFought.UnionWith(fightersIn);
        everFought.UnionWith(examiners);
        bench.Clear();
        coolUntil = double.NaN;
        SetRelation(world, -100);
        FightRules.Set(world, [.. fightersIn, .. examiners]);
        phase = Phase.Fighting;
        nextSetOn = 0;
        fightStart = hour;
        world.Post($"The officiant: \"Begin!\" Trial fight {fightNumber}: {fightersIn.Count} of yours against {examiners.Count(id => Up(world, id, out _))} examiners.");
        GuildQuestsMod.Log($"trial fight {fightNumber} at {site.TownName}: fighting ({fightersIn.Count} vs {examiners.Count})");
    }

    void Fighting(World world, GuildSite site, TrialFloor floor, Platoon platoon, double hour)
    {
        FightRules.Refresh(world);
        // A fighter who goes down or leaves the floor is out: benched (protected, no fight with them, no attacking from the stairs), no longer counted.
        bool changed = false;
        int left = 0;
        foreach (var id in fightersIn.ToList())
        {
            bool down = Down(world, id);
            bool off = !down && (!world.Characters.TryResolveNext(id, out int s) || !OnFloor(world, s, site, floor));
            if (!down && !off) continue;
            fightersIn.Remove(id);
            State.Fighters.Remove(Key(id));
            bench.Add(id);
            changed = true;
            if (off) left++;
        }
        if (left > 0) world.Post($"{left} of your fighters left the trial floor: out of the fight.");
        // An examiner who goes down, or stays off the floor past the grace, is out the same way.
        foreach (var id in examiners)
        {
            if (bench.Contains(id)) continue;
            if (Down(world, id)) { examinerOffSince.Remove(id); bench.Add(id); changed = true; continue; }
            bool on = world.Characters.TryResolveNext(id, out int s) && OnFloor(world, s, site, floor);
            if (on) { examinerOffSince.Remove(id); continue; }
            examinerOffSince.TryAdd(id, hour);
            if (hour - examinerOffSince[id] > OffFloorGraceHours) { bench.Add(id); changed = true; }
        }
        if (changed) FightRules.Set(world, [.. fightersIn, .. examiners.Where(id => !bench.Contains(id))], bench);
        if (examiners.Count > 0 && examiners.All(bench.Contains)) { End(world, site, floor, won: true); return; }
        if (fightersIn.Count == 0) { End(world, site, floor, won: false); return; }
        if (hour - fightStart > FightLimitHours) { CallOff(world, "it ran too long"); return; }
        SetOn(world);
    }

    /// <summary>
    /// 0.8.1: an examiner who is not fighting is ordered at the nearest of your fighters. The game's own attack on sight needs a foe inside the
    /// examiner's view cone, and your characters start no fight themselves: examiners whose walk in ended with their backs to your fighters stood there,
    /// and so did everyone, until the time limit (Sho-Battai on 0.47.1: 5,000 ticks without a blow).
    /// </summary>
    void SetOn(World world)
    {
        if (world.Tick < nextSetOn) return;
        nextSetOn = world.Tick + SetOnTicks;
        var foes = new List<(CharacterId Id, Vector3 At)>();
        foreach (var id in fightersIn)
            if (Up(world, id, out int s)) foes.Add((id, world.Characters.Next[s].Position));
        foreach (var id in examiners)
        {
            if (bench.Contains(id) || !Up(world, id, out int s) || world.Characters.Cold(s) is not { InCombat: false }) continue;
            int k = FloorRules.Nearest(world.Characters.Next[s].Position, foes.ConvertAll(f => f.At));
            if (k >= 0) world.Defer(new Meitou.Simulation.Combat.AttackOrder([id], foes[k].Id) { Tick = world.Tick + 1 });
        }
    }

    // ---- the end ----

    void End(World world, GuildSite site, TrialFloor floor, bool won)
    {
        var before = State.Standing;
        int perksBefore = State.PerkCount(sys.Tuning);
        int n = fightNumber;
        Cleanup(world, site, floor);
        double hour = world.GameHours;
        if (won)
        {
            FloorRules.Won(State, site.Index, hour);
            world.Post(Words.FightWon(site.TownName, State.Wins, null));
            GuildQuestsMod.Log($"trial fight {n} at {site.TownName}: WON ({State.Wins}/{Ladder.Fights} wins, rank {State.Standing.Rank})");
            sys.AfterWin(world, before, perksBefore);
        }
        else
        {
            FloorRules.Lost(State, site.Index, hour);
            world.Post(Words.FightLost(site.TownName, sys.Tuning.RetryHours));
            GuildQuestsMod.Log($"trial fight {n} at {site.TownName}: lost");
            sys.Republish(world);
        }
    }

    void CallOff(World world, string why)
    {
        var site = sys.SiteOf(fightSite);
        Cleanup(world, site, site is null ? null : FloorOf(site.Index));
        FloorRules.EndClearance(State);
        world.Post(Words.FightCalledOff(why));
        GuildQuestsMod.Log($"trial fight {fightNumber} at {site?.TownName ?? "?"} called off: {why}");
        sys.Republish(world);
    }

    /// <summary>
    /// The end step (research "Recommended approach", End): the relation back, both sides' fight memory cleared, everyone still fighting stopped, both
    /// sides healed next tick, the examiners walked out and taken out of the world once out of sight. The fight rules stay on until the heal has run.
    /// </summary>
    void Cleanup(World world, GuildSite? site, TrialFloor? floor)
    {
        // Everyone who took part, including those out of it (a fighter who walked off the floor still carries the examiners' enemy tag: review 2026-11-09).
        var everyone = new List<CharacterId>([.. FightRules.Participants, .. FightRules.Benched, .. everFought, .. bench, .. examiners, .. State.Fighters.Select(IdOf)]);
        everyone = [.. everyone.Distinct().Where(id => world.Characters.TryResolveNext(id, out _))];
        SetRelation(world, State.TrialPreviousRelation);
        ClearTrialMemory(world, everyone);
        foreach (var id in everyone)
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { InCombat: true })
                TaskStart.End(world, slot, TaskEnd.Stopped);
        if (everyone.Count > 0) world.Defer(new DebugHeal(everyone) { Tick = world.Tick + 1 });
        // The cool-down: all of them benched (protected, no fight allowed, stopped each tick) until Inputs ends it.
        FightRules.Set(world, [], everyone);
        coolUntil = world.GameHours + CoolDownHours;
        everFought.Clear();
        bench.Clear();
        if (world.Platoons.Find(examinerPlatoon) is { } platoon)
        {
            if (Spawned.Unseen(world, platoon)) Spawned.Remove(world, sys.Population, platoon);
            else
            {
                // Back out to where they came in (open ground joined to the door), else a spot found the same way now.
                if ((examinersFrom ?? (site is null ? null : DoorApproach.Outside(world.Walkability, site, floor, ExaminersOutMetres))) is { } away)
                {
                    var living = examiners.Where(id => world.Characters.TryResolveNext(id, out _)).ToList();
                    if (living.Count > 0) world.Defer(new MoveOrder(living, DoorApproach.Ground(world.Walkability, away)) { Tick = world.Tick + 3 });
                }
                leaving.Add((platoon.Id, world.GameHours));
            }
        }
        phase = Phase.None;
        fightSite = -1;
        examinerPlatoon = -1;
        examinersFrom = null;
        examiners.Clear();
        examinerOffSince.Clear();
        fightersIn.Clear();
        ordered.Clear();
        State.TrialSite = -1;
        State.TrialPreviousRelation = 0;
        State.TrialStartedHour = double.NaN;
        GuildSystem.PublishedTrial = null;
    }

    // ---- relations and memory (0.4's TrialPart) ----

    float RelationToExaminers(World world) => examinerFaction >= 0 && world.Player.Faction >= 0 ? sys.Data.Relations.Get(world.Player.Faction, examinerFaction) : 0;

    void SetRelation(World world, float value)
    {
        if (examinerFaction < 0 || world.Player.Faction < 0) return;
        float now = RelationToExaminers(world);
        sys.Data.Relations.Add(world.Player.Faction, examinerFaction, value - now);
    }

    /// <summary>The examiners' faction hostile while no fight runs: back to its data default (they exist only in fights).</summary>
    void RelationBackIfStuck(World world)
    {
        if (FightRunning || examinerFaction < 0 || world.Player.Faction < 0) return;
        float now = RelationToExaminers(world);
        if (now >= 0) return;
        SetRelation(world, ExaminersDefaultRelation);
        GuildQuestsMod.Log($"trial floors: the examiners' relation read {now:0} with no fight running: put back to {ExaminersDefaultRelation:0}");
    }

    /// <summary>Every squad forgets that the people of the fight were temporary enemies (TEMP_ENEMY keeps a fight going for game hours, research §2).</summary>
    static void ClearTrialMemory(World world, IEnumerable<CharacterId> involved)
    {
        try
        {
            if (world.Systems.OfType<Meitou.Simulation.Dialogue.DialogueSystem>().FirstOrDefault() is not { } dialogue) return;
            var ids = involved.ToList();
            foreach (var observer in world.Squads.All)
                foreach (var id in ids)
                    dialogue.Memory.ClearShort(observer.Id, id, Meitou.Simulation.Dialogue.MemoryTag.TempEnemy);
        }
        catch (Exception e) { GuildQuestsMod.LogError($"trial memory cleanup: {e.GetBaseException().Message}"); }
    }

    static List<CharacterId> PlayersNear(World world, Vector3 centre, float radius)
    {
        var at = new Vector2(centre.X, centre.Z);
        var list = new List<CharacterId>();
        for (int i = 0; i < world.Characters.HighWater; i++)
            if (world.Characters.Next[i].Alive && world.Characters.Cold(i) is { IsPlayer: true, Animal: null } c && c.Medical is not { Dead: true }
                && Vector2.Distance(new(world.Characters.Next[i].Position.X, world.Characters.Next[i].Position.Z), at) <= radius)
                list.Add(world.Characters.IdOf(i));
        return list;
    }

    // ---- F10, hash ----

    public string? Describe(World world)
    {
        string fight = phase == Phase.None ? "no trial fight"
            : $"trial fight {fightNumber} at {sys.TownOf(fightSite)} ({(phase == Phase.Arriving ? "examiners on their way" : $"fighting, {fightersIn.Count(id => !Down(world, id))} of yours up, "
                + $"{examiners.Count(id => !Down(world, id))} examiners up")})";
        string cleared = State.ClearedSite >= 0 ? $"; cleared at {sys.TownOf(State.ClearedSite)}, {State.Fighters.Count} fighters" : "";
        return fight + cleared + $"; {State.Wins} wins, next fight {FloorRules.FightNumber(State)} needs {Ladder.BarOf(FloorRules.FightNumber(State))}";
    }

    public void Hash(ref StateHasher h) { h.Add(fightSite); h.Add(fightNumber); h.Add((int)phase); h.Add(fightersIn.Count); }
}
