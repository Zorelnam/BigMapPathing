# ADR-0092: The steady frame rate may drop while drawing is heavy (option)

- **Status:** Accepted (v1.0.58, 2026-12-22). Off by default; Maximum speed: down to 20 FPS. Amends ADR-0088.

## Context
Steady frame rate holds 30 FPS; drawing takes its time out of every frame, ticks get the rest. That is about 6 ms of 33 in normal view, but on the test day of v1.0.57 it was 14.5 ms with the map zoomed all the way out (6,700 draw calls: map 6.4, interface 2.6,
engine about 5.5) and 19-23 ms with 200 pawns in view. Session 2 was zoomed out from 17:24 on: 194 TPS instead of 230. The main thread is what is busy, not the graphics card. ADR-0088 only guarantees ticks
44% of the main thread's time.

## Decision
`steadyFpsLowest` (0 = off). When ticks run out of time in most frames, the frame rate goes to the highest step of 5 at which drawing leaves ticks 70% of the time, not below the number set. When ticks reach the game speed with less, they
get what they use plus 15%, so the frame rate doesn't hop: the first version did in the test (speed 2 in a fight: reached at 20 FPS, not at 30). Up again only with a tenth to spare. At most one change per second. The engine's own
frame limit is set, so the pictures stay evenly spaced.

## Consequences
From the measured times: zoomed far out about 26% more TPS, 200 pawns in view about 48%, all of session 2 about 12%, session 1 nothing. Measured on v1.0.58: ticks got 63% of the time at 18 ms of drawing (about 45% at fixed 30 FPS), no hopping; at 27 ms the 20 FPS limit is reached and they get 44-45%. The picture is less smooth in those moments; that is why it is an option.
Real-time test: Tests/pacetest (20 FPS and 35 ms of ticks at 14.5 ms of drawing; back to 30 at 6 ms; no hopping; 30 while paused).

## References
Source/FrameCap.cs (Step)
