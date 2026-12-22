# Environment, paths and procedures

## Where things are
| What | Where |
|---|---|
| Installed mod (= this repo's files) | `C:\SteamLibrary\steamapps\common\RimWorld\Mods\BigMapPathing` |
| GitHub | github.com/Zorelnam/BigMapPathing (moved; push with the full URL, see rules.md) |
| Session clone (cloud sessions) | `/home/claude/bigmappathing` |
| Game | `C:\SteamLibrary\steamapps\common\RimWorld` (RimWorld 1.7, Waylith / .NET 10 runtime) |
| Workshop mods | `C:\SteamLibrary\steamapps\workshop\content\294100\<id>` |
| Settings, saves, our output files | `C:\Users\gabri\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\` (`Config\ModsConfig.xml` = active mod list, `BigMapPathing\*.csv` = our logs) |
| Decompiled game source (ILSpy, 1.7 release rev893) | `D:\Rimworld Mod claude project Decompiled files 1.7` (a `... 1.7 beta` folder also exists) |
| Backups (git bundles) | `D:\Rimworld Mod claude project Decompiled files 1.7\BigMapPathing-backup\BigMapPathing-vX.Y.Z.bundle` Since 22 Dec 2026 the copy tool refuses files over 25 MB: save only the new commits (`git bundle create X-since-vY.bundle <vY commit>..main`), restore by cloning the vY bundle and pulling the later ones in order. |
| Game DLLs for building (cloud) | `/mnt/user-data/uploads/RimWorld/` (staged from the game's Managed folder) |
| Harmony (cloud) | `/mnt/user-data/uploads/294100/2009463077/1.7/Assemblies/0Harmony.dll` |
| Combat Extended DLL (cloud, build reference since v0.84) | `/mnt/user-data/uploads/294100/2890901044/Assemblies/CombatExtended.dll` (re-stage after CE updates) |
| Combat Extended source (reference only) | `git clone --depth 1 https://github.com/CombatExtended-Continued/CombatExtended.git` |
| Project docs (long findings, measurements) | claude.ai project "Rimworld modding project", `claude/*.md` |

## Tools
- `./build.sh`: Roslyn `csc` with `-nostdlib` against the game's .NET 10 assemblies, Harmony and CombatExtended.dll.
  Output: `1.7/Assemblies/BigMapPathing.dll` (committed).
- `Tools/run_tests.sh`: builds and runs the stand-alone tests that link real mod code (listtest, gastest, neartest) against .NET 8.
- `python3 Tools/bugcheck.py`: static bug finder, rules R1-R9 (`--list` explains them; Docs/bug-finder.md).
- `python3 Tools/gen_settings.py`: regenerates `spec/settings.md`.
- IL tools (fallback; ILSpy is available since 2026-12-19, see "Decompiling mod DLLs" below): `Tools/dis.py <dll> "Type::Method"` (type = short name),
  `Tools/listtypes.py <dll> <regex>`, `Tools/members.py <dll> Type[,Type]`, `Tools/params.py`; a copy with
  `callers.py` (who calls X) lives in `/home/claude/tools`. Python package: dnfile + dncil.
- `Tests/`: offline equivalence tests (pathfinding `equivtest`, list removal, gas grid `gastest`, spawned removal).
  The gas test compiles `Tests/gastest/Test.cs` with `Source/GasScan.cs` using csc with .NET 8 refs and `-nostdlib`.
- `Tools/ModChecker`: a separate tool (released as ModChecker v1.0 by the player).

## Release procedure (what "deploy" means)
1. Code → `./build.sh` → `python3 Tools/bugcheck.py` clean → `python3 Tools/gen_settings.py` if settings changed.
2. Bump `ModVersion` in `Source/Mod.cs` and `<modVersion>` in `About/About.xml`; CHANGELOG entry (newest on top);
   About.xml description is a current summary, not a version list.
3. Copy DLL, About.xml, CHANGELOG to `/mnt/user-data/outputs/bmp/...` and write them into the mod folder on the
   player's PC (device commit, force). If the DLL is locked, ask the player to close the game.
4. `git commit` (attribution lines), push with the full URL, `git bundle create ... --all`, copy the bundle to the
   backup folder on D:.
5. Update `spec/` (features, open items, ADRs) and the project docs.
6. Releases/tags: only prepared (zip + notes); the player publishes.

## Runtime facts that shape the code
- Waylith / .NET 10 CoreCLR, server GC with 8 heaps, SustainedLowLatency (see ADR-0009, project doc
  `claude/gc-and-allocations.md`).
- `__originalMethod` costs ~96 B per call on this runtime → profilers pass ids (Stubs.cs, bug rule R5).
- `string.GetHashCode()` is randomized per launch (R7).
- JIT can inline tiny methods (field-read getters) into callers, so a Harmony patch on such a getter is not a
  reliable hook (ADR-0015).
- Scribe_Values doesn't write a value equal to its default (ADR-0010).
- **Memory (2026-12-10, ADR-0043):** the player's PC has 32 GB RAM and a commit limit of ~49 GB (RAM + page file).
  The game on the 1000×1000 test base uses ~24 GB (managed heap ~10 GB, the rest native: textures, map grids, path
  data). Native allocations (NativeArray/NativeList via Waylith's NativeAllocationRuntime, locked, thread-safe) count
  against commit like everything else; an OutOfMemoryException with "Insufficient memory to continue..." means the
  PC's commit limit was hit, not a bug in the throwing line. Vanilla 1.7 sized every path search's buffers to the whole
  map and pooled them forever (~9 GB after loading on 1M cells) — fixed by `smallPathBuffers`. Anything per path search
  or per pawn that is sized to the map multiplies by hundreds on big maps: check sizes before pooling. Tools:
  MemoryWatch (oom.txt with the throw point, memory.csv during tests, ADR-0042).

## Decompiling mod DLLs (2026-12-19)
api.nuget.org is allowed since 2026-12-19 (the player added it). Install the decompiler in a new session with
`dotnet tool install -g ilspycmd --version 9.1.0.7988` (the latest needs a newer SDK than the 8.0 here) and run
`~/.dotnet/tools/ilspycmd -p -o <outdir> -r <folder with Assembly-CSharp.dll> <mod.dll>`. WOWGAG (629 files) takes ~35 s.
The IL tools in /tmp (ildis.py, listm.py...) remain the fallback. Game updates are still decompiled by the player
(ADR-0058).
