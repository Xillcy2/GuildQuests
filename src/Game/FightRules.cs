using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace GuildQuests.Game;

/// <summary>
/// The trial fight's rules (0.5), active only while a fight runs (<see cref="Active"/>): only participants fight each other; their blades count as blunted
/// (cut and pierce become blunt, so no wound opens and no blood is lost); no single hit can destroy a part of one (it is capped below the destroyed
/// point, so the hit path never reaches Die, Decapitate or Sever: review 2026-11-09), and Die, Decapitate and Sever are refused besides; a downed
/// participant takes no blow and nobody lifts one; the officiant (<see cref="Protected"/>, at every time) is never hit, never targeted, never lifted and
/// never fights. <see cref="Benched"/>: participants out of the fight (down once, off the floor) and, for a few seconds after the end, everyone who
/// fought: still protected, but no fight with them is allowed and they are stopped (so nothing that was decided before the end can restart the fight
/// unprotected). Every other character in the world is untouched. All patches fail open (a throw lets the game's own behaviour run).
/// </summary>
/// <remarks>
/// Where each rule is enforced (engine source, 0.16.1-nightly.20261106.2 / 0.17.1 / 0.17.2-nightly.20261109; m3-fight-target.md H1-H7):
/// a melee blow lands in <c>CombatSystem.Apply</c> (<see cref="BeforeBlow"/>); a crossbow bolt does NOT go through Apply: it lands in the private
/// <c>CombatSystem.BoltHit(World, in Projectile, int victim, bool)</c> (<see cref="BeforeBolt"/>, found while writing this, 2026-11-09); every hit's damage
/// goes through <c>MedicalState.ApplyHit</c> (<see cref="BeforeHit"/>/<see cref="AfterHit"/>), which calls <c>Die</c> for a destroyed vital part and
/// <c>Sever</c> for a destroyed limb (<see cref="BeforeDie"/>, <see cref="BeforeSever"/>). An attack order takes hold in <c>Engage</c> (the hard gate),
/// a fighter picks its next target in <c>ChooseTarget</c>, an NPC finds a foe in <c>AggroSystem.FindFoe</c> and a joiner the attacker of its friend in
/// <c>BestAttackerOf</c>: the last two so the AI never wants a fight Engage refuses (examiners would otherwise walk downstairs toward your other people).
/// </remarks>
static class FightRules
{
    /// <summary>The fight's participants (serial writes, parallel reads: replaced whole).</summary>
    internal static volatile HashSet<CharacterId> Participants = [];
    /// <summary>The participants' medical states (by reference), for the medical patches, which do not know their character.</summary>
    internal static volatile HashSet<MedicalState> Bodies = new(ReferenceEqualityComparer.Instance);
    /// <summary>Officiants in the world now: never hurt, never targeted, never lifted, never fight.</summary>
    internal static volatile HashSet<CharacterId> Protected = [];
    internal static volatile HashSet<MedicalState> ProtectedBodies = new(ReferenceEqualityComparer.Instance);
    /// <summary>Out of the fight, still protected (their bodies stay in <see cref="Bodies"/>): no fight with them is allowed (serial writes, replaced whole).</summary>
    internal static volatile HashSet<CharacterId> Benched = [];
    internal static bool Active => Participants.Count > 0;
    /// <summary>The rules have someone to guard: a fight runs, or its benched people are still in their cool-down.</summary>
    internal static bool Guarding => Participants.Count > 0 || Benched.Count > 0;

    /// <summary>What the rules refused, for the F10 line and the real-game runs (Interlocked).</summary>
    internal static int RefusedBlows, RefusedBolts, RefusedDeaths, RefusedSevers, RefusedEngages, RefusedTargets, RefusedLifts, BluntedHits, CappedHits, RefusedDecapitations, RefusedKnockOuts;

    static readonly FieldInfo? ProjectileShooter = Hooks.Projectile is null ? null : AccessTools.Field(Hooks.Projectile, "Shooter");

    internal static void Install(Harmony h)
    {
        h.Patch(Hooks.CombatApply, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeBlow)));
        h.Patch(Hooks.BoltHit, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeBolt)));
        h.Patch(Hooks.BeginPickUp, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforePickUp)));
        h.Patch(Hooks.ApplyHit, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeHit)), postfix: new HarmonyMethod(typeof(FightRules), nameof(AfterHit)));
        h.Patch(Hooks.Die, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeDie)));
        h.Patch(Hooks.Sever, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeSever)));
        h.Patch(Hooks.Decapitate, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeDecapitate)));
        h.Patch(Hooks.KnockOut, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeKnockOut)));
        h.Patch(Hooks.Engage, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeEngage)));
        h.Patch(Hooks.ChooseTarget, postfix: new HarmonyMethod(typeof(FightRules), nameof(AfterChooseTarget)));
        h.Patch(Hooks.FindFoe, postfix: new HarmonyMethod(typeof(FightRules), nameof(AfterFindFoe)));
        h.Patch(Hooks.BestAttackerOf, postfix: new HarmonyMethod(typeof(FightRules), nameof(AfterBestAttackerOf)));
        h.Patch(Hooks.Intruder, postfix: new HarmonyMethod(typeof(FightRules), nameof(AfterIntruder)));
        h.Patch(Hooks.IsVictim, postfix: new HarmonyMethod(typeof(FightRules), nameof(AfterIsVictim)));
        InstallCrimeRules(h);
    }

    /// <summary>
    /// The examiners' faction index in this world (-1: none). 0.8.2: no blow with an examiner is a crime, at any time (they exist only for trials): the
    /// game booked an Assault on your fighter for every blow given or taken, witnesses kept it alive, and the town's guards beat you up on the way out
    /// (player report, 2026-12-28).
    /// </summary>
    internal static volatile int ExaminerFaction = -1;
    /// <summary>Trial blows that would have been a crime (Interlocked).</summary>
    internal static int RefusedCrimes;

    internal static void InstallCrimeRules(Harmony h)
    {
        h.Patch(Hooks.CrimeHit, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeCrimeHit)));
        h.Patch(Hooks.CrimeSet, prefix: new HarmonyMethod(typeof(FightRules), nameof(BeforeCrimeSet)));
    }

    static bool IsExaminer(World world, int slot) => ExaminerFaction >= 0 && world.Characters.Cold(slot)?.Faction == ExaminerFaction;

    /// <summary>A landed blow with an examiner books nothing (nor a crime the fighter already had pending).</summary>
    static bool BeforeCrimeHit(World world, int __1, int __2)
    {
        try
        {
            if (!IsExaminer(world, __1) && !IsExaminer(world, __2)) return true;
            Interlocked.Increment(ref RefusedCrimes);
            return false;
        }
        catch { return true; }
    }

    /// <summary>No crime against the examiners, nor by one.</summary>
    static bool BeforeCrimeSet(World world, int __1, int __3, ref bool __result)
    {
        try
        {
            if (ExaminerFaction < 0 || __3 != ExaminerFaction && !IsExaminer(world, __1)) return true;
            Interlocked.Increment(ref RefusedCrimes);
            __result = false;
            return false;
        }
        catch { return true; }
    }

    /// <summary>
    /// Whether <paramref name="a"/> may fight <paramref name="b"/>: never an officiant or a benched character on either side; while a fight runs, only two
    /// participants or two non-participants.
    /// </summary>
    internal static bool Allowed(CharacterId a, CharacterId b)
    {
        var shielded = Protected;
        if (shielded.Count > 0 && (shielded.Contains(a) || shielded.Contains(b))) return false;
        var bench = Benched;
        if (bench.Count > 0 && (bench.Contains(a) || bench.Contains(b))) return false;
        var p = Participants;
        return p.Count == 0 || p.Contains(a) == p.Contains(b);
    }

    static bool Guarded(CharacterId id) => Participants.Contains(id) || Benched.Contains(id);

    /// <summary>A melee blow lands only between characters <see cref="Allowed"/> to fight; none on a downed participant.</summary>
    static bool BeforeBlow(World world, in Effect e)
    {
        try
        {
            if (e.Kind != CombatSystem.BlowEffect) return true;
            if (!Guarding && Protected.Count == 0) return true;
            var target = world.Characters.IdOf(e.Target);
            if (!Allowed(world.Characters.IdOf(e.Source), target)
                || Participants.Contains(target) && world.Characters.Cold(e.Target) is { Medical.Incapacitated: true })
            {
                Interlocked.Increment(ref RefusedBlows);
                return false;
            }
            return true;
        }
        catch { return true; }
    }

    /// <summary>A crossbow bolt (its own landing path, not Apply) hits only a character its shooter is <see cref="Allowed"/> to fight; none a downed participant.</summary>
    static bool BeforeBolt(World world, object[] __args, int v)
    {
        try
        {
            if (!Guarding && Protected.Count == 0) return true;
            if (ProjectileShooter is null || __args[1] is not { } projectile || ProjectileShooter.GetValue(projectile) is not int shooter) return true;
            var target = world.Characters.IdOf(v);
            bool shooterKnown = shooter >= 0 && shooter < world.Characters.HighWater;
            var from = shooterKnown ? world.Characters.IdOf(shooter) : CharacterId.None;
            if (!Allowed(from, target) || Participants.Contains(target) && world.Characters.Cold(v) is { Medical.Incapacitated: true })
            {
                Interlocked.Increment(ref RefusedBolts);
                return false;
            }
            return true;
        }
        catch { return true; }
    }

    /// <summary>Nobody lifts an officiant, nor a participant while the fight runs.</summary>
    static bool BeforePickUp(World world, int carrier, CharacterId body, ref bool __result)
    {
        try
        {
            if (!Protected.Contains(body) && !Guarded(body)) return true;
            Interlocked.Increment(ref RefusedLifts);
            __result = false;
            return false;
        }
        catch { return true; }
    }

    /// <summary>
    /// Blunted blades: cut and pierce become blunt on a participant's body (no wound, no bleeding); an officiant takes nothing. And no hit destroys the
    /// part it lands on: a blunt hit lowers the part's flesh - stun + rig by exactly its blunt plus extra stun (ApplyHit: flesh by blunt x the
    /// permanent share, stun by the rest), and the part is destroyed under -MaxHp (HealthPart.IsDestroyed), so the hit is scaled down to leave it
    /// above that (a tenth spare for a robot part's wear, which lowers MaxHp in the same hit). The part can still go down (a knock-out). ApplyHit's
    /// first argument is the part (<c>__0</c>, whatever its name).
    /// </summary>
    static void BeforeHit(MedicalState __instance, int __0, ref HitDamage __1)
    {
        try
        {
            ref HitDamage hit = ref __1;
            if (ProtectedBodies.Contains(__instance)) { hit = new HitDamage(0, 0, 0, 0, hit.Scale); return; }
            if (!Bodies.Contains(__instance)) return;
            if (hit.Cut > 0 || hit.Pierce > 0) Interlocked.Increment(ref BluntedHits);
            float blunt = hit.Blunt + hit.Cut + hit.Pierce, extra = hit.ExtraStun;
            var parts = __instance.Parts;
            if (__0 >= 0 && __0 < parts.Count)
            {
                var p = parts[__0];
                (blunt, extra, bool capped) = Core.TrialHits.Cap(p.Flesh - p.Stun + p.Rig, p.MaxHp, blunt, extra);
                if (capped) Interlocked.Increment(ref CappedHits);
            }
            hit = hit with { Blunt = blunt, Cut = 0, Pierce = 0, ExtraStun = extra };
        }
        catch { }
    }

    /// <summary>
    /// No participant keeps a destroyed part, vital or not (blunt still takes flesh through the permanent-organ-damage share, and the medical tick cuts
    /// off a destroyed limb): every part's flesh is held just above its destroyed point, by the blow's test (with the splint) and the tick's (without).
    /// </summary>
    static void AfterHit(MedicalState __instance)
    {
        try
        {
            if (!Bodies.Contains(__instance)) return;
            foreach (var p in __instance.Parts)
            {
                float least = -p.MaxHp + 1 + p.Stun - Math.Min(0, p.Rig);
                if (p.Flesh < least) p.Flesh = least;
            }
        }
        catch { }
    }

    static bool Shielded(MedicalState body) => Bodies.Contains(body) || ProtectedBodies.Contains(body);

    static bool BeforeDie(MedicalState __instance)
    {
        try
        {
            if (!Shielded(__instance)) return true;
            Interlocked.Increment(ref RefusedDeaths);
            return false;
        }
        catch { return true; }
    }

    static bool BeforeSever(MedicalState __instance)
    {
        try
        {
            if (!Shielded(__instance)) return true;
            Interlocked.Increment(ref RefusedSevers);
            return false;
        }
        catch { return true; }
    }

    /// <summary>
    /// No knock-out set directly on a guarded or protected body: a stealth knock-out from outside the fight would bench an examiner for good (a win
    /// nobody fought). A participant goes down only by the fight's own blows.
    /// </summary>
    static bool BeforeKnockOut(MedicalState __instance)
    {
        try
        {
            if (!Shielded(__instance)) return true;
            Interlocked.Increment(ref RefusedKnockOuts);
            return false;
        }
        catch { return true; }
    }

    static bool BeforeDecapitate(MedicalState __instance)
    {
        try
        {
            if (!Shielded(__instance)) return true;
            Interlocked.Increment(ref RefusedDecapitations);
            return false;
        }
        catch { return true; }
    }

    /// <summary>An attack order between characters not <see cref="Allowed"/> to fight does not take hold (the hard gate, serial).</summary>
    static bool BeforeEngage(CharacterId attacker, AttackOrder order, ref bool __result)
    {
        try
        {
            if (Allowed(attacker, order.Target)) return true;
            Interlocked.Increment(ref RefusedEngages);
            __result = false;
            return false;
        }
        catch { return true; }
    }

    /// <summary>A fighter's next target (parallel: reads only).</summary>
    static void AfterChooseTarget(World world, int i, ref int __result)
    {
        try
        {
            if (__result < 0 || Allowed(world.Characters.IdOf(i), world.Characters.IdOf(__result))) return;
            Interlocked.Increment(ref RefusedTargets);
            __result = -1;
        }
        catch { }
    }

    /// <summary>An NPC's attack goal finds no foe it may not fight (parallel and serial: reads only).</summary>
    static void AfterFindFoe(World world, int slot, ref CharacterId __result)
    {
        try
        {
            if (__result.IsNone || Allowed(world.Characters.IdOf(slot), __result)) return;
            __result = CharacterId.None;
        }
        catch { }
    }

    /// <summary>A joiner (a guard, a squad mate) does not take up a fight against someone it may not fight.</summary>
    static void AfterBestAttackerOf(World world, int looker, ref int __result)
    {
        try { if (__result >= 0 && !Allowed(world.Characters.IdOf(looker), world.Characters.IdOf(__result))) __result = -1; } catch { }
    }

    /// <summary>Town duty never takes a participant or an officiant as an intruder to carry off.</summary>
    static void AfterIntruder(World world, ref int __result)
    {
        try
        {
            if (__result >= 0 && (Guarded(world.Characters.IdOf(__result)) || Protected.Contains(world.Characters.IdOf(__result)))) __result = -1;
        }
        catch { }
    }

    /// <summary>Kidnappers never take a participant or an officiant.</summary>
    static void AfterIsVictim(World world, int slot, ref bool __result)
    {
        try { if (__result && (Guarded(world.Characters.IdOf(slot)) || Protected.Contains(world.Characters.IdOf(slot)))) __result = false; } catch { }
    }

    static HashSet<MedicalState> BodiesOf(World world, HashSet<CharacterId> ids)
    {
        var bodies = new HashSet<MedicalState>(ReferenceEqualityComparer.Instance);
        foreach (var id in ids)
            if (world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s)?.Medical is { } m) bodies.Add(m);
        return bodies;
    }

    /// <summary>Sets the fight's participants and the benched (serial); the bodies of both are protected. Both empty end the rules.</summary>
    internal static void Set(World world, IEnumerable<CharacterId> ids, IEnumerable<CharacterId>? benched = null)
    {
        var list = ids.ToHashSet();
        var bench = (benched ?? []).Where(id => !list.Contains(id)).ToHashSet();
        Bodies = BodiesOf(world, [.. list, .. bench]);
        Benched = bench;
        Participants = list;
    }

    /// <summary>Reads the guarded bodies again (serial; a character's medical state can be replaced).</summary>
    internal static void Refresh(World world)
    {
        if (Guarding) Bodies = BodiesOf(world, [.. Participants, .. Benched]);
        if (Protected.Count > 0) ProtectedBodies = BodiesOf(world, Protected);
    }

    internal static void SetProtected(World world, IEnumerable<CharacterId> ids)
    {
        var list = ids.ToHashSet();
        if (list.SetEquals(Protected)) { ProtectedBodies = BodiesOf(world, list); return; }
        ProtectedBodies = BodiesOf(world, list);
        Protected = list;
    }

    internal static void Reset()
    {
        ExaminerFaction = -1;
        Participants = [];
        Benched = [];
        Bodies = new(ReferenceEqualityComparer.Instance);
        Protected = [];
        ProtectedBodies = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>One F10 phrase.</summary>
    internal static string Describe() =>
        $"fight rules {(Active ? $"on ({Participants.Count} fighting, {Benched.Count} out)" : Benched.Count > 0 ? $"cooling down ({Benched.Count})" : "idle")}, "
        + $"{Protected.Count} officiant(s) protected; refused: {RefusedBlows} blows, {RefusedBolts} bolts, {RefusedEngages} attacks, {RefusedTargets} targets, "
        + $"{RefusedLifts} lifts, {RefusedDeaths} deaths, {RefusedSevers} severed limbs, {RefusedDecapitations} decapitations, {RefusedKnockOuts} knock-outs, {RefusedCrimes} crimes; {BluntedHits} blades blunted, "
        + $"{CappedHits} hits capped";
}
