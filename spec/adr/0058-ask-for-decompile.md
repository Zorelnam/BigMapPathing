# ADR-0058: After a game update, ask the player to decompile it

Status: Accepted (2026-12-16, player's request)

## Context
The game updated from 1.7.5028 to 1.7.5041 on 2026-12-16. To answer "what does this new version change?", the session
diffed the old and new Assembly-CSharp.dll itself (a first IL diff script took over 20 minutes before a faster one
finished in about 40 seconds). The player said a decompile from them is faster.

## Decision
After a game update, ask the player to make a fresh decompile into `D:\Rimworld Mod claude project Decompiled files 1.7`
and work from it, instead of diffing the DLLs in the session. Replaces the older rule "tell the player when a fresh
decompile is needed".

## Consequences
- Questions about a new game version wait for the player's decompile.
- The IL diff tool (`~/game-5041/ildiff.py` in the 2026-12-16 session, not in the repo) stays a fallback when the
  player isn't around.
