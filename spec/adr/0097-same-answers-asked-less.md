# ADR-0097: The longer an answer stays the same, the less often it is asked

- **Status:** Accepted (v1.0.60, 2026-12-23, player: "yes, build all five"). Trims, off by default, Maximum speed: on (`workShareTicks` 2500, `bedCheckTicks` 15, `moodTurns` 3); `compatDroneStations` on Auto; `fastDrugCheck` is exact and on in every preset.
  Amended in v1.0.62 (audit of v1.0.61): what counts as an order, which refusals are remembered, clicks end the sharing.

## Context
Test day 22 Dec: of the 40 dearest kinds of work 24-29 found nothing in a whole session, for every colonist again and again: 60-74% of all search time (0.19 ms per tick). Kinds turned down before the search ("no such machine") were never remembered: 4.3-5.6 s of 21-22.5 per session, more than half of it one Exosuit question at 2 ms.
Sleepers ask on every tick whether the bed is still theirs (7 of the 19 us of a sleeper). A mood update looks for hundreds of kinds of thoughts (885 us). RimFactory's drone stations make and destroy a whole pawn per try (13-30 ms). Pocketing drugs: 113 us per job choice for an answer that is always no.

## Decision
- **Work (WorkSkip):** colonists share "nothing there". While the last three looks on this map (three different colonists: nobody looks twice in 600 ticks) found nothing within 600 ticks, a colonist whose own look found nothing too lets that stand, up to 2,500 ticks since his own look. He always looks for himself where he
  found work within the last day. A job found by anyone, every order and (v1.0.62) any click or key press end that until three have looked in vain again. Never shared: emergencies, doctoring, childcare, prisoners. A kind turned down before the search is remembered like a searched one if saying no took 10 us or more (v1.0.62),
  unless the colonist himself can't do it at the moment.
- **What is an order** (all memories start afresh): designations, blueprints, bills, a research project, something allowed again, zones; since v1.0.62 also a cell switched on in a roof, no-roof, snow, pollution or allowed area (not the home area, which grows by itself), and another allowed area only for a **colonist** and only if it
  is another one. Project RimFactory gives every drone its station's area once a second, and to each drone a station makes to look for work: until v1.0.62 that wiped everything here, on the player's colony all the time.
- **Beds (AskLess.BedCheck):** a sleeper asks every 15 ticks; at once when awake, carried, or the bed is gone.
- **Moods (ColonyFast):** thoughts a pawn doesn't have are looked for in turns, a third per update; all of them when the game asks for a fresh start.
- **Drone stations (Compatibility tab):** the station's own growing wait goes on growing, 570 to 2,000 ticks; a found job or any order brings the mod's own waits back.
- **Drugs (SmallFast, exact):** a policy with nothing to carry is recognised first.

## Consequences
- New work that nobody ordered (something dropped, dirt) can be noticed up to about 600 ticks later than with the work memory alone. In the test: 534 ticks at most, 315 without sharing.
- What can still wait the whole 2,500 ticks: work that comes by itself, that only one colonist can do and that he hasn't done within a day, while three others looked in vain.
- A sleeper leaves a bed that isn't his any more up to 15 ticks late; a new mood shows up to 300 ticks late.
- Quick refusals (about 30 kinds: "the roof area is empty", "nothing is damaged", "he is no mechanitor") are asked in every search again, about 1 us per search together. In v1.0.60 and v1.0.61 they were remembered, also in Balanced, and could hold a repair back by up to 10 seconds for nothing.
- Tests/worktest: 54% fewer looks per search, 67% for kinds without work; with a click every 1600 ticks 52%, every 400 ticks 45%; stations look 30 times a day instead of 105. In the game nothing of it worked with drones on the map until v1.0.62; how much it brings there isn't measured yet.
- The drones themselves are no colonists and don't use the memory.

## References
Source/WorkSkip.cs, Source/AskLess.cs, Source/ColonyFast.cs (MoodFast), Source/SmallFast.cs, Tests/worktest; the player's "yes" to "the same idea for sleepers' bed checks, moods, drone stations"
