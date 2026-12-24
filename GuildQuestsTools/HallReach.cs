using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using GuildQuests;
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// "hall-reach &lt;package&gt; [--site=n]" (0.8.1): whether people in the town can walk to a hall, and from it to its trial. Unlike trial-walk, which starts
/// where the mod's own spot search puts people (at Sho-Battai that search stood on the hall's own basement floor), every walk here starts on the bare
/// terrain round the hall (nothing walkable over or under it), 40 to 110 m out. Also: how the terrain lies under the hall's floor.
/// </summary>
sealed partial class TrialWalk
{
    public static int Reach(string outDir, string[] args)
    {
        var g = GameData.Load(Path.Combine(outDir, Ids.File));
        g.World.PlaceOnGround(g.Terrain.BuildingGroundAt);
        var tw = current = new TrialWalk(g);
        var floors = TrialFloorSpots.Parse(File.ReadAllText(Path.Combine(outDir, TrialFloorSpots.File)), out _);
        int only = args.FirstOrDefault(a => a.StartsWith("--site=", StringComparison.Ordinal)) is { } os ? int.Parse(os[7..]) - 1 : -1, bad = 0;
        foreach (var (site, floor) in floors.OrderBy(kv => kv.Key))
        {
            if (only >= 0 && site != only) continue;
            var placement = g.World.Buildings().First(b => b.InstanceId == Sites.InstanceOf(site));
            var house = placement.Position with { Y = placement.WorldY ?? g.Terrain.BuildingGroundAt(placement.Position.X, placement.Position.Z) };
            float yaw = TownBuildings.YawOf(placement.Rotation);
            Vector3 W(Vector3 l) => TrialFloorSpots.ToWorld(l, house, yaw);
            var nav = tw.Walkability(new Vector2(house.X, house.Z));
            var (door, away) = TrialFloorSpots.Door(floor, house, yaw);
            // terrain against the hall's floor over its ground plan
            float lo = float.MaxValue, hi = float.MinValue;
            for (int x = -130; x <= 130; x += 20) for (int z = -170; z <= 130; z += 20) { var p = W(new(x, 0, z)); float t = nav.TerrainHeight(p.X, p.Z) - house.Y; lo = Math.Min(lo, t); hi = Math.Max(hi, t); }
            var targets = new (string, Vector3)[] { ("stair foot", W(floor.StairFoot)), ("officiant", W(floor.Officiant)), ("examiner spot", W(floor.ExaminerSpots[0])) };
            int starts = 0; var reached = new int[targets.Length];
            for (int a = 0; a < 360; a += 30)
                foreach (float r in new[] { 400f, 750f, 1100f })
                {
                    float rad = a * MathF.PI / 180; var q = new Vector2(house.X + r * MathF.Sin(rad), house.Z + r * MathF.Cos(rad));
                    float t = nav.TerrainHeight(q.X, q.Y);
                    if (!nav.TryStand(q.X, q.Y, t, out float y) || MathF.Abs(y - t) > 3 || nav.GroundHeight(q.X, q.Y) > t + 3) continue;
                    starts++;
                    for (int k = 0; k < targets.Length; k++) if (Whole(nav, new(q.X, y, q.Y), targets[k].Item2) is null) reached[k]++;
                }
            string spots = string.Join(" ", new[] { 70f, 25f, 18f }.Select(m => DoorApproach.Spot(nav, door, away, m, house.Y) is { } s
                ? $"{m:0}m:({s.X:0},{s.Y:0}) at {nav.GroundHeight(s.X, s.Y) - house.Y:0} terrain {nav.TerrainHeight(s.X, s.Y) - house.Y:0}" : $"{m:0}m:none"));
            // What the mod's own walk-ins do in play: made on the highest surface at their spot, then sent to the trial floor.
            var stuck = new[] { 70f, 25f }.Where(m => DoorApproach.Spot(nav, door, away, m, house.Y) is not { } s || DoorApproach.Buried(nav, s.X, s.Y, nav.GroundHeight(s.X, s.Y), house.Y)
                || targets.Any(t => Whole(nav, DoorApproach.Ground(nav, s), t.Item2) is not null)).ToList();
            if (stuck.Count > 0) spots = $"STUCK walk-ins {string.Join(", ", stuck)} m; " + spots;
            bool ok = stuck.Count == 0 && reached.All(n => n * 2 >= starts && n > 0);
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} hall {site + 1,2} {SiteTable.Sites[site].Town,-16} from {starts} street spots: "
                + $"{string.Join(", ", targets.Select((t, k) => $"{t.Item1} {reached[k]}"))}; terrain under the hall {lo:0}..{hi:0}, at the door {nav.TerrainHeight(door.X, door.Z) - house.Y:0}; {spots}");
        }
        return bad == 0 ? 0 : 1;
    }
}
