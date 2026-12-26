#!/usr/bin/env bash
# Publish dlender (src/Darkraise.Dlender), the program that measures reference pictures and holds a figure against them,
# with NativeAOT as one file that runs from anywhere by its path.
#
#   tools/dlender.sh publish     artifacts/dlender/bin/dlender.exe (dlender off Windows) for this system
#
# It writes nothing outside artifacts/dlender of this checkout: to call it by its bare name, put that folder on the PATH
# yourself. The program names its version and commit, with -dirty when what it is built from (src and the files the
# build reads beside it) was not committed. One that is running is moved aside as dlender.old.exe and removed by a later
# publish.
#
# Exit: 0 when the program is there and answers; 1 when it is not; 2 for bad usage.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
cd "$ROOT" || exit 1

case "${1:-}" in
  publish) [ $# -eq 1 ] || { echo "publish takes nothing more: $2" >&2; exit 2; } ;;
  -h|--help) sed -n '2,13p' "$0"; exit 0 ;;
  *) echo "usage: tools/dlender.sh publish" >&2; exit 2 ;;
esac

PROJECT=src/Darkraise.Dlender/Darkraise.Dlender.csproj
STAGE=artifacts/dlender/publish; BIN=artifacts/dlender/bin
REVISION=$(git rev-parse --short=7 HEAD) || exit 1
[ -z "$(git status --porcelain -- src Directory.Build.props Directory.Build.targets global.json)" ] || REVISION="$REVISION-dirty"

if [ -n "$ON_WINDOWS" ]; then
  RID=(-r win-x64)
  # Visual Studio's vcvarsall.bat calls vswhere by its bare name; without it the linker's path comes back with an error in it.
  PATH="$PATH:$(cygpath -u "$(printenv 'ProgramFiles(x86)')")/Microsoft Visual Studio/Installer"
else
  RID=(--use-current-runtime)
fi
timeout -k 10 900 dotnet publish "$PROJECT" -c Release "${RID[@]}" -o "$STAGE" -p:DlenderRevision="$REVISION" \
  "${BUILD_FLAGS[@]}" -m:2 -v q -nologo || { echo "the publish failed" >&2; exit 1; }

mkdir -p "$BIN" || exit 1
NEW="$BIN/dlender$EXE_SUFFIX"; OLD="$BIN/dlender.old$EXE_SUFFIX"
rm -f "$OLD" 2>/dev/null
if [ -f "$NEW" ] && ! rm -f "$NEW" 2>/dev/null; then
  # Windows keeps a running program's file, but lets it be renamed.
  mv -f "$NEW" "$OLD" || { echo "$NEW is in use, and so is $OLD: end them and publish again" >&2; exit 1; }
fi
cp "$STAGE/dlender$EXE_SUFFIX" "$NEW" || exit 1
timeout 20 "$NEW" --help >/dev/null || { echo "$NEW does not start" >&2; exit 1; }
echo "$(winpath "$ROOT/$NEW") $REVISION"
