# ADR-0086: Hands-off mode (few pictures a second while nobody touches the game)

- **Status:** Accepted (player: "Yes, build everything", 2026-12-22; v1.0.56). Off by default, part of Maximum speed (5 a second after 20 s).

## Context
A frame costs 10-13 ms of the main thread at any frame rate, so 25-30% of each second in normal play isn't ticks (findings.md 2026-12-22).

## Decision
After N seconds (20) without mouse or keyboard at speed 3 or 4, the tick loop gets 1000/5 ms per frame less the usual drawing time. It ends when: input comes (checked after
every tick, so the game answers within one tick), a letter arrives, the map's danger rating isn't None, the game is paused or slowed, a test runs.
- Input is read with Windows' GetLastInputInfo, only while the game has the focus: work in other programs doesn't wake a game in the background. It never touches the game's
  message queue. Not on Windows: the game's own mouse and key state, once per frame.
- The engine's frame limit stays as it is and only the frames get longer. With a 5 FPS limit the engine would plan each picture 200-400 ms ahead and the first frames after a
  touch would come that late.

## Consequences
Estimate +27-35% TPS while it is on (model). What the game does once per frame comes at that rate: power and light connections after a building changes, interface animations. A
message the first time in a session says why the picture is choppy.

## References
Source/FrameCap.cs (HandsOff); Tests/pacetest; ADR-0088
