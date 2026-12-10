using Meitou.Simulation;

namespace GuildQuests.Game;

/// <summary>
/// The "Adventurer robbers" setting (2026-11-07; the tuning had a robbers switch that nothing read, and the log said "robbers on" either way). Off: robber
/// squads are taken out of the world while out of sight (the biome spawns that make them stay in the data; an unloaded one is removed the next time
/// this looks, a loaded one once no one of yours can see it). On: nothing changes.
/// </summary>
sealed class RobbersPart(GuildSystem sys) : IGuildPart
{
    int removed;

    public void Slow(World world)
    {
        if (sys.Tuning.Robbers) return;
        foreach (var p in world.Platoons.All.Where(p => p.TemplateId == Ids.SquadRobbers && Spawned.Unseen(world, p)).ToList())
        {
            Spawned.Remove(world, sys.Population, p);
            if (++removed is 1 or 10 or 100) GuildQuestsMod.Log($"robbers off: {removed} robber squads taken out of the world this session");
        }
    }

    public string? Describe(World world) => sys.Tuning.Robbers ? null : $"robbers off ({removed} squads removed)";
}
