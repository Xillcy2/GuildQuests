namespace GuildQuests.Core;

/// <summary>
/// The Guild Charter (0.4, 2026-11-08; 0.5 trial floors): one seal per guild house. 0.5: a job finished for a guild opens its trial floor and the seal
/// is the trial fight won there (one fight per guild, ranks by wins: <see cref="Ladder"/>); with trials off the charter counts the guilds served. Pure:
/// the system gives it the counts and applies results.
/// </summary>
public static class CharterRules
{
    public const int Guilds = 20;

    /// <summary>The first job finished for a guild pays this much more (cats and reputation).</summary>
    public const double SealBonus = 1.5;

    /// <summary>The guilds a finished quest counts for: the guild that posted it, and for a letter or a caravan the guild it went to.</summary>
    public static IEnumerable<int> SealsOf(Offer o)
    {
        yield return o.Site;
        if (o.Kind is QuestKind.Courier or QuestKind.Escort && o.Destination >= 0 && o.Destination != o.Site) yield return o.Destination;
    }

    /// <summary>A charter milestone: the count (wins, or guilds with a quest done with trials off) it takes, the title it gives and what it changes.</summary>
    public sealed record Milestone(int Count, string Title, string Perk);

    public static readonly Milestone[] Milestones =
    [
        new(5, "Wayfarer", "re-rolls cost half"),
        new(10, "Pathfinder", "every board looks one zone further for quests"),
        new(15, "Envoy", "every quest pays 15% more cats"),
        new(20, "Grand Charter", $"a purse of {GrandPurse:N0} cats, free re-rolls and the title of Guildmaster"),
    ];

    public const int GrandPurse = 20000;

    /// <summary>How many milestones <paramref name="seals"/> reach (0..4).</summary>
    public static int Reached(int seals) => Milestones.Count(m => seals >= m.Count);

    /// <summary>The title the charter gives (empty below 5 seals).</summary>
    public static string TitleOf(int seals) => seals >= Guilds ? "Guildmaster" : Milestones.LastOrDefault(m => seals >= m.Count)?.Title ?? "";

    /// <summary>The settings a board rolls with at <paramref name="seals"/>: one zone more reach from 10, 15% more cats from 15.</summary>
    public static Tuning Board(Tuning t, int seals) => t with
    {
        Reach = seals >= 10 ? [.. t.Reach.Select(r => r + 1)] : t.Reach,
        CatsMultiplier = seals >= 15 ? t.CatsMultiplier * 1.15 : t.CatsMultiplier,
    };

    /// <summary>A re-roll's price: half from 5 seals (rounded to 10 cats), free with the Grand Charter.</summary>
    public static int RerollCost(Tuning t, int seals) => seals >= Guilds ? 0 : seals >= 5 ? (int)Math.Round(t.RerollCost / 20.0) * 10 : t.RerollCost;

    /// <summary>The 20 guild towns as the generator places them (SiteTable), for a guild the world does not have (its own name is then unknown).</summary>
    public static readonly string[] Labels =
    [
        "Admag", "Mongrel", "Drifter's Last", "Squin", "Clownsteady", "Stack", "The Hub", "Shark", "Blister Hill", "Bad Teeth",
        "Tiny Settlement", "Catun", "Fish Isle", "Mourn", "Stoat", "Heng", "Sho-Battai", "Heft", "Black Scratch", "Bark",
    ];
}

/// <summary>
/// Reputation with a bank (0.4): reputation earned while it is held at a rank's cap (a trial due, or the charter lacks the seals) is kept in the bank and
/// paid in after the promotion; a loss takes from the bank first. Before, everything above the cap was thrown away. Pure.
/// </summary>
public static class Progression
{
    /// <summary>
    /// <paramref name="amount"/> gained (negative: lost) with <paramref name="bank"/> held. Without trials the rank rises at each threshold up to
    /// <paramref name="limit"/> (the seals' highest rank); with trials, or at the limit, reputation stops at the cap and the rest goes to the bank.
    /// Never below the rank's start; a rank is never lost.
    /// </summary>
    public static (Standing Standing, int Bank) Apply(Standing s, int bank, int amount, bool trials, Rank limit)
    {
        bank = Math.Max(0, bank);
        if (amount < 0)
        {
            int fromBank = Math.Min(bank, -amount);
            bank -= fromBank;
            amount += fromBank;
        }
        int rep = Math.Max(Ranks.StartOf(s.Rank), s.Reputation + amount);
        var rank = s.Rank;
        if (!trials) while (Ranks.Next(rank) is { } n && n <= limit && rep >= Ranks.StartOf(n)) rank = n;
        if (Ranks.CapOf(rank) is { } cap && (trials || rank >= limit) && rep > cap)
        {
            bank += rep - cap;
            rep = cap;
        }
        return (new Standing(rep, rank), bank);
    }
}

/// <summary>
/// Letters (0.4): a board posts a letter for another guild, the nearest ones you still need first (0.5: no job done there yet, else not yet won),
/// within a distance the rank can travel. Delivered at that guild's board; it pays by distance. Pure.
/// </summary>
public static class LetterRules
{
    /// <summary>Zones a letter may go at each rank F..S.</summary>
    static readonly int[] MaxZones = [4, 6, 9, 12, 16, 24, 64];
    public const int Choices = 3;

    public static int MaxZonesOf(Rank r) => MaxZones[(int)r];

    /// <summary>
    /// The guild a letter goes to on <paramref name="day"/> from <paramref name="site"/>: among the other guilds within the rank's distance, the
    /// <see cref="Choices"/> nearest not <c>Done</c> (or the nearest at all when every one is), one chosen by the day and the site. -1: none.
    /// </summary>
    public static int Pick(IEnumerable<(int Site, int Zones, bool Done)> others, Rank rank, int day, int site)
    {
        var within = others.Where(x => x.Site != site && x.Zones <= MaxZonesOf(rank)).ToList();
        var pool = within.Where(x => !x.Done).ToList();
        if (pool.Count == 0) pool = within;
        var near = pool.OrderBy(x => x.Zones).ThenBy(x => x.Site).Take(Choices).ToList();
        if (near.Count == 0) return -1;
        return near[(int)((uint)(day * 17 + site * 5) % (uint)near.Count)].Site;
    }
}

/// <summary>
/// The charter's part of the guild state (0.4): the seals won (guild site, game hour), the guilds a character of yours reached, the reputation bank,
/// the milestones already announced, the quests handed in. <see cref="Fallen"/> is not saved: the system works it out from the world each step.
/// </summary>
public sealed partial class GuildState
{
    public Dictionary<int, double> Seals { get; } = [];
    public HashSet<int> Visited { get; } = [];
    /// <summary>Guilds gone from the world (their house missing, or their town now ruins): their seals are honoured. Run time only.</summary>
    public HashSet<int> Fallen { get; } = [];
    public int Bank { get; set; }
    public int MilestonesAnnounced { get; set; }
    public int QuestsDone { get; set; }

    /// <summary>Guilds whose fight is won (0.5; an honoured fallen guild is added to <see cref="Seals"/> when first found fallen).</summary>
    public int SealCount => Seals.Count;

    public bool HasSeal(int site) => Seals.ContainsKey(site);

    /// <summary>What the charter's perks and milestones count: wins with trials on, guilds with a quest done with trials off (0.4's seals).</summary>
    public int PerkCount(Tuning t) => t.Trials ? Wins : QuestDone.Count;

    /// <summary>Trials off: the highest rank the quest-done count allows (0.4's seal limit, steps 1/2/4/7/12/20). Trials on: S (no limit).</summary>
    public Rank Limit(Tuning t) => t.Trials ? Rank.S : Ladder.RankFor(QuestDone.Count);

    /// <summary>Reputation gained or lost. Trials on: no cap, no bank, rank untouched (wins promote). Trials off: 0.4's climb and bank.</summary>
    public void Gain(int amount, Tuning t)
    {
        if (t.Trials) { Standing = new Standing(Math.Max(Ranks.StartOf(Standing.Rank), Standing.Reputation + amount), Standing.Rank); return; }
        (Standing, Bank) = Progression.Apply(Standing, Bank, amount, false, Limit(t));
    }

    /// <summary>Trials off, after the quest-done count rose: the rank catches up and the bank is paid in as far as the new limit allows.</summary>
    public void Settle(Tuning t)
    {
        if (t.Trials) { if (Bank > 0) { Standing = Standing with { Reputation = Standing.Reputation + Bank }; Bank = 0; } return; }
        (Standing, Bank) = Progression.Apply(Standing, 0, Bank, false, Limit(t));
    }

    /// <summary>The seals <paramref name="sites"/> win that were not won yet (an honoured guild is won for real here too), at <paramref name="hour"/>.</summary>
    public List<int> Award(IEnumerable<int> sites, double hour)
    {
        var won = new List<int>();
        foreach (int s in sites)
            if (s is >= 0 and < CharterRules.Guilds && Seals.TryAdd(s, hour)) won.Add(s);
        return won;
    }

    /// <summary>The game hour the charter began: the first job done for a guild or the first fight won (NaN: none yet).</summary>
    public double CharterStartHour => Seals.Count + QuestDone.Count == 0 ? double.NaN : Seals.Values.Concat(QuestDone.Values).Min();
}
