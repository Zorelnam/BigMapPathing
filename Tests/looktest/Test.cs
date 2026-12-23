// v1.0.61: the engine check (ADR-0085) ends when the game is left, says so, and the next game gets a full look of its own; after a full one there is no other.
using System;
using BigMapPathing;
using UnityEngine;
using Verse;
using WaylithClr;
static class Test
{
    static int bad, made;
    static void Is(string what, bool ok) { if (!ok) { bad++; Console.WriteLine("wrong: " + what); } }
    static void Play(float seconds, int compiledPerFrame) { for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end; Time.realtimeSinceStartup += 0.1f) { if (SelfProfiler.CaptureJitCompilations) { SelfProfiler.waiting += compiledPerFrame; made += compiledPerFrame; } EngineCheck.Frame(); } }
    static void Throw() { try { throw new InvalidOperationException("quiet"); } catch (InvalidOperationException) { } }
    static int Main()
    {
        EngineCheck.GameLeft(); Is("nothing to end in the menu", Log.said.Count == 0);
        Time.realtimeSinceStartup = 50f;
        EngineCheck.Start(); Is("it looks", SelfProfiler.CaptureJitCompilations);
        Play(30f, 3); for (int i = 0; i < 7; i++) Throw();
        SelfProfiler.waiting += 1000; made += 1000; SelfProfiler.stops = 100;
        EngineCheck.GameLeft();
        Is("ended with the game: " + string.Join("|", Log.said), Log.said.Count == 1 && Log.said[0].Contains("cut short") && Log.said[0].Contains("Optimized " + made) && Log.said[0].Contains("caught on the way: 7") && Log.said[0].Contains("GC 100 times, 1000 ms"));
        Is("nothing goes on in the menu", !SelfProfiler.CaptureJitCompilations && SelfProfiler.waiting == 0 && SelfProfiler.stops == 0);
        Throw(); Play(200f, 3); Is("quiet in the menu", Log.said.Count == 1);
        made = 0; EngineCheck.Start(); Is("the next game gets its own", SelfProfiler.CaptureJitCompilations);
        Play(119f, 2); Is("still looking", Log.said.Count == 1); Play(3f, 2);
        Is("a full look: " + string.Join("|", Log.said), Log.said.Count == 2 && !Log.said[1].Contains("cut short") && Log.said[1].Contains("caught on the way: 0") && Log.said[1].Contains("Optimized " + made) && !SelfProfiler.CaptureJitCompilations);
        EngineCheck.GameLeft(); EngineCheck.Start(); Play(200f, 1); Is("one full look per session", Log.said.Count == 2);
        Console.WriteLine(bad == 0 ? "looktest: the engine check ends with the game, says so, and looks again in the next one" : "looktest: " + bad + " wrong");
        return bad;
    }
}
