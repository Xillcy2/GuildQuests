using System.Text;

namespace GuildQuests.Core;

/// <summary>
/// The guild's part of a save (design §9): a file version, then named sections (name, length, bytes), each starting with its own version byte.
/// A reader skips a section it does not know and keeps the defaults for one that is missing, so a later milestone's sections never break an older
/// save, and an older mod skips the newer sections it does not know. Records are kept by string id, so another load order still finds them.
/// </summary>
public static class SaveFile
{
    const int FileVersion = 1;

    /// <summary>A section: its name, how to write it, how to read it (given its version byte).</summary>
    public sealed record Section(string Name, Action<GuildState, BinaryWriter> Write, Action<GuildState, BinaryReader, byte> Read, byte Version = 1);

    /// <summary>Every section, in the order written. A later part adds its own with <see cref="Add"/> in GuildQuestsMod.Initialize.</summary>
    public static readonly List<Section> Sections =
    [
        new("standing", WriteStanding, ReadStanding),
        new("quests", WriteQuests, ReadQuests),
        new("board", WriteBoard, ReadBoard),
        new("staff", WriteStaff, ReadStaff),
        new("trial", WriteTrial, ReadTrial, Version: 2),
        // 0.4: new state in sections of its own, so a 0.3 mod skips them (it would reject a letter in "quests": it knows no such kind).
        new("charter", WriteCharter, ReadCharter),
        new("letters", WriteLetters, ReadLetters),
        new("deadlines", WriteDeadlines, ReadDeadlines),
        // 0.5: the trial floors (guilds with a quest done, credited wins, last losses). A save without it came from 0.4 or older (Conversion).
        new("floors", WriteFloors, ReadFloors),
    ];

    /// <summary>Adds a part's section (once; a second with the same name is ignored).</summary>
    public static void Add(Section section)
    {
        if (!Sections.Exists(s => s.Name == section.Name)) Sections.Add(section);
    }

    public static void Write(Stream stream, GuildState s)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(FileVersion);
        w.Write(Sections.Count);
        foreach (var sec in Sections)
        {
            var body = new MemoryStream();
            using (var bw = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(sec.Version);
                sec.Write(s, bw);
            }
            w.Write(sec.Name);
            w.Write((int)body.Length);
            w.Write(body.GetBuffer(), 0, (int)body.Length);
        }
    }

    /// <summary>The saved state; a newer file version gives a fresh state and <paramref name="problem"/> says why.</summary>
    public static GuildState Read(Stream stream, out string? problem)
    {
        problem = null;
        var s = new GuildState();
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (r.ReadInt32() is var v and not FileVersion) { problem = $"save data version {v} is newer than this mod ({FileVersion}): starting fresh"; return s; }
            int n = r.ReadInt32();
            if (n < 0) throw new InvalidDataException($"negative section count {n}");
            for (int i = 0; i < n; i++)
            {
                string name = r.ReadString();
                int length = r.ReadInt32();
                if (length < 1) throw new InvalidDataException($"section '{name}' has invalid length {length}");
                if (stream.CanSeek && length > stream.Length - stream.Position)
                    throw new InvalidDataException($"section '{name}' is truncated ({length} bytes declared)");
                var body = r.ReadBytes(length);
                if (body.Length != length) throw new InvalidDataException($"section '{name}' is truncated ({body.Length} of {length} bytes)");
                if (Sections.Find(x => x.Name == name) is not { } sec) continue;
                using var br = new BinaryReader(new MemoryStream(body), Encoding.UTF8);
                byte version = br.ReadByte();
                if (version > sec.Version) { problem = $"section '{name}' version {version} is newer than this mod: its part starts fresh"; continue; }
                sec.Read(s, br, version);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or FormatException or OverflowException)
        {
            problem = $"invalid guild save data ({e.Message}): starting fresh";
            return new GuildState();
        }
        return s;
    }

    static void WriteStanding(GuildState s, BinaryWriter w) { w.Write(s.Standing.Reputation); w.Write((byte)s.Standing.Rank); }

    static void ReadStanding(GuildState s, BinaryReader r, byte _)
    {
        int reputation = r.ReadInt32();
        byte rank = r.ReadByte();
        if (rank > (byte)Rank.S || reputation < 0 || reputation < Ranks.StartOf((Rank)rank))
            throw new InvalidDataException($"invalid standing ({reputation} reputation, rank {rank})");
        s.Standing = new Standing(reputation, (Rank)rank);
    }

    internal static void WriteOffer(BinaryWriter w, Offer o)
    {
        w.Write(o.Id); w.Write(o.Site); w.Write((byte)o.Kind); w.Write(o.Target); w.Write(o.TargetName); w.Write(o.Count);
        w.Write(o.X); w.Write(o.Z); w.Write(o.Cats); w.Write(o.Rep); w.Write((byte)o.Rank); w.Write(o.Contract); w.Write(o.Destination);
    }

    internal static Offer ReadOffer(BinaryReader r) => ReadOffer(r, QuestKind.Escort);

    /// <summary>An offer, with kinds up to <paramref name="last"/> allowed (the "quests" section stops at Escort, "letters" holds Courier).</summary>
    internal static Offer ReadOffer(BinaryReader r, QuestKind last)
    {
        string id = r.ReadString();
        int site = r.ReadInt32();
        byte kind = r.ReadByte();
        string target = r.ReadString();
        string name = r.ReadString();
        int count = r.ReadInt32();
        float x = r.ReadSingle(), z = r.ReadSingle();
        int cats = r.ReadInt32(), rep = r.ReadInt32();
        byte rank = r.ReadByte();
        string contract = r.ReadString();
        int destination = r.ReadInt32();
        if (id.Length == 0 || site is < 0 or >= 20 || kind > (byte)last || target.Length == 0 || name.Length == 0
            || count < 1 || !float.IsFinite(x) || !float.IsFinite(z) || cats < 0 || rep < 0 || rank > (byte)Rank.S
            || destination is < -1 or >= 20)
            throw new InvalidDataException($"invalid saved offer '{id}'");
        return new Offer(id, site, (QuestKind)kind, target, name, count, x, z, cats, rep, (Rank)rank, contract, destination);
    }

    /// <summary>The quests a 0.3 mod can read (every kind but letters).</summary>
    static List<Quest> Classic(GuildState s) => [.. s.Quests.Where(q => q.Offer.Kind != QuestKind.Courier)];

    static void WriteQuests(GuildState s, BinaryWriter w)
    {
        var list = Classic(s);
        w.Write(list.Count);
        foreach (var q in list)
        {
            WriteOffer(w, q.Offer);
            w.Write(q.AcceptedHour); w.Write(q.Progress); w.Write(q.Platoon);
            w.Write(q.Counted.Count);
            foreach (long k in q.Counted.Order()) w.Write(k);
        }
    }

    static void ReadQuests(GuildState s, BinaryReader r, byte _)
    {
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException($"negative quest count {n}");
        for (int i = 0; i < n; i++)
        {
            var q = new Quest { Offer = ReadOffer(r), AcceptedHour = r.ReadDouble() };
            q.Progress = r.ReadInt32(); q.Platoon = r.ReadInt32();
            if (!double.IsFinite(q.AcceptedHour) || q.Progress < 0 || q.Progress > q.Offer.Count || q.Platoon < -1)
                throw new InvalidDataException($"invalid saved quest state for '{q.Offer.Id}'");
            int c = r.ReadInt32();
            if (c < 0) throw new InvalidDataException($"negative counted-character count {c}");
            for (int j = 0; j < c; j++) q.Counted.Add(r.ReadInt64());
            s.Quests.Add(q);
        }
    }

    static void WriteBoard(GuildState s, BinaryWriter w)
    {
        w.Write(s.Rerolls.Count);
        foreach (var (site, (day, count)) in s.Rerolls.OrderBy(kv => kv.Key)) { w.Write(site); w.Write(day); w.Write(count); }
        WriteSet(w, s.Taken);
    }

    static void ReadBoard(GuildState s, BinaryReader r, byte _)
    {
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException($"negative reroll count {n}");
        for (int i = 0; i < n; i++)
        {
            int site = r.ReadInt32(), day = r.ReadInt32(), count = r.ReadInt32();
            if (site is < 0 or >= 20 || day < 0 || count < 0)
                throw new InvalidDataException($"invalid reroll record (site {site}, day {day}, count {count})");
            s.Rerolls[site] = (day, count);
        }
        ReadSet(r, s.Taken);
    }

    static void WriteStaff(GuildState s, BinaryWriter w) => WriteSet(w, s.StaffPlaced);

    static void ReadStaff(GuildState s, BinaryReader r, byte _) => ReadSet(r, s.StaffPlaced);

    /// <summary>Version 2 (2026-11-07) adds the hour the trial started; a version 1 section leaves it NaN (the trial part sets it on its next step).</summary>
    static void WriteTrial(GuildState s, BinaryWriter w) { w.Write(s.TrialSite); w.Write(s.TrialPreviousRelation); w.Write(s.TrialStartedHour); }

    static void ReadTrial(GuildState s, BinaryReader r, byte version)
    {
        int site = r.ReadInt32(); float relation = r.ReadSingle();
        double started = version >= 2 ? r.ReadDouble() : double.NaN;
        if (site is < -1 or >= 20 || !float.IsFinite(relation) || relation is < -100 or > 100 || double.IsInfinity(started))
            throw new InvalidDataException($"invalid rank trial state (site {site}, relation {relation})");
        s.TrialSite = site; s.TrialPreviousRelation = relation; s.TrialStartedHour = started;
    }

    static void WriteCharter(GuildState s, BinaryWriter w)
    {
        w.Write(s.Seals.Count);
        foreach (var (site, hour) in s.Seals.OrderBy(kv => kv.Key)) { w.Write(site); w.Write(hour); }
        w.Write(s.Visited.Count);
        foreach (int site in s.Visited.Order()) w.Write(site);
        w.Write(s.Bank); w.Write(s.MilestonesAnnounced); w.Write(s.QuestsDone);
    }

    static void ReadCharter(GuildState s, BinaryReader r, byte _)
    {
        int n = r.ReadInt32();
        if (n is < 0 or > CharterRules.Guilds) throw new InvalidDataException($"invalid seal count {n}");
        for (int i = 0; i < n; i++)
        {
            int site = r.ReadInt32(); double hour = r.ReadDouble();
            if (site is < 0 or >= CharterRules.Guilds || !double.IsFinite(hour) || hour < 0) throw new InvalidDataException($"invalid seal (site {site}, hour {hour})");
            s.Seals[site] = hour;
        }
        int v = r.ReadInt32();
        if (v is < 0 or > CharterRules.Guilds) throw new InvalidDataException($"invalid visit count {v}");
        for (int i = 0; i < v; i++)
        {
            int site = r.ReadInt32();
            if (site is < 0 or >= CharterRules.Guilds) throw new InvalidDataException($"invalid visited guild {site}");
            s.Visited.Add(site);
        }
        int bank = r.ReadInt32(), announced = r.ReadInt32(), done = r.ReadInt32();
        if (bank < 0 || announced is < 0 or > 4 || done < 0) throw new InvalidDataException($"invalid charter state (bank {bank}, milestones {announced}, quests {done})");
        s.Bank = bank; s.MilestonesAnnounced = announced; s.QuestsDone = done;
    }

    static void WriteLetters(GuildState s, BinaryWriter w)
    {
        var letters = s.Quests.Where(q => q.Offer.Kind == QuestKind.Courier).ToList();
        w.Write(letters.Count);
        foreach (var q in letters) { WriteOffer(w, q.Offer); w.Write(q.AcceptedHour); w.Write(q.Progress); w.Write(q.Days); }
    }

    static void ReadLetters(GuildState s, BinaryReader r, byte _)
    {
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException($"negative letter count {n}");
        for (int i = 0; i < n; i++)
        {
            var offer = ReadOffer(r, QuestKind.Courier);
            var q = new Quest { Offer = offer, AcceptedHour = r.ReadDouble() };
            q.Progress = r.ReadInt32(); q.Days = r.ReadInt32();
            if (offer.Kind != QuestKind.Courier || !double.IsFinite(q.AcceptedHour) || q.Progress < 0 || q.Progress > offer.Count || q.Days < 0)
                throw new InvalidDataException($"invalid saved letter '{offer.Id}'");
            if (!s.Quests.Exists(x => x.Offer.Id == offer.Id)) s.Quests.Add(q);
        }
    }

    /// <summary>Each classic quest's own time limit (letters keep theirs in "letters"); a quest not listed follows the setting.</summary>
    static void WriteDeadlines(GuildState s, BinaryWriter w)
    {
        var list = Classic(s).Where(q => q.Days > 0).ToList();
        w.Write(list.Count);
        foreach (var q in list) { w.Write(q.Offer.Id); w.Write(q.Days); }
    }

    static void ReadDeadlines(GuildState s, BinaryReader r, byte _)
    {
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException($"negative deadline count {n}");
        for (int i = 0; i < n; i++)
        {
            string id = r.ReadString(); int days = r.ReadInt32();
            if (days < 1) throw new InvalidDataException($"invalid deadline {days} for '{id}'");
            if (s.Quests.Find(q => q.Offer.Id == id) is { } q) q.Days = days;
        }
    }

    /// <summary>0.5: guilds with a quest done (site, hour), credited wins, last loss per guild. A clearance is not saved: a load ends it.</summary>
    static void WriteFloors(GuildState s, BinaryWriter w)
    {
        w.Write(s.QuestDone.Count);
        foreach (var (site, hour) in s.QuestDone.OrderBy(kv => kv.Key)) { w.Write(site); w.Write(hour); }
        w.Write(s.Credited);
        w.Write(s.LastLoss.Count);
        foreach (var (site, hour) in s.LastLoss.OrderBy(kv => kv.Key)) { w.Write(site); w.Write(hour); }
    }

    static void ReadFloors(GuildState s, BinaryReader r, byte _)
    {
        ReadHours(r, s.QuestDone, "quest done");
        int credited = r.ReadInt32();
        if (credited is < 0 or > CharterRules.Guilds) throw new InvalidDataException($"invalid credited wins {credited}");
        s.Credited = credited;
        ReadHours(r, s.LastLoss, "last loss");
        s.FloorsLoaded = true;
    }

    static void ReadHours(BinaryReader r, Dictionary<int, double> into, string what)
    {
        int n = r.ReadInt32();
        if (n is < 0 or > CharterRules.Guilds) throw new InvalidDataException($"invalid {what} count {n}");
        for (int i = 0; i < n; i++)
        {
            int site = r.ReadInt32(); double hour = r.ReadDouble();
            if (site is < 0 or >= CharterRules.Guilds || !double.IsFinite(hour) || hour < 0) throw new InvalidDataException($"invalid {what} (site {site}, hour {hour})");
            into[site] = hour;
        }
    }

    internal static void WriteSet(BinaryWriter w, IReadOnlyCollection<string> set)
    {
        w.Write(set.Count);
        foreach (var x in set.Order(StringComparer.Ordinal)) w.Write(x);
    }

    internal static void ReadSet(BinaryReader r, ISet<string> set)
    {
        int n = r.ReadInt32();
        if (n < 0) throw new InvalidDataException($"negative set count {n}");
        for (int i = 0; i < n; i++) set.Add(r.ReadString());
    }
}
