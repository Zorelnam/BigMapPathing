# ADR-0082: The comfortable temperature memo is removed

- **Status:** Accepted (player, 2026-12-22; v1.0.52).

## Context
Since v0.84 we remembered each pawn's comfortable temperature range until the end of the tick. In 1.7 `ComfortableTemperatureRange` asks both stats with `cacheStaleAfterTicks: 1`, so the game's own `StatWorker.temporaryStatCache` already answers a second question in the same tick (review SPEED-B). Ours needed hooks on 8 methods only to know when to forget.

## Decision
Removed: the memo, its self-check, its setting (`comfyTempMemo`) and the 8 forget hooks.

## Consequences
No speed change expected; not measured. 9 fewer hooked methods to re-check after a game update. The meditation trim (ADR-0078), which skips the whole question, stays.

## References
CHANGELOG v0.84, v1.0.25, v1.0.52; spec/audit-2026-12-22/VERDICTS-hooks.md
