using GuildQuests;
using GuildQuests.Core;

namespace GuildQuests.Tests;

public class RankTests
{
    [Fact]
    public void EveryGuildHasItsOwnUniformFactionAndStaffTemplate()
    {
        Assert.Equal(20, Ids.GuildFactions.Length);
        Assert.Equal(20, Ids.GuildStaff.Length);
        Assert.Equal(20, Ids.GuildFactions.Distinct().Count());
        Assert.Equal(20, Ids.GuildStaff.Distinct().Count());
        Assert.All(Ids.GuildStaff, id => Assert.True(Ids.IsStaffSquad(id)));
    }

    [Fact]
    public void Ladder_matches_the_design()
    {
        Assert.Equal([0, 100, 300, 600, 1000, 1600, 2500], Enum.GetValues<Rank>().Select(Ranks.StartOf));
        Assert.Equal(100, Ranks.CapOf(Rank.F));
        Assert.Null(Ranks.CapOf(Rank.S));
        Assert.True(Ranks.TryParse("c", out var c) && c == Rank.C);
        Assert.False(Ranks.TryParse("X", out _));
    }

    [Fact]
    public void Without_trials_the_rank_goes_up_at_each_threshold()
    {
        Assert.Equal(new Standing(650, Rank.C), Standing.Start.Gain(650, trials: false));
    }

    [Fact]
    public void A_loss_never_takes_a_rank_away()
    {
        Assert.Equal(new Standing(300, Rank.D), new Standing(305, Rank.D).Gain(-10, true));
        Assert.Equal(new Standing(0, Rank.F), Standing.Start.Gain(-10, true));
    }
}

public class SettingsTests
{
    [Fact]
    public void Rank_trials_are_enabled_by_default_and_can_be_disabled()
    {
        Assert.True(new SettingsPage().ToTuning().Trials);
        Assert.False(new SettingsPage { Trials = false }.ToTuning().Trials);
    }
}

public class RewardTests
{
    static readonly Tuning T = new();

    [Theory]
    [InlineData(5, 0.75)]
    [InlineData(20, 1.0)]
    [InlineData(65, 1.75)]
    [InlineData(99, 2.0)]
    public void Danger_bands(double level, double factor) => Assert.Equal(factor, Rewards.DangerOf(level));

    [Fact]
    public void Rewards_sit_on_the_design_anchors()
    {
        var f = Rewards.For(QuestKind.KillFaction, Rank.F, 1, 0, T);
        Assert.InRange(f.Cats, 300, 600); Assert.InRange(f.Rep, 15, 20);
        var a = Rewards.For(QuestKind.KillFaction, Rank.A, 1, 0, T);
        Assert.InRange(a.Cats, 9000, 11000); Assert.InRange(a.Rep, 180, 200);
        var s = Rewards.For(QuestKind.Boss, Rank.S, 1, 0, T);
        Assert.InRange(s.Cats, 20000, 50000); Assert.InRange(s.Rep, 300, 500);
    }

    [Fact]
    public void Edge_of_reach_pays_half_again_and_settings_multiply()
    {
        var near = Rewards.For(QuestKind.HuntAnimal, Rank.D, 1, 0, T);
        var far = Rewards.For(QuestKind.HuntAnimal, Rank.D, 1, 1, T);
        Assert.Equal(near.Cats * 1.5, far.Cats, 10);
        var doubled = Rewards.For(QuestKind.HuntAnimal, Rank.D, 1, 0, T with { CatsMultiplier = 2 });
        Assert.Equal(near.Cats * 2, doubled.Cats);
    }
}

public class OfferBuilderTests
{
    static readonly Tuning T = new();
    /// <summary>A fixed stand-in for Rng.Hash (splitmix64): the same numbers in every run (HashCode.Combine is seeded per process).</summary>
    static Func<int, ulong> Roll(ulong seed) => n =>
    {
        ulong z = seed * 0x9E3779B97F4A7C15UL + (ulong)n * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    };

    static List<Candidate> World() =>
    [
        new(QuestKind.KillFaction, "200-gamedata.base", "Dust Bandits", 100, 100, Danger: 1),
        new(QuestKind.KillFaction, "1305-gamedata.base", "Starving Bandits", 200, 100),
        new(QuestKind.HuntAnimal, "3992-gamedata.base", "Goat", 300, 0),
        new(QuestKind.BringItems, "1965-gamedata.base", "Hemp", 0, 0, Value: 25),
        new(QuestKind.Boss, "51333-rebirth.mod", "Bugmaster", 500, 500),
        new(QuestKind.KillFaction, "far", "Far Away Bandits", 60000, 60000),
    ];

    static BoardRequest Request(Rank rank = Rank.F, int day = 3, int rerolls = 0) => new(2, 0, 0, day, rerolls, rank, World());

    [Fact]
    public void Same_day_same_board()
    {
        var a = OfferBuilder.Build(Request(), T, Roll(7));
        var b = OfferBuilder.Build(Request(), T, Roll(7));
        Assert.Equal(a, b);
        Assert.All(a, o => Assert.StartsWith("3.2.0.", o.Id));
    }

    [Fact]
    public void Out_of_reach_and_rank_locked_targets_are_left_out()
    {
        var offers = OfferBuilder.Build(Request(Rank.F), T, Roll(1));
        Assert.DoesNotContain(offers, o => o.Target == "far");
        Assert.DoesNotContain(offers, o => o.Kind == QuestKind.Boss);           // bosses from rank C
        Assert.Equal(4, offers.Count);                                          // fewer candidates than 5: shows what it has
        Assert.Contains(OfferBuilder.Build(Request(Rank.C), T, Roll(1)), o => o.Kind == QuestKind.Boss);
        Assert.Contains(OfferBuilder.Build(Request(Rank.S), T with { OffersPerDay = 6 }, Roll(1)), o => o.Target == "far");   // the whole map at S
    }

    [Fact]
    public void Every_target_once_and_kinds_mixed()
    {
        var offers = OfferBuilder.Build(Request(Rank.C), T, Roll(9));
        Assert.Equal(offers.Count, offers.Select(o => o.Target).Distinct().Count());
        Assert.True(offers.Select(o => o.Kind).Distinct().Count() >= 3);
    }

    [Fact]
    public void An_item_quest_is_worth_more_than_its_goods()
    {
        var hemp = OfferBuilder.Build(Request(), T, Roll(2)).Single(o => o.Kind == QuestKind.BringItems);
        Assert.True(hemp.Count * 25 < hemp.Cats, $"{hemp.Count} hemp for {hemp.Cats}");
    }

    [Fact]
    public void An_item_quest_is_a_batch_that_pays_more_than_buying_it()
    {
        var fabrics = new Candidate(QuestKind.BringItems, "584-gamedata.base", "Fabrics", 0, 0, Anywhere: true, Value: 300);
        foreach (ulong seed in new ulong[] { 1, 2, 3, 4, 5 })
        {
            var o = Assert.Single(OfferBuilder.Build(new BoardRequest(0, 0, 0, 1, 0, Rank.F, [fabrics]), T, Roll(seed)));
            Assert.InRange(o.Count, 3, 6);
            Assert.True(o.Cats >= o.Count * 300 * OfferBuilder.GoodsMarkup - 5, $"{o.Count} fabrics for {o.Cats}");
        }
    }

    [Fact]
    public void A_target_in_the_guilds_own_area_is_around_this_town()
    {
        var here = new Offer("1.0.0.0", 0, QuestKind.HuntAnimal, "goat", "Goat", 3, 2000, 100, 260, 12, Rank.F, "", -1);
        var there = here with { X = 9000, Z = 100 };
        Assert.Equal("around this town", BoardRows.Offer(here, 100, 100, T, false).Where);
        Assert.Equal("900 m east", BoardRows.Offer(there, 100, 100, T, false).Where);
    }

    [Fact]
    public void Contracts_keep_their_count_and_reward_anywhere()
    {
        var c = new Contract("crab-queen", QuestKind.Boss, "62827-rebirth.mod", "Crab Queen", 1, Rank.F, 5000, 60).ToCandidate(0, 0) with { X = 90000 };
        var offers = OfferBuilder.Build(new BoardRequest(0, 0, 0, 1, 0, Rank.F, [c]), T, Roll(3));
        var o = Assert.Single(offers);
        Assert.Equal((1, 5000, 60, "crab-queen"), (o.Count, o.Cats, o.Rep, o.Contract));
    }

    [Fact]
    public void Low_ranks_get_only_targets_their_danger_allows()
    {
        var pool = new List<Candidate>
        {
            new(QuestKind.HuntAnimal, "leviathan", "Leviathan", 100, 0, Danger: 2.0),
            new(QuestKind.KillFaction, "legion", "Skeleton Legion", 200, 0, Danger: 1.5),
            new(QuestKind.HuntAnimal, "goat", "Goat", 300, 0, Danger: 0.75),
            new Contract("leviathan-hunt", QuestKind.HuntAnimal, "leviathan", "Leviathan", 1, Rank.F, 900, 20).ToCandidate(0, 0),
        };
        var f = OfferBuilder.Build(new BoardRequest(0, 0, 0, 1, 0, Rank.F, pool), T, Roll(4));
        Assert.Equal(["Goat", "Leviathan"], f.Select(o => o.TargetName).Order().ToArray());
        Assert.Equal("leviathan-hunt", f.Single(o => o.TargetName == "Leviathan").Contract);   // only the contract, which carries its own rank
        Assert.Contains(OfferBuilder.Build(new BoardRequest(0, 0, 0, 1, 0, Rank.D, pool), T, Roll(4)), o => o.Target == "legion");
        Assert.Equal(4, OfferBuilder.Build(new BoardRequest(0, 0, 0, 1, 0, Rank.B, pool), T, Roll(4)).Count);
    }

    [Fact]
    public void A_reroll_gives_other_ids()
    {
        var a = OfferBuilder.Build(Request(rerolls: 0), T, Roll(5));
        var b = OfferBuilder.Build(Request(rerolls: 1), T, Roll(6));
        Assert.Empty(a.Select(o => o.Id).Intersect(b.Select(o => o.Id)));
    }
}

public class QuestBookTests
{
    static readonly Tuning T = new();
    static Offer Kill(string id = "1.0.0.0", int count = 2) => new(id, 0, QuestKind.KillFaction, "200-gamedata.base", "Dust Bandits", count, 0, 0, 400, 16, Rank.F);

    [Fact]
    public void Accept_needs_a_licence_and_a_free_slot_and_takes_an_offer_once()
    {
        var s = new GuildState();
        Assert.Equal(BoardRefusal.NoLicence, QuestBook.Accept(s, Kill(), 10, licence: false, T));
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, Kill(), 10, true, T));
        Assert.Equal(BoardRefusal.Taken, QuestBook.Accept(s, Kill(), 10, true, T));
        QuestBook.Accept(s, Kill("1.0.0.1"), 10, true, T);
        QuestBook.Accept(s, Kill("1.0.0.2"), 10, true, T);
        Assert.Equal(BoardRefusal.Full, QuestBook.Accept(s, Kill("1.0.0.3"), 10, true, T));
    }

    [Fact]
    public void A_victim_counts_once_even_knocked_out_then_killed()
    {
        var s = new GuildState();
        QuestBook.Accept(s, Kill(), 0, true, T);
        var v = new Victim(42, "200-gamedata.base", "race", "rec", -1);
        Assert.Single(QuestBook.Downed(s, v));
        Assert.Empty(QuestBook.Downed(s, v));
        Assert.Empty(QuestBook.Downed(s, v with { Key = 43, Faction = "other" }));
        QuestBook.Downed(s, v with { Key = 44 });
        Assert.True(s.Quests[0].Done);
        Assert.Empty(QuestBook.Downed(s, v with { Key = 45 }));          // a done quest counts no more
    }

    [Fact]
    public void Expiry_costs_reputation_drop_costs_nothing()
    {
        var s = new GuildState { Standing = new Standing(50, Rank.F) };
        QuestBook.Accept(s, Kill("1.0.0.0"), 0, true, T);
        QuestBook.Accept(s, Kill("1.0.0.1"), 100, true, T);
        Assert.NotNull(QuestBook.Drop(s, "1.0.0.1"));
        var late = QuestBook.Expire(s, 5 * 24 + 1, T);
        Assert.Single(late);
        Assert.Empty(s.Quests);
        Assert.Equal(40, s.Standing.Reputation);
    }

    [Fact]
    public void Items_hand_in_in_parts_then_complete_pays()
    {
        var s = new GuildState();
        var bring = new Offer("2.1.0.0", 1, QuestKind.BringItems, "1965-gamedata.base", "Hemp", 10, 0, 0, 350, 15, Rank.F);
        QuestBook.Accept(s, bring, 0, true, T);
        var q = s.Quests[0];
        Assert.Equal(4, QuestBook.Deliver(q, 4));
        Assert.Null(QuestBook.Complete(s, bring.Id, T));
        Assert.Equal(6, QuestBook.Deliver(q, 20));
        Assert.Equal((350, 15), QuestBook.Complete(s, bring.Id, T));
        Assert.Equal(15, s.Standing.Reputation);
    }

    [Fact]
    public void A_new_day_forgets_old_offers_and_rerolls()
    {
        var s = new GuildState();
        s.Taken.Add("4.0.0.1"); s.Taken.Add("5.0.0.1");
        s.Rerolls[0] = (4, 2); s.Rerolls[1] = (5, 1);
        s.NewDay(5);
        Assert.Equal(["5.0.0.1"], s.Taken);
        Assert.Equal(0, s.RerollsToday(0, 5));
        Assert.Equal(1, s.RerollsToday(1, 5));
    }
}

public class SaveFileTests
{
    [Fact]
    public void Everything_round_trips()
    {
        var s = new GuildState { Standing = new Standing(240, Rank.E), TrialSite = 3, TrialPreviousRelation = -7.5f };
        QuestBook.Accept(s, new Offer("7.3.1.2", 3, QuestKind.Boss, "51333-rebirth.mod", "Bugmaster", 1, 10.5f, -20, 9000, 80, Rank.E, "bm"), 160.25, true,
            new Tuning());
        s.Quests[0].Counted.Add(99); s.Quests[0].Platoon = 12;
        s.Rerolls[3] = (7, 1); s.StaffPlaced.Add("town-a");

        var m = new MemoryStream();
        SaveFile.Write(m, s);
        m.Position = 0;
        var b = SaveFile.Read(m, out var problem);

        Assert.Null(problem);
        Assert.Equal(s.Standing, b.Standing);
        var q = Assert.Single(b.Quests);
        Assert.Equal(s.Quests[0].Offer, q.Offer);
        Assert.Equal((160.25, 12), (q.AcceptedHour, q.Platoon));
        Assert.Equal([99L], q.Counted);
        Assert.Equal((7, 1), b.Rerolls[3]);
        Assert.Equal(["7.3.1.2"], b.Taken);
        Assert.Equal(["town-a"], b.StaffPlaced);
        Assert.Equal(3, b.TrialSite);
        Assert.Equal(-7.5f, b.TrialPreviousRelation);
    }

    [Fact]
    public void Unknown_sections_are_skipped_and_a_newer_file_starts_fresh()
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(1); w.Write(2);
            w.Write("from-the-future"); w.Write(3); w.Write(new byte[] { 1, 2, 3 });
            w.Write("standing"); w.Write(6); w.Write((byte)1); w.Write(150); w.Write((byte)1);
        }
        m.Position = 0;
        Assert.Equal(new Standing(150, Rank.E), SaveFile.Read(m, out _).Standing);
        var newer = new MemoryStream([9, 0, 0, 0]);
        Assert.NotNull(SaveFile.Read(newer, out var why).Standing);
        Assert.NotNull(why);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(50)]
    public void Invalid_section_lengths_start_fresh_without_throwing(int length)
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(1); w.Write(1); w.Write("standing"); w.Write(length);
            if (length > 0) w.Write((byte)1);
        }
        m.Position = 0;
        var state = SaveFile.Read(m, out var problem);

        Assert.Equal(Standing.Start, state.Standing);
        Assert.NotNull(problem);
        Assert.Contains("invalid guild save data", problem);
    }

    [Fact]
    public void Invalid_section_contents_discard_partial_state()
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(1); w.Write(2);
            w.Write("standing"); w.Write(6); w.Write((byte)1); w.Write(150); w.Write((byte)1);
            w.Write("quests"); w.Write(5); w.Write((byte)1); w.Write(int.MaxValue);
        }
        m.Position = 0;
        var state = SaveFile.Read(m, out var problem);

        Assert.Equal(Standing.Start, state.Standing);
        Assert.Empty(state.Quests);
        Assert.NotNull(problem);
    }
}

public class ContractsTests
{
    [Fact]
    public void Good_entries_load_bad_ones_are_named()
    {
        var problems = new List<string>();
        var list = Contracts.Parse("""
            { "contracts": [
              // comments allowed
              { "id": "dust", "kind": "kill", "target": "200-gamedata.base", "name": "Dust Bandits", "count": 6, "rank": "F", "cats": 900, "rep": 30 },
              { "id": "bm", "kind": "boss", "target": "51333-rebirth.mod", "name": "Bugmaster", "count": 3, "rank": "B", "cats": 12000, "rep": 120 },
              { "id": "bad", "kind": "dance", "target": "x", "name": "y" },
              { "id": "dust", "kind": "kill", "target": "x", "name": "y" },
            ] }
            """, problems);
        Assert.Equal(["dust", "bm"], list.Select(c => c.Id));
        Assert.Equal(1, list[1].Count);                    // a boss is one
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, p => p.Contains("dance"));
    }
}

public class WordsTests
{
    [Fact]
    public void Titles_directions_and_times()
    {
        Assert.Equal("Hunt 3 Goats", Words.Title(new Offer("1.0.0.0", 0, QuestKind.HuntAnimal, "g", "Goat", 3, 0, 0, 1, 1, Rank.F)));
        Assert.Equal("1.2 km north-east", Words.Direction(0, 0, 8485, -8485));
        Assert.Equal("here", Words.Direction(0, 0, 500, 0));
        Assert.Equal("1 day 6 h", Words.TimeLeft(30));
        Assert.Equal("4 days", Words.TimeLeft(100));
        Assert.Equal("under an hour", Words.TimeLeft(0.5));
    }
}

public class WeightTests
{
    [Fact]
    public void A_heavier_candidate_is_picked_more_often()
    {
        var t = new Tuning { OffersPerDay = 1 };
        var pool = new List<Candidate>
        {
            new(QuestKind.BringItems, "a", "A", 0, 0, Anywhere: true, Value: 10, Weight: 1),
            new(QuestKind.BringItems, "b", "B", 0, 0, Anywhere: true, Value: 10, Weight: 9),
        };
        int b = 0;
        for (int day = 0; day < 400; day++)
        {
            ulong seed = (ulong)day * 0x9E3779B97F4A7C15UL;
            var o = OfferBuilder.Build(new BoardRequest(0, 0, 0, day, 0, Rank.F, pool), t, n => { ulong z = seed + (ulong)n * 0xBF58476D1CE4E5B9UL; z ^= z >> 31; z *= 0x94D049BB133111EBUL; return z ^ (z >> 29); });
            if (o[0].Target == "b") b++;
        }
        Assert.InRange(b, 320, 390);       // about 90 %
    }
}
