namespace GuildQuests.Core;

/// <summary>One offer row as the board shows it (design §8 "Left").</summary>
public sealed record OfferRow(string Id, string Title, string Where, string Reward, string Limit, string Tooltip, bool Taken)
{
    /// <summary>The offer is the first job for a guild other than this board's (a letter or a caravan to one with no job done yet, 0.5): its info line
    /// starts with "new" (it pays half again and opens that guild's trial floor).</summary>
    public bool FirstJob { get; init; }

    /// <summary>
    /// The row's second line (0.4): where and the pay, short ("9,800 cats, 112 rep"), a "new" mark first (0.5: a first job for another guild). The time limit is the same on every row and
    /// is in the tooltip and the heading's tooltip: with it the line ran past the row at rank C and the game cut its end off.
    /// </summary>
    public string Info => (FirstJob ? "new  |  " : "") + $"{(WhereShort.Length > 0 ? WhereShort : Where)}  |  {Words.RewardShort(Reward)}";

    /// <summary>Where, for the short line: a letter or caravan's title names its guild already, so only the way there.</summary>
    public string WhereShort { get; init; } = "";
}

/// <summary>One accepted quest as the board shows it (design §8 "Right"). <see cref="CanDeliver"/>: items the squad carries that it still wants.</summary>
public sealed record QuestRow(string Id, string Title, string Progress, string TimeLeft, int CanDeliver, bool Done, string Tooltip)
{
    /// <summary>The row's second line: "2/5  |  4 days left"; a done quest (0.6) "5/5  |  hand in within 4 days" (it still runs out if not handed in).</summary>
    public string Info => Done ? $"{Progress}  |  hand in within {TimeLeft}" : $"{Progress}  |  {TimeLeft} left";
}

/// <summary>
/// The guild charter as a board shows it (0.4; 0.5 "trial floors"). <see cref="Count"/>: trial fights won (trials off: guilds served);
/// <see cref="Names"/>: every guild town in MyGUI colour tags; <see cref="Tip"/>: the whole charter, one guild a line; <see cref="States"/>: each guild's
/// trial floor (null with trials off).
/// </summary>
public sealed record CharterView(int Count, int Fallen, bool HereWon, bool HereDone, string Title, string Next, string Names, string Tip, int Bank,
    bool Trials = true, IReadOnlyList<FloorState>? States = null)
{
    public static readonly CharterView None = new(0, 0, false, false, "", "", "", "", 0);

    /// <summary>"GUILD CHARTER  7 / 20 wins  -  Wayfarer" (trials off: "guilds served").</summary>
    public string Head => $"GUILD CHARTER  {Count} / {CharterRules.Guilds} {(Trials ? "wins" : "guilds served")}" + (Title.Length > 0 ? $"  -  {Title}" : "");

    /// <summary>Where to go next (<see cref="Next"/>), or done.</summary>
    public string NextLine => Count >= CharterRules.Guilds ? (Trials ? "Every trial fight is won" : "Every guild is served") : Next;

    /// <summary>The offers heading: on a board with no job done yet, the first quest there opens its trial floor (and pays half again).</summary>
    public string OffersHead => HereDone ? "TODAY'S QUESTS" : Trials ? "TODAY'S QUESTS - THE FIRST OPENS THE TRIAL FLOOR" : "TODAY'S QUESTS - THE FIRST PAYS HALF AGAIN";
}

/// <summary>Where a guild's trial floor stands for you (0.5): won, open now, waiting for a job done there, for reputation, or for the retry wait.</summary>
public enum FloorState { Won, Open, NeedsQuest, NeedsReputation, Waiting }

/// <summary>The trial floors as the board says them (0.5). Pure, tested.</summary>
public static class FloorRows
{
    /// <summary>A guild's floor state from the warden's own check (a fight running elsewhere does not close a floor here).</summary>
    public static FloorState StateOf(GuildState s, int site, double hour, Tuning t) => FloorRules.Check(s, site, hour, t, fightRunning: false) switch
    {
        FloorRefusal.AlreadyWon => FloorState.Won,
        FloorRefusal.NoQuestHere or FloorRefusal.TrialsOff => FloorState.NeedsQuest,
        FloorRefusal.ReputationShort => FloorState.NeedsReputation,
        FloorRefusal.Waiting => FloorState.Waiting,
        _ => FloorState.Open,
    };

    /// <summary>
    /// The status line: "Wins 6 of 20  -  next fight needs 870 reputation (you have 812)  -  open now: Heng, Stoat"; after 20 wins "Wins 20 of 20  -  rank S".
    /// At most three open guilds are named ("and 2 more").
    /// </summary>
    public static string Status(int wins, int rep, int bar, IReadOnlyList<string> open)
    {
        if (wins >= CharterRules.Guilds) return $"Wins {CharterRules.Guilds} of {CharterRules.Guilds}  -  rank S";
        string names = open.Count == 0 ? "" : string.Join(", ", open.Take(3)) + (open.Count > 3 ? $" and {open.Count - 3} more" : "");
        return $"Wins {wins} of {CharterRules.Guilds}  -  next fight needs {bar:N0} reputation (you have {rep:N0})" + (names.Length > 0 ? $"  -  open now: {names}" : "");
    }

    /// <summary>
    /// This hall's trial floor in a few words, for the line where 0.4's trial button was: "Trial floor: open (fight 7)". <paramref name="running"/>: a
    /// fight is on upstairs here now; <paramref name="cleared"/>: the warden let you up here (the clearance still runs).
    /// </summary>
    public static string Here(FloorState state, int fight, int bar, double waitHours, bool running = false, bool cleared = false) =>
        running ? $"Trial floor: fight {fight} under way"
        : state switch
        {
            FloorState.Won => "Trial floor: won",
            FloorState.Open => cleared ? "Trial floor: cleared, speak to the officiant" : $"Trial floor: open (fight {fight})",
            FloorState.NeedsQuest => "Trial floor: do a job here first",
            FloorState.NeedsReputation => $"Trial floor: fight {fight} needs {bar:N0} rep",
            _ => $"Trial floor: wait {Words.TimeLeft(waitHours)}",
        };

    /// <summary>
    /// The nearest guild whose trial floor is open to you now, seen from the guild of <paramref name="here"/> (0.6: the warden and the "reputation
    /// opens fight n" message name it); <paramref name="includeHere"/>: that guild itself counts (it comes first). Null when none, or when the guild
    /// of <paramref name="here"/> is not in the world.
    /// </summary>
    public static CharterGuild? NearestOpen(GuildState s, IReadOnlyList<CharterGuild> guilds, int here, double hour, Tuning t, bool includeHere = false)
    {
        if (!t.Trials || guilds.FirstOrDefault(g => g.Site == here) is not { } me || !float.IsFinite(me.X) || !float.IsFinite(me.Z)) return null;
        return guilds.Where(g => (includeHere || g.Site != here) && g.Site is >= 0 and < CharterRules.Guilds && float.IsFinite(g.X) && float.IsFinite(g.Z)
                && !s.Fallen.Contains(g.Site) && StateOf(s, g.Site, hour, t) == FloorState.Open)
            .OrderBy(g => g.Site == here ? -1 : (g.X - me.X) * (g.X - me.X) + (g.Z - me.Z) * (g.Z - me.Z)).ThenBy(g => g.Site).FirstOrDefault();
    }

    /// <summary>The towns whose floor is open now: this board's own first, then the nearest (a guild not in the world last, by site).</summary>
    public static List<string> OpenNear(IReadOnlyList<FloorState> states, IReadOnlyList<CharterGuild> guilds, int here, IReadOnlySet<int> fallen)
    {
        var me = guilds.FirstOrDefault(g => g.Site == here);
        float hx = me?.X ?? float.NaN, hz = me?.Z ?? float.NaN;
        bool located = float.IsFinite(hx) && float.IsFinite(hz);
        return [.. guilds.Where(g => g.Site >= 0 && g.Site < states.Count && states[g.Site] == FloorState.Open && !fallen.Contains(g.Site))
            .OrderBy(g => g.Site == here ? -1 : located && float.IsFinite(g.X) ? (g.X - hx) * (g.X - hx) + (g.Z - hz) * (g.Z - hz) : float.MaxValue)
            .ThenBy(g => g.Site).Select(g => g.Town)];
    }

    /// <summary>
    /// The board <paramref name="b"/> with its trial-floor fields for the guild of <paramref name="here"/> (0.5): trials on, no rank cap, the next fight's
    /// bar (filling from the fight before's), this hall's floor line and the status line; trials off, the rank's cap kept and no floor lines.
    /// <paramref name="hasFloor"/>: the hall has a measured trial floor and the fight rules are installed; <paramref name="runningSite"/>: where a fight
    /// is on now (-1: none). Pure, tested.
    /// </summary>
    public static BoardSnapshot WithFloors(BoardSnapshot b, GuildState s, IReadOnlyList<CharterGuild> guilds, int here, double hour, Tuning t,
        bool hasFloor = true, int runningSite = -1)
    {
        if (!t.Trials) return b with { Trials = false, Bar = null, FromBar = 0, FightNumber = FloorRules.FightNumber(s), FloorHere = "", FloorStatus = "" };
        int fight = FloorRules.FightNumber(s), bar = Ladder.BarOf(fight);
        IReadOnlyList<FloorState> states = b.Chart.States is { Count: CharterRules.Guilds } known ? known
            : [.. Enumerable.Range(0, CharterRules.Guilds).Select(i => StateOf(s, i, hour, t))];
        var stateHere = here is >= 0 and < CharterRules.Guilds ? states[here] : FloorState.NeedsQuest;
        string line = !hasFloor ? "Trial floor: closed here"
            : Here(stateHere, fight, bar, FloorRules.WaitLeft(s, here, hour, t), running: runningSite == here,
                cleared: stateHere == FloorState.Open && FloorRules.Cleared(s, here, hour));
        return b with
        {
            Cap = null, Trials = true, Bar = s.Wins >= Ladder.Fights ? null : bar, FromBar = fight > 1 ? Ladder.BarOf(fight - 1) : 0, FightNumber = fight,
            FloorHere = line, FloorStatus = Status(s.Wins, s.Standing.Reputation, bar, OpenNear(states, guilds, here, s.Fallen)),
        };
    }
}

/// <summary>
/// What the board window shows, made by the guild system on the sim thread and read by the window (volatile, replaced whole; design §8).
/// <see cref="Site"/> -1: no board open. <see cref="Cap"/>: trials off, the rank's cap (null at S; <see cref="FloorRows.WithFloors"/> clears it with trials
/// on); <see cref="Bar"/>: trials on, the next fight's reputation bar (null after 20 wins), the bar filling from <see cref="FromBar"/>.
/// </summary>
public sealed record BoardSnapshot(int Site, string Town, Standing Standing, int? Cap, string NextRank, bool Licence, int Cats,
    int RerollCost, string Refresh, IReadOnlyList<OfferRow> Offers, IReadOnlyList<QuestRow> Quests, long Tick, CharterView? Charter = null)
{
    public static readonly BoardSnapshot None = new(-1, "", Standing.Start, 100, "E", false, 0, 300, "", [], [], 0);

    public CharterView Chart => Charter ?? CharterView.None;

    public bool Trials { get; init; }
    public int? Bar { get; init; }
    public int FromBar { get; init; }
    public int FightNumber { get; init; } = 1;
    /// <summary>The short line about this hall's trial floor, and the long status line (wins, the next bar, guilds open now).</summary>
    public string FloorHere { get; init; } = "";
    public string FloorStatus { get; init; } = "";

    public string Header => $"Quest Board - Adventurers Guild of {Town}";

    /// <summary>"Rank D - 340 / 600 reputation" (trials off), "Rank C - 812 reputation" (trials on, and at S).</summary>
    public string RankLine => !Trials && Cap is { } cap ? $"Rank {Standing.Rank} - {Standing.Reputation:N0} / {cap:N0} reputation" : $"Rank {Standing.Rank} - {Standing.Reputation:N0} reputation";

    /// <summary>The reputation bar's text: trials on "812 / 870" (to the next fight's bar); trials off "1,000 / 1,000 (+140 kept)" (0.4's bank).</summary>
    public string RepText => Trials
        ? (Bar is { } bar ? $"{Standing.Reputation:N0} / {bar:N0}" : $"{Standing.Reputation:N0}")
        : (Cap is { } cap ? $"{Standing.Reputation:N0} / {cap:N0}" : $"{Standing.Reputation:N0}") + (Chart.Bank > 0 ? $" (+{Chart.Bank:N0} kept)" : "");

    /// <summary>How full the reputation bar is, 0..1: toward the next fight's bar with trials on, toward the rank's cap without.</summary>
    public double Progress => Trials
        ? Bar is { } bar ? Math.Clamp((Standing.Reputation - FromBar) / (double)Math.Max(1, bar - FromBar), 0, 1) : 1
        : Standing.Progress;

    public string NextLine => Trials ? (Bar is null ? "All 20 fights" : $"Next: fight {FightNumber}") : Cap is null ? "Highest rank" : $"Next: rank {NextRank}";
}

/// <summary>Builds the board's rows from the state (pure, tested).</summary>
public static class BoardRows
{
    /// <summary>
    /// Where an offer's job is, as the board at (guildX, guildZ) says it: "hand in at any guild", "to Heng, 1.2 km north", "around this town" or a
    /// direction. A kill or hunt target's spot is the middle of the nearest area it roams in: in the guild's own area that is just "around this town".
    /// </summary>
    public static string WhereOf(Offer o, float guildX, float guildZ) => o.Kind is QuestKind.BringItems ? "hand in at any guild"
        : o.Kind is QuestKind.Escort or QuestKind.Courier ? $"to {o.TargetName}, {Words.Direction(guildX, guildZ, o.X, o.Z)}"
        : o.Kind is QuestKind.KillFaction or QuestKind.HuntAnimal && Zones.Of(o.X, o.Z) == Zones.Of(guildX, guildZ) ? "around this town"
        : Words.Direction(guildX, guildZ, o.X, o.Z);

    /// <summary>
    /// An offer as the board at (guildX, guildZ) shows it. <paramref name="sealNote"/>: what it does for the charter ("" when nothing), said on its
    /// info line and in the tooltip.
    /// </summary>
    public static OfferRow Offer(Offer o, float guildX, float guildZ, Tuning t, bool taken, string sealNote = "", bool? markSeal = null)
    {
        string where = WhereOf(o, guildX, guildZ);
        string limit = Words.Days(t.DaysPerQuest);
        string tip = $"{Words.Title(o)}\nWhere:\t{where}\nReward:\t{Words.Reward(o.Cats, o.Rep)}\nTime:\t{limit} once accepted"
            + (o.Contract.Length > 0 ? "\nA guild contract." : "")
            + (o.Kind == QuestKind.Courier ? "\nDeliver it at that guild's board, then hand the quest in." : "")
            + (sealNote.Length > 0 ? "\n" + sealNote : "");
        return new OfferRow(o.Id, Words.Title(o), where, Words.Reward(o.Cats, o.Rep), limit, tip, taken)
        {
            FirstJob = markSeal ?? sealNote.Length > 0,
            WhereShort = o.Kind is QuestKind.Escort or QuestKind.Courier ? Words.Direction(guildX, guildZ, o.X, o.Z) : "",
        };
    }

    /// <summary>
    /// An accepted quest as the board at (hereX, hereZ) shows it: directions from this board (0.4: they were from the guild that posted it, wrong once
    /// you had travelled). <paramref name="from"/>: the town that posted it; <paramref name="deliverHere"/>: a letter whose guild this is.
    /// </summary>
    public static QuestRow Quest(Quest q, double hour, int carried, Tuning t, float hereX, float hereZ, string from = "", bool deliverHere = false,
        string sealNote = "", bool atBoard = true)
    {
        double left = q.DueHour(t) - hour;
        int can = q.Offer.Kind == QuestKind.Courier ? (deliverHere && !q.Done ? 1 : 0) : Math.Min(carried, QuestBook.Wanted(q));
        // 0.6: a letter at its own guild's board can be handed in at once (COMPLETE delivers it first): the row counts as done here.
        bool handInHere = q.Offer.Kind == QuestKind.Courier && deliverHere && !q.Done;
        string where = q.Done ? "done: hand it in at any guild board"
            : q.Offer.Kind == QuestKind.BringItems ? "hand in at any guild"
            : handInHere ? "deliver it here (COMPLETE delivers and hands it in)"
            : q.Offer.Kind is QuestKind.Escort or QuestKind.Courier ? $"to {q.Offer.TargetName}, {Words.Direction(hereX, hereZ, q.Offer.X, q.Offer.Z)}"
            : Words.Direction(hereX, hereZ, q.Offer.X, q.Offer.Z);
        string tip = $"{Words.Title(q.Offer)}\nWhere:\t{where}\nProgress:\t{Words.Progress(q)}\nReward:\t{Words.Reward(q.Offer.Cats, q.Offer.Rep)}\nTime left:\t{Words.TimeLeft(left)}"
            + (from.Length > 0 ? $"\nPosted by the guild of {from}." : "")
            + (atBoard && q.Offer.Kind == QuestKind.BringItems ? $"\nYour people at this board carry {carried}." : "")
            + (sealNote.Length > 0 ? "\n" + sealNote : "");
        return new QuestRow(q.Offer.Id, Words.Title(q.Offer), handInHere ? "deliver here" : Words.Progress(q), Words.TimeLeft(left), can, q.Done || handInHere, tip);
    }

    /// <summary>"New quests in 7 h" (game hours to the next day).</summary>
    public static string Refresh(double hour) => $"New quests in {Words.TimeLeft(24 - hour % 24)}";
}

/// <summary>One guild as the charter lists it: its site, town, where it stands (NaN: not in the world) and whether a character of yours reached it.</summary>
public sealed record CharterGuild(int Site, string Town, float X, float Z);

/// <summary>The charter strip and its tooltip (0.4). Pure, tested.</summary>
public static class CharterRows
{
    /// <summary>Colours on the board's light parchment (MyGUI tags): sealed dark gold, visited ink, not yet visited faded, fallen dull red.</summary>
    public const string SealedColour = "#8A5A00", VisitedColour = "#2C1E14", UnvisitedColour = "#9A8F80", FallenColour = "#8A2E22", InkColour = "#140806";

    /// <summary>
    /// Between two towns: a comma and ONE space, in the text's own ink. The game's painter finds each wrapped line in the text to place the colours, and its
    /// wrap keeps one space of a run: with several spaces the lines were not found and every colour slid along the line (seen in game, 2026-11-08).
    /// </summary>
    public const string Separator = InkColour + ", ";

    /// <summary>The same names for a dark panel (the plain fallback board): light gold, light ink, grey, light red.</summary>
    public static string OnDark(string names) => names.Replace(SealedColour, "#E8C15A").Replace(VisitedColour, "#E6DCC8")
        .Replace(UnvisitedColour, "#8C8478").Replace(FallenColour, "#C8705E").Replace(InkColour, "#BFB4A0");

    /// <summary>
    /// The charter as the board of <paramref name="here"/> shows it (0.5). <paramref name="guilds"/>: all 20 (index = site); <paramref name="hour"/>: now
    /// (for the retry waits). Trials on, each town's colour: gold won, dark a job done (with "*" when its floor is open now), pale no job done yet, red
    /// fallen; trials off: gold served, dark visited, pale not yet visited, red fallen.
    /// </summary>
    public static CharterView Build(GuildState s, IReadOnlyList<CharterGuild> guilds, int here, Tuning t, double hour)
    {
        bool trials = t.Trials;
        int count = s.PerkCount(t);
        var me = guilds.FirstOrDefault(g => g.Site == here);
        float hx = me?.X ?? float.NaN, hz = me?.Z ?? float.NaN;
        bool located = float.IsFinite(hx) && float.IsFinite(hz);
        var states = trials ? Enumerable.Range(0, CharterRules.Guilds).Select(i => FloorRows.StateOf(s, i, hour, t)).ToArray() : null;
        int fight = FloorRules.FightNumber(s), bar = Ladder.BarOf(fight);
        string Dir(CharterGuild g) => located && float.IsFinite(g.X) ? Words.Direction(hx, hz, g.X, g.Z) : "";
        CharterGuild? Nearest(Func<CharterGuild, bool> want) => guilds.Where(g => float.IsFinite(g.X) && !s.Fallen.Contains(g.Site) && want(g))
            .OrderBy(g => g.Site == here ? -1 : located ? (g.X - hx) * (g.X - hx) + (g.Z - hz) * (g.Z - hz) : g.Site).ThenBy(g => g.Site).FirstOrDefault();

        string next = "";
        if (trials && states is not null)
        {
            if (Nearest(g => states[g.Site] == FloorState.Open) is { } open)
                next = open.Site == here ? $"Trial floor open here: fight {fight}" : $"Open now: {open.Town}, {Dir(open)}";
            else if (Nearest(g => states[g.Site] == FloorState.NeedsQuest) is { } job) next = job.Site == here ? "Next: a job for this guild" : $"Next job: {job.Town}, {Dir(job)}";
            else if (Nearest(g => states[g.Site] == FloorState.NeedsReputation) is not null) next = $"Next fight needs {bar:N0} reputation";
            // 0.6: every guild left waits after a loss (the reputation is there): say when, not that reputation is missing.
            else if (guilds.Where(g => float.IsFinite(g.X) && !s.Fallen.Contains(g.Site) && states[g.Site] == FloorState.Waiting)
                .OrderBy(g => FloorRules.WaitLeft(s, g.Site, hour, t)).ThenBy(g => g.Site).FirstOrDefault() is { } wait)
                next = wait.Site == here ? $"Trial floor here again in {Words.TimeLeft(FloorRules.WaitLeft(s, wait.Site, hour, t))}"
                    : $"Next fight: {wait.Town} in {Words.TimeLeft(FloorRules.WaitLeft(s, wait.Site, hour, t))}";
        }
        else if (Nearest(g => !s.QuestDone.ContainsKey(g.Site)) is { } unserved) next = unserved.Site == here ? "Next: a job for this guild" : $"Next guild: {unserved.Town}, {Dir(unserved)}";

        var names = new List<string>();
        var lines = new List<string>
        {
            trials ? $"Guild charter: {s.Wins} of {CharterRules.Guilds} trial fights won. A job for a guild opens its trial floor; win the fight there for its seal."
                : $"Guild charter: a job done for {s.QuestDone.Count} of {CharterRules.Guilds} guilds.",
            trials ? "Gold: won. Dark: a job done, not yet won (* open now). Pale: no job done yet. Red: fallen."
                : "Gold: a job done. Dark: visited. Pale: not yet visited. Red: fallen.",
        };
        foreach (var g in guilds.OrderBy(g => g.Site))
        {
            bool fallen = s.Fallen.Contains(g.Site);
            bool won = s.Seals.ContainsKey(g.Site), done = s.QuestDone.ContainsKey(g.Site);
            var st = states?[g.Site];
            string colour = trials
                ? fallen ? FallenColour : won ? SealedColour : done ? VisitedColour : UnvisitedColour
                : fallen ? FallenColour : done ? SealedColour : s.Visited.Contains(g.Site) ? VisitedColour : UnvisitedColour;
            string town = g.Town.Replace("#", "##");
            string mark = trials && !fallen && st == FloorState.Open ? "*" : "";
            names.Add(colour + (g.Site == here ? $"[{town}]" : town) + mark);
            string state = fallen ? (trials ? "fallen, counted as won" : "fallen, counted as served")
                : !trials ? (done && s.QuestDone.TryGetValue(g.Site, out double dh) ? $"a job done on day {(int)Math.Floor(dh / 24) + 1}" : s.Visited.Contains(g.Site) ? "visited" : "not yet visited")
                : st switch
                {
                    FloorState.Won => s.Seals.TryGetValue(g.Site, out double h) ? $"won on day {(int)Math.Floor(h / 24) + 1}" : "won",
                    FloorState.Open => $"open: fight {fight} now",
                    FloorState.NeedsReputation => $"a job done; fight {fight} needs {bar:N0} reputation",
                    FloorState.Waiting => $"wait {Words.TimeLeft(FloorRules.WaitLeft(s, g.Site, hour, t))}",
                    _ => "do a job here first",
                };
            string far = g.Site == here ? "here" : Dir(g);
            lines.Add($"{g.Town}:\t{state}{(far.Length > 0 && !won && !fallen ? " - " + far : "")}");
        }
        lines.Add("");
        foreach (var m in CharterRules.Milestones)
            lines.Add($"{m.Count} {(trials ? "wins" : "guilds served")}, {m.Title}: {m.Perk}{(count >= m.Count ? " (yours)" : "")}");
        if (trials && s.Credited > 0) lines.Add($"Wins credited from your rank before the trial floors: {s.Credited}.");
        if (!trials && s.Bank > 0) lines.Add($"Reputation kept for after your next promotion: {s.Bank:N0}.");
        if (s.QuestsDone > 0 || s.QuestDone.Count > 0)
            lines.Add($"Quests handed in: {s.QuestsDone}." + (double.IsFinite(s.CharterStartHour) ? $" Charter begun on day {(int)Math.Floor(s.CharterStartHour / 24) + 1}." : ""));
        return new CharterView(count, s.Fallen.Count, s.Seals.ContainsKey(here), s.QuestDone.ContainsKey(here), CharterRules.TitleOf(count), next,
            string.Join(Separator, names), string.Join("\n", lines), trials ? 0 : s.Bank, trials, states);
    }

    /// <summary>
    /// What an offer does for the charter (0.5): "" when nothing, else which guilds it is the first job for (with trials on it opens their trial floors;
    /// either way the first job for a guild pays half again).
    /// </summary>
    public static string SealNote(GuildState s, Offer o, Func<int, string> town, bool trials = true)
    {
        var first = CharterRules.SealsOf(o).Where(site => !s.QuestDone.ContainsKey(site)).ToList();
        if (first.Count == 0) return "";
        string list = string.Join(" and ", first.Select(x => "the guild of " + town(x)));
        return trials ? $"Your first job for {list}: it opens the trial floor {(first.Count == 1 ? "there" : "at each")}, and pays half again."
            : $"Your first job for {list}: it pays half again.";
    }
}
