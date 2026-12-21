# Architecture

## Startup
- `Mod.cs`: `BigMapPathingMod` (settings window with tabs Overview, Speed, Colony, Nature, Drawing, Interface,
  Compatibility, Tools; the Colonist bar tab was removed in v1.0.32), `BigMapPathingSettings` (every saved option, `ExposeData`), `settingsVersion` migrations.
- `Patches.cs`: registers every speed-up through `Try("name", () => X.Apply(harmony))`, so one failure only disables
  that feature (logged). Several features defer patching with `LongEventHandler.ExecuteWhenFinished` so they can see
  every other mod's patches first (needed for stand-aside checks).
- Harmony ids: main `gabri.bigmappathing`; on-demand parts use ids starting with it (`gabri.bigmappathing.ui.*`,
  `.trim.*` (v1.0.33), `.storyteller`, `.calmab` (only while a calm A/B test runs), ...). Every "is this another mod?" check uses `owner.StartsWith("gabri.bigmappathing")`.

## Safety frameworks (read these before writing a speed-up)
- **Guard.cs / SelfChecks** (ADR-0006): `Guard.Add(name)`; `guard.Due()` says when to also do the full game work and
  compare; `guard.Trip(reason)` turns only that speed-up off for the session. Sampling: every 10th call (first 30),
  then every 120th, then every 600th after 500 clean checks. `Probation` = checks owed in a row (watched mode).
  Each guard has a `StatusText` shown on the Overview tab.
- **Verify.cs** (paranoid mode, Tools tab): samples 1 in N fast answers against vanilla (`Vanilla = true` re-ask);
  mismatches.csv. Its comparisons also run as self-checks at ~1 in 4096.
- **Rewrites.cs** (ADR-0007): after all mods load, speed-ups that *replace* a method stand aside if another mod
  transpiles it. Newer speed-ups (GroundFast, SmallFast, QuestPickFast, CeFast) do their own owner check at patch
  time and stand aside when any other mod patches the code they shortcut.
- **Watched mode** (ADR-0008): unreadable hooks from other mods → run on probation, every use checked first.
- **Hook readers**: some speed-ups read other mods' hook IL to accept harmless patterns (void before-hooks that take
  no by-ref args, after-hooks that only set the result to null, draw-call-only rewrites, near-view shadow layers).
- **GameWatch.cs**: fingerprints every patched game method; tells the player after a game update which changed.
- **Error guard** (v1.0.33, ADR-0067): every prefix that replaces the game's answer wraps its work in `try` and calls
  `guard.Failed(e)` in the catch: the speed-up turns off for the session (one warning) and the game's code runs. Where
  our code may have half-changed game state (region move, spawned removal, gas, ice) it rethrows once instead.
  Speed-ups without a self-check guard use `ErrorGuards.*` (one Overview line). Bug checker R9 enforces it; R4 makes
  every bool prefix check `__runOriginal`.
- **Replacing prefixes and other mods' prefixes**: replacing prefixes run at Priority.Low (v1.0.23, audit A2) and
  `Rewrites.SkippedBehindOurs` stands aside when a prefix Harmony would skip sorts after ours. The reservation index
  runs at Priority.Last (v1.0.33, ADR-0069) so prefixes that switch `ref __instance` have run first.

## Profiling framework
- `Profiler.cs`: scopes (e.g. "combat" → profile_combat.csv) with roots and inner timers; inner timers only record
  inside a root of the same scope, and a root of another scope running around them blocks them (use one profiler
  at a time for clean data). `Stubs.cs` generates per-method prefix/finalizer pairs that pass an int id.
- Profilers off = not installed. Some install/uninstall live via `Sync()` with their own Harmony id
  (WorkGiverProfiler, BillProfiler, StorytellerProfiler, ModCost, SpeedReadout, UiHooks).
- `ProfilerPresets` (Tools tab): Off, Quick look, Low FPS, Low TPS, New maps, Stutters, Bug hunt, Everything.

## Settings and presets
- Field initializers = fresh install = Vanilla-safe; Scribe defaults = the old defaults (ADR-0010). `spec/settings.md`
  lists all of them.
- `Presets.cs`: Vanilla-safe (exact only), Balanced (adds main trims), Maximum speed (adds herds, wander jumps, bill
  storage-first/list search, aggressive mothball, steady 30 FPS...). `Presets.Current()` names the matching preset.
- Interface options hook in only while on (`UiHooks.Sync`, ADR-0011); since v1.0.33 the trims too, each group with its own
  Harmony id `gabri.bigmappathing.trim.*` (ADR-0068, audit K13).

## Combat Extended code (v0.84, ADR-0015)
- `CeCompat.cs` is the gate (`Loaded`, NoInlining calls). `CeFast.cs` is compiled against CombatExtended.dll and only
  touched when CE is loaded. Older CE code (`CEDefer.cs`, `SaveTrims.cs`, `CombatProfiler.cs`) uses reflection.

## Source files by area (counts from v1.0.17, 2026-12-16: 113 files, 23,429 lines; v1.0.34: 117 files, 25,265 lines)
Line counts from `wc -l`; regenerate the numbers when files move.

| Area | Lines | Files (lines) |
|---|---|---|
| Startup and settings | 1,921 | Mod (1237: settings fields, Scribe, window), Patches (371), Presets (216), UiHooks (97: interface options and, since v1.0.33, trim groups) |
| Safety frameworks | 1,122 | Guard (196: self-checks, ErrorGuards, Failed), Verify (152), Rewrites (113), LateChecks (70), CompatAuto (138), GameReset (95), GameWatch (195), MemoryWatch (136) |
| Pathfinding | 996 | FastSearch (318), PathBuffers (137), NearCellFast (110), ConnectivityFast (143), SlowPathLog (135), PathHeatmap (153) |
| Map bookkeeping | 2,054 | FastListRemove (126), FastSpawnedRemove (108), FastMembership (128), ReservationIndex (284), ColonyFast (713: region moves, exact beauty and storage memos (v1.0.34), mood, GenClosest), FastGas (181) + GasScan (77), FastIce (229), GroundFast (101), MapTrims (295), WinterTrims (76) |
| Plants | 543 | ClusterIndex (281), PlantBfs (187), PlantBatch (75) |
| Wildlife and pawns | 3,210 | WildlifeLod (320: light ticks, hostiles, downed, prisoners), HerdLod (636), WanderJump (257), Adaptive (63), StarvingFoodScan (451) + NearestOrder (57), PawnPrewarm (66), ApparelFast (136), ReqApparelFast (156), PawnListReuse (122), WorldPawnTrims (401: world pawn trims, world/goodwill timers, HeldPawnsCache), MoodTotalFast (148), WorldTrims (340), IdeoTrims (57) |
| Colony work | 2,618 | WorkSkip (149), WorkScanFilter (236), LazyScan (114: all-things scans), HuntCheckFast (151), FuelSearchFast (152), RefuelWake (172), BillScan (538), BillWake (140), BillPrecheck (215), SmallFast (277: deep drill, repair list, comfortable temperature, fire start), ItemAccessFast (165), MergeFast (309: stack merging, partial-stack counts and the work list filter) |
| Storyteller | 129 | QuestPickFast (129) |
| Combat | 768 | TurretIdle (88), CeCompat (47: the CE gate), CeFast (205: ammo lookups, CeLoadoutReuse), CEDefer (83), CeLighting (203), CeSuppression (142) |
| Drawing | 1,254 | DrawFast (465), NearThings (484), OverlayFast (133), SectionSpread (68), TextCache (104) |
| Interface options | 1,755 | UiTrims (290: alerts, portraits), ScreenTidy (205), CameraFeatures (323), SpeedReadout (228), BarPicture (133, v1.0.34: colonist bar as a picture, experimental); GroupBar (709) removed in v1.0.32 |
| Game speed, saves, memory | 696 | FrameCap (147), SpeedTrims (115), AutosaveRealTime (64), SaveTrims (160), GcTuner (210) |
| Compatibility tab (mod-specific) | 340 | SbcCompat (33), VmfCompat (41), DaRocks (182), DbhCompat (84); CE entries live under Combat, the bill corrections in BillScan |
| Profilers and logs | 4,844 | Profiler (375) + Stubs (79) + AllocBias (96) + Stats (179) = the engine; MapProfiler (209), PawnProfiler (268), ThingProfiler (204), StatProfiler (209), UiProfiler (127), MapGenProfiler (403), WorkGiverProfiler (142), BillProfiler (118), CombatProfiler (123), SpikeProfiler (54), SaveProfiler (197), StorytellerProfiler (371), PlantProfiler (56), TickPhases (161), Hitches (136), Events (96), Diagnostics (263), RateLog (114), ModCost (222), LookupCounter (224), GatherProbe (287: path-cost upkeep and region timers, only with the hitch catcher), GcEvents (131) |
| Automated tests (dev mode menu) | 1,503 | TestBase (368: the test colony and base), TestRunner (399: profiler sessions), TestDay (590: the unattended chain with restarts), CalmAB (146, v1.0.34: calm A/B speed test in one game) |

Frameworks added after this file was first written:
- **CompatAuto.cs** (ADR-0026): the Compatibility tab's Auto/On/Off entries: packageId needed, mods that already do the job.
- **LateChecks.cs**: checks run once every mod has patched (`Others(...)` = other mods' Harmony owners on given methods;
  `OthersBeyondInputPrefixes` ignores before-hooks that can't skip the method).
- **GameReset.cs** (rule R8): statics that hold game objects, emptied with `MemoryUtility.ClearAllMapsAndWorld`.
- **MemoryWatch.cs** (ADR-0042): out-of-memory recorder, always on.
- **CopyPins.cs** (v1.0.30, ADR-0065): copied game methods are installed on another game build only if their
  fingerprint matches the checked build.
- **ErrorGuards** in Guard.cs (v1.0.33, ADR-0067): error-only guards for replacing prefixes with no self-check.
