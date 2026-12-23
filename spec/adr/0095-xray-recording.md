# ADR-0095: A recording of everything ("X-ray") with .NET's own profiler

- **Status:** Accepted (v1.0.60, 2026-12-23, player: "yes, build all five"). A tool; costs nothing while it isn't recording.

## Context
Our profilers see the ~1,000 places that have a timer. The rest is only known by subtraction: 380 of the 885 us of a mood update, 136 us per cell a colonist walks, what other mods' patches cost. Every new question needed new timers and another test day.

## Decision
Source/XRay.cs. Every .NET program has a diagnostics port (what the dotnet-trace tool connects to). The game connects to its own (Windows: the pipe `dotnet-diagnostic-<process id>`), asks for the sampling profiler (about 1,000 looks per second at every thread, with the whole chain of
calls) plus memory cleaning, compiled methods, lock waits and thrown errors, and writes the answer to `xray_<time>_<label>.nettrace.gz` with a small .txt about the conditions. Its own two threads do that; nothing is hooked, nothing needs a restart. The newest 8 recordings are kept, with their .txt; one ends early at 1.5 GB.
- Leaving the game ends a recording (v1.0.62): "cut short" in the .txt, the log and the message, TPS and FPS of the play before it; finished in the main menu. One that hasn't started yet waits for the next game.
- Button "Record a minute of play" on the Tools tab; starts when the game runs.
- Test day on the colony copy: a third session without any profilers (view as saved 60 s, zoomed all the way out 40 s, a staged fight 60 s); also as a test of its own (~8 min).
- Reader for Claude: Tools/xrayread (Microsoft.Diagnostics.Tracing.TraceEvent): own time and time with everything called, trees and callers of a method, main thread only.

## Consequences
- The game runs slower while it records (how much isn't known on the player's PC), so TPS is read from sessions without it; shares of time are what a recording is for.
- Samples are taken where the runtime can stop a thread, so very small methods are blurred into their callers. Not a replacement for a stopwatch around one method.
- Tests/xraytest records itself through the same port on Linux: names readable, 8 files kept, early end, three ways to fail. The Windows pipe was not tested before the first use in the game.

## References
Source/XRay.cs, Source/TestRunner.cs (Kind.XRay), Source/TestDay.cs, Tools/xrayread, ADR-0085 (EngineCheck listens in-process; the sampling profiler only exists on the port)
