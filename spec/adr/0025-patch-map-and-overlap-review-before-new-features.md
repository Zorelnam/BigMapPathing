# ADR-0025: Patch map and overlap review before new features

- **Status:** Accepted (2026-12-08, player's request)

## Context
The mod hooks ~340 game methods from ~68 feature classes. The player wants to stop adding features that conflict with
or overwrite each other for no gain. Ten methods are already hooked by two or more of our own features (all
intended), and several features work on the same data through different methods.

## Decision
- `Tools/gen_patchmap.py` generates `spec/patchmap.md` from the source: every hooked method with the features and
  hook kinds, ⚠ where two or more of our speed-ups/trims share a method, and a list of hooks only resolvable at run
  time (profilers mostly). Hand-maintained `KNOWN` entries in the script cover the few loops it can't read.
- `spec/overlaps.md` (hand-written) explains every ⚠ and every linked-data overlap and why it is safe.
- Before building a feature: regenerate the patch map, look up the methods it would hook and the data it would
  touch, read the existing features there, and add an overlaps row (or drop the idea). Every feature of the mod is
  in `spec/features.md`; every setting is mapped to a feature there.

## Consequences
New patches must be readable by the generator or added to `KNOWN`. Releases regenerate patchmap.md and settings.md.

## References
spec/patchmap.md, spec/overlaps.md, spec/features.md, Tools/gen_patchmap.py
