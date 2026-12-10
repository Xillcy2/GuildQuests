namespace GuildQuests.Core;

/// <summary>Bringing older progress onto the trial floors (0.5). Pure.</summary>
public static class Conversion
{
    /// <summary>
    /// A 0.4 (or older) save: its seals were won by quests, so they become quest done; the rank becomes wins (its threshold), given to the guilds sealed
    /// earliest, the rest credited without a guild; the bank is paid in.
    /// </summary>
    public static void FromCharter(GuildState s)
    {
        foreach (var (site, hour) in s.Seals) s.QuestDone.TryAdd(site, hour);
        s.Seals.Clear();
        s.Credited = 0;
        Grant(s, s.QuestDone);
        if (s.Bank > 0) { s.Standing = s.Standing with { Reputation = s.Standing.Reputation + s.Bank }; s.Bank = 0; }
        s.FloorsLoaded = true;
    }

    /// <summary>Trials turned on in a game that had them off: the rank reached becomes wins, from the guilds with a quest done earliest.</summary>
    public static void TrialsTurnedOn(GuildState s)
    {
        if (s.Wins >= Ladder.WinsFor(s.Standing.Rank)) return;
        Grant(s, s.QuestDone);
        if (s.Bank > 0) { s.Standing = s.Standing with { Reputation = s.Standing.Reputation + s.Bank }; s.Bank = 0; }
    }

    static void Grant(GuildState s, IReadOnlyDictionary<int, double> from)
    {
        int want = Ladder.WinsFor(s.Standing.Rank) - s.Wins;
        foreach (var (site, hour) in from.Where(kv => !s.Seals.ContainsKey(kv.Key)).OrderBy(kv => kv.Value).ThenBy(kv => kv.Key))
        {
            if (want <= 0) break;
            s.Seals[site] = hour;
            want--;
        }
        if (want > 0) s.Credited += want;
    }
}
