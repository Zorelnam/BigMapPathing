using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.63 faster "every thing on the map" work scans (exact). Some kinds of work list their candidates as
/// map.listerThings.AllThings.Where(t => t is SomeClass ...): a filter over every listed thing on the map (~1.4
/// million on a 1000x1000 map). When nothing of that class exists, the game still walks the whole filter once per
/// colonist work search just to learn it is empty (measured: 23 ms per search, every search).
/// At startup each such work giver is recognised from its code (the list is AllThings, the filter's first test is
/// "is SomeClass", and failing it returns false). During play, if no thing kind of that class has anything on the
/// map, the work giver gets an empty list instead: the same (empty) answer, without the walk. When such things
/// exist, the original list is used unchanged.
/// </summary>
public static class LazyScan
{
    private static readonly Dictionary<Type, Type> classOf = new();       // work giver type -> required thing class
    private static readonly Dictionary<Type, List<ThingDef>> defsOf = new(); // thing class -> thing kinds of that class
    public static long Skipped;
    public static int Recognised;

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try { ApplyNow(h); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Faster all-things work scans off: {e.Message}"); }
    });

    private static void ApplyNow(Harmony h)
    {
        var allThings = AccessTools.PropertyGetter(typeof(ListerThings), nameof(ListerThings.AllThings));
        var post = new HarmonyMethod(typeof(LazyScan), nameof(Postfix));
        foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(WorkGiver_Scanner)))
        {
            if (t.ContainsGenericParameters) continue;
            var m = t.GetMethod(nameof(WorkGiver_Scanner.PotentialWorkThingsGlobal), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(Pawn) }, null);
            if (m == null) continue;
            try
            {
                Type? cls = RequiredClass(m, allThings);
                if (cls == null) continue;
                classOf[t] = cls;
                h.Patch(m, postfix: post);
                Recognised++;
            }
            catch { }
        }
        if (Recognised > 0) Log.Message($"[BigMapPathing] Faster all-things work scans: {Recognised} kind(s) of work recognised.");
        ApplyClassLists(h);
    }

    // ---- v1.0.9 work lists trimmed to the one class the work accepts (exact) ----
    // Some kinds of work take a shared list (e.g. everything waiting to be hauled) but their job check starts with
    // "if (t is not C) return null" (corpse hauling: only corpses). Those are recognised from their code; during a
    // player colonist's work search they get the list with only things of class C, in the same order. The rest could
    // never give a job, so the search's answer is the same.
    private static readonly Dictionary<Type, Type> onlyClass = new();     // work giver type -> the class its job check needs
    private static readonly Dictionary<Type, Cached> classLists = new(); // bugcheck: ok R1 keyed by type; GameReset empties it
    private sealed class Cached { public List<Thing>? src, list; public int tick = -1, version = -1; }
    private static AccessTools.FieldRef<List<Thing>, int>? versionOf;
    public static long ClassListed, ClassDropped;
    public static readonly Guard ClassGuard = MakeClassGuard();

    private static Guard MakeClassGuard()
    {
        var g = Guard.Add("Work lists: only things of the class the work accepts");
        g.StatusText = () => !BigMapPathingMod.Settings.fastLazyScans ? "off in settings" : onlyClass.Count == 0 ? "no kind of work recognised"
            : !g.Active ? "turned itself off: " + g.Tripped
            : $"on for {string.Join(", ", onlyClass.Keys.Select(t => t.Name))}; {ClassDropped:N0} of {ClassListed:N0} listed things left out" + (BigMapPathingMod.Settings.selfChecks ? $", {g.Checks} self-checks passed" : "");
        return g;
    }

    private static void ApplyClassLists(Harmony h)
    {
        versionOf = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
        var post = new HarmonyMethod(typeof(LazyScan), nameof(ClassPostfix)) { priority = Priority.Last };
        var patched = new HashSet<MethodInfo>();
        var why = new Dictionary<string, int>(); // v1.0.13: why kinds of work weren't recognised (v1.0.9-1.0.12 recognised none)
        void No(string reason) { why.TryGetValue(reason, out int n); why[reason] = n + 1; }
        foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(WorkGiver_Scanner)))
        {
            try
            {
                if (t.ContainsGenericParameters) continue;
                var job = t.GetMethod(nameof(WorkGiver_Scanner.JobOnThing), new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
                var has = t.GetMethod(nameof(WorkGiver_Scanner.HasJobOnThing), new[] { typeof(Pawn), typeof(Thing), typeof(bool) });
                var list = t.GetMethod(nameof(WorkGiver_Scanner.PotentialWorkThingsGlobal), new[] { typeof(Pawn) });
                if (job == null || job.DeclaringType != t) { No("job check not its own"); continue; }
                if (has == null || has.DeclaringType != typeof(WorkGiver_Scanner)) { No("own has-job check"); continue; } // compare declaring types: MethodInfo equality also compares the type it was read from (v1.0.9 bug)
                if (list == null || list.DeclaringType == typeof(WorkGiver_Scanner)) { No("no list"); continue; }
                if (classOf.ContainsKey(t)) { No("all-things list"); continue; }
                var cls = FirstTestClass(job, out string shape);
                if (cls == null || cls == typeof(Thing) || !typeof(Thing).IsAssignableFrom(cls)) { No(shape.StartsWith("ldarg.2 isinst") ? $"{t.Name}: starts {shape}" : "job check starts otherwise"); continue; }
                onlyClass[t] = cls;
                // Harmony patches only the class that has the body: a method read through a subclass must be read again
                // from its declaring class (v1.0.9-1.0.13 bug: "You can only patch implemented methods")
                var body = AccessTools.DeclaredMethod(list.DeclaringType!, list.Name, new[] { typeof(Pawn) }) ?? list;
                if (patched.Add(body)) h.Patch(body, postfix: post);
            }
            catch (Exception e) { onlyClass.Remove(t); No("error " + e.GetType().Name + ": " + e.Message); }
        }
        // the list is cut from the job check's original code: a kind of work whose job check another mod hooks goes back to
        // the full list (that hook may accept other things)
        void Check()
        {
            foreach (var t in onlyClass.Keys.ToList())
            {
                var others = LateChecks.Others(t.GetMethod(nameof(WorkGiver_Scanner.JobOnThing), new[] { typeof(Pawn), typeof(Thing), typeof(bool) }),
                    AccessTools.DeclaredMethod(typeof(WorkGiver_Scanner), nameof(WorkGiver_Scanner.HasJobOnThing)));
                if (others.Count == 0) continue;
                onlyClass.Remove(t);
                Log.Message($"[BigMapPathing] Work lists trimmed to one class: {t.Name} keeps its full list (its job check is hooked by {string.Join(", ", others)}).");
            }
        }
        LateChecks.Add("one-class work lists", Check);
        Check();
        Log.Message("[BigMapPathing] Work lists trimmed to one class, not recognised: " + string.Join("; ", why.OrderByDescending(kv => kv.Value).Take(20).Select(kv => $"{kv.Value}× {kv.Key}")));
        if (onlyClass.Count > 0) Log.Message($"[BigMapPathing] Work lists trimmed to one class: {string.Join(", ", onlyClass.Select(kv => kv.Key.Name + " (" + kv.Value.Name + ")"))}.");
    }

    // JobOnThing must open with: ldarg.2; isinst C; brtrue L; ldnull; ret.
    private static Type? FirstTestClass(MethodInfo m, out string shape)
    {
        var c = PatchProcessor.GetOriginalInstructions(m).Where(x => x.opcode != OpCodes.Nop).ToList();
        shape = string.Join(" ", c.Take(5).Select(x => x.opcode.Name));
        if (c.Count < 5 || c[0].opcode != OpCodes.Ldarg_2 || c[1].opcode != OpCodes.Isinst || c[1].operand is not Type cls) return null;
        if ((c[2].opcode != OpCodes.Brtrue && c[2].opcode != OpCodes.Brtrue_S) || c[3].opcode != OpCodes.Ldnull || c[4].opcode != OpCodes.Ret) return null;
        return cls;
    }

    public static void ClassPostfix(WorkGiver_Scanner __instance, Pawn __0, ref IEnumerable<Thing> __result)
    {
        if (!BigMapPathingMod.Settings.fastLazyScans || !ClassGuard.Active || __result is not List<Thing> src || __0?.Map == null) return;
        if (!onlyClass.TryGetValue(__instance.GetType(), out var cls)) return;
        if (__0.Faction == null || __0.Faction != Faction.OfPlayerSilentFail || !UnityData.IsInMainThread) return;
        try
        {
            if (!classLists.TryGetValue(cls, out var c)) classLists[cls] = c = new Cached();
            int tick = Find.TickManager.TicksGame, ver = versionOf!(src);
            if (c.tick != tick || c.version != ver || !ReferenceEquals(c.src, src) || c.list == null)
            {
                c.tick = tick; c.version = ver; c.src = src;
                c.list = new List<Thing>(); // a fresh list: the previous one may still be in a caller's hands
                for (int i = 0; i < src.Count; i++) if (cls.IsInstanceOfType(src[i])) c.list.Add(src[i]);
            }
            ClassListed += src.Count; ClassDropped += src.Count - c.list.Count;
            if (ClassGuard.Due())
                foreach (var t in src)
                    if (t != null && !cls.IsInstanceOfType(t))
                    {
                        if (__instance.JobOnThing(__0, t, false) != null) { ClassGuard.Trip($"{__instance.GetType().Name} gave a job on {t}, which isn't a {cls.Name}"); return; }
                        break;
                    }
            __result = c.list;
        }
        catch (Exception e) { ClassGuard.Trip("error: " + e.Message); }
    }

    // The method must be exactly: map.listerThings.AllThings.Where(<lambda>) and nothing else that matters; the
    // lambda must start with "arg is C" and return false when it isn't.
    private static Type? RequiredClass(MethodInfo m, MethodInfo allThings)
    {
        var code = PatchProcessor.GetOriginalInstructions(m);
        var calls = code.Where(c => c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt).Select(c => c.operand as MethodBase).ToList();
        if (calls.Any(c => c == null)) return null;
        if (calls.Count(c => c == allThings) != 1) return null;
        var where = calls.Where(c => c!.DeclaringType == typeof(Enumerable) && c.Name == "Where").ToList();
        if (where.Count != 1) return null;
        // everything else called must be harmless getters on the way to the list
        foreach (var c in calls)
            if (c != allThings && c != where[0] && !(c!.Name == "get_Map" || c.Name == "get_MapHeld")) return null;
        var fn = code.Where(c => c.opcode == OpCodes.Ldftn).Select(c => c.operand as MethodInfo).ToList();
        if (fn.Count != 1 || fn[0] == null) return null;

        var lam = PatchProcessor.GetOriginalInstructions(fn[0]).Where(c => c.opcode != OpCodes.Nop).ToList();
        int arg = fn[0]!.IsStatic ? 0 : 1;
        if (lam.Count < 4) return null;
        bool loadsArg = arg == 1 ? lam[0].opcode == OpCodes.Ldarg_1 : lam[0].opcode == OpCodes.Ldarg_0;
        if (!loadsArg || lam[1].opcode != OpCodes.Isinst || lam[1].operand is not Type cls) return null;
        int i = 2;
        while (i < lam.Count && (lam[i].opcode == OpCodes.Stloc_0 || lam[i].opcode == OpCodes.Ldloc_0 || lam[i].opcode == OpCodes.Dup
            || lam[i].opcode == OpCodes.Stloc_S || lam[i].opcode == OpCodes.Ldloc_S || lam[i].opcode == OpCodes.Stloc_1 || lam[i].opcode == OpCodes.Ldloc_1)) i++;
        if (i >= lam.Count || (lam[i].opcode != OpCodes.Brfalse && lam[i].opcode != OpCodes.Brfalse_S) || lam[i].operand is not Label target) return null;
        int ti = lam.FindIndex(c => c.labels.Contains(target));
        if (ti < 0 || ti + 1 >= lam.Count || lam[ti].opcode != OpCodes.Ldc_I4_0) return null;
        // after "false": return directly, or jump to a plain return
        var next = lam[ti + 1];
        if (next.opcode == OpCodes.Ret) return cls;
        if ((next.opcode == OpCodes.Br || next.opcode == OpCodes.Br_S) && next.operand is Label l2)
        {
            int ri = lam.FindIndex(c => c.labels.Contains(l2));
            if (ri >= 0 && lam[ri].opcode == OpCodes.Ret) return cls;
        }
        // compiled form "ldc.i4.0; stloc; br ...; ldloc; ret"
        if (next.opcode == OpCodes.Stloc_S || next.opcode == OpCodes.Stloc_1 || next.opcode == OpCodes.Stloc_2 || next.opcode == OpCodes.Stloc_3) return null;
        return null;
    }

    private static List<ThingDef> Defs(Type cls)
    {
        if (!defsOf.TryGetValue(cls, out var list))
            defsOf[cls] = list = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.thingClass != null && cls.IsAssignableFrom(d.thingClass)).ToList();
        return list;
    }

    public static void Postfix(WorkGiver_Scanner __instance, Pawn __0, ref IEnumerable<Thing> __result)
    {
        if (!BigMapPathingMod.Settings.fastLazyScans || __result == null || __0?.Map == null) return;
        if (!classOf.TryGetValue(__instance.GetType(), out var cls)) return;
        var lister = __0.Map.listerThings;
        foreach (var d in Defs(cls))
            if (lister.ThingsOfDef(d).Count > 0) return; // something of that class exists: keep the original list
        __result = Array.Empty<Thing>();
        Skipped++;
    }
}
