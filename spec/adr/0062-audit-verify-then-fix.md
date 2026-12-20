# ADR-0062: The 2026-12-19 audit is verified item by item before anything is built

Status: Accepted (2026-12-20, player's request)

## Context
Two reviews written in another conversation (the Kaj comparison, 18 items, and the full audit, ~171 items in eight
area files) list bugs and speed-ups for v1.0.22. They could not see the game's code, so every claim about RimWorld is
marked "(check in IL)". The player isn't sure the other session didn't make things up and asked for every item to be
checked critically, the correct ones built, and the work documented as it goes.

## Decision
- The audit files are kept in `spec/audit-2026-12-19/`. `TRACKER.md` there lists every item with a verdict
  (confirmed / partly / wrong / can't verify) and a status (fixed in vX / skipped / deferred / doc only), with a note
  on what was checked.
- Game-code claims are checked against Assembly-CSharp 1.7.5041 decompiled locally (ilspycmd, `/home/claude/gamesrc`);
  CE and Harmony claims against their decompiled DLLs.
- Work goes area by area (A, B, C1, C2, D, E, F, G, then the leftover Kaj items), one version per chunk.
- Items the audit itself says to measure first keep that order: logging is built, the behaviour change waits for data,
  unless the verification shows the fix is certain without it.
- Fixes follow the standing rules: exact stays exact and self-checked, trims stay labelled, nothing new touches saves,
  profilers stay off by default, no clean-up for its own sake (ADR-0051): a "cleanup" item is done only when it fixes
  something real (a wrong label, a misleading status, a cost while off).

## Consequences
Several versions in a row without a game test in between; the player is asked for one test run at the end (or earlier
where a measurement decides a fix).
