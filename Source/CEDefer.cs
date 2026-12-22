using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.60 Combat Extended: faster new maps (Exact tab, on; only when Combat Extended is loaded). CE keeps, per map,
/// lists of tracked things sorted by x coordinate, and adds every newly spawned thing by putting it at the end and
/// swapping it back one place at a time (updating a lookup table on every swap). While a 1000x1000 map is made,
/// ~135,000 rocks and chunks arrive in random order: 76.7 us each, ~10 s of the "rock chunks" step.
/// While a map is being made, CE's spawn registration is held back; when the map is done the held things are handed
/// to CE in spawn order, stably sorted by x. CE's insertion is a stable sort by x of the spawn order, so its lists
/// come out exactly the same, but each insertion now finds its place at once. Things removed in between are skipped
/// (CE's own removal ignores things it doesn't track yet).
/// Checked 2026-12-21 (audit D25): CE reads these lists only from projectiles, suppression, verbs and two AI comps, none
/// of which run during map generation. One thing differs: CE registers a held thing early if its Position is set while
/// spawned (Notify_ThingPositionChanged registers unknown things); the lists still end sorted by x, only the order of
/// things with the same x can differ.
/// </summary>
public static class CEDefer
{
    private static MethodInfo? cePostfix;
    private static Action<Thing>? callCE;
    private static readonly List<Thing> held = new(); // bugcheck: ok R8 only filled during map generation and handed back to CE when it ends
    private static int depth;
    private static bool flushing;
    public static long Held, Flushed;
    public static bool Active;

    public static void Apply(Harmony h)
    {
        var t = AccessTools.TypeByName("CombatExtended.HarmonyCE.Harmony_Thing_SpawnSetup");
        cePostfix = t == null ? null : AccessTools.Method(t, "Postfix", new[] { typeof(Thing) });
        if (cePostfix == null)
        {
            if (CeCompat.Loaded) Log.Warning("[BigMapPathing] Combat Extended faster new maps: not patched (mod changed)");
            return;
        }
        callCE = AccessTools.MethodDelegate<Action<Thing>>(cePostfix);
        h.Patch(cePostfix, prefix: new HarmonyMethod(typeof(CEDefer), nameof(CE_Prefix)) { priority = Priority.First });
        h.Patch(AccessTools.Method(typeof(MapGenerator), nameof(MapGenerator.GenerateMap)),
            prefix: new HarmonyMethod(typeof(CEDefer), nameof(Gen_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(CEDefer), nameof(Gen_Finalizer)) { priority = Priority.Last });
        Active = true;
    }

    public static void Gen_Prefix() { depth++; }

    public static Exception? Gen_Finalizer(Exception? __exception)
    {
        if (depth > 0 && --depth == 0) Flush();
        return __exception;
    }

    public static bool CE_Prefix(Thing __0, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (flushing || depth == 0 || !BigMapPathingMod.Settings.ceDeferMapGen || __0 == null) return true;
        held.Add(__0);
        Held++;
        return false;
    }

    private static void Flush()
    {
        if (held.Count == 0) return;
        var list = new List<(int x, int i, Thing t)>(held.Count);
        var seen = new HashSet<Thing>();
        // a thing spawned twice counts from its last spawn (CE would have removed and re-added it)
        for (int i = held.Count - 1; i >= 0; i--)
        {
            Thing t = held[i];
            if (t != null && t.Spawned && !t.Destroyed && seen.Add(t)) list.Add((t.Position.x, i, t));
        }
        held.Clear();
        list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.i.CompareTo(b.i)); // stable by x, like CE's insertion
        flushing = true;
        try
        {
            foreach (var e in list)
            {
                try { callCE!(e.t); Flushed++; }
                catch (Exception ex) { Log.ErrorOnce($"[BigMapPathing] Handing things to Combat Extended failed: {ex.Message}", 0x0CEDEF); }
            }
        }
        finally { flushing = false; }
    }
}
