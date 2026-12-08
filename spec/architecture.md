# Architecture

## Startup
- `Mod.cs`: `BigMapPathingMod` (settings window with tabs Overview, Speed, Colony, Nature, Drawing, Colonist bar,
  Compatibility, Tools), `BigMapPathingSettings` (every saved option, `ExposeData`), `settingsVersion` migrations.
- `Patches.cs`: registers every speed-up through `Try("name", () => X.Apply(harmony))`, so one failure only disables
  that feature (logged). Several features defer patching with `LongEventHandler.ExecuteWhenFinished` so they can see
  every other mod's patches first (needed for stand-aside checks).
- Harmony ids: main `gabri.bigmappathing`; on-demand parts use ids starting with it (`gabri.bigmappathing.ui.*`,
  `.storyteller`, ...). Every "is this another mod?" check uses `owner.StartsWith("gabri.bigmappathing")`.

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
- **Error discipline**: every prefix that replaces work falls back to the game's code on any exception
  (`catch { return true; }`), and checks `__runOriginal` (R4).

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
- Interface options hook in only while on (`UiHooks.Sync`, ADR-0011).

## Combat Extended code (v0.84, ADR-0015)
- `CeCompat.cs` is the gate (`Loaded`, NoInlining calls). `CeFast.cs` is compiled against CombatExtended.dll and only
  touched when CE is loaded. Older CE code (`CEDefer.cs`, `SaveTrims.cs`, `CombatProfiler.cs`) uses reflection.

## Source files by area
- Pathfinding: FastSearch (copy of PathFinderJob.Execute with lazy reset, speed/terrain-aware heuristic),
  SlowPathLog, PathHeatmap, NearCellFast.
- Map bookkeeping: FastListRemove, FastSpawnedRemove, FastMembership, ReservationIndex, ColonyFast (region moves,
  beauty and storage caches, mood), FastGas + GasScan, FastIce, GroundFast, MapTrims, WinterTrims.
- Plants: ClusterIndex, PlantBfs, PlantBatch, PlantProfiler.
- Pawns/wildlife: WildlifeLod (light ticks; hostiles, downed, idle prisoners), HerdLod, WanderJump, Adaptive,
  PawnPrewarm, ApparelFast, WorldPawnTrims, WorldTrims, IdeoTrims.
- Colony work: WorkSkip, LazyScan, BillScan, BillWake, BillPrecheck, SmallFast (drill, repair, comfy temp, fire).
- Storyteller: QuestPickFast, StorytellerProfiler.
- Combat: TurretIdle, CeCompat, CeFast, CEDefer, CombatProfiler.
- Drawing/UI: DrawFast, NearThings, OverlayFast, SectionSpread, TextCache, UiTrims, ScreenTidy, CameraFeatures,
  GroupBar, UiHooks, FrameCap, SpeedTrims, AutosaveRealTime.
- Saves: SaveTrims, SaveProfiler. Memory: GcTuner, AllocBias, Diagnostics.
- Compatibility: CEDefer, CeCompat/CeFast, DbhCompat, SaveTrims (CE, VGE).
- Measurement: Profiler, Stubs, MapProfiler, PawnProfiler, ThingProfiler, StatProfiler, UiProfiler, MapGenProfiler,
  WorkGiverProfiler, BillProfiler, CombatProfiler, SpikeProfiler, TickPhases, Hitches, Events, Diagnostics,
  RateLog, SpeedReadout, ModCost, Stats, Verify, GameWatch.
