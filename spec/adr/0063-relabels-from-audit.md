# ADR-0063: Labels corrected by the 2026-12-19 audit ("exact" that are really "same odds")

Status: Accepted (2026-12-20, under ADR-0062; the player asked for every confirmed audit finding to be fixed)

## Context
ADR-0001/0013: an option that makes an equally valid choice differently, or draws different random numbers with the
same odds, is labelled E~ ("same odds, different draw") and says so in its tooltip. The audit found options labelled
E that are E~. Checked against the 1.7.5041 game code before relabelling.

## Decision
- **Freezing: only water and cells near ice (freezeWaterOnly)** becomes E~. 1.7's FreezeManager.DoIceMelting rolls
  `Rand.Chance` on every visited cell at 2 °C or warmer before it looks for ice, so skipping cells that can't change
  removes random draws and shifts every later random number. The odds of freezing and melting per cell visit are
  vanilla's (and, since v1.0.23, new ice reaches the candidate set at once, audit B1). Stays on by default, like the
  other E~ options.
- **Fast "reachable cell near a spot" search (fastNearCellSearch)** becomes E~ (audit B7). The game's
  CellFinder.TryFindRandomReachableCellNearPosition collects regions in its breadth-first walk order, including ones
  whose bounds are near but hold no cell in range (each a failed, random-consuming try); ours tries the nearby regions
  in radial order. Weighted picks without replacement give each successful region the same chance either way, but the
  cell picked and the random numbers after it differ. Also: only uncapped searches (the game's one caller passes
  999999) take the fast path, so a capped search keeps the game's cap.
- **Fast pawn steps between regions (fastRegionMoves)** becomes E~ (audit C2-6). Vanilla removes a moving pawn from
  every region list and appends it again on every step; skipping unchanged regions keeps it where it was. Region
  searches (GenClosest's region walk and list processing) keep the first of equally close candidates (`num <
  closestDistSquared`), so which of two equally close pawns is found can differ. Membership is identical.
- Further relabels from this audit are added below as they are verified.

## Consequences
Tooltips and features.md say "same odds, different draw" for these. Nothing else changes.
