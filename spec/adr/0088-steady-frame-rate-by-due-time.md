# ADR-0088: Steady frame rate plans by the picture's due time

- **Status:** Accepted (player: "Yes, build everything", 2026-12-22; v1.0.56). Replaces the controller of v0.50/v1.0.28 (audit E2, E3, E5); E1 and E4 stay.

## Context
Waylith gives every picture a time to appear when its frame starts: one frame length after the last picture's, or one from now if that has passed (EngineApplication.NextPresentTime). The main thread may run one
picture ahead, then it waits for the render thread. The reported frame length is the distance between those times, so a late frame is invisible until a whole one is lost. Our controller judged by it:
1. **Quiet play:** it gave ticks more time until a picture was dropped, over and over. Simulated: three of four pictures late, 8 dropped per 5 s (measured 7-12), 28.2 FPS instead of 30.
2. **Moving the camera** (smooth camera, on in Balanced and Maximum speed): ticks got at most half their usual time while the camera moved, and the rest of the frame was spent waiting: 17 of 33 ms in the windows of 22 Dec where it moved all
   the time, TPS 250 instead of ~350. Over whole test sessions of 22 Dec that cost 0-14%; the more one looks around, the more.
3. **Big fights:** when the graphics card, the render thread or drawing itself takes longer than a frame length, every picture is late whatever the ticks do. The controller kept cutting their time; and once the
   camera moved, that low value was frozen and halved again: one tick per frame. Seen on 22 Dec 12:40 (TPS = FPS = 24-26 for 20 s, tick time 14 -> 5 ms) and on 15 Dec 19:17 (TPS = FPS = 30.0 for 65 s with 4-5 ms ticks).

## Decision
Ticks end when half a frame length is left before the picture's due time, less the usual time for drawing and interface (an average, measured from the end of the ticks to the engine's
FrameEnqueued event). The due time is read from EngineApplication._nextPresentAt. No feedback loop: a frame that ran over leaves less for the next one. If the engine's fields can't be read, ticks get a fixed share of the frame.
- **Waiting is free time.** The time from handing a frame over (FrameEnqueued) to starting the next (PrePollEvents) is measured. More than 2 ms after a frame whose ticks were stopped by the budget: ticks
  get what they took plus that wait; it shrinks by 3% per frame until a wait shows again.
- **Heavy drawing doesn't starve ticks.** From half a frame length of drawing on, ticks are guaranteed a share, rising to 0.8 x the drawing time at three quarters. The frame rate gives way.
- **Moving the camera changes nothing** with steady frame rate on. The pictures are evenly spaced with full ticks, and a frame that is ready earlier only waits longer for its turn (the main thread may run just one picture ahead).
  Without steady frame rate the smooth camera option works as before.

## Consequences
Real-time test with the real code (`Tests/pacetest`): 30.0 FPS and no dropped pictures in quiet play, for 2-3% fewer TPS than before (more pictures are really drawn); with the slow graphics card 23.7 FPS and 27 ms of ticks per
frame instead of 6 (one tick), at the same frame rate; with 28 ms of drawing 22 FPS and 18 ms of ticks instead of 9. In play: not measured yet. speed.csv has new columns: `notReady` (pictures handed over after their time), `handsOffFrames`,
`afterTicksMs` (drawing and interface), `waitForPictureMs`, `drawCalls`, `forcedSlowPct`, `pausedPct`. In the next raid they show whether the main thread draws or waits.

## References
Source/FrameCap.cs (FrameCap, FrameClock); spec/findings.md 2026-12-22
