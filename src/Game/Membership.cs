using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// The Adventurer Licence (design §5): the receptionist's dialogue names our codes in its DIALOG_ACTION records. Conditions only read (they also run
/// for the interface's previews); the effect runs in a serial step (or the paused dialogue step) as the line is said.
/// </summary>
static class Membership
{
    /// <summary>Condition: the player has the licence price (value 1 = "can afford").</summary>
    internal static bool CanAfford(DialogueCheck c) => c.Matches(c.World.Player.Money >= Tuning.Current.LicencePrice);

    /// <summary>
    /// Condition: one of the player's characters carries a licence. 0.6: at this guild, as the board counts it (a licence on one of your people within
    /// 30 m of the house): before, a licence anywhere in the world hid "I'd like an Adventurer Licence", while the board here still asked for one,
    /// so a second squad in another town could never buy its own. Away from every guild (no guild within 60 m of the talkers), anywhere.
    /// </summary>
    internal static bool HasLicence(DialogueCheck c)
    {
        var world = c.World;
        if ((GuildAt(world, c.Speaker) ?? GuildAt(world, c.Subject)) is { } site)
            return c.Matches(Goods.Has(world, Ids.Licence, site.Position, GuildSystem.NearUnits));
        return c.Matches(Goods.Has(world, Ids.Licence));
    }

    /// <summary>The guild house a character stands in or by (within 60 m), from the published sites (conditions also run on the interface's thread).</summary>
    static GuildSite? GuildAt(World world, CharacterId who) =>
        world.Characters.TryResolveNext(who, out int slot) ? Ui.Opener.Nearest(GuildSystem.PublishedSites, world.Characters.Next[slot].Position, 600) : null;

    /// <summary>Effect: takes the price, gives the licence to the character talking (at their feet when the bag is full).</summary>
    internal static void Buy(DialogueAct a)
    {
        int price = Tuning.Current.LicencePrice;
        if (GuildQuestsMod.Context is not { } ctx) return;
        if (!Goods.Charge(a.World, price)) { a.World.Post(Words.Refusal(BoardRefusal.NoMoney, price)); return; }
        Goods.Give(a.World, ctx.Population, a.Target, Ids.Licence);
        a.World.Post($"You bought an Adventurer Licence for {price:N0} cats. Whoever carries it can take quests at a guild's board.");
        GuildQuestsMod.Log($"licence bought for {price}");
    }
}
