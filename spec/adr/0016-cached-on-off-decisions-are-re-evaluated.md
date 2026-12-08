# ADR-0016: Cached on/off decisions are re-evaluated, never latched by accident

- **Status:** Accepted (lesson of v0.79.3)

## Context
BillScan.StepAside() was meant to log once that Fortified patches the ingredient search, but returned 'step aside' on every call after the first: every bill speed-up was silently off for many versions.

## Decision
Any cached decision about whether a speed-up runs must be reviewed on every code review; route tags / status counters show which path ran, so silent disabling becomes visible (Tools tab bill route counts).

## Consequences
Reviews check 'stand aside' and 'another mod is here' flags explicitly.

## References
CHANGELOG v0.79.1-v0.79.4; claude/roadmap.md
