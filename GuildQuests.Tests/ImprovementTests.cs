using GuildQuests;
using GuildQuests.Core;

namespace GuildQuests.Tests;

/// <summary>The 2026-11-07 improvements: the rule parts that run without the game.</summary>
public class StaffPlanTests
{
    [Theory]
    [InlineData(0, 7)]     // a shack with no posts still gets two more people than before
    [InlineData(2, 7)]
    [InlineData(6, 7)]
    [InlineData(7, 8)]
    [InlineData(8, 9)]
    [InlineData(9, 10)]
    [InlineData(36, 10)]   // a big bar is capped: the receptionist and nine
    public void Every_guild_grows_and_bigger_houses_grow_more(int posts, int total)
    {
        var plan = StaffPlan.For(posts);
        Assert.Equal(total, plan.Total);
        Assert.True(plan.Total >= StaffPlan.Core + 2);
        Assert.Equal((2, 2), (plan.Guards, plan.Elite));          // the five who were there before stay
    }

    [Fact]
    public void A_veteran_comes_with_three_or_more_of_the_rank_and_file()
    {
        Assert.Equal(0, StaffPlan.For(5).Veterans);
        Assert.Equal(1, StaffPlan.For(7).Veterans);
        Assert.Equal((4, 1), (StaffPlan.For(20).Adventurers, StaffPlan.For(20).Veterans));
        Assert.Equal(StaffPlan.For(8), StaffPlan.Shared);
    }

    [Fact]
    public void Plans_never_shrink_as_posts_grow()
    {
        int last = 0;
        for (int posts = 0; posts < 50; posts++) { Assert.True(StaffPlan.For(posts).Total >= last); last = StaffPlan.For(posts).Total; }
    }
}

public class ExaminerPlanTests
{
    [Fact]
    public void Each_trial_is_harder_than_the_one_before()
    {
        var plans = new[] { Rank.E, Rank.D, Rank.C, Rank.B, Rank.A, Rank.S }.Select(ExaminerPlan.For).ToList();
        Assert.Equal(3, plans[0].Count);
        Assert.Equal(6, plans[^1].Count);
        for (int i = 1; i < plans.Count; i++)
        {
            Assert.True(plans[i].Count >= plans[i - 1].Count);
            Assert.True(plans[i].Skill > plans[i - 1].Skill);
        }
    }

    [Fact]
    public void Template_index_maps_E_to_0_and_S_to_5()
    {
        Assert.Equal(0, ExaminerPlan.IndexOf(Rank.E));
        Assert.Equal(5, ExaminerPlan.IndexOf(Rank.S));
        Assert.Equal(6, Ids.SquadExaminersByRank.Length);
        Assert.Equal(6, Ids.SquadExaminersByRank.Distinct().Count());
        Assert.All(Ids.SquadExaminersByRank, id => Assert.True(Ids.IsExaminerSquad(id)));
        Assert.True(Ids.IsExaminerSquad(Ids.SquadExaminers));          // a trial saved by an older version is still found
    }
}

public class IdsTests
{
    /// <summary>Every record id the mod defines (every string and string array field of Ids, 0.5's included) is used once.</summary>
    [Fact]
    public void Every_record_id_in_Ids_is_used_once()
    {
        var fields = typeof(Ids).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        var all = fields.Where(f => f.FieldType == typeof(string) && f.Name != nameof(Ids.File)).Select(f => (string)f.GetValue(null)!)
            .Concat(fields.Where(f => f.FieldType == typeof(string[])).SelectMany(f => (string[])f.GetValue(null)!)).ToList();
        Assert.True(all.Count > 300);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(15, Ids.SquadFloorExaminers.Length);
        Assert.Equal(14, Ids.FloorExaminerIndex(ExaminerStyle.Swamp, 2));
        Assert.True(Ids.IsFloorExaminerSquad(Ids.SquadFloorExaminers[7]) && !Ids.IsExaminerSquad(Ids.SquadFloorExaminers[7]));
    }

    [Fact]
    public void No_record_number_is_used_twice()
    {
        var all = new[] { Ids.FactionGuild, Ids.FactionWanderers, Ids.FactionRivals, Ids.FactionExaminers, Ids.FactionRobbers, Ids.SquadWanderers,
                Ids.SquadRobbers, Ids.SquadExaminers, Ids.SquadCaravan, Ids.SquadRivalCamp, Ids.AiExaminerPackage, Ids.AiCaravanPackage, Ids.QuestBoard, Ids.QuestBoardPart,
                Ids.Receptionist, Ids.Guard, Ids.Elite, Ids.Examiner, Ids.Adventurer, Ids.Veteran, Ids.Rival, Ids.RivalCaptain, Ids.SquadStaff, Ids.Licence,
                Ids.DialogueReceptionist, Ids.DialogueMember, Ids.LineMemberGreeting, Ids.LineMemberAdvice, Ids.LineMemberTrials, Ids.LineMemberContracts,
                Ids.LineMemberBye, Ids.LineMemberAdviceAnswer, Ids.LineMemberTrialsAnswer, Ids.LineMemberContractsAnswer }
            .Concat(Ids.GuildFactions).Concat(Ids.Houses).Concat(Ids.GuildStaff).Concat(Ids.ShopRanks).Concat(Ids.SquadExaminersByRank).Concat(Ids.ExaminersByRank)
            .ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Guild_factions_are_known_and_others_are_not()
    {
        Assert.True(Ids.IsGuildFaction(Ids.FactionGuild));
        Assert.All(Ids.GuildFactions, f => Assert.True(Ids.IsGuildFaction(f)));
        Assert.False(Ids.IsGuildFaction(Ids.FactionRivals));
        Assert.False(Ids.IsGuildFaction(Ids.FactionExaminers));       // beating an examiner in a trial is not hurting the guild
        Assert.False(Ids.IsGuildFaction("200-gamedata.base"));
    }
}

public class CampRulesTests
{
    static bool Anywhere(float x, float z) => true;

    [Fact]
    public void A_camp_lands_800_to_1500_m_from_the_guild()
    {
        for (int i = 0; i < 50; i++)
        {
            var spot = CampRules.Spot(1000, -2000, i / 50.0, (i * 7 % 50) / 49.0, [], Anywhere);
            Assert.NotNull(spot);
            double m = Math.Sqrt(Math.Pow(spot!.Value.X - 1000, 2) + Math.Pow(spot.Value.Z + 2000, 2)) / 10;
            Assert.InRange(m, CampRules.MinMetres - 0.5, CampRules.MaxMetres + 0.5);
        }
    }

    [Fact]
    public void Never_near_a_town_and_never_in_water()
    {
        var spot = CampRules.Spot(0, 0, 0, 0, [], Anywhere)!.Value;               // due east, 800 m
        Assert.Null(CampRules.Spot(0, 0, 0, 0, [(spot.X + 3000, spot.Z)], Anywhere));   // a town 300 m from it
        Assert.NotNull(CampRules.Spot(0, 0, 0, 0, [(spot.X + 6000, spot.Z)], Anywhere)); // one 600 m away is fine
        Assert.Null(CampRules.Spot(0, 0, 0, 0, [], (_, _) => false));
    }

    [Fact]
    public void A_camp_is_a_fair_fight_for_the_rank_that_takes_it()
    {
        foreach (var r in Enum.GetValues<Rank>().Where(r => r >= CampRules.From))
            Assert.True(OfferBuilder.Allowed(new Candidate(QuestKind.RivalCamp, "camp", "Rival Adventurers", 0, 0, CampRules.DangerOf(r), CampRules.From,
                Anywhere: true, Count: 4), r), $"rank {r}");
        Assert.False(OfferBuilder.Allowed(new Candidate(QuestKind.RivalCamp, "camp", "Rival Adventurers", 0, 0, CampRules.DangerOf(Rank.E), CampRules.From,
            Anywhere: true, Count: 4), Rank.F));
    }

    [Fact]
    public void A_camp_counts_only_its_own_people()
    {
        var s = new GuildState { Standing = new Standing(100, Rank.E) };
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, new Offer("3.1.0.0", 1, QuestKind.RivalCamp, "camp.3.1", "Rival Adventurers", 2, 0, 0, 900, 30, Rank.E), 70, true, new Tuning()));
        s.Quests[0].Platoon = 41;
        Assert.Empty(QuestBook.Downed(s, new Victim(1, "rivals", "", "", 40)));
        Assert.Single(QuestBook.Downed(s, new Victim(2, "rivals", "", "", 41)));
        Assert.Empty(QuestBook.Downed(s, new Victim(2, "rivals", "", "", 41)));      // once each
        Assert.Single(QuestBook.Downed(s, new Victim(3, "rivals", "", "", 41)));
        Assert.True(s.Quests[0].Done);
        Assert.Equal("2/2", Words.Progress(s.Quests[0]));
    }
}

public class EscortRulesTests
{
    [Fact]
    public void Routes_rotate_among_the_nearest_far_guilds()
    {
        var far = new[] { (Site: 4, Zones: 3), (Site: 9, Zones: 3), (Site: 2, Zones: 5), (Site: 7, Zones: 12) };
        var picked = Enumerable.Range(0, 30).Select(d => EscortRules.Pick(far, d, 1)).ToHashSet();
        Assert.Equal(new HashSet<int> { 2, 4, 9 }, picked);               // the three nearest, never the far one
        Assert.Equal(EscortRules.Pick(far, 11, 1), EscortRules.Pick(far, 11, 1));
        Assert.Equal(-1, EscortRules.Pick([], 3, 1));
    }

    [Fact]
    public void S_rank_caravans_go_further()
    {
        Assert.Equal(3, EscortRules.MinZones(Rank.B));
        Assert.Equal(5, EscortRules.MinZones(Rank.S));
    }
}

public class QuestFailureTests
{
    static Offer Escort => new("5.2.0.1", 2, QuestKind.Escort, "guild.8", "Shark", 1, 0, 0, 7000, 90, Rank.B, Destination: 8);

    [Fact]
    public void A_failed_quest_leaves_the_book_and_costs_reputation_but_never_a_rank()
    {
        var s = new GuildState { Standing = new Standing(1010, Rank.B) };
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, Escort, 100, true, new Tuning()));
        Assert.NotNull(QuestBook.Fail(s, Escort.Id, Penalties.CaravanLost, new Tuning()));
        Assert.Empty(s.Quests);
        Assert.Equal(new Standing(1000, Rank.B), s.Standing);
        Assert.Null(QuestBook.Fail(s, Escort.Id, 10, new Tuning()));
    }

    [Fact]
    public void Due_soon_lists_unfinished_quests_in_their_last_day()
    {
        var s = new GuildState { Standing = new Standing(1000, Rank.B) };
        var t = new Tuning { DaysPerQuest = 5 };
        Assert.Equal(BoardRefusal.None, QuestBook.Accept(s, Escort, 0, true, t));
        Assert.Empty(QuestBook.DueSoon(s, 95, t));         // 25 h left
        Assert.Single(QuestBook.DueSoon(s, 100, t));       // 20 h left
        Assert.Empty(QuestBook.DueSoon(s, 121, t));        // past due: expiry's job
        s.Quests[0].Progress = 1;
        Assert.Single(QuestBook.DueSoon(s, 100, t));       // 0.6: done but not handed in: warned too (it still runs out)
    }
}

public class NewWordsTests
{
    [Fact]
    public void Messages_read_plainly()
    {
        var kill = new Offer("1.0.0.0", 0, QuestKind.KillFaction, "f", "Dust Bandits", 5, 0, 0, 500, 20, Rank.F);
        Assert.Equal("Kill 5 Dust Bandits: done. Hand it in at any guild board (nearest: Squin, 1.2 km south-west).", Words.Done(kill, "Squin", "1.2 km south-west"));
        Assert.Equal("Kill 5 Dust Bandits: done. Hand it in at any guild board.", Words.Done(kill, "", ""));
        var q = new Quest { Offer = kill, AcceptedHour = 0 };
        q.Progress = 2;
        Assert.Equal("Quest due in 5 h: Kill 5 Dust Bandits (2/5).", Words.DueSoon(q, 5.5));
        Assert.Equal("The Adventurers Guild heard you knocked out one of its own (-15 reputation).", Words.HurtMember(false, Penalties.KnockOutMember));
        Assert.Contains("killed", Words.HurtMember(true, Penalties.KillMember));
        Assert.Equal("Clear the rival adventurers' camp (4)", Words.Title(new Offer("1", 0, QuestKind.RivalCamp, "c", "Rival Adventurers", 4, 0, 0, 1, 1, Rank.E)));
    }

    [Fact]
    public void Every_message_is_plain_ascii()
    {
        var kill = new Offer("1.0.0.0", 0, QuestKind.KillFaction, "f", "Dust Bandits", 5, 0, 0, 500, 20, Rank.F);
        foreach (var text in new[] { Words.Done(kill, "Squin", "1 km east"), Words.CaravanLost(kill, 15), Words.HurtMember(true, 40),
                     Words.DueSoon(new Quest { Offer = kill }, 3) })
            Assert.All(text, ch => Assert.InRange(ch, ' ', '~'));
    }
}

public class TrialSaveTests
{
    [Fact]
    public void The_trial_start_hour_round_trips()
    {
        var s = new GuildState { Standing = new Standing(100, Rank.F), TrialSite = 6, TrialPreviousRelation = 0, TrialStartedHour = 333.5 };
        var m = new MemoryStream();
        SaveFile.Write(m, s);
        m.Position = 0;
        var b = SaveFile.Read(m, out var problem);
        Assert.Null(problem);
        Assert.Equal((6, 333.5), (b.TrialSite, b.TrialStartedHour));
    }

    [Fact]
    public void A_trial_saved_before_the_start_hour_existed_still_loads()
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(1); w.Write(1);
            w.Write("trial"); w.Write(9); w.Write((byte)1); w.Write(4); w.Write(-12.5f);        // version 1: site and relation only
        }
        m.Position = 0;
        var b = SaveFile.Read(m, out var problem);
        Assert.Null(problem);
        Assert.Equal((4, -12.5f), (b.TrialSite, b.TrialPreviousRelation));
        Assert.True(double.IsNaN(b.TrialStartedHour));
    }

    [Fact]
    public void Robbers_have_a_real_setting()
    {
        Assert.True(new SettingsPage().ToTuning().Robbers);
        Assert.False(new SettingsPage { Robbers = false }.ToTuning().Robbers);
    }
}
