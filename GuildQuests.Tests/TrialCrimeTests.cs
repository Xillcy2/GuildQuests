using GuildQuests.Game;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Crime;

namespace GuildQuests.Tests;

/// <summary>
/// 0.8.2 (player report 2026-12-28: "the guards beat me up afterwards because I committed a crime"): the engine books an Assault for every blow between
/// a police-like character and anyone else, and the examiners were copies of town soldiers. No trial blow may leave a crime; every other blow still does.
/// </summary>
public sealed class TrialCrimeTests
{
    static (World World, CrimeSystem Crimes, int Player, int Examiner, int Guard, int ExaminerFaction) Fixture()
    {
        var relations = FactionRelations.Build(new[]
        {
            new FactionData { Id = "fixture-town", Name = "Fixture Town" },
            new FactionData { Id = "fixture-player", Name = "Fixture Player" },
            new FactionData { Id = Ids.FactionExaminers, Name = "Guild Examiners" }
        });
        var world = new World(new WorldSettings(), new OpenGroundWalkability((_, _) => 0));
        int Spawn(string faction, FundamentalType type, bool player = false) => world.Characters.Spawn(new CharacterHot(),
            new CharacterCold { Faction = relations.IndexOf(faction), NpcClass = type, IsPlayer = player }, 0).Slot;
        return (world, new CrimeSystem(relations), Spawn("fixture-player", FundamentalType.Adventurer, player: true),
            Spawn(Ids.FactionExaminers, FundamentalType.LawEnforcement), Spawn("fixture-town", FundamentalType.LawEnforcement), relations.IndexOf(Ids.FactionExaminers));
    }

    [Fact]
    public void BlowsWithAnExaminerAreNoCrimeButHittingAGuardIs()
    {
        var harmony = new Harmony("gq-trial-crime-test");
        try
        {
            var (world, crimes, player, examiner, guard, faction) = Fixture();
            // The engine's own rule, unpatched: a blow either way makes the player's fighter a criminal.
            crimes.Hit(world, player, examiner);
            Assert.Equal(CrimeCode.Assault, world.Characters.Cold(player)!.Pending?.Code);

            (world, crimes, player, examiner, guard, faction) = Fixture();
            FightRules.InstallCrimeRules(harmony);
            FightRules.ExaminerFaction = faction;
            crimes.Hit(world, player, examiner);
            crimes.Hit(world, examiner, player);
            crimes.Assault(world, player, examiner);
            Assert.Null(world.Characters.Cold(player)!.Pending);
            Assert.Null(world.Characters.Cold(examiner)!.Pending);
            Assert.False(world.Characters.Cold(player)!.Bounties is { Any: true });

            crimes.Hit(world, player, guard);
            Assert.Equal(CrimeCode.Assault, world.Characters.Cold(player)!.Pending?.Code);
        }
        finally { FightRules.ExaminerFaction = -1; harmony.UnpatchAll("gq-trial-crime-test"); }
    }

    [Fact]
    public void ExaminersAreNeitherPoliceNorBystandersToATownGuard() =>
        Assert.Equal(FundamentalType.Bandit, Ids.ExaminerNpcClass);
}
