# ADR-0014: Replace the CE Performance Patch in stages, exact first

- **Status:** Accepted (2026-12-08, player's choice)

## Context
The player wants to drop CEPP (~35 toggles). Rebuilding it all at once is large and risky, and there was no battle data. The installed CE already contains some CEPP fixes.

## Decision
Stage 1 (v0.84): exact items that matter and are still present in the installed CE, plus battle timers in the combat profiler. Keep CEPP installed until our versions reach parity and a battle test confirms it; then remove it. Each later stage is chosen from battle data. Our CE patches stand aside while CEPP patches the same code (ADR-0007).

## Consequences
Status and the feature list: claude/ce-integration.md and spec/open.md.

## References
claude/ce-integration.md
