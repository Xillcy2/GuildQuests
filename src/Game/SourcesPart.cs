using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>Milestone 2: local quests. Each board also offers what the world around its guild holds (<see cref="WorldSources"/>), within the rank's reach.</summary>
sealed class SourcesPart(GuildSystem sys) : IGuildPart
{
    WorldSources? sources;

    public void Start(World world)
    {
        sources = new WorldSources(sys.Data, world.Player.Faction);
        GuildQuestsMod.Log($"world sources: {sources.Summary}");
    }

    public void Candidates(World world, GuildSite site, Rank rank, List<Candidate> list)
    {
        // The charter's Pathfinder perk (10 seals) widens every board's reach by a zone (0.4): BoardTuning, not the plain settings.
        list.AddRange(sources?.For(site.Position.X, site.Position.Z, rank, sys.BoardTuning.ReachOf(rank), id => world.Uniques.StateOf(id) == UniqueState.Alive) ?? []);
        if (rank < Rank.B || sys.State.Quests.Any(q => q.Offer.Kind == QuestKind.Escort)) return;
        // The route changes by the day among the nearest guild towns far enough away (2026-11-07; before, a guild always sent its caravans to the same one).
        var home = Zones.Of(site.Position.X, site.Position.Z);
        var far = sys.Sites.Where(s => s.Index != site.Index && !sys.State.Fallen.Contains(s.Index)).Select(s => (s.Index, Zones: Zones.Distance(home, Zones.Of(s.Position.X, s.Position.Z))))
            .Where(x => x.Zones >= EscortRules.MinZones(rank)).ToList();
        // 0.6: a caravan goes first where you have done no job yet (it opens that guild's trial floor), then where no fight is won, else as before.
        var choices = far.Select(x => (x.Index, x.Zones, JobDone: sys.State.QuestDone.ContainsKey(x.Index), Won: sys.State.HasSeal(x.Index)));
        if (sys.SiteOf(EscortRules.PickPreferred(choices, sys.Day, site.Index)) is { } destination)
            list.Add(new Candidate(QuestKind.Escort, $"guild.{destination.Index}", destination.TownName,
                destination.Position.X, destination.Position.Z, MinRank: Rank.B, Anywhere: true, Destination: destination.Index));
    }
}
