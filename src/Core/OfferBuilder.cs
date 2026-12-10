namespace GuildQuests.Core;

/// <summary>
/// Something a board could offer (design §6 "Offer kinds"), from the world (a faction, an animal race, an item, a boss, a spot for a camp, a guild to
/// escort to) or from contracts.json. <see cref="Anywhere"/>: not limited by reach (contracts, escorts, camps placed by the mod).
/// <see cref="Count"/>, <see cref="Cats"/>, <see cref="Rep"/>: fixed values (contracts), 0 = the rules choose. <see cref="Value"/>: an item's price.
/// <see cref="Weight"/>: how likely it is picked against the others of its kind (an item the region's shops sell: 2).
/// </summary>
public sealed record Candidate(QuestKind Kind, string Target, string Name, float X, float Z, double Danger = 1, Rank MinRank = Rank.F,
    bool Anywhere = false, int Value = 0, int Count = 0, int Cats = 0, int Rep = 0, string Contract = "", int Destination = -1, int Weight = 1);

/// <summary>One guild's board for one day: who asks, where, the rank, the re-rolls taken, and what could be offered.</summary>
public sealed record BoardRequest(int Site, float X, float Z, int Day, int Rerolls, Rank Rank, IReadOnlyList<Candidate> Candidates);

/// <summary>
/// Rolls a board (design §6 "Daily offers"): up to <see cref="Tuning.OffersPerDay"/> offers, the kinds in a seeded order so a board mixes them, each
/// a different target, all from <c>roll(n)</c> (the system feeds it <c>Rng.Hash(seed, key, purpose, n)</c>, key = day, site and re-rolls), so a
/// reload shows the same board. Pure.
/// </summary>
public static class OfferBuilder
{
    /// <summary>Kill and hunt counts per rank (min, max).</summary>
    static readonly (int Min, int Max)[] KillCount = [(3, 5), (4, 6), (5, 8), (6, 10), (8, 12), (10, 15), (12, 20)];
    static readonly (int Min, int Max)[] HuntCount = [(2, 4), (3, 5), (4, 6), (5, 8), (6, 10), (8, 12), (10, 15)];
    /// <summary>Goods per item quest and rank (min, max): a delivery, not one item (rank F asked for "1 Fabrics" when the count came from the reward).</summary>
    static readonly (int Min, int Max)[] BringCount = [(3, 6), (4, 8), (5, 10), (6, 12), (8, 15), (10, 20), (12, 25)];
    /// <summary>An item quest pays at least the goods' price and this much on top, so buying the goods to hand them in still earns a little.</summary>
    public const double GoodsMarkup = 1.3;
    /// <summary>Bosses from rank C (design §6).</summary>
    public const Rank BossFrom = Rank.C;
    /// <summary>
    /// The most dangerous target (<see cref="Rewards.DangerOf"/> band) a world quest may have at each rank F..S: F easy (combat level up to 25), one
    /// band more per rank, B and up anything. Without it a rank F board near Catun asked for Leviathans and Skeleton Legion. Contracts are exempt:
    /// they carry their own rank.
    /// </summary>
    public static readonly double[] MaxDanger = [1.0, 1.25, 1.5, 1.75, 2.0, 2.0, 2.0];

    /// <summary>Whether a board of <paramref name="rank"/> may offer <paramref name="c"/> (rank lock, bosses from C, danger by rank; not reach).</summary>
    public static bool Allowed(Candidate c, Rank rank) =>
        c.MinRank <= rank
        && !(c.Kind == QuestKind.Boss && rank < BossFrom && c.Contract.Length == 0)
        && (c.Contract.Length > 0 || c.Danger <= MaxDanger[(int)rank] + 1e-9);

    public static List<Offer> Build(BoardRequest q, Tuning t, Func<int, ulong> roll)
    {
        var home = Zones.Of(q.X, q.Z);
        int reach = t.ReachOf(q.Rank);
        var pools = new SortedDictionary<QuestKind, List<Candidate>>();
        foreach (var c in q.Candidates)
        {
            if (!Allowed(c, q.Rank)) continue;
            if (!c.Anywhere && Zones.Distance(home, Zones.Of(c.X, c.Z)) > reach) continue;
            (pools.TryGetValue(c.Kind, out var list) ? list : pools[c.Kind] = []).Add(c);
        }
        foreach (var list in pools.Values)       // a fixed order first: the world's lists come from dictionaries
            list.Sort((a, b) => string.CompareOrdinal(a.Target, b.Target) is var x and not 0 ? x : string.CompareOrdinal(a.Contract, b.Contract));

        var kinds = pools.Keys.ToList();
        int n = 0;
        for (int i = kinds.Count - 1; i > 0; i--)
        {
            int j = (int)(roll(n++) % (ulong)(i + 1));
            (kinds[i], kinds[j]) = (kinds[j], kinds[i]);
        }

        var offers = new List<Offer>();
        int next = 0;
        while (offers.Count < t.OffersPerDay && kinds.Count > 0)
        {
            next %= kinds.Count;
            var kind = kinds[next];
            var pool = pools[kind];
            var c = Pick(pool, roll(n++));
            pool.Remove(c);
            if (pool.Count == 0) kinds.RemoveAt(next); else next++;
            offers.Add(Make(q, c, offers.Count, roll(n++), home, reach, t));
        }
        return offers;
    }

    /// <summary>A weighted pick (weights below 1 count as 1).</summary>
    static Candidate Pick(List<Candidate> pool, ulong r)
    {
        long total = pool.Sum(c => (long)Math.Max(1, c.Weight));
        long at = (long)(r % (ulong)total);
        foreach (var c in pool)
        {
            at -= Math.Max(1, c.Weight);
            if (at < 0) return c;
        }
        return pool[^1];
    }

    static Offer Make(BoardRequest q, Candidate c, int index, ulong r, (int X, int Z) home, int reach, Tuning t)
    {
        int zones = Zones.Distance(home, Zones.Of(c.X, c.Z));
        double edge = c.Anywhere || reach == int.MaxValue ? Math.Min(1, zones / 10.0) : reach == 0 ? 0 : (double)zones / reach;
        var (cats, rep) = c.Kind == QuestKind.Courier ? Rewards.Letter(q.Rank, zones, t) : Rewards.For(c.Kind, q.Rank, c.Danger, edge, t);
        int count = c.Count;
        if (count <= 0)
        {
            (int Min, int Max) range = c.Kind switch
            {
                QuestKind.KillFaction => KillCount[(int)q.Rank], QuestKind.HuntAnimal => HuntCount[(int)q.Rank], QuestKind.BringItems => BringCount[(int)q.Rank], _ => (1, 1),
            };
            count = range.Min + (int)(r % (ulong)(range.Max - range.Min + 1));
            if (c.Kind is QuestKind.KillFaction or QuestKind.HuntAnimal)
            {
                double size = 0.8 + 0.4 * (count - range.Min) / Math.Max(1, range.Max - range.Min);
                cats = (int)Math.Round(cats * size / 10) * 10;
                rep = Math.Max(1, (int)Math.Round(rep * size));
            }
            if (c.Kind == QuestKind.BringItems) cats = Math.Max(cats, (int)Math.Round(count * Math.Max(1, c.Value) * GoodsMarkup / 10) * 10);
        }
        if (c.Cats > 0) cats = (int)Math.Round(c.Cats * t.CatsMultiplier / 10) * 10;
        if (c.Rep > 0) rep = Math.Max(1, (int)Math.Round(c.Rep * t.RepMultiplier));
        string id = $"{q.Day}.{q.Site}.{q.Rerolls}.{index}.{Offer.TagOf(c.Kind, c.Target, c.Contract)}";
        return new Offer(id, q.Site, c.Kind, c.Target, c.Name, count, c.X, c.Z, cats, rep, c.MinRank, c.Contract, c.Destination);
    }
}
