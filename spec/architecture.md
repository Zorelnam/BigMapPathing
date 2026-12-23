# Architecture

## Startup
- `Mod.cs`: `BigMapPathingMod` (settings window with tabs Overview, Speed, Colony, Nature, Drawing, Interface,
  Compatibility, Tools; the Colonist bar tab was removed in v1.0.32), `BigMapPathingSettings` (every saved option, `ExposeData`), `settingsVersion` migrations.
- `Patches.cs`: registers every speed-up through `Try("name", () => X.Apply(harmony))`, so one failure only disables
  that feature (logged). Several features defer patching with `LongEventHandler.ExecuteWhenFinished` so they can see
  every other mod's patches first (needed for stand-aside checks).
  Since v1.0.48 every group gets its own Harmony id (`gabri.bigmappathing.gN`); when a group fails, `UnpatchAll` on that id takes
  back everything it added. Installing takes ~0.7 s (v1.0.42: 5.3 s, because one shared id made Harmony re-read every patch).
- Harmony ids: patch groups `gabri.bigmappathing.gN`; on-demand parts use ids starting with it (`gabri.bigmappathing.ui.*`,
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
- **Fingerprint.cs** (v1.0.45): the one shared fingerprint function (GameWatch, CopyPins, ModPins). It reads the original code with
  `PatchProcessor.GetOriginalInstructions`; `GetMethodBody` returns patched code on 1.7. Tested by Tests/fingertest.
- **ModPins** (in CopyPins.cs, ADR-0077): the mod update watch. It records the other mods' methods our speed-ups rely on; when one
  changes, that speed-up stays off until re-checked and accepted (Compatibility tab). Files in the Config folder:
  BigMapPathing_mod_pins3.txt (record), _mod_pins_now.txt and _prev.txt (what this start and the last one read).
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

## Source files by area (counts from v1.0.51, 2026-12-22: 119 files, 25,711 lines)
Line counts from `wc -l`; regenerate the numbers when files move.

| Area | Lines | Files (lines) |
|---|---|---|
| Startup and settings | 1,923 | Mod (1249: settings fields, Scribe, window), Patches (359), Presets (217), UiHooks (98: interface options and, since v1.0.33, trim groups) |
| Safety frameworks | 1,443 | Guard (196: self-checks, ErrorGuards, Failed), Verify (167), Rewrites (149), LateChecks (74), CompatAuto (153), GameReset (122), GameWatch (116), Fingerprint (79: shared fingerprint), CopyPins (251: copied code check, and ModPins, the mod update watch), MemoryWatch (136) |
| Pathfinding | 1,065 | FastSearch (371), PathBuffers (149), NearCellFast (109), ConnectivityFast (147), SlowPathLog (136), PathHeatmap (153) |
| Map bookkeeping | 2,548 | FastListRemove (133), FastSpawnedRemove (115), FastMembership (128), ReservationIndex (339), ColonyFast (721: region moves, exact beauty and storage memos (v1.0.34), mood, GenClosest), FastGas (187) + GasScan (77), FastIce (286), GroundFast (101), MapTrims (377), WinterTrims (84) |
| Plants | 575 | ClusterIndex (288), PlantBfs (191), PlantBatch (96) |
| Wildlife and pawns | 3,675 | WildlifeLod (336: light ticks, hostiles, downed, prisoners), HerdLod (640), WanderJump (294), Adaptive (71), StarvingFoodScan (459) + NearestOrder (57), PawnPrewarm (74), ApparelFast (186), ReqApparelFast (183), PawnListReuse (126), WorldPawnTrims (427: world pawn trims, world/goodwill timers, HeldPawnsCache), MoodTotalFast (148), WorldTrims (387), IdeoTrims (57), WealthPriceMemo (105: wealth recount base prices), MeditateTrim (57: meditation stop check, ADR-0078), Beats (68: need and hediff beats after long intervals) |
| Colony work | 2,916 | WorkSkip (240), WorkScanFilter (253), LazyScan (134: all-things scans), HuntCheckFast (151), FuelSearchFast (167), RefuelWake (197), BillScan (595), BillWake (147), BillPrecheck (243), SmallFast (299: deep drill, repair list, comfortable temperature, fire start), ItemAccessFast (165), MergeFast (325: stack merging, partial-stack counts and the work list filter) |
| Storyteller | 129 | QuestPickFast (129) |
| Combat | 826 | TurretIdle (92), CeCompat (58: the CE gate), CeFast (220: ammo lookups, CeLoadoutReuse), CEDefer (91), CeLighting (208), CeSuppression (157) |
| Drawing | 1,302 | DrawFast (482), NearThings (489), OverlayFast (134), SectionSpread (81), TextCache (116) |
| Interface options | 1,396 | UiTrims (377: alerts, portraits), ScreenTidy (205), CameraFeatures (345), SpeedReadout (234), BarPicture (235: colonist bar as a picture) |
| New since v1.0.56 | 2,500 | EngineCheck and DebugBuilds (what the runtime does with mods), EngineLab (engine settings test), ButtonRefresh (command buttons), KeptDrawing (1,039: draw calls, map pieces and corpses that stay with the engine); v1.0.60: KeptPeople (people drawn in turns), KeptInterface (pieces of the interface kept as triangles; BarPicture uses it), WorldTurns (factions, places, the dead), AskLess (beds, drone stations), XRay (recorder; read with Tools/xrayread) |
| Game speed, saves, memory | 838 | FrameCap (236), SpeedTrims (118), AutosaveRealTime (65), SaveTrims (197), GcTuner (222) |
| Compatibility tab (mod-specific) | 503 | SbcCompat (33), ExosuitCompat (147), VmfCompat (41), DaRocks (198), DbhCompat (84); CE entries live under Combat, the bill corrections in BillScan |
| Profilers and logs | 5,102 | Profiler (508) + Stubs (79) + AllocBias (96) + Stats (184) = the engine; MapProfiler (200), PawnProfiler (245), ThingProfiler (228), StatProfiler (218), UiProfiler (116), MapGenProfiler (413), WorkGiverProfiler (157), BillProfiler (129), CombatProfiler (123), SpikeProfiler (54), SaveProfiler (204), StorytellerProfiler (392), PlantProfiler (56), TickPhases (163), Hitches (140), Events (96), Diagnostics (270), RateLog (124), ModCost (236), LookupCounter (225), GatherProbe (292: path-cost upkeep and region timers, only with the hitch catcher), GcEvents (154) |
| Automated tests (dev mode menu) | 1,617 | TestBase (369: the test colony and base), TestRunner (413: profiler sessions), TestDay (689: the unattended chain with restarts), CalmAB (146, v1.0.34: calm A/B speed test in one game) |

Frameworks added after this file was first written:
- **CompatAuto.cs** (ADR-0026): the Compatibility tab's Auto/On/Off entries: packageId needed, mods that already do the job.
- **LateChecks.cs**: checks run once every mod has patched (`Others(...)` = other mods' Harmony owners on given methods;
  `OthersBeyondInputPrefixes` ignores before-hooks that can't skip the method).
- **GameReset.cs** (rule R8): statics that hold game objects, emptied with `MemoryUtility.ClearAllMapsAndWorld`.
- **MemoryWatch.cs** (ADR-0042): out-of-memory recorder, always on.
- **CopyPins.cs** (v1.0.30, ADR-0065): copied game methods are installed on another game build only if their
  fingerprint matches the checked build.
- **ErrorGuards** in Guard.cs (v1.0.33, ADR-0067): error-only guards for replacing prefixes with no self-check.
