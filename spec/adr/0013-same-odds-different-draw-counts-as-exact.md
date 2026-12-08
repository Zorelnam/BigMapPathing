# ADR-0013: 'Same odds, different draw' counts as exact-tier

- **Status:** Accepted (v0.9, v0.26, v0.84)

## Context
Some speed-ups keep every probability and every rule but consume random numbers or order lists differently, so a given save won't replay identically.

## Decision
These are on by default with the exact group, and their tooltips say plainly that the specific outcome may differ from vanilla: unordered spawned-things removal, faster outfit picks, the random quest pick (pick by weight first, test-run only that quest, drop and re-pick on failure: rejection sampling gives exactly the vanilla distribution).

## Consequences
Anything that changes a probability, a rate or a rule is a trim, not this.

## References
Source/QuestPickFast.cs; CHANGELOG v0.74 honest labels, v0.84
