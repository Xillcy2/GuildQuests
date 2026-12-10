using System.Numerics;
using Meitou.Data;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace GuildQuests.Game;

/// <summary>
/// Items and cats of the player's side (design §6 "Items", "Cats"): counted over every living player character's inventory and backpack, taken in
/// a fixed order (slot, then item order) so a run repeats. Serial steps only.
/// </summary>
static class Goods
{
    static IEnumerable<(int Slot, CharacterCold Cold)> Mine(World world, Vector3? at = null, float radius = 0)
    {
        var t = world.Characters;
        for (int i = 0; i < t.HighWater; i++)
            if (t.Next[i].Alive && t.Cold(i) is { IsPlayer: true, Inventory: not null } c && c.Medical is not { Dead: true } && c.Animal is null
                && (at is not { } p || Vector2.Distance(new(t.Next[i].Position.X, t.Next[i].Position.Z), new(p.X, p.Z)) <= radius))
                yield return (i, c);
    }

    /// <summary>Carried, not worn: the main grid, the backpack and containers in them.</summary>
    static bool Carried(ItemInstance i) => i.Section is "main" or "backpack_content" || i.Section.Length == 0;

    public static int Count(World world, string record) =>
        Mine(world).Sum(m => m.Cold.Inventory!.All().Where(i => i.Record == record && Carried(i)).Sum(i => i.Quantity));

    /// <summary>Carried by your people within <paramref name="radius"/> of <paramref name="at"/> (0.4: a hand-in at a board takes only from those there).</summary>
    public static int Count(World world, string record, Vector3 at, float radius) =>
        Mine(world, at, radius).Sum(m => m.Cold.Inventory!.All().Where(i => i.Record == record && Carried(i)).Sum(i => i.Quantity));

    public static bool Has(World world, string record) => Mine(world).Any(m => m.Cold.Inventory!.All().Any(i => i.Record == record));

    /// <summary>One of your people within <paramref name="radius"/> of <paramref name="at"/> has it (worn or carried).</summary>
    public static bool Has(World world, string record, Vector3 at, float radius) =>
        Mine(world, at, radius).Any(m => m.Cold.Inventory!.All().Any(i => i.Record == record));

    /// <summary>Takes up to <paramref name="n"/> of <paramref name="record"/>; the number taken.</summary>
    public static int Take(World world, string record, int n) => Take(world, record, n, null, 0);

    /// <summary>Takes up to <paramref name="n"/> from your people within <paramref name="radius"/> of <paramref name="at"/> (null: anyone); the number taken.</summary>
    public static int Take(World world, string record, int n, Vector3? at, float radius)
    {
        int left = n;
        foreach (var (_, cold) in Mine(world, at, radius))
        {
            var inv = cold.Inventory!;
            foreach (var item in inv.All().Where(i => i.Record == record && Carried(i)).ToList())
            {
                if (left <= 0) return n;
                if (item.Quantity <= left) { left -= item.Quantity; inv.Remove(item); }
                else { item.Quantity -= left; left = 0; }
            }
        }
        return n - left;
    }

    /// <summary>Gives <paramref name="count"/> of an item to a character (its feet when the bag is full), as the game's own "give item" does.</summary>
    public static void Give(World world, PopulationData data, CharacterId to, string record, int count = 1)
    {
        if (!world.Characters.TryResolveNext(to, out int slot) || world.Characters.Cold(slot) is not { } cold) return;
        if (data.Items.Create(record, count) is not { } item) return;
        if (cold.Inventory is not { } inv || !InventoryAdd.Add(inv, item)) world.GroundItems.Drop(item, world.Characters.Next[slot].Position, 0);
    }

    public static void Pay(World world, long cats) => world.Player.Money = Math.Max(0, world.Player.Money + cats);

    /// <summary>Takes cats when the player has them; false (nothing taken) otherwise.</summary>
    public static bool Charge(World world, long cats)
    {
        if (world.Player.Money < cats) return false;
        world.Player.Money -= cats;
        return true;
    }
}
