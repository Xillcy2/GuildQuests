using HarmonyLib;
using Meitou.Modding;
using GuildQuests.Game;

namespace GuildQuests.Ui;

/// <summary>
/// Installs each part on its own (design §10): a part whose members are missing, or whose patch throws, logs one line and stays off; the others run.
/// The board window falls back to the plain panel; the kill count has no fallback (quests that count kills then never progress, and the log says so).
/// </summary>
static class Parts
{
    static readonly List<string> on = [], off = [];
    internal const string FightRulesPart = "trial fight rules";

    /// <summary>Whether a part was installed (its members found and its patches applied).</summary>
    internal static bool On(string name) => on.Contains(name);

    internal static string Summary => $"on [{string.Join(", ", on)}]" + (off.Count > 0 ? $", off [{string.Join(", ", off)}]" : "");

    internal sealed record Part(string Name, (string Name, object? Member)[] Needs, Action<Harmony> Install);

    /// <summary>Every part (shared with GuildQuestsTools' offline "hooks" check). Later milestones add rows here.</summary>
    internal static List<Part> Table(string folder) =>
    [
        new("kill count", [("FactionDeeds.Blow", Hooks.Blow)], Kills.Install),
        new("shop by rank", [("TradeSystem.Refill", Hooks.Refill)], RankShop.Install),
        // 0.5: the trial fight's rules (FightRules); FloorTrialPart starts no fight while this part is off.
        new(FightRulesPart, [("CombatSystem.Apply", Hooks.CombatApply), ("CombatSystem.BoltHit", Hooks.BoltHit), ("CarrySystem.BeginPickUp", Hooks.BeginPickUp),
            ("MedicalState.ApplyHit", Hooks.ApplyHit), ("MedicalState.Die", Hooks.Die), ("MedicalState.Sever", Hooks.Sever),
            ("MedicalState.Decapitate", Hooks.Decapitate), ("MedicalState.KnockOut", Hooks.KnockOut), ("CombatSystem.Engage", Hooks.Engage),
            ("CombatSystem.ChooseTarget", Hooks.ChooseTarget), ("AggroSystem.FindFoe", Hooks.FindFoe), ("CombatSystem.BestAttackerOf", Hooks.BestAttackerOf),
            ("TownDutySystem.Intruder", Hooks.Intruder), ("KidnapSystem.IsVictim", Hooks.IsVictim),
            ("CrimeSystem.Hit", Hooks.CrimeHit), ("CrimeSystem.SetPending", Hooks.CrimeSet)], FightRules.Install),
#if MEITOU_CLASSIC
        new("board window", [("PlayerInterface.LoadUi", Hooks.LoadUi), ("BindFaithfulScreen", Hooks.Bind), ("faithfulScreens", Hooks.Screens)],
            h => BoardScreen.Install(h, folder)),
        new("guild and quest map pins", [("PlayerInterface.AddMapContent", Hooks.AddMapContent)], QuestMapPins.Install),
        new("receptionist line", [("DialogueSystem.MarkUsed", Hooks.MarkUsed), ("Conversation.Npc", Hooks.ConversationNpc)], Opener.InstallLine),
        new("board click", [("PlayerInterface.SetBuilding", Hooks.SetBuilding), ("PlayerInterface.mouse", Hooks.Mouse), ("PlayerInterface.PickContainer", Hooks.PickContainer)],
            Opener.InstallClick),
        new("board right click", [("PlayerInterface.ContainerClick", Hooks.ContainerClick), ("PlayerInterface.ContainerPointer", Hooks.ContainerPointer),
            ("PlayerInterface.PickContainer", Hooks.PickContainer)], Opener.InstallRightClick),
#else
        // 0.17.2: the interface members moved to the parts the interface holds (Hooks).
        new("board window", [("PlayerInterface.LoadUi", Hooks.LoadUi), ("ScreenRouter.BindFaithfulScreen", Hooks.Bind), ("PlayerInterface.FaithfulScreens", Hooks.Screens)],
            h => BoardScreen.Install(h, folder)),
        new("guild and quest map pins", [("WorldMap.AddMapContent", Hooks.AddMapContent)], QuestMapPins.Install),
        new("receptionist line", [("DialogueSystem.MarkUsed", Hooks.MarkUsed), ("Conversation.Npc", Hooks.ConversationNpc)], Opener.InstallLine),
        new("board click", [("BuildingSelection.SetBuilding", Hooks.SetBuilding), ("BuildingSelection interface", Hooks.BuildingsInterface),
            ("PlayerInterface.Mouse", Hooks.Mouse), ("PlayerInterface.Furniture", Hooks.Furniture), ("FurnitureUse.PickContainer", Hooks.PickContainer)],
            Opener.InstallClick),
        new("board right click", [("FurnitureUse.ContainerClick", Hooks.ContainerClick), ("FurnitureUse.ContainerPointer", Hooks.ContainerPointer),
            ("FurnitureUse.PickContainer", Hooks.PickContainer)], Opener.InstallRightClick),
#endif
    ];

    internal static void Install(ModContext c)
    {
        foreach (var part in Table(c.Folder)) Try(c, part);
        c.AddUi(new FallbackPanel());      // opens boards asked for in dialogue every frame; draws the plain board when the window is off
        if (!on.Contains("board window")) on.Add("plain board panel");
    }

    static void Try(ModContext c, Part part)
    {
        var missing = Hooks.Missing(part.Needs);
        if (missing.Count > 0) { c.LogError($"{part.Name} off ({string.Join(", ", missing)} not found)"); off.Add(part.Name); return; }
        try { part.Install(c.Harmony); on.Add(part.Name); }
        catch (Exception e) { c.LogError($"{part.Name} off ({e.GetBaseException().Message})"); off.Add(part.Name); }
    }
}
