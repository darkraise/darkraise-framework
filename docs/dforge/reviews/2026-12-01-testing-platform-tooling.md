# Review record: 2026-12-01-testing-platform-tooling

Plan: docs/dforge/plans/2026-12-01-testing-platform-tooling.md
Retained: 2026-12-01

Review depth: full (spec,task-risk:3)
Acceptance QA: complete — 15 pass, 0 fail, 0 flaky, 0 cannot-test, 1 demo
final review lens code-quality — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0; parts docs-comments=1
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens test-quality — 0 Critical, 4 Important, 0 Minor; fixed 4, rejected 0
Test ratio: 4205 test / 1293 code lines (5d785c5..93daae5)
Final review: clean (commits 5d785c5..93daae5)

## Amendments

## A1 — Task 9
Reason: Spec A12 requires the CI rebuild step's exact command line (`darkraise-core-tests.dll --report-from`), not the fixture's.
Cost if wrong: One extra child process in one test.
### Old
````text
- `SessionFailureTests.cs::A_killed_run_rebuilds_its_report` (integration, A12): `--trait Kind=failfast --trait Kind=after --workers 1 --report-trx --report-trx-filename x.trx --results-directory <d> --journal <j>` (no `--crashdump`) dies at `Kind07FailFast` before the three `Kind10After` tests start; no `*.trx` exists in `<d>` (per C11 (c)); then `darkraise-testing-platform-fixture --report-from <j> --results <d>/x.trx` exits 1 and the TRX names the killed test `Failed` and the unstarted ones `NotExecuted`; fails today because `--report-from` is rejected as an unknown option.
````
### New
````text
- `SessionFailureTests.cs::A_killed_run_rebuilds_its_report` (integration, A12): `--trait Kind=failfast --trait Kind=after --workers 1 --report-trx --report-trx-filename x.trx --results-directory <d> --journal <j>` (no `--crashdump`) dies at `Kind07FailFast` before the three `Kind10After` tests start; no `*.trx` exists in `<d>` (per C11 (c)); then `darkraise-testing-platform-fixture --report-from <j> --results <d>/x.trx` exits 1 and the TRX names the killed test `Failed` and the unstarted ones `NotExecuted`; and the CI rebuild step's exact command line, `dotnet tests/Darkraise.Core.Tests/bin/<configuration>/net10.0/darkraise-core-tests.dll --report-from <j> --results <d>/core.trx` (`<configuration>` taken as C10 takes it), also exits 1 and its TRX holds the same per-test outcomes as `x.trx`; fails today because the platform fixture rejects `--report-from` as an unknown option.
````

## A2 — Task 2
Reason: A `[Fact]` with parameters is `DRTEST012` and generates no case, so the test cannot pass.
Cost if wrong: None; the asserted values are unchanged.
### Old
````text
- `RegistryTests.cs::A_case_carries_its_source` (unit): given a generated fact `Ns.Outer.Inner.Method(string a, int[] b)` returning `Task`, declared on line 7 of file `T.cs`, and a third parameter `List<int> c`, asserts member by member: `Namespace "Ns"`, `TypeName "Outer+Inner"`, `MethodName "Method"`, `ParameterTypes` equal as a sequence to `["System.String", "System.Int32[]", "System.Collections.Generic.List`1[System.Int32]"]`, `ReturnType "System.Threading.Tasks.Task"`, `FilePath "T.cs"`, `Line 7`; fails today because `TestCase` has no `Source`.
````
### New
````text
- `RegistryTests.cs::A_case_carries_its_source` (unit): given a generated theory `Ns.Outer.Inner.Method(string a, int[] b, List<int> c)` returning `Task`, its name on line 7 of file `T.cs`, fed one row by `[MemberData(nameof(Rows))]` where `Rows` is a `public static IEnumerable<object[]>` yielding `["x", new[] { 1 }, new List<int> { 2 }]` (a `[Fact]` with parameters is `DRTEST012` and generates no case), asserts member by member on that row's case: `Namespace "Ns"`, `TypeName "Outer+Inner"`, `MethodName "Method"`, `ParameterTypes` equal as a sequence to `["System.String", "System.Int32[]", "System.Collections.Generic.List`1[System.Int32]"]`, `ReturnType "System.Threading.Tasks.Task"`, `FilePath "T.cs"`, `Line 7`; fails today because `TestCase` has no `Source`.
````

## A3 — Task 3
Reason: `Journal.Create` creates a missing parent directory, and root ignores read-only permissions, so the journal opens.
Cost if wrong: None; the replacement path fails to open on every OS and for root.
### Old
````text
- `ObserverTests.cs::An_unopenable_journal_observes_nothing` (unit): a journal path under a missing read-only directory gives `WriteFailed` true and zero observer calls; fails today for the same reason.
````
### New
````text
- `ObserverTests.cs::An_unopenable_journal_observes_nothing` (unit): a journal path whose parent is a regular file the test writes first (`Path.Combine(<file>, "journal.txt")`, as `JournalTests.A_journal_that_cannot_be_created_runs_no_test` does) gives `WriteFailed` true and zero observer calls; fails today for the same reason.
````

## A4 — Task 8
Reason: C8's range accepts `--test-timeout 0` (no limit, as the framework's `--timeout 0`), and equal 1 s limits cannot show that the declared limit wins.
Cost if wrong: The adapter would treat `0` differently from the framework host's `--timeout 0`.
### Old
````text
- `PlatformHostTests.cs::The_test_timeout_and_worker_options_reach_the_runner` (integration): `--trait Kind=cancel --test-timeout 1 --workers 1 --report-trx --report-trx-filename t.trx` (the kind declares `Timeout = 1000`, so this checks the option parses and the declared limit wins) exits 2 and its TRX names `AwaitsItsToken` Failed with `timed out after 1 s`; `--test-timeout 0` and `--workers 0` exit 5 and `--workers 1` with `--trait Kind=after` runs the three tests in registry order (journal `start` lines in order); fails today for the same reason.
````
### New
````text
- `PlatformHostTests.cs::The_test_timeout_and_worker_options_reach_the_runner` (integration): `--trait Kind=cancel --test-timeout 3 --workers 1 --report-trx --report-trx-filename t.trx` (the kind declares `Timeout = 1000`, so `1 s` rather than `3 s` shows the option parses and the declared limit wins) exits 2 and its TRX names `AwaitsItsToken` Failed with `timed out after 1 s`; `--trait Kind=pass --test-timeout 0` exits 0 (C8: `0` means no limit); `--test-timeout 4294968` and `--workers 0` exit 5; and `--workers 1` with `--trait Kind=after` runs the three tests in registry order (journal `start` lines in order); fails today for the same reason.
````

## A5 — Task 9
Reason: On Windows `/proc/darkraise.journal` is creatable (`Journal.Create` creates `\proc`), so the test fails on the Windows leg.
Cost if wrong: None; it is the same assertion on a path that is unopenable on every OS.
### Old
````text
- `SessionFailureTests.cs::An_unopenable_journal_is_a_session_failure` (integration, A16, neg): `--journal /proc/darkraise.journal` exits 10 (per C11 (a)), never 8, with `cannot open the journal /proc/darkraise.journal: `; fails today because zero tests run and the platform reports 8.
````
### New
````text
- `SessionFailureTests.cs::An_unopenable_journal_is_a_session_failure` (integration, A16, neg): `--journal <path>`, where `<path>` is `Path.Combine(<file>, "darkraise.journal")` and `<file>` a regular file the test writes first (as `JournalTests.A_journal_that_cannot_be_created_runs_no_test` does; a `/proc` path opens on Windows), exits 10 (per C11 (a)), never 8, with `cannot open the journal <path>: `; fails today because zero tests run and the platform reports 8.
````

## A6 — Task 11
Reason: A committed equality with 959 frozen ids breaks on the first later Core.Tests addition, and spec A2 says the comparison happens once.
Cost if wrong: Id preservation is checked only at this switch-over and by CI's minimum.
### Old
````text
- `CoreTestsAdoptionTests.cs::Core_tests_list_through_the_platform` (integration, A2): `dotnet <Core.Tests dll> --list-tests json` exits 0 and lists 959 `uid`s, distinct, equal to the ids `git show 2c92ba388`-era `--list` printed (captured once into the test's own data file `tests/Darkraise.Tests/Testing/Platform/core-tests-2c92ba388.list` with `mkdir -p $HOME/.cache/darkraise-platform-probe/base && git archive 2c92ba388 | tar -x -C $HOME/.cache/darkraise-platform-probe/base`, building its `tests/Darkraise.Core.Tests` under the memory cap and running `--list`; the directory is deleted afterwards; the test reads the file from the repository root found as `QaFramework.Root()` finds it); fails today because `--list-tests` is an unknown option to the framework host.
````
### New
````text
- `CoreTestsAdoptionTests.cs::Core_tests_list_through_the_platform` (integration, A2): `dotnet <Core.Tests dll> --list-tests json` exits 0 and lists at least 959 `uid`s, all distinct; fails today because `--list-tests` is an unknown option to the framework host. The comparison with `2c92ba388` is a one-time check, never a committed test or data file (spec A2: "compared once"): before Step 3, `mkdir -p $HOME/.cache/darkraise-platform-probe/base && git archive 2c92ba388 | tar -x -C $HOME/.cache/darkraise-platform-probe/base`, build its `tests/Darkraise.Core.Tests` under the memory cap, write its `--list` output to `$HOME/.cache/darkraise-platform-probe/core-tests-2c92ba388.list` and delete `base`; Step 4 compares it.
````

## A7 — Task 11
Reason: Steps 3-4 break the Global Constraints (pipefail, build-server shutdown), pass the warning check vacuously when the log is missing, mask the exit code, and leave A1's TRX-total-equals-listing check unchecked.
Cost if wrong: A few seconds of extra local checks.
### Old
````text
3. NativeAOT check (A7): `export AOT_OUT=$HOME/.cache/darkraise-platform-probe/core-aot; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 2>&1 | tee "$AOT_OUT.log"'`; then `rg -c 'warning (IL|CS)' "$AOT_OUT.log"` prints nothing, and `"$AOT_OUT/darkraise-core-tests" --minimum-expected-tests 959 --report-trx --results-directory "$AOT_OUT/r"` exits 0; delete `$AOT_OUT`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.|FullyQualifiedName~Darkraise.Tests.Aot.)`, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --minimum-expected-tests 959'; dotnet build-server shutdown` (A1)
Expected: PASS; `dotnet test` exits 0 with 959 tests.
````
### New
````text
3. NativeAOT check (A7): `export AOT_OUT=$HOME/.cache/darkraise-platform-probe/core-aot AOT_LOG=$HOME/.cache/darkraise-platform-probe/core-aot.log; mkdir -p "$AOT_OUT"; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 900 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 2>&1 | tee "$AOT_LOG"'; rc=$?; dotnet build-server shutdown`; then `rc` is 0, `test -s "$AOT_LOG"` succeeds, `rg -c 'warning (IL|CS)' "$AOT_LOG"` prints nothing, and `timeout 600 "$AOT_OUT/darkraise-core-tests" --minimum-expected-tests 959 --report-trx --results-directory "$AOT_OUT/r"` exits 0; delete `$AOT_OUT` and `$AOT_LOG`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `XUNIT(FullyQualifiedName~Darkraise.Tests.Testing.|FullyQualifiedName~Darkraise.Tests.Aot.)`; then (A1) `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --minimum-expected-tests 959 --results-directory "$HOME/.cache/darkraise-platform-probe/a1" --report-trx --report-trx-filename a1.trx'; rc=$?; dotnet build-server shutdown`; then `timeout 600 dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll --list-tests json` and compare its `uid` array with `$HOME/.cache/darkraise-platform-probe/core-tests-2c92ba388.list` (the Step 1 capture); then `rm -rf "$HOME/.cache/darkraise-platform-probe"`
Expected: PASS; `rc` is 0; `a1.trx`'s `Counters` `total` is 959 and equals the listing's `uid` count (A1); the `uid` array equals the captured `2c92ba388` list line for line (A2).
````

## A8 — Header
Reason: The run executes on `auto/testing-platform-tooling`; the header names `feat/testing-platform-tooling`.
Cost if wrong: None beyond the session staying on a descendant of feat; the push still fast-forwards feat.
### Old
````text
**Worktree setup:** none — the plan runs in place in `/root/repositories/darkraise-framework-testing` on `feat/testing-platform-tooling`; the first Task check restores and builds, and `clang` and `zlib1g-dev` are already on the dev host
````
### New
````text
**Worktree setup:** none — the plan runs in place in `/root/repositories/darkraise-framework-testing` on the checked-out branch `auto/testing-platform-tooling` (cut from `feat/testing-platform-tooling` at `5d785c5`; the Integration check pushes its HEAD to `feat/testing-platform-tooling`); the first Task check restores and builds, and `clang` and `zlib1g-dev` are already on the dev host
````

## A9 — Header
Reason: The Workspace constraint names the wrong branch, and a session that obeys it may switch branches.
Cost if wrong: As A1.
### Old
````text
- Workspace: `/root/repositories/darkraise-framework-testing`, branch `feat/testing-platform-tooling`, in place (spec `Worktree: in-place`). Never switch the primary checkout off `master`; never touch another `../darkraise-framework-*` worktree, nor the data or imaging programmes' plans, tests or registers.
````
### New
````text
- Workspace: `/root/repositories/darkraise-framework-testing`, in place (spec `Worktree: in-place`), on the branch already checked out, `auto/testing-platform-tooling` (cut from `feat/testing-platform-tooling` at `5d785c5`): commit there and never switch branches; the Integration check pushes that HEAD to `feat/testing-platform-tooling`. Never switch the primary checkout off `master`; never touch another `../darkraise-framework-*` worktree, nor the data or imaging programmes' plans, tests or registers.
````

## A10 — Task 11
Reason: The coverage guard must name the reference that keeps the attribute, and nothing on the dev host would catch a later change that puts the attribute back on `.MSBuild`/`TrxReport`; only CI's native run would.
Cost if wrong: One small project-file guard test.
### Old
````text
- `CoreTestsAdoptionTests.cs::The_xunit_suite_does_not_restore_coverage` (unit, a guard that passes from the start and fails if C12's `PrivateAssets` is dropped): `tests/Darkraise.Tests/obj/project.assets.json` names no `Microsoft.Testing.Extensions.CodeCoverage`; fails today only if `PrivateAssets` is missing (guards C12).
````
### New
````text
- `CoreTestsAdoptionTests.cs::The_xunit_suite_does_not_restore_coverage` (unit, a guard that passes from the start and fails if the CodeCoverage reference's `PrivateAssets` is dropped): `tests/Darkraise.Tests/obj/project.assets.json` names no `Microsoft.Testing.Extensions.CodeCoverage`; fails today only if that `PrivateAssets` is missing (guards C12).
- `CoreTestsAdoptionTests.cs::The_platform_packages_reach_the_native_build` (unit, guards C12 and C11 (e)): loads `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (repository root found as `QaFramework.Root()` finds it) as XML and asserts that `PackageReference`s `Microsoft.Testing.Platform.MSBuild` and `Microsoft.Testing.Extensions.TrxReport` exist and carry no `PrivateAssets` attribute or child element, and that `Microsoft.Testing.Extensions.CodeCoverage` carries `PrivateAssets="all"`; fails today because the references do not exist.
````

## A11 — Header
Reason: With `PrivateAssets="all"` on `.MSBuild` and `TrxReport`, the NativeAOT publish leaves both assemblies out of the native compile and the binary dies at start (C11 (e)); the spec's reason for the attribute covers only CodeCoverage.
Cost if wrong: Darkraise.Tests restores the two packages transitively; Task 11 Step 4's xUnit run exposes any conflict.
### Old
````text
**C12. Core.Tests wiring** (`tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`): adds `IsTestingPlatformApplication=true`, `GenerateTestingPlatformEntryPoint=false`, `GenerateSelfRegisteredExtensions=true`; `ProjectReference` to the adapter; `PackageReference`s `Microsoft.Testing.Platform.MSBuild` and `Microsoft.Testing.Extensions.TrxReport` (`PrivateAssets="all"`), and `Microsoft.Testing.Extensions.CodeCoverage` (`PrivateAssets="all"`) under the coverage condition. Opting in = this whole set (spec decision 4 as ruled).
````
### New
````text
**C12. Core.Tests wiring** (`tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`): adds `IsTestingPlatformApplication=true`, `GenerateTestingPlatformEntryPoint=false`, `GenerateSelfRegisteredExtensions=true`; `ProjectReference` to the adapter; `PackageReference`s `Microsoft.Testing.Platform.MSBuild` and `Microsoft.Testing.Extensions.TrxReport` with no `PrivateAssets` (with `PrivateAssets="all"` neither assembly reaches the NativeAOT compile and the native binary dies at start, C11 (e)), and `Microsoft.Testing.Extensions.CodeCoverage` (`PrivateAssets="all"`, which keeps coverage out of `tests/Darkraise.Tests`' restore) under the coverage condition. Opting in = this whole set (spec decision 4 as ruled). C10's fixture, never NativeAOT-published, keeps `PrivateAssets="all"` on its two references.
````
