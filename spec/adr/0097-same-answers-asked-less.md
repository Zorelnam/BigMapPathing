# ADR-0097: The longer an answer stays the same, the less often it is asked

- **Status:** Accepted (v1.0.60, 2026-12-23, player: "yes, build all five"). Trims, off by default, Maximum speed: on (`workShareTicks` 2500, `bedCheckTicks` 15, `moodTurns` 3); `compatDroneStations` on Auto; `fastDrugCheck` is exact and on in every preset.

## Context
Test day 22 Dec: of the 40 dearest kinds of work 24-29 found nothing in a whole session, for every colonist again and again: 60-74% of all search time (0.19 ms per tick). Kinds turned down before the search ("no such machine") were never remembered: 4.3-5.6 s of 21-22.5 per session, more than half of it one Exosuit question at 2 ms.
Sleepers ask on every tick whether the bed is still theirs (7 of the 19 us of a sleeper). A mood update looks for hundreds of kinds of thoughts (885 us). RimFactory's drone stations make and destroy a whole pawn per try (13-30 ms). Pocketing drugs: 113 us per job choice for an answer that is always no.

## Decision
- **Work (WorkSkip):** colonists share "nothing there". While the last three looks on this map (three different colonists: nobody looks twice in 600 ticks) found nothing within 600 ticks, a colonist whose own look found nothing too lets that stand, up to 2,500 ticks since his own look. He always looks for himself where he
  found work within the last day. A job found by anyone and every order (also choosing a research project, new) make all look again. Never shared: emergencies, doctoring, childcare, prisoners. A kind turned down before the search is remembered like a searched one, unless the colonist himself can't do it at the moment.
- **Beds (AskLess.BedCheck):** a sleeper asks every 15 ticks; at once when awake, carried, or the bed is gone.
- **Moods (ColonyFast):** thoughts a pawn doesn't have are looked for in turns, a third per update; all of them when the game asks for a fresh start.
- **Drone stations (Compatibility tab):** the station's own growing wait goes on growing, 570 to 2,000 ticks; a found job or any order brings the mod's own waits back.
- **Drugs (SmallFast, exact):** a policy with nothing to carry is recognised first.

## Consequences
- New work that nobody ordered (something dropped, dirt) can be noticed up to about 600 ticks later than with the work memory alone. In the test: 487 ticks at most, 375 without sharing.
- A sleeper leaves a bed that isn't his any more up to 15 ticks late; a new mood shows up to 300 ticks late.
- Refusals count as looks although a few of them are about the colonist (a hunter without a weapon): the worst case is the 2,500 ticks above.
- Tests/worktest: 55% fewer looks per search, 68% for kinds without work; stations look 30 times a day instead of 105. Estimate for all of it 4-6% of a quiet tick, not measured in the game yet.

## References
Source/WorkSkip.cs, Source/AskLess.cs, Source/ColonyFast.cs (MoodFast), Source/SmallFast.cs, Tests/worktest; the player's "yes" to "the same idea for sleepers' bed checks, moods, drone stations"
