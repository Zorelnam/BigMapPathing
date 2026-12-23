# ADR-0090: Engine settings test (one short game per setup)

- **Status:** Accepted (built with the player's "think about weird places to look at", 2026-12-22; v1.0.56). Tests menu, dev mode (ADR-0045).

## Context
Which garbage collector runs and how other mods' code is compiled is fixed the moment the game starts, so the calm A/B test (ADR-0072), which switches settings inside one game, can't compare them. The gains
of ADR-0085 and ADR-0087 are guesses until they are measured on the player's colony.

## Decision
A test-day mode: "BMP-endgame" is played for 5,000 + 20,000 ticks per setup in a fresh game, storyteller and autosaves held, profilers off, same random numbers at the start. Environment variables are given only to the
games the test starts; no file is touched. Setups, three times each in the order A B C D, D C B A, A B C D:
- A: normal start from Steam (workstation collector), optimizer switch and ViewRate on.
- B: A without the optimizer switch (ADR-0085).
- C: A with the server collector as the button sets it (ADR-0087; with free thread placement since v1.0.61).
- D: A without the update rate trim (ADR-0089).
A 13th session times the other mods' own code (ModCost: their patches and tick methods). It was last measured on 7 Dec, with other mods, on the 1000x1000 map.
A game that starts without its variables (started by hand after a crash) is skipped, and that setup isn't tried again.

**Looked at and left out:** compiler settings (watching more calls before optimizing, more type guesses, bigger inlining) and two switches the engine's makers left off (Satori collector, objects on the stack). In a stand-in
outside the game (a C# compiler compiling this mod over and over) none stood out from the noise (10-25% between runs), they would need Steam's launch options, and the last two can only save part of the 1-3% that memory
cleaning costs. Large memory pages: about 5% less time there, but they lock the whole heap in memory, need a Windows user right and end the game when the heap outgrows its fixed size.

## Consequences
13 sessions, about an hour, unattended. Results in engine_lab.csv (with the time from start to play per session) and mod_cost.csv, summary in testday_results.txt. Three sessions per setup can show differences of about 5% and up; smaller ones stay unproven.

## References
Source/EngineLab.cs, Source/TestDay.cs, Source/ModCost.cs; ADR-0031, ADR-0072
