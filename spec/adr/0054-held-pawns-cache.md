# ADR-0054: Pawns held in containers: walked again only after a change (replaces the goodwill-only reuse)

Status: Accepted (2026-12-16, v1.0.13; supersedes the v1.0.10 goodwill-scope reuse)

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
  - `Pawn_HealthTracker.SetDead` or `Notify_Resurrected`.
- **Shared list:** if a caller changed the shared result list, it is restored from the snapshot.
- **Self-check:** a fresh walk now and then, compared with the snapshot.
- **Stand-aside:** if another mod patches the getter.

No mod is named in the code.

## Consequences
- Measured in v1.0.13:
  - The walk went from 0.28-0.43 to ~0.01 ms/tick, with 91% of walks saved and 935 self-checks passed.
  - The Isekai component went from 0.17-0.26 to ~0.01 ms/tick.
- The exactness rests on every container change going through ThingOwner, spawning or death. A mod that edits a
  container's inner list directly would be caught by the self-check, which turns the cache off for the session.
