namespace GuildQuests.Core;

/// <summary>
/// The guild halls' furniture (0.8). Our records are copies of the pieces the halls use from other modders' furniture mods; the models and textures stay in
/// those mods' own folders, so a player subscribes to them and leaves them switched off. The game draws models and
/// textures only of enabled mods when it knows them by name, but takes a full path, so <see cref="Resolve"/> gives each of our model and texture fields
/// its full path on disk. (Collision files it finds in a disabled mod by itself.)
/// </summary>
internal static class Furnishings
{
    /// <summary>The mod named by a record path (<c>.\mods\NAME\...</c>) and the path inside its folder; null for any other path.</summary>
    public static (string Mod, string File)? ModPath(string path)
    {
        var p = path.Replace('\\', '/');
        if (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        var parts = p.Split('/', 3);
        return parts.Length == 3 && parts[0].Equals("mods", StringComparison.OrdinalIgnoreCase) && parts[1].Length > 0 ? (parts[1], parts[2]) : null;
    }

    public static bool IsArt(string path) =>
        path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The full path of <paramref name="path"/> when it names a file of another mod (<paramref name="own"/> is ours) that is on disk; null when there is
    /// nothing to change. A mod that is not in <paramref name="mods"/> (name to .mod file) is added to <paramref name="missing"/>.
    /// </summary>
    public static string? Resolve(string path, string own, IReadOnlyDictionary<string, string> mods, ISet<string> missing, Func<string, bool> exists)
    {
        if (ModPath(path) is not { } at || at.Mod.Equals(own, StringComparison.OrdinalIgnoreCase)) return null;
        var file = mods.TryGetValue(at.Mod, out var exact) ? exact
            : mods.FirstOrDefault(m => m.Key.Equals(at.Mod, StringComparison.OrdinalIgnoreCase)).Value;
        if (file is null) { missing.Add(at.Mod); return null; }
        if (!IsArt(path)) return null;
        var full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, at.File.Replace('/', Path.DirectorySeparatorChar)));
        return exists(full) ? full : null;
    }

    /// <summary>What the player is told when furniture mods are not installed; null when they all are.</summary>
    public static string? Notice(IReadOnlyCollection<string> missing) => missing.Count == 0 ? null
        : "Guild & Quests: some guild hall furniture is missing. Subscribe to " + string.Join(", ", missing.Order(StringComparer.OrdinalIgnoreCase))
          + " on the Steam Workshop (they can stay switched off in your mod list).";
}
