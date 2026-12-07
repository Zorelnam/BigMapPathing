using System;
using System.Collections.Generic;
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

    public static void Apply(Harmony h)
    {
        listRef = AccessTools.FieldRefAccess<ReservationManager, List<ReservationManager.Reservation>>("reservations");
        mapRef = AccessTools.FieldRefAccess<ReservationManager, Map>("map");
        versionRef = AccessTools.FieldRefAccess<List<ReservationManager.Reservation>, int>("_version");
        var t = typeof(ReservationManager);
        void P(string name, string prefix, System.Type[]? args = null) =>
            h.Patch(args == null ? AccessTools.Method(t, name) : AccessTools.Method(t, name, args), prefix: new HarmonyMethod(typeof(ReservationIndex), prefix));
        P(nameof(ReservationManager.IsReserved), nameof(IsReserved_Prefix));
        P(nameof(ReservationManager.TryGetReserver), nameof(TryGetReserver_Prefix));
        P(nameof(ReservationManager.FirstRespectedReserver), nameof(FirstRespected_Prefix));
        P(nameof(ReservationManager.IsReservedAndRespected), nameof(ReservedRespectedFaction_Prefix), new[] { typeof(LocalTargetInfo), typeof(Faction) });
        P(nameof(ReservationManager.ReservedBy), nameof(ReservedBy_Prefix), new[] { typeof(LocalTargetInfo), typeof(Pawn), typeof(Job) });
        P(nameof(ReservationManager.OnlyReservationsForJobDef), nameof(OnlyForJobDef_Prefix));
        P(nameof(ReservationManager.ReserversOf), nameof(ReserversOf_Prefix));
        P(nameof(ReservationManager.CanReserve), nameof(CanReserve_Prefix));
        P(nameof(ReservationManager.CanReserveStack), nameof(CanReserveStack_Prefix));
    }

    private static bool On => BigMapPathingMod.Settings.fastReservations && !Rewrites.Reservations && SelfChecks.Reservations.Active;

    /// <summary>True if any reservation could match this target (same equality as LocalTargetInfo ==).</summary>
    private static bool AnyFor(ReservationManager rm, LocalTargetInfo target)
    {
        var list = listRef(rm);
        if (!indexes.TryGetValue(rm, out var ix)) { ix = new Index(); indexes.Add(rm, ix); }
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

    private static bool Skip(ReservationManager rm, LocalTargetInfo target, bool runOriginal)
    {
        if (!runOriginal || !On || Verify.Vanilla || AnyFor(rm, target)) return false;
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
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        __result = false; FastAnswers++; return false;
    }

    public static bool TryGetReserver_Prefix(ReservationManager __instance, LocalTargetInfo target, ref Pawn? reserver, ref bool __result, bool __runOriginal)
    {
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        reserver = null; __result = false; FastAnswers++; return false;
    }

    public static bool FirstRespected_Prefix(ReservationManager __instance, LocalTargetInfo target, ref Pawn? __result, bool __runOriginal)
    {
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        __result = null; FastAnswers++; return false;
    }

    public static bool ReservedRespectedFaction_Prefix(ReservationManager __instance, LocalTargetInfo target, ref bool __result, bool __runOriginal)
    {
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        __result = false; FastAnswers++; return false;
    }

    public static bool ReservedBy_Prefix(ReservationManager __instance, LocalTargetInfo target, ref bool __result, bool __runOriginal)
    {
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        __result = false; FastAnswers++; return false;
    }

    public static bool OnlyForJobDef_Prefix(ReservationManager __instance, LocalTargetInfo target, bool requireAtLeastOne, ref bool __result, bool __runOriginal)
    {
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        __result = target.IsValid && !requireAtLeastOne; FastAnswers++; return false;
    }

    public static bool ReserversOf_Prefix(ReservationManager __instance, LocalTargetInfo target, HashSet<Pawn> reserversOut, bool __runOriginal)
    {
        if (!Skip(__instance, target, __runOriginal)) return __runOriginal;
        mapRef(__instance).physicalInteractionReservationManager.ReserversOf(target, reserversOut);
        FastAnswers++; return false;
    }

    // Vanilla CanReserve with the reservation scans removed, valid only when nobody reserved the target.
    public static bool CanReserve_Prefix(ReservationManager __instance, Pawn claimant, LocalTargetInfo target, int maxPawns, int stackCount, ReservationLayerDef layer, bool ignoreOtherReservations, ref bool __result, bool __runOriginal)
    {
        if (claimant == null || !Skip(__instance, target, __runOriginal)) return __runOriginal;
        __result = CanReserveFast(__instance, claimant, target, stackCount, ignoreOtherReservations);
        if (Verify.Sample())
        {
            var rm = __instance; bool fast = __result;
            bool vanilla = Verify.AsVanilla(() => rm.CanReserve(claimant, target, maxPawns, stackCount, layer, ignoreOtherReservations));
            if (vanilla != fast) Verify.Bad("reservations: CanReserve", $"{claimant} -> {target}: fast {fast}, vanilla {vanilla}");
            else Verify.Ok("reservations: CanReserve");
        }
        return false;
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
        if (claimant == null || !Skip(__instance, target, __runOriginal)) return __runOriginal;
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
}
