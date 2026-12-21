using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// Logs every path search slower than a threshold (default 20 ms) to slow_paths.csv, with who asked,
/// from where to where, distance, how many cells were expanded, whether a path was found, and
/// (checked afterwards on the main thread) whether the destination was reachable at all.
/// Used to find the cause of the rare 50–800 ms pathfinding stutters on huge maps.
/// </summary>
public static class SlowPathLog
{
    private readonly struct Key : IEquatable<Key>
    {
        public readonly int sx, sz, tx, tz;
        public Key(IntVec3 s, IntVec3 t) { sx = s.x; sz = s.z; tx = t.x; tz = t.z; }
        public bool Equals(Key o) => sx == o.sx && sz == o.sz && tx == o.tx && tz == o.tz;
        public override bool Equals(object? o) => o is Key k && Equals(k);
        public override int GetHashCode() => HashCode.Combine(sx, sz, tx, tz);
    }

    // v1.0.30 (audit G11): references only; the text is made for the few searches that were slow
    private sealed class Info
    {
        public Pawn? pawn; public JobDef? jobDef; public TraverseMode traverse; public Map? map;
        public string Who => pawn == null ? "(no pawn)" : $"{pawn.LabelShort} [{pawn.kindDef?.defName}, {(pawn.Faction == null ? "wild" : pawn.Faction.IsPlayer ? "player" : pawn.Faction.Name)}]";
        public string Job => jobDef?.defName ?? "-";
        public string Mode => traverse.ToString();
    }

    private sealed class Rec
    {
        public DateTime time; public double ms; public IntVec3 start, dest; public int destArea;
        public bool found; public int pathLen; public int expanded; public float heuristic; public int moveTicks; public bool speedAware; public bool terrainAware; public Info? info;
    }

    private static readonly ConcurrentDictionary<Key, Info> requests = new();
    private static readonly ConcurrentQueue<Rec> slow = new();
    private static AccessTools.FieldRef<PathRequest, Pawn>? pawnRef;
    private static bool headerWritten;
    public static long Logged;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "slow_paths.csv");

    public static void Init()
    {
        try { pawnRef = AccessTools.FieldRefAccess<PathRequest, Pawn>("pawn"); } catch { pawnRef = null; }
    }

    // Main thread, from PathFinder.ScheduleBatchedPathJobs prefix.
    public static void NoteRequests(List<PathRequest> work, Map map)
    {
        if (BigMapPathingMod.Settings.slowPathMs <= 0) return;
        if (requests.Count > 20000) requests.Clear();
        foreach (var r in work)
        {
            try
            {
                Pawn? p = pawnRef != null ? pawnRef(r) : null;
                var info = new Info { pawn = p, jobDef = p?.CurJob?.def, traverse = r.TraverseParms.mode, map = map };
                requests[new Key(r.Start, r.Target.Cell)] = info;
            }
            catch { }
        }
    }

    // Job worker thread, from PathFinderJob.Execute postfix.
    public static void Note(ref PathFinderJob job, double ms, int expanded)
    {
        int thr = BigMapPathingMod.Settings.slowPathMs;
        if (thr <= 0 || ms < thr) return;
        requests.TryGetValue(new Key(job.start, job.destCell), out var info);
        try { PathHeatmap.Capture(ref job, ms, expanded, info?.Who ?? "unknown", info?.map); } catch { }
        slow.Enqueue(new Rec
        {
            time = DateTime.Now, ms = ms, start = job.start, dest = job.destCell, destArea = job.destRect.Area,
            found = job.path.Length > 0, pathLen = job.path.Length, expanded = expanded, heuristic = job.heuristicStrength, moveTicks = job.moveTicksCardinal, speedAware = FastSearch.SpeedAware, terrainAware = FastSearch.TerrainAware, info = info,
        });
    }

    // Main thread, from Stats.MaybeFlush.
    public static void Flush()
    {
        if (slow.IsEmpty) return;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        while (slow.TryDequeue(out var r))
        {
            string reach = "?";
            try
            {
                Map? m = r.info?.map;
                if (m != null && r.start.InBounds(m) && r.dest.InBounds(m))
                    reach = m.reachability.CanReach(r.start, r.dest, PathEndMode.Touch, TraverseParms.For(TraverseMode.PassDoors)) ? "reachable" : "UNREACHABLE";
            }
            catch { reach = "err"; }
            int dist = (int)Math.Sqrt((r.start - r.dest).LengthHorizontalSquared);
            sb.Append(string.Format(inv, "{0:yyyy-MM-dd HH:mm:ss},{1:F1},\"{2}\",{3},{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15}\n",
                r.time, r.ms, (r.info?.Who ?? "?").Replace("\"", "'"), r.info?.Job ?? "?", r.info?.Mode ?? "?",
                $"{r.start.x};{r.start.z}", $"{r.dest.x};{r.dest.z}", dist, r.destArea, r.found ? "found" : "NOT FOUND", r.pathLen,
                r.expanded, r.heuristic.ToString("F2", inv), reach, r.moveTicks, (r.speedAware ? "speedAware" : "vanilla13") + (r.terrainAware ? "+terrain" : "")));
            Logged++;
        }
        try
        {
            Stats.CreateDir();
            if (!headerWritten)
            {
                headerWritten = true;
                if (File.Exists(FilePath))
                {
                    string first = "";
                    using (var rd = new StreamReader(FilePath)) first = rd.ReadLine() ?? "";
                    if (!first.Contains("moveTicks"))
                    {
                        string old = Path.Combine(Path.GetDirectoryName(FilePath)!, "slow_paths_old.csv");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                }
                if (!File.Exists(FilePath))
                    File.AppendAllText(FilePath, "time,ms,who,job,traverseMode,start,dest,straightDistance,destArea,result,pathLength,cellsExpanded,heuristicStrength,reachableNow,moveTicksCardinal,heuristic\n");
            }
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Could not write slow_paths.csv: {e.Message}", 77140401); }
    }
}
