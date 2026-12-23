#!/bin/bash
set -e
cd "$(dirname "$0")"
R=/mnt/user-data/uploads/RimWorld
refs=""
for f in Assembly-CSharp UnityStubs RimWorld Waylith System.Runtime System.Private.CoreLib System.Collections System.Collections.Concurrent netstandard mscorlib System.Runtime.InteropServices System.Linq System.Threading System.Runtime.Extensions System.IO System.Memory System.Threading.Thread System.Console System.Private.Xml System.Xml.ReaderWriter System.Reflection.Primitives System.Reflection.Emit.ILGeneration System.Linq.Expressions System.Numerics.Vectors System.Text.Json System.Diagnostics.Process System.ComponentModel.Primitives System.IO.Pipes System.IO.Compression Brutal.ImGui Brutal.Core.Numerics Brutal.Core.Common; do refs="$refs -r:$R/$f.dll"; done
dotnet /usr/lib/dotnet/sdk/8.0.134/Roslyn/bincore/csc.dll -nologo -noconfig -nostdlib -target:library -langversion:12 -nullable:enable -optimize+ -deterministic \
  -out:1.7/Assemblies/BigMapPathing.dll $refs -r:/mnt/user-data/uploads/294100/2009463077/1.7/Assemblies/0Harmony.dll -r:/mnt/user-data/uploads/294100/2890901044/Assemblies/CombatExtended.dll Source/*.cs
