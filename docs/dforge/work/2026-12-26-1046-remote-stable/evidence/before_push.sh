#!/usr/bin/env bash
# D11 of the plan: what tools/remote-check.sh does not see, tried on the Windows PC before a push. About 7 minutes: start it in the background.
#
#   bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/before_push.sh [servers|guards|lists]     (nothing: all)
#
# servers, guards: part 8's script of this name, whose head says what they are. lists: the tests that hold the ids of the benchmark rows,
# in Darkraise.Tests and Darkraise.Acceptance.Tests, of which a push run of this branch runs only a part (C-5). They need the programs that
# `guards` builds; `lists` alone takes them as they are, so it is for a second look and not for a change.
# Without the Timing tests. Each command goes through tools/dq/dq, one at a time. Logs: artifacts/before-push. Exit 0 when all is well, 1
# when anything is not.
set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../../../.." || exit 1
PART_8=docs/dforge/work/2026-12-25-2315-remote-certificates/evidence/before_push.sh
OUT=artifacts/before-push; mkdir -p "$OUT"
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
  grep -E "^failed |^FAIL " "$OUT/$name.log" | awk '!seen[$0]++' | head -40
  return 1
}

part_8() { bash "$PART_8" "$@" 2>&1 | tee "$OUT/part-8.log"; [ "${PIPESTATUS[0]}" -eq 0 ] || bad=1; }

lists() {
  local filter='(FullyQualifiedName~Tests.Benchmarks|FullyQualifiedName~RegisterSweep2)&Category!=Timing' name
  for name in Darkraise.Tests Darkraise.Acceptance.Tests; do
    [ -f "tests/$name/bin/Release/net10.0/$name.dll" ] || { echo "$name was not built: start guards first"; bad=1; return; }
    queued "lists-$name" --limit 900 dotnet "tests/$name/bin/Release/net10.0/$name.dll" --no-ansi --filter "$filter"
    grep -E "^ +(total|failed|succeeded|skipped): " "$OUT/lists-$name.log" | tr -s ' \r\n' ' '; echo
  done
}

# The lists of programs that did not build are those of an older commit.
built() { grep -q "^build-acceptance: exit 0 " "$OUT/part-8.log" || { echo "the lists were not looked at: the programs did not build"; bad=1; return 1; }; }

case "${1:-all}" in
  servers) part_8 servers ;;
  guards) part_8 guards ;;
  lists) lists ;;
  all) part_8; built && lists ;;
  *) sed -n '2,10p' "${BASH_SOURCE[0]}"; exit 2 ;;
esac
[ $bad -eq 0 ] && echo "all is well, the lists too" || echo "something is red"
exit $bad
