#!/usr/bin/env bash
# Run the framework test suite the safe way: bounded by a timeout, failures printed once, leftover
# test hosts from this run killed, the build server shut down afterwards.
#
#   tools/test.sh                      whole suite
#   tools/test.sh NodeGraph            FullyQualifiedName~NodeGraph
#   tools/test.sh --timeout 900 Card   custom budget in seconds (default 1800)
#   tools/test.sh --no-build           skip the build step (suite was built already)
#   tools/test.sh --raw ...            also print the untouched dotnet output
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; FILTER=""; NOBUILD=""; RAW=""
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --no-build) NOBUILD="--no-build"; shift ;;
    --raw) RAW=1; shift ;;
    -h|--help) sed -n '2,10p' "$0"; exit 0 ;;
    *) FILTER="$1"; shift ;;
  esac
done

START=$(date +%s)
LOG="$RUN_DIR/test-$(date +%Y%m%d-%H%M%S).log"
ARGS=(test "$TESTS_PROJ" --nologo -v q)
[ -n "$NOBUILD" ] && ARGS+=("$NOBUILD")
[ -n "$FILTER" ] && ARGS+=(--filter "FullyQualifiedName~$FILTER")

echo "dotnet ${ARGS[*]}  (timeout ${TIMEOUT}s, log: $(winpath "$LOG"))"
timeout "$TIMEOUT" dotnet "${ARGS[@]}" >"$LOG" 2>&1
RC=$?

if [ -n "$RAW" ]; then cat "$LOG"; fi
echo "--- build errors"
grep -E "error [A-Z]+[0-9]+" "$LOG" | awk '!seen[$0]++' | head -50
echo "--- failed tests"
grep -E "^[[:space:]]*(Failed|\[FAIL\]) " "$LOG" | sed -E 's/^[[:space:]]+//' | awk '!seen[$0]++' | head -100
echo "--- summary"
grep -E "^(Passed!|Failed!|Test summary|  Total tests|  Failed:|  Passed:|  Skipped:|Test Run )" "$LOG" | awk '!seen[$0]++'
if [ $RC -eq 124 ]; then echo "TIMED OUT after ${TIMEOUT}s"; fi

kill_spawned_since 'testhost' "$START"
build_server_shutdown
echo "exit $RC"
exit $RC
