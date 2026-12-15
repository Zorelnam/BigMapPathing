# ADR-0052: Focus on end-game colonies on smaller maps; test on a frozen copy of the player's colony

Status: Accepted (2026-12-15, v1.0.4)

## Context
The player considers the 1000×1000 work to be in a good spot. Their current playthrough runs much faster with Big Map
Pathing even though the map is only 350×350. Every test so far used an early-game colony: the fixed test base, 15 new
colonists, a small base and a lot of wildlife on 1000×1000. End-game colonies stress different code:
- many colonists with implants, genes and relations (mood, social, job picking);
- big storage and many bills (hauling, merging, the resource recount);
- many powered and ticking buildings;
- higher wealth (bigger raids, more quests, more world pawns).

Map-wide scans matter less there.

## Decision
- **Focus:** the next work targets end-game colonies on smaller maps.
- **Test save:**
  - The player's current colony, "Eastern Isuay", becomes the main test save.
  - It is used through a frozen copy, "BMP-endgame", made from the tests menu ("Choose the colony to copy as
    BMP-endgame").
  - "Where the time goes on your own colony" runs the usual 10-minute Low TPS session from that copy.
- **Autosaves:** they are held for the whole session, so the player's Autosave-N files are never overwritten. The save
  timing comes from one ordinary save named "BMP-endgame-savetest" instead.
- **The 1000×1000 test base** stays for occasional regression checks.

## Consequences
- **Comparisons:** before/after runs compare because they always start from the same copy. Re-copying the colony
  starts a new baseline.
- **Priorities:** the idea ranking (Docs "Big Map Pathing: performance ideas from other mods", project doc
  claude/perf-ideas-ranking-2026-12-15.md) is re-ranked from the first end-game run, instead of from guesses based on
  the 1000×1000 map.
- **Saves:** nothing in the player's own save files is loaded into a test or written. Rule 4 is unchanged.
