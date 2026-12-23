# Audit of v1.0.61 (23 December 2026): verdicts

`audit.md` is the review as the player sent it. Each item was checked against our code, the 1.7.5041 decompile, the player's own data and RimFactory's code before anything was changed. "Fixed" = v1.0.62, tested outside the game only. **All seven findings are right.** Checking the
first two against the player's data turned up a larger fault the review had missed (below): on his colony the work memory had never lasted longer than a second.

| # | Verdict | What was done / why |
|---|---|---|
| 1 painted areas are no orders, refusals remembered (Balanced too) | **Right** | Roof, no roof, snow, pollution and allowed areas count as orders when a cell is switched on. The home area doesn't: it grows by itself with every building. And only refusals that took 10 us or more are remembered. In his data (22 Dec) about 30 kinds refuse in 0.2-5 us, the others in 18-2,000 us; the quick ones are 19-29% of all refusals and 0.2-0.3% of their time, so remembering them saved nothing |
| 2 one colonist's "no" counted for the map | **Right** | The kinds in question (repair a mech, hunt, harvest, CE's gun attachments and turrets) all refuse in under 5 us, so the limit of finding 1 takes them out. For what can't be seen in the code (work only one colonist can do) any click or key press now ends the sharing until three have looked in vain again: a new attachment, a bill for one colonist, anything set by hand is a click. The gain stays: with a click every 6000/3000/1600/800/400/200 ticks 54/53/52/49/45/34% fewer looks, 55% without. What is left, and said in the text: work that comes by itself, that only one colonist can do and that he hasn't done within a day, can wait up to 2,500 ticks after his own last look |
| 3 drone station keeps the long wait | **Right** | Switching off the option or the work memory brings the mod's own longest wait back at once |
| 4 X-ray goes on in the menu | **Right** | Leaving the game ends it; the text file, the log and the message say "cut short because the game was left"; it is finished in the main menu. Nothing after that is counted. One that hasn't started yet still waits for a game to run (it can be asked for in the main menu). The small text files go with their recordings |
| 5 self-check forgives silently | **Right** | Better than counting them: nothing is forgiven any more. While a container, a trade ship or a resurrection is in the middle of its change, every question walks the containers as the game does. So a difference found outside of that is always a real one, and one is enough |
| 6 bar setting above 700 ms | **Right** | The limit counts where the value is read |
| 7 "(exact)" on the world section | **Right** | One sentence in the tooltip and one in Vanilla-safe's |
| Idea: draw people less often when zoomed far out | Arithmetic right, not worth it here | In 78 zoomed-out windows of his data there were about 6 living pawns in view, 0.39 ms per frame before v1.0.60 (which already draws a third of them). At most 0.08 ms per frame. The crowd of 22 Dec (244 pawns, 12 ms per frame) was at a normal zoom. In open.md, on the shelf |
| Texts | Right | Tooltips of the work memory and the sharing, ADR-0097, the changelog |
| "RimFactory's drones aren't colonists, so they don't spoil the shared memory" | **Wrong, and the most important line of the review** | See below |

## Found while checking: drones wiped the memory once a second
Since v1.0.25 a new allowed area for a pawn counts as an order. Project RimFactory gives every drone on the map its station's area again every 60 ticks (`Building_DroneStation.Update_droneAllowedArea_forDrones`), and each drone a station makes only to look for work gets it too (`Pawn_Drone.SpawnSetup`).
Our hook looked neither at whose area it was nor whether it changed. So with a drone out, everything was forgotten once a second:
- the work search memory (Balanced and Maximum) and its longer version (Maximum),
- the sharing of v1.0.60 (needs three looks within 600 ticks),
- the longer waits of the drone stations themselves: the station's own new drone reset them, so that option never did anything,
- the refuelling wait of v0.93.

That follows from both mods' code; his save has a caretaker, a construction and a grower station, and 2 to 37 drones were out in every session. His data fits: of seven hauling kinds that never found anything 91-100% of all looks went through in the 18 sessions of 21 and 22 Dec (the drones' own looks,
which never use the memory, included). Before v1.0.25 the same memory was wiped by every split stack. So on this colony it has hardly ever worked, and nobody saw it, because no report said so.

Now only a colonist who gets another area counts. `worktest` lets a station and its drones do what they do in the game (it failed before the fix). And every test summary and the Tools tab now say how many looks were left out and what wiped the memory how often (ADR-0100).

A drone is a "colony mech" for the game (`fleshType` Mechanoid) but not a colonist (`intelligence` ToolUser): a filter for "colonists and mechs" would have let them through again.

## Also found
- Another mod's own "no" in front of the game's check was timed from the kind before it and could be remembered. It isn't any more. None of the active mods does this.
- `pacetest` needed a stand-in for the new per-frame call.
