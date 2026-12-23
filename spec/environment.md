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
| Backups (git bundles) | `D:\Rimworld Mod claude project Decompiled files 1.7\BigMapPathing-backup\BigMapPathing-vX.Y.Z.bundle` Since 22 Dec 2026 the copy tool refuses files over 25 MB, so a backup is `BigMapPathing-full-to-v1.0.1.bundle` plus `BigMapPathing-v1.0.1-to-vX.bundle` (`git bundle create F v1.0.1..main`). Restore: `git clone FULL dir`, then `git pull SECOND main` in dir; test this after making one. Bundles up to v1.0.50 were made from a shallow clone and do not clone: `git init`, write 41e7332afd267e3ee41b14847b48028af767507f, 6c252914599eb34e1cfa90860ad26bb94323fbda, ce51f733022bf5e5471443845587b5a1aaf53540, de1d8c1b96f878182d0a700c23cedaa2ccde6dfa (one per line) into .git/shallow, then `git fetch BUNDLE main` (tested with v1.0.50). In a new session run `git fetch --unshallow` before making a bundle. |
| Game DLLs for building (cloud) | `/mnt/user-data/uploads/RimWorld/` (staged from the game's Managed folder) |
| Harmony (cloud) | `/mnt/user-data/uploads/294100/2009463077/1.7/Assemblies/0Harmony.dll` |
| Combat Extended DLL (cloud, build reference since v0.84) | `/mnt/user-data/uploads/294100/2890901044/Assemblies/CombatExtended.dll` (re-stage after CE updates) |
| Combat Extended source (reference only) | `git clone --depth 1 https://github.com/CombatExtended-Continued/CombatExtended.git` |
| Project docs (long findings, measurements) | claude.ai project "Rimworld modding project", `claude/*.md` |

## Tools
- `./build.sh`: Roslyn `csc` with `-nostdlib` against the game's .NET 10 assemblies, Harmony and CombatExtended.dll.
  Output: `1.7/Assemblies/BigMapPathing.dll` (committed).
- `Tools/run_tests.sh`: builds and runs the stand-alone tests that link real mod code. listtest, gastest and neartest use .NET 8; the others need a private .NET 10 (`/home/claude/tools/dotnet10`, from the NuGet package
  microsoft.netcore.app.runtime.linux-x64; `NET10=` overrides) and the DLLs they check: fingertest and pacetest (real Harmony), savetrimtest (Combat Extended), exosuittest (Exosuit), gcedittest (RimWorld.runtimeconfig.json),
  flagtest (mod DLLs, Kindred's folder left out). What is missing is skipped, and it says so.
  **Since v1.0.58 the built mod runs outside the game:** `starttest` does its whole start-up (every patch with the Maximum speed preset, all timers) on the real game, engine and CE DLLs and fails on any warning; `patchtest` runs single hooks
  on the game's own code. Run them after every build: they catch what used to show only in the player's log. They need these files from the game's folder next to Assembly-CSharp.dll: Brutal.Core.*, Brutal.Vulkan*, Brutal.ImGui/FreeType/Texture/Interop,
  Microsoft.Extensions.*, Waylith.*, com.rlabrecque.steamworks.net.dll, ISharpZipLib.dll, AssetsTools.NET*.dll, Fmod5Sharp.dll. UnityEngine.* and Unity.* names resolve to UnityStubs.dll, as in the engine.
  **`drawtest` (v1.0.59)** puts a made-up, changing map through the engine's own `MapRenderFeature.CaptureFrame`, once drawn by the game's code and once with kept drawing, and compares what the render thread would draw, in order (seed in the file: change it for other maps). It fakes what needs a
  graphics card: shader layouts, mesh buffers, texture uploads. It can't tell what the picture looks like. The build needs the game folder's System.Numerics.Vectors.dll since v1.0.59.
  **v1.0.60:** `worldtest` (the world's per-tick loops both ways), `worktest` (work searches, beds, moods, drug policies, drone stations with days of made-up colony life; since v1.0.62 also what counts as an order, clicks, and drones that do what they do in the game; since v1.0.63 building from blueprint to finished wall, clicks on settings, fuel per allowed area; `SAY=1` prints the building times), `peopletest` (a crowd drawn in turns through the engine's own list of draw calls), `bartest` (the engine's interface code and the game's bar code; needs `-unsafe`),
  `xraytest` (records itself; since v1.0.62 also leaves the game meanwhile). **v1.0.61:** `looktest` (the engine check, with a stand-in for the runtime's lists); `starttest` also reads the presets' tooltips and runs every code-rewriting method on code it doesn't know. 18 programs, ~2 minutes in all. After writing a hook, check the test too: change one line of the hook at a time and see that the test fails (that found most of the faults of v1.0.60).
- `Tools/xrayread`: reads an X-ray (`dotnet build -c Release -o /tmp/xrayread` there, then `dotnet /tmp/xrayread/xrayread.dll FILE [-n 40] [-under TEXT] [-not TEXT] [-tree TEXT [-min 0.5]] [-callers TEXT]`).
- `python3 -I Tools/playspeed.py SAVE.rws [more ...]` (23 Dec): TPS and FPS of the player's normal play, read from the messages in his saves; no timers, no test. Stage all autosaves of the session. For "look over my last session". Since v1.0.63 every start of the game and every older save loaded again is counted by itself, and a stretch that can hardly be true gets a "?" with the reason.
- `python3 Tools/gen_patchmap.py`: regenerates `spec/patchmap.md`.
- `python3 Tools/bugcheck.py`: static bug finder, rules R1-R10 (`--list` explains them; Docs/bug-finder.md).
- `python3 Tools/gen_settings.py`: regenerates `spec/settings.md`.
- `python3 Tools/doccheck.py` (v1.0.61): documentation that went stale by itself: versions, number of bug rules, source files, tests, tools, settings, decisions and write-ups that no page names, names that are gone from the code, broken links. Runs with `Tools/run_tests.sh`.
- IL tools (fallback; ILSpy is available since 2026-12-19, see "Decompiling mod DLLs" below): `Tools/dis.py <dll> "Type::Method"` (type = short name),
  `Tools/listtypes.py <dll> <regex>`, `Tools/members.py <dll> Type[,Type]`, `Tools/params.py`; a copy with
  `callers.py` (who calls X) lives in `/home/claude/tools`. Python package: dnfile + dncil.
- `Tests/`: one folder per test program. `equivtest` (path search), `conntest` (path-cost connectivity) and `spawntest` (spawned-thing removal) only compare a copy written inside the test, so `run_tests.sh` leaves them out.
- `Tools/experiments/debugflag`: the experiment behind the optimizer switch (ADR-0085).
- `Tools/ModChecker`: a separate tool (released as ModChecker v1.0 by the player).

## Release procedure (what "deploy" means)
1. Code → `./build.sh` → `python3 Tools/bugcheck.py` clean → `Tools/run_tests.sh` passing (~2 minutes: in the background, or it hits the 2-minute limit of a command)
   → `python3 Tools/gen_settings.py` and `python3 Tools/gen_patchmap.py` (new ⚠ rows explained in overlaps.md).
2. Bump `ModVersion` in `Source/Mod.cs` and `<modVersion>` in `About/About.xml`; CHANGELOG entry (newest on top);
   About.xml description is a current summary, not a version list.
3. Update `spec/` (features, open items, ADRs, findings) → `python3 Tools/doccheck.py` clean.
4. `git commit` (attribution lines) and push to main with the full URL: **the push is the delivery.** The player's mod folder is a git checkout that he pulls with GitHub
   Desktop. Don't copy files into it: a DLL copied in without a push is undone by the next pull (v1.0.54 was, 22 Dec 13:10). The log line "vX loaded" says what ran. If his pull fails because the game holds the DLL, ask him to close the game.
5. Backup (see Backups above): make it, test a restore, copy it to the backup folder on D:.
6. Project docs in the claude.ai project: a short write-up of what was new, and `claude/spec-index.md` (a copy of rules, decisions and open items). Name new write-ups in findings.md.
7. Releases/tags: only prepared (zip + notes), when the player has seen the version work; the player publishes.

## Runtime facts that shape the code
- Waylith / .NET 10 CoreCLR, SustainedLowLatency. By itself the game starts with the workstation garbage collector (one thread, 8 MB steps); the player's game runs the server collector with 8
  heaps since our button set it on 22 Dec (ADR-0087), the test days did before (RimWorld Loading Optimizer passes it on). History: project doc `claude/gc-and-allocations.md`.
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
