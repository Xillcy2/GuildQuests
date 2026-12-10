using HarmonyLib;
using Meitou.Data;
using Meitou.Simulation;
using GuildQuests.Core;

namespace GuildQuests.Game;

/// <summary>
/// Who the player's side downed or killed (design §6 "Progress"). One source of truth for a blow: a postfix on the game's own
/// <c>FactionDeeds.Blow</c> (called after every melee and bolt hit with "down" and "dead", in serial steps). A death with no killing blow (bleeding
/// out) is found by a scan of <c>CharacterCold.DiedTick</c> in the guild system's serial step and credited when the victim's last attacker was ours
/// within 60 s (remembered from the hit observer). Each victim counts once per quest (QuestBook).
/// </summary>
static class Kills
{
    internal const double CreditSeconds = 60;

    internal static void Install(Harmony h) => h.Patch(Hooks.Blow, postfix: new HarmonyMethod(typeof(Kills), nameof(AfterBlow)));

    static void AfterBlow(World world, int striker, int victim, bool down, bool dead)
    {
        if (!down && !dead) return;
        try { GuildSystem.Current?.OnDowned(world, striker, victim, dead); }
        catch (Exception e) { GuildQuestsMod.LogError($"kills: {e.Message}"); }
    }

    /// <summary>A key for a character that survives save and load: its saved portrait serial with its record (CharacterId is a slot and generation).</summary>
    internal static long KeyOf(CharacterCold c, CharacterId id) =>
        c.PortraitSerial is { } serial ? (long)(Rng.Mix(serial) ^ Rng.StableHash(c.RecordId)) : (long)Rng.Key(id) | long.MinValue;

    /// <summary>A victim as the quests compare it, or null for someone with no faction or record.</summary>
    internal static Victim? Facts(World world, PopulationData data, int slot)
    {
        if (world.Characters.Cold(slot) is not { } c) return null;
        string faction = c.Faction >= 0 && c.Faction < data.Factions.Count ? data.Factions[c.Faction].Id : "";
        int platoon = c.SquadId >= 0 && world.Squads.Find(c.SquadId) is { } sq ? sq.PlatoonId : -1;
        return new Victim(KeyOf(c, world.Characters.IdOf(slot)), faction, c.Race?.StringId ?? "", c.RecordId, platoon);
    }

    /// <summary>Whether a slot is one of the player's characters or animals.</summary>
    internal static bool Ours(World world, int slot) => slot >= 0 && world.Characters.Cold(slot) is { IsPlayer: true };
}
