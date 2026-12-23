# ADR-0101: What ends the work memory: orders, settings, and work that makes other work

- **Status:** Accepted (v1.0.63, 2026-12-23), from the audit of v1.0.62. Collects the rules of v1.0.25 to v1.0.62 in one place.

## Context
The work memory (WorkSkip, a trim) skips kinds of work that found nothing: for the colonist himself 600 ticks (Balanced, Maximum speed), up to 1,500 while the game's list hasn't changed and up to 2,500 while others find nothing either (Maximum). It is only as good as its knowledge of what makes new work.
Until v1.0.62 it never lasted longer than a second on the player's colony (ADR-0100), so its gaps didn't show. Then the outside review found two:
- **Building.** The game looks for frames to finish (80) before material to bring to frames (70) and to blueprints (60). A builder finds no frame, brings the steel, and still remembers "nothing to finish". A single wall took almost twice as long, in every version since v1.0.25 on colonies without RimFactory's drones.
- **Settings.** What a stockpile takes, another crop, a transport pod's load, a bill switched on in the bench's list: orders for the player, nothing for the memory.

## Decision
Everything that is remembered ends with:
- **Orders:** designations, blueprints, bills, another research project, something allowed again (only if it was forbidden), zones, a cell switched on in a roof, no-roof, snow, pollution or allowed area (not the home area, which grows by itself), and another allowed area for a **colonist** (Project RimFactory gives its drones theirs again once a second).
- **Settings, by one general rule:** a click that *can* change a setting counts as an order, from the frame after it (the interface acts after a frame's ticks). That is a click on a dialog, on a table of people, animals or mechs, or on a tab, menu or button of whatever is selected, unless only free colonists are; Enter or Escape while a dialog is open; a button by its key;
  anything placed or aimed at on the map. Not: a click on the map, a colonist's own tabs and buttons, camera keys.

What is remembered **about building sites** (kinds of work that go through the game's list of frames) ends for everybody when material goes into a frame or a blueprint becomes one. Nothing else does then.

The longer memory ("the list hasn't changed") doesn't hold for kinds that get their work from a change inside a thing the player or a colonist makes: building sites, bills, fuel, transport pods, portals.

Any other click or key press still ends only the sharing (ADR-0097).

## Consequences
- A building is finished as soon as without the memory (`worktest`: seven projects, 60 runs each, with Balanced and with Maximum speed, all finished on the same tick; the test fails with v1.0.62).
- While the player works in windows, colonists look as often as the game would. Per search, with 20 people: 55 kinds without the memory, 8 with it while nothing changes, 16 with a setting changed every 1,000 ticks.
- Work that comes by itself is still noticed up to 600 ticks late by a colonist who has just looked: something dropped, dirty or damaged, an empty turret, new material, a cell just harvested. The tooltip says so.
- **Another pair like building** (a kind that comes earlier and gets its work from a later one) would have the same fault. The 153 kinds of the game and its expansions have no other strong one; think of it when a mod adds some.

## Rejected
- A hook for every setting: dozens in the game, more in mods, and a new one in every update.
- Forgetting everything with each delivery, or with each new stack of material: with several builders, or a harvest, nothing would be left.
- Leaving the building kinds out of the memory: they are looked at in every search of every colonist, also when nothing is built for days.

## References
Source/WorkSkip.cs (Order, Frame, Sets, AtSites), Source/AskLess.cs (DroneStations), Tests/worktest (Building, Settings), spec/audit-2026-12-23-v1062/VERDICTS.md
