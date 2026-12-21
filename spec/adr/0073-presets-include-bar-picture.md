# ADR-0073: Presets include the colonist bar picture

Status: Accepted (2026-12-21, v1.0.35). Player: "make sure all of our preset options are updated to use all of our
features". Supersedes the preset part of ADR-0071.

## Context
ADR-0071 left the colonist bar picture out of Balanced and Maximum until the player had looked at it. On 2026-12-21 the
player tried it and couldn't tell it from the normal bar. A check of every setting against the presets found it was
the only speed option no preset set. Everything else not set by a preset is left out on purpose:
- profilers, logs, tests and the speed readout (ADR-0005);
- Compatibility-tab entries, which follow the mod list (Auto, ADR-0026);
- world-size sliders (fewer animals or plants, corpse clean-up), game-speed multipliers, never slowing down and the
  real-time autosave: these are gameplay choices, not speed-ups;
- camera, pawn markers and tidy-screen options (their own tab, ADR-0046; not speed);
- self-checks and watched mode (safety, on by default);
- herd sub-settings, which keep their defaults.

## Decision
Vanilla-safe sets the colonist bar picture off, Balanced redraws it every 250 ms, Maximum every 500 ms (the same
pattern as the portrait limit, 1 s and 2 s). The Vanilla-safe tooltip now says that beauty values are remembered
for a while only when a mod makes beauty change on its own (ADR-0070).

## Consequences
Settings that matched Balanced or Maximum show "custom" until the preset is pressed again.
