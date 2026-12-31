#!/usr/bin/env bash
# Phases 3, 16 and 17 of the plan: starts the benchmark runs of approvals 5, 6 and 7 at the pushed head of trial/remote-speed, reads how they
# end and fetches their reports. Up to 45 minutes: start it in the background, on that branch, with HEAD pushed. Once it has printed
# "the branch may change now", after a minute or two, the session may switch to another one or push the next commit.
#
#   bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/measure.sh [rows] [sftp] [default]           (nothing: all three)
#   bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/measure.sh --again [rows] [sftp] [default]   once more at this commit (rule 27)
#   bash docs/dforge/work/2026-12-26-1046-remote-stable/evidence/measure.sh --collect                         starts nothing, on any branch
#
#   rows      connect, keystroke, channels and the rekey rows, with the 256-bit kernels (approval 5)
#   sftp      connect and the SFTP rows, with the 256-bit kernels (approval 6)
#   default   connect and the ChaCha20 rows, in NativeAOT's default build (approval 7)
#
# Into artifacts/measure/<commit>/ go <run>.id, <run>.log, <run>.result (`exit N`) and <run>/bench-report.json. A run that is red, or that cannot
# be started, does not stop the others. Started again it starts what this commit has no run of, and waits for what has a number and no
# result; --collect does the second for every commit, after a call that was killed: the runs themselves go on without it.
# A chain of commits (rule 29) is one call for each: push, call, wait for that line, push the next one. ci.yml must not cancel the
# older of two runs of the same rows for that: until its concurrency group has the mend of rule 25, a call refuses while the older one goes on.
# Exit: 0 when all are green, 1 when one is not, 2 for bad arguments or when nothing could be started here.
set -uo pipefail
OUT=artifacts/measure
BRANCH=trial/remote-speed

# Runs a command that ends with the CI run whose number is or comes in $1.id, and writes how that ended. Exit 2 of the command is no result.
watch() {
  local base=$1 rc id; shift
  "$@" >>"$base.log" 2>&1; rc=$?
  id=$(cat "$base.id" 2>/dev/null)
  if [ -z "$id" ]; then echo "$base: not started, exit $rc ($base.log)"; return 1; fi
  if [ ! -f "$base/bench-report.json" ] && ! gh run download "$id" -n bench-report -D "$base" >>"$base.log" 2>&1; then
    echo "$base: run $id has no report ($base.log)"; [ $rc -ne 0 ] || rc=1
  fi
  if [ $rc -eq 2 ]; then echo "$base: how run $id ended could not be read; start --collect later ($base.log)"; return 1; fi
  echo "exit $rc" >"$base.result"
  echo "$base: exit $rc, run $id"
  return $rc
}

# Waits for a run that was started before. Its commit is the name of its folder.
resume() { watch "$1" "$tools/ci-wait.sh" --run "$(cat "$1.id")" "$(basename "$(dirname "$1")")" & pids+=($!); }

# The commands of approvals 5, 6 and 7, letter for letter.
start() {
  local base=$2 fields=(bench=true)
  case "$1" in
    rows) fields+=('bench_rows=remote.connect-*,remote.keystroke,remote.channels,remote.rekey-*') ;;
    sftp) fields+=('bench_rows=remote.connect-ed25519,remote.sftp-*') ;;
    default) fields+=(bench_build=default 'bench_rows=remote.connect-ed25519,remote.sftp-download-chacha20,remote.sftp-upload-chacha20') ;;
  esac
  CI_DISPATCH_RUN_FILE=$base.id watch "$base" "$tools/ci-dispatch.sh" --expect-step "Benchmark" "${fields[@]}" &
  pids+=($!)
  # The next one when this one has its number: of two dispatches at one commit nobody can tell which is whose.
  until [ -s "$base.id" ] || ! kill -0 $! 2>/dev/null; do sleep 1; done
}

# An older run of the same rows without a result, which a new one would cancel unless the concurrency group of ci.yml keeps them apart.
in_the_way() {
  local base
  [ "$separate" = no ] || return 1
  for base in "$OUT"/*/"$1".id "$OUT"/*/"$1"-[0-9]*.id; do
    base=${base%.id}
    if [ -s "$base.id" ] && [ ! -e "$base.result" ]; then echo "$base"; return 0; fi
  done
  return 1
}

main() {
  local head name base older tools again= collect= separate=no bad=0 n pid pids=() runs=()
  cd "$(dirname "${BASH_SOURCE[0]}")/../../../../.." || exit 2
  case "${1:-}" in --again) again=1; shift ;; --collect) collect=1; shift ;; esac
  for name in "$@"; do
    case "$name" in rows | sftp | default) runs+=("$name") ;; *) name=-; break ;; esac
  done
  if [ "${name:-}" = - ] || [ -n "$collect" -a $# -gt 0 ]; then sed -n '2,19p' "${BASH_SOURCE[0]}"; exit 2; fi
  [ ${#runs[@]} -gt 0 ] || runs=(rows sftp default)
  # Copies, because the branch may change while they run; one folder for each text of them, because an older call may still read its own.
  tools=$OUT/tools/$(cat tools/ci-dispatch.sh tools/ci-wait.sh | git hash-object --stdin)
  [ -d "$tools" ] || { mkdir -p "$tools" && cp tools/ci-dispatch.sh tools/ci-wait.sh "$tools/"; } || exit 2

  if [ -n "$collect" ]; then
    for base in "$OUT"/*/*.id; do
      base=${base%.id}
      [ ! -s "$base.id" ] || [ -e "$base.result" ] || resume "$base"
    done
    [ ${#pids[@]} -gt 0 ] || echo "every run has its result"
  else
    [ "$(git symbolic-ref --quiet --short HEAD)" = "$BRANCH" ] || { echo "this is not $BRANCH: nothing was started" >&2; exit 2; }
    head=$(git rev-parse HEAD)
    [ "$(git ls-remote origin "refs/heads/$BRANCH" | cut -f1)" = "$head" ] || { echo "origin's $BRANCH is not HEAD: push it first" >&2; exit 2; }
    mkdir -p "$OUT/$head"
    ! git show HEAD:.github/workflows/ci.yml | grep -E '^  group: .*inputs\.bench\b[^}]*github\.run_id' >/dev/null || separate=yes
    for name in "${runs[@]}"; do
      base=$OUT/$head/$name
      if [ -z "$again" ] && [ -e "$base.result" ]; then
        echo "$base: $(cat "$base.result") already, run $(cat "$base.id")"
        [ "$(cat "$base.result")" = "exit 0" ] || bad=1
      elif [ -z "$again" ] && [ -s "$base.id" ]; then
        resume "$base"
      elif older=$(in_the_way "$name"); then
        echo "$name: not started, or $older would be cancelled, which has no result yet: --collect reads it"; bad=1
      else
        if [ -n "$again" ]; then for ((n = 2; ; n++)); do [ -e "$base-$n.id" ] || break; done; base=$base-$n; fi
        start "$name" "$base"
      fi
    done
    echo "the branch may change now"
  fi
  for pid in ${pids[@]+"${pids[@]}"}; do wait "$pid" || bad=1; done
  exit $bad
}

# bash has read the whole file by now, so a change of the branch does not change what it runs.
main "$@"
