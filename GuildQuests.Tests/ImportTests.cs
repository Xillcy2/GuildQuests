using System.Text;
using GuildQuests.Core;

namespace GuildQuests.Tests;

/// <summary>0.7.6: an imported game keeps the guild progress that goes with the player's people, read from the imported save's mod file.</summary>
public class ImportTests
{
    static GuildState Played()
    {
        var s = new GuildState { Standing = new Standing(1200, Rank.B), Bank = 40, MilestonesAnnounced = 3, QuestsDone = 11, Credited = 1, FloorsLoaded = true };
        s.Seals[2] = 100; s.Seals[7] = 250;
        s.QuestDone[2] = 90; s.QuestDone[7] = 240; s.QuestDone[12] = 300;
        s.Visited.Add(2); s.Visited.Add(7); s.Visited.Add(12);
        s.LastLoss[12] = 310;
        s.StaffPlaced.Add("town-1");
        s.Taken.Add("offer-1");
        s.TrialSite = 5; s.ClearedSite = 12; s.ClearedHour = 305; s.Fighters.Add(42);
        s.Quests.Add(new Quest { Offer = new Offer("o1", 2, QuestKind.KillFaction, "t", "Target", 3, 0, 0, 100, 10, Rank.C, "", -1), AcceptedHour = 299, Days = 5 });
        return s;
    }

    /// <summary>The mod's save file as Meitou writes it (docs/formats/save.md "Mod data").</summary>
    static byte[] ModFile(params (string Name, byte[] Data)[] entries)
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(0x444D544Du); w.Write(1); w.Write(entries.Length);
            foreach (var (name, data) in entries) { w.Write(name); w.Write(data.Length); w.Write(data); }
        }
        return m.ToArray();
    }

    [Fact]
    public void Progress_comes_over_and_the_old_worlds_work_stays_behind()
    {
        var s = Carryover.FromImport(Played(), out int dropped);
        Assert.Equal(new Standing(1200, Rank.B), s.Standing);
        Assert.Equal([2, 7], s.Seals.Keys.Order());
        Assert.Equal(250, s.Seals[7]);
        Assert.Equal([2, 7, 12], s.QuestDone.Keys.Order());
        Assert.Equal([2, 7, 12], s.Visited.Order());
        Assert.Equal(310, s.LastLoss[12]);
        Assert.Equal((40, 3, 11, 1), (s.Bank, s.MilestonesAnnounced, s.QuestsDone, s.Credited));
        Assert.True(s.FloorsLoaded);
        Assert.Equal(1, dropped);
        Assert.Empty(s.Quests);
        Assert.Empty(s.StaffPlaced);
        Assert.Empty(s.Taken);
        Assert.Equal(-1, s.TrialSite);
        Assert.Equal(-1, s.ClearedSite);
        Assert.Empty(s.Fighters);
    }

    [Fact]
    public void The_guild_entry_is_read_back_from_the_save_file()
    {
        var saved = new MemoryStream();
        SaveFile.Write(saved, Played());
        var file = ModFile(("other", [1, 2, 3]), (Carryover.SystemName, saved.ToArray()));

        var entry = Carryover.EntryOf(file, Carryover.SystemName);
        Assert.NotNull(entry);
        var old = SaveFile.Read(new MemoryStream(entry!), out var problem);
        Assert.Null(problem);
        var s = Carryover.FromImport(old, out int dropped);
        Assert.Equal(Rank.B, s.Standing.Rank);
        Assert.Equal([2, 7], s.Seals.Keys.Order());
        Assert.Equal(3, s.QuestDone.Count);
        Assert.Equal(1, dropped);
    }

    [Fact]
    public void A_file_without_the_guild_entry_gives_nothing()
    {
        Assert.Null(Carryover.EntryOf(ModFile(("other", [9])), Carryover.SystemName));
        Assert.Null(Carryover.EntryOf(ModFile(), Carryover.SystemName));
    }

    [Fact]
    public void A_damaged_file_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => Carryover.EntryOf([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], Carryover.SystemName));
        var cut = ModFile((Carryover.SystemName, new byte[50]));
        Assert.ThrowsAny<Exception>(() => Carryover.EntryOf(cut[..^10], Carryover.SystemName));
    }

    [Fact]
    public void A_fresh_guild_has_no_progress_and_a_played_one_has()
    {
        Assert.False(Carryover.HasProgress(new GuildState()));
        Assert.True(Carryover.HasProgress(Played()));
        Assert.True(Carryover.HasProgress(new GuildState { Standing = new Standing(150, Rank.E) }));
    }
}

/// <summary>A real save's mod file (copied from a played game), when present: the reader finds the guild entry and it parses.</summary>
public class ImportRealSaveTests
{
    [Fact]
    public void A_real_save_file_reads()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "realsave", "GuildQuests.dat");
        if (!File.Exists(path)) return;
        var entry = Carryover.EntryOf(File.ReadAllBytes(path), Carryover.SystemName);
        Assert.NotNull(entry);
        var old = SaveFile.Read(new MemoryStream(entry!), out var problem);
        Assert.Null(problem);
        var s = Carryover.FromImport(old, out int dropped);
        Console.WriteLine($"REAL: rank {s.Standing.Rank} rep {s.Standing.Reputation} seals {s.Seals.Count} done {s.QuestDone.Count} visited {s.Visited.Count} dropped {dropped}");
        Assert.Equal(old.Standing, s.Standing);
    }
}
