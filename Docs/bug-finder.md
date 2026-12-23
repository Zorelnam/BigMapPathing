# Bug finder

Four tools, from cheapest to most thorough. All except the game update watcher are off by default.

## Game update watcher (in game, on by default)
Keeps a fingerprint of every game method this mod patches in `gamewatch.txt` (in the mod's output folder).
When RimWorld updates, the fingerprints are compared. Methods that changed are listed in the log and in the
settings (Profiling & logs tab) until a new version of the mod is installed. A new mod version starts from a fresh
baseline, since it was checked against a current game. References inside the code are
compared by name, so a rebuild of the game that leaves a method alone doesn't count as a change.
Cost: one small file read at startup; fingerprints are only computed when the game or mod version changed.

## Paranoid mode (in game)
Takes 1 in N of the mod's fast answers, asks vanilla the same question with the fast paths switched off, and
writes any difference to `mismatches.csv` (25 rows per check per session). Totals per check are in the settings and in
`paranoid_summary.csv` (rewritten about once a minute while paranoid mode is on).
Checked: reservation index and CanReserve, full storage cells, beauty cache, region move skip, text size and
height caches, near-cell search. Every 20000 ticks (about a third of a game day) the gas and ice trackers are also
checked against the whole map (a full-map scan, a few milliseconds).
- N = 64, 256, 1024 (default) or 4096. Cost is about 1/N of the vanilla price on top, nothing while off.
- Expected noise: the beauty cache may lag up to 500 ticks by design (only clear differences are reported);
  "near-cell search (vanilla found more)" can happen because vanilla's region walk passes doors a pawn may only end at.

## Rate log (in game, needs a restart)
One line per game day in `rates.csv`: snow added and melted, filth washed by rain, fires, game-condition effects,
shamblers raised, eggs (wild / tame), wild plants grown, plants thinned,
plus the settings in effect. Play a few days with an option on and a few with it off and compare.

## Pattern checker (offline, also runs on GitHub)
`python3 Tools/bugcheck.py` scans the source for patterns that caused real bugs here: data keyed by map/thing numbers,
tick checks that break when the clock goes backwards, per-call allocations in patches, prefixes that ignore
another mod having replaced the call, shared lists that a re-entered call would wipe, and (R8, v0.89.1) static fields
holding game objects that aren't forgotten when the game is left (GameReset.Fields), and (R9, v1.0.33) prefixes that replace the
game's answer without containing their own errors (ADR-0067), and (R10, v1.0.61) methods that rewrite game code and throw when it
looks different: Harmony runs them again whenever any mod patches the same method, and that mod's patch would fail. `--list` shows the rules.
A deliberate exception is marked with `// bugcheck: ok R<n> <reason>`. The GitHub workflow runs it on every push
and pull request.

Paranoid mode also checks animals released from a herd (v0.38): each must still be in bounds, on a walkable cell
and have a job tracker ("herd release").
