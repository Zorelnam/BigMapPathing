# ADR-0093: Command buttons are kept for a moment (option)

- **Status:** Accepted (v1.0.58, 2026-12-22). Trim, off by default; Maximum speed: 200 ms.

## Context
While something is selected, `GizmoGridDrawer.DrawGizmoGridFor` collects its command buttons again for every frame (`GetGizmos` of every selected thing with every mod's additions, and each designator that fits it). Test day of v1.0.57: 1.8-2.5 ms per frame with one
colonist selected, 9.6-13.6 ms and 2 MB of throwaway objects with many. How much of it is collecting and how much drawing isn't known yet; the interface profiler has a row for each now.

## Decision
`gizmoRefreshMs` (0 = off). The game keeps the list for the later passes of a frame and compares the selection; we let that also hold for the frames of the next N ms, by moving its own frame mark. Nothing else is copied or replaced. Collected again:
- for every event other than layout, repaint, mouse movement and scrolling, before it is handled, and in the frame after it: a click never meets an old button;
- in every frame while the mouse is on a button; an old button is never reported as the one under the mouse (range rings, hover actions);
- when the selection changes (the game's own comparison), and after screenshot mode.
Grouped buttons collect the others' targets again each time they are drawn, so those lists hold repeats while a button is kept; they are only read for a click or under the mouse, where the buttons are new.

## Consequences
Measured on v1.0.58: 1.8-1.9 -> 0.8-0.9 ms per frame with one selected, 9.6-13.6 -> 4.4-4.8 with many. The rest is drawing the buttons.
A button can turn grey, appear or change its picture up to 200 ms late. Bars on buttons (energy, psyfocus) still read their value for every frame. Tests/patchtest runs the hook on the game's real code: 30,000 frames with clicks, keys, selection
changes, hovering and screenshot mode.

## References
Source/ButtonRefresh.cs; the interface experiment (draw the whole interface less often) stays unbuilt: this should get most of its gain with less risk (not measured)
