using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Ai;

namespace GuildQuests.Game;

/// <summary>
/// A new <c>Platoon</c> of ours (rank examiners, caravans, camps, guild staff) on every game. The 0.22.2 nightlies (0.22.2-nightly.20261123 at the
/// latest) turned <c>Platoon.Origin</c> from an init-only property into a settable one: to .NET that is another setter (the init setter's signature
/// carries a marker the plain one does not), so an object initializer compiled against the older game throws MissingMethodException there the moment
/// the calling method is compiled (the guild's slow step stopped placing its staff). The modern build makes the platoon with an initializer compiled
/// at run time against the running game's own properties, once; the values are the same as before. The classic build (games up to 0.17.1) keeps the
/// initializer.
/// </summary>
static class NewPlatoon
{
    /// <summary>A platoon with these values (<paramref name="waitLeft"/>: seconds it waits where it is before it travels; 0, the default, none).</summary>
    internal static Platoon Make(int id, int origin, string templateId, int faction, ulong key, int size, Vector2 position, string? package,
        PlatoonJob job, bool persistent, float waitLeft = 0)
#if MEITOU_MODERN
        => (bound ??= Bind())(id, origin, templateId, faction, key, size, position, package, job, persistent, waitLeft);

    delegate Platoon Maker(int id, int origin, string templateId, int faction, ulong key, int size, Vector2 position, string? package,
        PlatoonJob job, bool persistent, float waitLeft);

    static Maker? bound;

    /// <summary>Whether the factory compiles against the running game (for the hook check).</summary>
    internal static string Form()
    {
        try
        {
            bound ??= Bind();
            var p = bound(7, 3, "x", 2, 9, 4, new Vector2(1, 2), "pkg", PlatoonJob.GoHome, true, 5);
            return p is { Id: 7, Origin: 3, TemplateId: "x", Faction: 2, Key: 9, Size: 4, Package: "pkg", Job: PlatoonJob.GoHome, Persistent: true, WaitLeft: 5 }
                && p.Position == new Vector2(1, 2) ? "run-time initializer" : "none: wrong values";
        }
        catch (Exception e) { return "none: " + e.GetBaseException().Message; }
    }

    static Maker Bind()
    {
        var id = Expression.Parameter(typeof(int), "id");
        var origin = Expression.Parameter(typeof(int), "origin");
        var template = Expression.Parameter(typeof(string), "templateId");
        var faction = Expression.Parameter(typeof(int), "faction");
        var key = Expression.Parameter(typeof(ulong), "key");
        var size = Expression.Parameter(typeof(int), "size");
        var position = Expression.Parameter(typeof(Vector2), "position");
        var package = Expression.Parameter(typeof(string), "package");
        var job = Expression.Parameter(typeof(PlatoonJob), "job");
        var persistent = Expression.Parameter(typeof(bool), "persistent");
        var wait = Expression.Parameter(typeof(float), "waitLeft");
        var type = typeof(Platoon);
        MemberBinding Set(string name, Expression value)
        {
            var p = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingMemberException(type.FullName, name);
            return Expression.Bind(p, value.Type == p.PropertyType ? value : Expression.Convert(value, p.PropertyType));
        }
        var init = Expression.MemberInit(Expression.New(type),
            Set(nameof(Platoon.Id), id), Set(nameof(Platoon.Origin), origin), Set(nameof(Platoon.TemplateId), template),
            Set(nameof(Platoon.Faction), faction), Set(nameof(Platoon.Key), key), Set(nameof(Platoon.Size), size),
            Set(nameof(Platoon.Position), position), Set(nameof(Platoon.Package), package), Set(nameof(Platoon.Job), job),
            Set(nameof(Platoon.Persistent), persistent), Set(nameof(Platoon.WaitLeft), wait));
        return Expression.Lambda<Maker>(init, id, origin, template, faction, key, size, position, package, job, persistent, wait).Compile();
    }
#else
        => new Platoon
        {
            Id = id, Origin = origin, TemplateId = templateId, Faction = faction, Key = key, Size = size, Position = position, Package = package,
            Job = job, Persistent = persistent, WaitLeft = waitLeft,
        };

    internal static string Form() => "initializer";
#endif
}
