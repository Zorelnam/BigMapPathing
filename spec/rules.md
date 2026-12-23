# The player's standing rules

These come from the player (Gabriel) over many sessions. They override any default habit. Newest wording wins; each
rule names where it came from. If a rule seems to conflict with a request, ask.

## Scope and code
1. **Goal:** maximum TPS (and FPS) on a 1000×1000 map with ~100 mods, RimWorld 1.7 on Waylith / .NET 10; since
   2026-12-15 the focus is end-game colonies on smaller maps, tested on a copy of the player's colony (ADR-0052). Simulation
   detail may be trimmed where it doesn't matter for gameplay, but trims are labelled and off by default (ADR-0001).
2. **Ideas from other mods, never their code.** Reading another mod's DLL/source to learn the idea is fine; copying
   code is not (ADR-0003). Reading the *target* mod's code (e.g. Combat Extended's source) to patch it is fine.
   **Kindred is the exception:** its author allows no AI use of any kind (its About.xml, seen 2026-12-22). Don't open, decompile, load or search it (its folder, 3813009890, stays out of searches over all mods and out of our tests); only time it from outside. Generic patches of our own that also make his things cheaper are fine (player, 2026-12-22: "we can make our own patches in our own mod").
3. **Mod-specific patches are allowed, but their settings live only on the Compatibility tab, under that mod's
   name.** Everything else must recognise patterns in code, never mod names in the logic (ADR-0004).
4. **Nothing may touch saves** (what is written or read). Only exception, the player's call: "skip empty mod grids"
   for Combat Extended and Vanilla Gravship Expanded, on by default (ADR-0002).
5. **Profilers and logs are off by default** and not installed while off (ADR-0005).
6. **Keep the code lean** (player, 2026-12-15, ADR-0050): a new feature reuses the shared parts (Guard self-checks,
   stand-aside, the profiler engine, settings declarations) instead of copying them; it goes into the existing file
   of the feature it extends when they hook the same code; a new profiler or log is added only for an open question
   and is offered for removal once the question is answered.

## Defaults (ADR-0001, ADR-0010)
- **On:** exact speed-ups, drawing speed-ups, self-checks, watched mode, Compatibility-tab patches (their exact ones).
- **Off:** trims and experiments, interface options, steady frame rate, smooth camera, the speed readout, profilers. Exception the player chose: the Dark Ages ore rocks trim is on Auto (ADR-0038).
- A fresh install starts exactly as the **Vanilla-safe** preset (v0.81). Existing installs keep their settings.
- Camera zoom defaults: in to 3, out to 80 (v0.77.1).

## Working with the player
- **Ask the player to close the game** if the DLL is locked when deploying.
- **Don't route around blocked hosts** (e.g. nuget was blocked: accepted; use our own IL tools instead).
- **Releases and tag pushes are blocked from sessions:** prepare the zip and release notes; the player publishes.
- **After a game update, ask the player to decompile the new version** (player, 2026-12-16, ADR-0058): it is faster
  than diffing the DLL in the session. Ask first, then work from the fresh decompile in `D:\Rimworld Mod claude
  project Decompiled files 1.7`.
- **Backups:** git bundle only to `D:\Rimworld Mod claude project Decompiled files 1.7\BigMapPathing-backup\`, never in
  the mod folder.
- **Quota is not a concern** (2026-12-07; replaces the older "quota is tight" note in the roadmap).
- **Be honest about results:** don't claim something does nothing without a test (the GC config button lesson,
  ADR-0009); say when something is unmeasured.
- The player wants **plain explanations**; profiler outputs are read by Claude from the device.
- **Expensive or ambiguous work: ask first** (e.g. the CE patch replacement scope, ADR-0014).
- **Speed only, no quality-of-life features** (player, 2026-12-19, ADR-0059). The Camera tab stays: no other mod does
  it at the same TPS cost (player, 2026-12-22, ADR-0079).
- **Don't patch other mods' bugs** (ADR-0049); report them to the player instead.
- **No multithreading** (player, 2026-12-22): splitting the simulation over several cores is out of scope, too complex and too much work.
- **No clean-up of existing code for its own sake** (ADR-0051); remove code only with a measured gain or the player's go.
- **Don't edit README.md** (the player keeps it).
- **Documentation is part of every change** (player, asked again and again, last on 2026-12-23: "remember to update our documentation"): a change isn't finished before CLAUDE.md, spec/, the
  changelog and the claude.ai project docs say what is true now. Look for leftovers (`Tools/doccheck.py`, then read the pages the change touches), don't assume.

## Commit
- Push with `git push https://github.com/Zorelnam/BigMapPathing.git HEAD` (the repo moved).
- Commit messages end with:
  ```
  Co-Authored-By: Claude <the model in use, e.g. Opus 5.6> <noreply@anthropic.com>
  Claude-Session: <the session URL given in the session>
  ```

## Player's mod-list preferences
- **No Oskar Potocki / Vanilla Expanded content mods** (player, 2026-12-09): after today's mod-list change the frame cost
  outside the simulation went from 10-15 to ~30 ms and TPS fell from 300-390 to 100-160; the player traced it to the
  Vanilla Expanded mods. Remind the player of this whenever adding mods or suggesting one comes up. Note: Vanilla
  Expanded Framework itself is a library many non-Oskar mods require (RimDark, VGE...); it may have to stay.
- **Tests menu** (2026-12-09/10): new tests go into the single "Big Map Pathing: tests" float menu; no more main-menu
  entries. Since v1.0.0 the entry only shows in dev mode (player's choice, ADR-0045).
