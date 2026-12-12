# Big Map Pathing

DISABLE ALL YOUR OTHER PERFORMANCE MODS, THIS MOD IS ONLY COMPATIBLE WITH RIMWORLD LOADING OPTIMIZER (RLO) 
https://github.com/tychoengberink/RimWorldLoadingOptimizer
https://steamcommunity.com/sharedfiles/filedetails/?id=3817423183

RimWorld 1.7 mod (`gabri.bigmappathing`) that raises TPS and FPS on huge maps (built and tested on 1000×1000 with ~100 mods, on the Waylith / .NET 10 build). Requires Harmony; load right after it.

Exact optimizations (same results as vanilla) are on by default; options that trim the simulation are labeled in the settings. Every feature has its own toggle. **Self-checks** (Overview tab, on by default) make speed-ups that skip work compare themselves with the game's own code now and then and turn off on the first difference; the Overview tab lists each one's status. **Paranoid mode** (Tools tab) checks much more often, for bug hunting.

## Folder layout
| Path | What |
|---|---|
| `About/`, `LoadFolders.xml`, `1.7/Assemblies/BigMapPathing.dll` | The mod itself (this folder is the installed mod) |
| `Source/` | C# source |
| `build.sh` | Build script (Roslyn `csc` against the game's .NET 10 assemblies + Harmony); see below |
| `Tests/` | Offline equivalence tests (pathfinding, list removal, gas grid, spawned removal, connectivity, starving food search, nearest-first order) |
| `Tools/` | Python IL inspection tools (dnfile/dncil) used to read the game DLLs |
| `spec/` | **Project memory: rules, decisions (ADRs), features, open items, settings. Start here.** |
| `Docs/` | Older findings and profiling history |
| `CHANGELOG.md` | Every version |

## Output files
Written to `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\BigMapPathing\`:
only while the matching log or profiler is on (all off by default): `stats.csv`, `speed.csv`, `slow_paths.csv`, `profile_*.csv`, `hitches.csv`, `mismatches.csv`, `world_pawns.csv` and others listed on the Tools tab.

## Building
`build.sh` expects the game's managed DLLs (Assembly-CSharp, UnityStubs, Waylith, System.*) and Harmony's `0Harmony.dll` in the paths at the top of the script; adjust them for your machine. On Windows the same `csc` command works with the .NET SDK installed. The compiled DLL is committed, so building is only needed after code changes.

## History
Commits were reconstructed from the saved build snapshots of each version (v0.2.1 → v0.14.0), one commit per version, tagged.
