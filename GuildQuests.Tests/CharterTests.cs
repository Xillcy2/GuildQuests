using System.Text;
using Meitou.Data.Ui;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Ui;

namespace GuildQuests.Tests;

/// <summary>The guild charter (0.4; 0.5: seals are fights won, trials off keeps the bank), letters, perks, deadlines, save sections, the board strip.</summary>
public class CharterRuleTests
{
    static readonly Tuning T = new();

    [Fact]
    public void A_quest_seals_the_guild_that_posted_it_and_a_letter_or_caravan_its_destination_too()
    {
        Assert.Equal([3], CharterRules.SealsOf(new Offer("1.3.0.0", 3, QuestKind.KillFaction, "f", "Dust Bandits", 4, 0, 0, 400, 16, Rank.F)));
        Assert.Equal([3, 9], CharterRules.SealsOf(new Offer("1.3.0.1", 3, QuestKind.Courier, "letter.9", "Bad Teeth", 1, 0, 0, 400, 16, Rank.F, "", 9)));
        Assert.Equal([3, 15], CharterRules.SealsOf(new Offer("1.3.0.2", 3, QuestKind.Escort, "guild.15", "Heng", 1, 0, 0, 400, 16, Rank.B, "", 15)));
    }

    [Fact]
    public void Milestones_give_a_title_and_perks()
    {
        Assert.Equal(["", "Wayfarer", "Pathfinder", "Envoy", "Guildmaster"], new[] { 4, 5, 10, 15, 20 }.Select(CharterRules.TitleOf));
        Assert.Equal([0, 1, 2, 3, 4], new[] { 0, 5, 12, 15, 20 }.Select(CharterRules.Reached));
        Assert.Equal([300, 150, 0], new[] { 4, 5, 20 }.Select(n => CharterRules.RerollCost(T, n)));
        Assert.Equal(T.Reach, CharterRules.Board(T, 9).Reach);
        Assert.Equal(T.Reach.Select(r => r + 1), CharterRules.Board(T, 10).Reach);
        Assert.Equal(1.15, CharterRules.Board(T, 15).CatsMultiplier, 6);
        Assert.Equal(1, CharterRules.Board(T, 14).CatsMultiplier, 6);
    }
}

public class BankTests
{
    static readonly Tuning T = new();

    [Fact]
    public void Without_trials_the_rank_waits_for_quests_done_then_catches_up()
    {
        var off = T with { Trials = false };
        var s = new GuildState();
        s.Gain(700, off);                                    // no guild with a quest done: held at F's cap, the rest kept
        Assert.Equal((new Standing(100, Rank.F), 600), (s.Standing, s.Bank));
        for (int i = 0; i < 4; i++) s.QuestDone[i] = 10;      // 4 guilds with a quest done open rank C (0.5: quests in place of 0.4's seals)
        s.Settle(off);
        Assert.Equal((new Standing(700, Rank.C), 0), (s.Standing, s.Bank));
    }

    [Fact]
    public void A_rank_reached_before_the_charter_is_never_lost()
    {
        var s = new GuildState { Standing = new Standing(700, Rank.C) };          // a 0.3 save: no seals
        s.Gain(1000, T with { Trials = false });
        Assert.Equal((new Standing(1000, Rank.C), 700), (s.Standing, s.Bank));
    }
}

public class CharterQuestTests
{
    static readonly Tuning T = new();
    static Offer Kill(int site = 0, string id = "1.0.0.0") => new(id, site, QuestKind.KillFaction, "f", "Dust Bandits", 1, 0, 0, 400, 16, Rank.F);

    [Fact]
    public void The_first_job_for_a_guild_pays_half_again_and_later_ones_do_not()
    {
        var s = new GuildState();
        QuestBook.Accept(s, Kill(), 0, true, T);
        s.Quests[0].Progress = 1;
        Assert.True(QuestBook.FirstQuestHere(s, s.Quests[0]));
        Assert.Equal((600, 24), QuestBook.Complete(s, "1.0.0.0", T, CharterRules.SealBonus));
        s.QuestDone[0] = 1;                                                  // 0.5: the job done there (FloorRules.MarkQuestDone)
        QuestBook.Accept(s, Kill(id: "2.0.0.0"), 30, true, T);
        s.Quests[0].Progress = 1;
        Assert.False(QuestBook.FirstQuestHere(s, s.Quests[0]));
        Assert.Equal((400, 16), QuestBook.Complete(s, "2.0.0.0", T));
        Assert.Equal(2, s.QuestsDone);
    }

    [Fact]
    public void A_quest_keeps_the_days_it_was_accepted_with()
    {
        var s = new GuildState();
        QuestBook.Accept(s, Kill(), 0, true, T with { DaysPerQuest = 5 });
        var shorter = T with { DaysPerQuest = 1 };
        Assert.Empty(QuestBook.Expire(s, 30, shorter));                  // 30 h: under its own 5 days, though the setting now says 1
        Assert.Single(QuestBook.Expire(s, 5 * 24 + 1, shorter));
    }

    [Fact]
    public void A_quest_from_before_04_follows_the_setting()
    {
        var q = new Quest { Offer = Kill(), AcceptedHour = 10 };
        Assert.Equal(10 + 3 * 24, q.DueHour(T with { DaysPerQuest = 3 }));
    }

    [Fact]
    public void Letters_go_to_the_nearest_guilds_without_your_seal_within_the_rank_distance()
    {
        (int Site, int Zones, bool Done)[] others = [(1, 2, true), (2, 3, false), (3, 4, false), (4, 4, false), (5, 9, false)];
        var picks = Enumerable.Range(0, 30).Select(d => LetterRules.Pick(others, Rank.F, d, 0)).ToHashSet();
        Assert.Equal([2, 3, 4], picks.Order());                         // rank F: 4 zones; the done one only when nothing else is left
        Assert.Contains(5, Enumerable.Range(0, 30).Select(d => LetterRules.Pick(others.Where(x => x.Site != 2 && x.Site != 3).ToArray(), Rank.D, d, 0)));
        var allDone = others.Select(x => x with { Done = true }).ToArray();
        Assert.Contains(1, Enumerable.Range(0, 30).Select(d => LetterRules.Pick(allDone, Rank.F, d, 0)));
        Assert.Equal(-1, LetterRules.Pick([(Site: 5, Zones: 9, Done: false)], Rank.F, 1, 0));
    }

    [Fact]
    public void A_letter_aims_at_a_guild_with_no_job_done_yet()
    {
        // 0.5: from guild 2, guild 3 has a job done and guild 4 not, both within reach: every roll picks 4.
        (int Site, int Zones, bool Done)[] others = [(3, 1, true), (4, 2, false)];
        Assert.All(Enumerable.Range(0, 20), d => Assert.Equal(4, LetterRules.Pick(others, Rank.F, d, 2)));
    }

    [Fact]
    public void A_letter_pays_more_the_further_it_goes_up_to_a_cap()
    {
        var near = Rewards.Letter(Rank.F, 1, T);
        var far = Rewards.Letter(Rank.F, 8, T);
        var farther = Rewards.Letter(Rank.F, 40, T);
        Assert.True(far.Cats > near.Cats && far.Rep > near.Rep);
        Assert.Equal(Rewards.Letter(Rank.F, 15, T), farther);           // x4 cats and x2.5 reputation from 15 zones on
        Assert.True(Rewards.Letter(Rank.C, 4, T).Cats > Rewards.Letter(Rank.F, 4, T).Cats);
    }

    [Fact]
    public void A_board_rolls_letters_priced_by_distance()
    {
        var c = new Candidate(QuestKind.Courier, "letter.3", "Squin", 4608 * 3, 0, Anywhere: true, Count: 1, Destination: 3);
        var offers = OfferBuilder.Build(new BoardRequest(0, 0, 0, 1, 0, Rank.F, [c]), T, n => (ulong)n);
        var o = Assert.Single(offers);
        Assert.Equal((QuestKind.Courier, 1, 3), (o.Kind, o.Count, o.Destination));
        Assert.Equal(Rewards.Letter(Rank.F, 3, T), (o.Cats, o.Rep));
        Assert.Equal("Carry a letter to the guild of Squin", Words.Title(o));
    }
}

public class CharterSaveTests
{
    static Offer Letter() => new("4.2.0.1", 2, QuestKind.Courier, "letter.5", "Stack", 1, 100, 200, 600, 20, Rank.F, "", 5);
    static Offer Kill(string id) => new(id, 2, QuestKind.KillFaction, "f", "Dust Bandits", 3, 0, 0, 400, 16, Rank.F);

    static GuildState Sample()
    {
        var s = new GuildState { Bank = 45, MilestonesAnnounced = 1, QuestsDone = 9 };
        s.Award([2, 6, 11], 77.5);
        s.Visited.UnionWith([2, 6, 11, 14]);
        var t = new Tuning();
        QuestBook.Accept(s, Kill("4.2.0.0"), 50, true, t with { DaysPerQuest = 7 });
        QuestBook.Accept(s, Letter(), 60, true, t with { DaysPerQuest = 4 });
        QuestBook.Accept(s, Kill("4.2.0.2"), 70, true, t);
        s.Quests.Find(q => q.Offer.Kind == QuestKind.Courier)!.Progress = 1;
        return s;
    }

    static byte[] Bytes(GuildState s) { var m = new MemoryStream(); SaveFile.Write(m, s); return m.ToArray(); }

    /// <summary>The file's sections (name, body) as written.</summary>
    static List<(string Name, byte[] Body)> SectionsOf(byte[] file)
    {
        var r = new BinaryReader(new MemoryStream(file), Encoding.UTF8);
        r.ReadInt32();
        int n = r.ReadInt32();
        var list = new List<(string, byte[])>();
        for (int i = 0; i < n; i++) { string name = r.ReadString(); int len = r.ReadInt32(); list.Add((name, r.ReadBytes(len))); }
        return list;
    }

    static byte[] FileOf(IEnumerable<(string Name, byte[] Body)> sections)
    {
        var m = new MemoryStream();
        using var w = new BinaryWriter(m, Encoding.UTF8);
        var list = sections.ToList();
        w.Write(1); w.Write(list.Count);
        foreach (var (name, body) in list) { w.Write(name); w.Write(body.Length); w.Write(body); }
        w.Flush();
        return m.ToArray();
    }

    [Fact]
    public void The_charter_letters_and_deadlines_round_trip()
    {
        var b = SaveFile.Read(new MemoryStream(Bytes(Sample())), out var problem);
        Assert.Null(problem);
        Assert.Equal([2, 6, 11], b.Seals.Keys.Order());
        Assert.Equal(77.5, b.Seals[6]);
        Assert.Equal([2, 6, 11, 14], b.Visited.Order());
        Assert.Equal((45, 1, 9), (b.Bank, b.MilestonesAnnounced, b.QuestsDone));
        Assert.Equal(3, b.Quests.Count);
        var letter = Assert.Single(b.Quests, q => q.Offer.Kind == QuestKind.Courier);
        Assert.Equal((Letter(), 1, 4), (letter.Offer, letter.Progress, letter.Days));
        Assert.Equal(7, b.Quests.Find(q => q.Offer.Id == "4.2.0.0")!.Days);
    }

    [Fact]
    public void A_letter_is_never_in_the_quests_section_an_older_mod_reads()
    {
        var sections = SectionsOf(Bytes(Sample()));
        var quests = sections.Single(x => x.Name == "quests").Body;
        Assert.Equal(2, BitConverter.ToInt32(quests, 1));                 // after the version byte: the two kill quests only
        // A 0.3 mod knows none of the new sections: without them the save still reads, with its classic quests.
        var old = FileOf(sections.Where(x => x.Name is not ("charter" or "letters" or "deadlines")));
        var b = SaveFile.Read(new MemoryStream(old), out var problem);
        Assert.Null(problem);
        Assert.Equal(2, b.Quests.Count);
        Assert.Empty(b.Seals);
    }

    [Fact]
    public void A_bad_charter_section_starts_fresh_without_throwing()
    {
        var sections = SectionsOf(Bytes(Sample()));
        var bad = sections.Select(x => x.Name == "charter" ? (x.Name, new byte[] { 1, 0xFF, 0xFF, 0xFF, 0x7F }) : x);
        var b = SaveFile.Read(new MemoryStream(FileOf(bad)), out var problem);
        Assert.NotNull(problem);
        Assert.Empty(b.Seals);
    }
}

public class CharterBoardTests
{
    static readonly Tuning T = new();

    static List<CharterGuild> Guilds() =>
        [.. Enumerable.Range(0, CharterRules.Guilds).Select(i => new CharterGuild(i, CharterRules.Labels[i], i * 4608f, 0))];

    [Fact]
    public void The_strip_colours_every_town_by_its_floor_and_marks_this_guild()
    {
        var s = new GuildState { Standing = new Standing(150, Rank.E) };
        s.Award([3], 30);                                                    // Squin won (fight 1); now fight 2 needs 300
        s.QuestDone[3] = 20; s.QuestDone[7] = 25;
        s.Visited.UnionWith([3, 5]);
        s.Fallen.Add(1);
        var v = CharterRows.Build(s, Guilds(), 5, T, hour: 40);
        Assert.Contains(CharterRows.SealedColour + "Squin", v.Names);
        Assert.Contains(CharterRows.UnvisitedColour + "[Stack]", v.Names);  // here, no job done yet (visiting no longer colours with trials on)
        Assert.Contains(CharterRows.VisitedColour + "Shark", v.Names);       // a job done, not yet won
        Assert.DoesNotContain("Shark*", v.Names);                            // ... and not open: fight 2 needs more reputation
        Assert.Contains(CharterRows.UnvisitedColour + "Admag", v.Names);
        Assert.Contains(CharterRows.FallenColour + "Mongrel", v.Names);
        Assert.Equal(1, v.Count);
        Assert.Equal("GUILD CHARTER  1 / 20 wins", v.Head);
        Assert.Equal("Next: a job for this guild", v.NextLine);              // nothing open: the nearest without a job, this one first
        Assert.Equal(20 + 2, v.Tip.Split('\n').Count(l => l.Contains(":\t") || l.StartsWith("Guild charter") || l.StartsWith("Gold")));
        Assert.Contains("Squin:\twon on day 2", v.Tip);
        Assert.Contains("Shark:\ta job done; fight 2 needs 300 reputation", v.Tip);
        Assert.Contains("Mongrel:\tfallen, counted as won", v.Tip);
        Assert.Contains("5 wins, Wayfarer: re-rolls cost half", v.Tip);
    }

    [Fact]
    public void An_open_floor_is_starred_and_named_next_and_a_wait_is_said()
    {
        var s = new GuildState { Standing = new Standing(320, Rank.E) };
        s.Award([3], 30);
        s.QuestDone[3] = 20; s.QuestDone[7] = 25; s.QuestDone[8] = 26;
        s.LastLoss[8] = 30;
        var v = CharterRows.Build(s, Guilds(), 5, T, hour: 40);
        Assert.Contains(CharterRows.VisitedColour + "Shark*", v.Names);
        Assert.Contains(CharterRows.VisitedColour + "Blister Hill" + CharterRows.Separator, v.Names);    // waiting: dark, no star
        Assert.StartsWith("Open now: Shark, ", v.NextLine);
        Assert.Contains("Shark:\topen: fight 2 now", v.Tip);
        Assert.Contains("Blister Hill:\twait 14 h", v.Tip);
        Assert.Equal(FloorState.Open, v.States![7]);
        Assert.Equal(FloorState.Waiting, v.States[8]);
        var here = CharterRows.Build(s, Guilds(), 7, T, hour: 40);
        Assert.Equal("Trial floor open here: fight 2", here.NextLine);
        Assert.Equal("TODAY'S QUESTS", here.OffersHead);
        Assert.Equal("TODAY'S QUESTS - THE FIRST OPENS THE TRIAL FLOOR", v.OffersHead);
    }

    [Fact]
    public void With_trials_off_the_strip_counts_guilds_served()
    {
        var off = T with { Trials = false };
        var s = new GuildState();
        s.QuestDone[3] = 20;
        s.Visited.UnionWith([3, 5]);
        s.Bank = 40;
        var v = CharterRows.Build(s, Guilds(), 5, off, hour: 40);
        Assert.Contains(CharterRows.SealedColour + "Squin", v.Names);
        Assert.Contains(CharterRows.VisitedColour + "[Stack]", v.Names);
        Assert.Null(v.States);
        Assert.Equal("GUILD CHARTER  1 / 20 guilds served", v.Head);
        Assert.Equal("Next: a job for this guild", v.NextLine);
        Assert.Equal("TODAY'S QUESTS - THE FIRST PAYS HALF AGAIN", v.OffersHead);
        Assert.Equal(40, v.Bank);
        Assert.Contains("5 guilds served, Wayfarer", v.Tip);
        Assert.DoesNotContain("*", v.Names);
    }

    [Fact]
    public void An_offer_says_which_floors_it_opens()
    {
        var s = new GuildState();
        s.QuestDone[2] = 0;
        var here = new Offer("1.2.0.0", 2, QuestKind.KillFaction, "f", "Dust Bandits", 3, 0, 0, 400, 16, Rank.F);
        var letter = new Offer("1.2.0.1", 2, QuestKind.Courier, "letter.5", "Stack", 1, 0, 0, 400, 16, Rank.F, "", 5);
        Assert.Equal("", CharterRows.SealNote(s, here, i => CharterRules.Labels[i]));
        Assert.Equal("Your first job for the guild of Stack: it opens the trial floor there, and pays half again.",
            CharterRows.SealNote(s, letter, i => CharterRules.Labels[i]));
        Assert.Equal("Your first job for the guild of Stack: it pays half again.", CharterRows.SealNote(s, letter, i => CharterRules.Labels[i], trials: false));
        var both = new GuildState();
        Assert.Equal("Your first job for the guild of Drifter's Last and the guild of Stack: it opens the trial floor at each, and pays half again.",
            CharterRows.SealNote(both, letter, i => CharterRules.Labels[i]));
        var row = BoardRows.Offer(letter, 0, 0, T, false, CharterRows.SealNote(s, letter, i => CharterRules.Labels[i]));
        Assert.True(row.FirstJob);
        Assert.StartsWith("to Stack, ", row.Where);
        Assert.Equal("new  |  here  |  400 cats, 16 rep", row.Info);         // the title names the guild: the short line keeps only the way
    }

    [Fact]
    public void Quest_directions_start_from_the_board_you_stand_at_and_a_letter_is_delivered_at_its_guild()
    {
        var letter = new Quest { Offer = new Offer("1.2.0.1", 2, QuestKind.Courier, "letter.5", "Stack", 1, 10000, 0, 400, 16, Rank.F, "", 5), Days = 5 };
        var away = BoardRows.Quest(letter, 0, 0, T, 0, 0, "Drifter's Last");
        Assert.Equal(0, away.CanDeliver);
        Assert.Contains("1.0 km east", away.Tooltip);
        Assert.Contains("Posted by the guild of Drifter's Last.", away.Tooltip);
        var there = BoardRows.Quest(letter, 0, 0, T, 10000, 0, "Drifter's Last", deliverHere: true);
        Assert.Equal(1, there.CanDeliver);
        letter.Progress = 1;
        Assert.Contains("done: hand it in", BoardRows.Quest(letter, 0, 0, T, 10000, 0, deliverHere: true).Tooltip);
    }

    static BoardSnapshot Snap(CharterView c) => new(6, "The Hub", new Standing(1000, Rank.C), 1000, "B", true, 1000, 150, "New quests in 7 h",
        [new OfferRow("3.6.0.0", "Kill 4 Dust Bandits", "1.2 km north-east", "400 cats, 16 reputation", "5 days", "tip", false) { FirstJob = true }], [], 1200, c);

    static UiBindings Bind(BoardSnapshot s, IReadOnlySet<string>? pending = null)
    {
        var b = new UiBindings();
        foreach (var n in new[] { "GqAccept0", "GqReroll" }) b.Disabled.Add(n);
        BoardBinder.Fill(b, s, pending ?? new HashSet<string>(), "");
        return b;
    }

    [Fact]
    public void With_trials_on_the_board_climbs_toward_the_next_fights_bar()
    {
        var s = new GuildState { Standing = new Standing(812, Rank.C), Credited = 4 };
        s.Award([3, 9], 1);                                                  // 6 wins: fight 7 needs 1,000, fight 6 needed 870
        s.QuestDone[3] = 1; s.QuestDone[9] = 1; s.QuestDone[6] = 2;
        BoardSnapshot Board(double hour, Tuning t, bool hasFloor = true, int runningSite = -1) =>
            FloorRows.WithFloors(Snap(CharterRows.Build(s, Guilds(), 6, t, hour)) with { Standing = s.Standing }, s, Guilds(), 6, hour, t, hasFloor, runningSite);
        var board = Board(10, T);
        Assert.Null(board.Cap);
        Assert.Equal("Rank C - 812 reputation", board.RankLine);
        Assert.Equal("812 / 1,000", board.RepText);
        Assert.Equal(870, board.FromBar);
        Assert.Equal(0, board.Progress);                                     // under the fight before's bar: an empty bar, never negative
        Assert.Equal("Next: fight 7", board.NextLine);
        Assert.Equal("Trial floor: fight 7 needs 1,000 rep", board.FloorHere);
        Assert.Equal("Wins 6 of 20  -  next fight needs 1,000 reputation (you have 812)", board.FloorStatus);
        var b = Bind(board);
        Assert.Equal("Trial floor: fight 7 needs 1,000 rep", b.Text["GqFloor"]);
        Assert.Equal(board.FloorStatus, b.Text["GqStatus"]);
        s.Standing = new Standing(935, Rank.C);
        var open = Board(10, T);
        Assert.Equal(0.5, open.Progress, 3);                                 // 935: halfway from 870 to 1,000
        s.Standing = new Standing(1000, Rank.C);
        open = Board(10, T);
        Assert.Equal("Trial floor: open (fight 7)", open.FloorHere);
        Assert.Equal("Wins 6 of 20  -  next fight needs 1,000 reputation (you have 1,000)  -  open now: The Hub", open.FloorStatus);
        FloorRules.Clear(s, 6, 10);
        Assert.Equal("Trial floor: cleared, speak to the officiant", Board(11, T).FloorHere);
        Assert.Equal("Trial floor: fight 7 under way", Board(11, T, runningSite: 6).FloorHere);
        Assert.Equal("Trial floor: closed here", Board(11, T, hasFloor: false).FloorHere);
        Assert.Equal("Trial floor: open (fight 7)", Board(14, T).FloorHere);           // the clearance ran out (3 h)
        var off = Board(11, T with { Trials = false });
        Assert.Equal(1000, off.Cap);
        Assert.Equal("", off.FloorHere);
        Assert.Equal("", off.FloorStatus);
    }

    [Fact]
    public void The_charter_strip_offer_mark_bank_and_perk_prices_are_bound()
    {
        var c = CharterView.None with { Count = 5, Title = "Wayfarer", Names = "#8A5A00Squin", Tip = "the charter", Bank = 120, Next = "Next job: Stack, 1.2 km north",
            Trials = false };
        var s = Snap(c);
        var b = Bind(s);
        Assert.Equal("GUILD CHARTER  5 / 20 guilds served  -  Wayfarer", b.Text["GqCharterHead"]);
        Assert.Equal("Next job: Stack, 1.2 km north", b.Text["GqCharterNext"]);
        Assert.Equal("#8A5A00Squin", b.Text["GqCharterNames"]);
        Assert.Contains("the charter", b.Properties["GqCharterNames"].Values);
        Assert.Equal("new  |  1.2 km north-east  |  400 cats, 16 rep", b.Text["GqOffer0Info"]);
        Assert.Equal("TODAY'S QUESTS - THE FIRST PAYS HALF AGAIN", b.Text["GqOffersHead"]);
        Assert.Equal("TODAY'S QUESTS", Bind(Snap(c with { HereDone = true })).Text["GqOffersHead"]);
        Assert.Equal("TODAY'S QUESTS - THE FIRST OPENS THE TRIAL FLOOR", Bind(Snap(c with { Trials = true })).Text["GqOffersHead"]);
        Assert.Equal("RE-ROLL (150)", b.Text["GqReroll"]);
        Assert.Equal("Rank C - 1,000 / 1,000 reputation", s.RankLine);
        Assert.Equal("1,000 / 1,000 (+120 kept)", b.Text["GqRepText"]);
        Assert.Equal("RE-ROLL (FREE)", Bind(s with { RerollCost = 0 }).Text["GqReroll"]);
    }

    [Fact]
    public void Dark_panel_colours_replace_every_parchment_colour()
    {
        string names = string.Join(CharterRows.Separator, new[] { CharterRows.SealedColour, CharterRows.VisitedColour, CharterRows.UnvisitedColour, CharterRows.FallenColour }
            .Select(c => c + "Town"));
        string dark = CharterRows.OnDark(names);
        Assert.DoesNotContain(CharterRows.SealedColour, dark);
        Assert.DoesNotContain(CharterRows.VisitedColour, dark);
        Assert.DoesNotContain(CharterRows.InkColour, dark);
        Assert.Equal(4, dark.Split(CharterRows.OnDark(CharterRows.Separator)).Length);
    }

    /// <summary>
    /// The game's painter places colours by finding each WRAPPED line in the plain text; its wrap keeps one space of a run. So every line a wrap can make
    /// must be in the text as it is: no run of spaces anywhere (with three between towns the colours slid along the line in game).
    /// </summary>
    [Fact]
    public void Every_wrapped_line_of_the_strip_is_found_in_its_text()
    {
        var s = new GuildState();
        s.Award([3, 6, 12], 1);
        s.QuestDone[0] = 1;
        s.Visited.UnionWith([0, 5]);
        string names = CharterRows.Build(s, Guilds(), 5, T, hour: 1).Names;
        string plain = System.Text.RegularExpressions.Regex.Replace(names, "#[0-9A-Fa-f]{6}", "");
        Assert.DoesNotContain("  ", plain);
        var words = plain.Split(' ');
        for (int from = 0; from < words.Length; from++)
            for (int to = from + 1; to <= words.Length; to++)
                Assert.Contains(string.Join(' ', words[from..to]), plain);
        Assert.StartsWith(CharterRows.VisitedColour + "Admag" + CharterRows.Separator + CharterRows.UnvisitedColour + "Mongrel", names);
    }
}

public class CharterWordsTests
{
    [Fact]
    public void Charter_messages_read_plainly_and_are_ascii()
    {
        var texts = new[]
        {
            Words.Milestone(CharterRules.Milestones[0]), Words.Milestone(CharterRules.Milestones[0], trials: false), Words.GrandCharter(143.4, 57, true),
            Words.GrandCharter(0.2, 1, false), Words.Arrived("Stack", false, false, 6, true), Words.Arrived("Squin", true, true, 6, true),
            Words.Arrived("Heng", false, true, 6, true), Words.Arrived("Bark", false, false, 0, false), Words.Fallen("Mongrel", 8, true),
            Words.LetterDelivered("Stack"), Words.LetterNotHere("Stack"), Words.RankHeld(Rank.C, Rank.B, 7, 5), Words.Refusal(BoardRefusal.NoLicence, 800),
        };
        foreach (var text in texts) Assert.All(text, ch => Assert.InRange(ch, ' ', '~'));
        Assert.Equal("Charter milestone, 5 trial fights won: the guild names you Wayfarer. From now on re-rolls cost half.", texts[0]);
        Assert.StartsWith("Charter milestone, 5 guilds served:", texts[1]);
        Assert.Contains("all 20 trial fights won, in 143 days and 57 quests", texts[2]);
        Assert.Contains("in 1 day and 1 quest.", texts[3]);
        Assert.Contains("stair warden will let you up", texts[4]);
        Assert.Contains("won its trial fight (6 of 20)", texts[5]);
        Assert.Contains("ask about the trial floor", texts[6]);
        Assert.Contains("done a job for 7 guilds (you have 5) for rank B", texts[11]);
    }
}

public class FloorRowsTests
{
    [Fact]
    public void The_status_line_names_wins_the_next_bar_and_open_guilds()
    {
        var line = FloorRows.Status(wins: 6, rep: 812, bar: 870, open: ["Heng", "Stoat"]);
        Assert.Equal("Wins 6 of 20  -  next fight needs 870 reputation (you have 812)  -  open now: Heng, Stoat", line);
        Assert.Equal("Wins 20 of 20  -  rank S", FloorRows.Status(20, 3000, 2500, []));
        Assert.EndsWith("open now: Heng, Stoat, Bark and 2 more", FloorRows.Status(6, 900, 870, ["Heng", "Stoat", "Bark", "Squin", "Stack"]));
    }

    [Fact]
    public void Each_guild_has_one_state()
    {
        var s = new GuildState { Standing = new Standing(900, Rank.C) };
        s.Seals[1] = 1; s.QuestDone[1] = 1; s.QuestDone[2] = 1; s.QuestDone[3] = 1; s.LastLoss[3] = 10;
        var t = new Tuning();
        Assert.Equal(FloorState.Won, FloorRows.StateOf(s, 1, 12, t));
        Assert.Equal(FloorState.Open, FloorRows.StateOf(s, 2, 12, t));
        Assert.Equal(FloorState.Waiting, FloorRows.StateOf(s, 3, 12, t));
        Assert.Equal(FloorState.NeedsQuest, FloorRows.StateOf(s, 4, 12, t));
        Assert.Equal(FloorState.Open, FloorRows.StateOf(s, 3, 34, t));               // the 24 h wait is over
        s.Standing = new Standing(250, Rank.E);
        Assert.Equal(FloorState.NeedsReputation, FloorRows.StateOf(s, 2, 12, t));    // fight 2 needs 300
        Assert.Equal(FloorState.NeedsQuest, FloorRows.StateOf(s, 2, 12, t with { Trials = false }));
    }

    [Fact]
    public void Open_guilds_are_named_this_one_first_then_the_nearest()
    {
        var states = Enumerable.Repeat(FloorState.NeedsQuest, CharterRules.Guilds).ToArray();
        foreach (int i in new[] { 2, 7, 9, 15 }) states[i] = FloorState.Open;
        var guilds = Enumerable.Range(0, CharterRules.Guilds).Select(i => new CharterGuild(i, CharterRules.Labels[i], i * 1000f, 0)).ToList();
        guilds[15] = guilds[15] with { X = float.NaN, Z = float.NaN };
        Assert.Equal(["Drifter's Last", "Shark", "Bad Teeth", "Heng"], FloorRows.OpenNear(states, guilds, 2, new HashSet<int>()));   // not in the world: last
        Assert.Equal(["Shark", "Bad Teeth", "Drifter's Last", "Heng"], FloorRows.OpenNear(states, guilds, 7, new HashSet<int>()));
        Assert.Equal(["Shark", "Drifter's Last", "Heng"], FloorRows.OpenNear(states, guilds, 7, new HashSet<int> { 9 }));
        Assert.Equal("Trial floor: wait 1 day 2 h", FloorRows.Here(FloorState.Waiting, 3, 450, 26.5));
    }
}
