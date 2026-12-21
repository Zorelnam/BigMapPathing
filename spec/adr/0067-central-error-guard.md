# ADR-0067: Central error guard for replacing prefixes

Status: Accepted (2026-12-21). Audit K5 / G17, built at the player's request.

## Context
The 2026-12-19 audit found 22+ Harmony prefixes that replace the game's answer (set `__result`, return false) with no
safety net. If one of them throws because of a state we did not foresee (often another mod), the error repeats on every
call, possibly every tick, and the log fills up while the game limps on.

## Decision
- `Guard.Failed(e)`: the speed-up turns itself off for the session, exactly like a failed self-check, logs the reason
  and the full exception once, and returns true so the game's own code runs that call.
- Every replacing prefix wraps its work in `try` and calls `Failed` from the catch. Speed-ups that already had a
  self-check guard (plants, text cache, reservations, gas, ice, region moves, CE loadout, connectivity, pawn list,
  comfy temperature) use it; the others get an error-only guard (`ErrorGuards`), shown on one Overview line.
- Each prefix checks its guard's `Active` before doing anything, so a tripped speed-up costs nothing afterwards.
- Where our code may have already changed game state when it throws (region move, removal from the map's thing list,
  gas grid tick, ice tick), running the game's code on top would do the work twice. There the catch turns the speed-up
  off and rethrows: the error reaches the game once, as it does today, and never repeats.
- Errors in game or mod code that our path calls: the game's code meets the same error and reports it as before; we
  only lose our speed-up. This is the price of one simple rule instead of telling the two apart.
- Where another mod had already skipped the original (`__runOriginal` false), the catch returns `__runOriginal`, so we
  never bring back a call another mod removed.
- Bug checker rule R9 flags any new prefix that sets `__result`, returns false and has no `try`.

## Consequences
No speed change (a try block costs nothing until something throws). A broken speed-up costs one warning instead of
an error per call.
