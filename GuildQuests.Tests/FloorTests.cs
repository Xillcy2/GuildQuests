using GuildQuests.Core;

namespace GuildQuests.Tests;

public class FloorTests
{
    static readonly Tuning T = new();

    static GuildState Ready(int wins, int rep)
    {
        var s = new GuildState();
        for (int i = 0; i < wins; i++) s.Seals[19 - i] = i;              // won guilds at the far end of the list
        s.Standing = new Standing(rep, Ladder.RankFor(wins));
        s.QuestDone[0] = 1;                                               // guild 0: a quest done
        return s;
    }

    [Fact]
    public void Wins_are_won_guilds_plus_credited_capped_at_20()
    {
        var s = Ready(3, 600);
        s.Credited = 2;
        Assert.Equal(5, s.Wins);
        s.Credited = 30;
        Assert.Equal(20, s.Wins);
    }

    [Fact]
    public void Open_with_a_quest_here_and_the_bar()
    {
        var s = Ready(0, 100);
        Assert.Equal(FloorRefusal.None, FloorRules.Check(s, 0, hour: 50, T, fightRunning: false));
    }

    [Fact]
    public void Refusals_come_in_the_design_order()
    {
        var s = Ready(0, 50);
        Assert.Equal(FloorRefusal.TrialsOff, FloorRules.Check(s, 0, 50, T with { Trials = false }, false));
        Assert.Equal(FloorRefusal.NoQuestHere, FloorRules.Check(s, 1, 50, T, false));
        Assert.Equal(FloorRefusal.ReputationShort, FloorRules.Check(s, 0, 50, T, false));
        s.Standing = new Standing(100, Rank.F);
        s.LastLoss[0] = 40;
        Assert.Equal(FloorRefusal.Waiting, FloorRules.Check(s, 0, 50, T, false));
        Assert.Equal(FloorRefusal.None, FloorRules.Check(s, 0, 40 + T.RetryHours, T, false));
        Assert.Equal(FloorRefusal.FightRunning, FloorRules.Check(s, 0, 100, T, true));
        s.Seals[0] = 3;
        Assert.Equal(FloorRefusal.AlreadyWon, FloorRules.Check(s, 0, 100, T, false));
    }

    [Fact]
    public void After_20_wins_unwon_guilds_stay_open_at_the_top_bar()
    {
        var s = Ready(0, 2500);
        s.Credited = 20;
        s.Standing = new Standing(2500, Rank.S);
        Assert.Equal(FloorRefusal.None, FloorRules.Check(s, 0, 10, T, false));
        Assert.Equal(20, FloorRules.FightNumber(s));
    }

    [Fact]
    public void A_win_seals_the_guild_and_promotes_by_wins()
    {
        var s = Ready(3, 600);
        var before = s.Standing;
        FloorRules.Won(s, 0, hour: 70);
        Assert.True(s.Seals.ContainsKey(0));
        Assert.Equal(4, s.Wins);
        Assert.Equal(Rank.C, s.Standing.Rank);
        Assert.True(s.Standing.Reputation >= Ranks.StartOf(s.Standing.Rank));
        Assert.Equal(before.Reputation, s.Standing.Reputation);
    }

    [Fact]
    public void A_win_after_20_keeps_rank_S()
    {
        var s = Ready(0, 2500);
        s.Credited = 20;
        s.Standing = new Standing(2500, Rank.S);
        FloorRules.Won(s, 0, 5);
        Assert.Equal(Rank.S, s.Standing.Rank);
        Assert.Equal(20, s.Wins);
    }

    [Fact]
    public void A_loss_locks_the_guild_for_the_retry_hours()
    {
        var s = Ready(0, 100);
        FloorRules.Lost(s, 0, hour: 10);
        Assert.Equal(10, s.LastLoss[0]);
        Assert.Equal(T.RetryHours, FloorRules.WaitLeft(s, 0, 10, T), 3);
    }

    [Fact]
    public void Quest_done_marks_the_poster_and_a_letter_destination_once()
    {
        var s = new GuildState();
        var letter = new Offer("x", 2, QuestKind.Courier, "t", "n", 1, 0, 0, 10, 1, Rank.F, "", 5);
        var marked = FloorRules.MarkQuestDone(s, letter, hour: 3);
        Assert.Equal([2, 5], marked);
        Assert.Empty(FloorRules.MarkQuestDone(s, letter, 4));
        Assert.Equal(3, s.QuestDone[5]);
    }

    [Fact]
    public void Clearance_expires_after_three_hours()
    {
        var s = new GuildState { ClearedSite = 4, ClearedHour = 10 };
        Assert.True(FloorRules.Cleared(s, 4, 12.9));
        Assert.False(FloorRules.Cleared(s, 4, 13.1));
        Assert.False(FloorRules.Cleared(s, 3, 11));
    }
}

public class ProgressionTests
{
    static readonly Tuning T = new();

    [Fact]
    public void With_trials_reputation_passes_the_old_cap_and_nothing_is_banked()
    {
        var s = new GuildState { Standing = new Standing(250, Rank.E) };
        s.Gain(400, T);
        Assert.Equal(650, s.Standing.Reputation);
        Assert.Equal(Rank.E, s.Standing.Rank);
        Assert.Equal(0, s.Bank);
    }

    [Fact]
    public void A_loss_never_takes_reputation_under_the_rank_start()
    {
        var s = new GuildState { Standing = new Standing(320, Rank.D) };
        s.Gain(-100, T);
        Assert.Equal(300, s.Standing.Reputation);
    }

    [Fact]
    public void Trials_off_climbs_by_reputation_up_to_what_the_quest_done_count_allows()
    {
        var off = T with { Trials = false };
        var s = new GuildState { Standing = new Standing(0, Rank.F) };
        s.QuestDone[0] = 1; s.QuestDone[1] = 2;                 // 2 guilds: up to rank D
        s.Gain(700, off);
        Assert.Equal(Rank.D, s.Standing.Rank);
        Assert.Equal(600, s.Standing.Reputation);
        Assert.Equal(100, s.Bank);
    }

    [Fact]
    public void Perks_read_wins_with_trials_and_quest_done_without()
    {
        var s = new GuildState();
        for (int i = 0; i < 5; i++) s.Seals[i] = i;
        for (int i = 0; i < 12; i++) s.QuestDone[i] = i;
        Assert.Equal(5, s.PerkCount(T));
        Assert.Equal(12, s.PerkCount(T with { Trials = false }));
    }
}

public class FloorSaveTests
{
    static GuildState RoundTrip(GuildState s)
    {
        var ms = new MemoryStream();
        SaveFile.Write(ms, s);
        ms.Position = 0;
        var back = SaveFile.Read(ms, out var problem);
        Assert.Null(problem);
        return back;
    }

    [Fact]
    public void Floors_round_trip()
    {
        var s = new GuildState { Credited = 3, ClearedSite = 6, ClearedHour = 12.5, FloorsLoaded = true };
        s.QuestDone[4] = 2; s.QuestDone[6] = 7; s.LastLoss[4] = 9; s.Fighters.AddRange([11L, 22L]);
        var b = RoundTrip(s);
        Assert.Equal(3, b.Credited);
        Assert.Equal(2, b.QuestDone[4]);
        Assert.Equal(9, b.LastLoss[4]);
        Assert.True(b.FloorsLoaded);
        Assert.Equal(-1, b.ClearedSite);        // a clearance never survives a load (the fight is called off; you talk to the warden again)
        Assert.Empty(b.Fighters);
    }

    [Fact]
    public void A_save_without_floors_reads_as_not_loaded()
    {
        // Built by hand (a 0.4-shaped file: version, one empty "standing"-less section list), so no shared state is changed (tests run in parallel).
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true)) { w.Write(1); w.Write(0); }
        ms.Position = 0;
        Assert.False(SaveFile.Read(ms, out _).FloorsLoaded);
    }

    [Fact]
    public void An_old_trial_section_is_read_and_its_trial_marked_for_cleanup()
    {
        var s = new GuildState { TrialSite = 3, TrialPreviousRelation = -5, TrialStartedHour = 4, FloorsLoaded = true };
        var b = RoundTrip(s);
        Assert.Equal(3, b.TrialSite);           // read so the part can clean it up on load (relation back, examiners out)
    }
}

public class FloorSettingsTests
{
    [Fact]
    public void The_page_carries_the_new_settings()
    {
        var t = new SettingsPage { StairGuard = false, RetryHours = 6 }.ToTuning();
        Assert.False(t.StairGuard);
        Assert.Equal(6, t.RetryHours);
    }
}

public class FloorWordsTests
{
    [Fact]
    public void Floor_messages_read_plainly_and_are_ascii()
    {
        var texts = Enum.GetValues<FloorRefusal>().Select(r => Words.Floor(r, 870, 812, 9.5, "Heng")).Concat(new[]
        {
            Words.TurnedBack("Heng"), Words.FightStarts(7, "Holy Nation", "Stack"), Words.FightWon("Stack", 7, Rank.B), Words.FightWon("Stack", 8, null),
            Words.FightLost("Stack", 24), Words.FightCalledOff("the examiners couldn't reach the floor"), Words.StairsOpen("Squin", true),
            Words.StairsOpen("Squin", false), Words.TrialsOn(1), Words.FightOpen(4, 600),
        }).ToList();
        foreach (var text in texts) Assert.All(text, ch => Assert.InRange(ch, ' ', '~'));
        Assert.Equal("Your next fight needs 870 reputation. You have 812.", Words.Floor(FloorRefusal.ReputationShort, 870, 812, 0, "Heng"));
        Assert.Equal("You lost here not long ago. Come back in 9 h.", Words.Floor(FloorRefusal.Waiting, 0, 0, 9.5, "Heng"));
        Assert.StartsWith("Up you go. Three of yours", Words.Floor(FloorRefusal.None, 0, 0, 0, "Heng"));
        Assert.Equal("Victory! The guild of Stack sets its seal on your charter (7 of 20). You are now rank B.", Words.FightWon("Stack", 7, Rank.B));
        Assert.Equal("Rank trials are on: your rank counts as 1 win on the trial floors.", Words.TrialsOn(1));
    }
}


public class TrialFloorReachTests
{
    [Fact]
    public void ReachIsTheFarthestSpotPlusMargin()
    {
        var f = new TrialFloor(0, 60, new(0, 0, 0), new(10, 60, 0), [new(30, 60, 40), new(-5, 60, 5)], [new(0, 60, -20)], default);
        Assert.Equal(50 + TrialFloor.Margin, f.Reach, 3);
    }
}
public class TrialHitTests
{
    [Fact]
    public void No_capped_hit_can_destroy_the_part_it_lands_on()
    {
        // health = flesh - stun + rig; the part is destroyed under -maxHp; a blunt hit lowers health by blunt + extra.
        foreach (float maxHp in new[] { 20f, 60f, 100f })
            for (float health = -maxHp + 0.5f; health <= maxHp; health += 7.3f)
                foreach (float blunt in new[] { 0f, 5f, 40f, 250f, 4000f })
                    foreach (float extra in new[] { 0f, 10f, 300f })
                    {
                        var (b, e, _) = TrialHits.Cap(health, maxHp, blunt, extra);
                        Assert.True(health - b - Math.Max(0, e) >= -maxHp, $"health {health} maxHp {maxHp} blunt {blunt} extra {extra} -> {b} {e}");
                        Assert.True(b >= 0 && b <= blunt && e <= extra);
                    }
    }

    [Fact]
    public void A_hit_with_room_is_untouched_and_a_big_one_keeps_its_mix()
    {
        Assert.Equal((12f, 3f, false), TrialHits.Cap(50, 60, 12, 3));               // 15 of 108 room: as it was (a knock-out stays possible)
        var (b, e, capped) = TrialHits.Cap(10, 60, 300, 100);                        // room (10 + 60 - 1) / 1.1 = 62.7
        Assert.True(capped);
        Assert.Equal(3f, b / e, 3);                                                   // blunt to extra stays 3 to 1
        Assert.Equal(62.727f, b + e, 2);
        Assert.Equal((0f, 0f, true), TrialHits.Cap(-59.5f, 60, 30, 5));              // already at the edge: nothing lands
        Assert.Equal((0f, -4f, true), TrialHits.Cap(-59.5f, 60, 30, -4));            // a healing extra is left alone
    }
}
