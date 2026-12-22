# ADR-0085: Let .NET optimize mods published as Debug builds (exact, on by default)

- **Status:** Accepted (player: "Yes, build everything", 2026-12-22; v1.0.56).

## Context
RimWorld 1.7's runtime obeys the Debug mark in a DLL (DebuggableAttribute): every method is compiled without the optimizer, for good. 16 of the player's active
mods have it, Combat Extended and Project RimFactory among them (69 checked). No setting of the runtime turns this off. With the real CombatExtended.dll on a
standard .NET 10, seven of eight functions ran 1.3-6x faster with the optimizer on, results identical (findings.md 2026-12-22).

## Decision
`DebugBuilds`, first thing in our mod's constructor: set the "may optimize" bit (0x800) in the runtime's flags word of each marked DLL.
- The word's place is found, not assumed: the one offset where the bit agrees with the mark for every loaded DLL (at least 20 unmarked ones). Not exactly one: nothing is
  written. On 1.7.5041 it is 0xD8, on the standard Linux runtime 0xE8.
- Atomic write (the runtime changes other bits of the word from its own threads). No file, no save, no mod's code is changed. The logic names no mod (ADR-0004).
- This is not patching another mod's bug (ADR-0049): the mod works, its author only published the test build. The authors should still be told.
- Proof in the game: `EngineCheck` looks at the runtime's own list of compiled methods (WaylithClr.SelfProfiler) for the first two minutes of play of a session, then takes itself out and
  writes one log message. It also covers what no profiler shows: other code left without the optimizer or stuck before the last level (methods with Harmony patches are counted apart), errors that
  are thrown and caught without a log line, and stops of the whole game by reason. This is the one check of ours that runs by itself (ADR-0005): it costs next to nothing and ends.
  The engine settings test (ADR-0090) measures the gain with the switch off and on.

## Consequences
Methods compiled before our constructor stay unoptimized. Small methods of these mods can now be inlined, as in every mod published normally; the runtime tracks inlining for
Harmony patches in all mod DLLs. Expected about 5% of a quiet tick, not measured in the game. `Tests/flagtest` runs the real code against every mod DLL at hand.

## References
Source/DebugBuilds.cs, Source/EngineCheck.cs; Tools/experiments/debugflag; ADR-0004, ADR-0005, ADR-0049, ADR-0090
