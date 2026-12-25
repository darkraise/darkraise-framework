#!/usr/bin/env bash
# The check of a change to the Remote module while it is being built: compiles the module, its test support and its tests as one small
# program (tests/Darkraise.Remote.Dev), runs them, and beside that runs the analyzers over the same sources. About 40 seconds.
#
#   tools/remote-check.sh                       every test of the module but its Timing ones (and those that need an SSH server skip)
#   tools/remote-check.sh SftpCopy KnownHosts   only tests whose id contains one of the texts
#   tools/remote-check.sh --list                the ids of all its tests, Timing included; none runs
#
# It builds against a Darkraise.dll without the module (src/Darkraise/bin/without-remote) and the test framework. When one is missing, or
# a source outside the module is newer, it builds them first and says so: that run takes minutes. What it does not see is what only the
# real projects show: the architecture guards and the native build, which the push run holds.
# On Windows it goes through tools/dq/dq (one heavy command at a time on the whole PC); on Linux it runs under the memory cap.
# Logs and the journal are in artifacts/remote-check. Exit: 0 when all is well, 75 when the PC stayed busy and nothing was run
# (run it again), 2 for bad arguments, 1 for anything else.
set -uo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT" || exit 1
OUT=artifacts/remote-check
DEV=tests/Darkraise.Remote.Dev
HOST=$DEV/bin/Release/net10.0/darkraise-core-tests.dll
LIBS=(src/Darkraise/bin/without-remote/net10.0/Darkraise.dll
  src/Darkraise.Testing/bin/Release/net10.0/Darkraise.Testing.dll
  src/Darkraise.Testing.Generators/bin/Release/netstandard2.0/Darkraise.Testing.Generators.dll)

# The folder of the sources of a library: src/<its project>.
project_of() { local rest=${1#src/}; printf 'src/%s' "${rest%%/*}"; }

# Succeeds when the library $1 is there and nothing it is made of is newer. The stamp is for a source that was touched and not changed:
# the build then leaves the library as it is. A folder counts too: its time changes with a file that is gone.
is_fresh() {
  local lib=$1 project stamp newest found
  project=$(project_of "$lib"); stamp=$OUT/${project#src/}.stamp; newest=$lib
  [ -f "$lib" ] || return 1
  [ "$stamp" -nt "$lib" ] && newest=$stamp
  found=$(find "$project" Directory.Build.props global.json .editorconfig \
    \( -path "$project/bin" -o -path "$project/obj" -o -path src/Darkraise/Remote \) -prune -o \
    -newer "$newest" -print -quit) || return 1
  [ -z "$found" ] || { echo "$found is newer than $(basename "$lib")"; return 1; }
}

errors_of() { grep -E ": error |^MSBUILD : error|error MSB" "$1" | sed -E 's/ \[[^]]*\]\r?$//' | awk '!seen[$0]++' | head -60; }

# The whole check, behind the gate that main put in front of it. $@: the arguments of the test program.
run_check() {
  local flags=(-c Release -nologo -v q -nodeReuse:false -clp:NoSummary) lib project stamp started=$SECONDS bad=0 analyzers rc
  export UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0
  # The compiler lives for seconds only, and what the runtime measures for its later tiers costs it a fifth of its time.
  export DOTNET_TieredPGO=0
  for lib in "${LIBS[@]}"; do
    is_fresh "$lib" && continue
    project=$(project_of "$lib"); stamp=$OUT/${project#src/}.stamp
    echo "building $project first: this run is a long one"
    touch "$stamp.new"
    if ! dotnet build "$project/${project#src/}.csproj" "${flags[@]}" -m:2 -p:WithoutRemote=true >"$OUT/libraries.log" 2>&1; then
      errors_of "$OUT/libraries.log"; echo "FAILED: $project does not build ($OUT/libraries.log)"; return 1
    fi
    mv "$stamp.new" "$stamp"
  done
  if [ ! -f $DEV/obj/project.assets.json ] || [ $DEV/Darkraise.Remote.Dev.csproj -nt $DEV/obj/project.assets.json ]; then
    dotnet restore $DEV/Darkraise.Remote.Dev.csproj -v q >"$OUT/restore.log" 2>&1 || { cat "$OUT/restore.log"; return 1; }
    touch $DEV/obj/project.assets.json
  fi

  if [ "${1:-}" != --list ]; then
    dotnet build $DEV/Darkraise.Remote.Dev.csproj "${flags[@]}" --no-restore -m:1 -p:RemoteCheckPart=analyzers >"$OUT/analyzers.log" 2>&1 &
    analyzers=$!
  fi
  if ! dotnet build $DEV/Darkraise.Remote.Dev.csproj "${flags[@]}" --no-restore -m:1 -p:RemoteCheckPart=program >"$OUT/program.log" 2>&1; then
    errors_of "$OUT/program.log"; echo "FAILED: the module and its tests do not compile ($OUT/program.log)"
    # The analyzers' compiler finds the same errors and no more.
    [ -z "${analyzers:-}" ] || wait "$analyzers"
    return 1
  fi
  unset DOTNET_TieredPGO
  if [ "${1:-}" = --list ]; then dotnet "$HOST" --list; return; fi
  echo "compiled after $((SECONDS - started)) s"
  rm -f "$OUT/tests.journal"
  timeout -k 10 300 dotnet "$HOST" "$@" --journal "$OUT/tests.journal" >"$OUT/tests.log" 2>"$OUT/tests.started.log"
  rc=$?
  grep -vE "^skip " "$OUT/tests.log"
  if [ $rc -ne 0 ]; then
    bad=1; echo "FAILED: the tests ended with $rc ($OUT/tests.log)"
    # Its failures name themselves (1). Any other code is a run cut short, which the last start explains.
    [ $rc -eq 1 ] || tail -1 "$OUT/tests.started.log"
  fi
  if ! wait "$analyzers"; then bad=1; errors_of "$OUT/analyzers.log"; echo "FAILED: the analyzers ($OUT/analyzers.log)"; fi
  echo "$([ $bad -eq 0 ] && echo passed || echo failed) after $((SECONDS - started)) s"
  return $bad
}

if [ "${1:-}" = --gated ]; then shift; run_check "$@"; exit; fi

ARGS=()
case "${1:-}" in
  -h | --help) sed -n '2,17p' "${BASH_SOURCE[0]}"; exit 0 ;;
  --list) [ $# -eq 1 ] || { echo "--list takes nothing beside it" >&2; exit 2; }; ARGS=(--list) ;;
  *)
    ARGS=(--not-trait Category=Timing)
    for text in "$@"; do
      case "$text" in "" | -*) echo "unknown option '$text'; a text of the test ids, --list or nothing" >&2; exit 2 ;; esac
      ARGS+=(--filter "$text")
    done ;;
esac
mkdir -p "$OUT"
SELF=tools/remote-check.sh
case "${OSTYPE:-}" in
  msys* | cygwin*) exec tools/dq/dq --builds --limit 900 bash $SELF --gated "${ARGS[@]}" ;;
esac
CAP=(systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%)
[ "$(id -u)" -eq 0 ] || CAP+=(--user)
if command -v systemd-run >/dev/null 2>&1 && "${CAP[@]}" -- true 2>/dev/null; then
  exec "${CAP[@]}" -- timeout -k 10 900 bash $SELF --gated "${ARGS[@]}"
fi
echo "tools/remote-check.sh: running without the memory cap: systemd-run cannot start a scope here" >&2
exec timeout -k 10 900 bash $SELF --gated "${ARGS[@]}"
