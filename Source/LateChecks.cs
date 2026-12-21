using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.94.4. Our "does another mod change this code?" checks first run when the game finishes loading mods
/// (LongEventHandler.ExecuteWhenFinished, queued from our mod's constructor). Mods that patch from a
/// [StaticConstructorOnStartup] class (As Above So Below II does) patch after that: the game queues those classes
/// later in the same load. So every check that can safely run twice is registered here and runs again when the
/// first game starts (Game.FinalizeInit), when every mod has patched. A check only ever turns a speed-up off
/// (stands aside), never back on.
/// </summary>
public static class LateChecks
{
    private static readonly List<(string name, Action check)> checks = new();
    private static bool done;

    public static void Add(string name, Action check) => checks.Add((name, check));

    /// <summary>v1.0.23 (audit A6): runs before the first map generation of the session (a new game makes its map
    /// before Game.FinalizeInit) and again at every Game.FinalizeInit, so mods that patch later in the session are
    /// seen at the next load too. Main thread. Checks only ever turn speed-ups off.</summary>
    public static void BeforeMapGen() { if (!done) Run(); }

    public static void Run()
    {
        done = true;
        foreach (var (name, check) in checks)
        {
            try { check(); }
            catch (Exception e) { Log.Warning($"[BigMapPathing] Late check \"{name}\" failed (that speed-up unchanged): {e.Message}"); }
        }
        ModPins.Check(); // v1.0.39 (audit K16): after every late hook is in
    }

    /// <summary>Other mods' Harmony ids with any patch (prefix, postfix, finalizer, transpiler) on these methods.</summary>
    public static List<string> Others(params MethodBase?[] methods) =>
        methods.Where(m => m != null).Select(m => Harmony.GetPatchInfo(m!)).Where(i => i != null)
            .SelectMany(i => i!.Owners).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();

    /// <summary>v0.99.8: like Others, but a prefix that returns nothing (so it can't skip the method) is not counted:
    /// it can only change what the method is asked, not how it works. Postfixes, transpilers, finalizers and prefixes
    /// that can skip still count.</summary>
    public static List<string> OthersBeyondInputPrefixes(MethodBase? m)
    {
        var res = new List<string>();
        if (m == null) return res;
        var info = Harmony.GetPatchInfo(m);
        if (info == null) return res;
        foreach (var p in info.Prefixes)
            if (!p.owner.StartsWith("gabri.bigmappathing") && p.PatchMethod.ReturnType != typeof(void)) res.Add(p.owner);
        foreach (var p in info.Postfixes.Concat(info.Transpilers).Concat(info.Finalizers))
            if (!p.owner.StartsWith("gabri.bigmappathing")) res.Add(p.owner);
        return res.Distinct().ToList();
    }

    /// <summary>The compiler-made helpers of a method (its local functions and lambdas), in its type and nested types.</summary>
    public static List<MethodBase> HelpersOf(Type type, string methodName)
    {
        var res = new List<MethodBase>();
        string tag = "<" + methodName + ">";
        foreach (var m in type.GetMethods(AccessTools.allDeclared))
            if (m.Name.Contains(tag)) res.Add(m);
        foreach (var nested in type.GetNestedTypes(AccessTools.all))
            foreach (var m in nested.GetMethods(AccessTools.allDeclared))
                if (m.Name.Contains(tag)) res.Add(m);
        return res;
    }
}
