# ADR-0035: Remove the CE Performance Patch from the player's mod list

- **Status:** Accepted (2026-12-09 19:54; player delegated the choice: "I trust you to make the best choice")
- **Related:** ADR-0034 (our versions of CEPP's exact ideas), ADR-0014 (keep CEPP until parity is measured)

## Evidence (CE battle tests only, v0.97.1, 2026-12-09 19:35 with CEPP / 19:43 without, ours on)
Bullet tick 47 µs with CEPP vs 45 µs ours (80 µs with neither); hit checks 26 vs 22 µs. All CE roots 0.222 vs
0.245 ms/tick. The remaining ~0.02 ms/tick is mostly CEPP's trims (pawns re-aim ~5× less often: TryStartCastOn 1.9k
vs 10.4k calls), which change behaviour, plus the cover search (186 vs 273 µs per call). Self-checks clean.

## Decision
Parity reached on everything exact (ADR-0014's condition). Remove CEPP: one mod less patching CE, no behaviour-changing
trims running by default (ADR-0001), and our Compatibility-tab CE patches (ammo, lighting, suppression) switch on by
themselves (Auto). CEPP's trims are not rebuilt. CE combat is now ~0.25 ms/tick in a 46-pawn fight, a small share of a
tick, so further CE work is limited to the raiders' shooting-position spikes (3-20 ms each) once they are timed inside.

## Consequences
CEPP adds a GameComponent (GameComponent_CeppDiag) and a MapComponent (MapComponent_CeppSuppressIcons); saves made with
it log a "could not find type" error for them once per load until the save is re-saved. Harmless; the game skips them.
The test day's repeat battle stops switching CEPP off when it isn't active (it already checks ModsConfig.IsActive).
