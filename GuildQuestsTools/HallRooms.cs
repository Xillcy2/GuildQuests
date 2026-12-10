using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using GuildQuests.Core;

namespace GuildQuestsTools;

/// <summary>
/// Where each guild hall starts (2026-11-07): a base-game room of its house shape (base game only, so every player gets the same hall). A room can be
/// a start when it is lived in (at least one lamp, no smashed furniture: the base game's wrecked versions of a house, "Trashed", "Ruin", have neither
/// lamps nor whole furniture), has a counter spot for the receptionist (a shopkeeper node), at least two posts for the staff (guard or general nodes)
/// and no prisoner cage; the richest room (most furniture) comes first, then by name. The theme comes from the faction that rules the town the BASE GAME puts
/// the house in (<see cref="HallPlans.ThemeOf"/>), so a town mod never changes a vanilla player's hall.
/// </summary>
sealed class HallRooms(GameData vanilla)
{
    /// <summary>BUILDING <c>node type</c>: 0 shopkeeper, 1 general, 2 guard post (TownBuildings.cs).</summary>
    const int NodeShopkeeper = 0, NodeGeneral = 1, NodeGuardPost = 2;

    /// <summary>The rooms of <paramref name="shape"/> (a vanilla house record) a hall can start from, richest first.</summary>
    public IReadOnlyList<string> Of(GameRecord shape)
    {
        var rooms = new List<(string Name, int Furniture)>();
        foreach (string name in vanilla.Layouts.Names(shape, exterior: false).Distinct(StringComparer.Ordinal))
        {
            var layout = vanilla.Layouts.Find(shape, name, exterior: false);
            if (layout is null) continue;
            var pieces = layout.Instances.Values.Where(i => !i.IsCleared).Select(i => vanilla.Db.Find(i.Target)).OfType<GameRecord>()
                .Where(r => r.Type == RecordTypes.BUILDING).ToList();
            int counters = pieces.Count(r => r.GetBool("is node") && r.GetInt("node type") == NodeShopkeeper);
            int posts = pieces.Count(r => r.GetBool("is node") && r.GetInt("node type") is NodeGeneral or NodeGuardPost);
            bool cage = pieces.Any(r => FunctionOf(r) == TownBuildings.CageFunction);
            bool lit = pieces.Any(HasLight), smashed = pieces.Any(r => r.GetString("building category") == "smashed");
            if (counters >= 1 && posts >= 2 && !cage && lit && !smashed) rooms.Add((name, pieces.Count(r => !r.GetBool("is node"))));
        }
        return [.. rooms.OrderByDescending(r => r.Furniture).ThenBy(r => r.Name, StringComparer.Ordinal).Select(r => r.Name)];
    }

    /// <summary>A lamp: a LIGHT on the furniture record or on one of its parts (where the game finds lights, WorldObjectLayout.cs:377-392).</summary>
    public bool HasLight(GameRecord furniture) =>
        furniture.Instances.Values.Concat(furniture.GetReferences("parts").Select(p => vanilla.Db.Find(p.TargetStringId)).OfType<GameRecord>().SelectMany(p => p.Instances.Values))
            .Any(i => !i.IsCleared && vanilla.Db.Find(i.Target)?.Type == RecordTypes.LIGHT);

    /// <summary>A furniture record's BUILDING_FUNCTIONALITY <c>function</c>, or -1.</summary>
    public int FunctionOf(GameRecord furniture) =>
        furniture.GetReferences("functionality").Select(f => vanilla.Db.Find(f.TargetStringId)).OfType<GameRecord>().Select(f => f.GetInt("function", -1))
            .DefaultIfEmpty(-1).First();

    /// <summary>The theme of a hall at (x, z): the faction ruling the town the base game puts the house in.</summary>
    public static HallTheme ThemeAt(GameData vanilla, Membership vanillaMembers, double x, double z, GameRecord shape)
    {
        var town = vanillaMembers.Of(x, z, shape);
        string? faction = town is null ? null : vanilla.Db.Find(town.Id)?.GetReferences("faction").Select(f => f.TargetStringId).FirstOrDefault();
        return HallPlans.ThemeOf(faction);
    }
}
