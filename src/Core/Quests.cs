namespace GuildQuests.Core;

/// <summary>What a quest asks for (design §6). A contract is a source, not a kind: it has one of these kinds.
/// Courier (0.4): carry the guild's letter to another guild's board (kept last: saves store the kind as a byte).</summary>
public enum QuestKind { KillFaction, HuntAnimal, BringItems, Boss, RivalCamp, Escort, Courier }

/// <summary>World zones (docs/formats/zones.md): 4608 units a side (10 units = 1 m, so 460.8 m), 64 x 64, index = floor(coord / 4608) + 32.</summary>
public static class Zones
{
    public const float Size = 4608;

    public static (int X, int Z) Of(float x, float z) => ((int)MathF.Floor(x / Size) + 32, (int)MathF.Floor(z / Size) + 32);

    /// <summary>Zones between two zones counting diagonals as one (a zone's 8 neighbours are at 1).</summary>
    public static int Distance((int X, int Z) a, (int X, int Z) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Z - b.Z));

    /// <summary>The zone's file-name id, e.g. "20.32" for The Hub.</summary>
    public static string Name((int X, int Z) z) => $"{z.X}.{z.Z}";
}

/// <summary>
/// A quest on a board. <see cref="Id"/> is "day.site.rerolls.n.tag" (0.6: the tag, from the quest's kind and target, so a board rolled again the same
/// day, after a promotion or a won fight, never gives a different quest the id of one you took; before 0.6 "day.site.rerolls.n"), so the same board
/// rolls the same offers and an accepted one is known by it. <see cref="X"/>/<see cref="Z"/>: where the target is (world units).
/// <see cref="Destination"/>: the escort's guild site, else -1.
/// </summary>
public sealed record Offer(string Id, int Site, QuestKind Kind, string Target, string TargetName, int Count, float X, float Z, int Cats, int Rep,
    Rank Rank, string Contract = "", int Destination = -1)
{
    /// <summary>The game day an offer id belongs to (its first part).</summary>
    public static int DayOf(string id) => int.TryParse(id.AsSpan(0, Math.Max(0, id.IndexOf('.'))), out int d) ? d : -1;

    /// <summary>The board roll an offer id comes from: its first three parts, "day.site.rerolls" (the whole id when it has fewer).</summary>
    public static string RollOf(string id) => Prefix(id, 3);

    /// <summary>A 0.6 id without its tag, "day.site.rerolls.n": the id the offer in its place had before 0.6 (an older id comes back as it is).</summary>
    public static string LegacyIdOf(string id) => Prefix(id, 4);

    static string Prefix(string id, int parts)
    {
        int dots = 0;
        for (int i = 0; i < id.Length; i++)
            if (id[i] == '.' && ++dots == parts) return id[..i];
        return id;
    }

    /// <summary>The last part of a 0.6 id: a short hash of the kind, the target and the contract (FNV-1a, 6 hex digits; stable in every run).</summary>
    public static string TagOf(QuestKind kind, string target, string contract)
    {
        uint h = 2166136261;
        foreach (char ch in $"{(int)kind}|{target}|{contract}") { h ^= ch; h *= 16777619; }
        return (h & 0xFFFFFF).ToString("x6");
    }
}

/// <summary>An accepted quest and its progress (design §6 "Accepted quests", "Progress").</summary>
public sealed class Quest
{
    public required Offer Offer { get; init; }
    public double AcceptedHour { get; init; }
    /// <summary>The days to finish it, as the setting was when it was accepted (0.4; 0: a quest accepted before, which follows the setting).</summary>
    public int Days { get; set; }
    /// <summary>Kills / knock-outs counted, items delivered, or 1 when a boss, camp or escort is done.</summary>
    public int Progress { get; set; }
    /// <summary>Victims already counted (character keys), so one victim counts once.</summary>
    public HashSet<long> Counted { get; } = [];
    /// <summary>Our platoon for this quest (a rival camp, a caravan), else -1.</summary>
    public int Platoon { get; set; } = -1;

    public bool Done => Progress >= Offer.Count;
    public double DueHour(int days) => AcceptedHour + days * 24.0;
    /// <summary>When it runs out: its own days, or the setting's for a quest accepted before 0.4.</summary>
    public double DueHour(Tuning t) => DueHour(Days > 0 ? Days : t.DaysPerQuest);
}

/// <summary>Who went down, as the quests compare it: a persistent key and string ids (faction, race, character record).</summary>
public readonly record struct Victim(long Key, string Faction, string Race, string Record, int Platoon);
