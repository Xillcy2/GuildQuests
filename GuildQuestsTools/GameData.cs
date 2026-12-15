using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
#if MEITOU_CLASSIC
using Meitou.Navigation;
#endif

namespace GuildQuestsTools;

/// <summary>
/// The player's whole game as Meitou loads it: the install, the load order (mods.cfg; without GuildQuests itself unless <paramref name="withOurs"/>
/// names our generated .mod), the merged database, the world's placements with interiors, layouts, footprints and the terrain. Read only.
/// </summary>
sealed class GameData
{
    public required GameInstall Install { get; init; }
    public required LoadOrder Order { get; init; }
    public required GameDatabase Db { get; init; }
    public required WorldLevelData World { get; init; }
    public required BuildingLayouts Layouts { get; init; }
    public required BuildingFootprints Footprints { get; init; }
    public required TerrainHeightmap Terrain { get; init; }

    /// <summary>The Kenshi folder: KENSHI_DIR, else the Meitou launcher's (launcher.json). WSL passes no environment to Windows programs: use the file.</summary>
    public static string KenshiFolder()
    {
        if (Environment.GetEnvironmentVariable("KENSHI_DIR") is { Length: > 0 } env) return env;
        string launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou", "launcher.json");
        if (File.Exists(launcher) && System.Text.Json.JsonDocument.Parse(File.ReadAllText(launcher)).RootElement.TryGetProperty("KenshiPath", out var p)
            && p.GetString() is { Length: > 0 } path) return path;
        return GameInstall.Locate()?.Root ?? throw new DirectoryNotFoundException("Kenshi folder not found: set KENSHI_DIR");
    }

    /// <summary>
    /// Mods left out of the author's load order (<c>--without=A.mod,B.mod</c> on any command, 2026-11-09): another guild mod enabled in the author's game
    /// (Kenshi RPG Classes puts its guild houses on 15 of our 20 sites) must not move our houses or fail our checks for players who don't have it.
    /// </summary>
    public static readonly HashSet<string> Without = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The author's load order from this file instead of the install's <c>data/mods.cfg</c> (<c>--mods-cfg=&lt;path&gt;</c> on any command, 0.6.1): a release is
    /// generated against the list it was made for, even when the live mods.cfg changed meanwhile (the launcher rewrites it).
    /// </summary>
    public static string? ModsCfg;

    /// <summary>The base game alone (no mods): where a house would stand for a player without other mods.</summary>
    public static GameData LoadBaseGame() => Load(null, baseGame: true);

    public static GameData Load(string? withOurs = null, bool baseGame = false)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var install = GameInstall.Open(KenshiFolder());
        var order = baseGame ? LoadOrder.BaseGame(install) : LoadOrder.FromInstall(install);
        if (!baseGame && ModsCfg is not null)
        {
            // The core files as the install has them, then the file's mods (found on disk the game's way; one not found is left out, as the game does).
            order.Entries.RemoveAll(e => !LoadOrder.BaseFiles.Contains(e.Name));
            var found = LoadOrder.FindMods(install);
            foreach (string name in LoadOrder.ParseModsCfg(File.ReadAllLines(ModsCfg)))
                if (found.TryGetValue(name, out var path) && order.Entries.All(e => e.Name != name + ".mod")) order.Entries.Add(new LoadOrderEntry(name + ".mod", path));
                else if (!found.ContainsKey(name)) Console.WriteLine($"mods-cfg: {name}.mod not found, left out");
        }
        order.Entries.RemoveAll(e => e.Name.Equals(GuildQuests.Ids.File, StringComparison.OrdinalIgnoreCase) || Without.Contains(e.Name));
        if (withOurs is not null) order.Entries.Add(new LoadOrderEntry(GuildQuests.Ids.File, withOurs));
        if (Environment.GetEnvironmentVariable("GUILD_HQ_SCAN_MOD") is { Length: > 0 } hq)
        {
            order.Entries.RemoveAll(e => string.Equals(e.Name, Path.GetFileName(hq), StringComparison.OrdinalIgnoreCase));
            order.Entries.Add(new LoadOrderEntry(Path.GetFileName(hq), hq));
        }
        var db = GameDatabase.Load(order);
        var world = WorldLevelData.Load(Path.Combine(install.DataDirectory, WorldLevelData.RelativeDirectory), order.Entries, includeInteriors: true);
        var data = new GameData
        {
            Install = install, Order = order, Db = db, World = world, Layouts = new BuildingLayouts(db, world.Interiors),
            Footprints = new BuildingFootprints(install, db, world), Terrain = TerrainHeightmap.Open(install),
        };
        Console.WriteLine($"loaded {order.Entries.Count} files ({(baseGame ? "base game" : withOurs is null ? "without " + GuildQuests.Ids.File : "with " + GuildQuests.Ids.File)}): {db.Records.Count:N0} records, "
            + $"{world.Zones.Count} zones, {clock.Elapsed.TotalSeconds:0.0} s");
        return data;
    }
}
