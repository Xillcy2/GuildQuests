using GuildQuests.Core;
using GuildQuests.Game;
namespace GuildQuests.Tests;

public class ActiveTasksTests
{
    [Fact]
    public void EveryHeldKindIncludingReadyJobsAndTrialsAppearsOnce()
    {
        var jobs = Enum.GetValues<QuestKind>().Select(kind => new Quest
        {
            Offer = new Offer(kind.ToString(), 1, kind, "test", "Target", 1, 10, 20, 700, 2, Rank.F)
        }).ToArray();
        foreach (int count in new[] { 0, 1 })
        {
            foreach (var job in jobs) job.Progress = count;
            var rows = GuildSystem.JournalRows(jobs, 1, new(), _ => null, _ => "Town", new("Fight", 0, 0));
            Assert.Equal(jobs.Length + 1, rows.Select(r => r.Id).Distinct().Count());
            Assert.All(rows.Take(jobs.Length), row => Assert.Contains("700", row.Details));
            if (count == 1) Assert.All(rows.Take(jobs.Length), row => Assert.Contains("hand in", row.Objective));
        }
        Assert.Empty(GuildSystem.JournalRows([], 1, new(), _ => null, _ => "", null));
    }
}
