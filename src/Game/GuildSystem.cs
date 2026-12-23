using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using GuildQuests.Core;
using GuildQuests.Ui;

namespace GuildQuests.Game;

/// <summary>An immutable map-thread copy of one active field quest's marker data. <see cref="Live"/>: the caravan itself, where it is now (not its goal).</summary>
internal sealed record QuestMapPin(string Id, QuestKind Kind, string Title, string Progress, float X, float Z, bool Live = false);

/// <summary>Where the running rank trial's examiners wait (map thread copy).</summary>
internal sealed record TrialMapPin(string Title, float X, float Z);

/// <summary>
/// The guild's tick system (design §2 "C#"): serial, at the end of the tick. Applies the board's clicks (Inputs), keeps the day's boards, counts
/// kills, expires quests, places staff, and publishes a snapshot of every board a player character stands near (window thread reads them).
/// Saved (<see cref="SaveFile"/>) and hashed. Later milestones add their parts in partial files.
/// </summary>
public sealed partial class GuildSystem(PopulationData data, PopulationSystem? pop, Meitou.Simulation.Trading.TradeSystem? trade, IReadOnlyList<Contract> contracts,
    RngPurpose purpose) : ITickSystem, IModSaveData, IStateHashed,
    ICombatHitObserver, IWorldReady
{
    internal static GuildSystem? Current;
    /// <summary>The board of every guild site a player character is near (30 m), by site index; the window opens only these.</summary>
    internal static readonly ConcurrentDictionary<int, BoardSnapshot> Boards = new();
    internal static volatile IReadOnlyList<GuildSite> PublishedSites = [];
    internal static volatile IReadOnlyList<QuestMapPin> PublishedQuestPins = [];
    internal static volatile TrialMapPin? PublishedTrial;
    /// <summary>The F10 line.</summary>
    internal static volatile string Status = "not started";

    const int ScanTicks = 10, SlowTicks = 60;
    internal const float NearUnits = 300;            // 30 m: close enough to use the board

    GuildState state = new();
    Tuning t = new();
    List<GuildSite> sites = [];
    int day = int.MinValue;
    readonly Dictionary<(int Site, int Day, int Rerolls), List<Offer>> offers = [];
    readonly Dictionary<CharacterId, (bool Ours, long Tick)> lastHit = [];
    /// <summary>Quests already warned about their deadline, and guild members already charged for (by character key, with whether it was a death): this session.</summary>
    readonly HashSet<string> warned = new(StringComparer.Ordinal);
    readonly Dictionary<long, bool> charged = [];
    long scannedTo = -1;
    bool started;
    static bool rpgNoticeShown;
    static bool furnitureNoticeShown;

    internal GuildState State => state;
    internal PopulationData Data => data;
    internal PopulationSystem? Population => pop;
    internal Meitou.Simulation.Trading.TradeSystem? Trade => trade;
    internal Tuning Tuning => t;
    internal int Day => day;
    internal RngPurpose Purpose => purpose;
    internal GuildSite? SiteOf(int index) => sites.Find(s => s.Index == index);
    internal IReadOnlyList<GuildSite> Sites => sites;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        t = Tuning.Current;
        if (started) StepTrialsSetting(world);
        if (started) { Staff.PinLoaded(world, data, sites, state, GuildQuestsMod.Log); foreach (var p in parts) p.Inputs(world, commands); }
        foreach (var c in commands)
            switch (c)
            {
                case BoardCommand b: Apply(world, b); break;
                case BoardOpened o: Publish(world, o.Site); break;
            }
    }

    /// <summary>Remembers each victim's last attacker (own state only), for bleed-out credit.</summary>
    public void HitResolved(World world, in CombatHit hit)
    {
        bool ours = world.Characters.TryResolveNext(hit.Attacker, out int a) && Kills.Ours(world, a);
        lastHit[hit.Victim] = (ours, world.Tick);
    }

    public void SlowWorld(World world)
    {
        if (!started) Start(world);
        int today = (int)Math.Floor(world.GameHours / 24);
        if (today != day)
        {
            day = today;
            state.NewDay(day);
            offers.Clear();
        }
        if (world.Tick % ScanTicks == 0) { ScanDeaths(world); PublishQuestPins(world); }
        if (world.Tick % SlowTicks == 0) Slow(world);
        if (world.Tick % ScanTicks == 0) PublishTasks(world);
    }

    void PublishTasks(World world)
    {
        var feed = QuestFeed.For(world);
        if (state.Quests.Count == 0 && PublishedTrial is null)
        {
            feed.TryRemove("GuildQuests", out _);
            return;
        }
        var rows = JournalRows(state.Quests, world.GameHours, t, SiteOf, TownOf, PublishedTrial);
        if (!feed.TryGetValue("GuildQuests", out var previous) || !previous.SequenceEqual(rows))
            feed["GuildQuests"] = rows.ToArray();
    }

    internal static List<(string Id, string Title, string Objective, string Details)> JournalRows(
        IEnumerable<Quest> quests, double hour, Tuning tuning, Func<int, GuildSite?> siteOf,
        Func<int, string> townOf, TrialMapPin? fight)
    {
        var rows = new List<(string, string, string, string)>();
        foreach (var quest in quests)
        {
            var origin = siteOf(quest.Offer.Site);
            var row = BoardRows.Quest(quest, hour, 0, tuning,
                origin?.Position.X ?? quest.Offer.X, origin?.Position.Z ?? quest.Offer.Z, townOf(quest.Offer.Site), atBoard: false);
            string detail = origin is null ? Words.Reward(quest.Offer.Cats, quest.Offer.Rep)
                : $"Directions from {origin.TownName} guild hall\n" + row.Tooltip.Replace("\t", " ");
            rows.Add((row.Id, row.Title, row.Info, detail));
        }
        if (fight is { } trial)
            rows.Add(("trial", trial.Title, "Trial in progress", "Finish the fight on the guild trial floor."));
        return rows;
    }

    void Start(World world)
    {
        started = true;
        Staff.Reset();
        sites = GuildQuests.Game.Sites.Find(world, data, GuildQuestsMod.Log);
        PublishedSites = sites;
        PublishedTrial = null;
        Boards.Clear();
        GuildQuestsMod.Log($"{sites.Count} guilds found: {string.Join(", ", sites.Select(s => $"{s.Index + 1} {s.TownName}"))}");
        // 0.6.1: Kenshi RPG Classes' guild still in the towns (it loads after us): said once a session (GuildQuestsMod.CheckRpgClasses).
        if (GuildQuestsMod.RpgClassesNotice is { } notice && !rpgNoticeShown) { rpgNoticeShown = true; world.Post(notice); }
        if (GuildQuestsMod.FurnitureNotice is { } furniture && !furnitureNoticeShown) { furnitureNoticeShown = true; world.Post(furniture); }
        StartParts(world);
        StartCharter(world);
        PublishTasks(world);
    }

    /// <summary>
    /// The map markers of the active field quests (every 10 ticks; replaced only when they changed, so the map thread is not handed a new list each tick):
    /// a target's spot, an escort's destination and, while it is in the world, the caravan itself.
    /// </summary>
    void PublishQuestPins(World world)
    {
        var pins = new List<QuestMapPin>();
        foreach (var q in state.Quests)
        {
            if (q.Done || q.Offer.Kind == QuestKind.BringItems) continue;
            string title = Words.Title(q.Offer), progress = Words.Progress(q);
            if (q.Offer.Kind == QuestKind.Courier)
            {
                if (SiteOf(q.Offer.Destination) is { } to) pins.Add(new QuestMapPin(q.Offer.Id, q.Offer.Kind, title, progress, to.Position.X, to.Position.Z));
                continue;
            }
            if (q.Offer.Kind == QuestKind.Escort)
            {
                if (SiteOf(q.Offer.Destination) is { } dest) pins.Add(new QuestMapPin(q.Offer.Id, q.Offer.Kind, title, progress, dest.Position.X, dest.Position.Z));
                if (q.Platoon >= 0 && world.Platoons.Find(q.Platoon) is { TemplateId: var tid } p && tid == Ids.SquadCaravan)
                    pins.Add(new QuestMapPin(q.Offer.Id + ".caravan", q.Offer.Kind, title, progress, MathF.Round(p.Position.X / 50) * 50, MathF.Round(p.Position.Y / 50) * 50, Live: true));
                continue;
            }
            pins.Add(new QuestMapPin(q.Offer.Id, q.Offer.Kind, title, progress, q.Offer.X, q.Offer.Z));
        }
        if (!pins.SequenceEqual(PublishedQuestPins)) PublishedQuestPins = pins;
    }

    void Slow(World world)
    {
        // 0.6: a job that can no longer be done through no fault of yours is called off, no reputation lost (it used to sit until it ran out and
        // cost 10). Before the expiry, so a quest that is both is never charged.
        var voided = QuestBook.Void(state, q => WhyVoid(world, q));
        foreach (var (q, why) in voided) { world.Post(Words.Voided(q.Offer, why)); Dropped(world, q); GuildQuestsMod.Log($"quest {q.Offer.Id} called off: {why}"); }
        if (voided.Count > 0) { foreach (var site in sites) if (Boards.ContainsKey(site.Index)) Publish(world, site.Index); PublishQuestPins(world); }
        foreach (var q in QuestBook.Expire(state, world.GameHours, t)) { world.Post(Words.Expired(q, t.ExpiryPenalty)); Dropped(world, q); }
        foreach (var q in QuestBook.DueSoon(state, world.GameHours, t).ToList())
            if (warned.Add(q.Offer.Id)) world.Post(Words.DueSoon(q, q.DueHour(t) - world.GameHours));
        Staff.Step(world, pop, data, sites, state, GuildQuestsMod.Log);
        Staff.EnsureShop(world, trade, data);
        SlowParts(world);
        StepCharter(world);
        foreach (var site in sites)
        {
            if (Near(world, site.Position)) { Arrived(world, site); Publish(world, site.Index); }
            else Boards.TryRemove(site.Index, out _);
        }
        foreach (var k in lastHit.Where(kv => (world.Tick - kv.Value.Tick) * world.TickSeconds > 2 * Kills.CreditSeconds).Select(kv => kv.Key).ToList())
            lastHit.Remove(k);
        var counts = Staff.Counts.ToArray();
        string staff = counts.Length == 0 ? "no staff seen yet"
            : $"staff seen in {counts.Length} guilds ({counts.Count(c => c.Value.Living >= c.Value.Planned)} full; "
              + string.Join(", ", counts.OrderBy(c => c.Key).Select(c => $"{SiteOf(c.Key)?.TownName ?? (c.Key + 1).ToString()} {Math.Max(0, c.Value.Living)}/{c.Value.Planned}")) + ")";
        // 0.6: each quest's time left too (a done one still runs out until it is handed in).
        Status = $"rank {state.Standing.Rank}, {state.Standing.Reputation} reputation, {state.Quests.Count} quests ("
            + string.Join("; ", state.Quests.Select(q => $"{Words.Counted(q)}, {Words.TimeLeft(q.DueHour(t) - world.GameHours)} left")) + "), "
            + $"{DescribeCharter()}; {sites.Count} guilds, {Boards.Count} near, staff placed by the mod in {state.StaffPlaced.Count} towns, {staff}"
            + string.Concat(parts.Select(p => p.Describe(world)).OfType<string>().Select(x => "; " + x));
    }

    /// <summary>
    /// Why an unfinished quest can no longer be done (null: it can): its boss is dead or locked up and the kill was not yours (a kill or knock-out of
    /// yours counts at the blow, before this runs), or the guild a letter or caravan goes to is gone (fallen). 0.6.
    /// </summary>
    string? WhyVoid(World world, Quest q)
    {
        var o = q.Offer;
        if (o.Kind == QuestKind.Boss)
            return world.Uniques.StateOf(o.Target) switch
            {
                UniqueState.Dead => $"{o.TargetName} is dead and the kill was not yours",
                UniqueState.Imprisoned => $"{o.TargetName} has been locked up by someone else",
                _ => null,
            };
        if (o.Kind is QuestKind.Courier or QuestKind.Escort && o.Destination >= 0 && state.Fallen.Contains(o.Destination))
            return $"the Adventurers Guild of {TownOf(o.Destination)} is gone";
        return null;
    }

    /// <summary>Whether a living player character stands within 30 m (X/Z) of <paramref name="at"/>.</summary>
    internal static bool Near(World world, Vector3 at)
    {
        var tbl = world.Characters;
        for (int i = 0; i < tbl.HighWater; i++)
            if (tbl.Next[i].Alive && tbl.Cold(i) is { IsPlayer: true, Animal: null } c && c.Medical is not { Dead: true }
                && Vector2.Distance(new(tbl.Next[i].Position.X, tbl.Next[i].Position.Z), new(at.X, at.Z)) <= NearUnits) return true;
        return false;
    }

    // ---- the board ----

    internal List<Offer> OffersFor(World world, GuildSite site)
    {
        int rerolls = state.RerollsToday(site.Index, day);
        if (offers.TryGetValue((site.Index, day, rerolls), out var list)) return list;
        var candidates = new List<Candidate>(contracts.Select(c => c.ToCandidate(site.Position.X, site.Position.Z)));
        AddCandidates(world, site, candidates);
        ulong key = Rng.StableHash($"board.{day}.{site.Index}.{rerolls}");
        var request = new Core.BoardRequest(site.Index, site.Position.X, site.Position.Z, day, rerolls, state.Standing.Rank, candidates);
        list = OfferBuilder.Build(request, BoardTuning, n => Rng.Hash(world.Seed, key, purpose, (ulong)n));
        offers[(site.Index, day, rerolls)] = list;
        return list;
    }

    /// <summary>Makes and publishes the board snapshot of a site (serial or paused dialogue step only).</summary>
    internal void Publish(World world, int index)
    {
        if (SiteOf(index) is not { } site) return;
        var at = site.Position;
        double hour = world.GameHours;
        // A row is marked "new" when it is the first job for another guild (0.5: a letter or caravan to one with no job done yet, which opens its trial
        // floor); the heading says when the first job for this guild is still to do.
        // 0.6: taken by the one rule Accept uses (a held boss or contract from another board shows as taken here too).
        var rows = OffersFor(world, site).Select(o =>
        {
            var elsewhere = QuestBook.HeldElsewhere(state, o);
            string note = CharterRows.SealNote(state, o, TownOf, t.Trials);
            if (elsewhere is not null) note = (note.Length > 0 ? note + "\n" : "") + $"You already hold this job: you took it at the board of {TownOf(elsewhere.Offer.Site)}.";
            return BoardRows.Offer(o, at.X, at.Z, t, QuestBook.Taken(state, o) || elsewhere is not null, note,
                CharterRules.SealsOf(o).Any(x => x != index && !state.QuestDone.ContainsKey(x)));
        }).ToList();
        // 0.4: goods and the licence count only on your people at this board; directions are from this board.
        var quests = state.Quests.Select(q => BoardRows.Quest(q, hour, q.Offer.Kind == QuestKind.BringItems ? Goods.Count(world, q.Offer.Target, at, NearUnits) : 0,
            t, at.X, at.Z, TownOf(q.Offer.Site), q.Offer.Kind == QuestKind.Courier && q.Offer.Destination == index, CharterRows.SealNote(state, q.Offer, TownOf, t.Trials))).ToList();
        var st = state.Standing;
        var charter = CharterRows.Build(state, charterGuilds, index, t, hour);
        var board = new BoardSnapshot(index, site.TownName, st, Ranks.CapOf(st.Rank), Ranks.Next(st.Rank)?.ToString() ?? "",
            Goods.Has(world, Ids.Licence, at, NearUnits), (int)Math.Min(int.MaxValue, world.Player.Money), RerollCostNow, BoardRows.Refresh(hour), rows, quests,
            world.Tick, charter);
        // 0.5: the trial floor line and the status line (wins, the next fight's bar, the guilds open now).
        bool hasFloor = TrialStaffPart.Current?.FloorOf(index) is not null && Parts.On(Parts.FightRulesPart);
        Boards[index] = FloorRows.WithFloors(board, state, charterGuilds, index, hour, t, hasFloor, Part<FloorTrialPart>()?.FightSite ?? -1);
    }

    void Apply(World world, BoardCommand b)
    {
        if (SiteOf(b.Site) is not { } site) return;
        // 0.4: the simulation checks the board is in reach, not only the window (a click queued while paused, or a window left open, came from afar).
        if (!Near(world, site.Position))
        {
            world.Post(Words.TooFar);
            Boards.TryRemove(site.Index, out _);
            return;
        }
        string? say = null;
        switch (b.Action)
        {
            case "accept":
                if (OffersFor(world, site).Find(o => o.Id == b.Id) is not { } offer) { say = Words.Refusal(BoardRefusal.Unknown, t.LicencePrice); break; }
                var r = QuestBook.Accept(state, offer, world.GameHours, Goods.Has(world, Ids.Licence, site.Position, NearUnits), t);
                say = r == BoardRefusal.None ? Words.Accepted(offer, BoardRows.WhereOf(offer, site.Position.X, site.Position.Z), t.DaysPerQuest) : Words.Refusal(r, t.LicencePrice);
                if (r == BoardRefusal.None) Accepted(world, site, state.Quests[^1]);
                break;
            case "drop":
                if (QuestBook.Drop(state, b.Id) is { } dropped) { say = $"Quest dropped: {Words.Title(dropped.Offer)}."; Dropped(world, dropped); }
                break;
            case "deliver":
                if (state.Quests.Find(q => q.Offer.Id == b.Id) is not { } bring) break;
                if (bring.Offer.Kind == QuestKind.Courier)
                {
                    if (bring.Offer.Destination != site.Index) { say = Words.LetterNotHere(bring.Offer.TargetName); break; }
                    if (!bring.Done) bring.Progress = bring.Offer.Count;
                    say = Words.LetterDelivered(site.TownName);
                    break;
                }
                int taken = Goods.Take(world, bring.Offer.Target, QuestBook.Wanted(bring), site.Position, NearUnits);
                QuestBook.Deliver(bring, taken);
                say = taken > 0 ? $"Delivered {taken} {bring.Offer.TargetName}: {Words.Progress(bring)}." : Words.Refusal(BoardRefusal.NothingToGive, 0);
                break;
            case "complete":
                if (state.Quests.Find(q => q.Offer.Id == b.Id) is not { } done) break;
                // 0.6: a letter handed in at its own guild's board is delivered first (one click instead of DELIVER, then COMPLETE).
                if (done.Offer.Kind == QuestKind.Courier && !done.Done && done.Offer.Destination == site.Index)
                {
                    done.Progress = done.Offer.Count;
                    world.Post(Words.LetterDelivered(site.TownName));
                }
                var before = state.Standing;
                bool first = QuestBook.FirstQuestHere(state, done);
                if (QuestBook.Complete(state, b.Id, t, first ? CharterRules.SealBonus : 1) is { } pay)
                {
                    Goods.Pay(world, pay.Cats);
                    world.Post(Words.Completed(done.Offer, pay.Cats, pay.Rep) + (first ? " " + Words.SealBonus : ""));
                    foreach (var p in parts) p.Completed(world, done);
                    // 0.5: the job opens its guilds' stairs, then the rank messages (a fight the reputation just opened is said once).
                    QuestDoneFrom(world, done, before, site.Index);
                }
                else say = Words.Refusal(BoardRefusal.NotDone, 0);
                break;
            case "reroll":
                int cost = RerollCostNow;
                if (!Goods.Charge(world, cost)) { say = Words.Refusal(BoardRefusal.NoMoney, 0); break; }
                state.Rerolls[site.Index] = (day, state.RerollsToday(site.Index, day) + 1);
                say = cost > 0 ? $"The receptionist pins up new quests ({cost} cats)." : "The receptionist pins up new quests (free for the Guildmaster).";
                break;
            default:
                say = Command(world, site, b);
                break;
        }
        if (say is { Length: > 0 }) world.Post(say);
        Publish(world, site.Index);
        PublishQuestPins(world);
        PublishTasks(world);
    }

    /// <summary>
    /// Messages for a rank change (parts react through <see cref="IGuildPart.RankChanged"/>), for reputation that just opened the next trial fight
    /// (0.5), and, with trials off, for a rank held until enough guilds are served.
    /// </summary>
    /// <param name="fromSite">The guild whose board the change was made at (0.6: the fight-open message names the nearest guild from there; -1 none).</param>
    internal void AfterStanding(World world, Standing before, int fromSite = -1)
    {
        var now = state.Standing;
        bool up = now.Rank > before.Rank;
        if (up) { world.Post(Words.RankUp(now.Rank)); ForgetOffers(); foreach (var p in parts) p.RankChanged(world, now.Rank); }
        if (t.Trials)
        {
            int n = FloorRules.FightNumber(state), bar = Ladder.BarOf(n);
            if (state.Wins < Ladder.Fights && before.Reputation < bar && now.Reputation >= bar)
            {
                var open = SiteOf(fromSite) is not null ? FloorRows.NearestOpen(state, charterGuilds, fromSite, world.GameHours, t, includeHere: true) : null;
                world.Post(SiteOf(fromSite) is { } at
                    ? Words.FightOpen(n, bar, open?.Town ?? "", open is null ? "" : open.Site == fromSite ? "here" : Words.Direction(at.Position.X, at.Position.Z, open.X, open.Z))
                    : Words.FightOpen(n, bar));
            }
        }
        else if (AtCap(now) && !(AtCap(before) && before.Rank == now.Rank) && Ranks.Next(now.Rank) is { } held)
            world.Post(Words.RankHeld(now.Rank, held, Ladder.WinsFor(held), state.QuestDone.Count));
    }

    // ---- kills ----

    /// <summary>The Blow postfix (serial): a victim our side downed or killed.</summary>
    internal void OnDowned(World world, int striker, int victim, bool dead)
    {
        if (!Kills.Ours(world, striker) || Kills.Ours(world, victim)) return;
        Count(world, victim, dead);
    }

    void Count(World world, int victim, bool dead)
    {
        if (Kills.Facts(world, data, victim) is not { } v) return;
        if (Ids.IsGuildFaction(v.Faction)) { Charge(world, v, dead); return; }
        foreach (var p in parts) p.Downed(world, v);
        foreach (var q in QuestBook.Downed(state, v))
        {
            if (!q.Done) { world.Post(Words.Counted(q)); continue; }
            var at = world.Characters.Next[victim].Position;
            var nearest = Opener.Nearest(sites, at, float.MaxValue);
            world.Post(Words.Done(q.Offer, nearest?.TownName ?? "", nearest is null ? "" : Words.Direction(at.X, at.Z, nearest.Position.X, nearest.Position.Z)));
        }
    }

    /// <summary>
    /// The guild remembers who hurts its own (2026-11-07): knocking out a member of any guild house costs <see cref="Penalties.KnockOutMember"/> reputation,
    /// killing one <see cref="Penalties.KillMember"/> (the rest of it when the one knocked out dies later); each member once per session. A rank is never lost.
    /// </summary>
    void Charge(World world, in Victim v, bool dead)
    {
        bool known = charged.TryGetValue(v.Key, out bool wasDead);
        if (known && (wasDead || !dead)) return;
        int penalty = !dead ? Penalties.KnockOutMember : known ? Penalties.KillMember - Penalties.KnockOutMember : Penalties.KillMember;
        charged[v.Key] = dead;
        var before = state.Standing;
        state.Gain(-penalty, t);
        world.Post(Words.HurtMember(dead, penalty));
        GuildQuestsMod.Log($"reputation {before.Reputation} -> {state.Standing.Reputation}: a guild member {(dead ? "killed" : "knocked out")} by your side");
    }

    /// <summary>A quest that can no longer be done (a part's call, e.g. its caravan was lost): removed with <paramref name="penalty"/> reputation, said in <paramref name="say"/>.</summary>
    internal void Fail(World world, Quest q, int penalty, string say)
    {
        if (QuestBook.Fail(state, q.Offer.Id, penalty, t) is null) return;
        world.Post(say);
        Dropped(world, q);
        foreach (var site in sites) if (Boards.ContainsKey(site.Index)) Publish(world, site.Index);
    }

    /// <summary>Deaths since the last scan with no killing blow: credited when our side hit the victim within the last 60 s.</summary>
    void ScanDeaths(World world)
    {
        var tbl = world.Characters;
        if (scannedTo < 0) { scannedTo = world.Tick; return; }
        for (int i = 0; i < tbl.HighWater; i++)
        {
            if (!tbl.Next[i].Alive || tbl.Cold(i) is not { DiedTick: var died } c || died <= scannedTo || c.IsPlayer) continue;
            if (lastHit.TryGetValue(tbl.IdOf(i), out var h) && h.Ours && (world.Tick - h.Tick) * world.TickSeconds <= Kills.CreditSeconds) Count(world, i, dead: true);
        }
        scannedTo = world.Tick;
    }

    // ---- parts (later milestones register theirs in GuildQuestsMod.Initialize) ----

    /// <summary>Factories of the registered parts, called at the world's first tick (one part object per world).</summary>
    internal static readonly List<Func<GuildSystem, IGuildPart>> PartFactories = [];
    List<IGuildPart> parts = [];

    internal T? Part<T>() where T : class, IGuildPart => parts.OfType<T>().FirstOrDefault();
    void StartParts(World world) { parts = [.. PartFactories.Select(f => f(this))]; foreach (var p in parts) p.Start(world); }
    void SlowParts(World world) { foreach (var p in parts) p.Slow(world); }
    void AddCandidates(World world, GuildSite site, List<Candidate> list) { foreach (var p in parts) p.Candidates(world, site, state.Standing.Rank, list); }
    void Accepted(World world, GuildSite site, Quest q) { foreach (var p in parts) p.Accepted(world, site, q); }
    void Dropped(World world, Quest q) { foreach (var p in parts) p.Dropped(world, q); }
    void Completed(World world, Quest q) { foreach (var p in parts) p.Completed(world, q); }
    string? Command(World world, GuildSite site, BoardCommand b) => parts.Select(p => p.Command(world, site, b)).FirstOrDefault(x => x is not null);

    /// <summary>The board of a site changed (a rank change, a trial): forget the rolled offers so the next look rolls again.</summary>
    internal void ForgetOffers() => offers.Clear();

    // ---- save and hash ----

    public void Write(Stream stream) => SaveFile.Write(stream, state);

    public void Read(Stream stream)
    {
        state = SaveFile.Read(stream, out var problem);
        if (problem is not null) GuildQuestsMod.LogError(problem);
        // 0.5: an older save is brought onto the trial floors here, before any tick (review 2026-11-09: done only in the first step, a save written while
        // paused right after loading kept 0.4's quest seals as fights won, for good). Pure; StartCharter does the same for a game with no guild data.
        if (!state.FloorsLoaded) ConvertOlderSave();
        // The fight rules are static: a world read must not keep the previous world's participants (their ids now name other characters).
        FightRules.Reset();
    }

    /// <summary>
    /// 0.7.6: an imported game starts without any mod's saved data, so the guild progress was lost. Read it from the imported save's own file and
    /// keep what goes with the player's people (<see cref="Carryover"/>). A missing or unreadable file leaves the fresh start, logged.
    /// </summary>
    public void Ready(World world, bool fromSave)
    {
        if (world.Start.Kind != WorldStartKind.Import || world.Start.SaveFolder is not { } folder) return;
        string path = Path.Combine(folder, "meitou-mods", GuildQuestsMod.ModId + ".dat");
        try
        {
            if (!File.Exists(path)) { GuildQuestsMod.Log($"import: {path} not found, the guild starts fresh"); return; }
            if (Carryover.EntryOf(File.ReadAllBytes(path), Carryover.SystemName) is not { } entry)
            {
                GuildQuestsMod.Log("import: the imported save has no guild data, the guild starts fresh");
                return;
            }
            var old = SaveFile.Read(new MemoryStream(entry, writable: false), out var problem);
            if (problem is not null) GuildQuestsMod.LogError("import: " + problem);
            if (!old.FloorsLoaded) Conversion.FromCharter(old);
            if (!Carryover.HasProgress(old)) return;
            state = Carryover.FromImport(old, out int dropped);
            FightRules.Reset();
            ForgetOffers();
            GuildQuestsMod.Log($"import: guild progress brought over (rank {state.Standing.Rank}, {state.Standing.Reputation} reputation, "
                + $"{state.Seals.Count} guilds won, {state.QuestDone.Count} with a job done; {dropped} held quest(s) left in the old world)");
            world.Post(Words.Imported(state.Standing.Rank, dropped));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException)
        {
            GuildQuestsMod.LogError($"import: guild progress not read from {path} ({e.Message}), the guild starts fresh");
        }
    }

    /// <summary>An older (0.4) save's seals become jobs done and its rank wins (<see cref="Conversion.FromCharter"/>), logged once.</summary>
    internal void ConvertOlderSave()
    {
        int seals = state.Seals.Count;
        var rank = state.Standing.Rank;
        Conversion.FromCharter(state);
        GuildQuestsMod.Log($"trial floors: an older save brought over ({seals} seals -> {state.QuestDone.Count} guilds with a job done; rank {rank} -> "
            + $"{state.Seals.Count} guilds won + {state.Credited} credited wins)");
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(state.Standing.Reputation); h.Add((int)state.Standing.Rank); h.Add(state.Quests.Count);
        h.Add(state.TrialSite); h.Add(state.TrialPreviousRelation);
        foreach (var q in state.Quests) { h.Add(Rng.StableHash(q.Offer.Id)); h.Add(q.Progress); h.Add(q.Counted.Count); h.Add(q.Platoon); h.Add(q.Days); }
        h.Add(state.Bank); h.Add(state.MilestonesAnnounced); h.Add(state.QuestsDone); h.Add(state.Visited.Count);
        foreach (var (site, hour) in state.Seals.OrderBy(kv => kv.Key)) { h.Add(site); h.Add(hour); }
        foreach (var (site, hour) in state.QuestDone.OrderBy(kv => kv.Key)) { h.Add(site); h.Add(hour); }
        h.Add(state.Credited); h.Add(state.LastLoss.Count); h.Add(state.ClearedSite); h.Add(state.Fighters.Count);
        h.Add(state.Taken.Count); h.Add(state.StaffPlaced.Count);
        foreach (var (site, (d, n)) in state.Rerolls.OrderBy(kv => kv.Key)) { h.Add(site); h.Add(d); h.Add(n); }
        foreach (var p in parts) p.Hash(ref h);
    }
}
