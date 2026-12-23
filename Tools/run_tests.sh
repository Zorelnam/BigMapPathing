#!/bin/bash
# v1.0.30 (audit G21): builds and runs the stand-alone tests that link the mod's real code (no game needed).
# Each test compiles its Test.cs (+ its stubs) together with the Source files it checks, against .NET 8, and must exit 0.
# Tests that only check a transcription written inside the test (equivtest, conntest, spawntest) are not run here;
# starvetest was removed (circular, audit C1-18: neartest checks the real NearestOrder against the game's order).
set -u
cd "$(dirname "$0")/.."
REF=$(ls -d /usr/lib/dotnet/packs/Microsoft.NETCore.App.Ref/*/ref/net8.0 | head -1)
CSC="dotnet /usr/lib/dotnet/sdk/8.0.134/Roslyn/bincore/csc.dll"
OUT=$(mktemp -d)
fail=0
run() { # name, files...
  local name=$1; shift
  local refs=""; for r in "$REF"/*.dll; do refs="$refs -r:$r"; done
  if ! $CSC -nologo -noconfig -nostdlib -langversion:12 -nullable:disable -optimize+ -nowarn:CS8632,CS0168,CS0219 $refs -out:"$OUT/$name.dll" "$@" > "$OUT/$name.log" 2>&1; then
    echo "FAIL (build) $name"; grep "error" "$OUT/$name.log" | head -5; fail=1; return
  fi
  cat > "$OUT/$name.runtimeconfig.json" <<JSON
{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}
JSON
  if timeout 600 dotnet "$OUT/$name.dll" > "$OUT/$name.out" 2>&1 && ! grep -qE "mismatches [1-9]" "$OUT/$name.out"; then echo "ok   $name: $(head -1 "$OUT/$name.out")"
  else echo "FAIL $name:"; tail -5 "$OUT/$name.out"; fail=1; fi
}
run listtest Tests/listtest/Test.cs Tests/listtest/Stubs.cs Source/FastListRemove.cs
run gastest Tests/gastest/Test.cs Source/GasScan.cs
run neartest Tests/neartest/Test.cs Source/NearestOrder.cs
# v1.0.45: the real Harmony needs .NET 10. NET10 = a folder with a .NET 10 runtime (made from the NuGet package
# microsoft.netcore.app.runtime.linux-x64); skipped, and said so, when it or Harmony isn't there.
NET10=${NET10:-/home/claude/tools/dotnet10}
HARMONY=/mnt/user-data/uploads/294100/2009463077/1.7/Assemblies/0Harmony.dll
FW=$(ls -d "$NET10"/shared/Microsoft.NETCore.App/10.* 2>/dev/null | head -1)
if [ -n "$FW" ] && [ -f "$HARMONY" ]; then
  refs=""; for r in "$FW"/System*.dll "$FW"/netstandard.dll "$FW"/mscorlib.dll; do refs="$refs -r:$r"; done
  cp -f "$HARMONY" "$OUT/0Harmony.dll"
  echo '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' > "$OUT/fingertest.runtimeconfig.json"
  if $CSC -nologo -noconfig -nostdlib -langversion:12 -nullable:annotations -optimize+ $refs -r:"$HARMONY" -out:"$OUT/fingertest.dll" Tests/fingertest/Test.cs Source/Fingerprint.cs > "$OUT/f.log" 2>&1 \
     && DOTNET_ROOT="$NET10" "$NET10/dotnet" "$OUT/fingertest.dll" > "$OUT/f.out" 2>&1; then echo "ok   $(tail -1 "$OUT/f.out")"
  else echo "FAIL fingertest"; grep error "$OUT/f.log" | head -5; tail -8 "$OUT/f.out" 2>/dev/null; fail=1; fi
  # v1.0.51: the built mod's save check against the installed Combat Extended (run ./build.sh first).
  CEDIR=/mnt/user-data/uploads/294100/2890901044/Assemblies; GAME=/mnt/user-data/uploads/RimWorld
  if [ -f "$CEDIR/CombatExtended.dll" ] && [ -f 1.7/Assemblies/BigMapPathing.dll ]; then
    cp "$OUT/fingertest.runtimeconfig.json" "$OUT/savetrimtest.runtimeconfig.json"
    if $CSC -nologo -noconfig -nostdlib -langversion:12 -nullable:annotations -optimize+ $refs -out:"$OUT/savetrimtest.dll" Tests/savetrimtest/Test.cs > "$OUT/s.log" 2>&1 \
       && DOTNET_ROOT="$NET10" "$NET10/dotnet" "$OUT/savetrimtest.dll" 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME" > "$OUT/s.out" 2>&1; then echo "ok   $(tail -1 "$OUT/s.out")"
    else echo "FAIL savetrimtest"; grep error "$OUT/s.log" | head -5; tail -12 "$OUT/s.out" 2>/dev/null; fail=1; fi
  else echo "skip savetrimtest: needs CombatExtended.dll and a build"; fi
  # v1.0.52: the Exosuit shortcut's startup check against the installed Exosuit DLLs.
  EXO=/mnt/user-data/uploads/294100/3352894993/1.7
  if [ -f "$EXO/CE/Assemblies/Exosuit_CE.dll" ] && [ -f 1.7/Assemblies/BigMapPathing.dll ]; then
    cp "$OUT/fingertest.runtimeconfig.json" "$OUT/exosuittest.runtimeconfig.json"
    if $CSC -nologo -noconfig -nostdlib -langversion:12 -nullable:annotations -optimize+ $refs -out:"$OUT/exosuittest.dll" Tests/exosuittest/Test.cs > "$OUT/x.log" 2>&1 \
       && DOTNET_ROOT="$NET10" "$NET10/dotnet" "$OUT/exosuittest.dll" 1.7/Assemblies "$EXO/Assemblies" "$EXO/CE/Assemblies" "$CEDIR" "$(dirname "$HARMONY")" "$GAME" > "$OUT/x.out" 2>&1; then echo "ok   $(tail -1 "$OUT/x.out")"
    else echo "FAIL exosuittest"; grep error "$OUT/x.log" | head -5; tail -12 "$OUT/x.out" 2>/dev/null; fail=1; fi
  else echo "skip exosuittest: needs the Exosuit DLLs and a build"; fi
  # v1.0.56: tests that link the mod's source and need .NET 10
  run10() { # name, extra references, source files, then -- and the program's arguments
    local name=$1 extra=$2; shift 2; local files=(); while [ $# -gt 0 ] && [ "$1" != "--" ]; do files+=("$1"); shift; done; shift || true
    cp "$OUT/fingertest.runtimeconfig.json" "$OUT/$name.runtimeconfig.json"
    if $CSC -nologo -noconfig -nostdlib -langversion:12 -nullable:annotations -optimize+ $extra -out:"$OUT/$name.dll" "${files[@]}" > "$OUT/$name.log" 2>&1 \
       && DOTNET_ROOT="$NET10" timeout 120 "$NET10/dotnet" "$OUT/$name.dll" "$@" > "$OUT/$name.out" 2>&1; then echo "ok   $(tail -1 "$OUT/$name.out")"
    else echo "FAIL $name"; grep error "$OUT/$name.log" | head -5; tail -8 "$OUT/$name.out" 2>/dev/null; fail=1; fi
  }
  run10 pacetest "$refs -r:$HARMONY" Tests/pacetest/Test.cs Tests/pacetest/Stubs.cs Source/FrameCap.cs
  run10 looktest "$refs -r:$HARMONY" Tests/looktest/Test.cs Tests/looktest/Stubs.cs Source/EngineCheck.cs
  if [ -f "$GAME/RimWorld.runtimeconfig.json" ]; then run10 gcedittest "$refs" Tests/gcedittest/Test.cs Tests/gcedittest/Stubs.cs Source/GcTuner.cs -- "$GAME/RimWorld.runtimeconfig.json"; fi
  if [ -f "$GAME/Assembly-CSharp.dll" ]; then run10 flagtest "$refs" Tests/flagtest/Test.cs Source/DebugBuilds.cs -- /mnt/user-data/uploads/294100 "$GAME" 3813009890; fi # Kindred's folder is left out (spec/rules.md)
  # v1.0.58: the built mod (./build.sh first) on the real game, engine and Combat Extended DLLs. Besides the DLLs the build uses, the
  # game's folder needs Brutal.*.dll, Microsoft.Extensions.*.dll, Waylith.*.dll, com.rlabrecque.steamworks.net.dll and ISharpZipLib.dll.
  if [ -f "$GAME/Brutal.Core.Logging.dll" ] && [ -f "$CEDIR/CombatExtended.dll" ]; then
    real="$refs -nowarn:CS1701,CS1702 -r:$HARMONY -r:$GAME/Assembly-CSharp.dll -r:$GAME/UnityStubs.dll -r:$GAME/RimWorld.dll -r:$CEDIR/CombatExtended.dll -r:1.7/Assemblies/BigMapPathing.dll"
    run10 starttest "$real" Tests/starttest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    run10 patchtest "$real" Tests/patchtest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    # v1.0.59: a made-up map handed to the engine's own code with and without kept drawing
    run10 drawtest "$real -r:$GAME/Waylith.dll -r:$GAME/Brutal.Vulkan.dll -r:$GAME/Brutal.Vulkan.Abstractions.dll -r:$GAME/Brutal.Vulkan.Vma.dll" Tests/drawtest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    # v1.0.60: the X-ray recorder records this test itself
    run10 xraytest "$real" Tests/xraytest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    run10 worldtest "$real" Tests/worldtest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    run10 worktest "$real" Tests/worktest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    run10 peopletest "$real -r:$GAME/Waylith.dll" Tests/peopletest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
    run10 bartest "$real -unsafe -r:$GAME/Waylith.dll -r:$GAME/Brutal.ImGui.dll -r:$GAME/Brutal.Core.Numerics.dll -r:$GAME/Brutal.Core.Common.dll" Tests/bartest/Test.cs -- 1.7/Assemblies "$CEDIR" "$(dirname "$HARMONY")" "$GAME"
  else echo "skip starttest, patchtest, drawtest, xraytest, worldtest, worktest, peopletest and bartest: they need the game's own DLL folder and Combat Extended"; fi
else echo "skip fingertest: needs .NET 10 and 0Harmony.dll"; fi
rm -rf "$OUT"
python3 Tools/doccheck.py || fail=1 # v1.0.61: documentation that went stale by itself
exit $fail
