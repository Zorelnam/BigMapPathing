# Big Map Pathing: instructions for every session

This repo is the memory of the project. Conversations get summarised and details get lost; this folder must not.

## Before doing anything
1. Read `spec/README.md`, then `spec/rules.md` (the player's standing rules: they override defaults).
2. Skim `spec/adr/` titles. Before changing anything an ADR covers, read that ADR. Don't silently reverse one.
3. Read `spec/open.md` for what is pending (tests the player was asked to run, deferred decisions).
4. Check `spec/features.md` before building something: it may already exist, have been removed, or been rejected
   (the "Rejected" section lists ideas we decided against and why).
5. Before hooking any method: `python3 Tools/gen_patchmap.py`, look the method (and the data it touches) up in
   `spec/patchmap.md` and `spec/overlaps.md`. If one of our features is already there, read it and add a row to
   overlaps.md explaining the combination, or drop the idea (ADR-0025). If a memory depends on the event: who fires it by
   itself, in the game and in the active mods (ADR-0100)?

## While working
- A new decision, a reversal, or a "no" from the player → a new ADR (`spec/adr/NNNN-title.md`, next number), and a
  line in `spec/adr/README.md`. Superseded ADRs keep their file; mark them "Superseded by NNNN".
- A new Compatibility-tab patch → add it to `CompatAuto.Entries` (packageId it needs, mods that already do the same
  job) so it switches itself on/off (ADR-0026).
- A new or removed feature → `spec/features.md`. Settings changed → `python3 Tools/gen_settings.py`.
- A measurement or a fact about the game's code → `spec/findings.md` (short) and the long version in the claude.ai
  project docs (`claude/*.md`).
- Every release: CHANGELOG.md entry, `spec/open.md` updated, `python3 Tools/bugcheck.py` clean, `Tools/run_tests.sh` passing,
  `python3 Tools/gen_settings.py` and `python3 Tools/gen_patchmap.py` re-run (new ⚠ rows explained in overlaps.md),
  `python3 Tools/doccheck.py` clean, and the claude.ai project docs refreshed (`claude/spec-index.md`, a short write-up).

## Quick facts (details in spec/environment.md)
- Build: `./build.sh` (Linux, Roslyn csc against the game's .NET 10 DLLs, Harmony and CombatExtended.dll).
- Bug checker: `python3 Tools/bugcheck.py` (rules R1-R10; deliberate exceptions marked `// bugcheck: ok Rn reason`).
- Commit messages end with the Co-Authored-By / Claude-Session lines the session gives.
