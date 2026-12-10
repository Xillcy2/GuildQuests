using Meitou.Data.Fcs;
using GuildQuests;
using GuildQuests.Game;

namespace GuildQuestsTools;

/// <summary>
/// The shipped data is the base game's plus ours (2026-11-07; the owner: "I don't want people without my large mod list unable to play"). Loaded over
/// the BASE GAME alone: every reference of a record we define resolves; no edit of ours targets a record the base game lacks (that creates a stray
/// record and a load problem in such a player's game); every layout piece and every building our zone files place is a base-game record or ours; and
/// every model, collision and texture file a record of ours names is in the base game's data or in our art folder. Version 0.2 failed all of it:
/// 1,336 references into about 40 of the author's mods, 184 edits of town-mod towns, 5 furniture pieces from a furniture mod.
/// </summary>
static class VanillaCheck
{
    public static void Run(string outDir, Action<bool, string> pass)
    {
        string mod = Path.Combine(outDir, Ids.File);
        var b = GameData.Load(mod, baseGame: true);
        var ours = FcsReader.ReadFile(mod).Records;
        var defined = ours.Where(r => (r.Flags & 1) == 0).ToList();

        var dangling = defined.SelectMany(r => r.References.SelectMany(l => l.Value.Select(x => (r, List: l.Key, x.TargetStringId))))
            .Where(x => b.Db.Find(x.TargetStringId) is null).Select(x => $"{x.r.Name}.{x.List} -> {x.TargetStringId}").ToList();
        pass(dangling.Count == 0, $"vanilla only: every reference of our {defined.Count} records resolves over the base game alone"
            + (dangling.Count > 0 ? $" ({dangling.Count} do not: {string.Join("; ", dangling.Take(5))})" : ""));

        var issues = b.Db.Issues.Where(i => i.File.Equals(Ids.File, StringComparison.OrdinalIgnoreCase)).ToList();
        pass(issues.Count == 0, $"vanilla only: no load problem names {Ids.File} over the base game alone"
            + (issues.Count > 0 ? $" ({issues.Count}: {string.Join("; ", issues.Take(3).Select(i => $"{i.Kind} {i.StringId}"))})" : ""));

        var interiors = FcsReader.ReadFile(Path.Combine(outDir, "leveldata", "interiors.level")).Records;
        var pieces = interiors.Where(r => r.Type == (int)RecordTypes.INSTANCE_COLLECTION).SelectMany(l => l.Instances.Select(i => (l.StringId, i.Target))).ToList();
        var strayPieces = pieces.Where(p => b.Db.Find(p.Target) is null).Select(p => $"{p.StringId} -> {p.Target}").Distinct().ToList();
        pass(pieces.Count > 0 && strayPieces.Count == 0, $"vanilla only: all {pieces.Count} pieces of our interior layouts are base-game records or ours"
            + (strayPieces.Count > 0 ? $" ({strayPieces.Count} are not: {string.Join("; ", strayPieces.Take(5))})" : ""));

        var placedByUs = b.World.Buildings().Where(x => x.InstanceId.EndsWith(Sites.InstanceSuffix, StringComparison.Ordinal)).ToList();
        var strayPlaced = placedByUs.Where(x => b.Db.Find(x.BuildingId) is null).Select(x => $"{x.InstanceId} -> {x.BuildingId}").ToList();
        pass(placedByUs.Count > 0 && strayPlaced.Count == 0, $"vanilla only: all {placedByUs.Count} buildings our zone files place resolve over the base game"
            + (strayPlaced.Count > 0 ? $" ({string.Join("; ", strayPlaced.Take(5))})" : ""));

        var missingFiles = defined.SelectMany(r => r.Filenames.Where(f => f.Value.Length > 0).Select(f => (r, f.Key, Path: f.Value)))
            .Where(x => !FileExists(b, outDir, x.Key, x.Path)).Select(x => $"{x.r.Name}.{x.Key} = {x.Path}").Distinct().ToList();
        pass(missingFiles.Count == 0, "vanilla only: every model, collision and texture file our records name is in the base game or our art folder"
            + (missingFiles.Count > 0 ? $" ({missingFiles.Count} missing: {string.Join("; ", missingFiles.Take(5))})" : ""));
    }

    /// <summary>
    /// Whether the game finds a file a record names. Models and textures are found by their bare file name in every enabled mod folder first
    /// (AssetLocator.cs:45-63), so ours count when they are in <c>out/art</c>; collision files only by their path (CollisionPaths.cs:44-60), so a collision
    /// file must be a base-game path. Anything else is looked up under the Kenshi folder.
    /// </summary>
    internal static bool FileExists(GameData b, string outDir, string field, string path)
    {
        string normal = path.Replace('\\', '/');
        bool collision = field.Contains("collision", StringComparison.OrdinalIgnoreCase);
        if (!collision && File.Exists(Path.Combine(outDir, "art", Path.GetFileName(normal)))) return true;
        string relative = normal.StartsWith("./", StringComparison.Ordinal) ? normal[2..] : normal.TrimStart('/');
        return File.Exists(Path.Combine(b.Install.Root, relative));
    }
}
