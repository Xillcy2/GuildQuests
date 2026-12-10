using System.Security.Cryptography;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;

namespace GuildQuestsTools;

/// <summary>
/// Kenshi RPG Classes (Workshop 3824545851, Fauroz) beside Guild &amp; Quests (0.6.1). That mod's guild only works through its RE_Kenshi plugin, which
/// Meitou does not run, but its data loads: a guild house of its own in each of our 20 towns (12 of them at exactly our house's spot, the others 10 to
/// 160 m away, e.g. two guild houses in The Hub) and two squads in each of those towns' residents (its guild staff and a Guild Elite) with nothing to
/// do. Our data takes both out: an entry of the same instance id with no target in our zone file clears its house (the merge rule the level editor
/// uses, docs/formats/zones.md), and a removed residents entry in our edit of the town drops its squads (docs/formats/fcs-mod.md). Both only act when
/// Guild &amp; Quests loads after it (a later layer puts them back); without the mod both are no-ops (GameDatabase.MergeInstances skips an id nobody
/// placed, a removed reference to a target the list lacks changes nothing). The mod tells the player at load when its people are still in the towns
/// (<see cref="GuildQuests.Core.RpgClassesCompat"/>).
///
/// Read from that mod's own files at generate time (its ids are not hard-coded here): its houses are the buildings it places in its zone files near one
/// of our sites; its staff the residents entries it adds, in a base-game town, that target a squad it defines.
/// </summary>
static class RpgClassesCompat
{
    public const string ModName = "KenshiRPGClasses";

    /// <summary>A building of that mod placed within this of one of our sites is its guild house for that town (towns are kilometres apart).</summary>
    public const double HouseReach = 5000;    // world units (500 m)

    public sealed record House(ZoneCoordinate Zone, string Instance, string Target, string TargetName, double X, double Z, int Site, double Units);
    public sealed record Resident(string Town, string TownName, string Squad, string SquadName);

    public sealed record Plan(string Folder, string ModSha256, DateTime ModWritten, List<House> Houses, List<Resident> Residents, List<string> Notes);

    /// <summary>Where the mod is on disk (Workshop or Kenshi/mods), whether or not it is enabled; null when it is not installed.</summary>
    public static string? Locate(GameInstall install) =>
        LoadOrder.FindMods(install).TryGetValue(ModName, out var path) ? Path.GetDirectoryName(path) : null;

    public static Plan Read(string folder, GameData vanilla)
    {
        string mod = Path.Combine(folder, ModName + ".mod");
        if (!File.Exists(mod)) throw new FileNotFoundException($"{ModName}.mod not found in {folder}");
        var notes = new List<string>();
        var file = FcsReader.ReadFile(mod);
        var defined = file.Records.Where(r => !r.IsModified).ToDictionary(r => r.StringId, StringComparer.Ordinal);

        var residents = new List<Resident>();
        foreach (var town in file.Records.Where(r => r.IsModified && r.RecordType == RecordTypes.TOWN))
        {
            if (!town.References.TryGetValue("residents", out var refs)) continue;
            var ours = refs.Where(x => !x.IsRemoved && defined.TryGetValue(x.TargetStringId, out var s) && s.RecordType == RecordTypes.SQUAD_TEMPLATE).ToList();
            if (ours.Count == 0) continue;
            // Base-game towns only, as our own town edits (Generator.TownEdits): an edit of a TOWN a player does not have would create a stray record.
            if (vanilla.Db.Find(town.StringId) is not { Type: RecordTypes.TOWN } baseTown)
            {
                notes.Add($"town {town.StringId} '{town.Name}' is not a base-game town: its {ours.Count} squads are left alone");
                continue;
            }
            foreach (var x in ours) residents.Add(new Resident(town.StringId, baseTown.Name, x.TargetStringId, defined[x.TargetStringId].Name));
        }

        var houses = new List<House>();
        string level = Path.Combine(folder, "leveldata");
        foreach (var path in (Directory.Exists(level) ? Directory.GetFiles(level, "zone.*.zone") : []).Order(StringComparer.Ordinal))
        {
            var data = LevelFile.ReadFile(path).Data;
            if (data.Records.FirstOrDefault(r => r.StringId == WorldLevelData.BuildingListId) is not { } list) continue;
            foreach (var i in list.Instances)
            {
                if (i.IsRemoved || !defined.TryGetValue(i.Target, out var b) || b.RecordType != RecordTypes.BUILDING) continue;
                var site = SiteTable.Sites.MinBy(s => Dist(s.X, s.Z, i.Position.X, i.Position.Z))!;
                double d = Dist(site.X, site.Z, i.Position.X, i.Position.Z);
                var zone = WorldLayout.ZoneOf(i.Position.X, i.Position.Z);
                if (d > HouseReach)
                {
                    notes.Add($"{Path.GetFileName(path)}: {i.Id} '{b.Name}' at ({i.Position.X:0}, {i.Position.Z:0}) is {d / 10:0} m from the nearest guild site: left alone");
                    continue;
                }
                if (Path.GetFileName(path) != zone.FileName) notes.Add($"{i.Id} lies in {zone.FileName}, not in its file {Path.GetFileName(path)}");
                houses.Add(new House(zone, i.Id, i.Target, b.Name, i.Position.X, i.Position.Z, site.Number, d));
            }
        }
        foreach (var s in SiteTable.Sites.Where(s => houses.All(h => h.Site != s.Number)))
            notes.Add($"site {s.Number + 1} {s.Town}: no house of {ModName} found");
        using var sha = SHA256.Create();
        string hash = Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(mod))).ToLowerInvariant();
        return new Plan(folder, hash, File.GetLastWriteTimeUtc(mod), houses, residents, notes);
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    /// <summary>The removed residents entry for one of that mod's squads.</summary>
    public static FcsReference RemovedResident(string squad) => new(squad, int.MaxValue, int.MaxValue, int.MaxValue);

    /// <summary>The building-list entry that clears one of that mod's houses (an id with no target).</summary>
    public static FcsInstance Cleared(House h) =>
        new() { Id = h.Instance, Target = "", Position = new System.Numerics.Vector3((float)h.X, 0, (float)h.Z), Rotation = System.Numerics.Quaternion.Identity };
}
