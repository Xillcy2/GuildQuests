namespace GuildQuests.Core;

/// <summary>Why a guild's stair warden does not let you up (0.5), in the order he checks.</summary>
public enum FloorRefusal { None, TrialsOff, AlreadyWon, NoQuestHere, ReputationShort, Waiting, FightRunning }

/// <summary>
/// The trial floors' part of the guild state (0.5). <see cref="GuildState.Seals"/> (charter section) now holds the guilds whose FIGHT you won, with the
/// hour. Here: the guilds where you finished a quest (site → first hour), wins granted without a fight (old saves), the hour of the last loss per guild,
/// and the current clearance (the guild whose warden let you up, when, and the fighters who went up).
/// </summary>
public sealed partial class GuildState
{
    public Dictionary<int, double> QuestDone { get; } = [];
    public int Credited { get; set; }
    public Dictionary<int, double> LastLoss { get; } = [];
    public int ClearedSite { get; set; } = -1;
    public double ClearedHour { get; set; } = double.NaN;
    /// <summary>Character keys (CharacterId packed, see FloorTrialPart) of the fighters, in the order they reached the floor.</summary>
    public List<long> Fighters { get; } = [];
    /// <summary>True once this save has the 0.5 sections (false right after reading a 0.4 save: <see cref="Conversion"/> runs).</summary>
    public bool FloorsLoaded { get; set; }

    /// <summary>Fights won plus credited wins, at most 20.</summary>
    public int Wins => Math.Min(Ladder.Fights, Seals.Count + Credited);
}

/// <summary>The trial floor rules (0.5). Pure.</summary>
public static class FloorRules
{
    /// <summary>The index of the nearest of <paramref name="foes"/> to <paramref name="from"/> (the first of equals); -1 for none.</summary>
    public static int Nearest(System.Numerics.Vector3 from, IReadOnlyList<System.Numerics.Vector3> foes)
    {
        int best = -1;
        for (int k = 0; k < foes.Count; k++)
            if (best < 0 || System.Numerics.Vector3.DistanceSquared(from, foes[k]) < System.Numerics.Vector3.DistanceSquared(from, foes[best])) best = k;
        return best;
    }

    public const double ClearanceHours = 3;
    public const int FightersPerSide = 3;

    /// <summary>The next fight's number: wins + 1, at most 20 (after 20 wins the remaining guilds fight at fight 20, for the seal only).</summary>
    public static int FightNumber(GuildState s) => Math.Min(Ladder.Fights, s.Wins + 1);

    public static double WaitLeft(GuildState s, int site, double hour, Tuning t) =>
        s.LastLoss.TryGetValue(site, out double h) ? Math.Max(0, h + t.RetryHours - hour) : 0;

    /// <summary>Whether the warden of <paramref name="site"/> lets you up now; the first unmet condition.</summary>
    public static FloorRefusal Check(GuildState s, int site, double hour, Tuning t, bool fightRunning)
    {
        if (!t.Trials) return FloorRefusal.TrialsOff;
        if (s.Seals.ContainsKey(site)) return FloorRefusal.AlreadyWon;
        if (!s.QuestDone.ContainsKey(site)) return FloorRefusal.NoQuestHere;
        if (s.Standing.Reputation < Ladder.BarOf(FightNumber(s))) return FloorRefusal.ReputationShort;
        if (WaitLeft(s, site, hour, t) > 0) return FloorRefusal.Waiting;
        if (fightRunning) return FloorRefusal.FightRunning;
        return FloorRefusal.None;
    }

    public static bool Cleared(GuildState s, int site, double hour) =>
        s.ClearedSite == site && double.IsFinite(s.ClearedHour) && hour - s.ClearedHour <= ClearanceHours;

    public static void Clear(GuildState s, int site, double hour)
    {
        s.ClearedSite = site;
        s.ClearedHour = hour;
        s.Fighters.Clear();
    }

    public static void EndClearance(GuildState s)
    {
        s.ClearedSite = -1;
        s.ClearedHour = double.NaN;
        s.Fighters.Clear();
    }

    /// <summary>The fight at <paramref name="site"/> won: its seal, one more win, the rank by wins (never lower). Reputation is untouched.</summary>
    public static void Won(GuildState s, int site, double hour)
    {
        s.Seals.TryAdd(site, hour);
        Promote(s);
        s.LastLoss.Remove(site);
        EndClearance(s);
    }

    /// <summary>The rank the wins reach, never lower than the one held (a fight won, or a fallen guild counted as won). Reputation is raised to the
    /// rank's start if it is under it (only credited wins can do that), so the saved standing stays valid.</summary>
    public static void Promote(GuildState s)
    {
        var rank = Ladder.RankFor(s.Wins);
        if (rank > s.Standing.Rank) s.Standing = new Standing(Math.Max(s.Standing.Reputation, Ranks.StartOf(rank)), rank);
    }

    public static void Lost(GuildState s, int site, double hour)
    {
        s.LastLoss[site] = hour;
        EndClearance(s);
    }

    /// <summary>
    /// A handed-in quest marks its guild quest done, and a letter or caravan its destination too (0.4's seal rule). Returns the guilds marked for the
    /// first time.
    /// </summary>
    public static List<int> MarkQuestDone(GuildState s, Offer o, double hour)
    {
        var marked = new List<int>();
        foreach (int site in CharterRules.SealsOf(o))
            if (site is >= 0 and < CharterRules.Guilds && s.QuestDone.TryAdd(site, hour)) marked.Add(site);
        return marked;
    }
}

/// <summary>
/// How hard a hit on a trial fighter may land (0.5, review 2026-11-09). A pure blunt hit lowers a part's flesh - stun + rig by exactly its blunt plus its
/// extra stun (MedicalState.ApplyHit), and the part is destroyed under -MaxHp (HealthPart.IsDestroyed): so the hit is scaled to leave the part at least
/// one point above that, with a tenth spare for a robot part's wear (which lowers MaxHp in the same hit). Pure, tested.
/// </summary>
public static class TrialHits
{
    /// <summary>The hit's blunt and extra stun after the cap, for a part with <paramref name="health"/> (flesh - stun + rig) and <paramref name="maxHp"/>.
    /// A negative extra stun (it heals) is left as it is and does not count.</summary>
    public static (float Blunt, float Extra, bool Capped) Cap(float health, float maxHp, float blunt, float extra)
    {
        float room = (health + maxHp - 1) / 1.1f, total = Math.Max(0, blunt) + Math.Max(0, extra);
        if (total <= room) return (blunt, extra, false);
        float f = room > 0 ? room / total : 0;
        return (blunt * f, extra > 0 ? extra * f : extra, true);
    }
}

/// <summary>
/// Who of yours may stay up on a guild's trial floor without the warden's leave (0.6): the people who were up there when that guild's clearance ended
/// (a fight won, lost or called off, or the warden's leave run out) and everyone already up the first time the gate looks (a loaded game: nobody knows
/// how they got there). Before, the warden told the three who had just fought "Not you. Only the three I let up go to the trial floor." and walked
/// them down, after every fight (real runs d4-d8 and c1, 2026-11-10). One stays excused until they come down; a new clearance at their guild ends it
/// (the first three up become its fighters, a fourth is turned back as before). Pure.
/// </summary>
public sealed class StairExcuses
{
    readonly HashSet<long> excused = [];
    int lastCleared = -1;
    bool seen;

    public int Count => excused.Count;

    public bool Excused(long key) => excused.Contains(key);

    /// <summary>One look of the stair gate: <paramref name="up"/> = your people up on a trial floor now (character key, guild site);
    /// <paramref name="clearedSite"/> = the guild whose warden has let you up now (-1: none).</summary>
    public void Step(int clearedSite, IReadOnlyCollection<(long Key, int Site)> up)
    {
        if (!seen) foreach (var u in up) excused.Add(u.Key);
        else if (lastCleared >= 0 && clearedSite != lastCleared) foreach (var u in up) if (u.Site == lastCleared) excused.Add(u.Key);
        if (seen && clearedSite >= 0 && clearedSite != lastCleared) foreach (var u in up) if (u.Site == clearedSite) excused.Remove(u.Key);
        seen = true;
        lastCleared = clearedSite;
        excused.IntersectWith(up.Select(u => u.Key));
    }
}
