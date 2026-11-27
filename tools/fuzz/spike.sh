#!/usr/bin/env bash
#
# Checks that SharpFuzz and the vendored libFuzzer driver work together on this host.
#
#   tools/fuzz/spike.sh <published dir> <sharpfuzz exe>
#
# Prints one "SPIKE <check>: <result>" line per check. A check's result never fails the script; only bad usage or a
# missing tool does.
set -uo pipefail

[ $# -eq 2 ] || { echo "usage: tools/fuzz/spike.sh <published dir> <sharpfuzz exe>" >&2; exit 2; }
published=$1
sharpfuzz=$2
root=$(cd "$(dirname "$0")/../.." && pwd -P)
work=$(mktemp -d "${RUNNER_TEMP:-/tmp}/fuzz-spike.XXXXXX")
echo "work: $work on $(hostname)"

driver=$work/libfuzzer-dotnet
# FUZZ_RESOURCE_DIR is set by the job's link check when the libFuzzer runtime is not installed on the host.
resource=()
if [ -n "${FUZZ_RESOURCE_DIR:-}" ]; then resource=(-resource-dir "$FUZZ_RESOURCE_DIR"); fi
if clang -O2 -fsanitize=fuzzer "${resource[@]}" "$root/tools/fuzz/libfuzzer-dotnet.cc" -o "$driver"; then
    echo "SPIKE link: ok ($(clang --version | head -n 1))"
else
    echo "SPIKE link: failed ($(clang --version | head -n 1))"
    exit 0
fi

app=$work/app
cp -R "$published" "$app"
before=$(sha256sum "$app/Darkraise.dll" | cut -d' ' -f1)
"$sharpfuzz" "$app/Darkraise.dll" Darkraise.Imaging.Codecs
after=$(sha256sum "$app/Darkraise.dll" | cut -d' ' -f1)
echo "Darkraise.dll sha256 before: $before"
echo "Darkraise.dll sha256 after:  $after"
if [ "$before" != "$after" ]; then echo "SPIKE instrument: changed"; else echo "SPIKE instrument: unchanged"; fi
target=$app/darkraise-fuzz

# The PNG signature is compared by an uninstrumented BCL call, so coverage can only grow from a seed past it.
seeds=$work/seeds
mkdir -p "$seeds"
python3 - "$seeds/seed.png" <<'PY'
import struct, sys, zlib

def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

rows = b"".join(b"\x00" + bytes(v for x in range(4) for v in (x * 64, y * 64, (x + y) * 32, 255)) for y in range(4))
png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 4, 4, 8, 6, 0, 0, 0))
png += chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b"")
open(sys.argv[1], "wb").write(png)
PY

# Runs the driver in its own process group, then reports and kills whatever of the group is left.
# Usage: fuzz <name> <libFuzzer and driver arguments>...; sets $status and writes $work/<name>.log.
fuzz() {
    local name=$1
    shift
    setsid "$driver" "$@" --target_path="$target" > "$work/$name.log" 2>&1 &
    local pid=$!
    wait "$pid"
    status=$?
    local left
    left=$(pgrep -af darkraise-fuzz || true)
    echo "--- $name: exit $status; pgrep -af darkraise-fuzz:"
    echo "${left:-(none)}"
    if [ -n "$left" ]; then echo "SPIKE survive-$name: child alive after the driver"; else echo "SPIKE survive-$name: none"; fi
    kill -KILL -- "-$pid" 2> /dev/null || true
    tail -n 40 "$work/$name.log"
}

coverage() {
    local name=$1
    mkdir -p "$work/corpus-$name"
    fuzz "$name" -max_total_time=60 -print_final_stats=1 "--target_arg=spike=$name" "$work/corpus-$name" "$seeds"
    inited=$(grep -m 1 'INITED' "$work/$name.log" | sed -n 's/.* ft: \([0-9]*\).*/\1/p')
    final=$(grep ' ft: ' "$work/$name.log" | tail -n 1 | sed -n 's/.* ft: \([0-9]*\).*/\1/p')
    inited=${inited:-0}
    final=${final:-0}
    echo "$name: INITED ft $inited, final ft $final, $(ls "$work/corpus-$name" | wc -l | tr -d ' ') units, exit $status"
}

coverage return
return_inited=$inited
if [ "$final" -gt "$inited" ]; then
    echo "SPIKE ft-growth: ok (INITED ft $inited, final ft $final)"
else
    echo "SPIKE ft-growth: failed (INITED ft $inited, final ft $final)"
fi
coverage return-thread
if [ $((inited * 2)) -ge "$return_inited" ] && [ "$final" -gt "$inited" ]; then
    echo "SPIKE thread-coverage: ok (INITED ft $inited against return's $return_inited, final ft $final)"
else
    echo "SPIKE thread-coverage: failed (INITED ft $inited against return's $return_inited, final ft $final)"
fi

mkdir -p "$work/merged"
fuzz merge -merge=1 --target_arg=spike=return "$work/merged" "$work/corpus-return"
echo "SPIKE merge: exit $status, $(ls "$work/corpus-return" | wc -l | tr -d ' ') units in, $(ls "$work/merged" | wc -l | tr -d ' ') units out"

mkdir -p "$work/throw"
fuzz throw -max_total_time=60 "-artifact_prefix=$work/throw/" --target_arg=spike=throw
echo "SPIKE throw: exit $status, artifacts [$(ls "$work/throw" | tr '\n' ' ')], $(grep -c 'InvalidOperationException' "$work/throw.log") exception lines, $(grep -m 1 -o 'ERROR: libFuzzer: [a-z -]*' "$work/throw.log" || echo 'no libFuzzer error')"

mkdir -p "$work/spin"
fuzz spin -timeout=5 -max_total_time=60 "-artifact_prefix=$work/spin/" --target_arg=spike=spin
if grep -q 'ERROR: libFuzzer: timeout' "$work/spin.log"; then
    echo "SPIKE timeout: fired (exit $status, artifacts [$(ls "$work/spin" | tr '\n' ' ')])"
else
    echo "SPIKE timeout: did not fire (exit $status)"
fi

mkdir -p "$work/abort"
fuzz abort -max_total_time=60 "-artifact_prefix=$work/abort/" --target_arg=spike=abort
echo "SPIKE child-death: exit $status, artifacts [$(ls "$work/abort" | tr '\n' ' ')], $(grep -m 1 -o 'The child process terminated unexpectedly\.\|ERROR: libFuzzer: [a-z -]*' "$work/abort.log" || echo 'no driver or libFuzzer message')"

fuzz args -runs=3 --target_arg=spike=args --target_arg=second
echo "SPIKE target-arg: $(grep -m 1 'spike args:' "$work/args.log" || echo 'no args line')"
exit 0
