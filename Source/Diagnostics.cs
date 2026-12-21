using System;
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
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.23 diagnostics, written every ~5 s while "Diagnostics" is on:
///  - diag.csv: memory (MB allocated per second, garbage collections, GC pause time, heap size),
///    pawn census (by kind, and how many got light updates), map region rebuilds (count, time).
///  - work_searches.csv: per colonist, how often "find me a job" ran, how often it found nothing,
///    and what it cost.
///  - mods.csv: cost per mod, summed from every profiler timer tagged with a mod's assembly name.
/// </summary>
public static class Diagnostics
{
    // ---------- memory ----------
    private static Func<bool, long>? totalAllocated;
    private static Func<TimeSpan>? totalPause;

    public static long AllocatedBytes()
    {
        try { return totalAllocated != null ? totalAllocated(false) : -1; } catch { return -1; }
    }

    private static double PauseMs()
    {
        try { return totalPause != null ? totalPause().TotalMilliseconds : -1; } catch { return -1; }
    }

    public static void InitMemory()
    {
        try
        {
            var m = typeof(GC).GetMethod("GetTotalAllocatedBytes", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(bool) }, null);
            if (m != null) totalAllocated = (Func<bool, long>)Delegate.CreateDelegate(typeof(Func<bool, long>), m);
            var p = typeof(GC).GetMethod("GetTotalPauseDuration", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (p != null) totalPause = (Func<TimeSpan>)Delegate.CreateDelegate(typeof(Func<TimeSpan>), p);
        }
        catch { }
    }

    // ---------- region rebuilds ----------
    private static AccessTools.FieldRef<RegionAndRoomUpdater, Map>? updaterMap;
    private static long rebuilds, rebuildTicks, rebuildCells;

    private static AccessTools.FieldRef<RegionAndRoomUpdater, bool>? workingRef;

    public static void Rebuild_Prefix(RegionAndRoomUpdater __instance, out long __state)
    {
        __state = 0;
        try
        {
            // v1.0.30 (audit G9, 1.7 checked): the game returns at once while a rebuild is running ("working") or the
            // updater is disabled; such calls are not rebuilds. Nothing while Diagnostics is switched off (G4).
            workingRef ??= AccessTools.FieldRefAccess<RegionAndRoomUpdater, bool>("working");
            if (!BigMapPathingMod.Settings.profileDiag || workingRef(__instance) || !__instance.Enabled) return;
            Map map = updaterMap!(__instance);
            if (map?.regionDirtyer == null || !map.regionDirtyer.AnyDirty) return;
            rebuildCells += map.regionDirtyer.DirtyCells.Count;
            __state = Stopwatch.GetTimestamp();
        }
        catch { }
    }

    public static Exception? Rebuild_Finalizer(long __state, Exception? __exception)
    {
        if (__state != 0) { rebuilds++; rebuildTicks += Stopwatch.GetTimestamp() - __state; }
        return __exception;
    }

    // ---------- work searches ----------
    private sealed class Work { public string name = ""; public long calls, empty, ticks; }
    private static readonly Dictionary<int, Work> work = new(); // bugcheck: ok R1 diagnostics counters only, emptied every flush

    public static void Work_Prefix(out long __state) => __state = BigMapPathingMod.Settings.profileDiag ? Stopwatch.GetTimestamp() : 0; // v1.0.30 (audit G4)

    public static Exception? Work_Finalizer(Pawn pawn, ThinkResult __result, long __state, Exception? __exception)
    {
        try
        {
            if (__state == 0 || pawn == null || !pawn.IsColonist) return __exception;
            // bugcheck: ok R1 diagnostics counters only
            if (!work.TryGetValue(pawn.thingIDNumber, out var w)) work[pawn.thingIDNumber] = w = new Work();
            w.name = pawn.LabelShort;
            w.calls++;
            if (__result.Job == null) w.empty++;
            w.ticks += Stopwatch.GetTimestamp() - __state;
        }
        catch { }
        return __exception;
    }

    // ---------- cost by mod ----------
    private static Dictionary<string, string>? asmToMod;
    private static readonly Dictionary<string, (double ms, int timers)> modCost = new();

    private static void OnSlot(Profiler.Scope scope, string name, double msPerTick)
    {
        if (asmToMod == null) return;
        int a = name.LastIndexOf('['), b = name.LastIndexOf(']');
        if (a < 0 || b <= a) return;
        string asm = name.Substring(a + 1, b - a - 1);
        if (!asmToMod.TryGetValue(asm, out var mod)) return;
        // Mod-tagged timers sit under untagged vanilla parents, so adding them up doesn't double count (v1.0.27: rows
        // below a tagged row say "(in assembly)" instead, and patch rows end in their assembly, audit F17).
        modCost.TryGetValue(mod, out var c);
        modCost[mod] = (c.ms + msPerTick, c.timers + 1);
    }

    // ---------- setup ----------
    public static void Apply(Harmony h)
    {
        GcEvents.Start(h); // v0.85: why and how long each bigger garbage collection ran (gc_events.csv)
        InitMemory();
        updaterMap = AccessTools.FieldRefAccess<RegionAndRoomUpdater, Map>("map");
        h.Patch(AccessTools.Method(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms)),
            prefix: new HarmonyMethod(typeof(Diagnostics), nameof(Rebuild_Prefix)),
            finalizer: new HarmonyMethod(typeof(Diagnostics), nameof(Rebuild_Finalizer)));
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage)),
            prefix: new HarmonyMethod(typeof(Diagnostics), nameof(Work_Prefix)),
            finalizer: new HarmonyMethod(typeof(Diagnostics), nameof(Work_Finalizer)));
        asmToMod = new Dictionary<string, string>();
        foreach (var mod in LoadedModManager.RunningModsListForReading)
        {
            foreach (var asm in mod.assemblies.loadedAssemblies)
            {
                string n = asm.GetName().Name;
                if (n == "0Harmony" || n == "BigMapPathing") continue;
                asmToMod[n] = mod.Name;
            }
        }
        Profiler.OnFlushSlot = OnSlot;
    }

    // ---------- output ----------
    private static long lastTs, lastAlloc;
    private static int lastGc0, lastGc1, lastGc2, lastTick = -1;
    private static double lastPause;
    private static long lastWild, lastWildMoving, lastHostile, lastDowned;
    private static bool diagHeader, workHeader, modHeader, herdHeader;
    private static long lastFollowerTicks, lastReleases, lastFormed, lastWildJobs, lastPlantRun, lastPlantSkip;
    private static string Dir => Path.GetDirectoryName(Stats.FilePath)!;

    // Main thread, from Stats.MaybeFlush (~every 5 s).
    public static void Flush()
    {
        GcEvents.Flush();
        long now = Stopwatch.GetTimestamp();
        int tick = Find.TickManager?.TicksGame ?? 0;
        long alloc = AllocatedBytes();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        double pause = PauseMs();
        long wild = WildlifeLod.LightTicks, wildMov = WildlifeLod.LightTicksMoving, host = WildlifeLod.HostileLightTicks, down = WildlifeLod.DownedLightTicks;
        if (lastTs == 0 || tick <= lastTick)
        {
            lastTs = now; lastTick = tick; lastAlloc = alloc; lastGc0 = g0; lastGc1 = g1; lastGc2 = g2; lastPause = pause;
            lastWild = wild; lastWildMoving = wildMov; lastHostile = host; lastDowned = down;
            SyncHerdCounters();
            rebuilds = rebuildTicks = rebuildCells = 0; work.Clear(); modCost.Clear();
            return;
        }
        double secs = (now - lastTs) / (double)Stopwatch.Frequency;
        int ticks = tick - lastTick;
        var inv = CultureInfo.InvariantCulture;
        string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        double f = 1000.0 / Stopwatch.Frequency;

        // Pawn census (current map state).
        int colonists = 0, colonyAnimals = 0, colonyMechs = 0, wildAnimals = 0, wildDowned = 0, hostiles = 0, hostileDowned = 0, guests = 0, others = 0;
        foreach (Map map in Find.Maps)
        {
            foreach (Pawn p in map.mapPawns.AllPawnsSpawned)
            {
                Faction fa = p.Faction;
                if (fa == Faction.OfPlayer)
                {
                    if (p.IsColonist) colonists++;
                    else if (p.RaceProps.IsMechanoid) colonyMechs++;
                    else if (p.RaceProps.Animal) colonyAnimals++;
                    else others++;
                }
                else if (fa == null && p.RaceProps.Animal) { wildAnimals++; if (p.Downed) wildDowned++; }
                else if (p.HostileTo(Faction.OfPlayer)) { hostiles++; if (p.Downed) hostileDowned++; }
                else if (p.IsPrisonerOfColony || p.guest != null && p.guest.HostFaction == Faction.OfPlayer) guests++; // v0.87.1: was always true (GuestStatus is an enum)
                else others++;
            }
        }

        string line = string.Format(inv,
            "{0},{1},{2:F1},{3},{4},{5},{6:F1},{7:F0},{8},{9},{10},{11},{12},{13},{14},{15},{16},{17:F1},{18:F1},{19:F1},{20:F1},{21},{22:F2},{23}\n",
            time, ticks,
            alloc > 0 && lastAlloc > 0 ? (alloc - lastAlloc) / 1048576.0 / secs : -1,
            g0 - lastGc0, g1 - lastGc1, g2 - lastGc2,
            pause >= 0 && lastPause >= 0 ? pause - lastPause : -1,
            GC.GetTotalMemory(false) / 1048576.0,
            colonists, colonyAnimals, colonyMechs, wildAnimals, wildDowned, hostiles, hostileDowned, guests, others,
            (wild - lastWild) / (double)ticks, (wildMov - lastWildMoving) / (double)ticks, (host - lastHostile) / (double)ticks, (down - lastDowned) / (double)ticks,
            rebuilds, rebuildTicks * f / ticks, rebuildCells);
        try
        {
            Stats.CreateDir();
            string p = Path.Combine(Dir, "diag.csv");
            if (!diagHeader)
            {
                diagHeader = true;
                if (!File.Exists(p))
                    File.AppendAllText(p, "time,gameTicks,allocMBperSec,gcGen0,gcGen1,gcGen2,gcPauseMs,heapMB,colonists,colonyAnimals,colonyMechs,wildAnimals,wildDowned,hostiles,hostilesDowned,guestsPrisoners,otherPawns,wildLightPerTick,wildWalkingLightPerTick,hostileLightPerTick,downedLightPerTick,regionRebuilds,regionRebuildMsPerTick,dirtyCellsRebuilt\n");
            }
            File.AppendAllText(p, line);

            // Herds and plant batching: what they actually take off the tick.
            {
                string hp = Path.Combine(Dir, "herds.csv");
                var sb = new StringBuilder();
                if (!herdHeader) { herdHeader = true; if (!File.Exists(hp)) sb.Append("time,gameTicks,herdLod,followers,herdsFormed,releases,followerTicksPerTick,wildJobsStartedPerTick,plantBatch,batchedPlantRunsPerTick,skippedPlantTicksPerTick\n"); }
                var st = BigMapPathingMod.Settings;
                sb.Append(string.Format(inv, "{0},{1},{2},{3},{4},{5},{6:F1},{7:F2},{8},{9:F2},{10:F2}\n",
                    time, ticks, st.herdLod ? 1 : 0, HerdLod.LiveFollowers,
                    HerdLod.HerdsFormed - lastFormed, HerdLod.Releases - lastReleases,
                    (HerdLod.FollowerTicks - lastFollowerTicks) / (double)ticks,
                    (HerdLod.WildJobsStarted - lastWildJobs) / (double)ticks,
                    st.plantBatch, (PlantBatch.Batched - lastPlantRun) / (double)ticks, (PlantBatch.Skipped - lastPlantSkip) / (double)ticks));
                File.AppendAllText(hp, sb.ToString());
            }

            if (work.Count > 0)
            {
                string wp = Path.Combine(Dir, "work_searches.csv");
                var sb = new StringBuilder();
                if (!workHeader) { workHeader = true; if (!File.Exists(wp)) sb.Append("time,gameTicks,colonist,searches,foundNothing,pctNothing,msTotal,avgMs,msPerTick\n"); }
                foreach (var w in work.Values.OrderByDescending(x => x.ticks))
                    sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3},{4},{5:F0},{6:F2},{7:F3},{8:F4}\n",
                        time, ticks, w.name.Replace("\"", "'"), w.calls, w.empty, 100.0 * w.empty / Math.Max(1, w.calls), w.ticks * f, w.ticks * f / Math.Max(1, w.calls), w.ticks * f / ticks));
                File.AppendAllText(wp, sb.ToString());
            }

            if (modCost.Count > 0)
            {
                string mp = Path.Combine(Dir, "mods.csv");
                var sb = new StringBuilder();
                if (!modHeader) { modHeader = true; if (!File.Exists(mp)) sb.Append("time,gameTicks,mod,msPerTick,timers\n"); }
                foreach (var kv in modCost.OrderByDescending(x => x.Value.ms))
                    sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3:F4},{4}\n", time, ticks, kv.Key.Replace("\"", "'"), kv.Value.ms, kv.Value.timers));
                File.AppendAllText(mp, sb.ToString());
            }
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] diagnostics: {e.Message}", 77140413); }

        lastTs = now; lastTick = tick; lastAlloc = alloc; lastGc0 = g0; lastGc1 = g1; lastGc2 = g2; lastPause = pause;
        lastWild = wild; lastWildMoving = wildMov; lastHostile = host; lastDowned = down;
        SyncHerdCounters();
        rebuilds = rebuildTicks = rebuildCells = 0; work.Clear(); modCost.Clear();
    }

    private static void SyncHerdCounters()
    {
        lastFollowerTicks = HerdLod.FollowerTicks; lastReleases = HerdLod.Releases; lastFormed = HerdLod.HerdsFormed;
        lastWildJobs = HerdLod.WildJobsStarted; lastPlantRun = PlantBatch.Batched; lastPlantSkip = PlantBatch.Skipped;
    }
}
