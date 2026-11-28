#!/usr/bin/env bash
# Throwaway (data programme R10): builds the spike, publishes it with NativeAOT for one runtime identifier, runs both
# builds, and prints the distinct build and publish warnings.
set -uo pipefail
rid=${1:?usage: data-aot-spike.sh <rid>}
project=spikes/Darkraise.Data.AotSpike/Darkraise.Data.AotSpike.csproj
out=out/spike
mkdir -p out
status=0
section() { echo; echo "===== $1 ====="; }

section "build"
dotnet build "$project" -c Release 2>&1 | tee out/build.log || status=1
section "publish NativeAOT $rid"
dotnet publish "$project" -c Release -r "$rid" -o "$out" 2>&1 | tee out/publish.log || status=1
section "distinct warnings and errors"
grep -hE "(warning|error) [A-Z]+[0-9]+:" out/build.log out/publish.log | sed -E 's/ \[[^]]*\]$//; s#^.*/spikes/#spikes/#; s#^.*\\spikes\\#spikes/#' | sort -u | tee out/warnings.txt
echo "count: $(wc -l < out/warnings.txt | tr -d ' ')"
section "run on JIT"
dotnet spikes/Darkraise.Data.AotSpike/bin/Release/net10.0/data-aot-spike.dll 2>&1 | tee out/jit.txt || status=1
section "run NativeAOT"
exe=$out/data-aot-spike
[ -f "$exe.exe" ] && exe=$exe.exe
"$exe" 2>&1 | tee out/aot.txt || status=1
echo "native binary bytes: $(wc -c < "$exe" | tr -d ' ')"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
  {
    echo "### data AOT spike, $rid"
    echo '```'
    echo "--- warnings"; cat out/warnings.txt
    echo "--- JIT"; cat out/jit.txt
    echo "--- NativeAOT"; cat out/aot.txt
    echo '```'
  } >> "$GITHUB_STEP_SUMMARY"
fi
section "done, status $status"
exit $status
