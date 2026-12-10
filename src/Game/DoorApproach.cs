using System.Numerics;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// Where the mod puts people who come to a guild house from outside and walk in (the trial examiners, the stair warden and officiant, an escort's
/// caravan), 2026-11-10. The spot is found by walking out of the house's main door on the ground the door opens onto, half a metre at a time, with
/// the game's own step test (<see cref="IWalkability.TryStand"/> from the height of the step before): the farthest point up to the asked distance
/// where the ground has gone on unbroken, so the walk back to the door exists. The spot must also have nothing walkable over it: the game makes a
/// loading squad's people on the HIGHEST walkable surface at their spot (PopulationSystem.SpawnSquad, GroundHeight(x, z)), so a spot under a wall top,
/// a roof or a walkway would put them up there.
/// </summary>
/// <remarks>
/// Before, the spot was a point 70 m out (examiners), 25 m out (staff) or 18 m in front of the house (caravan), moved to the nearest walkable X/Z by the
/// game's <see cref="WalkableSpots.Nearest"/>, which reads no height. Real run d3 (2026-11-09, Mongrel): the examiners were made on top of the town
/// wall, 12 m over the street, walked to its end, and stood there until the fight was called off. Replayed offline on the game's own walking mesh with
/// GuildQuestsTools trial-walk.
/// </remarks>
static class DoorApproach
{
    /// <summary>Spacing of the steps out of the door (world units, 10 = 1 m): narrower than the gap a fence leaves in the walking mesh.</summary>
    internal const float Step = 5;

    /// <summary>How far over the walked ground the highest walkable surface at a spot may be (world units) and the spot still count as open ground: a
    /// step's own rise (the game's stand limits are 12).</summary>
    internal const float Stacked = 12;

    /// <summary>The directions tried, in degrees from the door's way out: straight out first, then turned to either side.</summary>
    static readonly float[] Turns = [0, 20, -20, 40, -40, 60, -60, 80, -80];

    /// <summary>
    /// The spot outside <paramref name="site"/>'s main door (its trial floor's door data; without it, the house's front) at most
    /// <paramref name="metres"/> out, as described on the class; null when not even the door's own ground is open (or the door is off the ground).
    /// </summary>
    internal static Vector2? Outside(IWalkability walk, GuildSite site, TrialFloor? floor, float metres)
    {
        var (door, away) = floor is not null ? TrialFloorSpots.Door(floor, site.Position, site.House.Yaw)
            : (site.Position, new Vector2(MathF.Sin(site.House.Yaw), MathF.Cos(site.House.Yaw)));
        return Spot(walk, door, away, metres);
    }

    /// <summary>
    /// The farthest open-ground point out of the door at <paramref name="door"/> (world; its Y the door's ground) along <paramref name="away"/> or a
    /// direction turned from it, at most <paramref name="metres"/> away; the door's own point when no step out is open; null when that is not open
    /// either.
    /// </summary>
    internal static Vector2? Spot(IWalkability walk, Vector3 door, Vector2 away, float metres)
    {
        if (away.LengthSquared() < 1e-6f) away = Vector2.UnitY;
        away = Vector2.Normalize(away);
        var start = new Vector2(door.X, door.Z);
        if (!walk.TryStand(start.X, start.Y, door.Y, out float startY)) return null;
        Vector2? best = Open(walk, start, startY) ? start : null;
        float bestDistance = 0, reach = metres * 10;
        foreach (float turn in Turns)
        {
            float a = turn * MathF.PI / 180, c = MathF.Cos(a), s = MathF.Sin(a);
            var dir = new Vector2(away.X * c - away.Y * s, away.X * s + away.Y * c);
            float y = startY;
            for (float d = Step; d <= reach + 0.01f; d += Step)
            {
                var p = start + dir * d;
                // The walker's own step: a surface no more than the game's stand limits above or below the last step (a wall, a cliff or a drop
                // ends the walk out; a wall top or a roof over the street is not stepped onto).
                if (!walk.TryStand(p.X, p.Y, y, out float next)) break;
                y = next;
                if (d > bestDistance + Step / 2 && Open(walk, p, y)) (best, bestDistance) = (p, d);
            }
            if (bestDistance >= reach - Step / 2) break;
        }
        return best;
    }

    /// <summary>Whether a squad made at <paramref name="p"/> stands on the ground at <paramref name="y"/>: the highest walkable surface there is that ground.</summary>
    static bool Open(IWalkability walk, Vector2 p, float y) => walk.GroundHeight(p.X, p.Y) <= y + Stacked;

    /// <summary>A walking goal at a spot <see cref="Outside"/> gave: its ground (the highest surface there, which is the ground by construction).</summary>
    internal static Vector3 Ground(IWalkability walk, Vector2 spot) => new(spot.X, walk.GroundHeight(spot.X, spot.Y), spot.Y);
}
