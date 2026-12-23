# spec/: the project's memory

Read in this order at the start of every session (CLAUDE.md says the same):

| File | What it holds | Update when |
|---|---|---|
| [rules.md](rules.md) | The player's standing rules (override defaults) | the player states or changes a rule |
| [adr/](adr/README.md) | Decisions with their reasons, one file each | any decision, reversal or "no" |
| [open.md](open.md) | Pending tests, decisions waiting on data, suggested removals, known problems | every release |
| [features.md](features.md) | Every feature: type, setting, default, version; removed and rejected ideas | a feature is added, removed or rejected |
| [patchmap.md](patchmap.md) | Every hooked method and which feature hooks it (generated: `python3 Tools/gen_patchmap.py`) | any patch changes |
| [overlaps.md](overlaps.md) | Where our own features share a method or data, and why it's safe | a new ⚠ or shared data |
| [settings.md](settings.md) | Every saved setting (generated: `python3 Tools/gen_settings.py`) | settings change |
| [architecture.md](architecture.md) | How the code is organised and the safety frameworks | structure changes |
| [environment.md](environment.md) | Paths, tools, build and release procedure, runtime facts | paths or procedure change |
| [plan-*.md](plan-fast-lookups.md) | Plans waiting for the player's go | a plan is made or done |
| [open-history.md](open-history.md) | Open items as they stood up to v1.0.51 (history) | never |
| [audit-*/](audit-2026-12-23/) | Reviews by other Claude sessions, with our verdict on every item (TRACKER.md, VERDICTS*.md) | a review comes in |
| [findings.md](findings.md) | Short list of measurements and game-code facts; index of the long project docs | new measurements |

**Things worth remembering** (one line each, details in the ADR):
- 2026-12-10: the "unknown hard error" / out-of-memory at test start was vanilla 1.7 pathfinding keeping ~9 GB of
  map-sized path buffers after loading a 1000×1000 map; fixed by "Path search buffers sized to the path, not the map"
  (ADR-0043, v0.99.11, confirmed in game: 32.7 → 23.6 GB). Found with the out-of-memory recorder (ADR-0042).
- 2026-12-16: on the end-game colony the biggest hidden cost was the game rebuilding "pawns held in containers" by
  walking every container on the map for every request (~2.9 ms each; Isekai and Kindred ask it constantly). The
  container cache (ADR-0054) took it to ~0.01 ms/tick. Stat reuse was measured and isn't worth it (ADR-0053).

- 2026-12-21: the 2026-12-19 audit was verified item by item (v1.0.23-v1.0.30, TRACKER in spec/audit-2026-12-19/),
  then the player's picks from its suggestions were built (v1.0.33-v1.0.34, ADR-0067..0072): error guard, trims
  hooked only while on, reservations after other mods' prefixes, exact beauty/storage memos, mech timers, colonist bar
  as a picture (experimental), calm A/B test.

- 2026-12-21/22: the mod update watch raised false alarms because on 1.7 Harmony writes patches into the method body, so
  `GetMethodBody` returns patched code. Read a method's own code only with `PatchProcessor.GetOriginalInstructions` (v1.0.45).
- 2026-12-22: five reviews were checked item by item (four are in spec/audit-2026-12-22/). Nearly every real bug was in a trim that **skips
  or bundles calls**: before adding one, look for things the game counts, rounds or caps per call, and for the game's own rhythm
  sharing a factor with ours (findings.md, "anything the game counts").
- 2026-12-22: check older profiles before building an idea from a review; most measured far below the 0.05 ms/tick bar.
- 2026-12-22: backups made from a shallow clone looked fine and did not restore. Test a restore (environment.md, Backups).

- 2026-12-22: two things no profiler shows made the player's game slower than our test days: another garbage collector (ADR-0087) and mods published as Debug
  builds, which .NET never optimizes (ADR-0085). Look at the runtime's own numbers, not only at the game's.
- 2026-12-23: after writing a hook, test the test: change one line of the hook at a time and see that a test fails. It found most of the faults of v1.0.60 before the first use.
- 2026-12-23: the audit of v1.0.59 was right on all eleven points (spec/audit-2026-12-23/). Two patterns to remember are in architecture.md, Safety frameworks: count a
  change after it happened, and code that rewrites code never throws.

Long write-ups (profiling sessions, reviews, other mods' ideas) live in the claude.ai project "Rimworld modding
project" as `claude/*.md`; findings.md lists them ("Long write-ups", newest first). CHANGELOG.md has every version's details.

Built 2026-12-08 at v0.84 from the changelog, the project docs, the code and the session history. Anything marked
"unmeasured" or "pending" is exactly that.
