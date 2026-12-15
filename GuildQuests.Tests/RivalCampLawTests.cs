using System.Reflection;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;

namespace GuildQuests.Tests;

public sealed class RivalCampLawTests
{
    [Fact]
    public void TownGuardProtectsOrdinaryMercenaryButNotContractOutlaw()
    {
        var relations = FactionRelations.Build(new[]
        {
            new FactionData { Id = "fixture-town", Name = "Fixture Town" },
            new FactionData { Id = "fixture-player", Name = "Fixture Player" },
            new FactionData { Id = "fixture-rivals", Name = "Fixture Rivals" }
        });
        var guard = new CharacterCold { Faction = relations.IndexOf("fixture-town"), NpcClass = FundamentalType.LawEnforcement };
        var player = new CharacterCold { Faction = relations.IndexOf("fixture-player"), IsPlayer = true };
        var rival = new CharacterCold { Faction = relations.IndexOf("fixture-rivals"), NpcClass = FundamentalType.Military };
        var aggro = new AggroSystem(relations);
        var innocent = typeof(AggroSystem).GetMethod("Innocent", BindingFlags.NonPublic | BindingFlags.Instance)!;

        var world = new World(new WorldSettings(), new OpenGroundWalkability((_, _) => 0));
        int guardSlot = world.Characters.Spawn(new CharacterHot(), guard, 0).Slot;
        int playerSlot = world.Characters.Spawn(new CharacterHot(), player, 0).Slot;
        int rivalSlot = world.Characters.Spawn(new CharacterHot(), rival, 0).Slot;

        bool Protected(CharacterCold attacker, int victimSlot, CharacterCold victim) =>
            (bool)innocent.Invoke(aggro, [world, guardSlot, guard, attacker, victimSlot, victim])!;

        Assert.True(Protected(player, rivalSlot, rival));
        rival.NpcClass = Ids.RivalCampNpcClass;
        Assert.False(Protected(player, rivalSlot, rival));
        Assert.True(Protected(rival, playerSlot, player));
    }
}
