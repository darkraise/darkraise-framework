#!/usr/bin/env bash
# Run Darkraise.Imaging.Tests or Darkraise.Imaging.Editor.Tests the safe way: one namespace shard per run
# (the corpus shards need gigabytes, so they never share a process), each bounded by a timeout, leftover
# test processes from this run killed, the build server shut down afterwards. Both suites use Microsoft
# Testing Platform, which tools/test.sh (VSTest, testhost) does not drive.
#
#   tools/test-imaging.sh                                    every namespace, one at a time
#   tools/test-imaging.sh Darkraise.Imaging.Tests.Color      one namespace (exact; children are separate)
#   tools/test-imaging.sh --project editor [namespace...]    the editor's suite (default: --project imaging)
#   tools/test-imaging.sh --timeout 3600 --no-build ...      per-shard budget in seconds (default 1800)
#   tools/test-imaging.sh --trx <dir> ...                    also write one TRX file per shard into <dir>
#   tools/test-imaging.sh --filter-not-trait <Name=Value> ... leave out the tests carrying that trait
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=1800; NOBUILD=""; PROJECT=imaging; SHARDS=(); TRX_DIR=""; EXTRA=()
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    --project) PROJECT="$2"; shift 2 ;;
    --trx) TRX_DIR="$2"; shift 2 ;;
    --filter-not-trait) EXTRA+=(--filter-not-trait "$2"); shift 2 ;;
    -h|--help) sed -n '2,12p' "$0"; exit 0 ;;
    *) SHARDS+=("$1"); shift ;;
  esac
done

case "$PROJECT" in
  imaging) SUITE=Darkraise.Imaging.Tests; TFM=net10.0 ;;
  editor) SUITE=Darkraise.Imaging.Editor.Tests; TFM=net10.0-windows ;;
  *) echo "unknown --project '$PROJECT' (imaging or editor)"; exit 2 ;;
esac
SUITE_RE="${SUITE//./\\.}"
PROJ="$ROOT/tests/$SUITE/$SUITE.csproj"
EXE="$ROOT/tests/$SUITE/bin/Release/$TFM/$SUITE.exe"
START=$(date +%s)
LOG="$RUN_DIR/test-imaging-$PROJECT-$(date +%Y%m%d-%H%M%S).log"

if [ -z "$NOBUILD" ]; then
  timeout 900 dotnet build "$PROJ" -c Release -v q -nologo >"$LOG" 2>&1 \
    || { grep -E "error [A-Z]+[0-9]+" "$LOG" | awk '!seen[$0]++' | head -50; build_server_shutdown; exit 1; }
fi

# --no-ansi on every run: under GITHUB_ACTIONS the runner colours its output, and an escape code at the start
# of a line hides the discovery summary and the shard totals from the patterns below.
LISTED=""
if [ ${#SHARDS[@]} -eq 0 ]; then
  [ -x "$EXE" ] || { echo "test executable not found: $EXE"; build_server_shutdown; exit 1; }
  LISTING=$("$EXE" --list-tests --no-ansi ${EXTRA[@]+"${EXTRA[@]}"} 2>/dev/null)
  LISTED=$(echo "$LISTING" | sed -nE 's/^Test discovery summary: found ([0-9]+) test.*/\1/p' | tail -1)
  mapfile -t SHARDS < <(echo "$LISTING" \
    | sed -nE "s/^[[:space:]]+($SUITE_RE(\\.[^ .(]+)*)\\.[^ .(]+\\.[^ .(]+([ (].*)?\$/\\1/p" | sort -u)
  if [ -z "$LISTED" ]; then
    echo "the suite's listing reports no test count"; build_server_shutdown; exit 1
  fi
  if [ ${#SHARDS[@]} -eq 0 ]; then
    echo "no test shards discovered (listing reported ${LISTED:-no count})"; build_server_shutdown; exit 1
  fi
fi

[ -n "$TRX_DIR" ] && mkdir -p "$TRX_DIR"
RC=0; TOTAL=0
for ns in "${SHARDS[@]}"; do
  ARGS=(--filter-namespace "$ns" --no-ansi ${EXTRA[@]+"${EXTRA[@]}"})
  [ -n "$TRX_DIR" ] && ARGS+=(--report-trx --report-trx-filename "$ns.trx" --results-directory "$TRX_DIR")
  OUT=$(timeout "$TIMEOUT" "$EXE" "${ARGS[@]}" 2>&1); SHARD_RC=$?
  echo "$OUT" >>"$LOG"
  COUNT=$(echo "$OUT" | sed -nE 's/^[[:space:]]+total: ([0-9]+).*/\1/p' | tail -1)
  FAILED=$(echo "$OUT" | sed -nE 's/^[[:space:]]+failed: ([0-9]+).*/\1/p' | tail -1)
  printf '%-60s total %5s  failed %s\n' "$ns" "${COUNT:-?}" "${FAILED:-?}"
  [ $SHARD_RC -eq 124 ] && echo "  TIMED OUT after ${TIMEOUT}s"
  [ $SHARD_RC -ne 0 ] && { RC=1; echo "$OUT" | grep -E "^failed " | head -20; }
  TOTAL=$((TOTAL + ${COUNT:-0}))
done
echo "--- summary: $TOTAL tests in ${#SHARDS[@]} shards (log: $(winpath "$LOG"))"
# A theory's data rows run as separate tests but list as one, so the run total may exceed the listing;
# fewer than listed means a namespace was never run.
if [ -n "$LISTED" ] && [ "$TOTAL" -lt "$LISTED" ]; then
  echo "shards ran $TOTAL tests but the suite lists $LISTED: a namespace is missing"
  RC=1
fi

kill_spawned_since "$SUITE_RE" "$START"
build_server_shutdown
echo "exit $RC"
exit $RC
