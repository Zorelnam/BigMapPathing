using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.30 (audit B2/G1/G2): speed-ups that replace a game method with our own copy of it were each checked against one
/// game build (CheckedBuild). The game-update watcher only compared fingerprints while the mod version stayed the same,
/// so a game and mod update together, or a first install on another build, ran the old copies on new game code unseen.
///
/// Now: while the game is the checked build, the fingerprint of every copied method is written to copy_pins.txt. On any
/// other build each copy's game method is fingerprinted again and compared with that file; a copy whose method changed,
/// or that has nothing to compare with, is not installed ("game code changed since this copy was made"), so the game's
/// own code runs. After a game update the copies come back once they are checked against the new build (ADR-0058).
/// </summary>
public sealed class CopyPinException : Exception { public CopyPinException(string m) : base(m) { } }

public static class CopyPins
{
    /// <summary>The game build the copies were last checked against (decompiled 1.7.5041).</summary>
    public const string CheckedBuild = "1.7.5041";

    public static readonly List<string> Aside = new();
    public static string Status = "not checked";
    private static Dictionary<string, string>? pinned;
    private static bool onChecked, loaded;
    private static readonly Dictionary<string, string> current = new();

    private static string FilePath => Path.Combine(GenFilePaths.ConfigFolderPath, "BigMapPathing_copy_pins.txt");

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        string game = VersionControl.CurrentVersionString ?? "";
        onChecked = game == CheckedBuild || game.StartsWith(CheckedBuild + " ", StringComparison.Ordinal);
        pinned = new Dictionary<string, string>();
        try
        {
            if (File.Exists(FilePath))
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0) pinned[line.Substring(tab + 1)] = line.Substring(0, tab);
                }
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Copy pins: couldn't read " + FilePath + ": " + e.Message); }
        if (pinned.TryGetValue("build", out var b) && b != CheckedBuild) pinned.Clear(); // pins from another checked build
        Status = onChecked ? $"game {game} is the build the copies were checked against" : $"game {game}, copies checked against {CheckedBuild}: each is compared before use";
    }

    /// <summary>Throws (so the feature group isn't installed) if a copied game method can't be shown unchanged.</summary>
    public static void Require(string feature, params MethodBase?[] methods)
    {
        Load();
        foreach (var m in methods)
        {
            if (m == null) continue;
            string key = GameWatch.Describe(m), fp = GameWatch.Fingerprint(m);
            current[key] = fp;
            if (onChecked) { if (!pinned!.TryGetValue(key, out var old) || old != fp) Save(); continue; }
            if (!pinned!.TryGetValue(key, out var was) || was != fp)
            {
                string why = was == null ? "no fingerprint from " + CheckedBuild + " to compare with" : "game code changed since this copy was made";
                Aside.Add($"{feature}: {key} ({why})");
                throw new CopyPinException($"{key}: {why}; the game's own code runs");
            }
        }
    }

    private static void Save()
    {
        try
        {
            var all = new SortedDictionary<string, string>(pinned!, StringComparer.Ordinal);
            foreach (var kv in current) all[kv.Key] = kv.Value;
            all["build"] = CheckedBuild;
            pinned = new Dictionary<string, string>(all);
            var sb = new System.Text.StringBuilder();
            foreach (var kv in all) sb.Append(kv.Value).Append('\t').Append(kv.Key).Append('\n');
            File.WriteAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Copy pins: couldn't write " + FilePath + ": " + e.Message); }
    }
}

/// <summary>
/// v1.0.39 (audit K16, ADR-0077): the same idea for other mods' code. Every method of another mod that a speed-up of
/// ours hooks is fingerprinted; the fingerprints are kept in BigMapPathing_mod_pins.txt (the first time a method is seen,
/// its fingerprint is simply recorded). When a mod update changes one of them, all hooks of that speed-up (the class
/// that holds them) are taken out for the session and the log and the Compatibility tab say which mod changed what.
/// After the player's Claude has re-checked it, "Accept the changed mod code" records the new fingerprints.
/// Timers and logs (profilers) are not watched: a changed method only changes what they time.
/// </summary>
public static class ModPins
{
    public static readonly List<string> Off = new();
    public static int Watched;
    private static Dictionary<string, string>? pins;
    private static readonly Dictionary<string, string> seen = new();
    private static readonly HashSet<System.Type> removed = new();
    private static string FilePath => Path.Combine(GenFilePaths.ConfigFolderPath, "BigMapPathing_mod_pins.txt");

    private static Dictionary<Assembly, string>? modOf;
    private static string? ModName(Assembly a)
    {
        if (modOf == null)
        {
            modOf = new Dictionary<Assembly, string>();
            foreach (var mod in LoadedModManager.RunningMods)
                foreach (var asm in mod.assemblies.loadedAssemblies)
                    modOf[asm] = mod.Name;
        }
        return modOf.TryGetValue(a, out var n) ? n : null;
    }

    private static bool Measuring(System.Type? t) => t == null || t.Name.Contains("Profiler") || t.Name.Contains("Probe") || t.Name == "Stubs"
        || t.Name == "ModCost" || t.Name == "LookupCounter" || t.Name == "Diagnostics" || t.Name == "Hitches" || t.Name == "SlowPathLog";

    /// <summary>Run after our hooks are in (start-up) and again at every game start (late patchers).</summary>
    public static void Check()
    {
        try
        {
            if (pins == null) Load();
            int watched = 0;
            bool changedFile = false;
            var bad = new Dictionary<System.Type, string>();
            foreach (var m in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
            {
                if (m.DeclaringType == null || m.DeclaringType.Assembly == typeof(ModPins).Assembly) continue; // our own code changes with every release
                string? mod = ModName(m.DeclaringType.Assembly);
                if (mod == null) continue; // the game's own code: CopyPins and the game-update watcher
                var info = HarmonyLib.Harmony.GetPatchInfo(m);
                if (info == null) continue;
                var ours = info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
                    .Where(p => p.owner.StartsWith("gabri.bigmappathing") && !Measuring(p.PatchMethod.DeclaringType)).ToList();
                if (ours.Count == 0) continue;
                watched++;
                string key = mod + " | " + GameWatch.Describe(m), fp = GameWatch.Fingerprint(m);
                seen[key] = fp;
                if (!pins!.TryGetValue(key, out var was)) { pins[key] = fp; changedFile = true; continue; }
                if (was == fp) continue;
                foreach (var p in ours) if (p.PatchMethod.DeclaringType != null) bad[p.PatchMethod.DeclaringType] = $"{mod} changed {GameWatch.Describe(m)}";
            }
            Watched = watched;
            if (changedFile) Save();
            foreach (var kv in bad)
            {
                if (!removed.Add(kv.Key)) continue;
                int n = TakeOut(kv.Key);
                string line = $"{kv.Key.Name}: {kv.Value} since it was checked; its {n} hook(s) are out for this session";
                Off.Add(line);
                Log.Warning("[BigMapPathing] Mod update watch: " + line + ". Ask Claude to re-check it, then press \"Accept the changed mod code\" on the Compatibility tab.");
            }
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Mod update watch failed (nothing changed): " + e.Message); }
    }

    /// <summary>Takes every hook whose patch method is in this class out of every method (all Harmony ids of ours).</summary>
    private static int TakeOut(System.Type t)
    {
        int n = 0;
        foreach (var m in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
        {
            var info = HarmonyLib.Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).ToList())
                if (p.PatchMethod.DeclaringType == t && p.owner.StartsWith("gabri.bigmappathing"))
                {
                    try { new HarmonyLib.Harmony(p.owner).Unpatch(m, p.PatchMethod); n++; }
                    catch (Exception e) { Log.Warning($"[BigMapPathing] Mod update watch: couldn't take {t.Name} out of {m.Name}: {e.Message}"); }
                }
        }
        return n;
    }

    public static string Status => Off.Count > 0 ? "off after a mod update: " + string.Join("; ", Off)
        : $"{Watched} methods of other mods watched, none changed since they were checked";

    /// <summary>The player's Claude re-checked the changed code: keep what is installed now as the checked version.
    /// The speed-ups come back at the next start.</summary>
    public static void Accept()
    {
        if (pins == null) Load();
        foreach (var kv in seen) pins![kv.Key] = kv.Value;
        Save();
        Messages.Message("Big Map Pathing: the changed mod code is accepted; those speed-ups come back after a restart.", MessageTypeDefOf.NeutralEvent, false);
    }

    private static void Load()
    {
        pins = new Dictionary<string, string>();
        try
        {
            if (File.Exists(FilePath))
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0) pins[line.Substring(tab + 1)] = line.Substring(0, tab);
                }
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Mod update watch: couldn't read " + FilePath + ": " + e.Message); }
    }

    private static void Save()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in new SortedDictionary<string, string>(pins!, StringComparer.Ordinal)) sb.Append(kv.Value).Append('\t').Append(kv.Key).Append('\n');
            File.WriteAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Mod update watch: couldn't write " + FilePath + ": " + e.Message); }
    }
}
