using System.Text;

namespace GuildQuests.Core;

/// <summary>
/// Importing a game (0.7.6): Meitou builds the new save without any mod's data, so the guild started over. The guild's progress belongs to the
/// player's people and goes with them: rank and reputation, the guilds won and visited, the jobs done, the charter's bank and milestones, the losses'
/// wait. What belongs to the old world does not: held quests and letters (their targets, caravans and camps are not in the new world), the day's
/// board, the guild staff the mod placed, a running trial and its clearance. The clock goes on in an import, so saved hours keep their meaning.
/// </summary>
public static class Carryover
{
    /// <summary>The system's name in the mod's save file (GuildQuestsMod.Initialize registers the system under it).</summary>
    public const string SystemName = "guild";

    /// <summary>What an import keeps of <paramref name="old"/>, as a new state; <paramref name="dropped"/>: the held quests left behind.</summary>
    public static GuildState FromImport(GuildState old, out int dropped)
    {
        var s = new GuildState
        {
            Standing = old.Standing,
            Bank = old.Bank,
            MilestonesAnnounced = old.MilestonesAnnounced,
            QuestsDone = old.QuestsDone,
            Credited = old.Credited,
            FloorsLoaded = old.FloorsLoaded,
        };
        foreach (var (site, hour) in old.Seals) s.Seals[site] = hour;
        foreach (var site in old.Visited) s.Visited.Add(site);
        foreach (var (site, hour) in old.QuestDone) s.QuestDone[site] = hour;
        foreach (var (site, hour) in old.LastLoss) s.LastLoss[site] = hour;
        dropped = old.Quests.Count;
        return s;
    }

    /// <summary>Whether <paramref name="s"/> holds any progress worth bringing over.</summary>
    public static bool HasProgress(GuildState s) =>
        s.Standing != Standing.Start || s.Seals.Count > 0 || s.QuestDone.Count > 0 || s.Visited.Count > 0 || s.QuestsDone > 0 || s.Credited > 0
        || s.Bank > 0;

    /// <summary>
    /// One system's entry of a Meitou mod save file (<c>meitou-mods/&lt;id&gt;.dat</c>, docs/formats/save.md "Mod data"): magic <c>MTMD</c>, format 1,
    /// entry count, then per entry the name (as <c>BinaryWriter</c>), the length and the bytes. Null when the file has no such entry.
    /// </summary>
    public static byte[]? EntryOf(byte[] file, string name)
    {
        using var r = new BinaryReader(new MemoryStream(file, writable: false), Encoding.UTF8);
        if (file.Length < 12 || r.ReadUInt32() != 0x444D544D) throw new InvalidDataException("not a Meitou mod save file");
        if (r.ReadInt32() is var format and not 1) throw new InvalidDataException($"mod save file format {format} is not known");
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException($"negative entry count {n}");
        for (int i = 0; i < n; i++)
        {
            string entry = r.ReadString();
            int length = r.ReadInt32();
            if (length < 0 || length > file.Length - r.BaseStream.Position) throw new InvalidDataException($"entry '{entry}' is truncated");
            var data = r.ReadBytes(length);
            if (entry == name) return data;
        }
        return null;
    }
}
