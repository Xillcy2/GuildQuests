using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// The stair warden's rule (0.5): a character of yours on a guild's trial floor (or above it) who is not one of that guild's cleared fighters is told
/// once per climb and walked back to the foot of the stairs, again each slow step while they stay up. Never a relation change, a crime or a fight;
/// strangers, townsfolk and staff are not touched; a carried character moves with its carrier. Off with the StairGuard setting or with trials off.
/// 0.6: whoever was up when their guild's clearance ended (the fight's own fighters) is left alone until they come down (<see cref="StairExcuses"/>).
/// </summary>
sealed class StairGate
{
    readonly HashSet<CharacterId> told = [];
    /// <summary>0.6: people up there when their guild's clearance ended, or when the game was loaded: never turned back until they come down.</summary>
    readonly StairExcuses excuses = new();
    internal int TurnedBack { get; private set; }
    internal int ExcusedCount => excuses.Count;

    /// <summary>
    /// Runs after the fighters were updated for this step (FloorTrialPart): while cleared and no fight runs, the first three up are fighters, so the
    /// fourth is turned back; once the fight runs, only the fighters may be up.
    /// </summary>
    internal void Step(World world, GuildState state, IReadOnlyList<GuildSite> sites, Func<int, TrialFloor?> floorOf, Tuning t, bool fightRunning)
    {
        if (!t.StairGuard || !t.Trials) { told.Clear(); return; }
        var up = new HashSet<CharacterId>();
        var table = world.Characters;
        // Who of yours is up on which trial floor now (one guild each: the first whose house holds them).
        var onFloors = new List<(int Slot, GuildSite Site, TrialFloor Floor)>();
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true, Animal: null } c || c.Medical is { Dead: true } || !c.CarriedBy.IsNone) continue;
            foreach (var site in sites)
                if (floorOf(site.Index) is { } floor && FloorTrialPart.InHouseAbove(world, i, site, floor, floor.GateHeight, sightOnly: true))
                {
                    onFloors.Add((i, site, floor));
                    break;
                }
        }
        excuses.Step(state.ClearedSite, [.. onFloors.Select(x => (FloorTrialPart.Key(table.IdOf(x.Slot)), x.Site.Index))]);
        foreach (var (i, site, floor) in onFloors)
        {
            var id = table.IdOf(i);
            // A fighter out of the running fight (knocked out, benched by the fight rules) was let up too: never told "Not you" lying on the floor.
            if (excuses.Excused(FloorTrialPart.Key(id)) || FightRules.Benched.Contains(id)) continue;
            bool cleared = state.ClearedSite == site.Index;
            bool allowed = cleared && (state.Fighters.Contains(FloorTrialPart.Key(id)) || state.Fighters.Count < FloorRules.FightersPerSide && !fightRunning);
            if (allowed) continue;
            up.Add(id);
            if (told.Add(id))
            {
                world.Post(Words.TurnedBack(site.TownName));
                TurnedBack++;
            }
            var foot = TrialStaffPart.World(site, floor.StairFoot);
            world.Defer(new MoveOrder([id], foot) { Tick = world.Tick + 1 });
        }
        told.IntersectWith(up);       // one message per climb: forgotten once they are down
    }
}
