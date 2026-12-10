using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation;

namespace GuildQuests.Game;

/// <summary>
/// The squads the mod puts into the world for a job (rank examiners, caravans, rival camps), and taking them out again (2026-11-07). Before, a caravan
/// was removed by its platoon alone, which left a loaded caravan's people standing in the world with no platoon; now every removal goes through the
/// game's own <c>PopulationSystem.Despawn</c> (characters, squad, AI memory, platoon), with a by-hand fallback when a nightly renames it. Serial
/// SlowWorld only (removing a character anywhere else throws, CharacterTable.cs).
/// </summary>
static class Spawned
{
    /// <summary>
    /// An unloaded platoon of <paramref name="templateId"/> at <paramref name="at"/> (world X/Z), counted against <paramref name="origin"/>'s guild town,
    /// for a job that owns it. <paramref name="hold"/>: it waits where it is (camps, examiners) instead of travelling. Null when the template is not in the data.
    /// </summary>
    internal static Platoon? Add(World world, GuildSystem sys, string templateId, int origin, int faction, Vector2 at, ulong key, bool hold)
    {
        if (sys.Population is not { } pop || sys.Data.Db.Find(templateId) is not { } rec) return null;
        var template = SquadTemplate.From(rec);
        var plan = SquadFactory.Plan(sys.Data.Db, template, pop.Settings.SquadSizeMultiplier, world.Seed, key, pop.States);
        var (package, job) = PlatoonPackage.For(sys.Data, template, faction);
        var p = NewPlatoon.Make(world.Platoons.NextId(), origin, template.Id, faction, key, plan.TotalMembers, at, package, job, persistent: true,
            waitLeft: hold ? 1e9f : 0);
        world.Platoons.Add(p);
        return p;
    }

    /// <summary>The members a template plans with <paramref name="key"/> (as <see cref="Add"/> makes it).</summary>
    internal static int Planned(World world, GuildSystem sys, string templateId, ulong key) =>
        sys.Population is { } pop && sys.Data.Db.Find(templateId) is { } rec
            ? SquadFactory.Plan(sys.Data.Db, SquadTemplate.From(rec), pop.Settings.SquadSizeMultiplier, world.Seed, key, pop.States).TotalMembers : 0;

    /// <summary>Takes a platoon of ours out of the world for good: its people, its squad and the platoon. SlowWorld only.</summary>
    internal static void Remove(World world, PopulationSystem? pop, Platoon p)
    {
        if (pop is not null && Hooks.Despawn is { } despawn)
        {
            try { despawn.Invoke(pop, Hooks.Args(despawn, world, p, false, true)); return; }
            catch (Exception e) { GuildQuestsMod.LogError($"despawn by the game failed, removing by hand: {e.GetBaseException().Message}"); }
        }
        if (world.Squads.Find(p.SquadId) is { } squad)
        {
            foreach (var member in squad.Members.ToList())
            {
                world.Uniques.Left(member);
                world.Characters.Remove(member);
            }
            world.Squads.Remove(squad.Id);
        }
        world.Platoons.Remove(p.Id);
    }

    /// <summary>The nearest living player character's distance (world units) from <paramref name="at"/>; float.MaxValue with none.</summary>
    internal static float PlayerDistance(World world, Vector2 at)
    {
        float nearest = float.MaxValue;
        var t = world.Characters;
        for (int i = 0; i < t.HighWater; i++)
            if (t.Next[i].Alive && t.Cold(i) is { IsPlayer: true, Animal: null } c && c.Medical is not { Dead: true })
                nearest = Math.Min(nearest, Vector2.Distance(new(t.Next[i].Position.X, t.Next[i].Position.Z), at));
        return nearest;
    }

    /// <summary>Out of sight: no one of yours within 300 m (an unloaded platoon is out of sight anyway).</summary>
    internal static bool Unseen(World world, Platoon p) => p.State != PlatoonState.Loaded || PlayerDistance(world, p.Position) > 3000;

    /// <summary>The loaded squad of a platoon, or null.</summary>
    internal static Squad? SquadOf(World world, Platoon p) => p.State == PlatoonState.Loaded ? world.Squads.Find(p.SquadId) : null;
}
