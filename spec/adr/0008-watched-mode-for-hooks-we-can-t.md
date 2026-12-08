# ADR-0008: Watched mode for hooks we can't read

- **Status:** Accepted (v0.78)

## Context
Some speed-ups turned off whenever another mod hooked the same code, even if the hook is harmless. Reading every hook's code isn't always possible.

## Decision
With 'Try speed-ups alongside other mods' unrecognised hooks (watched)' on (default), a fully checkable speed-up runs anyway on probation: every use is checked against the game first (the game's answer is used), then sampling; the first difference turns it off. Applies to the workbench pre-check (300 probation checks) and the mod-drawing-layer case of near-view drawing. 'Check only things near the view' stays strict.

## Consequences
Currently watching Fortified, Mend and Goblins for the workbench pre-check.

## References
CHANGELOG v0.78, v0.82 fix
