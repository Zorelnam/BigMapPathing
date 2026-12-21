> **Stale.** The live plan is spec/open.md and spec/adr/ (since 2026-12-08). Kept for history.

# BigMapPathing roadmap (updated 2026-12-01)

Goal: maximum TPS on huge maps. Simulation detail may be trimmed where it doesn't matter for gameplay (the player's explicit call).

## TPS history on the 1000×1000 save (speed 3, approximate)
| Version | TPS |
|---|---|
| v0.1 vanilla pathing vs fast reset | 83 → 116 |
| v0.6.1 Wildlife LOD | day ~127–133, night ~163 → ~191 |
| v0.8.0 + world sliders (40% animals, 60% plants, corpses 5 d) | day ~175–195, night ~200–229 |
| v0.9.0 | ~180–250 with gas present; 400–555 once gas was gone |
| v0.10.0 (rot stink present) | median ~388 |
| v0.11 at vanilla 6x cap | 300–345 (cap-bound: ~11.5 of 12 ticks/frame) |
| v0.12.2 at 15x | 350–400 (2.45 ms/tick, tick-cost bound) |
| v0.14.0 at 30x | 380–455 (1.9–2.3 ms/tick) |

## Done (see CHANGELOG.md for every version)
- Pathfinding: lazy calcGrid reset (v0.1), slow-path log (v0.9), speed-aware heuristic (v0.10: wild animals leaving the map expanded ~940k cells / 200+ ms; heuristic used fixed 13 ticks/cell).
- Thing removal: ListerThings index (v0.3), spawnedThings search (v0.4) and unordered swap (v0.9).
- Wildlife LOD (v0.6–0.7), deep LOD via UpdateRateTicks (v0.8, extended v0.11).
- Map trims (v0.8): wind, ground weather, freezing, fish shadows. Wind sway applied per frame (v0.13: 0.12 → 0.007 ms).
- World size (v0.8): wildlife %, plant % with thinning, corpse cleanup; edge-first plant layout (v0.11, v0.12.2).
- Exact fast gas grid (v0.10; gas cost ~1 ms/tick whenever any gas existed).
- Fast ice (v0.11, v0.13: 0.21 → 0.04 ms).
- Game speed caps + never slow down for events (v0.11, v0.13.1); speed.csv.
- Colony (v0.12): reservation index, region move skip, beauty cell cache, full storage cells, mood thought set, validity-before-reachability in global work scans, UI text measurement cache.
- Work search memory (v0.14, trim).
- Profilers: stats, plants, pawns (incl. colonist deep dive), map, frame, world, world pawns, stats; in-game self-test (v0.12.1; 11/11 pass on 2026-12-01).
- Lighting (GlowGrid): measured 0.001–0.002 ms/tick in 1.7 → nothing to do.

## Remaining (2026-12-01, ~2.1 ms/tick)
| Idea | Expected |
|---|---|
| Other mods' map components | ~0.17 ms |
| Ground weather 0.15, wild plant spawner 0.1, flecks 0.09, haulables lister 0.09 | ~0.3 ms combined |
| Long-trip stutters around big obstacles (~1 per 2–3 min, ~180 ms) | landmark (ALT) heuristic |
| Stress test (raid, many colonists, long session) | correctness |
| Workshop release | docs, description |

## Since 2026-12-19 (details in CHANGELOG.md and spec/open.md)
- v1.0.23-v1.0.30: the 2026-12-19 audit, checked item by item against the 1.7.5041 code and fixed (189 items).
- v1.0.31-v1.0.32: black-screen fix; colonist bar groups removed.
- v1.0.33-v1.0.34: error guard, trims hooked only while on, reservations alongside Vehicle Map Framework, exact
  beauty/storage memos, mechanoid timers, colonist bar as a picture (experimental), calm A/B test.
- Next (after the player's v1.0.34 run): K12 (fewer needless stand-asides, from the log) and K16 (update protection
  for the CE/DBH/VMF/VGE code we rely on). K14, K15, K17 and F8 judged not worth it for now.
