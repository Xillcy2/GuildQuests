namespace GuildQuests.Core;

/// <summary>What a guild hall looks like inside (2026-11-07), from the faction that rules its town in the base game.</summary>
public enum HallTheme
{
    /// <summary>Any other town, or none: storage, table corners, racks and lamps.</summary>
    Frontier,
    /// <summary>Shek Kingdom: trophies, weapon racks, training dummies, rough benches.</summary>
    Trophy,
    /// <summary>The Holy Nation: rows of benches and tables, armour stands, little decoration.</summary>
    Orderly,
    /// <summary>United Cities and the Traders Guild: rugs, a guild master's throne, fine tables, the statue.</summary>
    Rich,
    /// <summary>The Swampers: crates, chests, crude seats, low light.</summary>
    Hideout,
}

/// <summary>
/// Which hall each guild gets (2026-11-07): its theme from the faction ruling its town, and its starting room among the base-game rooms of its house
/// shape. Used by the generator; pure, so the rules are tested without the game. A faction is a base-game FACTION record id, never a town name: any
/// town, a town mod's included, gets the theme its ruling faction has.
/// </summary>
public static class HallPlans
{
    /// <summary>The ruling factions with a theme of their own; every other faction, and no town, makes a frontier hall.</summary>
    public static readonly IReadOnlyDictionary<string, HallTheme> ByFaction = new Dictionary<string, HallTheme>(StringComparer.Ordinal)
    {
        ["11624-Dialogue (10).mod"] = HallTheme.Trophy,     // Shek Kingdom
        ["1083-gamedata.base"] = HallTheme.Orderly,         // The Holy Nation (its outlaws are another faction: a frontier hall)
        ["defaultEmpireFactionSID"] = HallTheme.Rich,       // United Cities
        ["1088-gamedata.base"] = HallTheme.Rich,            // Traders Guild
        ["41162-Dialogue.mod"] = HallTheme.Hideout,         // Swampers
    };

    public static HallTheme ThemeOf(string? faction) => faction is not null && ByFaction.TryGetValue(faction, out var theme) ? theme : HallTheme.Frontier;

    /// <summary>
    /// Each site's starting room. Per house shape, the sites in number order each take the room used least by sites of the same theme, then the room
    /// used least by any site, then the first in the shape's own order (the generator lists the richest room first). So two halls of one shape and theme
    /// never share a room while the shape has rooms enough, and the answer depends only on the sites and the rooms, never on the order they come in.
    /// </summary>
    /// <param name="sites">Site number, house shape, theme.</param>
    /// <param name="rooms">Per house shape, its candidate rooms in order.</param>
    public static Dictionary<int, string> AssignRooms(IEnumerable<(int Site, int Shape, HallTheme Theme)> sites, IReadOnlyDictionary<int, IReadOnlyList<string>> rooms)
    {
        var got = new Dictionary<int, string>();
        foreach (var shape in sites.OrderBy(s => s.Site).GroupBy(s => s.Shape))
        {
            if (!rooms.TryGetValue(shape.Key, out var candidates) || candidates.Count == 0)
                throw new ArgumentException($"house shape {shape.Key} has no room a guild hall can start from", nameof(rooms));
            var byTheme = new Dictionary<(HallTheme, string), int>();
            var byAny = candidates.ToDictionary(r => r, _ => 0);
            foreach (var (site, _, theme) in shape)
            {
                string room = candidates.Select((r, i) => (r, i))
                    .OrderBy(x => byTheme.GetValueOrDefault((theme, x.r))).ThenBy(x => byAny[x.r]).ThenBy(x => x.i).First().r;
                got[site] = room;
                byTheme[(theme, room)] = byTheme.GetValueOrDefault((theme, room)) + 1;
                byAny[room]++;
            }
        }
        return got;
    }
}
