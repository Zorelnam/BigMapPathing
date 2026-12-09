# ADR-0030: Automated in-game tests

- **Status:** Accepted (v0.95.0, 2026-12-09, player's request)

## Context
Test days meant triggering arrivals and raids by hand in dev mode, timing them by feel and copying logs; the CE
comparison (with and without the CE Performance Patch) fought two different random raids. The player asked for tests
built into the mod: "click one or two buttons and we get exactly the data we need", including a bunch of armed
colonists against a bunch of armed raiders.

## Decision
- The ready-made profiler presets stay the "prepare" step (profilers are installed at launch, ADR-0005). A new Run row
  on the Tools tab plays a scripted test on real time: Arrivals, Battle (first run / repeat), Freezes.
- Arrivals and battles are drawn from a fixed random seed. The battle's first run saves "BMP-battle" (an ordinary game
  save made by the game's own SaveGame) so the repeat starts from the same state.
- Armed defenders: a humanlike pawn kind generated with guns (the game's Mercenary_Gunner, else any humanlike kind with
  weapon tags), player faction, drafted. Raiders: the game's raid incident with fixed points, a hostile humanlike
  faction with guns (pirates first), ImmediateAttack, walk-in at a cell 35-50 cells from the defenders. No mod names.
- Every step goes to tests.csv with real time, test second and game tick; the end writes a summary file and copies the
  game log. Autosaves are held during a battle (TestRunner prefix on AutosaverTick).
- Hooks are installed only when a test starts (ADR-0011), under the Harmony id gabri.bigmappathing.tests.

## Consequences
Tests change the running game (arrivals, raid, extra colonists): the player runs them on a test save and doesn't save
afterwards. The repeat battle is only identical when the save and the pawn-generation mods are the same; a mod that
changes pawn generation changes the draw. Removing or changing a mod list still needs the player.

## References
Source/TestRunner.cs, Source/Mod.cs (Tools tab), spec/overlaps.md (Autosaver.AutosaverTick), CHANGELOG v0.95.0,
claude.ai project doc claude/experiment-plan-2026-12-08.md
