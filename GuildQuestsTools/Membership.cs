using System.Numerics;
using System.Reflection;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;

namespace GuildQuestsTools;

/// <summary>
/// Which town a building at a spot belongs to, by Meitou's own rule (the private <c>TownBuildings.MemberOf</c>, called by reflection so the answer is
/// exactly the game's): the nearest town whose radius holds it, nest markers left out; else, for a house with an interior, the nearest town of any
/// type within 1 km (nest markers included, which is how a mission marker can claim a house just outside a town).
/// </summary>
sealed class Membership
{
    static readonly MethodInfo MemberOf = typeof(TownBuildings).Assembly.GetTypes().Select(t => t.GetMethod("MemberOf", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, [typeof(List<(TownPlacement, TownData)>), typeof(Vector3), typeof(GameRecord)])).FirstOrDefault(m => m is not null)
        ?? throw new MissingMethodException("TownBuildings.MemberOf not found: this game version is not supported by the generator");
    readonly List<(TownPlacement Placement, TownData Town)> towns;

    public Membership(GameData g) => towns = [.. g.World.Towns().Select(t => (t, rec: g.Db.Find(t.TownId)))
        .Where(x => x.rec is { Type: RecordTypes.TOWN }).Select(x => (x.t, TownData.From(x.rec!)))];

    public TownData? Of(double x, double z, GameRecord house) =>
        MemberOf.Invoke(null, [towns, new Vector3((float)x, 0, (float)z), house]) is TownPlacement p ? towns.First(t => ReferenceEquals(t.Placement, p)).Town : null;

    /// <summary>
    /// The town a house at (x, z) is named after, as the mod names it in game (Sites.DisplayName): the town the game puts it in, unless that is a nest
    /// marker or nothing, then the nearest real town within 2 km; else <paramref name="fallback"/>.
    /// </summary>
    public string DisplayName(double x, double z, GameRecord house, string fallback)
    {
        static bool Real(TownType t) => t is not (TownType.NestMarker or TownType.Null or TownType.Nest);
        if (Of(x, z, house) is { } own && Real(own.Type)) return own.Name;
        var at = new Vector2((float)x, (float)z);
        return towns.Where(t => Real(t.Town.Type)).Select(t => (t.Town.Name, d: Vector2.Distance(at, new Vector2(t.Placement.Position.X, t.Placement.Position.Z))))
            .Where(t => t.d <= 20000).OrderBy(t => t.d).Select(t => t.Name).FirstOrDefault() ?? fallback;
    }

    /// <summary>The placed town of this name nearest to (x, z), or null.</summary>
    public (TownData Town, Vector2 At)? Named(string name, double x, double z) =>
        towns.Where(t => t.Town.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.Town, At: new Vector2(t.Placement.Position.X, t.Placement.Position.Z)))
            .OrderBy(t => Vector2.Distance(t.At, new Vector2((float)x, (float)z))).Cast<(TownData, Vector2)?>().FirstOrDefault();
}
