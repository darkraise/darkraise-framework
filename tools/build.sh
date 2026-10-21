#!/usr/bin/env bash
# Build a project or the solution and report diagnostics exactly once each. MSBuild's terminal
# logger double-emits every diagnostic, and a hand-typed grep can drop error codes it did not expect,
# so this prints every error line deduplicated and never filters by code.
#
#   tools/build.sh                                   whole solution
#   tools/build.sh src/Darkraise.Win32UI/Darkraise.Win32UI.csproj
#   tools/build.sh --warnings <target>               also list warnings (deduplicated)
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT=900; WARN=""; TARGET="$ROOT/Darkraise Framework.slnx"
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) TIMEOUT="$2"; shift 2 ;;
    --warnings) WARN=1; shift ;;
    -h|--help) sed -n '2,9p' "$0"; exit 0 ;;
    *) TARGET="$1"; shift ;;
  esac
done

LOG="$RUN_DIR/build-$(date +%Y%m%d-%H%M%S).log"
echo "dotnet build \"$TARGET\" (timeout ${TIMEOUT}s, log: $(winpath "$LOG"))"
timeout "$TIMEOUT" dotnet build "$TARGET" "${BUILD_FLAGS[@]}" --nologo -v q >"$LOG" 2>&1
RC=$?

ERRORS=$(grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++')
WARNINGS=$(grep -E ": warning " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++')
NERR=$(printf '%s' "$ERRORS" | grep -c . || true)
NWARN=$(printf '%s' "$WARNINGS" | grep -c . || true)

[ -n "$ERRORS" ] && { echo "--- errors ($NERR)"; printf '%s\n' "$ERRORS"; }
[ -n "$WARN" ] && [ -n "$WARNINGS" ] && { echo "--- warnings ($NWARN)"; printf '%s\n' "$WARNINGS"; }
if [ $RC -eq 124 ]; then echo "TIMED OUT after ${TIMEOUT}s"; fi
echo "errors: $NERR  warnings: $NWARN  exit: $RC"
build_server_shutdown
[ $RC -eq 0 ] && [ "$NERR" -eq 0 ]
