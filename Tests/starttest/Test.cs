// v1.0.58: the built mod's whole start-up on the real game, engine and Combat Extended DLLs, without a running game: every patch with the
// Maximum speed preset, then every profiler the test day uses. Fails on any error or warning in the log and on any timer that isn't found.
// Args: folders to load DLLs from (the game's last).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using BigMapPathing;
using HarmonyLib;
using Verse;
using Patches = BigMapPathing.Patches;

static class Program
{
    static int Main(string[] a)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string n = new AssemblyName(e.Name).Name;
            if (n.StartsWith("UnityEngine") || n.StartsWith("Unity.")) n = "UnityStubs"; // as the engine does
            foreach (var d in a) { var p = Path.Combine(d, n + ".dll"); if (File.Exists(p)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(p)); }
            return null;
        };
        foreach (var n in new[] { "Assembly-CSharp", "RimWorld", "Waylith" }) Assembly.LoadFrom(Path.Combine(a[^1], n + ".dll"));
        foreach (var d in a) if (File.Exists(Path.Combine(d, "CombatExtended.dll"))) Assembly.LoadFrom(Path.Combine(d, "CombatExtended.dll")); // other mods are loaded before ours patches
        return Test.Run();
    }
}

static class Test
{
    static readonly BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static void Set(Type t, string field, object v) => AccessTools.Field(t, field).SetValue(null, v);

    static readonly List<string> log = new List<string>();
    public static bool Warned(string text) { log.Add("warning: " + text); return false; }
    public static bool Failed(string text) { log.Add("error: " + text); return false; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run()
    {
        var t = new Harmony("test");
        t.Patch(AccessTools.Method(typeof(Log), "Warning", new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(Test), nameof(Warned)));
        t.Patch(AccessTools.Method(typeof(Log), "Error", new[] { typeof(string) }), prefix: new HarmonyMethod(typeof(Test), nameof(Failed)));
        Set(typeof(GenFilePaths), "saveDataPath", Directory.CreateTempSubdirectory("starttest").FullName);
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId);
        Set(typeof(Prefs), "data", RuntimeHelpers.GetUninitializedObject(typeof(PrefsData)));
        log.Clear(); // the game's own word about the line above
        int bad = 0;
        for (int level = 1; level <= 2; level++)
        {
            string says = Presets.Changes(level);
            if (says.Contains("setting ") || says.Contains("{") || says.Length < 500) { bad++; Console.WriteLine($"preset {level}'s tooltip doesn't say all it changes: {says}"); }
            if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine($"{level} ({says.Length}): {says}");
        }
        var s = BigMapPathingMod.Settings = Presets.ValuesOn(new BigMapPathingSettings(), 2);
        s.compatModes = CompatAuto.Entries.Where(e => e.Needs.Any(n => n.ToLowerInvariant().Contains("combatextended"))).ToDictionary(e => e.Id, _ => CompatAuto.On); // no mod list here
        CompatAuto.Resolve(s);
        var h = new Harmony("gabri.bigmappathing");
        Patches.Apply(h);
        var steps = new List<(string, Action)>
        {
            ("save profile", () => { s.profileWorld = s.profileFrame = s.profileDetail = s.profilePawns = s.profileUi = s.profileMap = s.profileStats = s.profileThings = true; }),
            ("world pawns", () => WorldPawnTrims.Apply(h)), ("frame rate", () => FrameCap.Apply(h)),
            ("map timers", () => MapProfiler.Apply(h)), ("stat timers", () => StatProfiler.Apply(h)), ("pawn timers", () => PawnProfiler.Apply(h)),
            ("interface timers", () => UiProfiler.Apply(h)), ("frame timers", () => MapProfiler.ApplyFrame(h)), ("thing timers", () => ThingProfiler.Apply(h)),
            ("combat timers", () => CombatProfiler.Apply(h)),
        };
        foreach (var (name, a) in steps)
            try { a(); } catch (Exception e) { bad++; Console.WriteLine($"FAIL {name}: {e.GetBaseException()}"); }
        foreach (var m in log)
            if (!m.Contains("uninitialized DefOf") && !m.Contains("the engine's picture times can't be read")) { bad++; Console.WriteLine(m); } // those two need a running game
        int options = 0;
        foreach (var o in (System.Collections.IEnumerable)AccessTools.Field(typeof(UiHooks), "options").GetValue(null))
        {
            object Of(string f) => o.GetType().GetField(f, F).GetValue(o);
            if (!((Func<bool>)Of("want"))()) continue;
            if (Of("harmony") != null) options++; else { bad++; Console.WriteLine("not hooked in: " + Of("name")); }
        }
        int timers = 0;
        foreach (var sc in (System.Collections.IEnumerable)AccessTools.Field(typeof(Profiler), "scopes").GetValue(null))
        {
            string name = (string)sc.GetType().GetField("Name", F).GetValue(sc), status = (string)sc.GetType().GetField("Status", F).GetValue(sc);
            if (status.EndsWith("timers OK")) timers += int.Parse(status.Split(' ')[0]); else { bad++; Console.WriteLine(name + ": " + status); }
        }
        // v1.0.62: what the speed-ups did, on the Tools tab and in every test summary
        int says62 = 0; try { foreach (string line in (IEnumerable<string>)AccessTools.Method(typeof(BigMapPathingMod), "StatusLines").Invoke(null, null)) { says62++; if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine(line); } } catch (Exception e) { bad++; Console.WriteLine("status lines: " + e.GetBaseException()); }
        if (says62 < 15) { bad++; Console.WriteLine($"only {says62} status lines"); }
        // v1.0.61: Harmony runs our code-rewriting methods again whenever any mod patches the same method. Code they don't know may switch a speed-up off,
        // but an error would take the other mod's patch down (bugcheck R10). The engine's own frame code is the exception (KeptDrawing). Last: it switches things off.
        int rewriters = 0;
        foreach (var m in typeof(Patches).Assembly.GetTypes().Where(x => !x.ContainsGenericParameters).SelectMany(x => x.GetMethods(F | BindingFlags.DeclaredOnly))
            .Where(m => m.Name.EndsWith("Transpiler") && m.ReturnType == typeof(IEnumerable<CodeInstruction>) && !m.DeclaringType.FullName.Contains("KeptDrawing") && !m.DeclaringType.FullName.Contains("DrawOrder")))
        {
            rewriters++;
            var strange = new List<CodeInstruction> { new CodeInstruction(System.Reflection.Emit.OpCodes.Nop), new CodeInstruction(System.Reflection.Emit.OpCodes.Ret) };
            var il = new System.Reflection.Emit.DynamicMethod("x", null, null).GetILGenerator();
            try
            {
                var args = m.GetParameters().Select(p => p.ParameterType == typeof(IEnumerable<CodeInstruction>) ? strange : p.ParameterType == typeof(System.Reflection.Emit.ILGenerator) ? il : (object)typeof(Test).GetMethod(nameof(Run))).ToArray();
                if (((IEnumerable<CodeInstruction>)m.Invoke(null, args)).ToList().Count < 2) { bad++; Console.WriteLine($"{m.DeclaringType.Name}.{m.Name} loses code it doesn't know"); }
            }
            catch (Exception e) { bad++; Console.WriteLine($"{m.DeclaringType.Name}.{m.Name} fails on code it doesn't know: {e.GetBaseException().Message}"); }
        }
        if (rewriters < 15) { bad++; Console.WriteLine($"only {rewriters} code-rewriting methods found"); }
        Console.WriteLine(bad == 0 ? $"starttest: {Patches.Status} with the Maximum speed preset, {rewriters} code-rewriting methods leave strange code alone, {options} of the options that are hooked in only while on, {timers} timers" : $"starttest: {bad} wrong ({Patches.Status})");
        return bad == 0 ? 0 : 1;
    }
}
