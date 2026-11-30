#!/usr/bin/env bash
# Dumps the assembly (AVX2 by default) Burst generates for the uvjson runtime assembly (route A in ~/.claude/docs/unity-burst.md).
#
# Usage: burst_dump.sh <out dir> [project dir] [editor version] [root assembly]
#   <out dir>       a scratch folder OUTSIDE the project; gets asm/ (DLL copies), out/, tmp/, cache/ and all.s
#   [project dir]   default M:/Unity/Projects/uvjson/uvjson (compile it first: batch mode updates ScriptAssemblies)
#   [editor version] default 2022.3.62f3
#   [root assembly] default Saesentsessis.Json.Schema.Runtime (JsonValidator entry points); use
#                   Saesentsessis.Json.Schema.Editor.Tests for the benchmark and test jobs
#
# Other targets: BURST_TARGET=X64_SSE2|X64_SSE4|AVX|AVX2|ARMV8A_AARCH64 (default AVX2) and BURST_PLATFORM=Windows|Android
# (default Windows; ARMV8A_AARCH64 needs Android). Compile errors (BC1200, ...) land in all.s.
#
# Then: python -I asm_body.py <out dir>/all.s '<label substring>' <Method>
# If bcl crashes (segfault), delete <out dir>/out, tmp and cache and run again.
set -euo pipefail

V="$1"
P="${2:-M:/Unity/Projects/uvjson/uvjson}"
D="C:/Program Files/Unity/Hub/Editor/${3:-2022.3.62f3}/Editor/Data"
ROOT="${4:-Saesentsessis.Json.Schema.Runtime}"
BURST=$(ls -d "$P"/Library/PackageCache/com.unity.burst@* | head -1)
COLLECTIONS=$(ls -d "$P"/Library/PackageCache/com.unity.collections@* | head -1)

mkdir -p "$V/asm" "$V/out" "$V/tmp" "$V/cache"
cp "$P"/Library/ScriptAssemblies/*.dll "$V/asm/"
cp "$COLLECTIONS"/Unity.Collections.LowLevel.ILSupport/*.dll "$V/asm/"
cp "$BURST/Unity.Burst.Unsafe.dll" "$V/asm/"
cp "$BURST/.Runtime/System.Runtime.CompilerServices.Unsafe.dll" "$V/asm/"

cat > "$V/asm.rsp" <<EOF
--platform=${BURST_PLATFORM:-Windows}
--target=${BURST_TARGET:-AVX2}
--root-assembly=$V/asm/$ROOT.dll
--assembly-folder=$V/asm
--assembly-folder=$D/Managed/UnityEngine
--assembly-folder=$D/Managed
--assembly-folder=$D/MonoBleedingEdge/lib/mono/unityjit-win32
--assembly-folder=$D/MonoBleedingEdge/lib/mono/unityjit-win32/Facades
--global-safety-checks-setting=Off
--opt-level=2
--dump=Asm
--output=$V/out/lib_burst_generated
--temp-folder=$V/tmp
--cache-directory=$V/cache
--output-mode=LibraryPerJob
EOF

# Run from the out dir: the compiler writes relative to its current directory
cd "$V"
"$BURST/.Runtime/bcl.exe" @"$V/asm.rsp" > "$V/all.s" 2>&1
echo "lines: $(wc -l < "$V/all.s")"
