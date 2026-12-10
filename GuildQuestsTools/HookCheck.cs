using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Ui;
using GuildQuests;
using GuildQuests.Game;
using GuildQuests.Ui;

namespace GuildQuestsTools;

/// <summary>
/// The offline hook check: every game member each part needs is found by name in the real game DLLs (MeitouClient.dll loaded first), every Harmony
/// patch is applied for real (Harmony refuses a patch whose parameters do not match) and removed; the board layout parses and names every widget the
/// binder fills; the settings page builds as the game builds it. What would otherwise only show in game as "&lt;part&gt; off (...)".
/// </summary>
static class HookCheck
{
    public static int Run(string root)
    {
        int failed = 0;
        void Pass(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failed++; }
        foreach (var (name, member) in Hooks.All) Pass(member is not null, $"{name} {(member is null ? "NOT found" : "found")}");
        // Items the guild gives go in through Inventory.Add, whose signature changed in 0.20.0 (GuildQuests.Game.InventoryAdd binds the running game's).
        Pass(GuildQuests.Game.InventoryAdd.Form() != "none", $"Inventory.{GuildQuests.Game.InventoryAdd.Form()} found");
        // Guild shops are filled as the game fills a squad shop: one call up to the 0.20.2-nightly.20261116, Roll + StockSquad from 20261117.2.
        Pass(GuildQuests.Game.ShopFill.Form() != "none", $"shop fill: {GuildQuests.Game.ShopFill.Form()} bound");
        // Our new platoons take their AI package from PlatoonJobs.For, whose third parameter became the faction id in the 0.22.2 nightlies
        // (GuildQuests.Game.PlatoonPackage binds the running game's).
        Pass(GuildQuests.Game.PlatoonPackage.Form() != "none", $"platoon package: {GuildQuests.Game.PlatoonPackage.Form()} bound");
        // Platoon.Origin turned from init to set in the 0.22.2 nightlies: our new platoons are made by an initializer compiled at run time.
        Pass(!GuildQuests.Game.NewPlatoon.Form().StartsWith("none"), $"new platoon: {GuildQuests.Game.NewPlatoon.Form()}");
        // Despawn gained optional parameters in the 0.22.2 nightlies: the call fills them with their defaults (Hooks.Args).
        if (Hooks.Despawn is { } despawn)
        {
            var ps = despawn.GetParameters();
            var args = Hooks.Args(despawn, null, null, false, true);
            bool fits = args.Length == ps.Length && args.Select((x, i) => x is null ? !ps[i].ParameterType.IsValueType || Nullable.GetUnderlyingType(ps[i].ParameterType) is not null
                : ps[i].ParameterType.IsInstanceOfType(x)).All(b => b);
            Pass(fits, $"PopulationSystem.Despawn({string.Join(", ", ps.Select(p => p.ParameterType.Name))}) called with {string.Join(", ", args.Select(x => x?.ToString() ?? "null"))}");
        }
        var harmony = new Harmony("guildquests.check");
        foreach (var part in Parts.Table(root))
        {
            var missing = Hooks.Missing(part.Needs);
            if (missing.Count > 0) { Pass(false, $"{part.Name}: {string.Join(", ", missing)} not found"); continue; }
            try { part.Install(harmony); Pass(true, $"{part.Name}: patched"); }
            catch (Exception e) { Pass(false, $"{part.Name}: {e.GetBaseException().Message}"); }
        }
        Console.WriteLine($"     patched: {string.Join(", ", harmony.GetPatchedMethods().Select(m => $"{m.DeclaringType?.Name}.{m.Name}"))}");
        harmony.UnpatchAll("guildquests.check");
        Pass(!harmony.GetPatchedMethods().Any(), "every patch removed");

        // The glue between the instance a patched interface method runs on and what the board click reads on it (Hooks.InterfaceOf, Hooks.PickAt), on
        // real (uninitialised) game objects: up to 0.17.1 both run on the interface; from 0.17.2 the click on its BuildingSelection, the press on its
        // FurnitureUse. A call that reaches the game's pick passes, whatever the pick then does on an object the game never set up.
        try
        {
            var ui = RuntimeHelpers.GetUninitializedObject(Hooks.Interface!);
#if MEITOU_CLASSIC
            object clicked = ui, pressed = ui;
#else
            var clicked = RuntimeHelpers.GetUninitializedObject(Hooks.Buildings!);
            Hooks.BuildingsInterface!.SetValue(clicked, ui);
            var pressed = Hooks.Furniture!.GetValue(ui)!;
#endif
            Pass(ReferenceEquals(Hooks.InterfaceOf(clicked), ui) && Hooks.Mouse!.GetValue(Hooks.InterfaceOf(clicked)) is System.Numerics.Vector2,
                "the board click finds its interface and the mouse pixel");
            Pass(ReachesPick(clicked) && ReachesPick(pressed), "the container pick runs from the board click and from the container press");
        }
        catch (Exception e) { Pass(false, $"board click glue: {e.GetBaseException().Message}"); }

        var layout = MyGuiReader.ReadLayout(Path.Combine(root, "QuestBoard.layout"));
        var names = layout.Widgets.Select(w => w.Name).Where(n => n.Length > 0).ToHashSet();
        var wanted = new List<string> { "GqRoot", "GqRank", "GqRepBar", "GqRepText", "GqNext", "GqReroll", "GqRefresh", "GqFloor", "GqStatus",
            "GqCharterHead", "GqCharterNext", "GqCharterBox", "GqCharterNames" };
        for (int i = 0; i < BoardBinder.OfferRows; i++) wanted.AddRange([$"GqOffer{i}", $"GqOffer{i}Title", $"GqOffer{i}Info", $"GqAccept{i}"]);
        for (int j = 0; j < BoardBinder.QuestRows; j++) wanted.AddRange([$"GqQuest{j}", $"GqQuest{j}Title", $"GqQuest{j}Info", $"GqDeliver{j}", $"GqComplete{j}", $"GqDrop{j}"]);
        var absent = wanted.Where(w => !names.Contains(w)).ToList();
        Pass(absent.Count == 0, $"QuestBoard.layout has the {wanted.Count} widgets the binder fills{(absent.Count > 0 ? "; missing " + string.Join(", ", absent) : "")}");

        try
        {
            var group = (Meitou.Modding.ModSettingsGroup)Activator.CreateInstance(typeof(Meitou.Modding.ModSettingsGroup), BindingFlags.Instance | BindingFlags.NonPublic,
                null, ["GuildQuests", "GuildQuests", new SettingsPage()], null)!;
            Pass(group.Settings.All(x => x.IsDefault), $"settings page builds: {group.Settings.Count} settings ({string.Join(", ", group.Settings.Select(x => $"{x.Key}={x.Text}"))})");
        }
        catch (Exception e) { Pass(false, $"settings page: {(e.InnerException ?? e).Message}"); }
        Console.WriteLine(failed == 0 ? "ALL PASS" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The game's container pick runs from <paramref name="owner"/> (an exception inside the pick still means it was reached).</summary>
    static bool ReachesPick(object owner)
    {
        try { Hooks.PickAt(owner, default); return true; }
        catch (TargetInvocationException) { return true; }
    }
}
