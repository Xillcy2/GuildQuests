namespace GuildQuests.Core;

/// <summary>
/// Every number the rules read (design §9 settings). One immutable copy, replaced whole when the player changes a setting; the guild system copies
/// <see cref="Current"/> in its serial Inputs step.
/// </summary>
public sealed record Tuning
{
    internal static volatile Tuning Current = new();

    public int OffersPerDay { get; init; } = 5;
    public int MaxAccepted { get; init; } = 3;
    public int DaysPerQuest { get; init; } = 5;
    public int RerollCost { get; init; } = 300;
    public int LicencePrice { get; init; } = 800;
    public double CatsMultiplier { get; init; } = 1;
    public double RepMultiplier { get; init; } = 1;
    /// <summary>Show guild houses and accepted field-quest targets on the world map.</summary>
    public bool MapPins { get; init; } = true;
    /// <summary>Reputation lost when an accepted quest runs out of time.</summary>
    public int ExpiryPenalty { get; init; } = 10;
    /// <summary>Rank trials on (0.5): one trial fight per guild, ranks by wins (Ladder). Off: ranks go up at the reputation thresholds.</summary>
    public bool Trials { get; init; } = true;
    /// <summary>Reach in zones from the guild's zone, ranks F..A (S: the whole map). F 1 = the guild's zone and its 8 neighbours.</summary>
    public int[] Reach { get; init; } = [1, 2, 2, 3, 3, 5];
    /// <summary>Up to this much more (0.5 = +50 %) for a target at the edge of reach.</summary>
    public double DistanceBonus { get; init; } = 0.5;
    public double AmbushChance { get; init; } = 0.6;
    public bool Robbers { get; init; } = true;
    public double RobberyShare { get; init; } = 0.2;
    public int RobberyMinimum { get; init; } = 200;
    public double RobberyCooldownDays { get; init; } = 3;
    public int MaxSpawnedSquads { get; init; } = 6;
    /// <summary>0.5: game hours after a lost trial fight before that guild's warden lets you up again.</summary>
    public double RetryHours { get; init; } = 24;
    /// <summary>0.5: the stair warden turns back anyone of yours not cleared for the trial floor.</summary>
    public bool StairGuard { get; init; } = true;

    /// <summary>Zones a board at <paramref name="r"/> reaches; int.MaxValue at S.</summary>
    public int ReachOf(Rank r) => r == Rank.S ? int.MaxValue : Reach[Math.Min((int)r, Reach.Length - 1)];

    public string Describe() =>
        $"{OffersPerDay} offers/day, {MaxAccepted} at once, {DaysPerQuest} days each, re-roll {RerollCost}, licence {LicencePrice}, cats x{CatsMultiplier:0.##}, "
        + $"reputation x{RepMultiplier:0.##}, trials {(Trials ? "on" : "off")}, reach {string.Join("/", Reach)}, stair guard {(StairGuard ? "on" : "off")}, retry {RetryHours:0} h, robbers {(Robbers ? "on" : "off")}, map pins {(MapPins ? "on" : "off")}";
}

/// <summary>Quest rewards (design §6 "Rewards"): cats = base(kind) x rank x danger x distance, reputation likewise, both x the settings.</summary>
public static class Rewards
{
    //                                       Kill  Hunt  Bring Boss  Camp  Escort Letter
    static readonly int[] CatsBase =        [400,  300,  350,  800,  500,  600,   250];
    static readonly int[] RepBase =         [16,   14,   15,   20,   18,   18,    12];
    //                                       F    E    D   C   B   A   S
    static readonly double[] CatsRank =     [1,   2,   4,  7,  12, 25, 50];
    static readonly double[] RepRank =      [1,   1.8, 3,  5,  8,  12, 20];

    /// <summary>The danger factor for an average combat level (stats 1..100): banded 0.75 .. 2.0.</summary>
    public static double DangerOf(double level) => level switch
    {
        <= 10 => 0.75, <= 25 => 1.0, <= 40 => 1.25, <= 55 => 1.5, <= 70 => 1.75, _ => 2.0,
    };

    /// <summary>Cats and reputation for a quest; <paramref name="edge"/> = how far toward the edge of reach the target is, 0..1.</summary>
    public static (int Cats, int Rep) For(QuestKind kind, Rank rank, double danger, double edge, Tuning t)
    {
        double far = 1 + t.DistanceBonus * Math.Clamp(edge, 0, 1);
        double d = Math.Clamp(danger, 0.75, 2.0);
        int cats = (int)Math.Round(CatsBase[(int)kind] * CatsRank[(int)rank] * d * far * t.CatsMultiplier / 10) * 10;
        int rep = (int)Math.Round(RepBase[(int)kind] * RepRank[(int)rank] * d * far * t.RepMultiplier);
        return (Math.Max(10, cats), Math.Max(1, rep));
    }

    /// <summary>
    /// A letter (0.4) pays by the road: 20% more cats per zone between the guilds (up to x4) and 10% more reputation (up to x2.5), at an even danger.
    /// </summary>
    public static (int Cats, int Rep) Letter(Rank rank, int zones, Tuning t)
    {
        double far = Math.Min(4, 1 + 0.2 * Math.Max(0, zones)), farRep = Math.Min(2.5, 1 + 0.1 * Math.Max(0, zones));
        int k = (int)QuestKind.Courier;
        int cats = (int)Math.Round(CatsBase[k] * CatsRank[(int)rank] * far * t.CatsMultiplier / 10) * 10;
        int rep = (int)Math.Round(RepBase[k] * RepRank[(int)rank] * farRep * t.RepMultiplier);
        return (Math.Max(10, cats), Math.Max(1, rep));
    }
}
