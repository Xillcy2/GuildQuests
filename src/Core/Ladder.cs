namespace GuildQuests.Core;

/// <summary>The examiners' fighting style at a guild (0.5): from the faction ruling its town, as the hall's look (<see cref="HallPlans"/>).</summary>
public enum ExaminerStyle { Frontier, Shek, HolyNation, UnitedCities, Swamp }

/// <summary>
/// The trial ladder (0.5): twenty fights, one per guild. Fight n is the player's (wins + 1)th. Promotions at 1, 2, 4, 7, 12 and 20 wins; each fight
/// needs a reputation bar (the 0.4 rank starts, spread evenly over each rank's fights); its examiners' skill rises 15 → 85 and their gear by the rank the
/// fight counts toward. Pure.
/// </summary>
public static class Ladder
{
    public const int Fights = CharterRules.Guilds;
    /// <summary>Wins at which each rank F..S is reached.</summary>
    static readonly int[] RankWins = [0, 1, 2, 4, 7, 12, 20];

    public static int WinsFor(Rank r) => RankWins[(int)r];

    public static Rank RankFor(int wins)
    {
        var r = Rank.F;
        while (Ranks.Next(r) is { } n && wins >= WinsFor(n)) r = n;
        return r;
    }

    /// <summary>The rank fight <paramref name="n"/> (1..20) counts toward: the first rank whose win count is at least n.</summary>
    public static Rank TowardOf(int n)
    {
        n = Math.Clamp(n, 1, Fights);
        var r = Rank.E;
        while (WinsFor(r) < n) r++;
        return r;
    }

    /// <summary>
    /// The reputation fight <paramref name="n"/> needs (n past 20 = fight 20): within the rank it counts toward, the even steps from the previous rank's
    /// start to this rank's start, rounded to 10. Fight 1 needs 100, fight 20 needs 2,500.
    /// </summary>
    public static int BarOf(int n)
    {
        n = Math.Clamp(n, 1, Fights);
        var to = TowardOf(n);
        var from = to - 1;
        int first = WinsFor(from) + 1, last = WinsFor(to);
        int lo = Ranks.StartOf(from), hi = Ranks.StartOf(to);
        if (from == Rank.F) lo = 0;
        double step = (hi - lo) / (double)(last - first + 1);
        return (int)(Math.Round((lo + step * (n - first + 1)) / 10.0, MidpointRounding.AwayFromZero) * 10);
    }

    /// <summary>The examiners' combat skill at fight <paramref name="n"/>: 15 at fight 1, 85 at fight 20, even steps.</summary>
    public static int SkillOf(int n) => (int)Math.Round(15 + 70 * (Math.Clamp(n, 1, Fights) - 1) / (double)(Fights - 1));

    /// <summary>The gear band of fight <paramref name="n"/>: 0 toward E/D (light gear, fists and clubs), 1 toward C/B, 2 toward A/S.</summary>
    public static int GearBandOf(int n) => TowardOf(n) switch { Rank.E or Rank.D => 0, Rank.C or Rank.B => 1, _ => 2 };

    public static ExaminerStyle StyleOf(HallTheme t) => t switch
    {
        HallTheme.Trophy => ExaminerStyle.Shek, HallTheme.Orderly => ExaminerStyle.HolyNation, HallTheme.Rich => ExaminerStyle.UnitedCities,
        HallTheme.Hideout => ExaminerStyle.Swamp, _ => ExaminerStyle.Frontier,
    };

    public static string StyleName(ExaminerStyle s) => s switch
    {
        ExaminerStyle.Shek => "Shek", ExaminerStyle.HolyNation => "Holy Nation", ExaminerStyle.UnitedCities => "United Cities",
        ExaminerStyle.Swamp => "swamp", _ => "frontier",
    };
}
