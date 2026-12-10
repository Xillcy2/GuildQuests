namespace GuildQuests.Core;

/// <summary>
/// Who works in a guild house (2026-11-07): the receptionist leads; two guards and two of the Guild Elite as before; and the rank and file, Guild
/// Adventurers and one Guild Veteran, as many as the house has posts to stand at. Shared by the generator (it writes each guild's staff template from
/// it) and the mod (it rebuilds a smaller staff squad an older save holds). Pure.
/// </summary>
public sealed record StaffPlan(int Guards, int Elite, int Adventurers, int Veterans)
{
    /// <summary>The receptionist, the guards and the Elite: the five people every guild had before the rank and file joined.</summary>
    public const int Core = 5;

    /// <summary>Everyone, the receptionist included.</summary>
    public int Total => 1 + Guards + Elite + Adventurers + Veterans;

    /// <summary>
    /// The plan for a house with <paramref name="posts"/> standing posts (its interior's guard and general nodes). One person of the rank and file for each
    /// post beyond the first four, between 2 and 5, so a shack gets two more people (7 in all) and a house with nine posts or more five (four adventurers
    /// and a veteran: 10 in all).
    /// </summary>
    public static StaffPlan For(int posts)
    {
        int extra = Math.Clamp(posts - 4, 2, 5);
        int veterans = extra >= 3 ? 1 : 0;
        return new StaffPlan(2, 2, extra - veterans, veterans);
    }

    /// <summary>The plan of the shared staff template older saves may still use (a typical house).</summary>
    public static StaffPlan Shared => For(8);
}

/// <summary>The examiners of a rank trial (2026-11-07): more of them, and better fighters, at each rank. Bare-handed, as before.</summary>
public sealed record ExaminerPlan(int Count, int Skill)
{
    /// <summary>The trial for <paramref name="next"/> (the rank it promotes to, E..S): E 3 at skill 20, D 4 at 30, C 4 at 40, B 5 at 50, A 5 at 60, S 6 at 70.</summary>
    public static ExaminerPlan For(Rank next) => next switch
    {
        Rank.E => new(3, 20), Rank.D => new(4, 30), Rank.C => new(4, 40), Rank.B => new(5, 50), Rank.A => new(5, 60), _ => new(6, 70),
    };

    /// <summary>The template index (0 = the rank E trial) for <paramref name="next"/>.</summary>
    public static int IndexOf(Rank next) => Math.Clamp((int)next - 1, 0, 5);
}

/// <summary>
/// The rival adventurers' camp quest (design §7 "Rival camp", 2026-11-07): offered from rank E, the camp 800 to 1500 m from the guild in a direction the
/// day's roll picks, at least 500 m from any town. Pure: the system gives it the rolls and the towns.
/// </summary>
public static class CampRules
{
    public const Rank From = Rank.E;
    public const float MinMetres = 800, MaxMetres = 1500, TownClearMetres = 500;
    /// <summary>Tries at a spot before a board offers no camp that day.</summary>
    public const int Tries = 12;

    /// <summary>
    /// The camp spot for try <paramref name="n"/> (world units) around the guild at (x, z), from two rolls in 0..1; null when it lands within
    /// <see cref="TownClearMetres"/> of a town (<paramref name="towns"/>, world X/Z) or <paramref name="dry"/> says no.
    /// </summary>
    public static (float X, float Z)? Spot(float x, float z, double angleRoll, double distanceRoll, IEnumerable<(float X, float Z)> towns, Func<float, float, bool> dry)
    {
        double angle = angleRoll * 2 * Math.PI;
        double metres = MinMetres + (MaxMetres - MinMetres) * Math.Clamp(distanceRoll, 0, 1);
        float sx = x + (float)(Math.Cos(angle) * metres * 10), sz = z + (float)(Math.Sin(angle) * metres * 10);
        float clear = TownClearMetres * 10;
        foreach (var t in towns)
            if ((t.X - sx) * (t.X - sx) + (t.Z - sz) * (t.Z - sz) < clear * clear) return null;
        return dry(sx, sz) ? (sx, sz) : null;
    }

    /// <summary>The camp's danger by rank (the band the rewards read): an even fight for the rank that takes it.</summary>
    public static double DangerOf(Rank r) => Rewards.DangerOf(15 + 10 * (int)r);
}

/// <summary>Caravan escorts (design §7 "Caravan escort", 2026-11-07): where they go, and what losing one costs.</summary>
public static class EscortRules
{
    /// <summary>Zones away a caravan's destination must be: 3 from rank B, 5 at S.</summary>
    public static int MinZones(Rank r) => r == Rank.S ? 5 : 3;

    /// <summary>Destinations a board chooses among: the nearest few that are far enough.</summary>
    public const int Choices = 3;

    /// <summary>
    /// The destination for <paramref name="day"/> among <paramref name="far"/> (guild site, zones away), every one at least <see cref="MinZones"/> away: the
    /// <see cref="Choices"/> nearest, by distance then site, one picked by the day and the site so a board shows the same route all day and another the next. -1 if none.
    /// </summary>
    public static int Pick(IEnumerable<(int Site, int Zones)> far, int day, int site)
    {
        var near = far.OrderBy(x => x.Zones).ThenBy(x => x.Site).Take(Choices).ToList();
        if (near.Count == 0) return -1;
        int i = (int)((uint)(day * 31 + site * 7) % (uint)near.Count);
        return near[i].Site;
    }

    /// <summary>
    /// 0.6: the destination among the far-enough guilds, as the README promises: first the ones where you have done no job yet (leading a caravan there
    /// opens their trial floor), then the ones whose trial fight you have not won, then any. Before, 0.4's rule stayed: a guild with a job done but no
    /// fight won was as good as one never served. Then <see cref="Pick"/>.
    /// </summary>
    public static int PickPreferred(IEnumerable<(int Site, int Zones, bool JobDone, bool Won)> far, int day, int site)
    {
        var list = far.ToList();
        var noJob = list.Where(x => !x.JobDone).ToList();
        var notWon = list.Where(x => !x.Won).ToList();
        var pool = noJob.Count > 0 ? noJob : notWon.Count > 0 ? notWon : list;
        return Pick(pool.Select(x => (x.Site, x.Zones)), day, site);
    }
}

/// <summary>Reputation the guild takes away (2026-11-07). Kept apart so the numbers are in one place and tested.</summary>
public static class Penalties
{
    /// <summary>Knocking out a member of any guild house.</summary>
    public const int KnockOutMember = 15;
    /// <summary>Killing one.</summary>
    public const int KillMember = 40;
    /// <summary>Losing the caravan you were escorting (the escort fails).</summary>
    public const int CaravanLost = 15;
}
