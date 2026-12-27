#!/usr/bin/env bash
# The gate "Tests that read the guides": bash guides_gate.sh <folder for the logs>, in the background. The tests start only
# after a build that ended with exit 0.
set -e
here=$(cd "$(dirname "$0")" && pwd)
logs=$(mkdir -p "$1" && cd "$1" && pwd)
cd "$here/../../../../.."
tools/dq/dq --limit 560 dotnet build tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj -c Release -m:2 -nologo -v q
tools/dq/dq --limit 300 bash "$here/guides_tests.sh" "$logs"
echo "gate: all four classes passed"
