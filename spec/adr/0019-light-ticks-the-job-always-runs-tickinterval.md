# ADR-0019: Light ticks: the job always runs, TickInterval is never touched

- **Status:** Accepted (v0.6, extended v0.19/0.22/0.84)

## Context
Most pawns on a huge map are calm off-screen animals; skipping whole ticks breaks jobs and needs.

## Decision
Light-tick LOD skips only parts of Pawn.Tick that can't matter for the pawn's state (verbs, stance, equipment, sounds, effecters); the job tracker, health (if hediffs), comps on their beat and movement still run every tick; TickInterval (needs, mind, guest) is never touched. Any change in eligibility gives full ticks at once. Same machinery for far hostiles, downed animals and (v0.84) idle prisoners. Herds go further (followers off the tick list) and are the riskiest code.

## Consequences
These are trims (off by default).

## References
Source/WildlifeLod.cs, Source/HerdLod.cs
