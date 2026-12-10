using GuildQuests.Core;

namespace GuildQuests.Tests;

public class ConversionTests
{
    static GuildState Old(Rank rank, int rep, params (int Site, double Hour)[] seals)
    {
        var s = new GuildState { Standing = new Standing(rep, rank), Bank = 0 };
        foreach (var (site, hour) in seals) s.Seals[site] = hour;
        return s;
    }

    [Fact]
    public void Old_seals_become_quest_done_and_the_earliest_become_wins()
    {
        var s = Old(Rank.D, 300, (5, 30), (2, 10), (9, 20), (1, 40));
        Conversion.FromCharter(s);
        Assert.Equal([1, 2, 5, 9], s.QuestDone.Keys.Order());
        Assert.Equal([2, 9], s.Seals.Keys.Order());        // rank D = 2 wins: the two earliest seals (hours 10, 20)
        Assert.Equal(0, s.Credited);
        Assert.Equal(2, s.Wins);
        Assert.True(s.FloorsLoaded);
    }

    [Fact]
    public void Fewer_seals_than_the_rank_credits_the_rest()
    {
        var s = Old(Rank.B, 1000, (3, 1));
        Conversion.FromCharter(s);
        Assert.Equal([3], s.Seals.Keys);
        Assert.Equal(6, s.Credited);
        Assert.Equal(7, s.Wins);
    }

    [Fact]
    public void Rank_F_with_seals_has_no_wins_but_keeps_the_quest_marks()
    {
        var s = Old(Rank.F, 90, (0, 1), (4, 2));
        Conversion.FromCharter(s);
        Assert.Empty(s.Seals);
        Assert.Equal(2, s.QuestDone.Count);
        Assert.Equal(0, s.Wins);
    }

    [Fact]
    public void The_bank_is_paid_in()
    {
        var s = Old(Rank.E, 300);
        s.Bank = 140;
        Conversion.FromCharter(s);
        Assert.Equal(440, s.Standing.Reputation);
        Assert.Equal(0, s.Bank);
    }

    [Fact]
    public void An_S_save_is_complete()
    {
        var s = Old(Rank.S, 2600, Enumerable.Range(0, 20).Select(i => (i, (double)i)).ToArray());
        Conversion.FromCharter(s);
        Assert.Equal(20, s.Wins);
        Assert.Equal(Rank.S, s.Standing.Rank);
    }

    [Fact]
    public void Turning_trials_on_credits_from_quest_done()
    {
        var s = new GuildState { Standing = new Standing(650, Rank.C) };
        s.QuestDone[7] = 5; s.QuestDone[3] = 1; s.QuestDone[8] = 3; s.QuestDone[11] = 2; s.QuestDone[12] = 9;
        Conversion.TrialsTurnedOn(s);
        Assert.Equal([3, 7, 8, 11], s.Seals.Keys.Order());  // rank C = 4: hours 1, 2, 3, 5
        Assert.Equal(4, s.Wins);
    }

    [Fact]
    public void Turning_trials_on_twice_changes_nothing_more()
    {
        var s = new GuildState { Standing = new Standing(650, Rank.C) };
        for (int i = 0; i < 6; i++) s.QuestDone[i] = i;
        Conversion.TrialsTurnedOn(s);
        Conversion.TrialsTurnedOn(s);
        Assert.Equal(4, s.Wins);
    }
}
