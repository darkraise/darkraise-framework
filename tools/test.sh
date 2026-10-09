#!/usr/bin/env bash
# Run the framework test suites the safe way: bounded by a timeout, failures printed once, leftover
# test hosts from this run killed, the build server shut down afterwards.
#
#   tools/test.sh                          both suites: core, then Win32UI
#   tools/test.sh --project core           tests/Darkraise.Tests only (the portable core)
#   tools/test.sh --project win32ui        tests/Darkraise.Win32UI.Tests only
#   tools/test.sh NodeGraph                FullyQualifiedName~NodeGraph in each suite run
#   tools/test.sh --timeout 900 Card       custom budget per suite in seconds (default 1800)
#   tools/test.sh --no-build               skip the build step (suites were built already)
#   tools/test.sh --raw ...                also print the untouched dotnet output
#   tools/test.sh --help                   print this help
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; FILTER=""; NOBUILD=""; RAW=""; PROJECT=all
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --project) PROJECT="$2"; shift 2 ;;
    --no-build) NOBUILD="--no-build"; shift ;;
    --raw) RAW=1; shift ;;
    -h|--help) sed -n '2,12p' "$0"; exit 0 ;;
    *) FILTER="$1"; shift ;;
  esac
done

case "$PROJECT" in
  core) SUITES=(core) ;;
  win32ui) SUITES=(win32ui) ;;
  all) SUITES=(core win32ui) ;;
  *) echo "unknown --project '$PROJECT' (core|win32ui|all)" >&2; exit 2 ;;
esac

START=$(date +%s)
OVERALL=0

run_suite() {
  local name=$1 proj=$2 log rc
  log="$RUN_DIR/test-$name-$(date +%Y%m%d-%H%M%S).log"
  local args=(test "$proj" --nologo -v q)
  [ -n "$NOBUILD" ] && args+=("$NOBUILD")
  [ -n "$FILTER" ] && args+=(--filter "FullyQualifiedName~$FILTER")

  echo "=== $name: dotnet ${args[*]}  (timeout ${TIMEOUT}s, log: $(winpath "$log"))"
  timeout "$TIMEOUT" dotnet "${args[@]}" >"$log" 2>&1
  rc=$?
  # A filter aimed at one suite matches nothing in the other; that is not a failure.
  if [ $rc -ne 0 ] && [ $rc -ne 124 ] && grep -q "No test matches the given testcase filter" "$log" \
    && ! grep -qE "error [A-Z]+[0-9]+" "$log"; then
    echo "$name: no test matches the filter"
    rc=0
  fi

  if [ -n "$RAW" ]; then cat "$log"; fi
  echo "--- $name: build errors"
  grep -E "error [A-Z]+[0-9]+" "$log" | awk '!seen[$0]++' | head -50
  echo "--- $name: failed tests"
  grep -E "^[[:space:]]*(Failed|\[FAIL\]) " "$log" | sed -E 's/^[[:space:]]+//' | awk '!seen[$0]++' | head -100
  echo "--- $name: summary"
  grep -E "^(Passed!|Failed!|Test summary|  Total tests|  Failed:|  Passed:|  Skipped:|Test Run )" "$log" | awk '!seen[$0]++'
  if [ $rc -eq 124 ]; then echo "$name: TIMED OUT after ${TIMEOUT}s"; fi
  echo "$name: exit $rc"
  if [ $rc -ne 0 ]; then OVERALL=1; fi
}

for suite in "${SUITES[@]}"; do
  case "$suite" in
    core) run_suite core "$CORE_TESTS_PROJ" ;;
    win32ui) run_suite win32ui "$WIN32UI_TESTS_PROJ" ;;
  esac
done

kill_spawned_since 'testhost' "$START"
build_server_shutdown
echo "exit $OVERALL"
exit $OVERALL
