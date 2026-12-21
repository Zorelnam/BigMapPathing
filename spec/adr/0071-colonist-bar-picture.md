# ADR-0071: Colonist bar drawn as a picture (experimental interface trim)

Status: Accepted (2026-12-21). Audit K6, built at the player's request ("it would need visual checking from you").
The preset part is superseded by ADR-0073 (v1.0.35: in Balanced and Maximum after the player's visual check).

## Context
The v1.0.30-31 runs showed drawing, not the simulation, holding TPS down at ~30 FPS. The colonist bar cost ~0.4 ms per
frame (including our now-removed groups).

## Decision
- Off by default, Interface tab, hooked in only while on (UiHooks). Interval 100-1000 ms.
- On a repaint frame the game's bar code runs into a screen-size RenderTexture every N ms; in between its drawing calls
  (DrawColonist, DrawGroupFrame, the weapon icon) are skipped and the picture is drawn instead. Every other part of the
  bar code (clicks, reorder groups, the highlight list) still runs every frame.
- Drawn live while the mouse is over the bar, while something is dragged, or while a colonist is highlighted; redrawn
  at once when the selection, the current map, world view, screen size or the bar's layout changes.
- Vanilla-safe switches it off; other presets leave it as the player set it, since it needs the player's eyes.
- Unknown until the player checks: whether see-through edges look the same (the picture is drawn with alpha blending
  twice) and whether the picture is the right way up on this graphics backend. An error turns it off (ErrorGuards).

## Consequences
Up to N ms lag for mood bars, icons and drafting marks in the bar. If it looks wrong, it is removed rather than patched.
