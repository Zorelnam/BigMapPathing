# ADR-0009: Garbage collector: the restart option stays; the config button stays with honest text

- **Status:** Superseded: the restart option by ADR-0033 (removed v0.96.4), the config button by ADR-0087 (v1.0.56: it sets the server collector). Was: Accepted (v0.33; correction 2026-12-07; size choice v0.83)

## Context
Frequent gen0/gen1 collections cost ~6% of time. On Waylith/.NET 10, System.GC.Gen0Size in runtimeconfig is ignored and Gen0MaxBudget is accepted but changes little; only the DOTNET_GCgen0size environment variable at process start works, and no mod code runs early enough to set it.

## Decision
Keep the restart option: the mod restarts the game once at launch with DOTNET_GCgen0size (guard variable BIGMAPPATHING_RELAUNCHED), off by default. It is NOT redundant with the config button (Claude wrongly suggested that once; the player corrected it). The config button stays too: a test showed ~1/3 fewer small cleanups, so its text says that instead of '15x fewer'. Since v0.83 the restart size is selectable (16/32/64/128 MB per heap) because with 8 server-GC heaps 128 MB gives rare but 1.2-6.4 s cleanups.

## Consequences
Don't call a feature useless without a test. Pending: the 16/32 MB test decides the recommended size.

## References
Source/GcTuner.cs; claude/gc-and-allocations.md; claude/second-review-2026-12-07.md

## Amendment v0.96.3 (2026-12-09, player)
Sizes limited to 8 and 16 MB per heap (default 16; stored larger sizes become 16): 32, 64 and 128 MB gave longer
pauses for the same total time paused. The "without the option" baseline (4.4 % paused) was a single 75 s sample on
another day, so the test day now runs the Freezes test twice on the same colony, with and without the option.
The runtimeconfig button (Gen0Size/Gen0MaxBudget 128 MB) is unchanged and not in use on the player's PC.
