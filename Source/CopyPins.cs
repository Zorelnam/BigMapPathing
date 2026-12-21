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
    // v1.0.42: a new file. v1.0.39-v1.0.41 wrote fingerprints at start-up and compared them at game start, and the
    // member names inside a mod's code don't always resolve the same way at both moments, so every hooked Combat
    // Extended method looked "changed" and its speed-ups were taken out. The old file is ignored.
    private static string FilePath => Path.Combine(GenFilePaths.ConfigFolderPath, "BigMapPathing_mod_pins2.txt");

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

    // Only the speed-ups' own hook classes count. Timers are generated stub classes in another assembly, or profiler
    // and log classes of ours: a changed method only changes what they measure. (v1.0.41 counted the stubs: hundreds of
    // timer hooks were taken out one by one while a game loaded, which looked like a hang at "spawning items".)
    private static bool SpeedUp(System.Type? t) => t != null && t.Assembly == typeof(ModPins).Assembly
        && !(t.Name.Contains("Profiler") || t.Name.Contains("Probe") || t.Name.StartsWith("Stub") || t.Name == "ModCost"
             || t.Name == "LookupCounter" || t.Name == "Diagnostics" || t.Name == "Hitches" || t.Name == "SlowPathLog");

    /// <summary>A fingerprint that doesn't depend on when it is taken: the opcodes, constants, strings and branch
    /// offsets of the method's code, without resolving the members it refers to (which needs other assemblies and
    /// didn't give the same names at start-up and at game start). A real code change almost always changes these.</summary>
    private static string Shape(MethodBase m) => Shape(m, out _);

    private static string Shape(MethodBase m, out string text)
    {
        byte[]? il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { il = null; }
        if (il == null) { text = "no-body"; return "no-body"; }
        var sb = new System.Text.StringBuilder(il.Length * 3);
        Module mod = m.Module;
        int i = 0;
        while (i < il.Length)
        {
            short code = il[i++];
            if (code == 0xFE && i < il.Length) code = (short)(0xFE00 | il[i++]);
            if (!Ops.TryGetValue(code, out var op)) { sb.Append('?').Append(code).Append('\n'); continue; }
            sb.Append(op.Name);
            switch (op.OperandType)
            {
                case System.Reflection.Emit.OperandType.InlineNone: break;
                case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                case System.Reflection.Emit.OperandType.ShortInlineI:
                case System.Reflection.Emit.OperandType.ShortInlineVar: sb.Append(' ').Append(il[i]); i += 1; break;
                case System.Reflection.Emit.OperandType.InlineVar: sb.Append(' ').Append(BitConverter.ToInt16(il, i)); i += 2; break;
                case System.Reflection.Emit.OperandType.InlineI:
                case System.Reflection.Emit.OperandType.InlineBrTarget:
                case System.Reflection.Emit.OperandType.ShortInlineR: sb.Append(' ').Append(BitConverter.ToInt32(il, i)); i += 4; break;
                case System.Reflection.Emit.OperandType.InlineI8:
                case System.Reflection.Emit.OperandType.InlineR: sb.Append(' ').Append(BitConverter.ToInt64(il, i)); i += 8; break;
                case System.Reflection.Emit.OperandType.InlineSwitch:
                {
                    int n = BitConverter.ToInt32(il, i); i += 4;
                    for (int k = 0; k < n; k++) { sb.Append(' ').Append(BitConverter.ToInt32(il, i)); i += 4; }
                    break;
                }
                case System.Reflection.Emit.OperandType.InlineString:
                {
                    int tok = BitConverter.ToInt32(il, i); i += 4;
                    string str; try { str = mod.ResolveString(tok); } catch { str = "?"; }
                    sb.Append(" \"").Append(str).Append('"');
                    break;
                }
                default: i += 4; break; // a member, type or signature: left out on purpose
            }
            sb.Append('\n');
        }
        text = sb.ToString();
        ulong h = 14695981039346656037UL;
        foreach (char ch in text) { h ^= ch; h *= 1099511628211UL; }
        return h.ToString("x16");
    }

    private static Dictionary<short, System.Reflection.Emit.OpCode>? ops;
    private static Dictionary<short, System.Reflection.Emit.OpCode> Ops => ops ??= typeof(System.Reflection.Emit.OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => f.GetValue(null)).OfType<System.Reflection.Emit.OpCode>()
        .GroupBy(o => o.Value).ToDictionary(g => g.Key, g => g.First());

    /// <summary>Run once every hook is in, at game start (always the same moment).</summary>
    public static void Check()
    {
        try
        {
            if (pins == null) Load();
            int watched = 0;
            bool changedFile = false;
            var bad = new Dictionary<System.Type, string>();
            var dump = new System.Text.StringBuilder();
            foreach (var m in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
            {
                if (m.DeclaringType == null || m.DeclaringType.Assembly == typeof(ModPins).Assembly) continue; // our own code changes with every release
                string? mod = ModName(m.DeclaringType.Assembly);
                if (mod == null) continue; // the game's own code: CopyPins and the game-update watcher
                var info = HarmonyLib.Harmony.GetPatchInfo(m);
                if (info == null) continue;
                var ours = info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
                    .Where(p => p.owner.StartsWith("gabri.bigmappathing") && SpeedUp(p.PatchMethod.DeclaringType)).ToList();
                if (ours.Count == 0) continue;
                watched++;
                string key = mod + " | " + GameWatch.Describe(m), fp = Shape(m, out string text);
                seen[key] = fp;
                string? asmLoc = null; try { asmLoc = m.DeclaringType.Assembly.Location; } catch { }
                dump.Append("=== ").Append(key).Append(" | ").Append(fp).Append(" | mvid ").Append(m.Module.ModuleVersionId)
                    .Append(" | ").Append(asmLoc ?? "?").Append('\n').Append(text).Append('\n');
                if (!pins!.TryGetValue(key, out var was)) { pins[key] = fp; changedFile = true; continue; }
                if (was == fp) continue;
                foreach (var p in ours)
                    if (!removed.Contains(p.PatchMethod.DeclaringType!) && !bad.ContainsKey(p.PatchMethod.DeclaringType!))
                        bad[p.PatchMethod.DeclaringType!] = $"{mod} changed {GameWatch.Describe(m)}";
            }
            Watched = watched;
            if (changedFile) Save();
            WriteDump(dump.ToString());
            if (bad.Count == 0) return;
            // v1.0.44: report only. v1.0.42's fingerprints still came out different between a test-day session and normal
            // play for Combat Extended, whose file hadn't changed, and took its speed-ups out. Until the cause is found
            // (the code listings written next to the record file are compared between two starts), nothing is taken out.
            var lines = bad.Select(kv => $"{kv.Key.Name}: {kv.Value}").ToList();
            Off.AddRange(lines);
            Log.Warning("[BigMapPathing] Mod update watch (report only, nothing switched off): the code these speed-ups rely on looks different from the checked version: "
                + string.Join("; ", lines) + ". Tell Claude; the listings are in BigMapPathing_mod_pins_now.txt and _prev.txt in the Config folder.");
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Mod update watch failed (nothing changed): " + e.Message); }
    }

    /// <summary>Takes every hook of ours whose patch method is in one of these classes out, in one pass.</summary>
    private static Dictionary<System.Type, int> TakeOut(HashSet<System.Type> types)
    {
        var n = new Dictionary<System.Type, int>();
        foreach (var m in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
        {
            var info = HarmonyLib.Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).ToList())
            {
                var t = p.PatchMethod.DeclaringType;
                if (t == null || !types.Contains(t) || !p.owner.StartsWith("gabri.bigmappathing")) continue;
                try { new HarmonyLib.Harmony(p.owner).Unpatch(m, p.PatchMethod); n[t] = (n.TryGetValue(t, out int k) ? k : 0) + 1; }
                catch (Exception e) { Log.Warning($"[BigMapPathing] Mod update watch: couldn't take {t.Name} out of {m.Name}: {e.Message}"); }
            }
        }
        return n;
    }

    public static string Status => Off.Count > 0 ? "looks changed (report only, nothing switched off): " + string.Join("; ", Off)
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

    private static void WriteDump(string text)
    {
        try
        {
            string now = Path.Combine(GenFilePaths.ConfigFolderPath, "BigMapPathing_mod_pins_now.txt");
            string prev = Path.Combine(GenFilePaths.ConfigFolderPath, "BigMapPathing_mod_pins_prev.txt");
            if (File.Exists(now)) File.Copy(now, prev, true);
            File.WriteAllText(now, text);
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Mod update watch: couldn't write the code listings: " + e.Message); }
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
