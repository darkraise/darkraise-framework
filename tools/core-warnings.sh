#!/usr/bin/env bash
# Count the warnings src/Darkraise raises under the strict analysis level, each once, optionally only
# those in files under given path prefixes. It rebuilds without incremental reuse (an unchanged project
# reports no warnings) and keeps warnings as warnings, so every one is listed. It never kills a process
# and never shuts the build server down, so several worktrees can run it at once.
#
#   tools/core-warnings.sh                        every warning in src/Darkraise
#   tools/core-warnings.sh Text/Epub/ Games/      only files under these prefixes (relative to src/Darkraise)
#   tools/core-warnings.sh --except Text/Epub/    only files under none of these prefixes
#
# Exit: 0 when no warning remains, 1 when some do, 2 on a build error or a timeout.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

EXCEPT=0; PREFIXES=""
while [ $# -gt 0 ]; do
  case "$1" in
    --except) EXCEPT=1; shift ;;
    -h|--help) sed -n '2,11p' "$0"; exit 0 ;;
    *) PREFIXES="$PREFIXES $1"; shift ;;
  esac
done

LOG="$RUN_DIR/core-warnings-$$.log"
trap 'rm -f "$LOG"' EXIT
timeout 900 dotnet build "$ROOT/src/Darkraise/Darkraise.csproj" --no-incremental --disable-build-servers --nologo -v q \
  -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false >"$LOG" 2>&1
RC=$?

if [ $RC -eq 124 ]; then echo "TIMED OUT after 900s"; exit 2; fi
ERRORS=$(grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++')
if [ -n "$ERRORS" ] || [ $RC -ne 0 ]; then
  [ -n "$ERRORS" ] && printf '%s\n' "$ERRORS"
  echo "build failed (exit $RC)"
  exit 2
fi

WARNINGS=$(grep -E ": warning " "$LOG" | sed -E 's/ \[[^]]*\]$//' | tr '\\' '/' | sed -E 's#^.*src/Darkraise/##' \
  | awk '!seen[$0]++' \
  | awk -v prefixes="$PREFIXES" -v except="$EXCEPT" '
      BEGIN { n = split(prefixes, p, " ") }
      {
        hit = 0
        for (i = 1; i <= n; i++) if (index($0, p[i]) == 1) { hit = 1; break }
        if (n == 0 || (except ? !hit : hit)) print
      }')
N=$(printf '%s' "$WARNINGS" | grep -c . || true)

if [ "$N" -gt 0 ]; then
  printf '%s\n' "$WARNINGS"
  echo "--- per rule"
  printf '%s\n' "$WARNINGS" | grep -oE ': warning [A-Za-z]+[0-9]+' | awk '{ print $3 }' | sort | uniq -c | sort -rn
fi
echo "total: $N"
[ "$N" -eq 0 ]
