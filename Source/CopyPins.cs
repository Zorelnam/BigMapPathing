using System;
using System.Collections.Generic;
using System.IO;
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
