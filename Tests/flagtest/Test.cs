// v1.0.56/57: the real DebugBuilds code on a standard .NET 10 with every mod DLL at hand, one marked DLL held back. Exactly one place fits and
// every marked DLL is switched; the one held back is recognised by itself when it is loaded later; an ordinary DLL loaded later changes nothing.
// Then .NET's own events say how it compiled methods of switched DLLs: none without the optimizer. A run that knows nothing of the first one
// finds no place that fits and writes nothing. Args: folder with the mods, the game's DLL folder, a mod folder to leave out (spec/rules.md).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using BigMapPathing;
namespace Verse
{
    public static class Log { public static void Message(string s) => Console.WriteLine(s); public static void Warning(string s) => Console.WriteLine(s); }
    public class ModAssemblyHandler { public List<Assembly> loadedAssemblies = new(); }
    public class ModContentPack { public string Name = ""; public ModAssemblyHandler assemblies = new(); }
    public static class LoadedModManager { public static List<ModContentPack> RunningMods = new(); }
}
namespace BigMapPathing { public class S { public bool optimizeDebugMods = true; } public static class BigMapPathingMod { public static S Settings = new S(); } }

sealed class JitLog : EventListener
{
    public static readonly ConcurrentDictionary<string, int> Level = new(); // method token + DLL id -> 1 = without the optimizer
    protected override void OnEventSourceCreated(EventSource s) { if (s.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(s, EventLevel.Verbose, (EventKeywords)0x10); }
    protected override void OnEventWritten(EventWrittenEventArgs e) { if (e.EventName!.StartsWith("MethodLoadVerbose")) Level[$"{e.Payload![6]}::{e.Payload[7]}"] = (int)((Convert.ToUInt32(e.Payload[5]) >> 7) & 7); }
}

static class Test
{
    static bool Marked(Assembly x) => x.GetCustomAttribute<DebuggableAttribute>() is { IsJITTrackingEnabled: true, IsJITOptimizerDisabled: true };

    // compiles up to 60 methods of a DLL and returns their names as the runtime reports them
    static List<string> Compile(Assembly a)
    {
        Type?[] types; try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; }
        var names = new List<string>();
        foreach (var t in types.Where(t => t != null && !t.ContainsGenericParameters))
        {
            MethodInfo[] all; try { all = t!.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); } catch (Exception) { continue; }
            foreach (var m in all)
            {
                try
                {
                    if (m.IsAbstract || m.IsGenericMethodDefinition || m.GetMethodBody() == null) continue;
                    RuntimeHelpers.PrepareMethod(m.MethodHandle);
                    names.Add($"{t!.FullName}::{m.Name}");
                }
                catch (Exception) { } // needs a DLL that isn't here
                if (names.Count == 60) return names;
            }
        }
        return names;
    }

    static int Main(string[] a)
    {
        const string Late = "CombatExtended", LateOrdinary = "0Harmony";
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => { string f = Path.Combine(a[1], new AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null; };
        var files = new Dictionary<string, string>();
        foreach (var d in Directory.GetDirectories(a[0])) if (Path.GetFileName(d) != a[2]) foreach (var f in Directory.GetFiles(d, "*.dll", SearchOption.AllDirectories)) try { files.TryAdd(AssemblyName.GetAssemblyName(f).Name!, f); } catch (Exception) { }
        foreach (var f in files) if (f.Key != Late && f.Key != LateOrdinary) try { Assembly.LoadFrom(f.Value); } catch (Exception) { }
        var all = AppDomain.CurrentDomain.GetAssemblies();
        var want = all.Where(Marked).ToHashSet();
        Type?[] before; var early = want.First(x => x.GetName().Name == "OgreStack"); try { before = early.GetTypes(); } catch (ReflectionTypeLoadException e) { before = e.Types; } // as in the game: types already loaded
        DebugBuilds.Apply();
        string first = DebugBuilds.Status;
        bool ok = want.Count > 0 && DebugBuilds.Switched.SetEquals(want) && first.StartsWith("on for " + want.Count + " of ");

        var ordinary = Assembly.LoadFrom(files[LateOrdinary]);
        ok &= !Marked(ordinary) && DebugBuilds.Switched.Count == want.Count && DebugBuilds.Status == first;
        var late = Assembly.LoadFrom(files[Late]);
        ok &= Marked(late) && DebugBuilds.Switched.Contains(late) && DebugBuilds.Switched.Count == want.Count + 1 && DebugBuilds.Status.StartsWith("on for " + (want.Count + 1) + " of ") && DebugBuilds.Status.Contains(Late);
        Verse.LoadedModManager.RunningMods.Add(new Verse.ModContentPack { Name = "Combat Extended", assemblies = new Verse.ModAssemblyHandler { loadedAssemblies = { late } } });
        Verse.LoadedModManager.RunningMods.Add(new Verse.ModContentPack { Name = "Harmony", assemblies = new Verse.ModAssemblyHandler { loadedAssemblies = { ordinary } } });
        ok &= DebugBuilds.Found == "Recognised at this start and switched on (1): Combat Extended.";

        using var log = new JitLog();
        Thread.Sleep(300);
        var names = Compile(early).Concat(Compile(late)).ToList();
        for (int i = 0; i < 40 && names.Count(JitLog.Level.ContainsKey) < names.Count * 0.9; i++) Thread.Sleep(100);
        int seen = names.Count(JitLog.Level.ContainsKey), slow = names.Count(n => JitLog.Level.TryGetValue(n, out int l) && l == 1);
        ok &= seen > 50 && slow == 0;

        string blind = DebugBuilds.Switch(AppDomain.CurrentDomain.GetAssemblies(), new HashSet<Assembly>());
        ok &= blind.StartsWith("not used: 0 places");
        Console.WriteLine($"flagtest: {(ok ? "right" : "WRONG")}: {want.Count} marked of {all.Length} DLLs switched, the one loaded later too ({DebugBuilds.Status.Substring(DebugBuilds.Status.LastIndexOf(';') + 2)}); {seen} of their methods seen compiled, {slow} without the optimizer; blind run: {blind.Substring(0, 24)}");
        return ok ? 0 : 1;
    }
}
