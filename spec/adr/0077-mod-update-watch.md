# ADR-0077: Mod update watch for the other mods' code we hook

Status: Accepted (2026-12-21, v1.0.39). Audit K16, built at the player's request ("I would prefer if it could be simple").
Extends ADR-0065 (copy pins for the game's code) to other mods.

## Context
Several speed-ups hook or repeat other mods' code (Combat Extended, Dubs Bad Hygiene, Vehicle Map Framework, Vanilla
Gravship Expanded, Simple Baby Carry, Dark Ages...). A mod update that changes that code could make them wrong.

## Decision
- One generic check, no list to keep up to date: every method that belongs to another mod's assembly and has a hook of
  ours (timers and logs excluded) is fingerprinted (GameWatch.Fingerprint, the same IL hash as the game watch).
- The first time a method is seen its fingerprint is recorded in Config/BigMapPathing_mod_pins.txt (so the check starts
  from the versions installed when v1.0.39 first runs).
- On a later start, a changed fingerprint takes every hook of that speed-up out (all hooks whose patch method is in the
  same class of ours) for the session: the speed-up is off, the mod's own code runs. One warning in the log, a line on
  the Overview and Compatibility tabs.
- The player's choice: off until re-checked (not "keep running and watch"). After Claude re-checks it, the
  Compatibility tab's "Accept the changed mod code" records the new fingerprints; the speed-up is back after a restart.
- Runs after start-up patching and again at every game start (late patchers).

## Consequences
A mod update can switch a speed-up off until it is re-checked; nothing runs on unchecked mod code after its first sight.

## Amendment (v1.0.42, 2026-12-21): bug fix, same decision
The first in-game run showed false "changed" reports (CE and VEF, DLLs unchanged since 6 Dec) and a load that looked
frozen. Causes: the fingerprint resolved member names, which differ between start-up and game start; timer stubs were
watched; hooks were taken out one patch class at a time. Now: code-only fingerprint (opcodes, constants, strings,
branches), one check at game start, speed-up hooks only, one removal pass, new record file
BigMapPathing_mod_pins2.txt. Trade-off: a mod update that only renames what a method calls, with identical code
otherwise, is no longer noticed; rare, and the old way was not usable.

## Amendment 2 (v1.0.44, 2026-12-21): report only until the cause is found
The v1.0.42 fingerprint still gave a false change for 5 Combat Extended methods (record from a test-day session, compare in normal play). Taking speed-ups out on a false report costs the player speed, so the watch now only reports; it writes the full listings (with module mvid and assembly path) each start so the next mismatch can be diffed. Taking hooks out comes back only once the fingerprint is shown stable.

## Amendment 3 (v1.0.45, 2026-12-22): cause found
GetMethodBody returns the code with patches in it on 1.7, so other patches and our own timers counted as changes.
Fingerprints (watch, game-update watcher, CopyPins) now come from one function, GameWatch.Fingerprint in
Source/Fingerprint.cs, which reads through Harmony (PatchProcessor.GetOriginalInstructions); member names are included
again. Tests/fingertest checks it is stable under patches. Record file BigMapPathing_mod_pins3.txt. Still report only:
taking hooks out comes back after a quiet start with timers and a quiet normal start on v1.0.45 or later; the listings
(_now/_prev) go then too.

## Amendment 4 (v1.0.49, 2026-12-22): takes hooks out again
v1.0.48 test day: no warning in two sessions, and the listings of all 9 watched CE methods have the same instructions as
CombatExtended.dll on disk, with the combat and colonist timers installed. That is stronger than the quiet normal start
asked for in amendment 3 (the player's normal start didn't load a colony), so a real change takes the speed-up out again.
The listings (_now/_prev) stay: after a mod update the old DLL is gone, and _prev holds the old code for the re-check.
DrawFast's layer timers moved to `DrawFast.LayerProbe`: 22 mods' DrawLayer methods had been watched as if DrawFast relied on them.
