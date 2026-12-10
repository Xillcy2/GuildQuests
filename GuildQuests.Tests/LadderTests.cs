using GuildQuests.Core;

namespace GuildQuests.Tests;

/// <summary>0.5: twenty trial fights, one per guild; promotions at 1, 2, 4, 7, 12 and 20 wins; a reputation bar per fight.</summary>
public class LadderTests
{
    [Fact]
    public void Promotions_come_at_1_2_4_7_12_and_20_wins()
    {
        Assert.Equal(Rank.F, Ladder.RankFor(0));
        Assert.Equal(Rank.E, Ladder.RankFor(1));
        Assert.Equal(Rank.D, Ladder.RankFor(2));
        Assert.Equal(Rank.D, Ladder.RankFor(3));
        Assert.Equal(Rank.C, Ladder.RankFor(4));
        Assert.Equal(Rank.B, Ladder.RankFor(7));
        Assert.Equal(Rank.A, Ladder.RankFor(12));
        Assert.Equal(Rank.A, Ladder.RankFor(19));
        Assert.Equal(Rank.S, Ladder.RankFor(20));
        Assert.Equal(Rank.S, Ladder.RankFor(25));
    }

    [Fact]
    public void Wins_for_a_rank_is_its_threshold()
    {
        Assert.Equal([0, 1, 2, 4, 7, 12, 20], Enum.GetValues<Rank>().Select(Ladder.WinsFor));
    }

    [Fact]
    public void The_bars_are_the_design_table()
    {
        int[] want = [100, 300, 450, 600, 730, 870, 1000, 1120, 1240, 1360, 1480, 1600, 1710, 1830, 1940, 2050, 2160, 2280, 2390, 2500];
        Assert.Equal(want, Enumerable.Range(1, 20).Select(Ladder.BarOf));
    }

    [Fact]
    public void The_last_fight_of_each_rank_needs_the_next_rank_start()
    {
        // Rank start <= reputation at every promotion, so the saved standing stays valid (ReadStanding rejects reputation under the rank start).
        foreach (var r in new[] { Rank.E, Rank.D, Rank.C, Rank.B, Rank.A, Rank.S })
            Assert.Equal(Ranks.StartOf(r), Ladder.BarOf(Ladder.WinsFor(r)));
    }

    [Fact]
    public void Bars_never_fall_and_fights_past_20_use_fight_20()
    {
        for (int n = 2; n <= 20; n++) Assert.True(Ladder.BarOf(n) > Ladder.BarOf(n - 1), $"bar falls at {n}");
        Assert.Equal(Ladder.BarOf(20), Ladder.BarOf(21));
        Assert.Equal(Ladder.SkillOf(20), Ladder.SkillOf(25));
    }

    [Fact]
    public void Skill_rises_from_15_to_85()
    {
        Assert.Equal(15, Ladder.SkillOf(1));
        Assert.Equal(85, Ladder.SkillOf(20));
        for (int n = 2; n <= 20; n++) Assert.True(Ladder.SkillOf(n) > Ladder.SkillOf(n - 1));
    }

    [Theory]
    [InlineData(1, 0)] [InlineData(2, 0)] [InlineData(3, 1)] [InlineData(7, 1)] [InlineData(8, 2)] [InlineData(20, 2)]
    public void Gear_band_follows_the_rank_the_fight_counts_toward(int fight, int band) => Assert.Equal(band, Ladder.GearBandOf(fight));

    [Theory]
    [InlineData(HallTheme.Trophy, ExaminerStyle.Shek)]
    [InlineData(HallTheme.Orderly, ExaminerStyle.HolyNation)]
    [InlineData(HallTheme.Rich, ExaminerStyle.UnitedCities)]
    [InlineData(HallTheme.Hideout, ExaminerStyle.Swamp)]
    [InlineData(HallTheme.Frontier, ExaminerStyle.Frontier)]
    public void A_guild_style_comes_from_its_hall_theme(HallTheme theme, ExaminerStyle style) => Assert.Equal(style, Ladder.StyleOf(theme));
}
