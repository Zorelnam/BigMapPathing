using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.56 (ADR-0085): lets .NET optimize mods that were published as Debug builds. A DLL made with "Debug" carries a
/// mark (DebuggableAttribute, optimizer off). RimWorld 1.7's runtime obeys it: every method of that DLL is compiled
/// without the optimizer and never improved later. In the player's list 16 mods have the mark, Combat Extended and
/// Project RimFactory among them; the same Combat Extended code runs about 1.5-6 times faster with the optimizer on, with
/// the same results (Tools/experiments/debugflag, spec/findings.md 2026-12-22).
///
/// The runtime copies the mark into a flags word it keeps for each loaded DLL ("may optimize", bit 0x800) and reads that
/// word whenever it compiles a method. This sets the bit for the marked DLLs, once, in our mod's constructor, before
/// nearly all of their code is compiled. No file, no save and no mod's code is changed. Methods compiled earlier stay as
/// they are.
///
/// There is no list of mods: the mark itself is what is looked for, at every start and in every DLL, so a mod added later or
/// published wrongly by an update is recognised by itself, and one whose author fixes it is left alone. A DLL that a mod
/// loads by itself later on is caught by the runtime's own "DLL loaded" event (v1.0.57).
///
/// Where the word is depends on the runtime's version, so it is found, not assumed: the only place where the bit agrees
/// with the mark for every DLL loaded, marked and unmarked. If there isn't exactly one such place, nothing is written.
/// </summary>
public static class DebugBuilds
{
    private const int MayOptimize = 0x800;
    private const int ScanFrom = 8, ScanTo = 0x200, MinDlls = 20; // the runtime's record of a DLL is over 0x2E0 bytes on 1.7.5041 (the word is at 0xD8)
    public static string Status { get; private set; } = "not run";
    /// <summary>The DLLs that got the bit (EngineCheck looks at how their methods were compiled). Replaced as a whole when one comes later.</summary>
    public static HashSet<Assembly> Switched { get; private set; } = new();
    private static readonly object gate = new();

    public static void Apply()
    {
        if (!BigMapPathingMod.Settings.optimizeDebugMods) { Status = "off"; return; }
        Run();
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) => Later(e.LoadedAssembly);
    }

    private static void Run()
    {
        lock (gate)
            try
            {
                var done = new HashSet<Assembly>(Switched);
                string result = Switch(AppDomain.CurrentDomain.GetAssemblies(), done);
                Status = Switched.Count == 0 || done.Count > Switched.Count ? result : Status + "; a DLL loaded later: " + result;
                Switched = done;
                Log.Message("[BigMapPathing] Optimizer for mods published as Debug builds: " + Status);
            }
            catch (Exception e) { Status = "not used: " + e.Message; Log.Warning("[BigMapPathing] Optimizer for mods published as Debug builds: " + e); }
    }

    // Any thread. The whole comparison runs again, so a late DLL gets the same checks.
    private static void Later(Assembly a)
    {
        try { if (!a.IsDynamic && Marked(a) && !Switched.Contains(a)) Run(); }
        catch { } // bugcheck: ok R3 an error here would look like the DLL failing to load
    }

    private static HashSet<Assembly>? shownFor;
    private static string shown = "";

    /// <summary>For the settings page: the recognised mods by name.</summary>
    public static string Found
    {
        get
        {
            var now = Switched;
            if (ReferenceEquals(shownFor, now)) return shown;
            shownFor = now;
            var names = LoadedModManager.RunningMods.Where(m => m.assemblies.loadedAssemblies.Any(now.Contains)).Select(m => m.Name).ToList();
            return shown = names.Count == 0 ? "None of your mods needs it at the moment." : $"Recognised at this start and switched on ({names.Count}): {string.Join(", ", names)}.";
        }
    }

    /// <summary>The mark, read the way the runtime reads it: both "tracking" and "optimizer disabled" set.</summary>
    private static bool Marked(Assembly a) => a.GetCustomAttribute<DebuggableAttribute>() is { IsJITTrackingEnabled: true, IsJITOptimizerDisabled: true };

    private static ref int Word(nint record, int offset) => ref Unsafe.AddByteOffset(ref Unsafe.NullRef<int>(), record + offset);

    /// <summary>Finds the flags word and sets the bit for the marked DLLs that aren't in "done" yet; returns what happened.</summary>
    public static string Switch(Assembly[] loaded, HashSet<Assembly> done)
    {
        Type runtimeModule = typeof(object).Module.GetType();
        var record = runtimeModule.GetField("m_pData", BindingFlags.NonPublic | BindingFlags.Instance);
        if (record == null) return "not used: this runtime keeps its records differently";
        var dlls = new List<(Assembly dll, nint at, bool off)>(); // off = the runtime doesn't optimize it
        foreach (var a in loaded)
        {
            if (a.IsDynamic || a.IsCollectible || a.ManifestModule.GetType() != runtimeModule) continue;
            if (record.GetValue(a.ManifestModule) is not IntPtr p || p == IntPtr.Zero) continue;
            try { dlls.Add((a, p, Marked(a) && !done.Contains(a))); } catch { } // bugcheck: ok R3 a DLL whose marks can't be read is left out of the comparison
        }
        var off = dlls.Where(d => d.off).ToList();
        if (off.Count == 0) return "nothing to do, no loaded mod is a Debug build";
        if (dlls.Count - off.Count < MinDlls) return $"not used: only {dlls.Count} DLLs to compare";
        int place = -1, places = 0;
        for (int o = ScanFrom; o < ScanTo; o += 4)
        {
            bool fits = true;
            foreach (var d in dlls)
                if ((Volatile.Read(ref Word(d.at, o)) & MayOptimize) != 0 == d.off) { fits = false; break; }
            if (fits) { place = o; places++; }
        }
        if (places != 1) return $"not used: {places} places fit in this runtime's records of {dlls.Count} DLLs, one was expected";
        foreach (var d in off)
        {
            Interlocked.Or(ref Word(d.at, place), MayOptimize); // atomic: the runtime sets other bits of this word from its own threads
            done.Add(d.dll);
        }
        return $"on for {done.Count} of {dlls.Count} DLLs ({string.Join(", ", done.Select(d => d.GetName().Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))}); flags found at 0x{place:X}";
    }
}
