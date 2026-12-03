# Changelog

All versions were tested on a 1000×1000 map in RimWorld 1.7 beta (Waylith) with ~96 mods.

- **v0.35.4** — Fixes from a full code review:
  - Ground weather option (visits cells 1/k as often): fires from very hot rooms and igniting terrain, rain washing filth and game-condition effects (toxic fallout killing plants and rotting corpses) were not scaled up and happened k times less often; now scaled. Deadlife dust raising corpses keeps vanilla's full visit rate through its own sweep.
  - Faster freezing: water in a cold room could not freeze while it was warm outside.
  - Old corpse cleanup no longer removes animal corpses kept in a stockpile or freezer outside the home area.
  - Wildlife light updates: comps tick on the animal's 250-tick beat (wild egg laying was ~4x slower) and wool/milk grow every tick.
  - Edge-first plant thinning pauses properly even when the map has no full-density core.
  - Mood lookup falls back to vanilla if it is re-entered from another pawn's thought check.
  - Plant regrowth check no longer allocates per call.
- **v0.35.3** — More fixes of the same kind: plant thinning schedule and the freezing shortcut are kept per map object (map numbers repeat between saves, which could pause thinning or reuse another save's answer); ideology skip list rebuilt right after a load.
- **v0.35.2** — Contributed fixes (thanks Spagles): colony caches and work-search memory no longer carry over when loading another save (stale answers, skipped work types); discarded maps are freed; wild-animal slow updates fully off at 15; output folder recreated before any log is written.
- **v0.16.1** — Map-edge shading (MapEdgeClipDrawer, ~4.7 ms per frame measured) skipped while no map edge is on screen.
- **v0.16.0** — Winter: scaled snow/sand applied as vanilla-sized steps (one big step crossed SnowGrid's 0.15 redraw threshold every time, ~20x more map redraws); wild animals with non-bleeding hediffs (hypothermia, frostbite) keep light ticks with their hediffs still ticking; more frame timers.
- **v0.15.0** — Stored items re-checked for better storage every 4 ticks instead of every tick (setting, 1 = vanilla); turret and combat profiler (off by default).
- **v0.14.2** — All profiling and stats files off by default (switched off once for existing installs).
- **v0.14.1** — Profilers that are turned off are not installed at all.
- **v0.14.0** — Work search memory: colonists skip work types they just found nothing for (default 600 ticks); firefighting, doctoring and patient care never skipped; designations, blueprints and bills reset it.
- **v0.13.1** — "Never slow down for events" option.
- **v0.13.0** — Plant sway pushed to the shader once per frame (wind 0.12 → 0.007 ms/tick); lighter ice (0.21 → 0.04 ms/tick); colonist-only detailed profiling with every work giver, job giver, need and thought worker timed.
- **v0.12.2** — Edge-first plant clearing runs even when the map is already under its plant target; self-test fix.
- **v0.12.1** — Settings page shows every option (it was wrapping into an off-screen column); in-game self-test button.
- **v0.12.0** — Colony speedups (reservation index, region move skip, beauty cell cache, full storage cells, mood lookup set, validity before reachability in map-wide work searches) and UI text measurement cache.
- **v0.11.0** — Adjustable top speeds + speed.csv; fast ice; slow updates for off-screen visitors and colony animals (opt-in); `[idea]` timers; edge-first plant layout; profiler timers include replacement prefixes.
- **v0.10.1** — Respects calls another mod already replaced; gas steps aside for a mod that already replaces it.
- **v0.10.0** — Speed-aware path search estimate (fixes 200+ ms searches of slow animals crossing the map); exact fast gas grid (~1 ms/tick saved whenever gas exists); aggressive world pawn mothballing (opt-in); world, world pawn and per-frame profiles.
- **v0.9.0** — Instant (unordered) removal from the spawned-things list; slow path search log.
- **v0.8.0** — Map trims (wind, ground weather, freezing, fish shadows); deep wildlife LOD; world size sliders (wildlife %, plants % + thinning, corpse cleanup).
- **v0.7.0** — Wildlife LOD includes walking animals; map and stat profiles.
- **v0.6.x** — Wildlife level of detail ("light ticks" for off-screen calm wild animals).
- **v0.5.0** — Generic profiler, pawn profile.
- **v0.4.0** — Fast map.spawnedThings search (plant deaths ~19 ms → ~0.25 ms with v0.3).
- **v0.3.x** — Fast ListerThings removal (position index).
- **v0.2.x** — Plant profiling.
- **v0.1.0** — Fast path search reset (no full-map wipe per search): 83 → 116 TPS. (No snapshot kept; history starts at v0.2.1.)
