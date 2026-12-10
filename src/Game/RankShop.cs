using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Trading;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// Milestone 2: the guild shop improves with rank (design §2 "Shop stock"). One data-only SQUAD_TEMPLATE per rank carries that rank's vendor lists;
/// the staff squad's shop is filled from the player's rank's template when the rank changes, and again after every refill the game itself makes
/// (a postfix on the private TradeSystem.Refill, which would otherwise restock from the staff's own template every 24 game hours).
/// </summary>
sealed class RankShop(GuildSystem sys) : IGuildPart
{
    internal static void Install(Harmony h) => h.Patch(Hooks.Refill, postfix: new HarmonyMethod(typeof(RankShop), nameof(AfterRefill)));

    static void AfterRefill(World world, Squad squad, Shop shop)
    {
        try { if (Ids.IsStaffSquad(squad.TemplateId)) GuildSystem.Current?.Part<RankShop>()?.Fill(world, squad, shop); }
        catch (Exception e) { GuildQuestsMod.LogError($"shop by rank: {e.Message}"); }
    }

    internal void Fill(World world, Squad squad, Shop shop)
    {
        var rank = sys.State.Standing.Rank;
        if (sys.Trade is not { } trade || sys.Data.Db.Find(Ids.ShopRanks[(int)rank]) is not { } rec) return;
        if (ShopFill.Fill(world, shop, SquadTemplate.From(rec), trade.Market(world), sys.Data, world.Seed, (ulong)squad.Id) is { } purse) squad.Money = purse;
    }

    public void RankChanged(World world, Rank rank)
    {
        foreach (var sq in world.Squads.All)
            if (Ids.IsStaffSquad(sq.TemplateId) && sq.Shop is { } shop) Fill(world, sq, shop);
    }
}
