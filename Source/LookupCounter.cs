using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.0 lookup counter (profiler, off by default; on in the Low TPS preset; spec/plan-fast-lookups.md step 1).
/// Counts how often the game and mods ask a pawn "do you have this condition / gene / skill / need", and how much list
/// walking each question costs, to decide whether index tables for these lookups are worth building (only if they
/// add up to 0.05 ms per tick or more).
///
/// Hooked (every non-generic overload whose first parameter is the def): HediffSet.HasHediff, GetFirstHediffOfDef,
/// TryGetHediff, GetHediffCount; Pawn_GeneTracker.HasActiveGene, GetGene, HasGene, HasXenogene, HasEndogene;
/// Pawn_SkillTracker.GetSkill; Pawn_NeedsTracker.TryGetNeed. A prefix walks the same list the method will walk,
/// up to the first entry with that def (or to the end on a miss) and counts the entries: the work the game does.
/// No timer per call (a timer would cost more than the call). Calls off the main thread are only counted.
/// Every 4,096th call per method records which method (and mod) asked. Once per session a calibration loop measures
/// the cost of walking one entry, so "entries walked" becomes an estimate in milliseconds.
/// Writes profile_lookups.csv every 5 seconds (with the profiler flush) and lookup_callers.csv (running totals).
/// </summary>
public static class LookupCounter
{
    private sealed class Row
    {
        public string name = "";
        public int kind; // 0 hediffs, 1 genes (all), 2 xenogenes, 3 endogenes, 4 skills, 5 needs
        public long calls, colonist, human, animal, other, walked, lenSum, misses, offMain;
        public int maxLen;
        public long totalCalls, totalWalked;
        public readonly Dictionary<string, int> callers = new();
    }

    private static readonly List<Row> rows = new();
    private static Row?[] byId = new Row?[0]; // indexed by Stubs id
    private static int lastTick = -1;
    private static bool header, callersDirty;
    private static double nsPerEntry = -1;
    public static long Calls;
    private static readonly AccessTools.FieldRef<Pawn_SkillTracker, Pawn> skillPawn = AccessTools.FieldRefAccess<Pawn_SkillTracker, Pawn>("pawn");
    private static readonly AccessTools.FieldRef<Pawn_NeedsTracker, Pawn> needsPawn = AccessTools.FieldRefAccess<Pawn_NeedsTracker, Pawn>("pawn");
    private static string Dir => Path.GetDirectoryName(Stats.FilePath)!;

    public static string Status => !BigMapPathingMod.Settings.profileLookups ? (rows.Count > 0 ? "off (hooks stay until restart, doing nothing)" : "off") : rows.Count == 0 ? "not installed (restart)" : $"on, {rows.Count} methods, {Calls:N0} calls counted";

    public static void Apply(Harmony h)
    {
        var targets = new (Type type, string[] names, Func<string, int> kind)[]
        {
            (typeof(HediffSet), new[] { "HasHediff", "GetFirstHediffOfDef", "TryGetHediff", "GetHediffCount" }, _ => 0),
            (typeof(Pawn_GeneTracker), new[] { "HasActiveGene", "GetGene", "HasGene", "HasXenogene", "HasEndogene" }, n => n == "HasXenogene" ? 2 : n == "HasEndogene" ? 3 : 1),
            (typeof(Pawn_SkillTracker), new[] { "GetSkill" }, _ => 4),
            (typeof(Pawn_NeedsTracker), new[] { "TryGetNeed" }, _ => 5),
        };
        var pre = AccessTools.Method(typeof(LookupCounter), nameof(Pre));
        var fin = AccessTools.Method(typeof(LookupCounter), nameof(Fin));
        foreach (var (type, names, kind) in targets)
            foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!names.Contains(m.Name) || m.IsGenericMethodDefinition) continue;
                var ps = m.GetParameters();
                if (ps.Length == 0 || !typeof(Def).IsAssignableFrom(ps[0].ParameterType)) continue;
                try
                {
                    int id = Stubs.IdOf(m);
                    var row = new Row { name = $"{type.Name}.{m.Name}({string.Join(",", ps.Select(p => p.ParameterType.Name.TrimEnd('&')))})", kind = kind(m.Name) };
                    if (id >= byId.Length) Array.Resize(ref byId, id + 64);
                    byId[id] = row; rows.Add(row);
                    var (p, f) = Stubs.Pair(pre, fin, id);
                    h.Patch(m, prefix: new HarmonyMethod(p) { priority = Priority.First }); // v1.0.30 (audit G16): its empty finalizer only added a try/catch frame per lookup
                }
                catch (Exception e) { Log.Warning($"[BigMapPathing] Lookup counter: could not hook {type.Name}.{m.Name}: {e.Message}"); }
            }
        Log.Message($"[BigMapPathing] Lookup counter on: {rows.Count} methods ({string.Join(", ", rows.Select(r => r.name))}).");
    }

    public static Exception? Fin(Exception? __exception) => __exception;

    public static void Pre(int id, object __instance, object __0)
    {
        if (!BigMapPathingMod.Settings.profileLookups) return; // v1.0.30 (audit G4): nothing once switched off in game
        var ids = byId;
        if ((uint)id >= (uint)ids.Length || ids[id] is not Row r) return;
        if (!UnityData.IsInMainThread) { System.Threading.Interlocked.Increment(ref r.offMain); return; }
        try
        {
            IList? list = null; Pawn? pawn = null;
            switch (r.kind)
            {
                case 0: var hs = (HediffSet)__instance; list = hs.hediffs; pawn = hs.pawn; break;
                case 1: var g1 = (Pawn_GeneTracker)__instance; list = g1.GenesListForReading; pawn = g1.pawn; break;
                case 2: var g2 = (Pawn_GeneTracker)__instance; list = g2.Xenogenes; pawn = g2.pawn; break;
                case 3: var g3 = (Pawn_GeneTracker)__instance; list = g3.Endogenes; pawn = g3.pawn; break;
                case 4: var sk = (Pawn_SkillTracker)__instance; list = sk.skills; pawn = skillPawn(sk); break;
                case 5: var nd = (Pawn_NeedsTracker)__instance; list = nd.AllNeeds; pawn = needsPawn(nd); break;
            }
            r.calls++; Calls++;
            if (pawn == null || pawn.RaceProps == null) r.other++;
            else if (pawn.IsColonist) r.colonist++;
            else if (pawn.RaceProps.Humanlike) r.human++;
            else if (pawn.RaceProps.Animal) r.animal++;
            else r.other++;
            int n = list?.Count ?? 0, walked = n;
            bool hit = false;
            for (int i = 0; i < n; i++)
            {
                object? e = list![i];
                Def? d = e switch { Hediff hd => hd.def, Gene ge => ge.def, SkillRecord sr => sr.def, Need ne => ne.def, _ => null };
                if (ReferenceEquals(d, __0)) { walked = i + 1; hit = true; break; }
            }
            if (!hit) r.misses++; // a miss walks the whole list
            r.walked += walked; r.lenSum += n;
            if (n > r.maxLen) r.maxLen = n;
            if ((r.totalCalls + r.calls) % 4096 == 1) Sample(r);
        }
        catch { } // bugcheck: ok R3 a profiler must never break the lookup it counts
    }

    private static void Sample(Row r)
    {
        try
        {
            var frames = new StackTrace(3, false).GetFrames();
            foreach (var f in frames)
            {
                var m = f?.GetMethod();
                var t = m?.DeclaringType;
                if (m == null || t == null) continue;
                string asm = t.Assembly.GetName().Name ?? "";
                if (asm == "BigMapPathing" || asm.StartsWith("BigMapPathing.") || t.FullName!.StartsWith("HarmonyLib") || m.Name.Contains("_Patch")) continue;
                if (t == typeof(HediffSet) || t == typeof(Pawn_GeneTracker) || t == typeof(Pawn_SkillTracker) || t == typeof(Pawn_NeedsTracker)) continue;
                string key = (t.FullName ?? t.Name) + "." + m.Name + (asm == "Assembly-CSharp" ? "" : " [" + asm + "]");
                r.callers[key] = r.callers.TryGetValue(key, out int c) ? c + 1 : 1;
                callersDirty = true;
                return;
            }
        }
        catch { } // bugcheck: ok R3 sampling is best effort
    }

    /// <summary>Walking one entry costs about this much on this machine (list read, field read, compare).</summary>
    private static double Calibrate()
    {
        var defs = DefDatabase<HediffDef>.AllDefsListForReading;
        if (defs.Count < 50) return 1.5;
        var list = new List<Hediff>();
        for (int i = 0; i < 40; i++) { var hd = new Hediff { def = defs[i] }; list.Add(hd); }
        HediffDef target = defs[45];
        long n2 = 0; int found = 0;
        var sw2 = Stopwatch.StartNew();
        for (int rep = 0; rep < 50000; rep++)
            for (int i = 0; i < list.Count; i++) { n2++; if (list[i].def == target) found++; }
        sw2.Stop();
        double typed = sw2.Elapsed.TotalMilliseconds * 1e6 / n2;
        return found < 0 ? 0 : typed;
    }

    /// <summary>Main thread, from Stats.MaybeFlush (every 5 s).</summary>
    public static void Flush(int gameTick)
    {
        if (rows.Count == 0) return;
        if (lastTick < 0 || gameTick <= lastTick) { lastTick = gameTick; Reset(); return; }
        int ticks = gameTick - lastTick;
        lastTick = gameTick;
        if (nsPerEntry < 0) { try { nsPerEntry = Calibrate(); } catch { nsPerEntry = 1.5; } }
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        string path = Path.Combine(Dir, "profile_lookups.csv");
        if (!header)
        {
            header = true;
            if (!File.Exists(path)) sb.Append("time,gameTicks,method,callsPerTick,colonistPerTick,otherHumanPerTick,animalPerTick,otherPerTick,walkedPerCall,avgListLen,maxListLen,missPct,offMainThreadPerTick,nsPerEntry,estMsPerTick\n");
            sb.Append($"# session start {DateTime.Now:yyyy-MM-dd HH:mm:ss}; estMsPerTick is the list-walk part only, timed on a hot cache (calls and cache misses not included, audit G16)\n");
        }
        string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        foreach (var r in rows)
        {
            if (r.calls == 0 && r.offMain == 0) continue;
            double t = ticks;
            double est = r.walked * nsPerEntry / 1e6 / t; // ms per tick
            sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3:F2},{4:F2},{5:F2},{6:F2},{7:F2},{8:F2},{9:F1},{10},{11:F0},{12:F2},{13:F2},{14:F4}\n",
                time, ticks, r.name, r.calls / t, r.colonist / t, r.human / t, r.animal / t, r.other / t,
                r.calls == 0 ? 0 : r.walked / (double)r.calls, r.calls == 0 ? 0 : r.lenSum / (double)r.calls, r.maxLen,
                r.calls == 0 ? 0 : 100.0 * r.misses / r.calls, r.offMain / t, nsPerEntry, est));
        }
        Reset();
        try { Stats.CreateDir(); File.AppendAllText(path, sb.ToString()); }
        catch (Exception e) { Log.ErrorOnce("[BigMapPathing] lookup counter: " + e.Message, 0x10C4C0); }
        if (callersDirty) WriteCallers();
    }

    private static void Reset()
    {
        foreach (var r in rows)
        {
            r.totalCalls += r.calls; r.totalWalked += r.walked;
            r.calls = r.colonist = r.human = r.animal = r.other = r.walked = r.lenSum = r.misses = r.offMain = 0;
            r.maxLen = 0;
        }
    }

    private static void WriteCallers()
    {
        callersDirty = false;
        try
        {
            var sb = new StringBuilder("method,totalCalls,caller,samples\n");
            foreach (var r in rows.OrderByDescending(r => r.totalCalls))
                foreach (var kv in r.callers.OrderByDescending(k => k.Value).Take(15))
                    sb.Append($"\"{r.name}\",{r.totalCalls},\"{kv.Key.Replace("\"", "'")}\",{kv.Value}\n");
            Stats.CreateDir();
            File.WriteAllText(Path.Combine(Dir, "lookup_callers.csv"), sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce("[BigMapPathing] lookup callers: " + e.Message, 0x10C4C1); }
    }
}
