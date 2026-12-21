using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.12 reservations. ReservationManager keeps every reservation on the map in one
/// list and scans all of it for every "is this reserved?" question, many times per tick. Almost all
/// of those questions are about targets nobody has reserved. This keeps the set of reserved targets
/// (rebuilt whenever the list changes, detected through List's internal version number) and answers
/// those questions without scanning. When a target is reserved, vanilla's scan runs as usual, so
/// results and their order are identical.
///
/// v0.94.3 (bug report, Vehicle Interior / Vehicle Map Framework): other mods' prefixes on these methods may send the
/// question to another map's reservation manager (pawns inside a vehicle's own map working on the outside map), or
/// answer it across maps themselves. Our fast answer skips the game's method, so a prefix of theirs that runs after
/// ours, or that only switches which manager the game's method runs on, was overruled: "nobody reserved it" for a
/// thing reserved on the other map, and pawns stood idle with reservation errors. Now each method's fast answer
/// stands aside while any other mod has a prefix or transpiler on that method (ADR-0007), checked after loading and
/// again every 10 seconds (ADR-0016: never latched).
/// </summary>
public static class ReservationIndex
{
    private sealed class Index
    {
        public List<ReservationManager.Reservation>? list;
        public int version = int.MinValue;
        // how many reservations each target has (a target can be reserved several times)
        public readonly Dictionary<Thing, int> things = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<IntVec3, int> cells = new();
        public ReservationManager.Reservation[] mirror = new ReservationManager.Reservation[64]; // the list as last seen
        public int mirrorCount;
    }

    private static readonly ConditionalWeakTable<ReservationManager, Index> indexes = new();
    private static AccessTools.FieldRef<ReservationManager, List<ReservationManager.Reservation>> listRef = null!;
    private static AccessTools.FieldRef<ReservationManager, Map> mapRef = null!;
    private static AccessTools.FieldRef<List<ReservationManager.Reservation>, int> versionRef = null!;
    public static long FastAnswers;

    // per method: another mod has a prefix or transpiler on it (index = order in Methods)
    private static readonly string[] Methods = { nameof(ReservationManager.IsReserved), nameof(ReservationManager.TryGetReserver), nameof(ReservationManager.FirstRespectedReserver),
        nameof(ReservationManager.IsReservedAndRespected), nameof(ReservationManager.ReservedBy), nameof(ReservationManager.OnlyReservationsForJobDef),
        nameof(ReservationManager.ReserversOf), nameof(ReservationManager.CanReserve), nameof(ReservationManager.CanReserveStack) };
    private const int MIsReserved = 0, MTryGetReserver = 1, MFirstRespected = 2, MReservedRespected = 3, MReservedBy = 4, MOnlyForJobDef = 5, MReserversOf = 6, MCanReserve = 7, MCanReserveStack = 8;
    private static readonly bool[] aside = new bool[9];
    private static readonly System.Reflection.MethodBase?[] patched = new System.Reflection.MethodBase?[9];
    private static int lastCheckMs = int.MinValue / 2;
    public static string AsideFor = "";

    // Who else hooks these methods in a way our answer can't follow (transpilers, or prefixes that run after ours).
    private static void CheckOthers()
    {
        lastCheckMs = Environment.TickCount;
        var names = new List<string>(); var owners = new HashSet<string>();
        for (int i = 0; i < patched.Length; i++)
        {
            var info = patched[i] == null ? null : Harmony.GetPatchInfo(patched[i]!);
            bool a = false;
            if (info != null)
            {
                // v1.0.33 (audit K4): our prefixes run last (Priority.Last), so other mods' prefixes have already run:
                // one that switches `ref __instance` to another map's manager has done so, and we answer for that
                // manager; one that answered and skipped means we are never called. Only a transpiler (changes the
                // game's code we repeat) or a prefix sorted after ours (we would answer before it) makes us stand aside.
                Patch? ours = null;
                foreach (var p in info.Prefixes) if (p.PatchMethod.DeclaringType == typeof(ReservationIndex)) ours = p;
                foreach (var p in info.Transpilers)
                    if (!p.owner.StartsWith("gabri.bigmappathing")) { a = true; owners.Add(p.owner); }
                foreach (var p in info.Prefixes)
                    if (!p.owner.StartsWith("gabri.bigmappathing") && (ours == null || Rewrites.Before(ours, p))) { a = true; owners.Add(p.owner + " (its prefix runs after ours)"); }
            }
            if (a) names.Add(Methods[i]);
            aside[i] = a;
        }
        string now = names.Count == 0 ? "" : string.Join(", ", names) + " (hooked by " + string.Join(", ", owners) + ")";
        if (now != AsideFor)
        {
            AsideFor = now;
            Log.Message(now.Length == 0 ? "[BigMapPathing] Fast reservation checks: no other mod hooks them, all on."
                : "[BigMapPathing] Fast reservation checks stand aside on " + now + "; the game's own checks run there.");
        }
    }

    public static void Apply(Harmony h)
    {
        listRef = AccessTools.FieldRefAccess<ReservationManager, List<ReservationManager.Reservation>>("reservations");
        mapRef = AccessTools.FieldRefAccess<ReservationManager, Map>("map");
        versionRef = AccessTools.FieldRefAccess<List<ReservationManager.Reservation>, int>("_version");
        var t = typeof(ReservationManager);
        void P(string name, string prefix, System.Type[]? args = null)
        {
            var m = args == null ? AccessTools.Method(t, name) : AccessTools.Method(t, name, args);
            h.Patch(m, prefix: new HarmonyMethod(typeof(ReservationIndex), prefix) { priority = Priority.Last }); // v1.0.33 (K4): after other mods' prefixes
            patched[Array.IndexOf(Methods, name)] = m;
        }
        P(nameof(ReservationManager.IsReserved), nameof(IsReserved_Prefix));
        P(nameof(ReservationManager.TryGetReserver), nameof(TryGetReserver_Prefix));
        P(nameof(ReservationManager.FirstRespectedReserver), nameof(FirstRespected_Prefix));
        P(nameof(ReservationManager.IsReservedAndRespected), nameof(ReservedRespectedFaction_Prefix), new[] { typeof(LocalTargetInfo), typeof(Faction) });
        P(nameof(ReservationManager.ReservedBy), nameof(ReservedBy_Prefix), new[] { typeof(LocalTargetInfo), typeof(Pawn), typeof(Job) });
        P(nameof(ReservationManager.OnlyReservationsForJobDef), nameof(OnlyForJobDef_Prefix));
        P(nameof(ReservationManager.ReserversOf), nameof(ReserversOf_Prefix));
        P(nameof(ReservationManager.CanReserve), nameof(CanReserve_Prefix));
        P(nameof(ReservationManager.CanReserveStack), nameof(CanReserveStack_Prefix));
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
    }

    private static ReservationManager? lastRm;
    private static Index? lastIx;
    internal static void ForgetMap(Map map) { if (lastRm != null && ReferenceEquals(mapRef(lastRm), map)) { lastRm = null; lastIx = null; } }

    private static bool On => BigMapPathingMod.Settings.fastReservations && !Rewrites.Reservations && SelfChecks.Reservations.Active;

    /// <summary>True if any reservation could match this target (same equality as LocalTargetInfo ==).</summary>
    private static bool AnyFor(ReservationManager rm, LocalTargetInfo target)
    {
        var list = listRef(rm);
        // v1.0.23 (audit B13): most questions in a tick are about the same map: skip the weak-table lookup then
        Index ix;
        if (ReferenceEquals(rm, lastRm)) ix = lastIx!;
        else { if (!indexes.TryGetValue(rm, out ix!)) { ix = new Index(); indexes.Add(rm, ix); } lastRm = rm; lastIx = ix; }
        int v = versionRef(list);
        if (!ReferenceEquals(ix.list, list)) { ix.things.Clear(); ix.cells.Clear(); ix.mirrorCount = 0; ix.list = list; ix.version = v - 1; }
        if (ix.version != v) Update(ix, list, v);
        return target.Thing != null ? ix.things.ContainsKey(target.Thing) : ix.cells.ContainsKey(target.Cell);
    }

    // v0.75: only the reservations that came or went are counted in or out. The list as it was and as it is are walked
    // side by side (a pointer compare per entry): an old entry that isn't next in the new list is gone; new entries
    // left at the end are new. This counts exactly what changed whatever the edit was (removals keep the order,
    // reservations are added at the end; anything else just counts a few extra out and back in).
    private static void Update(Index ix, List<ReservationManager.Reservation> list, int v)
    {
        var old = ix.mirror;
        int n = ix.mirrorCount, j = 0;
        for (int i = 0; i < n; i++)
        {
            if (j < list.Count && ReferenceEquals(old[i], list[j])) { j++; continue; }
            Count(ix, old[i], -1);
        }
        for (; j < list.Count; j++) Count(ix, list[j], +1);
        if (old.Length < list.Count) ix.mirror = old = new ReservationManager.Reservation[Math.Max(list.Count, old.Length * 2)];
        list.CopyTo(old);
        if (n > list.Count) Array.Clear(old, list.Count, n - list.Count); // don't keep released reservations alive
        ix.mirrorCount = list.Count;
        ix.version = v;
    }

    private static void Count(Index ix, ReservationManager.Reservation r, int d)
    {
        LocalTargetInfo t = r.Target;
        if (t.Thing != null) Bump(ix.things, t.Thing, d); else Bump(ix.cells, t.Cell, d);
    }

    private static void Bump<K>(Dictionary<K, int> map, K key, int d) where K : notnull
    {
        map.TryGetValue(key, out int c);
        c += d;
        if (c > 0) map[key] = c; else map.Remove(key);
    }

    private static bool Skip(int method, ReservationManager rm, LocalTargetInfo target, bool runOriginal)
    {
        // v0.99.8: main thread only. RimWorld 1.7 gathers path-finding data on worker threads in parallel
        // (PathFinderMapData.GatherData → FactionSource.PathFindCost → IsReservedAndRespected), and the index below is
        // updated in place: several threads updating it at once corrupted it (the OutOfMemoryException in
        // PathFinderTick at the start of the 2026-12-09 22:22 and 22:35 tests). Off the main thread the game's own check runs.
        if (!runOriginal || !UnityData.IsInMainThread || !On || Verify.Vanilla) return false;
        if (unchecked(Environment.TickCount - lastCheckMs) > 10000) CheckOthers(); // other mods may hook later (ADR-0016)
        if (aside[method] || AnyFor(rm, target)) return false;
        if (Verify.Sample()) CheckIndex(rm, target);
        return true;
    }

    // Paranoid mode: the index said "nobody reserved this target"; vanilla's own scan must agree.
    private static void CheckIndex(ReservationManager rm, LocalTargetInfo target)
    {
        var list = listRef(rm);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Target == target)
            {
                Verify.Bad("reservations: index", $"{target} is reserved by {list[i].Claimant} but the index said it wasn't");
                return;
            }
        }
        Verify.Ok("reservations: index");
    }

    public static bool IsReserved_Prefix(ReservationManager __instance, LocalTargetInfo target, ref bool __result, bool __runOriginal)
    {
        try
        {
            if (!Skip(MIsReserved, __instance, target, __runOriginal)) return __runOriginal;
            __result = false; FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static bool TryGetReserver_Prefix(ReservationManager __instance, LocalTargetInfo target, ref Pawn? reserver, ref bool __result, bool __runOriginal)
    {
        try
        {
            if (!Skip(MTryGetReserver, __instance, target, __runOriginal)) return __runOriginal;
            reserver = null; __result = false; FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static bool FirstRespected_Prefix(ReservationManager __instance, LocalTargetInfo target, ref Pawn? __result, bool __runOriginal)
    {
        try
        {
            if (!Skip(MFirstRespected, __instance, target, __runOriginal)) return __runOriginal;
            __result = null; FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static bool ReservedRespectedFaction_Prefix(ReservationManager __instance, LocalTargetInfo target, ref bool __result, bool __runOriginal)
    {
        try
        {
            if (!Skip(MReservedRespected, __instance, target, __runOriginal)) return __runOriginal;
            __result = false; FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static bool ReservedBy_Prefix(ReservationManager __instance, LocalTargetInfo target, ref bool __result, bool __runOriginal)
    {
        try
        {
            if (!Skip(MReservedBy, __instance, target, __runOriginal)) return __runOriginal;
            __result = false; FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static bool OnlyForJobDef_Prefix(ReservationManager __instance, LocalTargetInfo target, bool requireAtLeastOne, ref bool __result, bool __runOriginal)
    {
        try
        {
            if (!Skip(MOnlyForJobDef, __instance, target, __runOriginal)) return __runOriginal;
            __result = target.IsValid && !requireAtLeastOne; FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static bool ReserversOf_Prefix(ReservationManager __instance, LocalTargetInfo target, HashSet<Pawn> reserversOut, bool __runOriginal)
    {
        try
        {
            if (!Skip(MReserversOf, __instance, target, __runOriginal)) return __runOriginal;
            mapRef(__instance).physicalInteractionReservationManager.ReserversOf(target, reserversOut);
            FastAnswers++; return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    // Vanilla CanReserve with the reservation scans removed, valid only when nobody reserved the target.
    public static bool CanReserve_Prefix(ReservationManager __instance, Pawn claimant, LocalTargetInfo target, int maxPawns, int stackCount, ReservationLayerDef layer, bool ignoreOtherReservations, ref bool __result, bool __runOriginal)
    {
        try
        {
            if (claimant == null || !Skip(MCanReserve, __instance, target, __runOriginal)) return __runOriginal;
            __result = CanReserveFast(__instance, claimant, target, stackCount, ignoreOtherReservations);
            if (Verify.Sample()) CheckCanReserve(__instance, claimant, target, maxPawns, stackCount, layer, ignoreOtherReservations, __result); // v1.0.25 (audit E9 and an IL scan of every method): a lambda capturing a parameter makes the compiler allocate its closure at the method's start, i.e. on every call; the check is in its own method
            return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void CheckCanReserve(ReservationManager rm, Pawn claimant, LocalTargetInfo target, int maxPawns, int stackCount, ReservationLayerDef layer, bool ignoreOtherReservations, bool fast)
    {
        bool vanilla = Verify.AsVanilla(() => rm.CanReserve(claimant, target, maxPawns, stackCount, layer, ignoreOtherReservations));
        if (vanilla != fast) Verify.Bad("reservations: CanReserve", $"{claimant} -> {target}: fast {fast}, vanilla {vanilla}");
        else Verify.Ok("reservations: CanReserve");
    }

    private static bool CanReserveFast(ReservationManager __instance, Pawn claimant, LocalTargetInfo target, int stackCount, bool ignoreOtherReservations)
    {
        Map map = mapRef(__instance);
        FastAnswers++;
        if (!claimant.Spawned || claimant.Map != map) return false;
        if (!target.IsValid || target.ThingDestroyed) return false;
        if (target.HasThing && target.Thing.SpawnedOrAnyParentSpawned && target.Thing.MapHeld != map) return false;
        int num = !target.HasThing ? 1 : target.Thing.stackCount;
        int num2 = stackCount == -1 ? num : stackCount;
        if (num2 > num) return false;
        if (!ignoreOtherReservations)
        {
            var pirm = map.physicalInteractionReservationManager;
            if (pirm.IsReserved(target) && !pirm.IsReservedBy(claimant, target)) return false;
            if (target.HasThing && target.Thing is Building building && building.def.hasInteractionCell)
            {
                IntVec3 interactionCell = building.InteractionCell;
                Building edifice = interactionCell.GetEdifice(claimant.Map);
                if (edifice != null)
                {
                    if (claimant.Map.reservationManager.TryGetReserver(edifice, claimant.Faction, out var reserver) && reserver.Spawned && reserver != claimant) return false;
                }
                else if (claimant.Map.reservationManager.TryGetReserver(interactionCell, claimant.Faction, out var reserver2) && reserver2.Spawned && reserver2 != claimant) return false;
            }
        }
        return true;
    }

    public static bool CanReserveStack_Prefix(ReservationManager __instance, Pawn claimant, LocalTargetInfo target, bool ignoreOtherReservations, ref int __result, bool __runOriginal)
    {
        try
        {
            if (claimant == null || !Skip(MCanReserveStack, __instance, target, __runOriginal)) return __runOriginal;
            Map map = mapRef(__instance);
            FastAnswers++;
            __result = 0;
            if (!claimant.Spawned || claimant.Map != map) return false;
            if (!target.IsValid || target.ThingDestroyed) return false;
            if (target.HasThing && target.Thing.SpawnedOrAnyParentSpawned && target.Thing.MapHeld != map) return false;
            int num = !target.HasThing ? 1 : target.Thing.stackCount;
            if (!ignoreOtherReservations)
            {
                var pirm = map.physicalInteractionReservationManager;
                if (pirm.IsReserved(target) && !pirm.IsReservedBy(claimant, target)) return false;
            }
            __result = num < 0 ? 0 : num;
            return false;
        }
        catch (System.Exception e) { SelfChecks.Reservations.Failed(e); return __runOriginal; } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }
}
