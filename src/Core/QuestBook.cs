namespace GuildQuests.Core;

/// <summary>Everything the guild remembers for one save (design §9 "Save data"). The milestones add their parts in their own files.</summary>
public sealed partial class GuildState
{
    public Standing Standing { get; set; } = Standing.Start;
    public List<Quest> Quests { get; } = [];
    /// <summary>Re-rolls taken per guild site, with the game day they count for.</summary>
    public Dictionary<int, (int Day, int Count)> Rerolls { get; } = [];
    /// <summary>Offer ids accepted (they carry their day; older days are dropped at the day's change).</summary>
    public HashSet<string> Taken { get; } = [];
    /// <summary>Towns (TOWN record ids) whose guild staff the mod placed itself, or found the game had made (design §4): never placed twice.</summary>
    public HashSet<string> StaffPlaced { get; } = [];
    /// <summary>One active rank trial's guild and the examiner faction relation to restore when it ends; -1 means none.</summary>
    public int TrialSite { get; set; } = -1;
    public float TrialPreviousRelation { get; set; }
    /// <summary>The game hour the running trial started (NaN: none, or a trial saved before 2026-11-07: the next step sets it).</summary>
    public double TrialStartedHour { get; set; } = double.NaN;

    public int RerollsToday(int site, int day) => Rerolls.TryGetValue(site, out var r) && r.Day == day ? r.Count : 0;

    /// <summary>A new day: yesterday's taken offers and re-rolls are forgotten.</summary>
    public void NewDay(int day)
    {
        Taken.RemoveWhere(id => Offer.DayOf(id) != day);
        foreach (int site in Rerolls.Keys.ToList())
            if (Rerolls[site].Day != day) Rerolls.Remove(site);
    }
}

/// <summary>Why an action on the board did not happen.</summary>
public enum BoardRefusal { None, NoLicence, Full, Taken, Unknown, NotDone, NothingToGive, NoMoney, WrongRank, AlreadyHeld }

/// <summary>The quest rules (design §6 "Accepted quests", "Progress"). Pure: the system gives it the facts (licence, cats, items) and applies the results.</summary>
public static class QuestBook
{
    public static BoardRefusal Accept(GuildState s, Offer offer, double hour, bool licence, Tuning t)
    {
        if (!licence) return BoardRefusal.NoLicence;
        if (Taken(s, offer)) return BoardRefusal.Taken;
        if (HeldElsewhere(s, offer) is not null) return BoardRefusal.AlreadyHeld;
        if (s.Quests.Count >= t.MaxAccepted) return BoardRefusal.Full;
        if (offer.Rank > s.Standing.Rank) return BoardRefusal.WrongRank;
        s.Quests.Add(new Quest { Offer = offer, AcceptedHour = hour, Days = t.DaysPerQuest });
        s.Taken.Add(offer.Id);
        return BoardRefusal.None;
    }

    /// <summary>
    /// Whether <paramref name="offer"/> was taken: its id is taken today or held. A quest taken today under a pre-0.6 id ("day.site.rerolls.n", saved
    /// before the update) matches the 0.6 id it would have now (the same id with its own tag), and a pre-0.6 id taken and handed in today matches the
    /// offer in its place, as before 0.6.
    /// </summary>
    public static bool Taken(GuildState s, Offer offer) =>
        s.Taken.Contains(offer.Id) || s.Taken.Contains(Offer.LegacyIdOf(offer.Id))
        || s.Quests.Any(q => q.Offer.Id == offer.Id || $"{q.Offer.Id}.{Offer.TagOf(q.Offer.Kind, q.Offer.Target, q.Offer.Contract)}" == offer.Id);

    /// <summary>
    /// The held quest that already asks for what <paramref name="offer"/> asks (0.6): a boss you hold a bounty on, or a contract you hold, taken at another
    /// board (both are offered by every board in reach; one kill counted for both and was paid twice). Null when none.
    /// </summary>
    public static Quest? HeldElsewhere(GuildState s, Offer offer) => s.Quests.FirstOrDefault(q => q.Offer.Id != offer.Id
        && (offer.Kind == QuestKind.Boss && q.Offer.Kind == QuestKind.Boss && q.Offer.Target == offer.Target
            || offer.Contract.Length > 0 && q.Offer.Contract == offer.Contract));

    /// <summary>Dropped: removed, no penalty.</summary>
    public static Quest? Drop(GuildState s, string offerId)
    {
        var q = s.Quests.Find(x => x.Offer.Id == offerId);
        if (q is not null) s.Quests.Remove(q);
        return q;
    }

    /// <summary>Quests past their own time limit: removed, reputation lost for each (from the bank first; never a rank).</summary>
    public static List<Quest> Expire(GuildState s, double hour, Tuning t)
    {
        var late = s.Quests.Where(q => hour > q.DueHour(t)).ToList();
        foreach (var q in late)
        {
            s.Quests.Remove(q);
            s.Gain(-t.ExpiryPenalty, t);
        }
        return late;
    }

    /// <summary>Whether a victim is what <paramref name="q"/> asks for.</summary>
    public static bool Matches(Quest q, in Victim v) => q.Offer.Kind switch
    {
        QuestKind.KillFaction => v.Faction == q.Offer.Target,
        QuestKind.HuntAnimal => v.Race == q.Offer.Target,
        QuestKind.Boss => v.Record == q.Offer.Target,
        QuestKind.RivalCamp => q.Platoon >= 0 && v.Platoon == q.Platoon,
        _ => false,
    };

    /// <summary>A victim the player's side downed or killed: each matching quest counts it once. The quests that moved on.</summary>
    public static List<Quest> Downed(GuildState s, in Victim v)
    {
        var moved = new List<Quest>();
        foreach (var q in s.Quests)
            if (!q.Done && Matches(q, v) && q.Counted.Add(v.Key))
            {
                q.Progress++;
                moved.Add(q);
            }
        return moved;
    }

    /// <summary>How many more items an item quest needs.</summary>
    public static int Wanted(Quest q) => q.Offer.Kind == QuestKind.BringItems ? Math.Max(0, q.Offer.Count - q.Progress) : 0;

    /// <summary>Items handed in (part hand-ins allowed); the number taken.</summary>
    public static int Deliver(Quest q, int have)
    {
        int take = Math.Min(have, Wanted(q));
        q.Progress += take;
        return take;
    }

    /// <summary>A quest that can no longer be done (its caravan was lost): removed, <paramref name="penalty"/> reputation lost (never a rank).</summary>
    public static Quest? Fail(GuildState s, string offerId, int penalty, Tuning t)
    {
        var q = s.Quests.Find(x => x.Offer.Id == offerId);
        if (q is null) return null;
        s.Quests.Remove(q);
        s.Gain(-penalty, t);
        return q;
    }

    /// <summary>
    /// The accepted quests with less than <paramref name="hours"/> game hours left (for the deadline warning). 0.6: done ones too: a quest that is done
    /// but not handed in still runs out and costs reputation, and was the one quest never warned about.
    /// </summary>
    public static IEnumerable<Quest> DueSoon(GuildState s, double hour, Tuning t, double hours = 24) =>
        s.Quests.Where(q => q.DueHour(t) - hour is var left && left > 0 && left < hours);

    /// <summary>
    /// Quests that can no longer be done through no fault of yours (0.6: a boss someone else killed or locked up, a letter or caravan for a guild that
    /// is gone): removed with no reputation lost. <paramref name="why"/> gives the reason, or null to keep the quest. Done quests are never voided.
    /// </summary>
    public static List<(Quest Quest, string Why)> Void(GuildState s, Func<Quest, string?> why)
    {
        var gone = new List<(Quest, string)>();
        foreach (var q in s.Quests.Where(q => !q.Done).ToList())
            if (why(q) is { Length: > 0 } reason) { s.Quests.Remove(q); gone.Add((q, reason)); }
        return gone;
    }

    /// <summary>
    /// A done quest handed in: removed, reputation added (through the bank), counted in the journey; the reward to pay, or null when not done.
    /// <paramref name="bonus"/>: x1.5 for the first job done for a guild (0.4: its first seal; 0.5: <see cref="FirstQuestHere"/>).
    /// </summary>
    public static (int Cats, int Rep)? Complete(GuildState s, string offerId, Tuning t, double bonus = 1)
    {
        var q = s.Quests.Find(x => x.Offer.Id == offerId);
        if (q is null || !q.Done) return null;
        s.Quests.Remove(q);
        int cats = (int)Math.Round(q.Offer.Cats * bonus / 10) * 10, rep = Math.Max(1, (int)Math.Round(q.Offer.Rep * bonus));
        s.Gain(rep, t);
        s.QuestsDone++;
        return (cats, rep);
    }

    /// <summary>
    /// Whether handing in <paramref name="q"/> is the first job done for one of its guilds (0.5; then it pays <see cref="CharterRules.SealBonus"/>):
    /// the guild that posted it, or a letter's or caravan's destination, with no job done there yet.
    /// </summary>
    public static bool FirstQuestHere(GuildState s, Quest q) => CharterRules.SealsOf(q.Offer).Any(site => !s.QuestDone.ContainsKey(site));
}
