using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.36 game update watcher. Every game method this mod patches was checked against one game version.
/// This keeps a fingerprint of each of those methods (their code, with references written out by name so
/// a rebuild of the game that doesn't change the method gives the same fingerprint). When the game
/// version changes, the fingerprints are compared and any method that changed is reported in the log and
/// in the settings, until a new version of this mod is installed.
/// Cost: reading one small file at startup. Fingerprints are only computed when the game or mod version
/// changed (a few hundred methods, well under a second).
/// </summary>
public static partial class GameWatch
{
    public static string Status = "not checked";
    public static readonly List<string> Changed = new();

    private static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "gamewatch.txt");

    public static void Run(Harmony h, string modVersion)
    {
        if (!BigMapPathingMod.Settings.watchGameUpdates) { Status = "off"; return; }
        try
        {
            string game = VersionControl.CurrentVersionStringWithRev;
            string? oldGame = null, oldMod = null;
            var oldHashes = new Dictionary<string, string>();
            var oldChanged = new List<string>();
            string? format = null;
            if (File.Exists(FilePath))
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int tab = line.IndexOf('\t');
                    if (tab < 0) continue;
                    string k = line.Substring(0, tab), v = line.Substring(tab + 1);
                    if (k == "format") format = v;
                    else if (k == "game") oldGame = v;
                    else if (k == "mod") oldMod = v;
                    else if (k == "changed") oldChanged.Add(v);
                    else oldHashes[v] = k;
                }
            }

            if (format != "3") { oldGame = null; oldMod = null; oldHashes.Clear(); oldChanged.Clear(); } // v1.0.45: other fingerprints, start fresh
            if (oldGame == game && oldMod == modVersion)
            {
                Changed.AddRange(oldChanged);
                Status = Changed.Count == 0
                    ? $"game {game}: no patched method changed since it was checked"
                    : $"game {game}: {Changed.Count} patched methods changed after a game update (see the log)";
                if (Changed.Count > 0) Warn(game);
                return;
            }

            var hashes = new Dictionary<string, string>();
            // every method any part of this mod patches (also the parts installed after startup), not only the main id's
            foreach (MethodBase m in Harmony.GetAllPatchedMethods().Where(x => Harmony.GetPatchInfo(x)?.Owners.Any(o => o.StartsWith("gabri.bigmappathing")) == true))
            {
                string name = Describe(m);
                if (!hashes.ContainsKey(name)) hashes[name] = Fingerprint(m);
            }

            bool gameChanged = oldGame != null && oldGame != game;
            bool sameMod = oldMod == modVersion;
            // Warnings carry over while the mod version stays the same. A new mod version was checked against a
            // current game, so it starts from a fresh baseline instead of being compared with the old one.
            if (sameMod) Changed.AddRange(oldChanged);
            if (gameChanged && sameMod)
            {
                foreach (var kv in hashes)
                    if (oldHashes.TryGetValue(kv.Key, out string? before) && before != kv.Value && kv.Value != Unreadable && !Changed.Contains(kv.Key))
                        Changed.Add(kv.Key);
            }

            // v1.0.30 (audit G2): methods not patched on this launch (options off) keep their last fingerprint
            if (!gameChanged) foreach (var kv in oldHashes) if (!hashes.ContainsKey(kv.Key)) hashes[kv.Key] = kv.Value;
            var sb = new StringBuilder();
            sb.Append("format\t3\n");
            sb.Append("game\t").Append(game).Append('\n');
            sb.Append("mod\t").Append(modVersion).Append('\n');
            foreach (string c in Changed) sb.Append("changed\t").Append(c).Append('\n');
            foreach (var kv in hashes.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append(kv.Value).Append('\t').Append(kv.Key).Append('\n');
            Stats.CreateDir();
            File.WriteAllText(FilePath, sb.ToString());

            if (oldGame == null || !sameMod) Status = $"game {game}: fingerprints of {hashes.Count} patched methods recorded for v{modVersion}";
            else if (Changed.Count == 0) Status = gameChanged
                ? $"game updated {oldGame} -> {game}: none of the {hashes.Count} patched methods changed"
                : $"game {game}: {hashes.Count} patched methods recorded for this mod version";
            else Status = $"game {game}: {Changed.Count} patched methods changed after a game update (see the log)";
            if ((gameChanged && sameMod) || Changed.Count > 0) Log.Message("[BigMapPathing] Game update watcher: " + Status);
            if (Changed.Count > 0) Warn(game);
        }
        catch (Exception e)
        {
            Status = "failed: " + e.Message;
            Log.Warning("[BigMapPathing] Game update watcher failed (nothing else affected): " + e.Message);
        }
    }

    private static void Warn(string game) =>
        Log.Warning($"[BigMapPathing] Game update watcher: the game ({game}) changed {Changed.Count} methods this mod patches. " +
                    "The mod keeps working, but these optimizations were checked against the old code: " + string.Join(", ", Changed) +
                    ". If anything looks wrong, turn off the related option and report it.");
}
