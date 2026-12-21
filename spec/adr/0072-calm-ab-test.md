# ADR-0072: Calm A/B speed test inside one game

Status: Accepted (2026-12-21). Audit K2 and the remaining parts of G6, built at the player's request.

## Context
Speed comparisons across two launches were swamped by the colony's state (the 2026-12-21 morning run had a raid),
ran a fixed real time instead of fixed game ticks, had profilers on and no warm-up cut. A common random seed was
rejected (1.7 Rand.Seed logs an error unless a state is pushed).

## Decision
- A "Calm A/B speed test" button in the mod settings, Tools tab, under the "Run a test now" row (next to the other automated tests), shown while a game is loaded; dev mode not needed.
- While it runs: storyteller and autosaves held (prefixes at Priority.First, own Harmony id, removed at the end);
  profilers and logs off except the speed log; Superfast enforced.
- Blocks of 2,500 game ticks: one warm-up block, then A B B A A B B A (ABBA cancels slow drift). The first 250 ticks
  after each switch are not counted. A = the player's settings with the Vanilla-safe preset's values; B = the
  player's settings. Settings are switched in memory (Presets.Use), never written to the settings file, and put back
  at the end, on Stop, or when the game is left.
- Result per block (TPS over counted ticks / real seconds while unpaused at Superfast, FPS, "at the speed cap" when
  TPS >= 95% of the speed's target, interrupted blocks marked), medians and the difference, in calm_ab.txt and the log.
- Options that need a restart to change (noted in their tooltips) are not switched by this test.

## Consequences
The game is changed (about nine game hours with no events): the player must not save afterwards (said in the message).
