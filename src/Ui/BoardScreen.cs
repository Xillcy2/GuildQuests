using HarmonyLib;
using Meitou.Data.Ui;
#if MEITOU_CLASSIC
using Meitou.Ui;
#endif
using GuildQuests.Core;
using GuildQuests.Game;

namespace GuildQuests.Ui;

/// <summary>
/// The quest board as its own Kenshi window (design §8): registered with the interface's screen host at every LoadUi, filled at bind, clicks from
/// the host's Activated event sent to the simulation as <see cref="BoardCommand"/>. Window thread only.
/// </summary>
static class BoardScreen
{
    static string folder = "";
    static MyGuiLayout? layout;
    /// <summary>The site shown (window thread), and a site the simulation asked to open (the receptionist's line).</summary>
    internal static int OpenSite = -1;
    internal static volatile int OpenRequest = -1;
    /// <summary>Clicked rows not yet seen applied, with the tick of the snapshot they were clicked on.</summary>
    static readonly Dictionary<string, long> pending = [];
    static string status = "";

    internal static bool Works => layout is not null && Hooks.Host is not null;

    internal static void Install(Harmony h, string modFolder)
    {
        folder = modFolder;
        layout = MyGuiReader.ReadLayout(Path.Combine(folder, "QuestBoard.layout"));        // fail here (part off) rather than in game
        if (layout.Find("GqRoot") is null) throw new InvalidDataException("QuestBoard.layout has no GqRoot");
        h.Patch(Hooks.LoadUi, postfix: new HarmonyMethod(typeof(BoardScreen), nameof(AfterLoadUi)));
        h.Patch(Hooks.Bind, postfix: new HarmonyMethod(typeof(BoardScreen), nameof(AfterBind)));
    }

    static void AfterLoadUi(object __instance)
    {
        try
        {
            if (Hooks.Screens!.GetValue(__instance) is not MyGuiScreenHost host || layout is null) return;
            Hooks.Ui = __instance;
            Hooks.Host = host;
            if (!host.IsRegistered(BoardBinder.Screen)) host.Register(BoardBinder.Screen, layout);
            host.Activated -= OnEvent;
            host.Activated += OnEvent;
        }
        catch (Exception e) { layout = null; GuildQuestsMod.LogError($"board window not added, using the plain panel: {e.GetBaseException().Message}"); }
    }

    internal static bool IsOpen => Hooks.Host is { } h && h.IsRegistered(BoardBinder.Screen) && h.IsOpen(BoardBinder.Screen);

    /// <summary>Opens the board of <paramref name="site"/> when a player character is near it, else says to come closer.</summary>
    internal static void Open(int site)
    {
        if (!GuildSystem.Boards.ContainsKey(site)) { Hooks.Say(Words.TooFar); return; }
        OpenSite = site;
        pending.Clear();
        status = "";
        if (Works) Hooks.Host!.Open(BoardBinder.Screen);
        else FallbackPanel.Open = true;
        GuildQuestsMod.Enqueue(new BoardOpened(site) { Tick = GuildQuestsMod.NextTick });
    }

    /// <summary>Every frame (from the overlay): opens a board the simulation asked for, and closes ours when its guild is no longer near.</summary>
    internal static void Frame()
    {
        if (OpenRequest is var asked and >= 0) { OpenRequest = -1; Open(asked); }
        if ((IsOpen || FallbackPanel.Open) && !GuildSystem.Boards.ContainsKey(OpenSite))
        {
            if (IsOpen) Hooks.Host!.Close(BoardBinder.Screen);
            FallbackPanel.Open = false;
            Hooks.Say(Words.TooFar);
        }
    }

    /// <summary>The rows waiting for the simulation (ids); a newer snapshot clears them.</summary>
    internal static IReadOnlySet<string> Pending(BoardSnapshot s)
    {
        foreach (var k in pending.Where(kv => s.Tick > kv.Value).Select(kv => kv.Key).ToList()) pending.Remove(k);
        return pending.Keys.ToHashSet();
    }

    static void AfterBind(string id, UiBindings __result)
    {
        if (id != BoardBinder.Screen) return;
        try
        {
            var s = GuildSystem.Boards.GetValueOrDefault(OpenSite) ?? BoardSnapshot.None;
            BoardBinder.Fill(__result, s, Pending(s), status);
        }
        catch (Exception e) { __result.Text["GqStatus"] = "Quest board error: " + e.Message; GuildQuestsMod.LogError($"board bind: {e}"); }
    }

    static void OnEvent(MyGuiEvent e)
    {
        if (e.Screen != BoardBinder.Screen) return;
        var s = GuildSystem.Boards.GetValueOrDefault(OpenSite);
        if (s is null || BoardBinder.Decode(e.Widget, s) is not { } act) return;
        Click(s, act.Action, act.Id);
    }

    /// <summary>A click from the window or the plain panel: marked pending and sent to the simulation.</summary>
    internal static void Click(BoardSnapshot s, string action, string id)
    {
        pending[id] = s.Tick;
        status = "";
        GuildQuestsMod.Enqueue(new BoardCommand(s.Site, action, id) { Tick = GuildQuestsMod.NextTick });
    }
}
