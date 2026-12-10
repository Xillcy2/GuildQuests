using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;

namespace GuildQuests.Game;

/// <summary>
/// A guild house found in the live world (design §3): its site number (fixed by the generator: the placement's instance id "90NN-GuildQuests-INGAME"), the town
/// it belongs to (the game's own town membership by position), and the placed building with its nodes.
/// </summary>
public sealed record GuildSite(int Index, int Town, string TownName, string TownRecord, TownBuilding House)
{
    public Vector3 Position => House.Position;
    /// <summary>The placement's run-time key, "zone x.zone y:instance id" (BuildingKey).</summary>
    public string Key => House.Key;
}

/// <summary>Finds the guild houses at the world's first tick (ctx.Population.Sites[i].Buildings, API §2/§13). A missing house disables only its guild.</summary>
static class Sites
{
    /// <summary>Site n (0..19) is placed as instance "&lt;9001 + n&gt;-GuildQuests-INGAME" (the game's own id shape: number, container, INGAME).</summary>
    internal const int FirstInstance = 9001, Count = 20;
    internal const string InstanceSuffix = "-GuildQuests-INGAME";

    internal static string InstanceOf(int site) => $"{FirstInstance + site}{InstanceSuffix}";

    /// <summary>
    /// The outside decoration of site n (2026-11-07), free-standing in its zone file: <paramref name="k"/> 0 the GUILD sign, 1 and 2 the banners, as
    /// "&lt;9101 + 100k + n&gt;-GuildQuests-INGAME" (never a site number: <see cref="NumberOf"/> reads only 9001..9020).
    /// </summary>
    internal static string OutsideInstanceOf(int site, int k) => $"{FirstInstance + 100 * (k + 1) + site}{InstanceSuffix}";

    /// <summary>The site number of a placement's instance id ("9007-GuildQuests-INGAME" -> 6), or -1 for another building.</summary>
    internal static int NumberOf(string instanceId) =>
        instanceId.EndsWith(InstanceSuffix, StringComparison.Ordinal) && int.TryParse(instanceId.AsSpan(0, instanceId.Length - InstanceSuffix.Length), out int n)
            && n >= FirstInstance && n < FirstInstance + Count ? n - FirstInstance : -1;

    internal static List<GuildSite> Find(World world, PopulationData data, Action<string> log)
    {
        var found = new SortedDictionary<int, GuildSite>();
        foreach (var site in data.Sites)
            foreach (var b in site.Buildings)
            {
                if (!Ids.IsHouse(b.BuildingId)) continue;
                int n = NumberOf(b.InstanceId);
                if (n < 0) continue;
                if (!found.TryAdd(n, new GuildSite(n, site.Index, DisplayName(data, site, b), site.Record.Id, b)))
                    log($"guild site {n + 1} is placed twice; keeping the one in {found[n].TownName}");
            }
        var missing = Enumerable.Range(0, Count).Where(i => !found.ContainsKey(i)).Select(i => (i + 1).ToString()).ToList();
        if (missing.Count > 0) log($"guild sites not in the world (another mod removed them, or the generator dropped them): {string.Join(", ", missing)}");
        // A list indexed by site number; missing numbers are left out (their guild is off), so look sites up by Index, not by position in the list.
        return [.. found.Values];
    }

    /// <summary>
    /// The town a guild is named after: the town the game put the house in; when that is a nest marker (another mod's mission marker can claim a house
    /// just outside a town: Meitou's 1 km fallback takes any type), the nearest real town within 2 km.
    /// </summary>
    static string DisplayName(PopulationData data, TownSite site, TownBuilding b)
    {
        if (site.Town.Type is not (TownType.NestMarker or TownType.Null)) return site.Town.Name;
        var at = new Vector2(b.Position.X, b.Position.Z);
        return data.Sites.Where(s => s.Town.Type is not (TownType.NestMarker or TownType.Null or TownType.Nest))
            .Select(s => (s.Town.Name, d: Vector2.Distance(at, new(s.Position.X, s.Position.Z)))).Where(x => x.d <= 20000)
            .OrderBy(x => x.d).Select(x => x.Name).FirstOrDefault() ?? site.Town.Name;
    }
}
