using GuildQuests;
using GuildQuests.Core;

namespace GuildQuests.Tests;

/// <summary>Version 0.6 (2026-11-10): the rule parts of the 20 fixes and improvements that run without the game.</summary>
public class StairExcuseTests
{
    [Fact]
    public void The_fighters_up_when_the_clearance_ends_are_left_alone_until_they_come_down()
    {
        var x = new StairExcuses();
        x.Step(-1, []);                                  // first look: nobody up
        x.Step(2, [(10, 2), (11, 2), (12, 2)]);           // cleared at site 2: the three go up (they are fighters, not excused)
        Assert.False(x.Excused(10));
        x.Step(-1, [(10, 2), (11, 2), (12, 2)]);          // the fight ended (won, lost or called off): the clearance is gone
        Assert.True(x.Excused(10) && x.Excused(11) && x.Excused(12));
        x.Step(-1, [(11, 2), (12, 2)]);                   // 10 came down
        Assert.False(x.Excused(10));
        x.Step(-1, [(10, 2), (11, 2), (12, 2)]);          // 10 goes up again without leave: no longer excused
        Assert.False(x.Excused(10));
        Assert.True(x.Excused(11));
    }

    [Fact]
    public void Everyone_up_at_the_first_look_is_excused_a_loaded_game()
    {
        var x = new StairExcuses();
        x.Step(-1, [(5, 7), (6, 3)]);
        Assert.True(x.Excused(5) && x.Excused(6));
        Assert.Equal(2, x.Count);
    }

    [Fact]
    public void A_new_clearance_at_their_guild_ends_the_excuse_and_one_elsewhere_does_not()
    {
        var x = new StairExcuses();
        x.Step(-1, [(1, 4), (2, 9)]);                     // both excused (loaded up there)
        x.Step(4, [(1, 4), (2, 9)]);                      // the warden of site 4 lets you up again
        Assert.False(x.Excused(1));                       // now a fighter (or the fourth, turned back as before)
        Assert.True(x.Excused(2));                        // another guild's floor: untouched
    }

    [Fact]
    public void Only_the_guild_whose_clearance_ended_excuses_its_people()
    {
        var x = new StairExcuses();
        x.Step(-1, []);
        x.Step(3, [(1, 3), (2, 8)]);
        x.Step(-1, [(1, 3), (2, 8)]);
        Assert.True(x.Excused(1));
        Assert.False(x.Excused(2));                       // up at another guild with no leave: the warden there still turns them back
    }
}

public class OfferIdTests
{
    static readonly Tuning T = new();
    static Func<int, ulong> Roll(ulong seed) => n => seed * 0x9E3779B97F4A7C15UL ^ (ulong)n * 0xBF58476D1CE4E5B9UL;

    static List<Candidate> World() =>
    [
        new(QuestKind.KillFaction, "200-gamedata.base", "Dust Bandits", 100, 100, Danger: 1),
        new(QuestKind.KillFaction, "1305-gamedata.base", "Starving Bandits", 200, 100),
        new(QuestKind.HuntAnimal, "3992-gamedata.base", "Goat", 300, 0),
        new(QuestKind.BringItems, "1965-gamedata.base", "Hemp", 0, 0, Value: 25),
        new(QuestKind.Boss, "51333-rebirth.mod", "Bugmaster", 500, 500),
        new(QuestKind.BringItems, "209-gamedata.base", "Fabric", 0, 0, MinRank: Rank.E, Anywhere: true),
    ];

    [Fact]
    public void An_id_carries_the_board_roll_and_a_tag_of_what_it_asks()
    {
        var o = OfferBuilder.Build(new BoardRequest(2, 0, 0, 3, 1, Rank.F, World()), T, Roll(4))[0];
        Assert.Matches(@"^3\.2\.1\.0\.[0-9a-f]{6}$", o.Id);
        Assert.Equal(3, Offer.DayOf(o.Id));
        Assert.Equal("3.2.1", Offer.RollOf(o.Id));
        Assert.Equal("3.2.1", Offer.RollOf("3.2.1.4"));      // a pre-0.6 id
        Assert.Equal("3.2.1.0", Offer.LegacyIdOf(o.Id));
        Assert.Equal("3.2.1.4", Offer.LegacyIdOf("3.2.1.4"));
        Assert.Equal(Offer.TagOf(o.Kind, o.Target, o.Contract), o.Id[^6..]);
    }

    [Fact]
    public void A_board_rolled_again_after_a_promotion_never_reuses_a_taken_id_for_another_quest()
    {
        // Rank F and rank C boards of the same day differ (the boss and the rank E goods join at C): before 0.6 their n-th offers shared an id.
        var f = OfferBuilder.Build(new BoardRequest(2, 0, 0, 3, 0, Rank.F, World()), T, Roll(9));
        var c = OfferBuilder.Build(new BoardRequest(2, 0, 0, 3, 0, Rank.C, World()), T, Roll(9));
        var byId = f.ToDictionary(o => o.Id);
        foreach (var o in c)
            if (byId.TryGetValue(o.Id, out var same)) Assert.Equal((same.Kind, same.Target), (o.Kind, o.Target));
        Assert.Contains(c, o => !byId.ContainsKey(o.Id));
    }

    [Fact]
    public void A_quest_taken_under_its_old_id_shows_taken_under_the_new_one()
    {
        var s = new GuildState();
        var old = new Offer("3.2.0.1", 2, QuestKind.HuntAnimal, "goat", "Goat", 3, 0, 0, 260, 12, Rank.F);
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, old, 0, true, T));
        var now = old with { Id = "3.2.0.1." + Offer.TagOf(old.Kind, old.Target, old.Contract) };
        Assert.True(QuestBook.Taken(s, now));
        Assert.Equal(BoardRefusal.Taken, QuestBook.Accept(s, now, 0, true, T));
        Assert.False(QuestBook.Taken(s, now with { Id = "3.2.1.1." + Offer.TagOf(old.Kind, old.Target, old.Contract) }));   // after a re-roll: a new job
    }
}

public class HeldElsewhereTests
{
    static readonly Tuning T = new();

    [Fact]
    public void A_boss_held_from_one_board_is_not_taken_again_at_another()
    {
        var s = new GuildState { Standing = new Standing(700, Rank.C) };
        var atSquin = new Offer("4.3.0.2.aaaaaa", 3, QuestKind.Boss, "51333-rebirth.mod", "Bugmaster", 1, 0, 0, 5000, 80, Rank.C);
        var atStack = atSquin with { Id = "4.5.0.0.aaaaaa", Site = 5 };
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, atSquin, 0, true, T));
        Assert.Same(s.Quests[0], QuestBook.HeldElsewhere(s, atStack));
        Assert.Equal(BoardRefusal.AlreadyHeld, QuestBook.Accept(s, atStack, 0, true, T));
        Assert.Single(s.Quests);
        Assert.Null(QuestBook.HeldElsewhere(s, atSquin));                       // its own offer is simply taken
    }

    [Fact]
    public void A_contract_held_is_not_taken_twice_and_other_kills_stay_free()
    {
        var s = new GuildState();
        var leviathan = new Offer("4.3.0.0.bbbbbb", 3, QuestKind.HuntAnimal, "leviathan", "Leviathan", 5, 0, 0, 9000, 90, Rank.F, "leviathan-hunt");
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, leviathan, 0, true, T));
        Assert.Equal(BoardRefusal.AlreadyHeld, QuestBook.Accept(s, leviathan with { Id = "4.9.0.3.bbbbbb", Site = 9 }, 0, true, T));
        // Two boards' bandit jobs stay two jobs (kill quests from several guilds were always allowed).
        var bandits = new Offer("4.3.0.1.cccccc", 3, QuestKind.KillFaction, "dust", "Dust Bandits", 5, 0, 0, 400, 16, Rank.F);
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, bandits, 0, true, T));
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, bandits with { Id = "4.9.0.1.cccccc", Site = 9 }, 0, true, T));
        Assert.Contains("another guild", Words.Refusal(BoardRefusal.AlreadyHeld, 0));
    }
}

public class VoidAndDeadlineTests
{
    static readonly Tuning T = new();
    static Quest Q(string id, QuestKind kind, int progress = 0, int count = 1, int dest = -1) =>
        new() { Offer = new Offer(id, 1, kind, "t" + id, "Target " + id, count, 0, 0, 100, 10, Rank.F, "", dest), Progress = progress, Days = 5 };

    [Fact]
    public void Quests_that_can_no_longer_be_done_go_with_no_reputation_lost()
    {
        var s = new GuildState { Standing = new Standing(250, Rank.E) };
        var boss = Q("a", QuestKind.Boss);
        var done = Q("b", QuestKind.Boss, progress: 1);
        var letter = Q("c", QuestKind.Courier, dest: 9);
        s.Quests.AddRange([boss, done, letter]);
        var gone = QuestBook.Void(s, q => q.Offer.Kind == QuestKind.Boss ? "dead" : q.Offer.Destination == 9 ? "gone" : null);
        Assert.Equal([("a", "dead"), ("c", "gone")], gone.Select(g => (g.Quest.Offer.Id, g.Why)));
        Assert.Equal([done], s.Quests);                                          // a done quest is never voided: hand it in
        Assert.Equal(250, s.Standing.Reputation);
        Assert.Equal("Quest called off: Defeat Target a (dead). No reputation lost.", Words.Voided(boss.Offer, "dead"));
    }

    [Fact]
    public void A_done_quest_not_handed_in_is_warned_about_too()
    {
        var s = new GuildState();
        var done = new Quest { Offer = new Offer("x", 1, QuestKind.KillFaction, "f", "Dust Bandits", 3, 0, 0, 100, 10, Rank.F), Progress = 3, Days = 1 };
        s.Quests.Add(done);
        Assert.Equal([done], QuestBook.DueSoon(s, 20, T).ToList());             // 4 h left
        Assert.Equal("Hand it in within 4 h: Kill 3 Dust Bandits is done. Any guild board takes it.", Words.DueSoon(done, 4));
        var row = BoardRows.Quest(done, 20, 0, T, 0, 0);
        Assert.Equal("3/3  |  hand in within 4 h", row.Info);
        var open = new Quest { Offer = done.Offer with { Id = "y" }, Progress = 1, Days = 1 };
        Assert.Equal("1/3  |  4 h left", BoardRows.Quest(open, 20, 0, T, 0, 0).Info);
        Assert.Equal("Quest failed: Kill 3 Dust Bandits was done but not handed in in time (-10 reputation).", Words.Expired(done, 10));
        Assert.Equal("Quest failed: Kill 3 Dust Bandits ran out of time (-10 reputation).", Words.Expired(open, 10));
    }
}

public class EscortChoiceTests
{
    [Fact]
    public void A_caravan_goes_first_where_you_have_done_no_job_then_where_no_fight_is_won()
    {
        (int, int, bool, bool)[] far = [(4, 3, true, true), (6, 4, true, false), (9, 5, false, false)];
        for (int day = 0; day < 6; day++) Assert.Equal(9, EscortRules.PickPreferred(far, day, 1));
        (int, int, bool, bool)[] served = [(4, 3, true, true), (6, 4, true, false)];
        for (int day = 0; day < 6; day++) Assert.Equal(6, EscortRules.PickPreferred(served, day, 1));
        (int, int, bool, bool)[] won = [(4, 3, true, true)];
        Assert.Equal(4, EscortRules.PickPreferred(won, 0, 1));
        Assert.Equal(-1, EscortRules.PickPreferred([], 0, 1));
    }
}

public class BoardWordsTests
{
    static readonly Tuning T = new();

    [Fact]
    public void One_day_is_one_day()
    {
        Assert.Equal("1 day", Words.Days(1));
        Assert.Equal("5 days", Words.Days(5));
        var o = new Offer("1.0.0.0.abcdef", 0, QuestKind.HuntAnimal, "goat", "Goat", 3, 0, 0, 260, 12, Rank.F);
        var row = BoardRows.Offer(o, 0, 0, T with { DaysPerQuest = 1 }, false);
        Assert.Equal("1 day", row.Limit);
        Assert.Contains("Time:\t1 day once accepted", row.Tooltip);
    }

    [Fact]
    public void A_letter_at_its_own_guild_can_be_handed_in_with_one_click()
    {
        var letter = new Quest { Offer = new Offer("1.2.0.1.abcdef", 2, QuestKind.Courier, "letter.5", "Stack", 1, 0, 0, 400, 16, Rank.F, "", 5), Days = 5 };
        var here = BoardRows.Quest(letter, 0, 0, T, 0, 0, deliverHere: true);
        Assert.True(here.Done);                                  // COMPLETE is offered (it delivers first)
        Assert.Equal(1, here.CanDeliver);
        Assert.Contains("COMPLETE delivers", here.Tooltip);
        Assert.Equal("deliver here  |  hand in within 5 days", here.Info);
        Assert.False(BoardRows.Quest(letter, 0, 0, T, 0, 0, deliverHere: false).Done);
    }

    [Fact]
    public void The_accepted_message_says_where_and_how_long()
    {
        var o = new Offer("1.0.0.0.abcdef", 0, QuestKind.KillFaction, "dust", "Dust Bandits", 5, 5000, 0, 400, 16, Rank.F);
        Assert.Equal("500 m east", BoardRows.WhereOf(o, 0, 0));                 // the next zone east
        Assert.Equal("Quest accepted: Kill 5 Dust Bandits (500 m east, 5 days to finish).", Words.Accepted(o, BoardRows.WhereOf(o, 0, 0), 5));
        Assert.Equal("around this town", BoardRows.WhereOf(o with { X = 100 }, 0, 0));
    }

    [Fact]
    public void Every_new_message_is_plain_ascii()
    {
        var q = new Quest { Offer = new Offer("x", 1, QuestKind.Boss, "b", "Bugmaster", 1, 0, 0, 100, 10, Rank.C), Days = 5, Progress = 1 };
        string[] all =
        [
            Words.Days(1), Words.DueSoon(q, 3), Words.Voided(q.Offer, "someone else"), Words.Accepted(q.Offer, "here", 1),
            Words.FightOpen(2, 300, "", ""), Words.FightOpen(2, 300, "Heng", "here"), Words.FightOpen(2, 300, "Heng", "1.2 km north"),
            Words.OpenElsewhere("Heng", "1.2 km north"), Words.Refusal(BoardRefusal.AlreadyHeld, 0),
            Words.Floor(FloorRefusal.FightRunning, 0, 0, 0, "Squin", "Heng"), Words.Floor(FloorRefusal.FightRunning, 0, 0, 0, "Squin"),
        ];
        Assert.All(all, s => Assert.True(s.All(ch => ch < 128) && s.Length > 0, s));
        Assert.Equal("There's a trial fight going on already, at the guild of Heng.", all[9]);
        Assert.Equal("There's a trial fight going on already.", all[10]);
    }
}

public class NearestOpenTests
{
    static readonly Tuning T = new();
    static List<CharterGuild> Guilds() => [.. Enumerable.Range(0, CharterRules.Guilds).Select(i => new CharterGuild(i, CharterRules.Labels[i], i * 4608f, 0))];

    static GuildState Ready(params int[] jobs)
    {
        var s = new GuildState { Standing = new Standing(500, Rank.E) };
        s.Seals[0] = 1;                                           // one win: fight 2 needs 300
        foreach (int j in jobs) s.QuestDone[j] = 2;
        return s;
    }

    [Fact]
    public void The_nearest_open_floor_is_named_and_a_fallen_or_far_one_after_it()
    {
        var s = Ready(3, 8, 12);
        Assert.Equal(3, FloorRows.NearestOpen(s, Guilds(), 5, 10, T)?.Site);      // 3 is two zones from 5, 8 three
        s.Fallen.Add(3);
        Assert.Equal(8, FloorRows.NearestOpen(s, Guilds(), 5, 10, T)?.Site);
        Assert.Null(FloorRows.NearestOpen(s, Guilds(), 5, 10, T with { Trials = false }));
    }

    [Fact]
    public void Here_counts_only_when_asked_and_a_wait_or_a_win_is_not_open()
    {
        var s = Ready(5, 7);
        Assert.Equal(7, FloorRows.NearestOpen(s, Guilds(), 5, 10, T)?.Site);
        Assert.Equal(5, FloorRows.NearestOpen(s, Guilds(), 5, 10, T, includeHere: true)?.Site);
        s.LastLoss[7] = 9;                                        // lost at 7 an hour ago: waiting
        Assert.Null(FloorRows.NearestOpen(s, Guilds(), 5, 10, T));
        s.QuestDone[0] = 1;                                       // won already: not open
        Assert.Null(FloorRows.NearestOpen(s, Guilds(), 5, 10, T));
    }

    [Fact]
    public void The_charter_says_when_every_floor_left_waits_after_a_loss()
    {
        var s = new GuildState { Standing = new Standing(2500, Rank.A) };
        for (int i = 0; i < 18; i++) s.Seals[i] = 1;              // 18 wins: fight 19 needs 2,390, the reputation is there
        s.QuestDone[18] = 2; s.QuestDone[19] = 2;
        s.LastLoss[18] = 100; s.LastLoss[19] = 105;                 // both lost: waits of 24 h
        var view = CharterRows.Build(s, Guilds(), 18, T, 110);
        Assert.Equal("Trial floor here again in 14 h", view.Next);
        Assert.Equal("Next fight: Black Scratch in 14 h", CharterRows.Build(s, Guilds(), 0, T, 110).Next);
        s.Standing = new Standing(2000, Rank.A);                  // short of the bar: the reputation is what is missing
        Assert.Equal("Next fight needs 2,390 reputation", CharterRows.Build(s, Guilds(), 0, T, 110).Next);
    }
}

public class TimeLeftTests
{
    [Theory]
    [InlineData(119.9, "5 days")]      // a 5-day quest just taken (it read "4 days")
    [InlineData(100, "4 days")]
    [InlineData(84, "4 days")]         // 3.5 days: the nearest whole day
    [InlineData(72, "3 days")]
    [InlineData(71.5, "2 days 23 h")]  // under 3 days: days and hours, as before
    [InlineData(48, "2 days")]
    [InlineData(30, "1 day 6 h")]
    [InlineData(5.5, "5 h")]
    [InlineData(0.5, "under an hour")]
    public void Days_round_to_the_nearest_from_three_on(double hours, string text) => Assert.Equal(text, Words.TimeLeft(hours));
}
