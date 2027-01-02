#!/usr/bin/env bash
# Run the test suites the safe way: each suite's own executable (Microsoft Testing Platform), every test
# process bounded by a timeout, failures printed once, skipped tests named, leftover test processes killed; the
# build server stays up for the next run. Git Bash on Windows (developer machines, the Windows CI jobs) runs every suite;
# Linux runs core.
#
#   tools/test.sh                                  core, then win32ui
#   tools/test.sh --project all                    core, win32ui, editor (or a comma list of them)
#   tools/test.sh --project win32ui NodeGraph      only tests whose fully qualified name contains NodeGraph
#   tools/test.sh 'GitOperationIdTests|GitRunObserverTests'   alternatives split on |,
#                                                             each may start with FullyQualifiedName~
#   tools/test.sh --exclude-trait Category=Timing  leave out the tests carrying that trait (repeatable)
#   tools/test.sh --project editor --shard Darkraise.Imaging.Editor.Tests.Panels   one namespace (exact; repeatable)
#   tools/test.sh -c Release --no-build            one configuration for every selected suite; skip the build
#   tools/test.sh --project core --program framework --no-build   one of core's three programs alone: tests
#                                                  (Darkraise.Tests), acceptance or framework; without filter text
#   tools/test.sh --project core --program tests --part 1/2 --no-build   half of the program tests or framework: of
#                                                  tests, 1 is Darkraise.Imaging.Tests and below, 2 everything else
#   tools/test.sh --timeout 3600                   budget per test process in seconds (default 1800); a whole
#                                                  Darkraise.Tests.Git run under another session's load takes ~26 min: give it 3600
#   tools/test.sh --trx <dir>                      also write one TRX file per test process into <dir>
#   tools/test.sh --junit <dir>                    also write one JUnit XML file per test process into <dir>
#   tools/test.sh --raw                            also print the untouched test output
#
# core and win32ui run whole, in Debug, so Debug-only facts keep running; editor runs in Release, one process per
# namespace. core runs two xUnit executables, Darkraise.Tests and Darkraise.Acceptance.Tests (reports core.trx and
# core-acceptance.trx; with filter text the acceptance one is built and run only when an alternative contains
# "acceptance", any case), then tests/Darkraise.Core.Tests, the framework's own host (darkraise-core-tests), with
# the same filter text and excluded traits; its reports are core-native.trx and core-native.xml, and its journal
# core-native.journal in the run folder names the last test it started when it fails. A full core run (no filter text,
# no --no-build) first pulls the commit gate's LFS objects and exits 1, naming the git lfs pull command, when
# tools/lfs-pointers.py still finds pointer files; a filter text skips that check. The imaging corpus tests
# (Category=Corpus) read the whole LFS corpus: --exclude-trait Category=Corpus leaves them out. win32ui and editor
# share the desktop, so a run waits for any other worktree's run of them to finish (a machine-wide lock, held until
# this run exits).
# A suite in which the filter matched nothing prints "<suite>: no match", never "passed".
# Off Windows only core runs: the default and all select it alone, and naming win32ui or editor is refused.
# On Linux outside CI the run re-executes itself once inside a systemd scope capped at 6 GB of memory and eight
# cores (MemoryMax=6G, CPUQuota=800%), build included; DARKRAISE_TEST_CAPPED=1 says the caller already holds a cap.
# Exit: 0 when a suite ran a test and every suite that ran passed, 1 otherwise (none ran a test included),
# 2 for bad arguments.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
ARGS=("$@")

TIMEOUT=1800; TEXT=""; NOBUILD=""; RAW=""; PROJECT=""; CONFIG=""; TRX_DIR=""; JUNIT_DIR=""; PROGRAM=""; PART=""
SHARDS=(); EXCLUDES=()
bad_arguments() { echo "$1" >&2; exit 2; }
needs_value() { [ $# -ge 2 ] || bad_arguments "$1 needs a value"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --timeout) needs_value "$@"; TIMEOUT="$2"; shift 2 ;;
    --project) needs_value "$@"; PROJECT="$2"; shift 2 ;;
    --program)
      needs_value "$@"; PROGRAM="$2"; shift 2
      case "$PROGRAM" in
        tests|acceptance|framework) ;;
        *) bad_arguments "--program takes tests, acceptance or framework, not '$PROGRAM'" ;;
      esac ;;
    --part)
      needs_value "$@"; PART="$2"; shift 2
      case "$PART" in 1/2|2/2) ;; *) bad_arguments "--part takes 1/2 or 2/2, not '$PART'" ;; esac ;;
    --shard) needs_value "$@"; SHARDS+=("$2"); shift 2 ;;
    --exclude-trait) needs_value "$@"; EXCLUDES+=("$2"); shift 2 ;;
    -c) needs_value "$@"; CONFIG="$2"; shift 2 ;;
    --trx) needs_value "$@"; TRX_DIR="$2"; shift 2 ;;
    --junit) needs_value "$@"; JUNIT_DIR="$2"; shift 2 ;;
    --no-build) NOBUILD=1; shift ;;
    --raw) RAW=1; shift ;;
    -h|--help) sed -n '2,37p' "$0"; exit 0 ;;
    -*) bad_arguments "unknown option '$1'" ;;
    *) [ -z "$TEXT" ] || bad_arguments "one filter text at most: '$TEXT' and '$1'"; TEXT="$1"; shift ;;
  esac
done

if [ -n "$PROGRAM" ] && { [ "$PROJECT" != core ] || [ -z "$NOBUILD" ] || [ -n "$TEXT" ]; }; then
  bad_arguments "--program goes with --project core and --no-build, without filter text"
fi
if [ -n "$PART" ] && [ "$PROGRAM" != tests ] && [ "$PROGRAM" != framework ]; then
  bad_arguments "--part goes with --program tests or framework"
fi
[[ "$TIMEOUT" =~ ^[0-9]+$ ]] || bad_arguments "--timeout takes seconds, not '$TIMEOUT'"
case "$CONFIG" in ""|Debug|Release) ;; *) bad_arguments "-c takes Debug or Release, not '$CONFIG'" ;; esac
for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do
  [[ "$trait" =~ ^[^=]+=.+$ ]] || bad_arguments "--exclude-trait takes Name=Value, not '$trait'"
done
if [ -z "$ON_WINDOWS" ]; then
  case "$PROJECT" in "" | all) PROJECT=core ;; esac
else
  case "$PROJECT" in "") PROJECT="core,win32ui" ;; all) PROJECT="core,win32ui,editor" ;; esac
fi
# read -a drops a trailing empty field, which the loop below would otherwise never see.
case "$PROJECT" in *,) bad_arguments "an empty suite name in --project '$PROJECT'" ;; esac
IFS=',' read -r -a SUITES <<<"$PROJECT"
[ ${#SUITES[@]} -gt 0 ] || bad_arguments "no suite selected: --project takes core, win32ui, editor, all or a comma list"
for suite in "${SUITES[@]}"; do
  [ -n "$suite" ] || bad_arguments "an empty suite name in --project '$PROJECT'"
  suite_info "$suite" || bad_arguments "unknown suite '$suite' (core, win32ui, editor or all)"
  [ -n "$ON_WINDOWS" ] || [ "$suite" = core ] || bad_arguments "$suite runs on Windows only"
  if [ ${#SHARDS[@]} -gt 0 ] && [ "$SUITE_MODE" != sharded ]; then
    bad_arguments "--shard applies to editor only, not to $suite"
  fi
done

# An uncapped core suite takes every core of a shared dev host and starves everything else on it. A CI runner
# is sized for the suite and is left alone.
if [ -z "$ON_WINDOWS" ] && [ -z "${CI:-}" ] && [ -z "${DARKRAISE_TEST_CAPPED:-}" ] && command -v systemd-run >/dev/null 2>&1; then
  CAP=(systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%)
  [ "$(id -u)" -eq 0 ] || CAP+=(--user)
  if "${CAP[@]}" -- true 2>/dev/null; then
    export DARKRAISE_TEST_CAPPED=1
    exec "${CAP[@]}" -- bash "${BASH_SOURCE[0]}" ${ARGS[@]+"${ARGS[@]}"}
  fi
  echo "tools/test.sh: running without the resource cap: systemd-run cannot start a scope here" >&2
fi

# xUnit refuses its VSTest-syntax --filter next to any other filter option. So without filter text the
# simple options are used (--filter-not-trait, --filter-namespace), and with text everything goes into one
# expression. Its syntax needs a backslash before each of \ ( ) & | = ! ~
escape_filter() { printf '%s' "$1" | sed -E 's/[\\()&|=!~]/\\&/g'; }
SIMPLE=(); EXPRESSION=""; RUN_ACCEPTANCE=1
# The framework host matches each --filter as an id substring and takes --not-trait next to it.
NATIVE_ARGS=()
for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do NATIVE_ARGS+=(--not-trait "$trait"); done
if [ -n "$TEXT" ]; then
  # Not read -a: it drops a trailing empty field, and "A|" must be refused.
  rest=$TEXT; ALTS=(); RUN_ACCEPTANCE=""
  while :; do
    alt=${rest%%|*}; alt=${alt#FullyQualifiedName~}
    [ -n "$alt" ] || bad_arguments "an empty alternative in the filter text '$TEXT'"
    case "$alt" in *[Aa][Cc][Cc][Ee][Pp][Tt][Aa][Nn][Cc][Ee]*) RUN_ACCEPTANCE=1 ;; esac
    ALTS+=("FullyQualifiedName~$(escape_filter "$alt")")
    NATIVE_ARGS+=(--filter "$alt")
    case "$rest" in *"|"*) rest=${rest#*|} ;; *) break ;; esac
  done
  EXPRESSION=$(IFS='|'; printf '%s' "${ALTS[*]}")
  [ ${#ALTS[@]} -gt 1 ] && EXPRESSION="($EXPRESSION)"
  for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do
    EXPRESSION+="&$(escape_filter "${trait%%=*}")!=$(escape_filter "${trait#*=}")"
  done
else
  for trait in ${EXCLUDES[@]+"${EXCLUDES[@]}"}; do SIMPLE+=(--filter-not-trait "$trait"); done
fi
# Two filters for the namespace: xUnit's matches it exactly, and with a wildcard only what is below it.
case "$PROGRAM ${PART%/2}" in
  "tests 1") SIMPLE+=(--filter-namespace Darkraise.Imaging.Tests --filter-namespace "Darkraise.Imaging.Tests.*") ;;
  "tests 2") SIMPLE+=(--filter-not-namespace Darkraise.Imaging.Tests --filter-not-namespace "Darkraise.Imaging.Tests.*") ;;
  "framework "[12]) NATIVE_ARGS+=(--shard "$PART") ;;
esac

# Sets FILTER_ARGS for one test process. $1: the namespace, empty for a whole suite. $2: with filter text,
# the classes the listing found directly in that namespace, space separated.
build_filter() {
  local ns=$1 classes=$2 expression=$EXPRESSION group="" class
  FILTER_ARGS=()
  if [ -z "$TEXT" ]; then
    FILTER_ARGS=(${SIMPLE[@]+"${SIMPLE[@]}"})
    [ -n "$ns" ] && FILTER_ARGS+=(--filter-namespace "$ns")
    return 0
  fi
  if [ -n "$ns" ]; then
    # "Ns.Class." is the class's own tests, "Ns.Class+" those of its nested classes.
    for class in $classes; do
      group+="${group:+|}FullyQualifiedName~$ns.$class.|FullyQualifiedName~$ns.$class+"
    done
    expression+="&($group)"
  fi
  if [ ${#expression} -gt 30000 ]; then
    echo "the filter expression is ${#expression} characters long (limit 30000): give a narrower filter text"
    return 1
  fi
  FILTER_ARGS=(--filter "$expression")
}

field() { printf '%s\n' "$2" | sed -nE "s/^[[:space:]]+$1: ([0-9]+).*/\\1/p" | tail -1; }

# Runs one test process and prints its totals. $1: label; $2: TRX file name; $3: executable; $4: xunit or darkraise
# (the framework host, which takes NATIVE_ARGS and writes a journal); the rest: its filter arguments. Sets RAN (tests
# run) and returns 0 passed, 1 failed, 8 no test matched.
run_process() {
  local label=$1 trx=$2 exe=$3 style=$4 out rc total failed succeeded skipped journal=""; shift 4
  local args=(--no-ansi "$@")
  if [ "$style" = darkraise ]; then
    journal="$RUN_DIR/core-native.journal"
    # A host that dies before opening its journal must not leave the last run's to be read.
    rm -f "$journal"
    args+=(${NATIVE_ARGS[@]+"${NATIVE_ARGS[@]}"} --journal "$(winpath "$journal")")
    [ -n "$JUNIT_DIR" ] && args+=(--junit "$JUNIT_DIR/core-native.xml")
  elif [ -n "$JUNIT_DIR" ]; then
    # xUnit's JUnit report takes a bare file name and lands in --results-directory; TRX takes a full path.
    args+=(--report-xunit-junit --report-xunit-junit-filename "${trx%.trx}.xml")
  fi
  [ -n "$TRX_DIR" ] && args+=(--report-trx --report-trx-filename "$TRX_DIR/$trx")
  [ -n "$JUNIT_DIR$TRX_DIR" ] && args+=(--results-directory "${JUNIT_DIR:-$TRX_DIR}")
  out=$(timeout "$TIMEOUT" "$exe" "${args[@]}" 2>&1); rc=$?
  out=$(printf '%s\n' "$out" | tr -d '\r')
  printf '%s\n' "$out" >>"$LOG"
  [ -n "$RAW" ] && printf '%s\n' "$out"
  total=$(field total "$out"); failed=$(field failed "$out")
  succeeded=$(field succeeded "$out"); skipped=$(field skipped "$out"); RAN=${total:-0}
  printf '%-60s total %5s  failed %s  succeeded %s  skipped %s\n' "$label" "${total:-?}" "${failed:-?}" \
    "${succeeded:-?}" "${skipped:-?}"
  # A count alone hides a parked or machine-gated test; each skip is named with the reason line under it.
  if [ "${skipped:-0}" != 0 ]; then
    printf '%s
' "$out" | awk '/^skipped / { print "  " $0; reason = 1; next } reason && /^  / { print "  " $0 } { reason = 0 }' | head -60
  fi
  [ $rc -eq 8 ] && return 8
  [ $rc -eq 0 ] && return 0
  [ $rc -eq 124 ] && echo "  TIMED OUT after ${TIMEOUT}s"
  # Git Bash also reports 127 for a Windows process that could not load a DLL, so say which case this was.
  if [ $rc -eq 127 ]; then
    if [ -e "$exe" ]; then echo "  $exe exists: a DLL it loads was probably not found"; else echo "  $exe is missing"; fi
    [ -z "$out" ] && echo "  (no output)"
  fi
  printf '%s\n' "$out" | grep -E "^failed " | awk '!seen[$0]++' | head -100
  # The journal escapes \ tab, newline and carriage return with a backslash, which printf %b undoes.
  if [ -n "$journal" ] && [ -f "$journal" ]; then
    local started
    started=$(grep -E $'^start\t' "$journal" | tail -1 | cut -f2)
    [ -n "$started" ] && printf '  last started: %b\n' "$started"
  fi
  echo "  exit $rc"
  return 1
}

# A suite that ran no test: fine when filter text was given (it matched nothing here), a failure otherwise.
no_tests() {
  if [ -n "$TEXT" ]; then echo "$1: no match"; return 0; fi
  echo "$1: no tests ran"; return 1
}

# Whether core runs this one of its programs: all three without --program.
wants() { [ "${PROGRAM:-$1}" = "$1" ]; }

# core is three processes: the two xUnit assemblies, then the framework host. The suite ran a test when any did, and
# it fails when any failed.
run_core() {
  local exe=$1 acceptance=$2 native=$3 xunit=8 acceptance_rc=8 native_rc=8
  build_filter "" "" || return 1
  if wants tests; then
    run_process core core.trx "$exe" xunit ${FILTER_ARGS[@]+"${FILTER_ARGS[@]}"}; xunit=$?
  fi
  if ! wants acceptance; then
    :
  elif [ -z "$RUN_ACCEPTANCE" ]; then
    echo "core (acceptance): skipped — the filter text names no Acceptance test"
  elif [ ! -x "$acceptance" ]; then
    echo "core: acceptance executable not found: $(winpath "$acceptance")"; return 1
  else
    run_process "core (acceptance)" core-acceptance.trx "$acceptance" xunit ${FILTER_ARGS[@]+"${FILTER_ARGS[@]}"}
    acceptance_rc=$?
  fi
  if wants framework; then
    if [ ! -x "$native" ]; then echo "core: framework host not found: $(winpath "$native")"; return 1; fi
    run_process "core (framework host)" core-native.trx "$native" darkraise; native_rc=$?
  fi
  if [ $xunit -eq 1 ] || [ $acceptance_rc -eq 1 ] || [ $native_rc -eq 1 ]; then return 1; fi
  if [ $xunit -eq 8 ] && [ $native_rc -eq 8 ] && [ $acceptance_rc -eq 8 ]; then NO_MATCH=1; no_tests core; return; fi
  return 0
}

run_whole() {
  local suite=$1 exe=$2
  build_filter "" "" || return 1
  run_process "$suite" "$suite.trx" "$exe" xunit ${FILTER_ARGS[@]+"${FILTER_ARGS[@]}"}
  case $? in 0) return 0 ;; 8) NO_MATCH=1; no_tests "$suite" ;; *) return 1 ;; esac
}

run_sharded() {
  local suite=$1 exe=$2 listing listed ns class rc=0 sum=0 parsed=0
  local -A count=() classes=()
  local selected=()
  build_filter "" "" || return 1
  listing=$(timeout 600 "$exe" --list-tests --no-ansi ${FILTER_ARGS[@]+"${FILTER_ARGS[@]}"} 2>&1)
  printf '%s\n' "$listing" >>"$LOG"
  listed=$(printf '%s\n' "$listing" | sed -nE 's/^Test discovery summary: found ([0-9]+) test.*/\1/p' | tail -1)
  if [ -z "$listed" ]; then echo "$suite: the listing reports no test count (see the log)"; return 1; fi
  if [ "$listed" -eq 0 ]; then NO_MATCH=1; no_tests "$suite"; return; fi

  # A listed test reads "<namespace>.<class>.<method>", then its arguments when it is a theory row.
  while IFS=$'\t' read -r ns class; do
    count[$ns]=$(( ${count[$ns]:-0} + 1 )); parsed=$((parsed + 1))
    class=${class%%+*}
    case " ${classes[$ns]:-} " in *" $class "*) ;; *) classes[$ns]="${classes[$ns]:-} $class" ;; esac
  done < <(printf '%s\n' "$listing" \
    | sed -nE "s/^[[:space:]]+(${SUITE_ASM//./\\.}(\\.[^ .(]+)*)\\.([^ .(]+)\\.[^ .(]+([ (].*)?\$/\\1\\t\\3/p")
  if [ "$parsed" -ne "$listed" ]; then
    echo "$suite: $listed tests listed but $parsed have a name under $SUITE_ASM: the rest belong to no shard"
    return 1
  fi

  if [ ${#SHARDS[@]} -gt 0 ]; then
    local -A seen=()
    for ns in "${SHARDS[@]}"; do
      [ -n "${seen[$ns]:-}" ] && continue
      seen[$ns]=1
      if [ -n "${count[$ns]:-}" ]; then selected+=("$ns"); else no_tests "$suite $ns" || rc=1; fi
    done
  else
    mapfile -t selected < <(printf '%s\n' "${!count[@]}" | sort)
  fi

  for ns in ${selected[@]+"${selected[@]}"}; do
    build_filter "$ns" "${classes[$ns]}" || return 1
    run_process "$ns" "$suite-$ns.trx" "$exe" xunit "${FILTER_ARGS[@]}" || rc=1
    sum=$((sum + RAN))
    # A theory's rows can run as more tests than list; fewer means part of the namespace never ran.
    if [ "$RAN" -lt "${count[$ns]}" ]; then
      echo "  ran $RAN of the ${count[$ns]} tests listed in $ns"; rc=1
    fi
  done
  echo "$suite: $sum tests in ${#selected[@]} shards"
  [ "$sum" -eq 0 ] && NO_MATCH=1
  return $rc
}

IMAGES=""
for suite in "${SUITES[@]}"; do
  suite_info "$suite"
  IMAGES+="${IMAGES:+|}${SUITE_ASM//./\\.}"
  [ "$suite" = core ] && IMAGES+="|Darkraise\\.Acceptance\\.Tests|darkraise-core-tests"
done

# Runs on every exit, an interrupt included: bash runs it once the command in flight returns.
cleanup() {
  trap - EXIT
  kill_spawned_since "^($IMAGES)${EXE_SUFFIX//./\\.}\$" "$START"
  # Only after the leftover kill: a run that takes the lock earlier would have its fresh test host killed here.
  release_desktop_lock
}
START=$(date +%s)
trap cleanup EXIT
trap 'exit 130' INT TERM

# An unfetched commit-gate LFS asset otherwise fails as a pointer file deep in a full core run.
if [ -z "$TEXT" ] && [ -z "$NOBUILD" ] && [[ ",$PROJECT," == *,core,* ]]; then
  LFS_ERR=$(mktemp)
  # Only lfs-pointers.py's exit 1 with nothing on stderr means pointers; any other failure (a traceback exits 1 too)
  # is the check's own and is reported as such.
  lfs_check_failed() {
    echo "core: the LFS check failed: $1 exited $2${3:+: $3}"
    rm -f "$LFS_ERR"
    exit 1
  }
  LFS_GLOBS=$(python3 "$ROOT/tools/lfs-include.py" --gate commit 2>"$LFS_ERR")
  LFS_STATUS=$?
  [ "$LFS_STATUS" -eq 0 ] || lfs_check_failed tools/lfs-include.py "$LFS_STATUS" "$(cat "$LFS_ERR")"
  # An empty --include selects every LFS object.
  if [ -n "$LFS_GLOBS" ] && command -v git-lfs >/dev/null 2>&1; then
    timeout 600 git -C "$ROOT" lfs pull --include "$LFS_GLOBS" >/dev/null 2>&1
  fi
  LFS_POINTERS=$(python3 "$ROOT/tools/lfs-pointers.py" --root "$ROOT" --gate commit 2>"$LFS_ERR")
  LFS_STATUS=$?
  if [ "$LFS_STATUS" -eq 1 ] && [ ! -s "$LFS_ERR" ]; then
    rm -f "$LFS_ERR"
    echo "core: LFS assets not fetched: $(printf '%s\n' "$LFS_POINTERS" | grep -c .) pointer files" \
      "(first: $(printf '%s\n' "$LFS_POINTERS" | head -1)) — run git lfs pull --include \"$LFS_GLOBS\""
    exit 1
  fi
  [ "$LFS_STATUS" -eq 0 ] || lfs_check_failed tools/lfs-pointers.py "$LFS_STATUS" "$(cat "$LFS_ERR")"
  rm -f "$LFS_ERR"
fi

OVERALL=0; ANY_RAN=""
[ -n "$TRX_DIR" ] && { mkdir -p "$TRX_DIR"; TRX_DIR=$(winpath "$(cd "$TRX_DIR" && pwd)"); }
[ -n "$JUNIT_DIR" ] && { mkdir -p "$JUNIT_DIR"; JUNIT_DIR=$(winpath "$(cd "$JUNIT_DIR" && pwd)"); }

for suite in "${SUITES[@]}"; do
  suite_info "$suite"
  config=${CONFIG:-$SUITE_CONFIG}
  exe="$ROOT/tests/$SUITE_ASM/bin/$config/$SUITE_TFM/$SUITE_ASM$EXE_SUFFIX"
  NO_MATCH=0
  LOG="$RUN_DIR/test-$suite-$(date +%Y%m%d-%H%M%S).log"
  echo "=== $suite: $SUITE_ASM ($config, $SUITE_MODE, timeout ${TIMEOUT}s per process, log: $(winpath "$LOG"))"

  if [ -z "$NOBUILD" ]; then
    projects=("tests/$SUITE_ASM/$SUITE_ASM.csproj")
    if [ "$suite" = core ]; then
      # Darkraise.Acceptance.Tests references Darkraise.Tests, so its build builds both.
      [ -n "$RUN_ACCEPTANCE" ] && projects=(tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj)
      projects+=(tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj)
    fi
    : >"$LOG"; built=1
    for project in "${projects[@]}"; do
      timeout 900 dotnet build "$ROOT/$project" "${BUILD_FLAGS[@]}" -c "$config" -v q -nologo >>"$LOG" 2>&1 && continue
      echo "--- $suite: build errors"
      grep -E ": error " "$LOG" | sed -E 's/ \[[^]]*\]$//' | awk '!seen[$0]++' | head -50
      echo "$suite: build failed"; built=""; break
    done
    [ -n "$built" ] || { OVERALL=1; continue; }
  fi
  if wants tests && [ ! -x "$exe" ]; then echo "$suite: test executable not found: $(winpath "$exe")"; OVERALL=1; continue; fi
  if [ "$suite" != core ] && ! acquire_desktop_lock; then echo "$suite: FAILED"; OVERALL=1; continue; fi

  if [ "$SUITE_MODE" = sharded ]; then run_sharded "$suite" "$exe"
  elif [ "$suite" = core ]; then
    run_core "$exe" "$ROOT/tests/Darkraise.Acceptance.Tests/bin/$config/$SUITE_TFM/Darkraise.Acceptance.Tests$EXE_SUFFIX" \
      "$ROOT/tests/Darkraise.Core.Tests/bin/$config/net11.0/darkraise-core-tests$EXE_SUFFIX"
  else run_whole "$suite" "$exe"; fi
  if [ $? -ne 0 ]; then echo "$suite: FAILED"; OVERALL=1
  elif [ "$NO_MATCH" -eq 0 ]; then echo "$suite: passed"; ANY_RAN=1; fi
done
if [ $OVERALL -eq 0 ] && [ -z "$ANY_RAN" ]; then echo "no test matched in any suite"; OVERALL=1; fi

echo "exit $OVERALL"
exit $OVERALL
