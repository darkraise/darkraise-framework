#!/usr/bin/env bash
# The asset-viewer programme's corpus tool (tests/Darkraise.Assets.Sweep), in Release.
#   tools/assets-sweep.sh manifest [--out FILE] [--ignore NAME]... [--parent DIR]... [ROOT]...
#   tools/assets-sweep.sh sweep [--manifest FILE] [--formats a,b] [--timeout S] [--workers N] [--failures FILE]
# The manifest defaults to artifacts/assets-manifest.tsv under the repository, which git ignores: it names the
# owner's files and is never committed. A sweep exits 1 when a file crashed or hung its reader.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
cd "$ROOT"
PROJECT=tests/Darkraise.Assets.Sweep/Darkraise.Assets.Sweep.csproj
EXE=tests/Darkraise.Assets.Sweep/bin/Release/net10.0/darkraise-assets-sweep$EXE_SUFFIX

if ! timeout 600 dotnet build "$PROJECT" "${BUILD_FLAGS[@]}" -c Release -v q -nologo; then
  build_server_shutdown
  exit 1
fi
build_server_shutdown

timeout 14400 "$EXE" "$@"
