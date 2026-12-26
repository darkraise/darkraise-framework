#!/usr/bin/env bash
# The check of a change to the Remote module while it is being built: compiles the module, its test support and its tests as one small
# program (tests/Darkraise.Remote.Dev), runs them, and beside that runs the analyzers over the same sources. On Windows it then does the
# same with the module's Windows half (tests/Darkraise.Win32UI.Remote.Dev), beside the tests of the module. Under a minute.
#
#   tools/remote-check.sh                       every test of the module and its half but the Timing ones (those that need an SSH server skip)
#   tools/remote-check.sh SftpCopy KnownHosts   the module alone, and only tests whose id contains one of the texts
#   tools/remote-check.sh --windows [text]...   the Windows half alone; the module is built first when a source of it is newer
#   tools/remote-check.sh [--windows] --list    the ids of all its tests, Timing included; none runs
#
# It builds against a Darkraise.dll without the module (src/Darkraise/bin/without-remote) and the test framework. When one is missing, or
# a source outside the module is newer, it builds them first and says so: that run takes minutes. What it does not see is what only the
# real projects show: the architecture guards and the native build, which the push run holds.
# The tests that reach the Credential Manager run where DARKRAISE_CREDENTIAL_TESTS is 1, and never on the PC of an owner who has not said
# yes; it names those that skipped for that.
# On Windows it goes through tools/dq/dq (one heavy command at a time on the whole PC); on Linux it runs under the memory cap.
# Logs and the journals are in artifacts/remote-check. Exit: 0 when all is well, 75 when the PC stayed busy and nothing was run
# (run it again), 2 for bad arguments, 1 for anything else.
set -uo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT" || exit 1
OUT=artifacts/remote-check
DEV=tests/Darkraise.Remote.Dev
HOST=$DEV/bin/Release/net10.0/darkraise-core-tests.dll
HALF=tests/Darkraise.Win32UI.Remote.Dev
HALF_HOST=$HALF/bin/Release/net10.0-windows/Darkraise.Win32UI.Remote.Dev.dll
FLAGS=(-c Release -nologo -v q -nodeReuse:false -clp:NoSummary)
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

# Succeeds when the module's program is there and nothing it is made of has changed since its last good build began.
is_program_fresh() {
  local found
  [ -f "$HOST" ] && [ -f "$OUT/program.stamp" ] || return 1
  found=$(find src/Darkraise/Remote tests/Darkraise.Remote.Testing tests/Darkraise.Core.Tests/Remote tests/Darkraise.Core.Tests/*.cs $DEV \
    samples/Darkraise.Remote.Sample \
    "${LIBS[@]}" Directory.Build.props global.json .editorconfig \( -name bin -o -name obj \) -prune -o \
    -newer "$OUT/program.stamp" -print -quit) || return 1
  [ -z "$found" ]
}

errors_of() { grep -E ": error |^MSBUILD : error|error MSB" "$1" | sed -E 's/ \[[^]]*\]\r?$//' | awk '!seen[$0]++' | head -60; }

# $1: the folder of one of the two small projects.
restore() {
  local assets=$1/obj/project.assets.json project
  project=$1/$(basename "$1").csproj
  [ ! -f "$assets" ] || [ "$project" -nt "$assets" ] || return 0
  dotnet restore "$project" -v q >"$OUT/restore.log" 2>&1 || { cat "$OUT/restore.log"; return 1; }
  touch "$assets"
}

# Compiles one part of a small project. $1: its folder, $2: the part, $3: the name of the log.
# The compiler lives for seconds only, and what the runtime measures for its later tiers costs it a fifth of its time.
compile() {
  DOTNET_TieredPGO=0 dotnet build "$1/$(basename "$1").csproj" "${FLAGS[@]}" --no-restore -m:1 -p:RemoteCheckPart="$2" >"$OUT/$3.log" 2>&1
}

build_program() {
  mkdir -p $DEV/bin $DEV/obj  # before the stamp, because a new folder in it counts as a change
  touch "$OUT/program.stamp.new"
  if ! compile $DEV program program; then
    errors_of "$OUT/program.log"; echo "FAILED: the module and its tests do not compile ($OUT/program.log)"; return 1
  fi
  mv "$OUT/program.stamp.new" "$OUT/program.stamp"
}

# $1: the test program, $2: the name of its logs, then its arguments.
run_tests() {
  local host=$1 name=$2 rc; shift 2
  rm -f "$OUT/$name.journal"
  timeout -k 10 300 dotnet "$host" "$@" --journal "$OUT/$name.journal" >"$OUT/$name.log" 2>"$OUT/$name.started.log"
  rc=$?
  grep -vE "^skip " "$OUT/$name.log"
  [ $rc -ne 0 ] || return 0
  echo "FAILED: the tests ended with $rc ($OUT/$name.log)"
  # Its failures name themselves (1). Any other code is a run cut short, which the last start explains.
  [ $rc -eq 1 ] || tail -1 "$OUT/$name.started.log"
  return 1
}

# Ends with the analyzers $1, whose log is $2.
end_analyzers() { wait "$1" || { errors_of "$OUT/$2.log"; echo "FAILED: the analyzers ($OUT/$2.log)"; return 1; }; }

# The Windows half, once the module's program is there. $@: the arguments of the test program.
check_half() {
  local bad=0 analyzers waiting
  if [ "${1:-}" != --list ]; then compile $HALF analyzers windows-analyzers & analyzers=$!; fi
  if ! compile $HALF program windows-program; then
    errors_of "$OUT/windows-program.log"; echo "FAILED: the Windows half and its tests do not compile ($OUT/windows-program.log)"
    [ -z "${analyzers:-}" ] || wait "$analyzers"
    return 1
  fi
  if [ "${1:-}" = --list ]; then dotnet "$HALF_HOST" --list; return; fi
  run_tests "$HALF_HOST" windows-tests "$@" || bad=1
  waiting=$(sed -nE 's/^skip ([^:]*): .*DARKRAISE_CREDENTIAL_TESTS.*/  \1/p' "$OUT/windows-tests.log")
  [ -z "$waiting" ] || printf 'not run, because DARKRAISE_CREDENTIAL_TESTS is not 1:\n%s\n' "$waiting"
  end_analyzers "$analyzers" windows-analyzers || bad=1
  return $bad
}

# The whole check, behind the gate that main put in front of it. $@: --windows for the half alone, then the arguments of the test program.
run_check() {
  local lib project stamp started=$SECONDS bad=0 analyzers="" half="" module=1 with_half=""
  export UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0
  case "${OSTYPE:-} $*" in *" --filter "*) ;; msys* | cygwin*) with_half=1 ;; esac
  if [ "${1:-}" = --windows ]; then shift; module=""; with_half=1; fi
  for lib in "${LIBS[@]}"; do
    is_fresh "$lib" && continue
    project=$(project_of "$lib"); stamp=$OUT/${project#src/}.stamp
    echo "building $project first: this run is a long one"
    touch "$stamp.new"
    if ! DOTNET_TieredPGO=0 dotnet build "$project/${project#src/}.csproj" "${FLAGS[@]}" -m:2 -p:WithoutRemote=true >"$OUT/libraries.log" 2>&1; then
      errors_of "$OUT/libraries.log"; echo "FAILED: $project does not build ($OUT/libraries.log)"; return 1
    fi
    mv "$stamp.new" "$stamp"
  done
  restore $DEV || return 1
  [ -z "$with_half" ] || restore $HALF || return 1

  if [ -z "$module" ]; then
    is_program_fresh || build_program || return 1
    check_half "$@" || bad=1
    [ "${1:-}" != --list ] || return $bad
    echo "$([ $bad -eq 0 ] && echo passed || echo failed) after $((SECONDS - started)) s"
    return $bad
  fi
  if [ "${1:-}" != --list ]; then compile $DEV analyzers analyzers & analyzers=$!; fi
  if ! build_program; then
    # The analyzers' compiler finds the same errors and no more.
    [ -z "$analyzers" ] || wait "$analyzers"
    return 1
  fi
  if [ "${1:-}" = --list ]; then
    dotnet "$HOST" --list || return 1
    [ -z "$with_half" ] || check_half --list
    return
  fi
  echo "compiled after $((SECONDS - started)) s"
  if [ -n "$with_half" ]; then check_half "$@" >"$OUT/windows.log" 2>&1 & half=$!; fi
  run_tests "$HOST" tests "$@" || bad=1
  if [ -n "$half" ]; then
    wait "$half" || bad=1
    echo "the Windows half:"; cat "$OUT/windows.log"
  fi
  end_analyzers "$analyzers" analyzers || bad=1
  echo "$([ $bad -eq 0 ] && echo passed || echo failed) after $((SECONDS - started)) s"
  return $bad
}

if [ "${1:-}" = --gated ]; then shift; run_check "$@"; exit; fi

ARGS=()
if [ "${1:-}" = --windows ]; then
  case "${OSTYPE:-}" in
    msys* | cygwin*) ;;
    *) echo "--windows is for Windows: the half does not run here" >&2; exit 2 ;;
  esac
  ARGS=(--windows); shift
fi
case "${1:-}" in
  -h | --help) sed -n '2,/^set /{/^#/p}' "${BASH_SOURCE[0]}"; exit 0 ;;
  --list) [ $# -eq 1 ] || { echo "--list takes nothing beside it" >&2; exit 2; }; ARGS+=(--list) ;;
  *)
    ARGS+=(--not-trait Category=Timing)
    for text in "$@"; do
      case "$text" in "" | -*) echo "unknown option '$text'; a text of the test ids, --windows first, --list or nothing" >&2; exit 2 ;; esac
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
