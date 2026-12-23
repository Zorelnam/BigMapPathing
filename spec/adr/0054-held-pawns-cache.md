# ADR-0054: Pawns held in containers: walked again only after a change (replaces the goodwill-only reuse)

Status: Accepted (2026-12-16, v1.0.13; supersedes the v1.0.10 goodwill-scope reuse; what counts as a change made complete in v1.0.61, the self-check made strict in v1.0.62)

## Context
`MapPawns.AllPawnsUnspawned` walks every container on the map (`ThingOwnerUtility.GetAllThingsRecursively`), every
call. On the end-game colony that was ~2.9 ms per call.
- v1.0.10 reused the walk only during the goodwill recalculation. That cut the Kindred goodwill rule from ~100 ms to
  ~10 ms every 1000 ticks.
- A timer then showed the walk still cost 0.28-0.43 ms/tick in normal play, mostly from the Isekai leveling mod's
  colonist count, refreshed for every colonist on every rare tick.

## Decision
One generic, exact-by-design cache replaces the goodwill-only version. It is on by default (`fastHeldPawns`).
- **Reuse:** the last walk's list is returned per map until a change is seen.
- **What counts as a change:** a global counter is bumped by any of these:
  - `ThingOwner.NotifyAdded` or `NotifyRemoved` of a Pawn or an IThingHolder;
  - `Thing.SpawnSetup` or `DeSpawn` of an IThingHolder;
  - `Pawn_HealthTracker.Notify_Resurrected`;
  - trade ships coming and going.
- **When it counts (v1.0.61, audit of 23 Dec):** at the end of the change, also when it fails half-way. A question asked in between got the list of
  before; counted only before the change, that list stayed. (`NotifyAdded` and `NotifyRemoved` come after the change by themselves.)
- **In the middle of a change (v1.0.62)** every question walks, as in the game.
- **Dead or alive is looked at, not counted (v1.0.61):** for everybody on the list, and for the dead the walk met outside a body. A pawn dead in a
  container without a body is a death in progress; a mod that stops one sets the state back by hand. There are practically none, so it costs nothing.
- **Shared list:** if a caller changed the shared result list, it is restored from the snapshot.
- **Self-check:** a fresh walk now and then, compared with the snapshot. One difference switches the cache off (v1.0.62). v1.0.61 forgave it if any change
  was counted before the next question, because the walk may have met one half-way; on a busy colony that could hide a real gap for good. Now no check
  runs in the middle of a change. A container that asks for the list while it is told about a pawn, before the game's own part that counts it, would
  switch it off; no known mod does.
- **Stand-aside:** if another mod patches the getter.

No mod is named in the code.

## Consequences
- Measured in v1.0.13:
  - The walk went from 0.28-0.43 to ~0.01 ms/tick, with 91% of walks saved and 935 self-checks passed.
  - The Isekai component went from 0.17-0.26 to ~0.01 ms/tick.
- The exactness rests on every container change going through ThingOwner, spawning or death. A mod that edits a
  container's inner list directly would be caught by the self-check, which turns the cache off for the session.
