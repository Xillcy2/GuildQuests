using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using GuildQuests;
using GuildQuests.Core;

namespace GuildQuestsTools;

/// <summary>
/// Turns a guild's starting room into its hall (2026-11-07), base-game furniture only:
/// <list type="number">
/// <item>keeps the room's structure: counter, shopkeeper and guard spots (nodes), lamps, walls, stairs, every shop stock container;</item>
/// <item>removes what has no place in a guild hall: farm plots, power, research and crafting benches, cannibal butchery, cages;</item>
/// <item>puts the guild's quest board where a plain shelf or table stood nearest the counter;</item>
/// <item>adds the theme's pieces (<see cref="HallThemes"/>) only at spots where the base game put a piece of the same family, as big or bigger, in a
/// room of the same house shape (inside the same walls, clear of the same doors and stairs), never touching another piece or a standing spot;</item>
/// <item>where that leaves a theme piece short (small houses have little free floor), swaps plain furniture of its family for it, within the old
/// piece's ground (never a stock container, a lamp, a wall or the board);</item>
/// <item>chooses counts and spots with a seed per site, so the hall is the same on every run and different from the others.</item>
/// </list>
/// The walk test (<see cref="HallWalk"/>) then proves the staff can still reach every post, the counter and the board.
/// </summary>
sealed class HallBuilder
{
    /// <summary>World units (10 = 1 m): a piece may be this much bigger than the spot it takes; added pieces stay this far from every other piece; a
    /// standing spot keeps this much room around it; loose-item slots within this reach of a removed piece go with it.</summary>
    public const float Slack = 2, Gap = 3, NodeRoom = 6, SlotReach = 25;
    /// <summary>The statue in the largest rich hall: the Emperor Statue (8.4 m) at this scale, about 2.3 m.</summary>
    public const float StatueScale = 0.27f;
    public const string VanillaStatue = "42325-changes_otto.mod", BoardMesh = @".\data\buildings\furniture\guild_board.mesh";
    const string ShelfBuilding = "3470-otto.mod", TableBuilding = "3472-otto.mod";
    /// <summary>Where the board may go, in order: a shelf, a table, then other plain furniture (never a wall, a stock container or a lamp).</summary>
    static readonly string[][] BoardSpots = [[ShelfBuilding], [TableBuilding], ["664-gamedata.base", "3471-otto.mod", "668-gamedata.base", .. HallThemes.WeaponBoards, "3461-otto.mod"]];
    /// <summary>Furniture functions with no place in a guild hall (TownBuildings.cs): mine 1, research 3, refinery 4, cage 8, crafting 10, corpse disposal 11.</summary>
    static readonly int[] OffFunctions = [1, 3, 4, 8, 10, 11];
    static readonly string[] OffCategories = ["FARMING", "POWER", "TECH", "CRAFTING", "CANNIBAL"];

    readonly GameData vanilla;
    readonly HallRooms rooms;
    readonly Dictionary<string, Box2?> boxes = [];
    readonly Dictionary<string, List<Spot>> spotsByShape = [];

    public HallBuilder(GameData vanilla, HallRooms rooms) { this.vanilla = vanilla; this.rooms = rooms; }

    /// <summary>A place a base-game room of the shape holds a piece: the piece, where, turned how, the object (for its states), the room.</summary>
    sealed record Spot(string Record, Vector3 At, Quaternion Rotation, GameInstance Instance, string Room);

    /// <summary>A piece of a hall: what, where (house space), turned how, the base-game object its states are copied from (its floor, its flags), and why it is there.</summary>
    public sealed record Piece(string Record, Vector3 At, Quaternion Rotation, GameInstance Source, PieceKind Kind);
    public enum PieceKind { Kept, Board, Added, Swapped, Slot }

    /// <summary>A built hall: its pieces, how many the start room lost, what the theme added and swapped in (record: count), its shop stock containers,
    /// posts and signature.</summary>
    public sealed record Hall(int Site, string Room, HallTheme Theme, IReadOnlyList<Piece> Pieces, int Removed, IReadOnlyDictionary<string, int> Added,
        IReadOnlyDictionary<string, int> Swapped, int Stock, int Posts, string Signature);

    GameRecord Rec(string id) => vanilla.Db.Find(id) ?? throw new InvalidDataException($"record {id} is not in the base game");

    /// <summary>A piece's box in its own frame: its collision, else its model's bounds (carpets and lamps have no collision); the statue scaled.</summary>
    public Box2? BoxOf(string record)
    {
        if (boxes.TryGetValue(record, out var known)) return known;
        Box2? box;
        if (record == Ids.GuildStatue)
            box = BoxOf(VanillaStatue) is { } b ? new Box2(b.MinX * StatueScale, b.MaxX * StatueScale, b.MinZ * StatueScale, b.MaxZ * StatueScale, b.MinY * StatueScale, b.MaxY * StatueScale) : null;
        else if (Ids.IsQuestBoard(record))
            box = vanilla.Footprints.PartBounds(BoardMesh) is { } m ? new Box2(m.Min.X, m.Max.X, m.Min.Z, m.Max.Z, m.Min.Y, m.Max.Y) : null;
        else
        {
            var f = vanilla.Footprints.Wait(record) ?? vanilla.Footprints.Plot(record);
            box = f is null ? null : new Box2(f.Bounds.Min.X, f.Bounds.Max.X, f.Bounds.Min.Y, f.Bounds.Max.Y, f.YMin, f.YMax);
        }
        return boxes[record] = box;
    }

    /// <summary>Every furniture placement in the base-game rooms of a house shape (any room: the same walls hold them all).</summary>
    List<Spot> SpotsOf(GameRecord shape)
    {
        if (spotsByShape.TryGetValue(shape.StringId, out var known)) return known;
        var list = new List<Spot>();
        foreach (string room in vanilla.Layouts.Names(shape, exterior: false).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            if (vanilla.Layouts.Find(shape, room, exterior: false) is { } layout)
                foreach (var i in layout.Instances.Values.Where(i => !i.IsCleared).OrderBy(i => i.Id, StringComparer.Ordinal))
                    if (vanilla.Db.Find(i.Target) is { Type: RecordTypes.BUILDING } r && !r.GetBool("is node"))
                        list.Add(new Spot(i.Target, i.Position, i.Rotation, i, room));
        return spotsByShape[shape.StringId] = list;
    }

    bool IsNode(string record, params int[] types) => vanilla.Db.Find(record) is { } r && r.GetBool("is node") && (types.Length == 0 || types.Contains(r.GetInt("node type")));

    /// <summary>A shop stock container (TownBuildings.cs:157): an inventory with cells and function 2, 9 or 13.</summary>
    public bool HoldsStock(string record) => vanilla.Db.Find(record) is { } r && r.GetBool("has inventory")
        && r.GetInt("storage size width", 18) > 0 && r.GetInt("storage size height", 18) > 0
        && rooms.FunctionOf(r) is TownBuildings.ResourceStorageFunction or TownBuildings.ShopFunction or TownBuildings.GeneralStorageFunction;

    /// <summary>Furniture a guild hall does without: an off function or build category; never a node, a stock container or a lamp.</summary>
    bool NotForAGuild(GameRecord r) => !r.GetBool("is node") && !HoldsStock(r.StringId) && !rooms.HasLight(r)
        && (OffFunctions.Contains(rooms.FunctionOf(r)) || OffCategories.Contains(r.GetString("building category")));

    static double YawOf(Quaternion q) => Fcs.YawOf(q);

    /// <summary>
    /// Builds site <paramref name="site"/>'s hall from base-game room <paramref name="room"/>, adding and swapping in at most <paramref name="limit"/>
    /// pieces (the generator lowers it when a hall fails the walk test).
    /// </summary>
    public Hall Build(SiteTable.Site site, string room, HallTheme theme, bool withStatue, int limit = int.MaxValue)
    {
        var shape = Rec(SiteTable.Houses[site.House].Vanilla);
        var layout = vanilla.Layouts.Find(shape, room, exterior: false) ?? throw new InvalidDataException($"room '{room}' of {shape.StringId} is not in the base game");
        var pieces = new List<Piece>();
        var slots = new List<GameInstance>();
        var gone = new List<Vector3>();
        int removed = 0;
        foreach (var it in layout.Instances.Values.Where(i => !i.IsCleared).OrderBy(i => i.Id, StringComparer.Ordinal))
        {
            if (vanilla.Db.Find(it.Target) is not { } r) continue;                                   // a dead object (Snailhouse "General Shop" has one)
            if (r.Type == RecordTypes.ITEM_PLACEMENT_GROUP) { slots.Add(it); continue; }
            if (r.Type != RecordTypes.BUILDING) continue;
            if (NotForAGuild(r)) { removed++; gone.Add(it.Position); continue; }
            pieces.Add(new Piece(it.Target, it.Position, it.Rotation, it, PieceKind.Kept));
        }

        // The board: where a plain shelf or table stood nearest the counter, turned and moved to cover the same ground.
        var counter = pieces.FirstOrDefault(p => IsNode(p.Record, 0))?.At ?? Vector3.Zero;
        var swap = BoardSpots.Select(family => pieces.Where(p => p.Kind == PieceKind.Kept && family.Contains(p.Record)).MinBy(p => Vector3.Distance(p.At, counter)))
            .FirstOrDefault(p => p is not null) ?? throw new InvalidDataException($"room '{room}' of hall {site.Number + 1} has no shelf or table for the board");
        var boardBox = BoxOf(Ids.SiteBoards[site.Number]) ?? throw new InvalidDataException($"{BoardMesh} has no bounds");
        var (boardAt, boardTurn) = Take(boardBox, swap.Record, swap.At, swap.Rotation, slack: 4) ?? (swap.At, Fcs.Yaw(YawOf(swap.Rotation) + 90));
        pieces[pieces.IndexOf(swap)] = new Piece(Ids.SiteBoards[site.Number], boardAt, boardTurn, swap.Source, PieceKind.Board);
        gone.Add(swap.At);
        // Loose-item slots on furniture that went (or became the board) go with it.
        pieces.AddRange(slots.Where(s => gone.All(g => Vector3.Distance(g, s.Position) >= SlotReach)).Select(s => new Piece(s.Target, s.Position, s.Rotation, s, PieceKind.Slot)));

        // What is there: every piece with a box, and room to stand at every standing spot.
        var occupied = new List<HallGeometry.Placed>();
        foreach (var p in pieces.Where(p => p.Kind != PieceKind.Slot))
        {
            if (IsNode(p.Record)) occupied.Add(new HallGeometry.Placed(p.At, 0, new Box2(-NodeRoom, NodeRoom, -NodeRoom, NodeRoom, 0, 18)));
            else if (BoxOf(p.Record) is { } b) occupied.Add(new HallGeometry.Placed(p.At, YawOf(p.Rotation), b));
        }

        var rng = new Random(9173 + site.Number * 104729);
        var added = new Dictionary<string, int>();
        var swaps = new Dictionary<string, int>();
        var recipe = HallThemes.Of(theme).ToList();
        if (withStatue) recipe.Insert(0, new ThemePiece(Ids.GuildStatue, 1, 1, HallThemes.Big));
        var spots = SpotsOf(shape);
        int total = 0;
        foreach (var tp in recipe)
        {
            int want = rng.Next(tp.Min, tp.Max + 1), got = 0;
            if (BoxOf(tp.Record) is not { } box) { added[tp.Record] = 0; continue; }
            var candidates = spots.Where(s => tp.SpotsFrom.Contains(s.Record)).ToList();
            for (int i = candidates.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (candidates[i], candidates[j]) = (candidates[j], candidates[i]); }
            foreach (var s in candidates)
            {
                if (got == want || total >= limit) break;
                if (BoxOf(s.Record) is not { } spotBox || HallGeometry.Fit(box, spotBox, YawOf(s.Rotation), Slack) is not { } fit) continue;
                var at = s.At + Vector3.Transform(new Vector3(fit.Shift.X, 0, fit.Shift.Y), Fcs.Yaw(YawOf(s.Rotation)));
                var placed = new HallGeometry.Placed(at, fit.Yaw, box);
                if (occupied.Any(o => HallGeometry.Overlap(placed, o, Gap))) continue;
                pieces.Add(new Piece(tp.Record, at, Fcs.Yaw(fit.Yaw), s.Instance, PieceKind.Added));
                occupied.Add(placed);
                got++;
                total++;
            }
            added[tp.Record] = got;
            // Short of the count: swap plain furniture of the piece's family for it, within the old piece's ground.
            int swapped = 0;
            var plain = pieces.Select((p, i) => (p, i)).Where(x => x.p.Kind == PieceKind.Kept && tp.SpotsFrom.Contains(x.p.Record) && x.p.Record != tp.Record
                && !HoldsStock(x.p.Record) && !IsNode(x.p.Record) && !rooms.HasLight(Rec(x.p.Record))).ToList();
            for (int i = plain.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (plain[i], plain[j]) = (plain[j], plain[i]); }
            foreach (var (old, index) in plain)
            {
                if (got + swapped >= want || total >= limit) break;
                if (Take(box, old.Record, old.At, old.Rotation, Slack) is not { } pose) continue;
                var placed = new HallGeometry.Placed(pose.At, YawOf(pose.Turn), box);
                var before = BoxOf(old.Record) is { } ob ? new HallGeometry.Placed(old.At, YawOf(old.Rotation), ob) : (HallGeometry.Placed?)null;
                if (occupied.Any(o => !o.Equals(before) && HallGeometry.Overlap(placed, o, 0))) continue;
                pieces[index] = new Piece(tp.Record, pose.At, pose.Turn, old.Source, PieceKind.Swapped);
                if (before is { } b) occupied.Remove(b);
                occupied.Add(placed);
                gone.Add(old.At);
                swapped++;
                total++;
            }
            swaps[tp.Record] = swapped;
        }
        // Loose items on furniture that was swapped go with it.
        pieces.RemoveAll(p => p.Kind == PieceKind.Slot && gone.Any(g => Vector3.Distance(g, p.At) < SlotReach));

        int stock = pieces.Count(p => HoldsStock(p.Record));
        if (stock == 0) throw new InvalidDataException($"hall {site.Number + 1} has no shop stock container (the theme pass never removes one: room '{room}' had none)");
        int posts = pieces.Count(p => IsNode(p.Record, 1, 2));
        return new Hall(site.Number, room, theme, pieces, removed, added, swaps, stock, posts, HallGeometry.Signature(pieces.Select(p => (p.Record, p.At))));
    }

    /// <summary>Where a piece with <paramref name="box"/> goes to take the place of <paramref name="spotRecord"/> at a pose; null when it does not fit.</summary>
    (Vector3 At, Quaternion Turn)? Take(Box2 box, string spotRecord, Vector3 at, Quaternion rotation, float slack)
    {
        if (BoxOf(spotRecord) is not { } spotBox || HallGeometry.Fit(box, spotBox, YawOf(rotation), slack) is not { } fit) return null;
        return (at + Vector3.Transform(new Vector3(fit.Shift.X, 0, fit.Shift.Y), Fcs.Yaw(YawOf(rotation))), Fcs.Yaw(fit.Yaw));
    }
}
