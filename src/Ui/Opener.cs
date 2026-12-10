using System.Numerics;
using HarmonyLib;
using Meitou.Data.Gameplay.Dialogue;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Locks;
using GuildQuests.Game;

namespace GuildQuests.Ui;

/// <summary>
/// The ways to open the board: the receptionist's line "Show me the quest board" (a postfix on DialogueSystem.MarkUsed, which runs for every line said
/// or picked, before its effects), and the guild's quest board itself, the one thing in a guild house to click (2026-11-07; before, a click on almost
/// anything in or on the house opened it, because a click inside a town house selects the house). Left click: a click inside a house selects the house
/// (PlayerInterface.SetBuilding), and a postfix there asks the game's own container pick at the same pixel; right click: a prefix on the container press
/// (ContainerClick) opens the board instead of the storage window or its menu. With someone selected, the pointer over the board is "use".
/// </summary>
static class Opener
{
    internal static void InstallLine(Harmony h) => h.Patch(Hooks.MarkUsed, postfix: new HarmonyMethod(typeof(Opener), nameof(AfterMarkUsed)));
    internal static void InstallClick(Harmony h) => h.Patch(Hooks.SetBuilding, postfix: new HarmonyMethod(typeof(Opener), nameof(AfterSetBuilding)));

    internal static void InstallRightClick(Harmony h)
    {
        h.Patch(Hooks.ContainerClick, prefix: new HarmonyMethod(typeof(Opener), nameof(BeforeContainerClick)));
        h.Patch(Hooks.ContainerPointer, postfix: new HarmonyMethod(typeof(Opener), nameof(AfterContainerPointer)));
    }

    /// <summary>Sim thread, or the host thread inside the paused dialogue step: both serial, so the board can be published here.</summary>
    static void AfterMarkUsed(World world, object c, DialogueNode line)
    {
        try
        {
            if (line.StringId != Ids.LineShowBoard || GuildSystem.Current is not { } sys || Hooks.ConversationNpc!.GetValue(c) is not CharacterId npc) return;
            if (!world.Characters.TryResolveNext(npc, out int slot)) return;
            var at = world.Characters.Next[slot].Position;
            if (Nearest(sys.Sites, at, 600) is not { } site) return;
            sys.Publish(world, site.Index);
            BoardScreen.OpenRequest = site.Index;
            world.Commands.Enqueue(new EndConversation { Tick = world.Tick });
        }
        catch (Exception e) { GuildQuestsMod.LogError($"board line: {e.Message}"); }
    }

    /// <summary>Window thread: the click that selected a building was on a quest board.</summary>
    static void AfterSetBuilding(object __instance)
    {
        try
        {
            if (Hooks.Mouse!.GetValue(Hooks.InterfaceOf(__instance)) is Vector2 pixel && BoardAt(__instance, pixel) is { } site) BoardScreen.Open(site.Index);
        }
        catch (Exception e) { GuildQuestsMod.LogError($"board click: {e.Message}"); }
    }

    /// <summary>Window thread: a right press on a quest board opens the board (selection or not); any other container goes on as before.</summary>
    static bool BeforeContainerClick(object __instance, Vector2 p, ref bool __result)
    {
        try
        {
            if (BoardAt(__instance, p) is not { } site) return true;
            BoardScreen.Open(site.Index);
            __result = true;
            return false;
        }
        catch (Exception e) { GuildQuestsMod.LogError($"board right click: {e.Message}"); return true; }
    }

    /// <summary>The pointer over a quest board: "use" (a container's would be "scavenge" or "search").</summary>
    static void AfterContainerPointer(ContainerSpot container, ref string __result)
    {
        if (Ids.IsQuestBoard(container.Record)) __result = "use";
    }

    /// <summary>The guild of the quest board under <paramref name="pixel"/> (the game's own container pick), or null. <paramref name="owner"/>: the
    /// instance the patched method ran on (<see cref="Hooks.PickAt"/>).</summary>
    static GuildSite? BoardAt(object owner, Vector2 pixel) =>
        Hooks.PickAt(owner, pixel) is ContainerSpot spot && Ids.IsQuestBoard(spot.Record) ? Nearest(GuildSystem.PublishedSites, spot.Position, 600) : null;

    internal static GuildSite? Nearest(IReadOnlyList<GuildSite> sites, Vector3 at, float within) =>
        sites.Select(s => (s, d: Vector2.Distance(new(s.Position.X, s.Position.Z), new(at.X, at.Z)))).Where(x => x.d <= within)
            .OrderBy(x => x.d).Select(x => x.s).FirstOrDefault();
}
