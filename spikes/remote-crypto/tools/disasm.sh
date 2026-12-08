#!/usr/bin/env bash
# Writes the listing of emitted code that scan.py reads.
#
# Usage: disasm.sh jit <executable> <out.txt>
#        disasm.sh aot <binary> <out.txt>
#
# jit: runs `<executable> warm` twice, never through `dotnet run`. The first run lists every method of the types
#      entries.txt and units.txt name into <out.txt>, with the JIT's summary of what it compiled at which tier.
#      The second, under DOTNET_ReadyToRun=0, lists the methods callees.txt names into <out.txt>.r2r0.txt, which
#      is written empty when callees.txt names none.
#      The runtime's tiering thread writes to the same file as the main thread, and their output can interleave
#      inside a line. Each run is taken again until garbled.py finds no such line; after eight runs the one with
#      the fewest is kept and its count is printed on stderr.
# aot: disassembles the published binary (dumpbin beside the PDB on Windows, objdump on Linux) and keeps the
#      functions `scan.py --closure` selects. DUMPBIN names dumpbin.exe when vswhere cannot find it.
#
# Exit: 0; 1 when a run or the disassembler fails; 2 on a usage error.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
project=$(cd "$here/.." && pwd)

if [ $# -ne 3 ]; then
  echo "usage: disasm.sh jit|aot <executable> <out.txt>" >&2
  exit 2
fi
mode=$1
binary=$2
out=$3

python=$(command -v python3 || command -v python) || { echo "disasm: no python" >&2; exit 1; }
[ -f "$binary" ] || { echo "disasm: no file $binary" >&2; exit 1; }

windows=0
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) windows=1 ;; esac

# The runtime and dumpbin are Windows programs there: they take Windows paths.
native() { if [ "$windows" -eq 1 ]; then cygpath -m "$1"; else printf '%s\n' "$1"; fi; }

mkdir -p "$(dirname "$out")"
out="$(cd "$(dirname "$out")" && pwd)/$(basename "$out")"

names() { tr -d '\r' <"$1" | sed '/^[[:space:]]*$/d'; }

# take <file>: runs `<binary> warm` with the JIT's listing written to <file>, under the DOTNET_ variables of the
# caller. Returns 1 when a run fails.
take() {
  local file=$1 best="" count attempt
  for attempt in 1 2 3 4 5 6 7 8; do
    rm -f "$file.try"
    DOTNET_JitStdOutFile="$(native "$file.try")" "$binary" warm >/dev/null || return 1
    [ -f "$file.try" ] || : >"$file.try"
    count=$("$python" "$here/garbled.py" "$(native "$file.try")") || return 1
    if [ -z "$best" ] || [ "$count" -lt "$best" ]; then
      best=$count
      mv -f "$file.try" "$file"
    fi
    [ "$best" -eq 0 ] && break
  done
  rm -f "$file.try"
  [ "$best" -eq 0 ] || echo "disasm: $best interleaved lines left in $file after 8 runs" >&2
  return 0
}

case "$mode" in
  jit)
    patterns=""
    for type in $(cat "$project/entries.txt" "$project/units.txt" | tr -d '\r' | sed -n 's/^\([^:]*\):.*$/\1/p' | sort -u); do
      patterns="$patterns *$type:*"
    done
    rm -f "$out" "$out.r2r0.txt"
    DOTNET_JitDisasm="${patterns# }" DOTNET_JitDisasmSummary=1 take "$out" ||
      { echo "disasm: warm failed" >&2; exit 1; }
    [ -s "$out" ] || { echo "disasm: the JIT wrote no listing" >&2; exit 1; }

    : >"$out.r2r0.txt"
    patterns=""
    while IFS= read -r callee; do
      case "$callee" in *:*) patterns="$patterns *$callee" ;; esac
    done < <(names "$project/callees.txt")
    if [ -n "$patterns" ]; then
      DOTNET_ReadyToRun=0 DOTNET_JitDisasm="${patterns# }" take "$out.r2r0.txt" ||
        { echo "disasm: warm failed under DOTNET_ReadyToRun=0" >&2; exit 1; }
    fi
    ;;
  aot)
    whole=$(mktemp)
    trap 'rm -f "$whole"' EXIT
    if [ "$windows" -eq 1 ]; then
      dumpbin=${DUMPBIN:-}
      if [ -z "$dumpbin" ]; then
        vswhere="/c/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe"
        dumpbin=$("$vswhere" -latest -products '*' -find 'VC/Tools/MSVC/*/bin/Hostx64/x64/dumpbin.exe' | tr -d '\r' | tail -n 1)
      fi
      [ -n "$dumpbin" ] || { echo "disasm: dumpbin not found; set DUMPBIN" >&2; exit 1; }
      MSYS_NO_PATHCONV=1 "$(cygpath -u "$dumpbin")" -disasm:nobytes "$(cygpath -w "$binary")" >"$whole" ||
        { echo "disasm: dumpbin failed" >&2; exit 1; }
    else
      objdump -d -M intel --no-show-raw-insn "$binary" >"$whole" || { echo "disasm: objdump failed" >&2; exit 1; }
    fi
    "$python" "$here/scan.py" --closure "$(native "$whole")" >"$out" || exit 1
    ;;
  *)
    echo "usage: disasm.sh jit|aot <executable> <out.txt>" >&2
    exit 2
    ;;
esac
