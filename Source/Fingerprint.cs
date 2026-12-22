using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace BigMapPathing;

/// <summary>Names and fingerprints of methods, used by the game-update watcher, the copied-code check (CopyPins) and the
/// mod update watch (ModPins). Its own file so Tests/fingertest can run it without the game.</summary>
public static partial class GameWatch
{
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

    // ---------------- fingerprint ----------------
    public const string Unreadable = "unreadable";

    /// <summary>Hash of the method's own code: opcodes, constants, strings, jump targets and the names of what it uses.
    /// v1.0.45: read through Harmony. On Waylith patches are written into the method itself, so .NET's GetMethodBody
    /// returns the code with every mod's patches (and our own timers) in it; the same method then looked different
    /// whenever a patch or a profiler was added. Harmony asks the runtime for the code without them.</summary>
    public static string Fingerprint(MethodBase m) => Fingerprint(m, out _);

    public static string Fingerprint(MethodBase m, out string text)
    {
        List<CodeInstruction> code;
        try { code = PatchProcessor.GetOriginalInstructions(m); }
        catch (Exception e) { text = Unreadable + ": " + e.Message; return Unreadable; }
        if (code == null || code.Count == 0) { text = Unreadable; return Unreadable; }
        var at = new Dictionary<Label, int>();
        for (int i = 0; i < code.Count; i++) foreach (var l in code[i].labels) at[l] = i;
        string Target(Label l) => at.TryGetValue(l, out int i) ? "@" + i : "@?";
        var sb = new StringBuilder(code.Count * 24);
        foreach (var c in code)
        {
            foreach (var b in c.blocks) sb.Append(b.blockType).Append(' ').Append(b.catchType == null ? "" : TypeName(b.catchType)).Append('\n');
            sb.Append(c.opcode.Name);
            switch (c.operand)
            {
                case null: break;
                case Label l: sb.Append(' ').Append(Target(l)); break;
                case Label[] ls: foreach (var l in ls) sb.Append(' ').Append(Target(l)); break;
                case LocalVariableInfo v: sb.Append(" local ").Append(v.LocalIndex); break;
                case string str: sb.Append(" \"").Append(str).Append('"'); break;
                case Type t: sb.Append(' ').Append(TypeName(t)); break;
                case MethodBase mb: sb.Append(' ').Append(Describe(mb)); break;
                case MemberInfo mi: sb.Append(' ').Append(TypeName(mi.DeclaringType)).Append("::").Append(mi.Name); break;
                case IFormattable n: sb.Append(' ').Append(n.ToString(null, System.Globalization.CultureInfo.InvariantCulture)); break;
                default: sb.Append(" ?"); break; // a call signature
            }
            sb.Append('\n');
        }
        text = sb.ToString();
        ulong h = 14695981039346656037UL; // 64-bit FNV-1a
        foreach (char ch in text) { h ^= ch; h *= 1099511628211UL; }
        return h.ToString("x16");
    }
}
