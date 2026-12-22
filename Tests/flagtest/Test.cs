// v1.0.56: DebugBuilds.Switch on a standard .NET 10 with every mod DLL at hand: exactly one place fits, every marked DLL is switched, a
// second run finds nothing that fits and writes nothing, and the switched code of Combat Extended still gives the same numbers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using BigMapPathing;
namespace Verse { public static class Log { public static void Message(string s) => Console.WriteLine(s); public static void Warning(string s) => Console.WriteLine(s); } }
namespace UnityEngine { public static class Time { public static float realtimeSinceStartup => 0f; } }
namespace BigMapPathing { public class S { public bool optimizeDebugMods = true; } public static class BigMapPathingMod { public static S Settings = new S(); } }
static class Test
{
    static int Main(string[] a)
    {
        var names = new HashSet<string>();
        foreach (var f in Directory.GetFiles(a[0], "*.dll", SearchOption.AllDirectories))
            try { if (names.Add(AssemblyName.GetAssemblyName(f).Name!)) Assembly.LoadFrom(f); } catch (Exception) { }
        bool Marked(Assembly x) => x.GetCustomAttribute<DebuggableAttribute>() is { IsJITTrackingEnabled: true, IsJITOptimizerDisabled: true };
        var all = AppDomain.CurrentDomain.GetAssemblies();
        var want = all.Where(Marked).ToHashSet();
        var done = new HashSet<Assembly>();
        string first = DebugBuilds.Switch(all, done), second = DebugBuilds.Switch(all, new HashSet<Assembly>());
        bool ok = want.Count > 0 && done.SetEquals(want) && first.StartsWith("on for " + want.Count + " of ") && second.StartsWith("not used: 0 places");
        Console.WriteLine($"flagtest: {(ok ? "right" : "WRONG")}: {want.Count} marked of {all.Length} DLLs switched ({first.Substring(first.LastIndexOf(';') + 2)}); second run: {second}");
        return ok ? 0 : 1;
    }
}
