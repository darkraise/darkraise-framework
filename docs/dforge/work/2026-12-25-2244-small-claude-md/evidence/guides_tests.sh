#!/usr/bin/env bash
# The four classes of the gate "Tests that read the guides", side by side in one place of the queue (guides_gate.sh starts it
# through dq): bash guides_tests.sh <folder for the logs>. A class passes with exit 0, its exact number of tests and no skip but
# those named here: the platform does not count a skipped test for --minimum-expected-tests, so a floor alone cannot say it.
cd "$(dirname "$0")/../../../../.."
logs=$1
mkdir -p "$logs"
acceptance=tests/Darkraise.Acceptance.Tests/bin/Release/net10.0/Darkraise.Acceptance.Tests.exe
core=tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.exe

run() { # program, name of the log, filter, tests in all, names that may be skipped
  local program=$1 class=$2 filter=$3 total=$4 log="$logs/$2.txt" code skipped allowed
  shift 4
  "$program" --no-ansi --timeout 280s --minimum-expected-tests $((total - $#)) --filter "$filter" > "$log" 2>&1
  code=$?
  skipped=$(tr -d '\r' < "$log" | sed -n 's/^skipped \([^ (]*\).*/\1/p' | sed 's/.*\.//' | LC_ALL=C sort)
  allowed=$(printf '%s\n' "$@" | LC_ALL=C sort)
  if [ "$code" = 0 ] && tr -d '\r' < "$log" | grep -qx "  total: $total" && [ "$skipped" = "$allowed" ]; then
    echo "ok   $class: $total tests, $# skipped"
  else
    echo "FAIL $class: exit $code, expected $total tests and the skips [$allowed], skipped [$skipped]; $log"
    return 1
  fi
}

pids=()
run "$acceptance" data "FullyQualifiedName~DataEntityModelAcceptanceTests" 72 \
  A2_entities_written_through_the_binders_read_back_equal_nulls_included_on_every_postgresql_server \
  A2_a_narrowing_enum_row_out_of_range_throws_naming_the_entity_and_the_property_but_not_the_value & pids+=($!)
run "$acceptance" formats "FullyQualifiedName~SimpleFormatsQaAcceptanceTests" 44 a2_the_public_suites_give_the_outcome_their_manifest_records & pids+=($!)
# The long class in four parts, the last of them all that the others leave: 106 tests.
colour="FullyQualifiedName~ResamplingColourQaAcceptanceTests"
run "$acceptance" colour-1 "$colour.a1_" 28 & pids+=($!)
run "$acceptance" colour-1x "$colour.a1&FullyQualifiedName!~QaAcceptanceTests.a1_" 28 & pids+=($!)
run "$acceptance" colour-2 "$colour.a2" 16 & pids+=($!)
run "$acceptance" colour-rest "$colour&FullyQualifiedName!~QaAcceptanceTests.a1&FullyQualifiedName!~QaAcceptanceTests.a2" 34 & pids+=($!)
run "$core" readme "FullyQualifiedName~ReadmeResamplingColourTests" 3 & pids+=($!)
failed=0
for pid in "${pids[@]}"; do wait "$pid" || failed=1; done
exit $failed
