# ADR-0064: Long pawn intervals catch up the need and hediff-giver beats (audit D1)

**Date:** 2026-12-21. **Status:** accepted.

## Context
The audit (D1) found that the game's needs (150-tick beat) and hediff givers (60-tick beat: hypothermia, heatstroke)
are gated by `IsHashIntervalTick(n, delta)`, which can say yes only once per `TickInterval` call. Deep wildlife LOD
(intervals up to 300), resting loners and herd release (one catch-up of ~600 ticks) therefore counted one beat where
the game counts several, while the settings text said hunger etc. "progress at the same rate". Checked in 1.7.

The audit offered: clamp the interval to 60 (exact for these beats, loses most of the trim's gain), catch the beats up,
or fix the text. 1.7 has about 100 beat-gated places (illness severity on 200, gas on 50, think tree on 30...), so no
option makes these trims exact.

## Decision
Catch up needs and hediff givers (the ones a player notices: hunger, rest, cold, heat) in `Beats.cs`, for pawns we
stretched only (never another mod's), and say plainly in the settings text what still runs less often. The trims stay
trims (off by default); the interval range is unchanged.

## Consequences
- A `Pawn.TickInterval` postfix (one set lookup while any pawn is marked).
- Illness progress, gas exposure and some mood/health events still run less often under these trims (documented).
