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
        return Spot(walk, door, away, metres, site.Position.Y);
    }

    /// <summary>
    /// <see cref="SpotStraight"/>, and where that finds nothing (0.7.8) <see cref="SpotAround"/>: a hall whose door opens onto a ledge or stair above
    /// sloping ground (Clownsteady: the door's recorded ground is the terrain, 4.6 m under the hall's own landing, and every straight walk out falls
    /// off it), so its examiners, stair staff and caravans were never brought in. <paramref name="houseY"/>: the height the house stands at (NaN: no
    /// fallback).
    /// </summary>
    internal static Vector2? Spot(IWalkability walk, Vector3 door, Vector2 away, float metres, float houseY = float.NaN) =>
        SpotStraight(walk, door, away, metres, houseY) ?? (float.IsFinite(houseY) ? SpotAround(walk, door, away, metres, houseY) : null);

    /// <summary>
    /// 0.8.1: a surface that is the hall's own basement floor, not the street: deep under the hall's floor and not on the terrain. The basement reaches
    /// past the front door, so on a slope the walks out of the door ran along it and the examiners were made in a corner of it nobody can leave
    /// (Clownsteady: "the examiners couldn't reach the floor"; also Sho-Battai and Black Scratch).
    /// </summary>
    internal static bool Buried(IWalkability walk, float x, float z, float y, float houseY) =>
        float.IsFinite(houseY) && y < houseY - BasementDepth && MathF.Abs(y - walk.TerrainHeight(x, z)) > 3;

    /// <summary>Less than the basement floor's depth under the hall's floor (58 units), more than any step or landing of it.</summary>
    const float BasementDepth = 40;

    /// <summary><see cref="IWalkability.TryStand"/>, never onto the hall's own basement floor (<see cref="Buried"/>).</summary>
    static bool Stand(IWalkability walk, float x, float z, float nearY, float houseY, out float y) =>
        walk.TryStand(x, z, nearY, out y) && !Buried(walk, x, z, y, houseY);

    /// <summary>Grid step of <see cref="SpotAround"/> (1 m) and the most points it visits.</summary>
    const float AroundStep = 10;
    const int AroundLimit = 40000;

    /// <summary>
    /// Answers of <see cref="SpotAround"/> per walkable world (a new world, a test's fake one, has its own) by door, house height and distance: it
    /// visits up to <see cref="AroundLimit"/> points and the mod asks every slow step. An answer is kept only when every point it looked at was loaded.
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IWalkability, System.Collections.Concurrent.ConcurrentDictionary<(int, int, int, int), Vector2?>> around = new();

    /// <summary>
    /// The fallback spot out of a door the straight walks cannot leave: the walkable surface at the door between its recorded height and the house's
    /// floor (the hall's own step or landing), then a spread over the ground from there on a 1 m grid (four neighbours) with the walker's step test
    /// (<see cref="IWalkability.TryStand"/> from the height of the neighbour it came from), so the way back to the door exists, around a corner or
    /// down a stair too. The answer is the open-ground point (<see cref="Open"/>, nothing walkable over it) farthest from the door within
    /// <paramref name="metres"/>, ties toward the door's way out; null when none. Uses only the step test and the surface heights (safe in the
    /// game's steps; the path search is not). Kept per door and distance once the ground there is loaded.
    /// </summary>
    internal static Vector2? SpotAround(IWalkability walk, Vector3 door, Vector2 away, float metres, float houseY)
    {
        var key = ((int)MathF.Round(door.X), (int)MathF.Round(door.Z), (int)MathF.Round(houseY), (int)MathF.Round(metres));
        var kept = around.GetValue(walk, _ => new());
        if (kept.TryGetValue(key, out var known)) return known;
        if (walk.AwaitsMesh(door.X, door.Z)) return null;
        bool loading = false;
        // The door's own standing height: the first walkable surface from the recorded ground up to a little over the house's floor.
        float? standY = null;
        for (float y = door.Y; y <= houseY + 20 && standY is null; y += 5)
            if (Stand(walk, door.X, door.Z, y, houseY, out float s) && MathF.Abs(s - y) <= Stacked) standY = s;
        Vector2? best = null;
        if (standY is { } startY)
        {
            if (away.LengthSquared() < 1e-6f) away = Vector2.UnitY;
            away = Vector2.Normalize(away);
            var origin = new Vector2(door.X, door.Z);
            int reach = (int)MathF.Ceiling(metres * 10 / AroundStep);
            var seen = new Dictionary<(int, int), float> { [(0, 0)] = startY };
            var queue = new Queue<(int I, int J)>();
            queue.Enqueue((0, 0));
            float bestScore = float.NegativeInfinity;
            // Four neighbours: a step never cuts a corner through a wall's end, and each costs one step test.
            (int, int)[] near = [(1, 0), (-1, 0), (0, 1), (0, -1)];
            while (queue.Count > 0 && seen.Count < AroundLimit)
            {
                var (i, j) = queue.Dequeue();
                float y = seen[(i, j)];
                var p = origin + new Vector2(i, j) * AroundStep;
                float d = Vector2.Distance(p, origin);
                if ((i, j) != (0, 0) && Open(walk, p, y, houseY))
                {
                    // Farthest first; of equal distance (to 0.5 m), the one most in the door's way out.
                    float score = MathF.Round(d / 5) * 5 + Vector2.Dot(Vector2.Normalize(p - origin), away);
                    if (score > bestScore) (best, bestScore) = (p, score);
                }
                foreach (var (di, dj) in near)
                {
                    var n = (i + di, j + dj);
                    if (n.Item1 * n.Item1 + n.Item2 * n.Item2 > reach * reach || seen.ContainsKey(n)) continue;
                    var q = origin + new Vector2(n.Item1, n.Item2) * AroundStep;
                    loading |= walk.AwaitsMesh(q.X, q.Y);
                    if (!Stand(walk, q.X, q.Y, y, houseY, out float ny)) continue;
                    seen[n] = ny;
                    queue.Enqueue(n);
                }
            }
        }
        if (!loading) kept[key] = best;
        return best;
    }

    /// <summary>
    /// The farthest open-ground point out of the door at <paramref name="door"/> (world; its Y the door's ground) along <paramref name="away"/> or a
    /// direction turned from it, at most <paramref name="metres"/> away; the door's own point when no step out is open; null when that is not open
    /// either.
    /// </summary>
    internal static Vector2? SpotStraight(IWalkability walk, Vector3 door, Vector2 away, float metres, float houseY = float.NaN)
    {
        if (away.LengthSquared() < 1e-6f) away = Vector2.UnitY;
        away = Vector2.Normalize(away);
        var start = new Vector2(door.X, door.Z);
        if (!Stand(walk, start.X, start.Y, door.Y, houseY, out float startY)) return null;
        Vector2? best = Open(walk, start, startY, houseY) ? start : null;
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
                if (!Stand(walk, p.X, p.Y, y, houseY, out float next)) break;
                y = next;
                if (d > bestDistance + Step / 2 && Open(walk, p, y, houseY)) (best, bestDistance) = (p, d);
            }
            if (bestDistance >= reach - Step / 2) break;
        }
        return best;
    }

    /// <summary>Whether a squad made at <paramref name="p"/> stands on the ground at <paramref name="y"/>: the highest walkable surface there is that ground, neither over it
    /// (a roof) nor under it (0.8.1, Black Scratch: over a hall's basement the game answers the basement's floor, and made the squad down there).</summary>
    static bool Open(IWalkability walk, Vector2 p, float y, float houseY) =>
        walk.GroundHeight(p.X, p.Y) is var top && MathF.Abs(top - y) <= Stacked && !Buried(walk, p.X, p.Y, top, houseY);

    /// <summary>A walking goal at a spot <see cref="Outside"/> gave: its ground (the highest surface there, which is the ground by construction).</summary>
    internal static Vector3 Ground(IWalkability walk, Vector2 spot) => new(spot.X, walk.GroundHeight(spot.X, spot.Y), spot.Y);
}
