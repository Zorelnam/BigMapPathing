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
/// The choice can only be made before the runtime starts: two settings in RimWorld.runtimeconfig.json in the game folder.
/// Apply keeps a copy of the file next to it, adds the settings and checks the result before writing. Undo takes them out.
/// A game update or Steam's "verify files" puts the original back; the settings page then says so.
/// v0.30-v1.0.55 wrote System.GC.Gen0Size and Gen0MaxBudget instead, which this runtime mostly ignores: taken out by both.
/// </summary>
public static class GcTuner
{
    private const string ServerKey = "System.GC.Server", HeapsKey = "System.GC.HeapCount";
    private static readonly string[] AllKeys = { ServerKey, HeapsKey, "System.GC.Gen0Size", "System.GC.Gen0MaxBudget" };
    private const long NeededMemory = 15L * 1024 * 1024 * 1024; // the server collector lets the heap grow further between cleanups

    /// <summary>One cleaning thread per physical core as far as we can tell (half the logical ones), 8 at most.</summary>
    private static int Heaps => Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    private static string? path;
    private static string? lastMessage;
    private static int lastCount = -1;
    private static float lastTime;
    private static float rate = -1;
    private static float drawCacheAt = -10f;
    private static bool inFile;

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

    /// <summary>True if the file in the game folder has the setting (it counts from the next start).</summary>
    private static bool InFile()
    {
        try { return ConfigPath is { } p && HasKey(File.ReadAllText(p), ServerKey); }
        catch { return false; }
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

    private static string Running => System.Runtime.GCSettings.IsServerGC ? $"the server collector ({HeapCount()} cores)" : "the workstation collector (one core, 8 MB steps)";

    public static string StartupStatus() => InFile()
        ? $"Garbage collector: server collector set in RimWorld.runtimeconfig.json; running now: {Running}"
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
            + (!inFile && BigMapPathingMod.Settings.gcTuneApplied ? " The setting made here before is gone from the game's file (a game update or a file check puts the original back)." : ""));
        if (!inFile)
        {
            long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (memory < NeededMemory) { l.Label($"The server collector needs 16 GB of memory or more (this PC: {memory / 1073741824.0:F0} GB), so it isn't offered here."); return; }
            if (l.ButtonText("Use the server collector: fewer, faster cleanups (edits RimWorld.runtimeconfig.json, counts from the next start)"))
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "This adds two lines to RimWorld.runtimeconfig.json in your game folder (a copy is kept next to it):\n\n" +
                    $"  \"{ServerKey}\": true\n  \"{HeapsKey}\": {Heaps}\n\n" +
                    "The game then starts with .NET's server garbage collector: memory is cleaned on several cores and far less often, so the game is stopped less. " +
                    "It uses about 1-2 GB more memory. Results in the game are the same. Expect a couple of percent more TPS and fewer small hiccups; that is an estimate, not a measurement.\n\n" +
                    "Counts from the next time you start the game. You can undo it here. A game update or Steam's \"verify files\" puts the original file back.",
                    Apply));
        }
        else if (l.ButtonText("Go back to the game's own collector (takes the lines out of RimWorld.runtimeconfig.json, counts from the next start)")) Revert();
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
        string result = string.Join(nl, text.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => !AllKeys.Any(k => HasKey(x, k))));
        if (on)
        {
            int i = result.IndexOf("\"configProperties\"", StringComparison.Ordinal);
            int brace = i < 0 ? -1 : result.IndexOf('{', i);
            if (brace < 0) throw new Exception("no configProperties section in the file");
            string add = $"{nl}      \"{ServerKey}\": true,{nl}      \"{HeapsKey}\": {heaps}{(result.Substring(brace + 1).TrimStart().StartsWith("}") ? "" : ",")}";
            result = result.Insert(brace + 1, add);
        }
        using var doc = JsonDocument.Parse(result, new JsonDocumentOptions { AllowTrailingCommas = false });
        bool has = doc.RootElement.GetProperty("runtimeOptions").TryGetProperty("configProperties", out var props) && props.TryGetProperty(ServerKey, out var v) && v.GetBoolean() && props.GetProperty(HeapsKey).GetInt32() == heaps;
        if (has != on) throw new Exception("the changed text doesn't read back as expected");
        return result;
    }

    // v0.33-v0.96.3 had a "restart once at launch with DOTNET_GCgen0size" option; removed in v0.96.4 (ADR-0033).

    /// <summary>How many heaps the garbage collector uses this session (the server collector has one per cleaning thread).</summary>
    public static int HeapCount()
    {
        try
        {
            foreach (var kv in GC.GetConfigurationVariables())
                if (kv.Key.Equals("HeapCount", StringComparison.OrdinalIgnoreCase)) return Convert.ToInt32(kv.Value);
        }
        catch { }
        return 1;
    }
}
