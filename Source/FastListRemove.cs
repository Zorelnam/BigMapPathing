using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Verse;

namespace BigMapPathing;

/// <summary>
/// Replacement for ListerThings.RemoveSwap(List&lt;Thing&gt;, Thing).
/// Vanilla finds the thing with list.IndexOf (a linear scan, ~300k entries on a
/// 1000x1000 map) and then moves the last element into the hole. We do the exact
/// same swap, but find the index through a position map kept per large list.
///
/// The map is self-healing: an entry is only trusted if list[index] really is that
/// thing. Items appended since the last sync are indexed lazily from the tail. If
/// anything else edited the list behind our back, the map is rebuilt from scratch.
/// So the worst case is vanilla's cost, never a wrong result.
/// </summary>
public static class FastListRemove
{
    public const int MinIndexedCount = 2048;

    public sealed class Index
    {
        public readonly Dictionary<Thing, int> pos = new(ReferenceEqualityComparer.Instance);
        public int synced; // items [0, synced) are known to be in pos (modulo external edits)
    }

    private static readonly ConditionalWeakTable<List<Thing>, Index> indexes = new();

    public static long Rebuilds, FastHits, SmallScans;

    /// <summary>Same semantics as vanilla RemoveSwap. Returns the removed index or -1.</summary>
    public static int RemoveSwap(List<Thing> list, Thing t)
    {
        if (list.Count < MinIndexedCount)
        {
            // v1.0.23 (audit B14): a list that shrinks below the threshold drops its index (it held removed things
            // alive); removals pass 2047 exactly once on the way down
            if (list.Count == MinIndexedCount - 1) indexes.Remove(list);
            SmallScans++;
            int i = IndexOfRef(list, t);
            if (i >= 0) SwapOut(list, i, null);
            return i;
        }

        var idx = indexes.GetValue(list, _ => new Index());
        if (idx.synced > list.Count)
        {
            Rebuild(list, idx); // list shrank behind our back
        }

        int found = Lookup(list, idx, t);
        if (found < 0)
        {
            // Index anything appended since the last sync, then retry.
            for (int i = idx.synced; i < list.Count; i++) idx.pos[list[i]] = i;
            idx.synced = list.Count;
            found = Lookup(list, idx, t);
            if (found < 0)
            {
                // Either not in the list, or our map is stale from an external edit.
                // One vanilla-cost scan tells us which; only rebuild if it was stale.
                found = IndexOfRef(list, t);
                if (found < 0) return -1; // genuinely not in the list (vanilla: no-op)
                Rebuild(list, idx);
            }
        }
        else
        {
            FastHits++;
        }

        // Make sure the tail element we're about to move is indexed too.
        if (idx.synced < list.Count)
        {
            for (int i = idx.synced; i < list.Count; i++) idx.pos[list[i]] = i;
            idx.synced = list.Count;
        }
        SwapOut(list, found, idx);
        return found;
    }

    private static int Lookup(List<Thing> list, Index idx, Thing t)
    {
        if (idx.pos.TryGetValue(t, out int i) && i < list.Count && ReferenceEquals(list[i], t))
            return i;
        return -1;
    }

    private static void SwapOut(List<Thing> list, int i, Index? idx)
    {
        int last = list.Count - 1;
        Thing removed = list[i];
        Thing moved = list[last];
        list[i] = moved;
        list.RemoveAt(last);
        if (idx != null)
        {
            idx.pos.Remove(removed);
            if (!ReferenceEquals(moved, removed)) idx.pos[moved] = i;
            idx.synced = list.Count;
        }
    }

    private static void Rebuild(List<Thing> list, Index idx)
    {
        Rebuilds++;
        idx.pos.Clear();
        // Iterate backwards so that, as with IndexOf, the first occurrence wins if a duplicate ever exists.
        for (int i = list.Count - 1; i >= 0; i--) idx.pos[list[i]] = i;
        idx.synced = list.Count;
    }

    private static int IndexOfRef(List<Thing> list, Thing t)
    {
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], t)) return i;
        return -1;
    }

    // Harmony prefix for ListerThings.RemoveSwap (private static void RemoveSwap(List<Thing> list, Thing t)).
    public static bool Prefix(List<Thing> list, Thing t, bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        if (!BigMapPathingMod.Settings.fastListRemove || Rewrites.ListRemove || !ErrorGuards.ListRemove.Active) return true;
        try
        {
            RemoveSwap(list, t);
            return false;
        }
        catch (System.Exception e) { return ErrorGuards.ListRemove.Failed(e); } // v1.0.33 (K5): the game's Remove finds the thing if it is still there
    }
}
