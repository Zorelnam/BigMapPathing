# ADR-0060: The 2026-12-19 ideas measured; the wealth base-price memo built, the rest dropped

Status: Accepted (2026-12-19)

## Context
The v1.0.18 timers measured the ideas from the five mod updates on the end-game colony (two sessions, 15:42 and 15:54,
claude/mod-updates-2026-12-19.md). The bar agreed with the player: about 0.05 ms per tick, or most of a known spike.

## Decision
- **Build:** wealth recount base prices worked out once per recount (exact, on, self-checked; v1.0.20). Base prices were
  ~11 of ~22 ms per recount, ~2,520 calls for ~230 pairs. This reverses ADR-0056's drop of the "recipe scan per item
  type", which was judged by its per-tick average instead of by the spike it sits in.
- **Keep:** the right-click menu refresh limit (v1.0.18, interface trim, off by default). A/B with a menu open: the
  game's refresh 207 rebuilds in 15 s at 5.0 ms each (69.5 ms per second); 500 ms limit 30 rebuilds (10.3 ms per
  second), about 85% less. The player chooses whether to turn it on.
- **Drop:** alerts once per tick, DoBill double check, style scan memo, shelf re-checks, borrowed-by-faction, quest
  reservation filter, quest skip, idle settlements (numbers in features.md, "Measured on the end-game colony and dropped
  (2026-12-19)").

## Consequences
The v1.0.18 [idea v1.0.18] timers stay in the profiler until the wealth memo is confirmed, then are offered for removal
(rule 6). The same run showed 36 colony mechanoids ticking per tick against 6.5 on 2026-12-16, which explains most of
the lower TPS (sim 3.08 → 4.18 ms per tick); it's the colony, not a change in the mod.
