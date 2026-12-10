using GuildQuests.Core;

namespace GuildQuestsTools;

/// <summary>
/// A themed piece a hall adds (2026-11-07): a base-game furniture record, how many (between <paramref name="Min"/> and <paramref name="Max"/>, chosen
/// per hall), and the records whose base-game placements in the same house shape mark where it may stand (<paramref name="SpotsFrom"/>). A piece with
/// a front that must face the room takes only spots of its own model family.
/// </summary>
sealed record ThemePiece(string Record, int Min, int Max, string[] SpotsFrom);

/// <summary>
/// The palette of the five hall themes: base-game furniture only (the vanilla decor catalog, docs/specs/research/decor-catalog.md). Bigger pieces come
/// first so they get the big spots. Spot families group records whose placements stand the same way: the four weapon boards share one model; tables,
/// seats, crates and carpets have no front to get wrong.
/// </summary>
static class HallThemes
{
    // Spot families (base-game record ids).
    internal static readonly string[] WeaponBoards = ["5356-furniture_otto.mod", "660-gamedata.base", "666-gamedata.base", "43907-rebirth.mod"];
    internal static readonly string[] ArmourStands = ["3458-otto.mod"];
    internal static readonly string[] DisplayStands = ["3465-otto.mod"];
    internal static readonly string[] Dummies = ["1896-gamedata.base", "898-gamedata.base", "1893-gamedata.base"];
    internal static readonly string[] Tables = ["3472-otto.mod", "3471-otto.mod", "668-gamedata.base", "52213-Newwworld.mod", "900-gamedata.base", "891-gamedata.base", "892-gamedata.base"];
    internal static readonly string[] Seats = ["3461-otto.mod", "3468-otto.mod", "665-gamedata.base", "16858-nodes_otto1.mod", "5359-furniture_otto.mod"];
    internal static readonly string[] Carpets = ["5357-furniture_otto.mod", "50606-Newwworld.mod"];
    internal static readonly string[] Crates = ["5355-furniture_otto.mod", "5351-furniture_otto.mod", "879-gamedata.base", "5465-new_furniture_otto.mod", "5463-new_furniture_otto.mod",
        "3466-otto.mod", "48468-rebirth.mod", "1459-gamedata.base", "48459-rebirth.mod"];
    internal static readonly string[] Beds = ["3460-otto.mod", "880-gamedata.base", "881-gamedata.base", "16845-nodes_otto1.mod"];
    internal static readonly string[] Thrones = ["56107-Newwworld.mod"];
    internal static readonly string[] CeilingLamps = ["5418-lights_otto.mod", "45551-changes_otto.mod", "46979-Newwworld.mod"];
    internal static readonly string[] FloorTorches = ["5437-new_furniture_otto.mod", "5438-new_furniture_otto.mod", "44905-rebirth.mod"];
    /// <summary>Where a big piece (statue, throne platform) can stand: the room's big tables, beds and benches.</summary>
    internal static readonly string[] Big = [.. Tables, .. Beds, "2086-gamedata.base", "1875-gamedata.base", "56109-Newwworld.mod", "5352-furniture_otto.mod"];

    /// <summary>Every record a theme may add, for the inspect command.</summary>
    internal static IEnumerable<string> AllPieces => Enum.GetValues<HallTheme>().SelectMany(t => Of(t)).Select(p => p.Record).Distinct();

    public static IReadOnlyList<ThemePiece> Of(HallTheme theme) => theme switch
    {
        HallTheme.Trophy =>
        [
            new("96393-Newwworld.mod", 1, 1, Big),                   // Bin of Screamer Heads
            new("2619-Cannibals.mod", 1, 2, [.. Big, .. Crates]),    // Cannibal Trophy
            new("5356-furniture_otto.mod", 2, 3, WeaponBoards),      // Weapon Display Board
            new("1896-gamedata.base", 2, 3, [.. Dummies, .. ArmourStands]),   // Training Dummy MkIII
            new("3461-otto.mod", 1, 2, [.. Seats, .. Tables]),       // Bench
            new("5437-new_furniture_otto.mod", 2, 2, FloorTorches),  // Torch Post
        ],
        HallTheme.Orderly =>
        [
            new("3472-otto.mod", 1, 2, Tables),                      // Table
            new("3461-otto.mod", 2, 4, [.. Seats, .. Tables]),       // Bench
            new("3458-otto.mod", 2, 3, [.. ArmourStands, .. Dummies]),   // Armour Stand
            new("5437-new_furniture_otto.mod", 1, 2, FloorTorches),  // Torch Post
        ],
        HallTheme.Rich =>
        [
            new("56107-Newwworld.mod", 1, 1, Thrones),               // Throne
            new("900-gamedata.base", 1, 1, [.. Tables, .. Big]),     // Round table
            new("5357-furniture_otto.mod", 2, 3, [.. Carpets, .. Tables]),  // Carpet
            new("3465-otto.mod", 2, 3, [.. DisplayStands, .. ArmourStands]),   // Display Stand
            new("3471-otto.mod", 1, 2, Tables),                      // Small Table
            new("45551-changes_otto.mod", 1, 1, CeilingLamps),       // Ceiling Fan Lamp
        ],
        HallTheme.Hideout =>
        [
            new("16845-nodes_otto1.mod", 1, 1, Beds),                // Camp Bed
            new("5465-new_furniture_otto.mod", 1, 2, Crates),        // Large Basket
            new("5351-furniture_otto.mod", 1, 2, Crates),            // Wooden Barrel
            new("5463-new_furniture_otto.mod", 2, 3, Crates),        // Small Crate
            new("16858-nodes_otto1.mod", 2, 3, Seats),               // Sitting Box
            new("5359-furniture_otto.mod", 1, 2, [.. Seats, .. Carpets]),   // Sitting Pillow
        ],
        _ =>
        [
            new("1459-gamedata.base", 1, 2, Crates),                 // General Storage Chest
            new("3472-otto.mod", 1, 1, Tables),                      // Table
            new("3468-otto.mod", 2, 3, Seats),                       // Stool
            new("660-gamedata.base", 1, 2, WeaponBoards),            // Weapon Stand
            new("5438-new_furniture_otto.mod", 1, 2, FloorTorches),  // Electrical Torch Post
        ],
    };
}
