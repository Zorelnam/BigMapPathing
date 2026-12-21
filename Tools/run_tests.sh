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
    echo "FAIL (build) $name"; grep " error " "$OUT/$name.log" | head -5; fail=1; return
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
rm -rf "$OUT"
exit $fail
