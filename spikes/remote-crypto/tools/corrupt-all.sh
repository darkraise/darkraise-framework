#!/usr/bin/env bash
# Shows that every vector group can fail: for each group `vectors` prints as ok, `vectors --corrupt <group>` must
# exit 1 and print `<group>: FAIL`.
#
# Usage: corrupt-all.sh [executable]
# Without an executable the project is built once and run with `dotnet run`.
# Exit: 0 `corrupt-all: ok`; 1 a group did not fail, or `vectors` printed no ok group.
set -uo pipefail

here=$(cd "$(dirname "$0")" && pwd)
project=$(cd "$here/.." && pwd)

if [ $# -ge 1 ]; then
  executable=$1
  spike() { "$executable" "$@"; }
else
  timeout 900 dotnet build "$project" -c Release -v:q -nologo >/dev/null || { echo "corrupt-all: the build failed" >&2; exit 1; }
  spike() { timeout 900 dotnet run --project "$project" -c Release --no-build -- "$@"; }
fi

groups=$(spike vectors | tr -d '\r' | sed -n 's/^\([a-z0-9-]*\): [0-9][0-9]* ok$/\1/p')
if [ -z "$groups" ]; then
  echo "corrupt-all: no group"
  exit 1
fi

failed=0
for group in $groups; do
  output=$(spike vectors --corrupt "$group" | tr -d '\r')
  status=${PIPESTATUS[0]}
  if [ "$status" -ne 1 ] || ! grep -q "^$group: FAIL" <<<"$output"; then
    echo "corrupt-all: $group did not fail (exit $status)"
    failed=1
  fi
done

[ "$failed" -eq 0 ] || exit 1
echo "corrupt-all: ok"
