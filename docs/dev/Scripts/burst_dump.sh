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
# A crash of bcl is retried; use a new <out dir> for changed code.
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
# bcl 1.8.29 often crashes partway. With its cache kept and the output emptied, the next run goes on from the libraries it
# has finished. It can also hang (once, 2026-12-27: 7 minutes at full load), hence the time limit. all.s collects the listings of every attempt, so a method can be in it twice
: > "${V:?}/all.s"
for ATTEMPT in $(seq 1 12); do
	rm -rf "${V:?}/out" "${V:?}/tmp"; mkdir -p "$V/out" "$V/tmp"
	if timeout 180 "$BURST/.Runtime/bcl.exe" @"$V/asm.rsp" > "$V/attempt.s" 2>&1; then DONE=1; else DONE=0; fi
	cat "$V/attempt.s" >> "$V/all.s"
	[ "$DONE" = 1 ] && break
done
echo "lines: $(wc -l < "$V/all.s"), attempts: $ATTEMPT, compile errors: $(grep -cE 'error.*BC[0-9]{4}|BC[0-9]{4}:' "$V/all.s" || true)"
[ "$DONE" = 1 ] || { echo "NOT COMPLETE: bcl crashed in every attempt"; exit 1; }

# Burst 1.8.29 can drop the rest of a method and leave an abort without any error (a direct IsXxxSupported test around a
# block that branches out). Aborts outside its own initialisation code are that, or a real throw: look at the method.
python -I - "$V/all.s" <<'PY'
import re, sys
name, found = None, {}
for line in open(sys.argv[1], encoding="utf-8", errors="replace"):
    label = re.match(r'^"?([^"\t\s.][^"]*)"?:\s*(//.*|#.*)?$', line.rstrip())
    if label and not label[1].startswith(("Ltmp", "L.")):
        name = label[1]
    elif name and not name.startswith("burst.initialize") and re.search(r"^\t(ldr|call|jmp|mov|bl|movw).*burst_abort_Ptr", line):
        found[name] = found.get(name, 0) + 1
for name, count in found.items():
    print(f"ABORT x{count} in {name[:400]}")
print(f"{len(found)} methods with aborts")
PY
