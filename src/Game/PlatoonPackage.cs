using System.Linq.Expressions;
using System.Reflection;
using Meitou.Data.Gameplay;
#if MEITOU_MODERN
using Meitou.Data.Gameplay.Ai;
#endif
using Meitou.Simulation;
using Meitou.Simulation.Ai;

namespace GuildQuests.Game;

/// <summary>
/// The AI package and off-screen job a new platoon of ours starts with (<c>PlatoonJobs.For</c>) on every game. Up to 0.22.1 it is
/// <c>For(AiDatabase, SquadTemplate, string? savedPackage = null)</c>; the 0.22.2 nightlies (0.22.2-nightly.20261123 at the latest) made it
/// <c>For(AiDatabase, SquadTemplate, string? factionId, bool restored = false, string? savedPackage = null)</c>: the third parameter is now the
/// platoon's FACTION record id, whose <c>AI fallback</c> packages a new platoon starts with as the engine's own spawns do (PopulationRoaming,
/// PopulationCampaigns). A call compiled against the older game throws MissingMethodException there the moment the calling method is compiled
/// (on 0.22.2-nightly.20261123 the guild's whole slow step stopped placing its staff), so the modern build binds whichever the running game has,
/// once, filling each parameter by its name: the faction for <c>factionId</c>, false for <c>restored</c> (a new platoon), null for
/// <c>savedPackage</c>; the older form gets exactly the call it had. The classic build (games up to 0.17.1) keeps the direct call.
/// </summary>
static class PlatoonPackage
{
    /// <summary>The package's record id and the job for a new platoon of <paramref name="template"/> and faction <paramref name="faction"/> (an
    /// index into the population's factions; -1 none).</summary>
    internal static (string? Package, PlatoonJob Job) For(PopulationData data, SquadTemplate template, int faction)
#if MEITOU_MODERN
    {
        var (package, job) = (bound ??= Bind())(data.Ai, template, FactionId(data, faction));
        return (package?.Id, job);
    }

    delegate (AiPackage? Package, PlatoonJob Job) Chooser(AiDatabase ai, SquadTemplate template, string? factionId);

    static Chooser? bound;
    static string form = "none";

    /// <summary>Which form was bound (for the hook check).</summary>
    internal static string Form()
    {
        bound ??= Bind();
        return form;
    }

    /// <summary>The faction's record id (the engine's <c>PopulationData.FactionId</c>, which older games do not have).</summary>
    static string? FactionId(PopulationData data, int faction) =>
        faction >= 0 && faction < data.Factions.Count ? data.Factions[faction].Id : null;

    static Chooser Bind()
    {
        var ret = typeof((AiPackage? Package, PlatoonJob Job));
        foreach (var m in typeof(PlatoonJobs).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (m.Name != "For" || m.ReturnType != ret) continue;
            var ps = m.GetParameters();
            if (ps.Length < 3 || ps[0].ParameterType != typeof(AiDatabase) || ps[1].ParameterType != typeof(SquadTemplate)) continue;
            var ai = Expression.Parameter(typeof(AiDatabase));
            var t = Expression.Parameter(typeof(SquadTemplate));
            var f = Expression.Parameter(typeof(string));
            var args = new List<Expression> { ai, t };
            bool ok = true;
            for (int i = 2; i < ps.Length && ok; i++)
            {
                var p = ps[i];
                if (p.Name == "factionId" && p.ParameterType == typeof(string)) args.Add(f);
                else if (p.Name == "savedPackage" && p.ParameterType == typeof(string)) args.Add(Expression.Constant(null, typeof(string)));
                else if (p.Name == "restored" && p.ParameterType == typeof(bool)) args.Add(Expression.Constant(false));
                else if (p.IsOptional) args.Add(Expression.Constant(Default(p), p.ParameterType));
                else ok = false;
            }
            if (!ok) continue;
            form = $"PlatoonJobs.For({string.Join(", ", ps.Select(p => p.Name))})";
            return Expression.Lambda<Chooser>(Expression.Call(m, args), ai, t, f).Compile();
        }

        GuildQuestsMod.LogError("this game has no PlatoonJobs.For the mod knows: our new platoons start with no AI package");
        return (_, _, _) => (null, PlatoonJob.None);
    }

    /// <summary>An optional parameter's default as its own type (an enum's comes back as its number).</summary>
    static object? Default(ParameterInfo p)
    {
        var type = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
        object? v = p.HasDefaultValue ? p.DefaultValue : null;
        if (v is null || v is DBNull) return p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) is null ? Activator.CreateInstance(p.ParameterType) : null;
        return type.IsEnum && v.GetType() != type ? Enum.ToObject(type, v) : v;
    }
#else
    {
        var (package, job) = PlatoonJobs.For(data.Ai, template);
        return (package?.Id, job);
    }

    internal static string Form() => "PlatoonJobs.For(ai, template, savedPackage)";
#endif
}
