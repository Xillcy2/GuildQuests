using System.Linq.Expressions;
using System.Reflection;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Trading;

namespace GuildQuests.Game;

/// <summary>
/// A squad shop's fill (its stock replaced but its unique items) on every game, as the game's own squad shop fill does it. Up to the
/// 0.20.2-nightly.20261116 it is one call, <c>ShopFiller.Fill(shop, template, market, data, seed, key, specials) -> purse</c>. The
/// 0.20.2-nightly.20261117.2 (and 0.21.0, 0.22.0) split it, for shops drawn as in the original: <c>ShopFiller.Roll(shop, template, market, data,
/// world.VendorTables, seed, key, specials) -> ShopFill</c>, then <c>ShopFiller.StockSquad(shop, fill, market)</c>, which stocks it and gives the
/// purse, or null when the fill made no unit (the purse stays; TradeSystem.RefillSquad). A call to the old method compiled against 0.17.2 throws
/// MissingMethodException on those games when the calling method is compiled (the guild's whole slow step stopped on 0.22), so the modern build binds
/// whichever the running game has, once. The classic build (games up to 0.17.1) keeps the direct call.
/// </summary>
static class ShopFill
{
    /// <summary>Fills the shop; the squad's new purse, or null to keep the one it has.</summary>
    internal static long? Fill(World world, Shop shop, SquadTemplate template, Market market, PopulationData data,
        ulong seed, ulong key, bool specials = false)
#if MEITOU_MODERN
        => (bound ??= Bind())(world, shop, template, market, data, seed, key, specials);

    delegate long? Filler(World world, Shop shop, SquadTemplate template, Market market, PopulationData data,
        ulong seed, ulong key, bool specials);

    static Filler? bound;

    /// <summary>Which form was bound (for the hook check).</summary>
    internal static string Form()
    {
        bound ??= Bind();
        return form;
    }

    static string form = "none";

    static Filler Bind()
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static;
        var filler = typeof(ShopFiller);
        Type[] old = [typeof(Shop), typeof(SquadTemplate), typeof(Market), typeof(PopulationData), typeof(ulong),
            typeof(ulong), typeof(bool)];
        if (filler.GetMethod("Fill", Flags, null, old, null) is { } fill && fill.ReturnType == typeof(long))
        {
            var call = fill.CreateDelegate<Func<Shop, SquadTemplate, Market, PopulationData, ulong, ulong, bool, long>>();
            form = "ShopFiller.Fill";
            return (_, s, t, m, d, seed, key, sp) => call(s, t, m, d, seed, key, sp);
        }

        var tables = typeof(World).GetProperty("VendorTables", BindingFlags.Public | BindingFlags.Instance);
        var roll = tables is null ? null : filler.GetMethod("Roll", Flags, null,
            [typeof(Shop), typeof(SquadTemplate), typeof(Market), typeof(PopulationData), tables.PropertyType,
                typeof(ulong), typeof(ulong), typeof(bool)], null);
        var stock = roll is null ? null : filler.GetMethod("StockSquad", Flags, null, [typeof(Shop), roll.ReturnType, typeof(Market)], null);
        if (tables is not null && roll is not null && stock is not null && stock.ReturnType == typeof(long?))
        {
            var w = Expression.Parameter(typeof(World));
            var s = Expression.Parameter(typeof(Shop));
            var t = Expression.Parameter(typeof(SquadTemplate));
            var m = Expression.Parameter(typeof(Market));
            var d = Expression.Parameter(typeof(PopulationData));
            var seed = Expression.Parameter(typeof(ulong));
            var key = Expression.Parameter(typeof(ulong));
            var sp = Expression.Parameter(typeof(bool));
            var rolled = Expression.Call(roll, s, t, m, d, Expression.Property(w, tables), seed, key, sp);
            form = "ShopFiller.Roll + StockSquad";
            return Expression.Lambda<Filler>(Expression.Call(stock, s, rolled, m), w, s, t, m, d, seed, key, sp).Compile();
        }

        GuildQuestsMod.LogError("this game has neither ShopFiller.Fill nor ShopFiller.Roll + StockSquad: guild shops keep the stock they have");
        return (_, _, _, _, _, _, _, _) => null;
    }
#else
        => ShopFiller.Fill(shop, template, market, data, seed, key, specials);

    internal static string Form() => "ShopFiller.Fill";
#endif
}
