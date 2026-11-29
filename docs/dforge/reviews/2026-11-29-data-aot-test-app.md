# Review record: 2026-11-29-data-aot-test-app

Plan: docs/dforge/plans/2026-11-29-data-aot-test-app.md
Retained: 2026-11-29

Review depth: full (spec)
Acceptance QA: complete — 13 pass, 0 fail, 0 flaky, 1 cannot-test, 3 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,lang-python=0,type-design=0,docs-comments=0
Test ratio: 2558 test / 87 code lines (beb14c7..5db4ce3)
Final review: clean (commits beb14c7a9..c0dbf49a0)

## Amendments

## A1 — Task 5
Reason: once `--same-counts` exists, argparse's usage line names it on every error, so the test pins no message, and the reused `NAME=DIR` check would blame `--suite` for a bad `--same-counts` value.
Cost if wrong: one more line of test code and one parameterised format string.
### Old
````text
- `tools/tests/test_ci_summary.py::CiSummaryTests::test_same_counts_usage_errors_exit_two` (integration): asserts exit 2 for `--same-counts data=x` (one value), for `--same-counts data x=y` (a value without `=`), for `--same-counts a=x b=y --suite c=z`, and for no argument at all, each with `--same-counts` in standard error; fails today because in three of the four cases standard error names only `--suite` (the missing required option).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_ci_summary -v` from the repository root, or the Task check.
Expected: the four new tests fail, three of them on exit code 2.

- [ ] **Step 3: Implement**

1. In `main`, `--suite` is no longer `required`; add `--same-counts` with `nargs=2` and the metavar `NAME=DIR`. Exactly one of the two must be given, else `parser.error` (its message names both options). Split each value with the existing `NAME=DIR` check.
````
### New
````text
- `tools/tests/test_ci_summary.py::CiSummaryTests::test_same_counts_usage_errors_exit_two` (integration): asserts exit 2 for `--same-counts data=x` (one value), for `--same-counts data x=y` (a value without `=`), for `--same-counts a=x b=y --suite c=z`, and for no argument at all, each with `--same-counts` in the last non-empty line of standard error (the `error:` line `parser.error` writes, not the usage line, which names every option), and for `--same-counts data x=y` that line also does not contain `--suite`; fails today because in three of the four cases that line names only `--suite` (the missing required option).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_ci_summary -v` from the repository root, or the Task check.
Expected: the four new tests fail, three of them on exit code 2.

- [ ] **Step 3: Implement**

1. In `main`, `--suite` is no longer `required`; add `--same-counts` with `nargs=2` and the metavar `NAME=DIR`. Exactly one of the two must be given, else `parser.error` (its message names both options). Split each value with the existing `NAME=DIR` check, its message naming the option the value came from (`--suite expects <name>=<dir>, got …` or `--same-counts expects <name>=<dir>, got …`); the `--suite` message stays as it is.
````

## A2 — Header
Reason: Global Constraint 3 requires an explicit `timeout` on every dev-host build and test; the Task check's build and tool tests have none, and the cold first build needs a margin a hang guard can afford.
Cost if wrong: a hung build waits 15 minutes longer before it is killed; nothing else changes.
### Old
````text
**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (programme constraint 5)
````
### New
````text
**Task check:** `timeout 600 python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (programme constraint 5)
````
