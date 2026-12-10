namespace GuildQuests.Core;

/// <summary>Guild ranks, lowest first.</summary>
public enum Rank { F, E, D, C, B, A, S }

/// <summary>The rank ladder (design §7): the reputation each rank starts at; a rank's cap is the next rank's start.</summary>
public static class Ranks
{
    static readonly int[] Start = [0, 100, 300, 600, 1000, 1600, 2500];

    /// <summary>The reputation at which <paramref name="r"/> is reached: F 0, E 100, D 300, C 600, B 1000, A 1600, S 2500.</summary>
    public static int StartOf(Rank r) => Start[(int)r];

    /// <summary>The rank above, or null at S.</summary>
    public static Rank? Next(Rank r) => r == Rank.S ? null : r + 1;

    /// <summary>With trials off, where the rank's reputation ends (the next rank's start); null at S (no cap). 0.5: trials on have no cap.</summary>
    public static int? CapOf(Rank r) => Next(r) is { } n ? StartOf(n) : null;

    /// <summary>A rank from its letter ("F".."S", any case).</summary>
    public static bool TryParse(string? s, out Rank r)
    {
        r = Rank.F;
        if (s is not { Length: 1 }) return false;
        int i = "FEDCBAS".IndexOf(char.ToUpperInvariant(s[0]));
        if (i < 0) return false;
        r = (Rank)i;
        return true;
    }
}

/// <summary>The player's guild standing: reputation and rank, for the whole player faction, one per save (design §5).</summary>
public sealed record Standing(int Reputation, Rank Rank)
{
    public static readonly Standing Start = new(0, Rank.F);

    /// <summary>Reputation gained (negative: lost); never below the rank's start. Without trials the rank goes up at each threshold it passes.</summary>
    public Standing Gain(int amount, bool trials)
    {
        int rep = Math.Max(Ranks.StartOf(Rank), Reputation + amount);
        var rank = Rank;
        if (!trials) while (Ranks.Next(rank) is { } n && rep >= Ranks.StartOf(n)) rank = n;
        return new(rep, rank);
    }

    /// <summary>How far from the rank's start to its cap, 0..1 (1 at S).</summary>
    public double Progress => Ranks.CapOf(Rank) is { } cap
        ? Math.Clamp((Reputation - Ranks.StartOf(Rank)) / (double)(cap - Ranks.StartOf(Rank)), 0, 1) : 1;
}
