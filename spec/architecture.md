# Architecture

## Startup
- `Mod.cs`: `BigMapPathingMod` (settings window with tabs Overview, Speed, Colony, Nature, Drawing and UI,
  Camera, Compatibility, Tools), `BigMapPathingSettings` (every saved option, `ExposeData`), `settingsVersion` migrations.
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
- **BigMapPathingMod.StatusLines** (Mod.cs, v1.0.62, ADR-0100): what the speed-ups did so far (looks left out, what wiped the work memory...); on the Tools tab and in every test summary.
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

- **Code-rewriting methods (transpilers) never throw** (audit C2-2, bug checker R10 since v1.0.61): Harmony runs them again whenever any mod patches the same
  method, and an error there would fail that mod's patch. Code that looks different: return it unchanged and stand aside. `starttest` runs all of them on code they don't know.
- **"Remembered until something changes"** (v1.0.61, ADR-0054): count a change after it happened, or before and after, also when it fails half-way. Counted only before it,
  a question asked in between keeps the old answer under the new number.
  Before that: who fires the event by itself, does the value really change, whose is it (v1.0.62, ADR-0100)? Drones that got their area again once a second wiped the work memory for days, and nothing showed it.
- **Drawing something less often** (v1.0.60): put the "not now" check at the top of the game's method (transpiler), not in a prefix that skips it: other mods' later
  postfixes would see `__runOriginal` = false and blink. Count waits in real time, not in frames.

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
  storage-first/list search, aggressive mothball, steady 30 FPS...). `Presets.Current()` names the matching preset. The buttons' tooltips are put together
  from the presets' own values and the table `words` (v1.0.61): a setting a preset changes needs a line there (`starttest` checks it).
- Interface options hook in only while on (`UiHooks.Sync`, ADR-0011); since v1.0.33 the trims too, each group with its own
  Harmony id `gabri.bigmappathing.trim.*` (ADR-0068, audit K13).

## Combat Extended code (v0.84, ADR-0015)
- `CeCompat.cs` is the gate (`Loaded`, NoInlining calls). `CeFast.cs` is compiled against CombatExtended.dll and only
  touched when CE is loaded. Older CE code (`CEDefer.cs`, `SaveTrims.cs`, `CombatProfiler.cs`) uses reflection.

## Source files by area (checked with every release: `python3 Tools/doccheck.py`)

| Area | Files |
|---|---|
| Startup and settings | Mod (settings fields, Scribe, the window with its 8 tabs), Patches, Presets (speed presets and profiler presets), UiHooks (options and trims that are hooked in only while on) |
| Safety frameworks | Guard (self-checks, ErrorGuards, Failed), Verify, Rewrites, LateChecks, CompatAuto, GameReset, GameWatch, Fingerprint (shared fingerprint), CopyPins (copied code check, and ModPins, the mod update watch), MemoryWatch |
| Engine and runtime | DebugBuilds (.NET's optimizer for mods published as Debug builds), EngineCheck (one look at the runtime per session), GcTuner (the memory button) |
| Pathfinding | FastSearch, PathBuffers, NearCellFast, ConnectivityFast, SlowPathLog, PathHeatmap |
| Map bookkeeping | FastListRemove, FastSpawnedRemove, FastMembership, ReservationIndex, ColonyFast (region moves, exact beauty and storage memos, mood, GenClosest), FastGas + GasScan, FastIce, GroundFast, MapTrims (wind, ground weather, fish shadows, edge shading), WinterTrims |
| Plants | ClusterIndex (also LowerOrderMemo), PlantBfs, PlantBatch |
| Wildlife and pawns | WildlifeLod (light ticks, hostiles, downed, prisoners), HerdLod, WanderJump, Adaptive, StarvingFoodScan + NearestOrder, PawnPrewarm, ApparelFast, ReqApparelFast, PawnListReuse, MoodTotalFast, MeditateTrim, Beats (need and hediff beats after long intervals) |
| The world outside the map | WorldTurns (factions, places, the dead take turns), IdeoTrims, WorldTrims, WorldPawnTrims (world pawns; also HeldPawnsCache: pawns held in containers) |
| Colony work | WorkSkip (work memory, "nothing there" shared), WorkScanFilter, LazyScan (all-things scans), HuntCheckFast, FuelSearchFast, RefuelWake, BillScan, BillWake, BillPrecheck, SmallFast (deep drill, repair list, fire start, "does the colony have this building", drugs to carry), AskLess (sleepers' beds, RimFactory's drone stations), ItemAccessFast, MergeFast (stack merging, partial-stack counts and the work list filter), WealthPriceMemo (wealth recount) |
| Storyteller | QuestPickFast |
| Combat | TurretIdle, CeCompat (the CE gate), CeFast (ammo lookups, CeLoadoutReuse), CEDefer, CeLighting, CeSuppression |
| Drawing | DrawFast, NearThings, OverlayFast, SectionSpread, TextCache, KeptDrawing (draw calls in order without sorting; map pieces and corpses that stay with the engine), KeptPeople (people and animals drawn in turns) |
| Interface options | UiTrims (alerts, portraits, right-click menu), ButtonRefresh (command buttons), KeptInterface (KeptUi: a piece of the interface kept as its triangles), BarPicture (colonist bar, uses it), ScreenTidy, CameraFeatures, SpeedReadout |
| Game speed and saves | FrameCap (steady frame rate, FrameClock, hands-off mode), SpeedTrims (also ViewRate), AutosaveRealTime, SaveTrims |
| Compatibility tab (mod-specific) | SbcCompat, ExosuitCompat, VmfCompat, DaRocks, DbhCompat; CE entries live under Combat, the bill corrections in BillScan |
| Profilers and logs | Profiler + Stubs + AllocBias + Stats = the engine; MapProfiler, PawnProfiler, ThingProfiler, StatProfiler, UiProfiler, MapGenProfiler, WorkGiverProfiler, BillProfiler, CombatProfiler, SpikeProfiler, SaveProfiler, StorytellerProfiler, PlantProfiler, TickPhases, Hitches, Events, Diagnostics, RateLog, ModCost, LookupCounter, GatherProbe (path-cost upkeep and region timers, only with the hitch catcher), GcEvents, XRay (records everything with .NET's sampling profiler; read with Tools/xrayread) |
| Automated tests (dev mode menu) | TestBase (the test colony and base), TestRunner (profiler sessions and their report), TestDay (the unattended chain with restarts), CalmAB (calm A/B speed test in one game), EngineLab (engine settings test, one game per setup) |

Frameworks added after this file was first written:
- **CompatAuto.cs** (ADR-0026): the Compatibility tab's Auto/On/Off entries: packageId needed, mods that already do the job.
- **LateChecks.cs**: checks run once every mod has patched (`Others(...)` = other mods' Harmony owners on given methods;
  `OthersBeyondInputPrefixes` ignores before-hooks that can't skip the method).
- **GameReset.cs** (rule R8): statics that hold game objects, emptied with `MemoryUtility.ClearAllMapsAndWorld`.
- **MemoryWatch.cs** (ADR-0042): out-of-memory recorder, always on.
- **CopyPins.cs** (v1.0.30, ADR-0065): copied game methods are installed on another game build only if their
  fingerprint matches the checked build.
- **ErrorGuards** in Guard.cs (v1.0.33, ADR-0067): error-only guards for replacing prefixes with no self-check.
