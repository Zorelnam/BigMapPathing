# ADR-0070: Beauty and full-storage memos made exact

Status: Accepted (2026-12-21). Audit K8, built at the player's request. Supersedes the "lags on purpose" part of the
two memos' labels (ADR-0063 listed them as E~).

## Context
The beauty memo kept a cell's beauty up to 500 ticks and the storage memo kept a "full for every item" cell up to 250
ticks, because some changes weren't hooked. Their self-checks only reported.

## Decision
Checked against 1.7.5041 what each answer reads, and hooked every change:
- CellBeauty reads the cell's room (PsychologicallyOutdoors: roofs and regions, already bumped), its roof (SetRoof,
  now also RemoveRoofUnsafe), terrain (DoTerrainChangedEffects, now also SetUnderTerrain, RemoveGravshipTerrainUnsafe,
  ResetGrids), pollution (SetPolluted, new), and each beauty-relevant thing's Beauty stat. That stat comes from the def,
  stuff (SetStuffDirect, new), quality (CompQuality.SetQuality, new), comps' stat offsets/factors and the stat's parts
  (Quality, ContentsBeauty). Things whose beauty can change otherwise are never cached: IBeautyContainer, a class with
  its own GetBeauty, a comp overriding GetStatOffset/GetStatFactor(StatDef) (checked per type), multi-cell things,
  corpses; a minified thing is judged by its inner thing.
- If a mod adds parts, factors or a worker to Beauty/BeautyOutdoors, the memo can't see every change: it keeps the
  500-tick limit and says so in its tooltip and the log.
- NoStorageBlockersIn reads the things in the cell, their stack sizes and the edifice's MaxItemsInCell. The game's
  stack shrinks on spawned things outside SplitOff/TryAbsorbStack (CompDissolution.TriggerDissolutionEvent,
  TendUtility.DoTend, PsychicRitualToil_InvokeHorax.ConsumeRequiredOffering) now bump; a building whose MaxItemsInCell
  is its own code is never remembered as full. No age limit.
- Both memos got a self-check guard: any difference with the game's answer turns the memo off for the session
  (mods that change stack sizes or beauty their own way are caught there).

## Consequences
Same answers as the game (exact). Slightly fewer cells cached (containers, linked furniture, items with weapon traits).
