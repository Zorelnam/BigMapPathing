using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.58 fast plant cluster lookup (Exact tab, on). Every time a wild plant is about to spawn (~530,000 times while
/// a 1000x1000 map is made, and regularly during play), WildPlantSpawner.CalculateDistancesToNearbyClusters walks
/// every cell within twice the biome's largest cluster radius (~1,300 cells) looking for plants that grow in
/// clusters: ~45 us each, ~24 s of map generation. This keeps an index of those plants in 16x16 cell buckets and
/// adds the same plants, in the same order the game's scan would meet them, to the game's own lists; the game's own
/// code then sorts and uses them as before. Paranoid mode compares with a full scan.
/// </summary>
public static class ClusterIndex
{
    private const int B = 16;
    private sealed class Idx
    {
        public int bw, bh;
        public List<Thing>?[] buckets = null!;
    }
    private static readonly ConditionalWeakTable<Map, Idx> indexes = new();
    private static AccessTools.FieldRef<WildPlantSpawner, Map> spawnerMap = null!;
    private static AccessTools.FieldRef<ThingGrid, Map> gridMap = null!;
    private static Dictionary<ThingDef, List<float>> clusters = null!;
    private static List<KeyValuePair<ThingDef, List<float>>> clustersList = null!;
    private static int[] radialIndex = null!; // (dx + R) * (2R+1) + (dz + R) -> index in GenRadial.RadialPattern
    private static int R;
    public static long Fast, Fallback;
    public static bool Patched;

    public static void Apply(Harmony h)
    {
        spawnerMap = AccessTools.FieldRefAccess<WildPlantSpawner, Map>("map");
        gridMap = AccessTools.FieldRefAccess<ThingGrid, Map>("map");
        clusters = (Dictionary<ThingDef, List<float>>)AccessTools.Field(typeof(WildPlantSpawner), "nearbyClusters").GetValue(null)!; // readonly static: the same object for the whole session
        clustersList = (List<KeyValuePair<ThingDef, List<float>>>)AccessTools.Field(typeof(WildPlantSpawner), "nearbyClustersList").GetValue(null)!;
        var pattern = GenRadial.RadialPattern;
        int maxD = 0;
        foreach (var p in pattern) maxD = Math.Max(maxD, Math.Max(Math.Abs(p.x), Math.Abs(p.z)));
        R = maxD;
        int w = 2 * R + 1;
        radialIndex = new int[w * w];
        for (int i = 0; i < radialIndex.Length; i++) radialIndex[i] = int.MaxValue;
        for (int i = 0; i < pattern.Length; i++) { var p = pattern[i]; int k = (p.x + R) * w + (p.z + R); if (radialIndex[k] == int.MaxValue) radialIndex[k] = i; }
        h.Patch(AccessTools.Method(typeof(WildPlantSpawner), "CalculateDistancesToNearbyClusters"),
            transpiler: new HarmonyMethod(typeof(ClusterIndex), nameof(Transpiler)));
        h.Patch(AccessTools.Method(typeof(ThingGrid), nameof(ThingGrid.Register)), postfix: new HarmonyMethod(typeof(ClusterIndex), nameof(Register_Postfix)));
        h.Patch(AccessTools.Method(typeof(ThingGrid), nameof(ThingGrid.Deregister)), postfix: new HarmonyMethod(typeof(ClusterIndex), nameof(Deregister_Postfix)));
    }

    // The scan loop runs "for (i = 0; i < GenRadial.NumCellsInRadius(r); i++)". The call is replaced by Scan(r, this, c),
    // which fills the game's lists itself and returns 0 (the loop then does nothing), or returns the vanilla count.
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var num = AccessTools.Method(typeof(GenRadial), nameof(GenRadial.NumCellsInRadius));
        int n = 0;
        foreach (var ci in instructions)
        {
            if (n == 0 && ci.Calls(num))
            {
                n++;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ClusterIndex), nameof(Scan))).MoveLabelsFrom(ci);
                continue;
            }
            yield return ci;
        }
        Patched = n == 1;
        if (n != 1) Log.Warning("[BigMapPathing] Fast plant cluster lookup: the game's code looks different; left as vanilla.");
    }

    private static readonly List<(int order, int sub, Thing t)> found = new();

    public static int Scan(float radius, WildPlantSpawner spawner, IntVec3 c)
    {
        int count = GenRadial.NumCellsInRadius(radius);
        if (!BigMapPathingMod.Settings.fastPlantClusters || radius > R) { Fallback++; return count; }
        Map map = spawnerMap(spawner);
        Idx idx = Get(map);
        int r = (int)Math.Ceiling(radius);
        int bx0 = Math.Max(0, (c.x - r) / B), bx1 = Math.Min(idx.bw - 1, (c.x + r) / B);
        int bz0 = Math.Max(0, (c.z - r) / B), bz1 = Math.Min(idx.bh - 1, (c.z + r) / B);
        int w = 2 * R + 1;
        found.Clear();
        for (int bz = bz0; bz <= bz1; bz++)
            for (int bx = bx0; bx <= bx1; bx++)
            {
                var list = idx.buckets[bz * idx.bw + bx];
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    Thing t = list[i];
                    int dx = t.Position.x - c.x, dz = t.Position.z - c.z;
                    if (dx < -R || dx > R || dz < -R || dz > R) continue;
                    int order = radialIndex[(dx + R) * w + (dz + R)];
                    if (order >= count) continue;
                    // things in the same cell: in the cell's own list order, as the game's scan meets them
                    int sub = 0;
                    var cell = map.thingGrid.ThingsListAtFast(t.Position);
                    for (int k = 0; k < cell.Count; k++) if (cell[k] == t) { sub = k; break; }
                    found.Add((order, sub, t));
                }
            }
        found.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : a.sub.CompareTo(b.sub));
        var dict = clusters; var order2 = clustersList;
        for (int i = 0; i < found.Count; i++)
        {
            Thing t = found[i].t;
            if (!t.Spawned || t.def.category != ThingCategory.Plant || t.def.plant == null || !t.def.plant.GrowsInClusters) continue;
            float d = IntVec3Utility.DistanceToSquared(t.Position, c);
            if (!dict.TryGetValue(t.def, out var l))
            {
                l = SimplePool<List<float>>.Get();
                dict.Add(t.def, l);
                order2.Add(new KeyValuePair<ThingDef, List<float>>(t.def, l));
            }
            l.Add(d);
        }
        found.Clear();
        Fast++;
        if (Verify.Sample()) Check(map, c, count);
        return 0;
    }

    private static Idx Get(Map map)
    {
        if (indexes.TryGetValue(map, out var idx)) return idx;
        idx = new Idx { bw = (map.Size.x + B - 1) / B, bh = (map.Size.z + B - 1) / B };
        idx.buckets = new List<Thing>?[idx.bw * idx.bh];
        foreach (Thing t in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant))
            if (IsCluster(t) && t.Spawned) Add(idx, t);
        indexes.Add(map, idx);
        return idx;
    }

    private static bool IsCluster(Thing t) => t.def.category == ThingCategory.Plant && t.def.plant != null && t.def.plant.GrowsInClusters;

    private static void Add(Idx idx, Thing t)
    {
        IntVec3 p = t.Position;
        int k = (p.z / B) * idx.bw + p.x / B;
        if (k < 0 || k >= idx.buckets.Length) return;
        var l = idx.buckets[k] ??= new List<Thing>();
        if (!l.Contains(t)) l.Add(t);
    }

    private static void Remove(Idx idx, Thing t)
    {
        IntVec3 p = t.Position;
        int k = (p.z / B) * idx.bw + p.x / B;
        if (k < 0 || k >= idx.buckets.Length) return;
        idx.buckets[k]?.Remove(t);
    }

    public static void Register_Postfix(ThingGrid __instance, Thing t)
    {
        if (t == null || !IsCluster(t)) return;
        Map m = gridMap(__instance);
        if (m != null && indexes.TryGetValue(m, out var idx)) Add(idx, t);
    }

    public static void Deregister_Postfix(ThingGrid __instance, Thing t)
    {
        if (t == null || !IsCluster(t)) return;
        Map m = gridMap(__instance);
        if (m != null && indexes.TryGetValue(m, out var idx)) Remove(idx, t);
    }

    // Paranoid mode: the game's own scan must find the same plants, in the same order.
    private static void Check(Map map, IntVec3 c, int count)
    {
        var want = new List<(ThingDef, float)>();
        for (int i = 0; i < count; i++)
        {
            IntVec3 cell = c + GenRadial.RadialPattern[i];
            if (!cell.InBounds(map)) continue;
            var things = map.thingGrid.ThingsListAtFast(cell);
            for (int k = 0; k < things.Count; k++)
                if (IsCluster(things[k])) want.Add((things[k].def, IntVec3Utility.DistanceToSquared(cell, c)));
        }
        var got = new List<(ThingDef, float)>();
        foreach (var kv in clustersList) foreach (float d in kv.Value) got.Add((kv.Key, d));
        // compare per def as multisets plus the first-seen order of defs
        bool same = got.Count == want.Count;
        if (same)
        {
            var seenW = new List<ThingDef>(); foreach (var w in want) if (!seenW.Contains(w.Item1)) seenW.Add(w.Item1);
            var seenG = new List<ThingDef>(); foreach (var kv in clustersList) seenG.Add(kv.Key);
            same = seenW.Count == seenG.Count;
            for (int i = 0; same && i < seenW.Count; i++) same = seenW[i] == seenG[i];
            if (same)
                foreach (var def in seenW)
                {
                    var a = new List<float>(); foreach (var x in want) if (x.Item1 == def) a.Add(x.Item2);
                    var b = new List<float>(clusters[def]);
                    a.Sort(); b.Sort();
                    if (a.Count != b.Count) { same = false; break; }
                    for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) { same = false; break; }
                }
        }
        if (same) Verify.Ok("plant clusters");
        else Verify.Bad("plant clusters", $"at {c}: index found {got.Count}, scan found {want.Count}");
    }
}
