using System.Numerics;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// Caravan escorts (design §7, rank B and up): a caravan assembles outside the guild where the escort was taken, walks to the destination guild while
/// one of yours is within 150 m and stops when you leave. 2026-11-07: it holds still while out of the world (it used to wander off with its package's
/// travel job); a caravan a reload lost (an unloaded platoon that never came into the world is not saved) assembles again; losing the caravan (its
/// leader killed, or everyone) fails the escort; and a caravan whose job is over is taken out of the world properly once no one of yours can see it
/// (before, its platoon was removed and a loaded caravan's people were left standing).
/// </summary>
sealed class EscortPart(GuildSystem sys) : IGuildPart
{
    const float FollowRadius = 1500, ArrivedRadius = 1200;
    /// <summary>0.6: a caravan on the move that has not gone this far (world units, 5 m) since its walk order is sent the order again after
    /// <see cref="ResendTicks"/> (a fight, a hold-up or the game's own stop ends a move order; before, it was sent once and the caravan stood for good).</summary>
    const float StuckUnits = 50;
    const long ResendTicks = 600;
    readonly Dictionary<string, bool> moving = new(StringComparer.Ordinal);
    /// <summary>When each moving caravan's walk order was last sent, and where it stood then.</summary>
    readonly Dictionary<string, (long Tick, Vector2 At)> ordered = new(StringComparer.Ordinal);
    /// <summary>Escorts whose caravan was sent on again this session (logged once each).</summary>
    readonly HashSet<string> resent = new(StringComparer.Ordinal);

    public void Accepted(World world, GuildSite site, Quest quest)
    {
        if (quest.Offer.Kind != QuestKind.Escort || sys.SiteOf(quest.Offer.Destination) is not { } destination) return;
        if (Assemble(world, site, quest) is null) { world.Post("The caravan could not be assembled; drop this escort and try again later."); return; }
        world.Post($"The caravan is assembling outside {site.TownName}. Stay close to guide it to {destination.TownName}.");
    }

    Platoon? Assemble(World world, GuildSite site, Quest quest)
    {
        // Outside the guild's main door on open ground joined to it (DoorApproach, 2026-11-10): the old spot, 18 m in front of the house moved to the
        // nearest walkable X/Z, could be a wall top or a roof, where the game makes a squad's people with no way down.
        Vector2 at;
        if (DoorApproach.Outside(world.Walkability, site, TrialStaffPart.Current?.FloorOf(site.Index), 18) is { } open) at = open;
        else
        {
            var front = new Vector2(site.Position.X, site.Position.Z) + new Vector2(MathF.Sin(site.House.Yaw), MathF.Cos(site.House.Yaw)) * 180;
            if (!WalkableSpots.Nearest(world.Walkability, front, out at, 500)) at = front;
        }
        ulong key = Rng.Mix(Rng.StableHash($"gq:caravan:{quest.Offer.Id}") ^ (ulong)world.Platoons.NextId() << 8);
        var p = Spawned.Add(world, sys, Ids.SquadCaravan, site.Town, sys.Data.Relations.IndexOf(Ids.FactionWanderers), at, key, hold: true);
        if (p is not null) { quest.Platoon = p.Id; moving[quest.Offer.Id] = false; }
        return p;
    }

    public void Dropped(World world, Quest quest) { moving.Remove(quest.Offer.Id); ordered.Remove(quest.Offer.Id); }
    public void Completed(World world, Quest quest) { moving.Remove(quest.Offer.Id); ordered.Remove(quest.Offer.Id); }

    public void Slow(World world)
    {
        var active = sys.State.Quests.Where(q => q.Offer.Kind == QuestKind.Escort).ToList();
        foreach (var q in active) Step(world, q);
        foreach (var stale in moving.Keys.Except(active.Select(q => q.Offer.Id), StringComparer.Ordinal).ToList()) moving.Remove(stale);
        foreach (var stale in ordered.Keys.Except(active.Select(q => q.Offer.Id), StringComparer.Ordinal).ToList()) ordered.Remove(stale);
        foreach (var p in world.Platoons.All.Where(p => p.TemplateId == Ids.SquadCaravan).ToList())
            if (!active.Any(q => q.Platoon == p.Id) && Spawned.Unseen(world, p)) Spawned.Remove(world, sys.Population, p);
    }

    /// <summary>The escort's own caravan: the saved id is a hint only (platoon ids are reassigned on load): checked against the template and origin.</summary>
    Platoon? Find(World world, Quest q, GuildSite origin)
    {
        var p = q.Platoon >= 0 ? world.Platoons.Find(q.Platoon) : null;
        // A caravan a save brought back is pinned and would load with its guild town wherever it stands: not adopted (it is cleared once out of sight).
        if (p is not null && (p.TemplateId != Ids.SquadCaravan || p.Origin != origin.Town || p.Pinned)) p = null;
        return p ?? world.Platoons.All.FirstOrDefault(x => x.TemplateId == Ids.SquadCaravan && x.Origin == origin.Town && !x.Dead && !x.Pinned
            && !sys.State.Quests.Any(o => o != q && o.Platoon == x.Id));
    }

    void Step(World world, Quest q)
    {
        if (q.Done) return;
        var origin = sys.SiteOf(q.Offer.Site);
        var destination = sys.SiteOf(q.Offer.Destination);
        if (origin is null || destination is null) return;
        var platoon = Find(world, q, origin);
        if (platoon is null || platoon.Dead)
        {
            if (platoon is null)
            {
                // Lost to a reload, not to a fight: it assembles again (and if it can't, nothing is held against you).
                if (Assemble(world, origin, q) is not null) world.Post($"The caravan for {destination.TownName} assembles again outside {origin.TownName}.");
                return;
            }
            Lost(world, q, platoon);
            return;
        }
        q.Platoon = platoon.Id;
        if (Spawned.SquadOf(world, platoon) is not { } squad) return;
        var members = squad.Members.Where(id => world.Characters.TryResolveNext(id, out _)).ToList();
        bool Dead(CharacterId id) => !world.Characters.TryResolveNext(id, out int s) || world.Characters.Cold(s) is not { Medical.Dead: false };
        if (members.Count == 0 || members.All(Dead) || squad.Leader is var leader && members.Contains(leader) && Dead(leader)) { Lost(world, q, platoon); return; }
        bool going = moving.GetValueOrDefault(q.Offer.Id);
        var at = platoon.Position;
        if (Spawned.PlayerDistance(world, at) <= FollowRadius)
        {
            // Never while one of them fights (it would walk off from its own defence); once the fight is over it goes on at once.
            bool fighting = members.Any(id => world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s) is { InCombat: true });
            bool stuck = going && !fighting && ordered.TryGetValue(q.Offer.Id, out var last) && world.Tick - last.Tick >= ResendTicks
                && Vector2.Distance(at, last.At) < StuckUnits;
            if (!going || stuck)
            {
                world.Defer(new MoveOrder(members, new Vector3(destination.Position.X, destination.Position.Y, destination.Position.Z)) { Tick = world.Tick + 1 });
                if (stuck && resent.Add(q.Offer.Id)) GuildQuestsMod.Log($"caravan for {destination.TownName}: stopped on the road, sent on again");
                going = true;
                ordered[q.Offer.Id] = (world.Tick, at);
            }
            else if (ordered.TryGetValue(q.Offer.Id, out var was) && Vector2.Distance(at, was.At) >= StuckUnits) ordered[q.Offer.Id] = (world.Tick, at);
            if (Vector2.Distance(at, new(destination.Position.X, destination.Position.Z)) <= ArrivedRadius)
            {
                q.Progress = 1;
                world.Post($"The caravan arrived at {destination.TownName}. Hand in the escort at any guild board.");
                moving.Remove(q.Offer.Id);
                return;
            }
        }
        else if (going)
        {
            world.Defer(new StopCommand(members) { Tick = world.Tick + 1 });
            going = false;
            ordered.Remove(q.Offer.Id);
        }
        moving[q.Offer.Id] = going;
    }

    void Lost(World world, Quest q, Platoon? platoon)
    {
        sys.Fail(world, q, Penalties.CaravanLost, Words.CaravanLost(q.Offer, Penalties.CaravanLost));
        if (platoon is not null && Spawned.Unseen(world, platoon)) Spawned.Remove(world, sys.Population, platoon);
    }

    public string? Describe(World world)
    {
        var q = sys.State.Quests.FirstOrDefault(x => x.Offer.Kind == QuestKind.Escort);
        if (q is null) return null;
        var p = q.Platoon >= 0 ? world.Platoons.Find(q.Platoon) : null;
        return $"caravan to {q.Offer.TargetName}: {(q.Done ? "arrived" : p is null ? "not found" : p.State != PlatoonState.Loaded ? "waiting out of sight" : moving.GetValueOrDefault(q.Offer.Id) ? "on the move" : "waiting for you")}";
    }
}
