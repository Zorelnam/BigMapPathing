# Big Map Pathing: the Combat Extended hooks compared with CE's code

- **Reviewed:** `main` at commit `5c70b34` (v1.0.50), 2026-12-22. None of the files covered here changed between v1.0.48 and v1.0.50.
- **Compared with:** Combat Extended's public repository.
  - Release `v1.6.7.4.0`, commit `979aed6f0d` (Oct 12, 2026). Your notes (`findings.md`, lines 164 and 187) name this as the version in use.
  - Branch `Development`, commit `6101cfe05` (Dec 19, 2026), 175 commits later. CE line numbers are for this one.
- **For:** the main Claude Code session. This is a review and holds no patches.
- **Nothing was built, measured or run in the game.** Labels:
  - *Confirmed*: follows from both sides' code.
  - *Unmeasured*: the mechanism is confirmed, the gain is not known.
  - *Reasoned*: based on your earlier measurements or a small model, named each time.

---

## 1. Summary

The CE speed-ups do what they say. Lighting, suppression, ammo, loadout reuse, new maps and the turret beat all match CE's code, in the release and in Development. **I found one real bug, and it costs speed, not correctness.**

**Do first**

1. **CE-1: the muzzle-flash half of "skip empty grids" never switches on.** It looks up a CE type under a name that doesn't exist, and gives up without a message. Every save still writes that grid. The comment in `SaveTrims.cs` puts it at 793 ms on a 1000x1000 map. The log can confirm it in seconds.

**Best speed idea**

2. **CE-S1: loading a map pays the same slow insertion that `CEDefer` removes from new maps.** On a 1000x1000 map with many loose chunks this could be seconds per load. At 325x325 it is probably around a tenth of a second. Measure before building.

**Closed:** BUG-3 from the first audit. The 15-tick turret beat is safe with this CE, subclasses included.

| ID | What | Where it applies | Label | Weight |
|---|---|---|---|---|
| CE-1 | Muzzle-flash grid is never skipped when saving | Always, with CE | Confirmed | Medium on large maps |
| CE-2 | "Loading gives the same result" isn't quite true for flashes | Once CE-1 is fixed | Confirmed | Low, but touches the save rule |
| CE-S1 | Slow sorted insertion while loading | Loading, large maps | Mechanism confirmed, gain reasoned | Possibly seconds at 1000x1000 |
| CE-S2 | Armor worked out per bullet, per pawn, per tick | Battles | Mechanism confirmed, unmeasured | Maybe above your bar during fights |
| CE-S3 | Danger grid never needs saving | Saves during a fight | Confirmed | Small |
| CE-S4 | Loadout score only needed when nothing better wins | Job choice | Confirmed | Below your bar today |

---

## 2. Bugs

### CE-1. The muzzle-flash grid is never skipped

- **Mod:** `Source/SaveTrims.cs`, lines 47-49.
- **CE:** `LightingTracker.cs`, line 53.
- **When:** every save with Combat Extended loaded. The option is on by default.

**What happens**

1. The mod asks Harmony for the type `CombatExtended.MuzzleRecord`.
2. In CE that type is private and nested *inside* `LightingTracker`. Its full name is `CombatExtended.LightingTracker+MuzzleRecord`. It has been nested since the file was first written, in July 2021.
3. `AccessTools.TypeByName` tries the exact full name, then the short name. The short name is `MuzzleRecord`, without the namespace, so neither matches. It returns null. I read this in Harmony 2.3.6, 2.4.1 and the current source. I don't know which version you run, but all three agree.
4. The `if` on line 49 then skips the whole block. The `else` with the warning is *inside* that block, so nothing is logged.

The danger grid is hooked separately and works.

**Effect:** the largest CE grid is still written on every save, one entry per map cell. The Compatibility tab promises about 1 s saved for both grids. In fact only the danger grid's part (230 ms by the same comment) is saved.

**Check it now, without building:** find this line in the log: `Skip empty save grids: N grids watched`.

| Mods loaded | N should be | N if I'm right |
|---|---|---|
| Combat Extended only | 2 | 1 |
| Combat Extended and Vanilla Gravship Expanded | 3 | 2 |

**Direction**

- Take the type from the array field (`muzzle_grid`) instead of looking it up by name. That can't go stale.
- Log a line when a type isn't found while CE is loaded. `CEDefer` line 37 has the same silent exit.
- The rest of the check should pass. I compared the list of allowed calls with CE's `Expose_MuzzleGrid` (lines 332-348) and it fits. The compiled "any recent flash" test reads private fields of a private struct, so try it once in the game.

**Verify:** the log line shows the higher number. Then compare the save time and "Skipped so far" on the Compatibility tab, in a quiet colony.

---

### CE-2. Skipping the flash grid changes what a load does

- **Mod:** `Source/SaveTrims.cs`, comment lines 12-20 and `Muzzle_Prefix`.
- **CE:** `LightingTracker.cs`, line 104, and `Notify_ShotsFiredAt`.
- **When:** only once CE-1 is fixed.

CE never clears a flash that has faded. The cell keeps its strength and its old date. When a save is loaded, CE sets the date of *every* cell with a strength above zero to "now". So with plain CE, all old firing positions light up again for 500 ticks after each load, however long ago the shots were.

With the skip working, a save without a recent flash leaves the grid out, and that glow doesn't come back. That is arguably better than CE's own behaviour. But the comment says "loading gives the same result", and that isn't exact. The difference is combat lighting for about 8 seconds of game time after a load.

If one recent flash exists, the grid is saved whole and CE's behaviour stays as it is.

**Direction:** saves are under your rule 4, so tell the player about this difference before switching CE-1 on. Then correct the comment.

---

## 3. Speed ideas

### CE-S1. Loading pays the slow insertion that new maps no longer pay

- **Mod:** `Source/CEDefer.cs`, lines 40-42. Only `MapGenerator.GenerateMap` is covered.
- **CE:** `ThingsTrackingModel.cs`, `Register`, lines 95-124.
- **Game:** `Verse/Map.cs`, `FinalizeLoading`, line 750.

CE keeps every item and pawn in lists sorted by x, one list per kind and one more for groups such as weapons. A new thing goes to the end and swaps places one step at a time. In random order that costs about n²/4 swaps for a list of n things, and each swap updates a dictionary twice.

Loading a save spawns every item again, in the order it was saved. That order comes from the map's list of things, not from their position. So a loaded map repeats the same work.

**Estimate, from a small model and your 27,000 chunks on a 1000x1000 map.** I assumed five kinds of stone in equal shares:

| Map | Chunks per kind | Swaps in total |
|---|---|---|
| 1000x1000 | 5,400 | about 36 million |
| 325x325 | 570 | about 0.4 million |

Your measurement for new maps was about 10 s before the change and 2 s after. Loading a large map with most of its chunks still lying around should be in the same range. At 325x325 it is likely around 0.1 s and not worth building.

**Direction:** hold the things back during `FinalizeLoading` as well, with the same stable sort, and hand them over before `FinalizeInit`. The reasoning for new maps carries over: CE's result is a stable sort by x of the spawn order. All the readers I found are in projectiles, suppression, verbs, AI, reloading and weapon changes, and none of them runs during loading.

**Measure first:** total time in CE's `Harmony_Thing_SpawnSetup.Postfix` during one load of a large save.

---

### CE-S2. Suppression works out armor for every bullet, pawn and tick

- **CE:** `ProjectileCE.cs`, `ApplySuppression`, lines 1439-1512. `StatWorker_ArmorCoverage.cs`, lines 14-26. `CompSuppressable.cs`, `AddSuppression`, lines 175-190.
- **Mod:** `Source/CeSuppression.cs` calls CE's `ApplySuppression` unchanged.

Your battle test found that reusing the set cut garbage but not time: 21 µs per call before and after. It also showed that this is 21 of the 45 µs of a bullet's tick. CE's code suggests where the time goes, though I can't prove it without a timer:

1. For each pawn near the bullet's path, CE asks for the pawn's average sharp armor.
2. That stat adds up the sharp armor of every worn item, and each item is a full stat calculation. No cached value is accepted.
3. All of it is repeated for the next bullet and the next tick.

Two savings are possible:

- **Skip pawns that can't react (exact).** For pawns that are downed, in a mental state or in melee, `AddSuppression` ignores the amount and sets suppression to zero. The armor sum is wasted there. Asking `CanReactToSuppression` first gives the same result, as long as the reset still happens. Late in a fight many pawns are down.
- **Remember the armor sum per pawn.** Within one tick this is nearly exact. A hit that damages clothing in the same tick would change it, so it has to be forgotten on damage and on clothing changes. Over many ticks it is a trim.

The order inside `ApplySuppression` helps too. CE looks for a shield on every worn item before it checks whether the pawn is on the shooter's side. The faction check costs nothing and could come first.

**Measure first:** in the battle test, time the armor stat inside `RayCastSuppression`, and count how often the same pawn is asked twice in one tick. If it is less than half of the 21 µs, drop the idea. In calm play it gains nothing.

---

### CE-S3. The danger grid never needs to be saved

- **Mod:** `Source/SaveTrims.cs`, `Danger_Prefix`.
- **CE:** `DangerTracker.cs`, `ExposeData`, lines 130-139.

CE writes the danger grid, reads it back, and then throws the loaded list away. No line assigns it to `dangerArray`. The array keeps the zeros from its constructor. It looks like a mistake in CE, and it is the same in both versions.

So leaving the grid out gives the same load in *every* case, even in the middle of a fight. The mod now leaves it out only when no danger is left.

**Direction:** drop the condition, and with it the pass over all cells. Because the exactness rests on a CE mistake, first check that `ExposeData` stores nothing into the field from the loaded list. Your `Known` test allows a store into that field, because CE has one for the "wrong size" case. It would not notice a repaired CE by itself.

The gain is about 230 ms on a 1000x1000 map, and only for saves made within 300 ticks of a fight.

---

### CE-S4. The loadout score is only needed when nothing better wins

- **Mod:** `Source/CeFast.cs`, `CeLoadoutReuse`.
- **CE:** `JobGiver_UpdateLoadout.cs`, `GetPriority`, lines 53-83.

After two cheaper checks (scores 30 and 9.2), the expensive search can only end in 0, 1 or 2.8. If any other option scores above 2.8 and gives a job, the search was wasted. An exact version would delay it until the rest have failed.

It would mean changing how the game's sorter picks. Your reuse already brought the cost down to 0.016 ms per tick, under your bar. **Leave it**, unless a colony shows it higher again.

---

## 4. Checked and found right

| Part | What I compared | Result |
|---|---|---|
| **Turret beat** (`TurretIdle`) | `Building_TurretGunCE.Tick` line 343, `TryStartShootSomething` 421, `TryFindNewTarget` 471 | CE asks every tick once warm-up and cooldown are over, with no interval of its own. A turret that just killed something still counts as having a target, so the next search isn't delayed. |
| **Missile-defence turrets (CIWS)** | `Building_Turret_MultiVerbs.TryFindNewTarget` | Not slowed. They look for incoming shells in their own override, every tick, before CE's normal search. The hook sits only on the normal search. |
| **Other CE turrets** | Laser, concealed, SOS2 ship and Gravship turrets | They reach the same search, or replace it with their own and are left alone. The ship turret's 10-tick rhythm belongs to a mode whose search always returns nothing. |
| **Lighting** (`CeLighting`) | `HighestCoverAt` 252, `GameGlowAt` 274 | Same clock, same reset value, same index. Only these two methods touch the arrays. |
| **Suppression** (`CeSuppression`) | `RayCastSuppression` 732, `PawnsNearSegment`, `PawnsInRange` | Same pawns in the same order. Pawns are handled one by one while the list is still being walked, as in CE. |
| **Ammo** (`CeFast`) | `CurAmmoProjectile` and `SelectedAmmoProjectile`, `CompAmmoUser.cs` 294-295 | Same answer, including the fallbacks. |
| **Loadout reuse** | `GetPriority`, `TryGiveJob`, the game's `ThinkNode_PrioritySorter` | CE's own throttle is written only when this option itself is tried, and the sorter drops it after that. |
| **New maps** (`CEDefer`) | `Register`, `Notify_ThingPositionChanged`, `RemoveClean` | CE's insertion is stable, so the sorted hand-over gives the same lists. |
| **Hunting check** (`HuntCheckFast`) | `Verb_LaunchProjectileCE`, lines 868-941 and 1355-1547 | No random numbers in the line-of-sight path. |
| **Light ticks** | CE's pawn components | They work on `TickInterval` and on the 250-tick beat. Light ticks keep both. |
| **Fire start** (`SmallFast`) | CE's patches on `FireUtility` | CE's extra step runs only when a fire did start, so answering "no" early is safe. |

`fastRegionMoves` stands aside with CE, because CE rewrites the `Position` setter. That is right.

---

## 5. Which CE version matters

I compared the hooked methods in the release (`979aed6f0d`) with Development (`6101cfe05`).

| Hooked code | Last real change | Different between the two? |
|---|---|---|
| Lighting lookups | Aug 4, 2026 | No |
| Suppression along the path | Jan 2024 (the pawn lookups Nov 2023) | No |
| Turret `TryFindNewTarget` | Dec 14, 2025 (manned turrets shoot through smoke) | No |
| Turret `Tick` | June 2025 or earlier | No |
| Turret `TryStartShootSomething` (not hooked, but the beat depends on it) | Nov 21, 2026 | Yes: some turrets may now fire through a roof. No effect on the beat. |
| Ammo getters | March 2026 | No |
| Loadout `GetPriority` | 2022 or earlier; the item search it uses, Dec 2025 | No. A fix on Oct 29 changed only a helper for items carried by others. |
| Spawn registration, sorted lists, danger grid | 2023 or earlier | No |

File-wide changes to line breaks and namespaces are left out.

**If your notes name the right version,** everything here applies to the installed CE. An installed copy from before March 2026 lacks the cover lookup cache. `CeLighting` recognises that and stands aside.

**On an update to CE's 1.7 version:** Development now lists RimWorld 1.7 and calls itself 17.0. The hooks and the turret beat should carry over unchanged. The mod update watch should confirm that. It also brings a new Gravship compatibility module with its own turret classes.

---

## 6. Suggested order of work

1. CE-1: look at the log line. If it confirms the bug, tell the player about CE-2, then fix both together.
2. CE-S3, in the same file, if you are there anyway.
3. CE-S1: one timing during a load, only if the player goes back to 1000x1000.
4. CE-S2: two readings in the next battle test.
5. CE-S4: leave.

---

## 7. Coverage

- **Read in full:** all CE-related source files of the mod (`CeCompat`, `CeFast`, `CeLighting`, `CeSuppression`, `CEDefer`, `TurretIdle`, `SaveTrims`), and the CE methods behind them with their callers.
- **Read in part:** CE's collision check, suppression reaction, target scoring and tactical component. I looked for effects on the hooks and for speed, not for CE's own bugs.
- **Matched by a search only:** CE's roughly 100 patches on the game, against `patchmap.md`. The overlaps that matter are in section 4.
- **Not checked:** the battle timers in `CombatProfiler` beyond their type names, which all exist. Also the Gravship grid in `SaveTrims`, Dubs Bad Hygiene, Vehicle Map Framework, Simple Baby Carry and Dark Ages, whose code I don't have.
- **Version 1.0.50:** I read its changes to the six items of the last report in passing, and nothing looked wrong. That wasn't a full check.
