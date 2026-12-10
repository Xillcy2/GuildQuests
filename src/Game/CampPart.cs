using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// Rival adventurers' camps (design §7 "Rival camp", 2026-11-07): from rank E a board can post a camp of Rival Adventurers 800 to 1500 m from the guild,
/// away from towns, at a spot the day's roll picks (so a reload shows the same board). Accepting it puts the camp there (an unloaded platoon of ours that
/// waits where it is; its home is set to the spot once it is in the world, else its leader would walk to the guild town). Every camper downed or killed
/// by your side counts (by the camp's platoon, QuestBook.Matches); the camp is as many as its template plans with the offer's own key. A camp a reload
/// lost (never in the world, so never saved) is pitched again; a camp whose quest is over is taken out of the world once no one of yours can see it.
/// </summary>
sealed class CampPart(GuildSystem sys) : IGuildPart
{
    const float SameCampUnits = 15000;
    readonly HashSet<int> homed = [];
    int rivals = -1;
    List<(float X, float Z)> towns = [];

    public void Start(World world)
    {
        rivals = sys.Data.Relations.IndexOf(Ids.FactionRivals);
        towns = [.. sys.Data.Sites.Select(s => (s.Position.X, s.Position.Z))];
        if (sys.Data.Db.Find(Ids.SquadRivalCamp) is null) GuildQuestsMod.LogError("rival camps off: the camp squad is not in the data (is GuildQuests.mod up to date?)");
    }

    static ulong KeyOf(string target) => Rng.Mix(Rng.StableHash($"gq:camp:{target}"));

    public void Candidates(World world, GuildSite site, Rank rank, List<Candidate> list)
    {
        if (rank < CampRules.From || rivals < 0 || sys.Data.Db.Find(Ids.SquadRivalCamp) is null) return;
        string target = $"camp.{sys.Day}.{site.Index}";
        if (sys.State.Quests.Any(q => q.Offer.Target == target)) return;      // taken already: a re-rolled board does not post the same camp twice
        ulong key = Rng.StableHash($"board.camp.{sys.Day}.{site.Index}");
        bool Dry(float x, float z) => world.Walkability.IsWalkable(x, z) && world.Walkability.GroundHeight(x, z) - world.Walkability.TerrainHeight(x, z) < 5;
        for (int n = 0; n < CampRules.Tries; n++)
        {
            double a = Rng.Float(Rng.Hash(world.Seed, key, sys.Purpose, (ulong)(2 * n))), d = Rng.Float(Rng.Hash(world.Seed, key, sys.Purpose, (ulong)(2 * n + 1)));
            if (CampRules.Spot(site.Position.X, site.Position.Z, a, d, towns, Dry) is not { } spot) continue;
            int size = Spawned.Planned(world, sys, Ids.SquadRivalCamp, KeyOf(target));
            if (size <= 0) return;
            list.Add(new Candidate(QuestKind.RivalCamp, target, "Rival Adventurers", spot.X, spot.Z, CampRules.DangerOf(rank), CampRules.From, Anywhere: true, Count: size));
            return;
        }
    }

    public void Accepted(World world, GuildSite site, Quest q)
    {
        if (q.Offer.Kind != QuestKind.RivalCamp) return;
        if (Pitch(world, site, q) is null) { world.Post("The rival camp could not be found; drop this quest and take another."); return; }
        world.Post($"Rival adventurers have made camp {Words.Direction(site.Position.X, site.Position.Z, q.Offer.X, q.Offer.Z)} of {site.TownName}. "
            + $"Bring down all {q.Offer.Count} of them.");
    }

    Platoon? Pitch(World world, GuildSite site, Quest q)
    {
        var p = Spawned.Add(world, sys, Ids.SquadRivalCamp, site.Town, rivals, new Vector2(q.Offer.X, q.Offer.Z), KeyOf(q.Offer.Target), hold: true);
        if (p is not null) q.Platoon = p.Id;
        return p;
    }

    /// <summary>Every tick (serial): a camp that came into the world this tick is homed at its spot before the AI's first look.</summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        foreach (var q in sys.State.Quests)
        {
            if (q.Offer.Kind != QuestKind.RivalCamp || q.Platoon < 0 || world.Platoons.Find(q.Platoon) is not { } p || Spawned.SquadOf(world, p) is not { } squad
                || !homed.Add(squad.Id)) continue;
            squad.HomeCentre = new(q.Offer.X, q.Offer.Z);
            squad.HomeRadius = 60;
        }
    }

    /// <summary>
    /// The quest's camp: the saved id is a hint (ids are reassigned on load) and is kept while it is a camp platoon; else the nearest camp platoon within
    /// 1.5 km of the spot that no other quest holds (a fight can drag a loaded camp well away from its fire).
    /// </summary>
    Platoon? Find(World world, Quest q)
    {
        var at = new Vector2(q.Offer.X, q.Offer.Z);
        // A camp a save brought back is pinned (its job is none, SaveLoader) and would come into the world whenever the guild town does, wherever it
        // stands: never adopted; the cleanup takes it out once out of sight and a fresh camp is pitched (engine-facts: re-create, don't trust it).
        var p = q.Platoon >= 0 ? world.Platoons.Find(q.Platoon) : null;
        if (p is not null && p.TemplateId == Ids.SquadRivalCamp && !p.Pinned && Vector2.Distance(p.Position, at) <= SameCampUnits) return p;
        bool Claimed(Platoon x) => sys.State.Quests.Any(o => o != q && o.Offer.Kind == QuestKind.RivalCamp && o.Platoon == x.Id);
        return world.Platoons.All.Where(x => x.TemplateId == Ids.SquadRivalCamp && !x.Pinned && Vector2.Distance(x.Position, at) <= SameCampUnits && !Claimed(x))
            .OrderBy(x => Vector2.Distance(x.Position, at)).FirstOrDefault();
    }

    public void Slow(World world)
    {
        foreach (var q in sys.State.Quests.Where(q => q.Offer.Kind == QuestKind.RivalCamp && !q.Done).ToList())
        {
            var p = Find(world, q);
            if (p is not null) { q.Platoon = p.Id; continue; }
            if (q.Progress > 0) { q.Progress = q.Offer.Count; world.Post(Words.Done(q.Offer, "", "")); continue; }    // the rest scattered
            if (sys.SiteOf(q.Offer.Site) is { } site && Pitch(world, site, q) is not null) GuildQuestsMod.Log($"rival camp for quest {q.Offer.Id} pitched again after a load");
        }
        foreach (var p in world.Platoons.All.Where(p => p.TemplateId == Ids.SquadRivalCamp).ToList())
            if (!sys.State.Quests.Any(q => q.Offer.Kind == QuestKind.RivalCamp && !q.Done && q.Platoon == p.Id) && Spawned.Unseen(world, p))
            {
                homed.Remove(p.SquadId);
                Spawned.Remove(world, sys.Population, p);
            }
    }

    public string? Describe(World world)
    {
        var camps = sys.State.Quests.Where(q => q.Offer.Kind == QuestKind.RivalCamp).ToList();
        return camps.Count == 0 ? null : "camps: " + string.Join(", ", camps.Select(q => $"{q.Progress}/{q.Offer.Count}"
            + (q.Platoon >= 0 && world.Platoons.Find(q.Platoon) is { } p ? (p.State == PlatoonState.Loaded ? " in sight" : " out of sight") : " not pitched")));
    }
}
