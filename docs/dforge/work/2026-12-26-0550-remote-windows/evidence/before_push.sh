#!/usr/bin/env bash
# D9 of the plan: what tools/remote-check.sh does not see, tried on the Windows PC before a push. Minutes: start it in the background.
#
#   bash docs/dforge/work/2026-12-26-0550-remote-windows/evidence/before_push.sh [win32ui|core]     (nothing: both)
#
# win32ui: the real Darkraise.Win32UI.Tests, of which the namespace Remote and the guards of the imports. core: the guards of the Remote
# module and of the native references. Without the Timing tests. No test reaches the Credential Manager: its switch is taken out here.
# Each command goes through tools/dq/dq, one at a time. Logs: artifacts/before-push. Exit 0 when all is well, 1 when anything is not.
set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../../../.." || exit 1
OUT=artifacts/before-push; mkdir -p "$OUT"
export MSBUILDDISABLENODEREUSE=1
unset DARKRAISE_CREDENTIAL_TESTS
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

# Builds a test project and runs those of its tests that the filter $3 takes. $2: the target framework.
suite() {
  local name=$1
  queued "build-$name" --builds --limit 900 dotnet build "tests/$name/$name.csproj" -c Release -m:2 -v q -nologo -nodeReuse:false || return
  queued "$name" --limit 300 dotnet "tests/$name/bin/Release/$2/$name.dll" --no-ansi --filter "($3)&Category!=Timing"
  grep -E "^ +(total|failed|succeeded|skipped): " "$OUT/$name.log" | tr -s ' \r\n' ' '; echo
}

win32ui() {
  suite Darkraise.Win32UI.Tests net10.0-windows \
    'FullyQualifiedName~Win32UI.Tests.Remote|FullyQualifiedName~InteropDeclarationTests|FullyQualifiedName~WindowsImagingAssemblyTests'
}

core() { suite Darkraise.Tests net10.0 'FullyQualifiedName~Remote|FullyQualifiedName~Win32UINativeReferenceTests|FullyQualifiedName~CorePortabilityTests'; }

case "${1:-both}" in
  win32ui) win32ui ;;
  core) core ;;
  both) win32ui; core ;;
  *) sed -n '2,8p' "${BASH_SOURCE[0]}"; exit 2 ;;
esac
[ $bad -eq 0 ] && echo "all is well" || echo "something is red"
exit $bad
