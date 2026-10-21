#!/usr/bin/env bash
# The engine's benchmark rows (tests/Darkraise.Imaging.Benchmarks), in Release: rows measured against an
# unoptimised engine are refused. Gating applies only on the reference machine named in
# targets/imaging-benchmarks.json; elsewhere the run is informational.
#   tools/bench-imaging.sh                    every row
#   tools/bench-imaging.sh blend.tile ...     the named rows
#   tools/bench-imaging.sh --force-gate       gate even off the reference machine
# The JSON report goes to artifacts/imaging-bench-report.json under the repository.
set -uo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
cd "$(dirname "$0")/.."
PROJECT=tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj
EXE=tests/Darkraise.Imaging.Benchmarks.Runner/bin/Release/net10.0-windows/imaging-bench.exe

if ! timeout 1200 dotnet build "$PROJECT" "${BUILD_FLAGS[@]}" -c Release -v q -nologo; then
  build_server_shutdown
  exit 1
fi
build_server_shutdown

timeout 3600 "$EXE" bench "$@"
