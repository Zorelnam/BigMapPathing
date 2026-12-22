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
        var post = new HarmonyMethod(typeof(LazyScan), nameof(Postfix)) { priority = Priority.First }; // v1.0.55: before other mods' postfixes, so things they add are kept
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

    /// <summary>v1.0.23 (audit B17): a subclass that inherits a recognised method (doesn't declare its own) runs the
    /// same filter, so the nearest recognised base class counts. Worked out once per type.</summary>
    private static readonly Dictionary<Type, Type?> inherited = new();
    private static bool ClassFor(Type t, out Type cls)
    {
        if (!inherited.TryGetValue(t, out var c))
        {
            c = null;
            for (var b = t; b != null && b != typeof(WorkGiver_Scanner); b = b.BaseType)
            {
                if (classOf.TryGetValue(b, out var found)) { c = found; break; }
                // a class in between that declares its own version is not the recognised method
                if (b.GetMethod(nameof(WorkGiver_Scanner.PotentialWorkThingsGlobal), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(Pawn) }, null) != null) break;
            }
            inherited[t] = c;
        }
        cls = c!;
        return c != null;
    }

    public static void Postfix(WorkGiver_Scanner __instance, Pawn __0, ref IEnumerable<Thing> __result)
    {
        if (!BigMapPathingMod.Settings.fastLazyScans || __result == null || __0?.Map == null) return;
        if (!ClassFor(__instance.GetType(), out var cls)) return;
        var lister = __0.Map.listerThings;
        foreach (var d in Defs(cls))
            if (lister.ThingsOfDef(d).Count > 0) return; // something of that class exists: keep the original list
        __result = Array.Empty<Thing>();
        Skipped++;
    }
}
