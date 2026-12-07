using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.59 fast district and room bookkeeping (Exact tab, on). A district (one connected area) keeps a list of its
/// regions, a room a list of its districts. Every time one is added or removed, the game first checks "already in
/// the list?" by walking the whole list with the generic equality check (slow on this runtime, see v0.4), then
/// removes by walking it again. On a 1000x1000 map the open outdoors is one district with tens of thousands of
/// regions, so every rock placed, wall built or region rebuilt walks that list: 35 s in one rebuild while a new map
/// was made, 260 us per rock chunk spawned, seconds in the final setup.
/// Here the same calls in District.AddRegion/RemoveRegion and Room.AddDistrict/RemoveDistrict go through helpers:
/// "contains" is answered from a hash set kept beside big lists (rebuilt whenever the list was changed elsewhere,
/// checked by the list's own change counter), and "remove" finds the item by a plain reference scan and removes that
/// position. Same lists, same order, same results (these classes compare by reference).
/// </summary>
public static class FastMembership
{
    private const int Min = 256;
    public static long SetHits, Rebuilds;
    public static bool Patched;

    public static void Apply(Harmony h)
    {
        if (AccessTools.Field(typeof(List<Region>), "_version") == null) { Log.Warning("[BigMapPathing] Fast district bookkeeping: unexpected list type; left as vanilla."); return; }
        int n = 0;
        foreach (var m in new[] { AccessTools.Method(typeof(District), nameof(District.AddRegion)), AccessTools.Method(typeof(District), nameof(District.RemoveRegion)),
                                  AccessTools.Method(typeof(Room), nameof(Room.AddDistrict)), AccessTools.Method(typeof(Room), nameof(Room.RemoveDistrict)) })
        {
            if (m == null) continue;
            h.Patch(m, transpiler: new HarmonyMethod(typeof(FastMembership), nameof(Transpiler)));
            n++;
        }
        Patched = n == 4;
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var ci in instructions)
        {
            if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call) && ci.operand is MethodInfo m && m.DeclaringType != null
                && m.DeclaringType.IsGenericType && m.DeclaringType.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type t = m.DeclaringType.GetGenericArguments()[0];
                if (t == typeof(Region) || t == typeof(District))
                {
                    string? name = m.Name switch { "Contains" => nameof(Contains), "Add" => nameof(Add), "Remove" => nameof(Remove), _ => null };
                    if (name != null && m.GetParameters().Length == 1)
                    {
                        var helper = AccessTools.Method(typeof(FastMembership), name).MakeGenericMethod(t);
                        yield return new CodeInstruction(OpCodes.Call, helper).MoveLabelsFrom(ci).MoveBlocksFrom(ci);
                        continue;
                    }
                }
            }
            yield return ci;
        }
    }

    private sealed class Entry<T> where T : class { public readonly HashSet<T> set = new(ReferenceEqualityComparer.Instance as IEqualityComparer<T>); public int version = int.MinValue; }

    private static class Store<T> where T : class
    {
        public static readonly ConditionalWeakTable<List<T>, Entry<T>> table = new();
        public static readonly AccessTools.FieldRef<List<T>, int> version = AccessTools.FieldRefAccess<List<T>, int>("_version");
    }

    private static Entry<T> Synced<T>(List<T> list) where T : class
    {
        var e = Store<T>.table.GetValue(list, _ => new Entry<T>());
        int v = Store<T>.version(list);
        if (e.version != v)
        {
            e.set.Clear();
            foreach (var x in list) if (x != null) e.set.Add(x);
            e.version = v;
            Rebuilds++;
        }
        return e;
    }

    public static bool Contains<T>(List<T> list, T item) where T : class
    {
        if (!BigMapPathingMod.Settings.fastDistricts || !SelfChecks.Districts.Active || list.Count < Min || item == null) return list.Contains(item!);
        SetHits++;
        bool r = Synced(list).set.Contains(item);
        if (Verify.Sample())
        {
            bool scan = false;
            foreach (var x in CollectionsMarshal.AsSpan(list)) if (ReferenceEquals(x, item)) { scan = true; break; }
            if (scan == r) Verify.Ok("district bookkeeping"); else Verify.Bad("district bookkeeping", $"{typeof(T).Name} list of {list.Count}: set says {r}, list says {scan}");
        }
        return r;
    }

    public static void Add<T>(List<T> list, T item) where T : class
    {
        if (list.Count + 1 < Min || !BigMapPathingMod.Settings.fastDistricts) { list.Add(item); return; }
        bool had = Store<T>.table.TryGetValue(list, out var e) && e.version == Store<T>.version(list);
        list.Add(item);
        if (had && item != null) { e!.set.Add(item); e.version = Store<T>.version(list); }
    }

    public static bool Remove<T>(List<T> list, T item) where T : class
    {
        if (list.Count < Min || !BigMapPathingMod.Settings.fastDistricts) return list.Remove(item);
        bool had = Store<T>.table.TryGetValue(list, out var e) && e.version == Store<T>.version(list);
        var span = CollectionsMarshal.AsSpan(list);
        int at = -1;
        for (int i = 0; i < span.Length; i++) if (ReferenceEquals(span[i], item)) { at = i; break; }
        if (at < 0) return false;
        list.RemoveAt(at);
        if (had)
        {
            // the list has no duplicates (adding checks first), so the item is gone from it
            e!.set.Remove(item);
            e.version = Store<T>.version(list);
        }
        return true;
    }
}
