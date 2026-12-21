using System.Collections.Generic;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.71 self-checks. A speed-up that skips work now and then also does the full game work and compares the result.
/// On the first difference only that speed-up turns itself off for the rest of the session, with the reason in the
/// log and on the Overview tab. Checks start often (every 10th time for the first 30 checks), then every 120th time,
/// then every 600th after 500 clean checks, so the cost fades once a speed-up has proved itself in this mod list.
/// </summary>
public sealed class Guard
{
    /// <summary>v0.87.3: who made the call that failed its check (the first callers outside this mod, Harmony and
    /// the runtime), so a failed check names the code (often another mod) that needs the game's fresh answer.</summary>
    internal static string Callers()
    {
        try
        {
            var frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
            var names = new List<string>();
            foreach (var f in frames)
            {
                var m = f?.GetMethod();
                if (m == null) continue;
                string t = m.DeclaringType?.FullName ?? "";
                string asm = m.DeclaringType?.Assembly.GetName().Name ?? "";
                if (asm == "BigMapPathing" || t.StartsWith("HarmonyLib") || t.StartsWith("System.") || m.Name == "Global_Finalizer") continue;
                string n = (m.DeclaringType?.Name ?? "?") + "." + m.Name;
                if (asm.Length > 0 && asm != "Assembly-CSharp") n += " [" + asm + "]";
                if (names.Count == 0 || names[names.Count - 1] != n) names.Add(n);
                if (names.Count >= 10) break;
            }
            return names.Count == 0 ? "unknown" : string.Join(" <- ", names);
        }
        catch { return "unknown"; }
    }

    public readonly string Name;
    public string Tripped = "";        // set once a check failed: the speed-up stays off this session
    public long Checks;
    public System.Func<string>? StatusText;
    private int countdown;

    private Guard(string name) { Name = name; }

    public static readonly List<Guard> All = new List<Guard>();
    public static Guard Add(string name) { var g = new Guard(name); All.Add(g); return g; }

    public bool Active => Tripped.Length == 0;
    /// <summary>v0.78: checks still owed in a row (a speed-up running alongside another mod's unrecognised hook starts
    /// with every use checked).</summary>
    public int Probation;

    /// <summary>True when this call should also do the full game work and compare.</summary>
    /// <summary>v1.0.23 (audit A9): thread-safe (the path-cost upkeep check calls it from Parallel.ForEach workers).</summary>
    public bool Due()
    {
        if (BigMapPathingMod.Settings?.selfChecks != true || !Active) return false;
        if (System.Threading.Volatile.Read(ref Probation) > 0)
        {
            if (System.Threading.Interlocked.Decrement(ref Probation) >= 0)
            {
                System.Threading.Interlocked.Increment(ref Checks);
                System.Threading.Volatile.Write(ref countdown, 10);
                return true;
            }
            System.Threading.Interlocked.CompareExchange(ref Probation, 0, -1); // lost a race below zero
        }
        if (System.Threading.Interlocked.Decrement(ref countdown) > 0) return false;
        long c = System.Threading.Interlocked.Increment(ref Checks);
        System.Threading.Volatile.Write(ref countdown, c < 30 ? 10 : c < 500 ? 120 : 600);
        return true;
    }

    /// <summary>v1.0.33 (audit K5): guards that only watch for errors. Listed on one Overview line, not one each.</summary>
    public static readonly List<Guard> ErrorOnly = new List<Guard>();
    public static Guard ForErrors(string name) { var g = new Guard(name); ErrorOnly.Add(g); return g; }

    /// <summary>v1.0.33 (audit K5): the central error guard. A replacing prefix wraps its own work in try and calls
    /// this from the catch: the speed-up turns itself off for the session (like a failed self-check) and returns true
    /// so the game's own code runs this call. If the error came from game or mod code we called, the game's code meets
    /// it again and reports it as it always would; only our speed-up is lost. Safe from any thread.</summary>
    public bool Failed(System.Exception e)
    {
        if (Active)
        {
            Trip("error " + e.GetType().Name + ": " + e.Message);
            Log.Warning("[BigMapPathing] Details of the error that turned \"" + Name + "\" off:\n" + e);
        }
        return true;
    }

    public void Trip(string reason)
    {
        if (!Active) return;
        Tripped = reason;
        Log.Warning($"[BigMapPathing] Self-check: \"{Name}\" turned itself off for this session after {Checks} checks: {reason}. The game's own code is used instead; nothing else changes. Asked by: {Callers()}");
    }
}

/// <summary>
/// v0.73: the paranoid-mode comparisons (Verify) now also run as self-checks, about 1 call in 4096, whenever
/// self-checks are on. A clear mismatch turns off only the speed-up it belongs to. Checks of caches that lag on
/// purpose (beauty, full storage cells) are only reported.
/// </summary>
/// <summary>v1.0.33 (audit K5): error-only guards for replacing prefixes that have no self-check of their own.</summary>
public static class ErrorGuards
{
    public static readonly Guard Zoom = Guard.ForErrors("Camera zoom bands and far labels");
    public static readonly Guard WorkScan = Guard.ForErrors("Work-scan pre-check");
    public static readonly Guard SpawnedRemove = Guard.ForErrors("Fast removal from the map's thing list");
    public static readonly Guard ListRemove = Guard.ForErrors("Fast lister removal");
    public static readonly Guard Refuel = Guard.ForErrors("Refuel searches sleep");
    public static readonly Guard Sections = Guard.ForErrors("Map section redraws spread over frames");
    public static readonly Guard WorkSkip = Guard.ForErrors("Work searches skip empty work types");
    public static readonly Guard PlantEdge = Guard.ForErrors("Wild plants spawn from the edges first");
    public static readonly Guard BarPicture = Guard.ForErrors("Colonist bar as a picture");

    public static string Status
    {
        get
        {
            var off = new List<string>();
            foreach (var g in Guard.ErrorOnly) if (!g.Active) off.Add(g.Name + " (" + g.Tripped + ")");
            return off.Count == 0 ? $"{Guard.ErrorOnly.Count} more speed-ups watched for errors, none so far" : "turned off after an error: " + string.Join("; ", off);
        }
    }
}

public static class SelfChecks
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Plants = Std("Faster plant clusters and plant region walks", () => S.fastPlantClusters);
    public static readonly Guard Districts = Std("Fast district and room bookkeeping", () => S.fastDistricts);
    public static readonly Guard Reservations = Std("Fast reservation lookups", () => S.fastReservations, () => Rewrites.Reservations);
    public static readonly Guard NearCell = Std("Fast nearby-cell search", () => NearCellFast.Enabled, () => Rewrites.NearCell);
    public static readonly Guard Text = Std("Interface text size cache", () => S.guiTextCache);
    public static readonly Guard RegionMoves = Std("Skip unchanged region moves", () => S.fastRegionMoves, () => Rewrites.Position);
    // v0.82: the bill speed-ups check themselves (each one turns only itself off), so their line reports those checks
    public static readonly Guard Bills = BillsGuard();
    public static readonly Guard Herds = Std("Herds", () => S.herdLod);
    public static readonly Guard Wander = Std("Wander jumps", () => S.wanderJump);
    // v1.0.23 (audit A8/B8): the gas and ice whole-map comparisons now turn their speed-up off on a mismatch
    public static readonly Guard Gas = Std("Fast gas grid", () => S.fastGas, () => Rewrites.Gas);
    public static readonly Guard Ice = Std("Freeze checks only where ice can form or melt", () => S.freezeWaterOnly, () => Rewrites.Ice);
    // v1.0.34 (audit K8): the beauty and storage memos are exact now, so a difference turns them off
    public static readonly Guard Beauty = Std("Beauty memo", () => S.fastBeauty, () => Rewrites.Beauty);
    public static readonly Guard Storage = Std("Full storage cells memo", () => S.fastStorageCells, () => ColonyFast.StoreAside);

    private static readonly Dictionary<string, Guard> byCheck = new Dictionary<string, Guard>
    {
        ["plant clusters"] = Plants, ["lower-order plants"] = Plants, ["plant region walk"] = Plants,
        ["district bookkeeping"] = Districts,
        ["reservations: index"] = Reservations, ["reservations: CanReserve"] = Reservations,
        ["near-cell search"] = NearCell, ["near-cell search (vanilla found more)"] = NearCell,
        ["text size cache"] = Text, ["text height cache"] = Text,
        ["region move skip"] = RegionMoves,
        ["herd release"] = Herds,
        ["wander jump"] = Wander,
        ["gas tracker"] = Gas,
        ["ice tracker"] = Ice,
        ["beauty cache"] = Beauty,
        ["full storage cells"] = Storage,
    };

    private static Guard BillsGuard()
    {
        var g = Guard.Add("Bill ingredient search speed-ups");
        g.StatusText = () =>
        {
            if (!(S.billFastFail || S.billStorageFirst || S.billListSearch)) return "off in settings";
            if (!S.selfChecks) return "on (self-checks off)";
            string ff = !S.billFastFail ? "fail-fast off" : BillScan.FailFastBroken.Length > 0 ? "fail-fast turned itself off: " + BillScan.FailFastBroken : $"fail-fast {BillScan.SelfChecks} self-checks passed";
            string ls = !S.billListSearch ? "list search off" : BillScan.ListNoneBroken.Length > 0 ? "list search \"nothing usable\" turned itself off: " + BillScan.ListNoneBroken : $"list search \"nothing usable\" {BillScan.ListNoneChecks} self-checks passed";
            return "on: " + ff + "; " + ls;
        };
        return g;
    }

    private static Guard Std(string name, System.Func<bool> setting, System.Func<bool>? standsAside = null)
    {
        var g = Guard.Add(name);
        g.StatusText = () => !setting() ? "off in settings" : !g.Active ? "turned itself off: " + g.Tripped
            : standsAside != null && standsAside() ? "off: another mod rewrites the game code it replaces (see the line above)"
            : BigMapPathingMod.Settings.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    public static void Ok(string check) { if (byCheck.TryGetValue(check, out var g)) g.Checks++; }

    public static void Bad(string check, string detail)
    {
        if (byCheck.TryGetValue(check, out var g) && BigMapPathingMod.Settings?.selfChecks == true) { g.Checks++; g.Trip($"{check}: {detail}"); }
    }
}
