#!/usr/bin/env bash
# D11 of the plan: what tools/remote-check.sh does not see, tried on the Windows PC before a push. Minutes: start it in the background.
#
#   bash docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/before_push.sh [servers|guards]     (nothing: both)
#
# servers: the server tests with just the files of their native build. guards: the architecture guards, the acceptance tests, the fuzz
# targets' own tests and the replay of their stores, by the three programs and the filter of
# `tools/test.sh --project core 'Remote|Imaging.Tests.Fuzzing|FuzzHarnessAcceptance'`, which is not run on this PC (CLAUDE.md, "Test").
# Without the Timing tests, as in the push run: in this Release build, beside others, they measure the PC.
# Each command goes through tools/dq/dq, one at a time. Logs: artifacts/before-push. Exit 0 when all is well, 1 when anything is not.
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

servers() { build build-servers Darkraise.Core.Tests -p:RemoteServerTestsOnly=true; }

guards() {
  local filter='(FullyQualifiedName~Remote|FullyQualifiedName~Imaging.Tests.Fuzzing|FullyQualifiedName~FuzzHarnessAcceptance)&Category!=Timing' name
  build build-acceptance Darkraise.Acceptance.Tests || return
  build build-core Darkraise.Core.Tests || return
  for name in Darkraise.Tests Darkraise.Acceptance.Tests; do
    [ -f "tests/$name/bin/Release/net10.0/$name.dll" ] || { echo "$name was not built"; bad=1; return; }
    queued "$name" --limit 900 dotnet "tests/$name/bin/Release/net10.0/$name.dll" --no-ansi --filter "$filter"
    grep -E "^ +(total|failed|succeeded|skipped): " "$OUT/$name.log" | tr -s ' \r\n' ' '; echo
  done
  queued core-tests --limit 900 dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll --no-ansi \
    --not-trait Category=Timing --filter Remote --filter Imaging.Tests.Fuzzing --filter FuzzHarnessAcceptance
  grep -E "^ +(total|failed|succeeded|skipped): " "$OUT/core-tests.log" | tr -s ' \r\n' ' '; echo
}

case "${1:-both}" in
  servers) servers ;;
  guards) guards ;;
  both) servers; guards ;;
  *) sed -n '2,11p' "${BASH_SOURCE[0]}"; exit 2 ;;
esac
[ $bad -eq 0 ] && echo "all is well" || echo "something is red"
exit $bad
