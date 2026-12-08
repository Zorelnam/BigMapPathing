# ADR-0007: Stand aside when another mod rewrites or patches the replaced code

- **Status:** Accepted (v0.74; per-feature checks v0.62+)

## Context
A speed-up whose prefix replaces a method would silently disable another mod's transpiler on that method.

## Decision
After all mods load, Rewrites.cs checks each replaced method for other mods' transpilers; if found, our replacement stands aside (log + Overview). Newer shortcuts check at patch time (ExecuteWhenFinished) for any other owner on the methods they shortcut and stand aside (GroundFast, SmallFast, QuestPickFast, CeFast). Our own ids start with gabri.bigmappathing and never count.

## Consequences
Known effect: CE rewrites Thing.Position's setter, so the region-move skip stands aside with CE. CEPP patches the same CE code, so our CE stage-1 speed-ups stand aside while CEPP is installed.

## References
Source/Rewrites.cs; CHANGELOG v0.74, v0.77.2
