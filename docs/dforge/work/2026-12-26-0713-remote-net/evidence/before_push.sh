#!/usr/bin/env bash
# D10 of the plan: what tools/net-check.sh does not see, tried on the Windows PC before a push. Minutes: start it in the background.
#
#   bash docs/dforge/work/2026-12-26-0713-remote-net/evidence/before_push.sh [halves|guards]     (nothing: both)
#
# halves: the core tests with just the files of each native build of CI (FrameworkTestsPart), compiled under the JIT. guards: the
# architecture guards, the fuzz targets' own tests and the replay of their stores, and the core tests of this part in their real project,
# those that start a second process among them (level `ci` of flows.md). Without the Timing tests, as in the push run.
# `tools/test.sh` is not run on this PC (CLAUDE.md, "Test"). Each command goes through tools/dq/dq, one at a time.
# Logs: artifacts/before-push. Exit 0 when all is well, 1 when anything is not.
set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../../../.." || exit 1
OUT=artifacts/before-push; mkdir -p "$OUT"
export MSBUILDDISABLENODEREUSE=1
bad=0

# Runs one command in the queue, again when the PC stayed busy and nothing was run.
queued() {
  local name=$1 try rc started=$SECONDS; shift
  for try in 1 2 3 4; do
    tools/dq/dq "$@" >"$OUT/$name.log" 2>&1; rc=$?
    [ $rc -eq 75 ] || break
  done
  echo "$name: exit $rc after $((SECONDS - started)) s ($OUT/$name.log)"
  [ $rc -eq 0 ] && return 0
  bad=1
  grep -E ": error |^MSBUILD : error|^failed |^FAIL " "$OUT/$name.log" | sed -E 's/ \[[^]]*\]\r?$//' | awk '!seen[$0]++' | head -40
  return 1
}

build() { queued "$1" --builds --limit 900 dotnet build "tests/$2/$2.csproj" -c Release -m:2 -v q -nologo -nodeReuse:false "${@:3}"; }

counts() { grep -E "^ +(total|failed|succeeded|skipped): " "$OUT/$1.log" | tr -s ' \r\n' ' '; echo; }

# The parts are those that the project itself takes, so a part that is added or renamed is built without an edit here.
halves() {
  local part
  for part in $(grep -oE "'\\$\(FrameworkTestsPart\)' == '[a-z-]+'" tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj | grep -oE "'[a-z-]+'$" | tr -d "'" | sort -u); do
    build "half-$part" Darkraise.Core.Tests "-p:FrameworkTestsPart=$part"
  done
}

guards() {
  local filter='(FullyQualifiedName~Imaging.Tests.Fuzzing|FullyQualifiedName~FuzzHarnessAcceptance|FullyQualifiedName~Portability|FullyQualifiedName~Guard|FullyQualifiedName~CoreTestsParts)&Category!=Timing' name
  build build-acceptance Darkraise.Acceptance.Tests || return
  build build-core Darkraise.Core.Tests || return
  for name in Darkraise.Tests Darkraise.Acceptance.Tests; do
    [ -f "tests/$name/bin/Release/net10.0/$name.dll" ] || { echo "$name was not built"; bad=1; return; }
    queued "$name" --limit 900 dotnet "tests/$name/bin/Release/net10.0/$name.dll" --no-ansi --filter "$filter"
    counts "$name"
  done
  queued core-tests --limit 900 dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll --no-ansi \
    --not-trait Category=Timing --filter Darkraise.Tests.Net. --filter Telegram --filter Crawling --filter NetMailing --filter M2MergeReview
  counts core-tests
}

case "${1:-both}" in
  halves) halves ;;
  guards) guards ;;
  both) halves; guards ;;
  *) sed -n '2,10p' "${BASH_SOURCE[0]}"; exit 2 ;;
esac
[ $bad -eq 0 ] && echo "all is well" || echo "something is red"
exit $bad
