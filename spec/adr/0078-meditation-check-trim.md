# ADR-0078: Meditation stop check every N ticks (trim, off by default)

Status: Accepted (v1.0.43, 2026-12-21)

## Context
Test day 21 Dec (v1.0.42, 18 colonists): meditation costs ~97 us per meditating colonist per tick (0.33 ms/tick
with 3-4 meditating). About half is the toil's FailOn lambda (JobDriver_Meditate `<MakeNewToils>b__16_2`):
`!CanMeditateNow(pawn) || !SafeEnvironmentalConditions(pawn, cell, map)`, 49 us per call, mostly
Region.DangerFor -> Pawn.SafeTemperatureRange (ComfyTemperatureMin/Max stats; the game keeps them one tick).
No exact fix: the safe range depends on apparel, hediffs, genes, traits and mod stat parts, with no change signal
(the existing comfyTempMemo is within-tick for the same reason).

## Decision (player: "BOTH", 21 Dec)
A trim, off by default, Maximum speed preset = 30 ticks: the lambda runs every N ticks per pawn (IsHashIntervalTick,
spread over pawns); on other ticks it answers "don't stop". The lambda is found by its calls (CanMeditateNow and
SafeEnvironmentalConditions, instance bool method of JobDriver_Meditate), not its compiler name; if it isn't found
the trim isn't used. Hooked only while on (ADR-0068).

## Consequences
A meditator can notice danger, exhaustion or hunger up to N ticks late (30 ticks = half a game second). Psyfocus,
joy, learning and job length unchanged. Expected saving ~0.15 ms/tick while 3-4 colonists meditate.

Also decided the same day: no timers inside job choice. The work-giver profile (work_givers.csv) already shows it:
work searches 2.9 ms each, ~0.24 ms/tick, spread over 40 work kinds; the largest is Exosuit Framework's carry-pilot-
to-gantry (~0.06 ms/tick, ~0.09 with its other gantry givers). Nothing worth a patch yet.
