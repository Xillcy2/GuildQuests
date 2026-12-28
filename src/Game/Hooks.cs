using System.Reflection;
using HarmonyLib;
#if MEITOU_CLASSIC
using Meitou.Engine;
#endif
using Meitou.Simulation;
#if MEITOU_CLASSIC
using Meitou.Ui;
#endif
using Meitou.Simulation.Locks;

namespace GuildQuests.Game;

/// <summary>
/// The game's internal members the mod patches or reads, found by name (they move between nightlies; MeitouClient 96e9409). Each part names the
/// members it needs; a missing one turns only that part off, with one log line (design §10).
/// </summary>
static class Hooks
{
    // ---- simulation ----
    internal static readonly MethodInfo? Blow = AccessTools.Method(typeof(FactionDeeds), nameof(FactionDeeds.Blow));
    internal static readonly Type? Dialogue = AccessTools.TypeByName("Meitou.Simulation.Dialogue.DialogueSystem");
    internal static readonly Type? Conversation = Dialogue is null ? null : AccessTools.Inner(Dialogue, "Conversation");
    /// <summary>Private <c>MarkUsed(World, Conversation, DialogueNode)</c>: every line said or picked, right before its effects.</summary>
    internal static readonly MethodInfo? MarkUsed = Dialogue is null ? null : AccessTools.Method(Dialogue, "MarkUsed");
    internal static readonly FieldInfo? ConversationNpc = Conversation is null ? null : AccessTools.Field(Conversation, "Npc");
    internal static readonly FieldInfo? ConversationPlayer = Conversation is null ? null : AccessTools.Field(Conversation, "Player");

    /// <summary>Private <c>PopulationSystem.Despawn(World, Platoon, bool killed, bool release)</c>: the game's own removal of a platoon (people, squad, AI memory).
    /// The 0.22.2 nightlies added <c>PlatoonGone why = Despawned, int by = -1</c> (the platoon observers hear why): call it through <see cref="Args"/>.</summary>
    internal static readonly MethodInfo? Despawn = WithOptionalTail(typeof(PopulationSystem), "Despawn", [typeof(World), typeof(Platoon), typeof(bool), typeof(bool)]);
    /// <summary>Public <c>CombatSystem.Apply(World, in Effect)</c>: every blow lands here (serial), with no check that the target is already down.</summary>
    internal static readonly MethodInfo? CombatApply = AccessTools.Method(typeof(Meitou.Simulation.Combat.CombatSystem), "Apply", [typeof(World), typeof(Effect).MakeByRefType()]);
    /// <summary>Public <c>CarrySystem.BeginPickUp(World, int carrier, CharacterId body, ...)</c>: every NPC lift of a body (town duty, kidnap, arrest) starts here.</summary>
    internal static readonly MethodInfo? BeginPickUp = AccessTools.Method(typeof(Meitou.Simulation.Carrying.CarrySystem), "BeginPickUp");

    /// <summary>0.8.2: public <c>CrimeSystem.Hit(World, int attacker, int defender, bool)</c> (a blow with police books an Assault at once) and public
    /// <c>CrimeSystem.SetPending(World, int culprit, CrimeCode, int victimFaction, ...)</c> (every crime is set here).</summary>
    internal static readonly MethodInfo? CrimeHit = AccessTools.Method(typeof(Meitou.Simulation.Crime.CrimeSystem), "Hit", [typeof(World), typeof(int), typeof(int), typeof(bool)]);
    internal static readonly MethodInfo? CrimeSet = AccessTools.Method(typeof(Meitou.Simulation.Crime.CrimeSystem), "SetPending");

    /// <summary>Private <c>TradeSystem.Refill(World, Squad, Shop, SquadTemplate)</c>: a trader's restock from its own template.</summary>
    internal static readonly MethodInfo? Refill = AccessTools.Method(typeof(Meitou.Simulation.Trading.TradeSystem), "Refill",
        [typeof(World), typeof(Squad), typeof(Meitou.Simulation.Trading.Shop), typeof(Meitou.Data.Gameplay.SquadTemplate)]);

    // ---- 0.5 trial fights (names and signatures the same in 0.16.1-nightly.20261106.2, 0.17.1 and 0.17.2-nightly.20261109) ----
    /// <summary>Private <c>MedicalState.Die(DeathCause, List&lt;MedicalEvent&gt;?)</c>: every death (vital part, blood loss, starvation, butchered, eaten).</summary>
    internal static readonly MethodInfo? Die = AccessTools.Method(typeof(Meitou.Simulation.Bodies.MedicalState), "Die",
        [typeof(Meitou.Simulation.Bodies.DeathCause), typeof(List<Meitou.Simulation.Bodies.MedicalEvent>)]);
    /// <summary>Public <c>MedicalState.Sever(int part, in MedicalContext, List&lt;MedicalEvent&gt;?)</c>: a limb cut off.</summary>
    internal static readonly MethodInfo? Sever = AccessTools.Method(typeof(Meitou.Simulation.Bodies.MedicalState), "Sever",
        [typeof(int), typeof(Meitou.Simulation.Bodies.MedicalContext).MakeByRefType(), typeof(List<Meitou.Simulation.Bodies.MedicalEvent>)]);
    /// <summary>
    /// Public <c>MedicalState.Decapitate(List&lt;MedicalEvent&gt;?)</c>: the head cut off by the blow that destroyed it. CheckPart calls it right after
    /// <c>Die</c> whether or not the death happened, so a refused death alone left a living, headless fighter (review 2026-11-09).
    /// </summary>
    internal static readonly MethodInfo? Decapitate = AccessTools.Method(typeof(Meitou.Simulation.Bodies.MedicalState), "Decapitate",
        [typeof(List<Meitou.Simulation.Bodies.MedicalEvent>)]);
    /// <summary>
    /// Public <c>MedicalState.KnockOut(float seconds, List&lt;MedicalEvent&gt;?)</c>: a knock-out set directly, not by a blow: the stealth knock-out (whose
    /// strike passes no other hook), kidnapping, a lift's put-down, the getting-up knock-down, shackles (second review, 2026-11-09).
    /// </summary>
    internal static readonly MethodInfo? KnockOut = AccessTools.Method(typeof(Meitou.Simulation.Bodies.MedicalState), "KnockOut",
        [typeof(float), typeof(List<Meitou.Simulation.Bodies.MedicalEvent>)]);
    /// <summary>Public <c>MedicalState.ApplyHit(int part, in HitDamage, in MedicalContext, List&lt;MedicalEvent&gt;?)</c>: every blow's damage.</summary>
    internal static readonly MethodInfo? ApplyHit = AccessTools.Method(typeof(Meitou.Simulation.Bodies.MedicalState), "ApplyHit",
        [typeof(int), typeof(Meitou.Simulation.Bodies.HitDamage).MakeByRefType(), typeof(Meitou.Simulation.Bodies.MedicalContext).MakeByRefType(),
            typeof(List<Meitou.Simulation.Bodies.MedicalEvent>)]);
    /// <summary>Private <c>CombatSystem.Engage(World, CharacterTable, CharacterId attacker, AttackOrder, int now)</c>: an attack order taking hold (serial).
    /// The 0.22.2 nightlies added <c>TaskType? ordered = null</c>; the prefix names only the parameters it reads, so it fits both.</summary>
    internal static readonly MethodInfo? Engage = WithOptionalTail(typeof(Meitou.Simulation.Combat.CombatSystem), "Engage",
        [typeof(World), typeof(CharacterTable), typeof(CharacterId), typeof(Meitou.Simulation.Combat.AttackOrder), typeof(int)]);
    /// <summary>Private <c>CombatSystem.ChooseTarget(World, int i, in CombatSlot, CharacterCold)</c>: a fighter's next target (slot, -1 none; parallel).</summary>
    internal static readonly MethodInfo? ChooseTarget = AccessTools.Method(typeof(Meitou.Simulation.Combat.CombatSystem), "ChooseTarget",
        [typeof(World), typeof(int), typeof(Meitou.Simulation.Combat.CombatSlot).MakeByRefType(), typeof(CharacterCold)]);
    /// <summary>Private <c>TownDutySystem.Intruder(World, int slot, CharacterCold, CampaignTown)</c> (a body a town resident would carry off) and public
    /// <c>KidnapSystem.IsVictim(World, int slot, int faction)</c>.</summary>
    internal static readonly MethodInfo? Intruder = AccessTools.Method(typeof(Meitou.Simulation.Kidnap.TownDutySystem), "Intruder",
        [typeof(World), typeof(int), typeof(CharacterCold), typeof(CampaignTown)]);
    internal static readonly MethodInfo? IsVictim = AccessTools.Method(typeof(Meitou.Simulation.Kidnap.KidnapSystem), "IsVictim", [typeof(World), typeof(int), typeof(int)]);
    /// <summary>Private <c>CombatSystem.BoltHit(World, in Projectile, int v, bool intended)</c>: a crossbow bolt landing in a body (bolts do not go through
    /// Apply); <c>Projectile</c> has a public <c>Shooter</c> slot. Up to 0.17.2 it is a private struct inside CombatSystem; 0.17.3 moved it out to its own
    /// internal struct <c>Meitou.Simulation.Combat.Projectile</c> (ProjectileFlight.cs) and BoltHit became internal: with only the nested lookup the whole
    /// trial fight rules part stayed off on 0.17.3 and no trial fight could start (hooks check, 2026-11-10).</summary>
    internal static readonly Type? Projectile = AccessTools.Inner(typeof(Meitou.Simulation.Combat.CombatSystem), "Projectile")
        ?? AccessTools.TypeByName("Meitou.Simulation.Combat.Projectile");
    internal static readonly MethodInfo? BoltHit = Projectile is null ? null : AccessTools.Method(typeof(Meitou.Simulation.Combat.CombatSystem), "BoltHit",
        [typeof(World), Projectile.MakeByRefType(), typeof(int), typeof(bool)]);
    /// <summary>Public <c>AggroSystem.FindFoe(World, int slot, FoeFinder, pending)</c> (an NPC's attack goal finding a foe; namespace Meitou.Simulation up to
    /// 0.17.1, Meitou.Simulation.Aggro from 0.17.2) and public <c>CombatSystem.BestAttackerOf(World, int subject, int looker, pending)</c> (a joiner's foe).</summary>
#if MEITOU_CLASSIC
    internal static readonly Type? Aggro = AccessTools.TypeByName("Meitou.Simulation.AggroSystem");
#else
    internal static readonly Type? Aggro = AccessTools.TypeByName("Meitou.Simulation.Aggro.AggroSystem");
#endif
    internal static readonly MethodInfo? FindFoe = Aggro is null ? null : AccessTools.Method(Aggro, "FindFoe");
    internal static readonly MethodInfo? BestAttackerOf = AccessTools.Method(typeof(Meitou.Simulation.Combat.CombatSystem), "BestAttackerOf");

    // ---- interface (MeitouClient.dll, not referenced: by name) ----
    internal static readonly Type? Interface = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
#if MEITOU_CLASSIC
    internal static readonly MethodInfo? LoadUi = Interface is null ? null : AccessTools.Method(Interface, "LoadUi");
    internal static readonly MethodInfo? Bind = Interface is null ? null : AccessTools.Method(Interface, "BindFaithfulScreen", [typeof(string)]);
    internal static readonly MethodInfo? AddMapContent = Interface is null ? null : AccessTools.Method(Interface, "AddMapContent");
    internal static readonly MethodInfo? SetBuilding = Interface is null ? null : AccessTools.Method(Interface, "SetBuilding");
    internal static readonly MethodInfo? Notice = Interface is null ? null : AccessTools.Method(Interface, "Notice");
    internal static readonly FieldInfo? Screens = Interface is null ? null : AccessTools.Field(Interface, "faithfulScreens");
    /// <summary>The interface's world session (a captured constructor parameter: found by its type).</summary>
    internal static readonly FieldInfo? Session = Interface is null ? null
        : AccessTools.GetDeclaredFields(Interface).FirstOrDefault(f => f.FieldType == typeof(WorldSession));
    /// <summary>The board click (2026-11-07): the pixel of the last mouse event, and the game's own pick of the interior container under a pixel
    /// (<c>ContainerSpot? PickContainer(Vector2)</c>: hull then collision, never one hidden behind a wall or above the floor shown).</summary>
    internal static readonly FieldInfo? Mouse = Interface is null ? null : AccessTools.Field(Interface, "mouse");
    internal static readonly MethodInfo? PickContainer = Interface is null ? null : AccessTools.Method(Interface, "PickContainer", [typeof(System.Numerics.Vector2)]);
    /// <summary>Private <c>bool ContainerClick(Vector2, bool alt)</c>: a right press on a container (the open order or its menu); private
    /// <c>string ContainerPointer(ContainerSpot)</c>: the pointer over one while someone is selected.</summary>
    internal static readonly MethodInfo? ContainerClick = Interface is null ? null : AccessTools.Method(Interface, "ContainerClick", [typeof(System.Numerics.Vector2), typeof(bool)]);
    internal static readonly MethodInfo? ContainerPointer = Interface is null ? null : AccessTools.Method(Interface, "ContainerPointer");
    /// <summary>Optional UI scale; map pins fall back to 1× when a nightly lacks it.</summary>
    internal static readonly PropertyInfo? UiScale = Interface is null ? null : AccessTools.Property(Interface, "UiScale");
#else
    // 0.17.2-nightly.20261109 split the interface into parts it holds as internal properties, each made with the interface as its constructor
    // parameter: a screen's bindings are ScreenRouter's, the world map WorldMap's, the selected building BuildingSelection's, the interior containers
    // (furniture) FurnitureUse's. Each member is looked up on the part it moved to; the interface's own fields were renamed (faithfulScreens ->
    // FaithfulScreens, mouse -> Mouse).
    internal static readonly Type? Router = AccessTools.TypeByName("Meitou.Game.Ui.ScreenRouter");
    internal static readonly Type? WorldMap = AccessTools.TypeByName("Meitou.Game.Ui.WorldMap");
    internal static readonly Type? Buildings = AccessTools.TypeByName("Meitou.Game.Building.BuildingSelection");
    internal static readonly Type? FurnitureUse = AccessTools.TypeByName("Meitou.Game.Ui.FurnitureUse");
    internal static readonly MethodInfo? LoadUi = Interface is null ? null : AccessTools.Method(Interface, "LoadUi");
    internal static readonly MethodInfo? Bind = Router is null ? null : AccessTools.Method(Router, "BindFaithfulScreen", [typeof(string)]);
    internal static readonly MethodInfo? AddMapContent = WorldMap is null ? null : AccessTools.Method(WorldMap, "AddMapContent");
    internal static readonly MethodInfo? SetBuilding = Buildings is null ? null : AccessTools.Method(Buildings, "SetBuilding");
    internal static readonly MethodInfo? Notice = Interface is null ? null : AccessTools.Method(Interface, "Notice");
    internal static readonly FieldInfo? Screens = Interface is null ? null : AccessTools.Field(Interface, "FaithfulScreens");
    /// <summary>The interface's session: since Meitou 0.28 the internal property <c>Session</c> of type <see cref="ClientSession"/> (a local game's
    /// <see cref="WorldSession"/>, or a multiplayer client's replica); only its snapshot is read.</summary>
    internal static readonly PropertyInfo? Session = Interface is null ? null
        : AccessTools.Property(Interface, "Session") is { } p && p.PropertyType == typeof(ClientSession) ? p : null;
    /// <summary>The board click (2026-11-07): the pixel of the last mouse event, and the game's own pick of the interior container under a pixel
    /// (<c>ContainerSpot? FurnitureUse.PickContainer(Vector2)</c>: hull then collision, never one hidden behind a wall or above the floor shown).</summary>
    internal static readonly FieldInfo? Mouse = Interface is null ? null : AccessTools.Field(Interface, "Mouse");
    internal static readonly MethodInfo? PickContainer = FurnitureUse is null ? null : AccessTools.Method(FurnitureUse, "PickContainer", [typeof(System.Numerics.Vector2)]);
    /// <summary>Internal <c>bool FurnitureUse.ContainerClick(Vector2, bool alt)</c>: a right press on a container (the open order or its menu); internal
    /// <c>string FurnitureUse.ContainerPointer(ContainerSpot)</c>: the pointer over one while someone is selected.</summary>
    internal static readonly MethodInfo? ContainerClick = FurnitureUse is null ? null : AccessTools.Method(FurnitureUse, "ContainerClick", [typeof(System.Numerics.Vector2), typeof(bool)]);
    internal static readonly MethodInfo? ContainerPointer = FurnitureUse is null ? null : AccessTools.Method(FurnitureUse, "ContainerPointer");
    /// <summary>Optional UI scale (WorldMap's, the instance AddMapContent runs on); map pins fall back to 1× when a nightly lacks it.</summary>
    internal static readonly PropertyInfo? UiScale = WorldMap is null ? null : AccessTools.Property(WorldMap, "UiScale");
    /// <summary>The interface's FurnitureUse part (where the container pick is), and the interface a BuildingSelection belongs to (its captured
    /// constructor parameter: found by its type).</summary>
    internal static readonly PropertyInfo? Furniture = Interface is null ? null : AccessTools.Property(Interface, "Furniture");
    internal static readonly FieldInfo? BuildingsInterface = Buildings is null || Interface is null ? null
        : AccessTools.GetDeclaredFields(Buildings).FirstOrDefault(f => f.FieldType == Interface);
#endif

    /// <summary>The newest player interface and its screen host (set by the LoadUi postfix; window thread).</summary>
    internal static object? Ui;
    internal static MyGuiScreenHost? Host;

    /// <summary>
    /// The method <paramref name="name"/> of <paramref name="type"/> whose parameters are <paramref name="lead"/>, or <paramref name="lead"/> followed by
    /// optional parameters only (a later game may add trailing optional parameters to a method we patch or call: the 0.22.2 nightlies did to Despawn and
    /// Engage); the exact form first.
    /// </summary>
    internal static MethodInfo? WithOptionalTail(Type type, string name, Type[] lead)
    {
        if (AccessTools.Method(type, name, lead) is { } exact) return exact;
        foreach (var m in AccessTools.GetDeclaredMethods(type))
        {
            if (m.Name != name) continue;
            var ps = m.GetParameters();
            if (ps.Length <= lead.Length) continue;
            bool ok = true;
            for (int i = 0; i < ps.Length && ok; i++) ok = i < lead.Length ? ps[i].ParameterType == lead[i] : ps[i].IsOptional;
            if (ok) return m;
        }
        return null;
    }

    /// <summary>The arguments for <paramref name="m"/>: <paramref name="lead"/>, then each further (optional) parameter's default.</summary>
    internal static object?[] Args(MethodInfo m, params object?[] lead)
    {
        var ps = m.GetParameters();
        var args = new object?[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            if (i < lead.Length) { args[i] = lead[i]; continue; }
            var p = ps[i];
            var type = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
            object? v = p.HasDefaultValue ? p.DefaultValue : null;
            if (v is null || v is DBNull)
                args[i] = p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) is null ? Activator.CreateInstance(p.ParameterType) : null;
            else args[i] = type.IsEnum && v.GetType() != type ? Enum.ToObject(type, v) : v;
        }
        return args;
    }

    /// <summary>The names in <paramref name="needs"/> that were not found.</summary>
    internal static List<string> Missing(params (string Name, object? Member)[] needs) => needs.Where(n => n.Member is null).Select(n => n.Name).ToList();

    /// <summary>Every member, for the offline hook check.</summary>
    internal static (string Name, object? Member)[] All =>
    [
        ("FactionDeeds.Blow", Blow), ("TradeSystem.Refill", Refill), ("PopulationSystem.Despawn", Despawn), ("CombatSystem.Apply", CombatApply),
        ("CarrySystem.BeginPickUp", BeginPickUp), ("DialogueSystem.MarkUsed", MarkUsed), ("Conversation.Npc", ConversationNpc), ("Conversation.Player", ConversationPlayer),
        ("MedicalState.Die", Die), ("MedicalState.Sever", Sever), ("MedicalState.Decapitate", Decapitate), ("MedicalState.KnockOut", KnockOut), ("MedicalState.ApplyHit", ApplyHit),
        ("CombatSystem.Engage", Engage), ("CombatSystem.ChooseTarget", ChooseTarget), ("TownDutySystem.Intruder", Intruder), ("KidnapSystem.IsVictim", IsVictim),
        ("CrimeSystem.Hit", CrimeHit), ("CrimeSystem.SetPending", CrimeSet),
        ("CombatSystem.BoltHit", BoltHit), ("AggroSystem.FindFoe", FindFoe), ("CombatSystem.BestAttackerOf", BestAttackerOf),
#if MEITOU_CLASSIC
        ("PlayerInterface", Interface), ("PlayerInterface.LoadUi", LoadUi), ("PlayerInterface.BindFaithfulScreen", Bind),
        ("PlayerInterface.AddMapContent", AddMapContent),
        ("PlayerInterface.SetBuilding", SetBuilding), ("PlayerInterface.Notice", Notice), ("PlayerInterface.faithfulScreens", Screens),
        ("PlayerInterface session", Session), ("PlayerInterface.mouse", Mouse), ("PlayerInterface.PickContainer", PickContainer),
        ("PlayerInterface.ContainerClick", ContainerClick), ("PlayerInterface.ContainerPointer", ContainerPointer),
#else
        ("PlayerInterface", Interface), ("PlayerInterface.LoadUi", LoadUi), ("ScreenRouter.BindFaithfulScreen", Bind),
        ("WorldMap.AddMapContent", AddMapContent), ("WorldMap.UiScale", UiScale),
        ("BuildingSelection.SetBuilding", SetBuilding), ("BuildingSelection interface", BuildingsInterface), ("PlayerInterface.Notice", Notice),
        ("PlayerInterface.FaithfulScreens", Screens), ("PlayerInterface session", Session), ("PlayerInterface.Mouse", Mouse),
        ("PlayerInterface.Furniture", Furniture), ("FurnitureUse.PickContainer", PickContainer),
        ("FurnitureUse.ContainerClick", ContainerClick), ("FurnitureUse.ContainerPointer", ContainerPointer),
#endif
    ];

    /// <summary>A line on the player's message panel from the window thread (the sim posts with <c>World.Post</c>).</summary>
    internal static void Say(string text)
    {
        if (Ui is { } ui && Notice is { } n) n.Invoke(ui, [text, false, null]);
    }

    /// <summary>The player's characters this frame, from the interface's snapshot (window thread): id and position.</summary>
    internal static IEnumerable<CharacterSnapshot> PlayerCharacters()
    {
        if (Ui is null || Session?.GetValue(Ui) is not ClientSession s) yield break;
        foreach (var c in s.CurrentSnapshot.Characters)
            if (c.IsPlayer) yield return c;
    }

    /// <summary>The game's own pick of the interior container under <paramref name="pixel"/> (window thread). <paramref name="owner"/> is the
    /// instance a patched interface method ran on: the interface itself up to 0.17.1; from 0.17.2 the part it moved to (its FurnitureUse for the
    /// container press, its BuildingSelection for the building click), and the pick is the interface's FurnitureUse's.</summary>
    internal static ContainerSpot? PickAt(object owner, System.Numerics.Vector2 pixel)
    {
#if MEITOU_CLASSIC
        return PickContainer!.Invoke(owner, [pixel]) as ContainerSpot;
#else
        if (owner.GetType() != FurnitureUse) owner = Furniture!.GetValue(InterfaceOf(owner))!;
        return PickContainer!.Invoke(owner, [pixel]) as ContainerSpot;
#endif
    }

    /// <summary>The player interface a patched interface method ran on (see <see cref="PickAt"/>).</summary>
    internal static object InterfaceOf(object owner)
    {
#if MEITOU_CLASSIC
        return owner;
#else
        return owner.GetType() == Buildings ? BuildingsInterface!.GetValue(owner)! : owner;
#endif
    }
}
