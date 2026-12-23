using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.30, new since v1.0.56 (ADR-0087): which garbage collector the game starts with, chosen by a settings button (never
/// automatically). .NET has two. Started normally the game gets the workstation one: it works on one core, with 8 MB of room
/// for new objects, so it stops the game often (17 times in 10 s of normal play on 22 Dec). The server one cleans on several
/// cores with 200 MB of room and stops the game far less often; it uses about 1.2 GB more memory. The test days ran on it
/// all along, because RimWorld Loading Optimizer passes it on to a game that restarts itself.
///
/// The choice can only be made before the runtime starts: three settings in RimWorld.runtimeconfig.json in the game folder.
/// Apply keeps a copy of the file next to it, adds the settings and checks the result before writing. Undo takes them out.
/// A game update or Steam's "verify files" puts the original back; the settings page then says so.
/// v0.30-v1.0.55 wrote System.GC.Gen0Size and Gen0MaxBudget instead, which this runtime mostly ignores: taken out by both.
/// v1.0.61 (audit of 23 Dec): the third, NoAffinitize. Without it .NET ties cleaning thread N to logical processor N, and on
/// Windows those come in pairs per core: his 8 threads shared 4 of the 8 cores. The button offers to add it to the two
/// lines of v1.0.56-1.0.60.
/// </summary>
public static class GcTuner
{
    private const string ServerKey = "System.GC.Server", HeapsKey = "System.GC.HeapCount", FreeKey = "System.GC.NoAffinitize";
    private static readonly string[] AllKeys = { ServerKey, HeapsKey, FreeKey, "System.GC.Gen0Size", "System.GC.Gen0MaxBudget" };
    private const long NeededMemory = 15L * 1024 * 1024 * 1024; // the server collector lets the heap grow further between cleanups

    /// <summary>As many cleaning threads as the PC has cores, as far as we can tell (half the logical processors), 8 at most.</summary>
    private static int Heaps => Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    private static string? path;
    private static string? lastMessage;
    private static int lastCount = -1;
    private static float lastTime;
    private static float rate = -1;
    private static float drawCacheAt = -10f;
    private static int inFile;

    public static string? ConfigPath
    {
        get
        {
            if (path != null) return path;
            foreach (var dir in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "" })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                var p = Path.Combine(dir, "RimWorld.runtimeconfig.json");
                if (File.Exists(p)) return path = p;
            }
            return null;
        }
    }

    private static string BackupPath => ConfigPath + ".bmp-backup";
    private static bool HasKey(string text, string key) => text.Contains("\"" + key + "\"");

    /// <summary>What the game starts with next time: 0 its own collector, 1 the server collector with its threads tied to the first processors, 2 all our settings.</summary>
    public static int Read(string text)
    {
        using var doc = JsonDocument.Parse(text);
        bool any = doc.RootElement.GetProperty("runtimeOptions").TryGetProperty("configProperties", out var props);
        bool On(string key) => any && props.TryGetProperty(key, out var v) && v.ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
        return !On(ServerKey) ? 0 : On(FreeKey) ? 2 : 1;
    }

    private static int InFile()
    {
        try { return ConfigPath is { } p ? Read(File.ReadAllText(p)) : 0; }
        catch { return 0; }
    }

    /// <summary>Small (gen0) collections per second, sampled while the settings window is open.</summary>
    private static float PerSecond()
    {
        int c = GC.CollectionCount(0);
        float t = Time.realtimeSinceStartup;
        if (lastCount < 0) { lastCount = c; lastTime = t; }
        else if (t - lastTime >= 2f) { rate = (c - lastCount) / (t - lastTime); lastCount = c; lastTime = t; }
        return rate;
    }

    public static string Running => System.Runtime.GCSettings.IsServerGC ? $"the server collector ({HeapCount()} cleaning threads{(Config("NoAffinitize") is true ? "" : ", tied to the first processors")})" : "the workstation collector (one core, 8 MB steps)";

    public static string StartupStatus() => InFile() is var set and > 0
        ? $"Garbage collector: server collector set in RimWorld.runtimeconfig.json{(set == 1 ? ", still without the line that lets Windows place its threads (the button on the Tools tab adds it)" : "")}; running now: {Running}"
        : BigMapPathingMod.Settings.gcTuneApplied
            ? "Garbage collector: was set, but RimWorld.runtimeconfig.json no longer has it (game update or file check?). The button on the Tools tab sets it again. Running now: " + Running
            : "Garbage collector: not changed; running now: " + Running;

    public static void DrawSettings(Listing_Standard l)
    {
        if (ConfigPath == null) { l.Label("Garbage collector: RimWorld.runtimeconfig.json not found in the game folder."); return; }
        // v1.0.28 (audit E11): the window draws on every GUI event; read the file once a second
        float t = Time.realtimeSinceStartup;
        if (t - drawCacheAt > 1f || t < drawCacheAt) { drawCacheAt = t; inFile = InFile(); }
        float r = PerSecond();
        l.Label($"Memory cleaner (garbage collector): this session runs {Running}. It stopped the game {(r < 0 ? "(measuring...)" : $"{r:F1} times per second")} just now (only meaningful while unpaused)."
            + (inFile == 0 && BigMapPathingMod.Settings.gcTuneApplied ? " The setting made here before is gone from the game's file (a game update or a file check puts the original back)." : ""));
        if (inFile == 0)
        {
            long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (memory < NeededMemory) { l.Label($"The server collector needs 16 GB of memory or more (this PC: {memory / 1073741824.0:F0} GB), so it isn't offered here."); return; }
            if (l.ButtonText("Use the server collector: fewer, faster cleanups (edits RimWorld.runtimeconfig.json, counts from the next start)"))
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "This adds three lines to RimWorld.runtimeconfig.json in your game folder (a copy is kept next to it):\n\n" +
                    $"  \"{ServerKey}\": true\n  \"{HeapsKey}\": {Heaps}\n  \"{FreeKey}\": true\n\n" +
                    "The game then starts with .NET's server garbage collector: memory is cleaned on several cores and far less often, so the game is stopped less. " +
                    "It uses about 1-2 GB more memory. Results in the game are the same. Expect a couple of percent more TPS and fewer small hiccups; that is an estimate, not a measurement.\n\n" +
                    "Counts from the next time you start the game. You can undo it here. A game update or Steam's \"verify files\" puts the original file back.",
                    Apply));
        }
        else
        {
            if (inFile == 1 && l.ButtonText("Shorter cleanups: add the line that was missing (edits RimWorld.runtimeconfig.json, counts from the next start)"))
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    $"The lines this button wrote before v1.0.61 tie the cleaning threads to the first {Heaps} processors. On most PCs two of those are one core, so half of the cores had nothing to do during a cleanup. " +
                    $"This adds a line that lets Windows place the threads:\n\n  \"{FreeKey}\": true\n\n" +
                    "Each cleanup should then stop the game for less time; how much is not measured yet. Counts from the next time you start the game.",
                    Apply));
            if (l.ButtonText("Go back to the game's own collector (takes the lines out of RimWorld.runtimeconfig.json, counts from the next start)")) Revert();
        }
        if (lastMessage != null) l.Label(lastMessage);
    }

    public static void Apply() => Change(true);
    public static void Revert() => Change(false);

    private static void Change(bool on)
    {
        drawCacheAt = -10f;
        try
        {
            var p = ConfigPath!;
            string text = File.ReadAllText(p);
            string updated = Edit(text, on, Heaps);
            // v1.0.28 (audit E10): a file without our keys is the current original (a game update may have replaced it): keep a copy of that one
            if (!File.Exists(BackupPath) || !AllKeys.Any(k => HasKey(text, k))) File.Copy(p, BackupPath, true);
            File.WriteAllText(p, updated);
            BigMapPathingMod.Settings.gcTuneApplied = on;
            BigMapPathingMod.Settings.Write();
            lastMessage = (on ? "Set." : "Taken out.") + " Close the game completely and start it again for it to count.";
            Log.Message($"[BigMapPathing] Garbage collector: server collector {(on ? "set in" : "taken out of")} {p}");
        }
        catch (Exception e)
        {
            lastMessage = "The file could not be changed (nothing was written): " + e.Message;
            Log.Warning("[BigMapPathing] Garbage collector setting failed: " + e);
        }
    }

    /// <summary>The file's text with our settings added or taken out; throws if the result isn't valid. Everything else stays as it is.</summary>
    public static string Edit(string text, bool on, int heaps)
    {
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(x => x.TrimEnd('\r')).ToList();
        for (int n = lines.Count - 1; n >= 0; n--)
        {
            if (!AllKeys.Any(k => HasKey(lines[n], k))) continue;
            if (n > 0 && !lines[n].EndsWith(",") && lines[n - 1].EndsWith(",")) lines[n - 1] = lines[n - 1].Substring(0, lines[n - 1].Length - 1); // ours was the last one
            lines.RemoveAt(n);
        }
        string result = string.Join(nl, lines);
        if (on)
        {
            int i = result.IndexOf("\"configProperties\"", StringComparison.Ordinal);
            int brace = i < 0 ? -1 : result.IndexOf('{', i);
            if (brace < 0) throw new Exception("no configProperties section in the file");
            string add = $"{nl}      \"{ServerKey}\": true,{nl}      \"{HeapsKey}\": {heaps},{nl}      \"{FreeKey}\": true{(result.Substring(brace + 1).TrimStart().StartsWith("}") ? "" : ",")}";
            result = result.Insert(brace + 1, add);
        }
        if (Read(result) != (on ? 2 : 0)) throw new Exception("the changed text doesn't read back as expected");
        return result;
    }

    // v0.33-v0.96.3 had a "restart once at launch with DOTNET_GCgen0size" option; removed in v0.96.4 (ADR-0033).

    /// <summary>How many heaps the garbage collector uses this session (the server collector has one per cleaning thread).</summary>
    public static int HeapCount() => Config("HeapCount") is { } v ? Convert.ToInt32(v) : 1;

    /// <summary>A setting the garbage collector runs with this session, by the name .NET lists it under.</summary>
    private static object? Config(string name)
    {
        try { foreach (var kv in GC.GetConfigurationVariables()) if (kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) return kv.Value; }
        catch { }
        return null;
    }
}
