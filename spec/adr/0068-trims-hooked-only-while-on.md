# ADR-0068: Trims are hooked in only while they are on

Status: Accepted (2026-12-21). Audit K13, built at the player's request. Extends ADR-0011 (interface options).

## Context
Trims were installed at start-up whatever their setting and checked the setting on every call. Some sit on very hot
methods (Pawn.Tick, Pawn.UpdateRateTicks, Thing.MaxTickIntervalRate, GenTemperature.PushHeat), so a switched-off trim
still cost a call per pawn or thing per tick, and every one showed up in other mods' "who patches this?" checks.

## Decision
Twelve trim groups move to `UiHooks` with their own Harmony id (`gabri.bigmappathing.trim.<group>`), installed by
`UiHooks.Sync` when wanted and taken out when not (Sync already runs from the settings window, presets and the test day):
light updates (Pawn.Tick), long update intervals (deep LOD and herds: UpdateRateTicks, MaxTickIntervalRate, the beat
catch-up), wind, ground weather (with snow/sand depth, PushHeat, deterioration, fires, filth, conditions, deadlife dust),
fish shadows, edge shading, stored item re-check, wildlife/plant population, edge-first plants, full snow, off-screen
particles, idle ideologies.
- A group stays hooked while it still looks after state (herd followers: `HerdLod.Any`).
- Taking the beat catch-up out forgets the pawns waiting for one (`Beats.Clear`).
- A group that fails to install is taken out whole and not retried until restart; a copy-pin mismatch is a warning.
- Left as they were: the plant thinning / corpse cleanup map tick (also runs herds, wander jumps and checks: one call per
  map per tick) and the freeze check (tied to the fast ice speed-up).

## Consequences
A switched-off trim costs nothing. Switching a trim on or off re-patches its methods (a few ms, once).
