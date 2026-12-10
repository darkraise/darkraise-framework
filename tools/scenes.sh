#!/usr/bin/env bash
# Publish the fixed-scenes runner (tests/Darkraise.Win32UI.Scenes, win32ui-scenes) with NativeAOT and run its scenes
# in a real window. Windows only (Git Bash): from any other system the scenes run on a hosted Windows runner through
# tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true.
#
#   tools/scenes.sh [scene ids] [--frames N] [--jit] [--out DIR] [--machine NAME] [--keep | --budget] [--from FILE]
#
#   tools/scenes.sh                          every scene of the catalog
#   tools/scenes.sh cards-50,list-scroll     only these scenes (one comma-separated argument)
#   tools/scenes.sh --frames 3               measured frames per scene, in place of each scene's own count
#   tools/scenes.sh --jit                    build and run under the JIT: a check that it works, its figures do not count
#   tools/scenes.sh --out DIR                where scenes.json and scenes.txt are written (default artifacts/scenes)
#   tools/scenes.sh --machine NAME           the machine named in the report (a GitHub runner is always "hosted")
#   tools/scenes.sh --keep --machine NAME    run every scene, then append the report to the kept baselines
#   tools/scenes.sh --keep --from FILE       append an earlier report (a scenes-report artifact) instead; any system
#   tools/scenes.sh --budget --machine NAME  run every scene, then check the report against the budgets
#   tools/scenes.sh --budget --from FILE     check an earlier report (a scenes-report artifact) instead; any system
#
# --keep needs python3 and keeps only a whole default NativeAOT run (tools/scenes/keep.py): the baselines are
# tests/Darkraise.Win32UI.Scenes/results.jsonl, or the file DARKRAISE_SCENES_RESULTS names. --budget needs python3 and
# judges the same kind of run (tools/scenes/budget.py check) against tests/Darkraise.Win32UI.Scenes/budgets.json, or the
# file DARKRAISE_SCENES_BUDGETS names. Relative paths are read from the repository root.
#
# Exit: the runner's code (0 every chosen scene reported, 1 a scene failed, 2 an argument the runner refused);
# 1 when the publish or the build fails or --keep refuses the report; with --budget, after a run that exited 0 or
# with --from, the check's code (0 within every ceiling, 1 over one or more, 2 a refused report or budgets file);
# 2 for bad usage and, off Windows, for every use without --from.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
cd "$ROOT" || exit 1

SCENES=""; FRAMES=""; JIT=""; OUT="artifacts/scenes"; MACHINE=""; KEEP=""; BUDGET=""; FROM=""
bad_arguments() { echo "$1" >&2; exit 2; }
needs_value() { [ $# -ge 2 ] || bad_arguments "$1 needs a value"; }
while [ $# -gt 0 ]; do
  case "$1" in
    --frames) needs_value "$@"; FRAMES="$2"; shift 2 ;;
    --out) needs_value "$@"; OUT="$2"; shift 2 ;;
    --machine) needs_value "$@"; MACHINE="$2"; shift 2 ;;
    --from) needs_value "$@"; FROM="$2"; shift 2 ;;
    --jit) JIT=1; shift ;;
    --keep) KEEP=1; shift ;;
    --budget) BUDGET=1; shift ;;
    -h|--help) sed -n '2,27p' "$0"; exit 0 ;;
    -*) bad_arguments "unknown option: $1" ;;
    *) [ -z "$SCENES" ] || bad_arguments "the scene ids are one comma-separated argument: $1"; SCENES="$1"; shift ;;
  esac
done

[ -z "$FROM" ] || [ -n "$KEEP" ] || [ -n "$BUDGET" ] || bad_arguments "--from FILE needs --keep or --budget"
[ -z "$KEEP" ] || [ -z "$BUDGET" ] || bad_arguments "--keep and --budget cannot be combined"
if [ -n "$BUDGET" ]; then
  command -v python3 >/dev/null 2>&1 || bad_arguments "--budget needs python3 on the path"
  if [ -z "$FROM" ]; then
    [ -z "$SCENES" ] && [ -z "$FRAMES" ] && [ -z "$JIT" ] ||
      bad_arguments "--budget runs every scene at its default frame count: drop the scene ids, --frames and --jit"
    [ "${GITHUB_ACTIONS:-}" = true ] || [ -n "$MACHINE" ] ||
      bad_arguments "--budget needs --machine NAME: the report names the machine"
  fi
  BUDGETS="${DARKRAISE_SCENES_BUDGETS:-tests/Darkraise.Win32UI.Scenes/budgets.json}"
  check_budget() { python3 tools/scenes/budget.py check "$(winpath "$1")" --budgets "$(winpath "$BUDGETS")"; }
  if [ -n "$FROM" ]; then
    check_budget "$FROM"
    exit $?
  fi
fi
if [ -n "$KEEP" ]; then
  command -v python3 >/dev/null 2>&1 || bad_arguments "--keep needs python3 on the path"
  RESULTS="${DARKRAISE_SCENES_RESULTS:-tests/Darkraise.Win32UI.Scenes/results.jsonl}"
  keep_report() { python3 tools/scenes/keep.py "$(winpath "$1")" "$(winpath "$RESULTS")"; }
  if [ -n "$FROM" ]; then
    keep_report "$FROM"
    exit $?
  fi
fi

if [ -z "$ON_WINDOWS" ]; then
  echo 'tools/scenes.sh runs the scenes on Windows only; from here use: tools/ci-dispatch.sh --expect-step "Fixed scenes" scenes=true' >&2
  exit 2
fi

[ "${GITHUB_ACTIONS:-}" = true ] && MACHINE=hosted
[ -z "$KEEP" ] || [ -n "$MACHINE" ] || bad_arguments "--keep needs --machine NAME: the kept report names the machine"
PROJECT=tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj
if [ -z "$JIT" ]; then
  # Published outside --out, so that directory holds the two report files and nothing else.
  EXE=artifacts/scenes-bin/win32ui-scenes.exe
  timeout 1500 dotnet publish "$PROJECT" -c Release -r win-x64 -o artifacts/scenes-bin "${BUILD_FLAGS[@]}" -m:2 -v q -nologo ||
    { build_server_shutdown; exit 1; }
else
  EXE=tests/Darkraise.Win32UI.Scenes/bin/Release/net10.0-windows/win32ui-scenes.exe
  timeout 1200 dotnet build "$PROJECT" -c Release "${BUILD_FLAGS[@]}" -m:2 -v q -nologo || { build_server_shutdown; exit 1; }
fi
build_server_shutdown

mkdir -p "$OUT" || exit 1
RUN_ARGS=()
[ -n "$SCENES" ] && RUN_ARGS+=(--scene "$SCENES")
[ -n "$FRAMES" ] && RUN_ARGS+=(--frames "$FRAMES")
RUN_ARGS+=(--commit "$(git rev-parse HEAD)")
[ -n "$MACHINE" ] && RUN_ARGS+=(--machine "$MACHINE")
RUN_ARGS+=(--json "$(winpath "$OUT/scenes.json")")
timeout 1800 "$EXE" "${RUN_ARGS[@]}" | tee "$OUT/scenes.txt"
CODE=${PIPESTATUS[0]}
[ "$CODE" -eq 124 ] && echo "the runner was ended by the timeout after 1800 seconds" >&2
if [ "$CODE" -eq 0 ] && [ -n "$KEEP" ]; then
  keep_report "$OUT/scenes.json"
  exit $?
fi
if [ "$CODE" -eq 0 ] && [ -n "$BUDGET" ]; then
  check_budget "$OUT/scenes.json"
  exit $?
fi
exit "$CODE"
