# ADR-0031: The test day runs unattended from the main menu

- **Status:** Accepted (v0.96.0, 2026-12-09, player's request)
- **Extends:** ADR-0030

## Context
After rebuilding the mod list the player had no saves left and asked: "build test scenarios on your own and just make
me click one or two buttons". ADR-0030's Run buttons still needed a preset, a restart, loading a save and a mod-list
change for each of four sessions, on a save the player had to keep.

## Decision
- One main-menu entry, "Big Map Pathing: run all tests", with a confirmation. A state file (BigMapPathing/testday.txt)
  holds the next step; the game restarts itself between steps (the memory option's relaunch method).
- Step 1 builds its own colony, the same every time for the same mod list: the game's dev quick-test setup with a fixed
  world seed, the first plain tile in tile order (temperate forest, flat or small hills, no river, road, coast or tile
  features: the 2026-12-09 asteroid freeze came from a tile feature), 1000×1000 (750 on a second try), Crashlanded + 12
  colonists + 150 survival meals, saved as "BMP-test-colony".
- Steps 2–5 are ADR-0030's Freezes, Arrivals, Battle (first) and Battle (repeat) tests with their presets; the repeat
  switches the CE Performance Patch off through ModsConfig for that session.
- At the end the settings file and ModsConfig.xml are copied back from the copies taken at the start (exact, including
  load order). Cancel (on every launch's 10 s countdown) does the same.
- Unattended means nobody answers windows: while a test day runs, windows that pause the game are closed. A step that
  fails twice is skipped and written to testday_results.txt.

## Consequences
- The data are from a fresh colony, not the player's long-running save: comparable between test days with the same
  mod list, not with earlier measurements on the winter save.
- The mod changes the player's ModsConfig.xml for one session and restores it from a file copy; a crash in that session
  leaves the patch off until the next launch finishes or the player cancels (the countdown's Cancel restores it).
- Only the main-menu entry is hooked when no test day runs (a prefix on the option list, main menu only).

## Amendment v0.96.1
The first run's repeat battle wasn't the same fight (23 vs 29 raiders): ~500 ticks ran between loading and the battle.
Now the game is paused from the first frame after loading until the test starts, battles stay paused until the battle
has spawned, and the first battle writes its anchor and raid cells to battle_setup.txt for the repeat to reuse.

## Amendment v0.96.3
A second Freezes session with the memory restart option off (its variables removed from the restarted process), right
after the first, so the restart option is compared with the game's own memory settings on the same colony. The
other sessions use the option as the player had it. Six steps, about an hour.

## Amendment v0.96.4
The comparison session is gone with the memory restart option (ADR-0033): five steps again, about 50 minutes.

## Amendment v0.97.1 (2026-12-09, player: "could we only run the CE related ones now to save some time")
A second main-menu entry, "CE battle tests only": state flag ceOnly; Prepare maps Freezes/Arrivals to BattleFirst, so
it runs BattleFirst (from BMP-test-colony, built first if missing) and BattleRepeat, then Done (files restored).

## Amendment v0.97.2 (2026-12-09, after CEPP's removal, "whats next?")
Third entry, "where the time goes": state flag tpsOnly; the Freezes step runs with profiler preset 3 (Low TPS) and
every later step maps to Done. One 10-min session to break the tick down with the new 164-mod list.

## Amendment v0.98.0 (2026-12-09, player: "why don't you try building them a little base and giving them jobs too?")
The colony step also builds a small base with pending work (TestBase: rooms, beds, stove, butcher table, research bench,
stockpile, floor and hall blueprints, growing zones, tree cutting, mining, hunting, bills, research), inside the same
fixed Rand state. New save name BMP-test-base (the idle BMP-test-colony stays on disk but is no longer used), so
measurements from v0.98.0 on are not comparable with earlier test-day numbers.

## Amendment v0.98.1 (2026-12-09, player: the main menu's buttons ran off the screen)
One main-menu entry, "Big Map Pathing: tests", opens a float menu with the three test choices. Rule for later: add
no more main-menu entries; new tests go into this menu.

## Amendment v0.99.2 (2026-12-09, player: "the hunters in your test have no guns")
TestBase arms the 4 best eligible shooters with a bolt-action rifle and (CE, by reflection) 150 rounds + loaded
magazine. New tests-menu choice "Rebuild the test base only" (state flag buildOnly: Build, then Done).

## Amendment v0.99.3 (2026-12-09, player: benches faced the wall; no stockpile)
TestBase: benches placed with footprint and interaction cell inside the room (all rotations), interaction cells and
door-inside cells reserved; plants/chunks cleared on built rooms before walls; stockpile cells by the designator's
rules (not Standable), size reported; materials dropped at the landing spot so they get hauled.

## Amendment v0.99.4 (2026-12-09, player: tantrums: no recreation, toilets or water; holes in walls)
TestBase adds a dining table and a chess table with chairs in the barracks, two horseshoes pins, and with DBH a built
washroom (3 PitLatrine, 2 WashBucket) and 2 PrimitiveWell. Holes in walls = tree cells, fixed in v0.99.3.
