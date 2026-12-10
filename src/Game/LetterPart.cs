using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// Letters (0.4): every board can post a letter for another guild, the nearest ones you still need first, within the distance the rank travels
/// (<see cref="LetterRules"/>). The letter is delivered at that guild's board (GuildSystem "deliver"); handing it in marks that guild "job done" too
/// (0.5: its stairs open). No letter for a guild a letter you hold already goes to.
/// </summary>
sealed class LetterPart(GuildSystem sys) : IGuildPart
{
    public void Candidates(World world, GuildSite site, Rank rank, List<Candidate> list)
    {
        var home = Zones.Of(site.Position.X, site.Position.Z);
        var held = sys.State.Quests.Where(q => q.Offer.Kind == QuestKind.Courier).Select(q => q.Offer.Destination).ToHashSet();
        // Never to a fallen guild (a town in ruins has no one to take the letter).
        // 0.5: aimed at guilds with no job done yet (their stairs are shut); when every one in reach has one, at guilds not yet won.
        var near = sys.Sites.Where(s => s.Index != site.Index && !held.Contains(s.Index) && !sys.State.Fallen.Contains(s.Index))
            .Select(s => (s.Index, Zones: Zones.Distance(home, Zones.Of(s.Position.X, s.Position.Z)))).ToList();
        bool allDone = near.Where(x => x.Zones <= LetterRules.MaxZonesOf(rank)).All(x => sys.State.QuestDone.ContainsKey(x.Index));
        var others = near.Select(x => (x.Index, x.Zones, Done: allDone ? sys.State.HasSeal(x.Index) : sys.State.QuestDone.ContainsKey(x.Index)));
        if (sys.SiteOf(LetterRules.Pick(others, rank, sys.Day, site.Index)) is not { } to) return;
        list.Add(new Candidate(QuestKind.Courier, $"letter.{to.Index}", to.TownName, to.Position.X, to.Position.Z, Anywhere: true, Count: 1, Destination: to.Index));
    }

    public string? Describe(World world)
    {
        var letters = sys.State.Quests.Where(q => q.Offer.Kind == QuestKind.Courier).ToList();
        return letters.Count == 0 ? null : "letters: " + string.Join(", ", letters.Select(q => $"{q.Offer.TargetName} ({(q.Done ? "delivered" : "carried")})"));
    }
}
