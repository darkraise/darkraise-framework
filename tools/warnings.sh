#!/usr/bin/env bash
# Count the warnings a project raises under the strict analysis level, each once, optionally only those in
# files under given path prefixes. It rebuilds in Debug without incremental reuse (an unchanged project
# reports no warnings) and keeps warnings as warnings, so every one is listed. Warnings of the projects it
# references are left out: the analysis level given on the command line reaches them too. It never kills a
# process and never shuts the build server down, so several worktrees can run it at once.
#
#   tools/warnings.sh win32ui                         every warning in src/Darkraise.Win32UI
#   tools/warnings.sh core Text/Epub/ Games/          only files under these prefixes (relative to the project, or src/<project>/...)
#   tools/warnings.sh win32ui --except Controls/      only files under none of these prefixes
#
# Projects: core (src/Darkraise), win32ui (src/Darkraise.Win32UI).
# Exit: 0 when no warning remains, 1 when some do, 2 on a build error, a timeout or bad arguments.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

usage() { awk 'NR == 1 { next } /^#/ { sub(/^# ?/, ""); print; next } { exit }' "$0"; }
bad_arguments() { echo "$1" >&2; exit 2; }

PROJECT=""; EXCEPT=0; PREFIXES=""
while [ $# -gt 0 ]; do
  case "$1" in
    --except) EXCEPT=1; shift ;;
    -h|--help) usage; exit 0 ;;
    -*) bad_arguments "unknown option '$1'" ;;
    *) if [ -z "$PROJECT" ]; then PROJECT="$1"; else PREFIXES="$PREFIXES $1"; fi; shift ;;
  esac
done

case "$PROJECT" in
  core) NAME=Darkraise ;;
  win32ui) NAME=Darkraise.Win32UI ;;
  "") bad_arguments "name a project: core or win32ui" ;;
  *) bad_arguments "unknown project '$PROJECT' (core or win32ui)" ;;
esac
[ $EXCEPT -eq 1 ] && [ -z "$PREFIXES" ] && bad_arguments "--except needs at least one path prefix"
# Warnings are matched by their path inside the project, so a repository-relative prefix (src/<project>/...) loses
# that part first; without it, such a prefix matched nothing and the run read as clean.
NORMALISED=""
for prefix in $PREFIXES; do
  prefix=${prefix//\\//}
  prefix=${prefix#./}
  NORMALISED="$NORMALISED ${prefix#"src/$NAME/"}"
done
PREFIXES=$NORMALISED

LOG="$RUN_DIR/warnings-$PROJECT-$$.log"
trap 'rm -f "$LOG"' EXIT
timeout 900 dotnet build "$ROOT/src/$NAME/$NAME.csproj" --no-incremental --disable-build-servers --nologo -v q \
  -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=false >"$LOG" 2>&1
RC=$?

if [ $RC -eq 124 ]; then echo "TIMED OUT after 900s"; exit 2; fi
ERRORS=$(grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++')
if [ -n "$ERRORS" ] || [ $RC -ne 0 ]; then
  [ -n "$ERRORS" ] && printf '%s\n' "$ERRORS"
  echo "build failed (exit $RC)"
  exit 2
fi

# A warning of this project loses its path up to the project folder. One that names a file elsewhere in the
# repository belongs to a referenced project and is dropped; one that names no repository file is kept.
WARNINGS=$(grep -E ": warning " "$LOG" | sed -E 's/ \[[^]]*\]$//' | tr '\\' '/' \
  | awk -v own="/src/$NAME/" -v root="$(cygpath -m "$ROOT" 2>/dev/null || printf '%s' "$ROOT")/" '
      {
        i = index($0, own)
        if (i > 0) { print substr($0, i + length(own)); next }
        if (index(tolower($0), tolower(root)) == 0) print
      }' \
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
