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
public static class GameWatch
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

            if (format != "2") { oldGame = null; oldMod = null; oldHashes.Clear(); oldChanged.Clear(); } // v1.0.30: old names, start fresh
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
                    if (oldHashes.TryGetValue(kv.Key, out string? before) && before != kv.Value && !Changed.Contains(kv.Key))
                        Changed.Add(kv.Key);
            }

            // v1.0.30 (audit G2): methods not patched on this launch (options off) keep their last fingerprint
            if (!gameChanged) foreach (var kv in oldHashes) if (!hashes.ContainsKey(kv.Key)) hashes[kv.Key] = kv.Value;
            var sb = new StringBuilder();
            sb.Append("format\t2\n");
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

    // v1.0.30 (audit G1): Type.FullName of a generic type carries its arguments' assembly versions, and the game's
    // assembly version changes with every build (1.7.9846.31964 in 1.7.5041), so the same code got a new fingerprint and
    // methods on generic types (ThingOwner<Thing>.Remove) a new key. Names are now written without assembly details.
    public static string TypeName(Type? t)
    {
        if (t == null) return "?";
        if (t.IsByRef) return TypeName(t.GetElementType()) + "&";
        if (t.IsPointer) return TypeName(t.GetElementType()) + "*";
        if (t.IsArray) return TypeName(t.GetElementType()) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        if (t.IsGenericParameter) return t.Name;
        string name = t.IsNested ? TypeName(t.DeclaringType) + "+" + t.Name : (t.Namespace != null ? t.Namespace + "." : "") + t.Name;
        if (!t.IsGenericType || t.IsGenericTypeDefinition) return name;
        return name + "[" + string.Join(",", t.GetGenericArguments().Select(TypeName)) + "]";
    }

    public static string Describe(MethodBase m)
    {
        string ps = string.Join(",", m.GetParameters().Select(p => TypeName(p.ParameterType)));
        return $"{TypeName(m.DeclaringType)}::{m.Name}({ps})";
    }

    // ---------------- IL fingerprint ----------------
    private static Dictionary<short, OpCode>? ops;

    private static Dictionary<short, OpCode> Ops => ops ??= typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => f.GetValue(null)).OfType<OpCode>().GroupBy(o => o.Value).ToDictionary(g => g.Key, g => g.First());

    /// <summary>Hash of the method's IL with every token replaced by the name of what it refers to.</summary>
    public static string Fingerprint(MethodBase m)
    {
        byte[]? il;
        try { il = m.GetMethodBody()?.GetILAsByteArray(); } catch { il = null; }
        if (il == null) return "no-body";
        var sb = new StringBuilder(il.Length * 4);
        Module mod = m.Module;
        Type[]? targs = null, margs = null;
        try { if (m.DeclaringType != null && m.DeclaringType.IsGenericType) targs = m.DeclaringType.GetGenericArguments(); } catch { }
        try { if (m.IsGenericMethod) margs = m.GetGenericArguments(); } catch { }
        var table = Ops;
        int i = 0;
        while (i < il.Length)
        {
            short code = il[i++];
            if (code == 0xFE && i < il.Length) code = (short)(0xFE00 | il[i++]);
            if (!table.TryGetValue(code, out OpCode op)) { sb.Append('?').Append(code); continue; }
            sb.Append(op.Name);
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    sb.Append(' ').Append(il[i]); i += 1; break;
                case OperandType.InlineVar:
                    sb.Append(' ').Append(BitConverter.ToInt16(il, i)); i += 2; break;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.ShortInlineR:
                    sb.Append(' ').Append(BitConverter.ToInt32(il, i)); i += 4; break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    sb.Append(' ').Append(BitConverter.ToInt64(il, i)); i += 8; break;
                case OperandType.InlineSwitch:
                {
                    int n = BitConverter.ToInt32(il, i); i += 4;
                    for (int k = 0; k < n; k++) { sb.Append(' ').Append(BitConverter.ToInt32(il, i)); i += 4; }
                    break;
                }
                case OperandType.InlineString:
                {
                    int tok = BitConverter.ToInt32(il, i); i += 4;
                    string s; try { s = mod.ResolveString(tok); } catch { s = "?str"; }
                    sb.Append(" \"").Append(s).Append('"');
                    break;
                }
                case OperandType.InlineSig:
                    sb.Append(" sig"); i += 4; break;
                default: // InlineField, InlineMethod, InlineTok, InlineType
                {
                    int tok = BitConverter.ToInt32(il, i); i += 4;
                    string s;
                    try
                    {
                        MemberInfo? mi = mod.ResolveMember(tok, targs, margs);
                        s = mi == null ? "?" : mi is Type t ? TypeName(t) : $"{TypeName(mi.DeclaringType)}::{mi.Name}";
                        if (mi is MethodBase mb) s += "(" + string.Join(",", mb.GetParameters().Select(p => TypeName(p.ParameterType))) + ")";
                    }
                    catch { s = "?tok"; }
                    sb.Append(' ').Append(s);
                    break;
                }
            }
            sb.Append('\n');
        }
        // 64-bit FNV-1a over the normalized text (no extra assemblies needed).
        ulong h = 14695981039346656037UL;
        foreach (char ch in sb.ToString()) { h ^= ch; h *= 1099511628211UL; }
        return h.ToString("x16");
    }
}
