#!/usr/bin/env bash
# Run the data tests under a CPU quota: a test that only passes on an idle host fails here. Linux with systemd only.
#
#   tools/data/load_run.sh                          one run at one CPU
#   tools/data/load_run.sh --quota 50 --runs 3      half a CPU, three times
#   tools/data/load_run.sh --servers FILE           announce the servers of a servers file (servers.py up); without it,
#                                                   those DARKRAISE_DATA_SERVERS names, else the server tests skip
#   tools/data/load_run.sh --no-build               run the Release build as it is
#   tools/data/load_run.sh --timeout 1800           seconds per test process (default 1800)
#
# A run is the data namespaces of Darkraise.Tests, then those of Darkraise.Acceptance.Tests, without Category=Timing,
# each in a systemd scope of its own with 6 GB of memory and no swap. The table gives each process's counts, its time and
# the memory peak of its scope, child processes included; the failed tests follow. Logs are in artifacts/load.
# Exit: 0 when every process passed, 1 otherwise, 2 for bad arguments.
set -uo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

QUOTA=100; RUNS=1; SERVERS=${DARKRAISE_DATA_SERVERS:-}; NOBUILD=""; TIMEOUT=1800
bad_arguments() { echo "$1" >&2; exit 2; }
while [ $# -gt 0 ]; do
  case "$1" in
    --quota | --runs | --timeout)
      [[ "${2:-}" =~ ^[1-9][0-9]*$ ]] || bad_arguments "$1 takes a positive number, not '${2:-}'"
      case "$1" in --quota) QUOTA=$2 ;; --runs) RUNS=$2 ;; --timeout) TIMEOUT=$2 ;; esac
      shift 2 ;;
    --servers) [ -f "${2:-}" ] || bad_arguments "--servers: no file '${2:-}'"; SERVERS=$(realpath "$2"); shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    -h | --help) sed -n '2,15p' "${BASH_SOURCE[0]}"; exit 0 ;;
    *) bad_arguments "unknown argument '$1'" ;;
  esac
done

SCOPE=(systemd-run --scope -q -p MemoryMax=6G)
[ "$(id -u)" -eq 0 ] || SCOPE+=(--user)
"${SCOPE[@]}" -- true 2>/dev/null || { echo "systemd-run cannot start a scope here" >&2; exit 1; }

LOGS="$ROOT/artifacts/load/$(date +%Y%m%d-%H%M%S)"
mkdir -p "$LOGS"
# The acceptance project references Darkraise.Tests, so its build builds both.
if [ -z "$NOBUILD" ] && ! "${SCOPE[@]}" -p CPUQuota=800% -- timeout 900 dotnet build --disable-build-servers -m:2 \
  -c Release -v q -nologo "$ROOT/tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj" >"$LOGS/build.log" 2>&1; then
  grep -E ": error " "$LOGS/build.log" | sort -u | head -30
  echo "build failed, see $LOGS/build.log"
  exit 1
fi

# The runtime takes its processor count from the quota, and at one processor the tests would run one at a time: eight
# threads that share the quota are what a busy host looks like.
export DOTNET_PROCESSOR_COUNT=8
unset DARKRAISE_DATA_SERVERS
[ -n "$SERVERS" ] && export DARKRAISE_DATA_SERVERS=$SERVERS

field() { sed -nE "s/^[[:space:]]+$1: ([0-9]+).*/\\1/p" "$2" | tail -1; }
FAILED=0
echo "quota $QUOTA%, servers ${SERVERS:-none}, logs $LOGS"
printf '%-4s %-26s %7s %7s %8s %9s %9s\n' run process total failed skipped seconds peak-MB
for ((run = 1; run <= RUNS; run++)); do
  for assembly in Darkraise.Tests Darkraise.Acceptance.Tests; do
    log="$LOGS/$run-$assembly.log"
    started=$SECONDS
    # The scope's own shell reads the peak, because the scope's group is gone once it ends.
    "${SCOPE[@]}" -p MemorySwapMax=0 -p "CPUQuota=$QUOTA%" -- bash -c '
      timeout "$1" dotnet "$2" --no-ansi --filter-namespace Darkraise.Tests.Data --filter-namespace "Darkraise.Tests.Data.*" \
        --filter-not-trait Category=Timing
      status=$?
      echo "peak $(cat "/sys/fs/cgroup$(cut -d: -f3 /proc/self/cgroup)/memory.peak")"
      exit $status' load "$TIMEOUT" "$ROOT/tests/$assembly/bin/Release/net11.0/$assembly.dll" >"$log" 2>&1
    status=$?
    peak=$(sed -n 's/^peak //p' "$log" | tail -1)
    printf '%-4s %-26s %7s %7s %8s %9s %9s\n' "$run" "$assembly" "$(field total "$log")" "$(field failed "$log")" \
      "$(field skipped "$log")" $((SECONDS - started)) $((${peak:-0} / 1000000))
    if [ $status -ne 0 ]; then
      FAILED=1
      grep -E '^failed ' "$log" | sort -u | sed 's/^/     /'
      [ $status -eq 124 ] && echo "     TIMED OUT after ${TIMEOUT}s"
      echo "     exit $status"
    fi
  done
done
exit $FAILED
