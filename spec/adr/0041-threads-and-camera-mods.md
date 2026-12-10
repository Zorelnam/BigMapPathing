# ADR-0041: Main-thread-only reservation answers; zoom range yields to camera mods

- **Status:** Accepted (v0.99.8, 2026-12-10)

## Context
1. OutOfMemoryException in PathFinderTick at the start of two tests (2026-12-09 22:22, 22:35). RimWorld 1.7 gathers
   path data on worker threads; FactionSource.PathFindCost calls ReservationManager.IsReservedAndRespected there, and
   ReservationIndex's prefix updated a shared index in place.
2. Player (2026-12-10): our camera settings conflict with Simple Camera Setting (and Camera+): its minimum zoom and
   its display distances (work progress bar, silhouettes) didn't apply.

## Decision
1. ReservationIndex answers only on the main thread; elsewhere the game's own check runs (exact either way). Any
   feature patching something reachable from PathFinderMapData.GatherData must be thread-safe or main-thread-only.
2. The wider zoom range (and its zoom-step replacement and pan-speed scaling) stands aside, for the session, when the
   camera's range isn't the game's default at first sight, when it changes after we wrote it, or when another mod hooks
   CameraDriver.Update / CurrentZoom / RootSize / ApplyPositionToGameObject. Generic: no mod names. The settings page
   says so.
