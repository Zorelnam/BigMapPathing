using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// Faster ThingOwner&lt;Thing&gt;.Remove for big owners (map.spawnedThings holds every
/// spawned thing on the map: 300k+ on a 1000x1000 map).
///
/// Vanilla: innerList.LastIndexOf(item) + innerList.RemoveAt(index). LastIndexOf goes
/// through EqualityComparer&lt;Thing&gt;.Default, i.e. a virtual Equals call per element.
/// Thing doesn't override Equals, so that is plain reference equality, done slowly.
///
/// Here: identical steps and identical resulting order (still RemoveAt, which keeps
/// the list order). Only the search changes, to a tight backwards reference scan over
/// the list's backing array. Same "last occurrence" semantics as LastIndexOf.
/// </summary>
public static class FastSpawnedRemove
{
    public const int MinCount = 2048;

    private static AccessTools.FieldRef<ThingOwner<Thing>, List<Thing>>? innerListRef;
    private static System.Action<ThingOwner<Thing>, Thing>? notifyRemoved;

    /// <summary>Resolve private members up front; throws (and the patch is skipped) if the game changed.</summary>
    public static void Init()
    {
        innerListRef = AccessTools.FieldRefAccess<ThingOwner<Thing>, List<Thing>>("innerList");
        var m = AccessTools.Method(typeof(ThingOwner<Thing>), "NotifyRemoved", new[] { typeof(Thing) })
                ?? throw new System.MissingMethodException("ThingOwner<Thing>.NotifyRemoved");
        notifyRemoved = AccessTools.MethodDelegate<System.Action<ThingOwner<Thing>, Thing>>(m, virtualCall: true);
    }

    public static long FastRemovals, UnorderedRemovals;
    public static Profiler.Slot? SlotSearch, SlotRemoveAt, SlotNotify;

    public static int LastIndexOfRef(List<Thing> list, Thing item)
    {
        var span = CollectionsMarshal.AsSpan(list);
        for (int i = span.Length - 1; i >= 0; i--)
        {
            if (ReferenceEquals(span[i], item)) return i;
        }
        return -1;
    }

    // Harmony prefix on ThingOwner<Thing>.Remove(Thing). Runs after the profiler's timer prefix.
    public static bool Prefix(ThingOwner __instance, Thing item, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        if (!BigMapPathingMod.Settings.fastSpawnedRemove || Rewrites.SpawnedRemove || !ErrorGuards.SpawnedRemove.Active || innerListRef == null || notifyRemoved == null) return true;
        // v1.0.23 (audit A13): with both visible options off (strict vanilla), let the game's own Remove run, unless the
        // plant profiler is timing the parts of it
        if (!BigMapPathingMod.Settings.fastSpawnedSearch && !BigMapPathingMod.Settings.spawnedUnordered && !PlantProfiler.Active) return true;
        if (__instance is not ThingOwner<Thing> owner || __instance.GetType() != typeof(ThingOwner<Thing>)) return true;
        List<Thing> inner = innerListRef(owner);
        if (inner.Count < MinCount) return true;
        try
        {

            // --- vanilla ThingOwner<T>.Remove, with only the search replaced ---
            if (!owner.Contains(item))
            {
                __result = false;
                return false;
            }
            // Unordered mode: O(1) swap-removal through a position index (map.spawnedThings only).
            if (BigMapPathingMod.Settings.spawnedUnordered && owner.Owner is Map)
            {
                bool profU = PlantProfiler.Active && SlotSearch != null;
                long u0 = profU ? Stopwatch.GetTimestamp() : 0;
                if (item.holdingOwner == owner) item.holdingOwner = null;
                int idx = FastListRemove.RemoveSwap(inner, item);
                if (idx < 0)
                {
                    item.holdingOwner = owner; // restore and let vanilla handle the inconsistent state exactly as before
                    return true;
                }
                notifyRemoved(owner, item);
                if (profU) Profiler.Record(SlotSearch!, Stopwatch.GetTimestamp() - u0);
                FastRemovals++;
                UnorderedRemovals++;
                __result = true;
                return false;
            }

            bool prof = PlantProfiler.Active && SlotSearch != null;
            long t0 = prof ? Stopwatch.GetTimestamp() : 0;
            int index = BigMapPathingMod.Settings.fastSpawnedSearch ? LastIndexOfRef(inner, item) : inner.LastIndexOf(item);
            long t1 = prof ? Stopwatch.GetTimestamp() : 0;
            if (index < 0) return true; // inconsistent state: let vanilla handle it exactly as before
            if (item.holdingOwner == owner)
            {
                item.holdingOwner = null;
            }
            inner.RemoveAt(index);
            long t2 = prof ? Stopwatch.GetTimestamp() : 0;
            notifyRemoved(owner, item);
            if (prof)
            {
                long t3 = Stopwatch.GetTimestamp();
                Profiler.Record(SlotSearch!, t1 - t0);
                Profiler.Record(SlotRemoveAt!, t2 - t1);
                Profiler.Record(SlotNotify!, t3 - t2);
            }
            FastRemovals++;
            __result = true;
            return false;
        }
        catch (System.Exception e) { ErrorGuards.SpawnedRemove.Failed(e); throw; } // v1.0.33 (K5): the removal may be half done: report it once, never run the game's code on top
    }
}
