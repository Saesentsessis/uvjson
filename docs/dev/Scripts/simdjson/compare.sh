#!/bin/bash
# Runs the uvjson benchmark (ValidatorBenchmarks) and then simdjson on the same bytes, back to back.
#
# Usage: compare.sh <work dir> [simdjson ref] [Unity version]
#   <work dir>     outside the repository (e.g. a scratch folder): simdjson is cloned and built there once
#   simdjson ref   tag or branch to clone (default v5.3.0); delete <work dir>/simdjson to change it
#   Unity version  default 2022.3.62f3
#
# Writes <work dir>/uvjson_bench.md and <work dir>/simdjson_bench.md. Needs Git Bash, Visual Studio with the
# C++ tools (MSVC; simdjson runs somewhat slower under MSVC than under clang), and a quiet machine: another
# Unity process skews every row, so the script refuses to start while one runs.
set -euo pipefail

WORK="${1:?usage: compare.sh <work dir> [simdjson ref] [Unity version]}"
REF="${2:-v5.3.0}"
UNITY_VERSION="${3:-2022.3.62f3}"
HERE="$(cd "$(dirname "$0")" && pwd)"
PROJECT="$(cd "$HERE/../../../../uvjson" && pwd)"
UNITY="/c/Program Files/Unity/Hub/Editor/$UNITY_VERSION/Editor/Unity.exe"
INPUTS="$WORK/inputs"

mkdir -p "$WORK"
WORK="$(cd "$WORK" && pwd)"

if [ -f "$PROJECT/Temp/UnityLockfile" ]; then
    echo "The project is open in the Editor ($PROJECT/Temp/UnityLockfile): close it first." >&2
    exit 1
fi

if tasklist 2>/dev/null | grep -qi "^Unity.exe"; then
    echo "Another Unity.exe is running; it would skew the timings. Wait for it to finish." >&2
    exit 1
fi

# 1. simdjson, cloned and built once
if [ ! -f "$WORK/bench.exe" ]; then
    [ -d "$WORK/simdjson" ] || git clone --depth 1 --branch "$REF" https://github.com/simdjson/simdjson.git "$WORK/simdjson"

    VS="$("/c/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products '*' \
        -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | tr -d '\r')"
    SINGLE="$(cygpath -w "$WORK/simdjson/singleheader")"

    cat > "$WORK/build.bat" <<EOF
@echo off
call "$VS\\VC\\Auxiliary\\Build\\vcvars64.bat" >nul
cd /d "$(cygpath -w "$WORK")"
cl /nologo /O2 /Ob2 /DNDEBUG /EHsc /std:c++17 /I "$SINGLE" "$(cygpath -w "$HERE/bench.cpp")" "$SINGLE\\simdjson.cpp" /Fe:bench.exe
EOF
    cmd //c "$(cygpath -w "$WORK/build.bat")"
fi

# 2. uvjson, which also writes its inputs
rm -rf "$INPUTS" "$WORK/bench.xml" "$WORK/uvjson_bench.md"
mkdir -p "$INPUTS"

# Only the rows to compare (TwoStageIndexUtf8 is structural validation), or the variants the caller names
export UVJSON_BENCHMARK_VARIANTS="${UVJSON_BENCHMARK_VARIANTS:-TwoStageIndexUtf8,TwoStageSchemaUtf8,Stage1RefillUtf8,GenericStructuralUtf8,GenericSchemaUtf8}"

UVJSON_BENCHMARK=1 UVJSON_BENCHMARK_OUT="$WORK/uvjson_bench.md" UVJSON_BENCHMARK_DUMP="$INPUTS" \
    "$UNITY" -batchmode -projectPath "$PROJECT" -runTests -testPlatform EditMode -testFilter ValidatorBenchmarks.Throughput \
    -testResults "$WORK/bench.xml" -logFile "$WORK/bench.log" --burst-force-sync-compilation || true

if ! grep -q 'result="Passed"' "$WORK/bench.xml" 2>/dev/null; then
    echo "The uvjson benchmark failed; see $WORK/bench.log and $WORK/bench.xml." >&2
    exit 1
fi

# 3. simdjson on the same bytes
NAMES="monkey int64 strings pretty nested shortstrings decimals nonascii small"

# simdjson's own documents, dumped only where External/simdjson-data exists
for name in twitter citm_catalog canada; do
    if [ -f "$INPUTS/$name.json" ]; then NAMES="$NAMES $name"; fi
done

"$WORK/bench.exe" "$(cygpath -w "$INPUTS")" $NAMES \
    > "$WORK/simdjson_bench.md"

echo "uvjson:   $WORK/uvjson_bench.md"
echo "simdjson: $WORK/simdjson_bench.md"
