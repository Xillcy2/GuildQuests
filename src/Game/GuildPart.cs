using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// A milestone's part of the guild system (world sources, the shop by rank, spawned jobs, trials, caravans, robbers): registered in
/// GuildQuestsMod.Initialize (<see cref="GuildSystem.PartFactories"/>), made at each world's first tick, called from the system's serial steps.
/// Every member has an empty default, so a part implements only what it needs. A part keeps its saved state in its own <see cref="SaveFile"/>
/// section on <see cref="GuildState"/>.
/// </summary>
public interface IGuildPart
{
    /// <summary>The world's first tick, after the sites are found.</summary>
    void Start(World world) { }
    /// <summary>Every tick, in the system's Inputs (serial; where a squad that loaded this tick can still be changed before the AI's first look).</summary>
    void Inputs(World world, IReadOnlyList<SimCommand> commands) { }
    /// <summary>Every 60 ticks (serial).</summary>
    void Slow(World world) { }
    /// <summary>What this part can offer on <paramref name="site"/>'s board at <paramref name="rank"/>.</summary>
    void Candidates(World world, GuildSite site, Rank rank, List<Candidate> list) { }
    void Accepted(World world, GuildSite site, Quest q) { }
    /// <summary>A quest left the book without being handed in: dropped, expired or failed.</summary>
    void Dropped(World world, Quest q) { }
    void Completed(World world, Quest q) { }
    void Downed(World world, in Victim victim) { }
    void RankChanged(World world, Rank rank) { }
    /// <summary>A board action the system does not know (null: not this part's); the message to post.</summary>
    string? Command(World world, GuildSite site, BoardCommand b) => null;
    void Hash(ref StateHasher h) { }
    /// <summary>A phrase for the F10 line (null: nothing to say).</summary>
    string? Describe(World world) => null;
}
