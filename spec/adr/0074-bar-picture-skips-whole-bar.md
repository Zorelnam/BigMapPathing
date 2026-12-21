# ADR-0074: The colonist bar picture skips the whole bar call on picture frames

Status: Accepted (2026-12-21, v1.0.38). Refines ADR-0071 and the v1.0.37 stand-aside.

## Context
v1.0.37 made the picture stand aside whenever any other mod patched the bar's drawing. On the player's list that
included Simple Baby Carry (a highlight postfix on the bar, a selection-bracket postfix on each portrait, a click
prefix) and Kindred (a void prefix and a postfix on the bar that draws its "risen" box only when the bar ran, a
tooltip postfix on each portrait), so the picture never ran for the player. v1.0.34-v1.0.36 had the opposite problem:
with only the portrait drawing skipped, other mods' portrait postfixes still drew on top of the picture.

## Decision
- On a picture frame our prefix (Priority.Last, after every other prefix) skips the game's bar code as a whole and
  redoes only its repaint bookkeeping: reorder groups, the click areas (`HandleClicks`, which does nothing else on a
  repaint), and clearing the highlight list (copied from 1.7.5041, pinned by CopyPins).
- The picture is finished and drawn in our finalizer, after every postfix, so what other mods draw after the bar is
  captured on redraw frames. Postfixes that draw only when the bar ran (Kindred) are then shown from the picture.
- Portrait postfixes (Simple Baby Carry, Kindred) aren't called on picture frames, so nothing is drawn twice.
- Stands aside only when another mod rewrites one of the bar's methods (transpiler) or has a prefix on a portrait or
  group frame that can skip it (checked in the prefix's IL: every return a constant true means it can't). Prefixes on
  the bar call itself run before ours and stay live; one that replaces the bar means ours never runs.
- [LFS] UI Rethemed - Colonist Portrait (a prefix that replaces each portrait) and [LTO] Colony Groups (replaces the
  bar) still mean no picture.

## Consequences
The picture runs on the player's list again. Mods whose postfix on the bar draws regardless of whether the bar ran
would draw on top of the picture on picture frames (none on the player's list).
