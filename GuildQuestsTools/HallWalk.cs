using System.Numerics;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif
using GuildQuests;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// Whether people can still walk to everything that matters in a guild hall (2026-11-07): the generated house's interior walking mesh, built by the
/// engine's own pipeline from the generated files (furniture cuts it as in the game), must reach from the door the counter spot, every guard and
/// general post, and the front of the quest board. Reached = a kept polygon (the engine keeps what its door seeds reach) within reach of the spot at
/// its height. Run by the generator after it writes the data, and again by the "halls" check.
/// </summary>
sealed class HallWalk
{
    /// <summary>World units: a spot is reached when a kept polygon lies this close to it (a post stands on open floor); the board from any point this far in front.</summary>
    const float SpotReach = 8, BoardFront = 16, HeightTolerance = 15;
    readonly GameData g;
    readonly ZoneGeometryGatherer gatherer;
    readonly NavBuildSettings settings = new();

    public HallWalk(GameData g)
    {
        this.g = g;
        gatherer = new ZoneGeometryGatherer(g.Install, g.Db, g.World, new CollisionCache(g.Install), new NavRuntimeBuildings());
    }

    /// <summary>The result for one hall: the spots tested and those nobody can reach ("guard post at (x, z)").</summary>
    public sealed record Result(int Site, int Spots, List<string> Cut)
    {
        public bool Ok => Cut.Count == 0;
    }

    /// <summary>Dev aid: a floor of one hall as text, one character per metre and a half (# walkable, . not), x down the page from the door, z across.</summary>
    public IEnumerable<string> Map(int site, float floor)
    {
        var placement = g.World.Buildings().First(b => b.InstanceId == Sites.InstanceOf(site));
        var interior = gatherer.InteriorSites(placement.Zone).First(s => s.Placement.Key == placement.Key);
        var geometry = gatherer.GatherInterior(interior, NavMeshPipeline.InteriorTileStep * settings.CellSize, agentHeight: settings.AgentHeight)!;
        var mesh = ZoneNavMeshBuilder.Build(geometry, NavMeshPipeline.InteriorSettings(settings, geometry), out _);
        var turn = placement.Rotation;
        for (float x = 178; x >= -224; x -= 11)
        {
            var line = new System.Text.StringBuilder($"{x,5:0} ");
            for (float v = -245; v <= 245; v += 7)
            {
                var at = interior.Position + Vector3.Transform(new Vector3(x, floor, v - 65), turn);
                int p = mesh.Nearest(at.X, at.Y, at.Z, 3, out _);
                line.Append(p >= 0 && Math.Abs(mesh.Centre(p).Y - at.Y) <= HeightTolerance ? '#' : '.');
            }
            yield return line.ToString();
        }
    }

    public Result Test(int site)
    {
        var placement = g.World.Buildings().FirstOrDefault(b => b.InstanceId == Sites.InstanceOf(site));
        if (placement is null) return new Result(site, 0, ["the house is not placed"]);
        var interior = gatherer.InteriorSites(placement.Zone).FirstOrDefault(s => s.Placement.Key == placement.Key);
        if (interior is null) return new Result(site, 0, ["the house has no interior the engine builds"]);
        var geometry = gatherer.GatherInterior(interior, NavMeshPipeline.InteriorTileStep * settings.CellSize, agentHeight: settings.AgentHeight);
        if (geometry is null) return new Result(site, 0, ["the interior has no walking mesh"]);
        var mesh = ZoneNavMeshBuilder.Build(geometry, NavMeshPipeline.InteriorSettings(settings, geometry), out _);

        bool Reached(Vector3 at, float reach)
        {
            int p = mesh.Nearest(at.X, at.Y, at.Z, reach, out _);
            return p >= 0 && Math.Abs(mesh.Centre(p).Y - at.Y) <= HeightTolerance;
        }

        int spots = 0;
        var cut = new List<string>();
        foreach (var (item, at, rotation) in gatherer.LayoutObjects(interior.Placement, interior.Record, interior.Position, interior.Destroyed))
        {
            string where = $"({at.X - interior.Position.X:0}, {at.Z - interior.Position.Z:0})";
            if (item.Building.GetBool("is node") && item.Building.GetInt("node type") is 0 or 1 or 2)
            {
                spots++;
                if (!Reached(at, SpotReach)) cut.Add($"{(item.Building.GetInt("node type") switch { 0 => "counter spot", 1 => "general post", _ => "guard post" })} at {where}");
            }
            else if (Ids.IsQuestBoard(item.Building.StringId))
            {
                spots++;
                bool front = Enumerable.Range(0, 8).Select(k => at + new Vector3(MathF.Cos(k * MathF.PI / 4), 0, MathF.Sin(k * MathF.PI / 4)) * BoardFront).Any(p => Reached(p, 6));
                if (!front) cut.Add($"quest board at {where}");
            }
        }
        return new Result(site, spots, cut);
    }
}
