# Review record: 2026-11-27-fuzz-harness

Plan: docs/dforge/plans/2026-11-27-fuzz-harness.md
Retained: 2026-11-28

Review depth: full (spec)
Acceptance QA: complete — 17 pass, 0 fail, 0 flaky, 0 cannot-test, 3 demo
final review lens security — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens silent-failures — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens test-quality — 0 Critical, 3 Important, 0 Minor; fixed 3, rejected 0
final review lens code-quality — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0; parts lang-csharp=0,lang-python=1,type-design=0,docs-comments=0
Test ratio: 4674 test / 1204 code lines (3295678..f81cf77)
Final review: clean (commits 3295678..f81cf77)

## Amendments

## A1 — Task 5
Reason: no push compiles `tests/Darkraise.Fuzzing`; only a fuzz dispatch publishes it.
Cost if wrong: one short pool dispatch.
### Old
````text
Run: commit, then the Integration check.
Expected: PASS — `FuzzCliTests` and `DependencyTests` pass; the solution build compiles `darkraise-fuzz`.
````
### New
````text
Run: commit, then the Integration check; then Dispatch wait with `-f fuzz=png-decode -f fuzz_minutes=1` (Task 1's `fuzz` job publishes `tests/Darkraise.Fuzzing` for every `fuzz` value and runs the spike only for `spike`; the portable push job builds `tests/Darkraise.Tests` alone, so no push compiles this project).
Expected: PASS — `FuzzCliTests` and `DependencyTests` pass in the push run, and the dispatch is green, its publish step showing `darkraise-fuzz` compiles in Release under `TreatWarningsAsErrors`.
````

## A2 — Task 1
Reason: without a seed, neither spike run gets past `PngCodec.Sniff`, so the `ft:` and threading checks are vacuous.
Cost if wrong: a few lines in `spike.sh`.
### Old
````text
3. `tools/fuzz/spike.sh <published dir> <sharpfuzz exe>`: builds the driver; copies the publish and instruments `Darkraise.dll` with prefix `Darkraise.Imaging.Codecs`, printing the sha256 of the DLL before and after; runs, each in its own `setsid` group and each followed by `pgrep -af darkraise-fuzz` (printed) and a group kill: `return` and then `return-thread`, each for 60 s with `-print_final_stats=1` and its own output corpus directory (print each run's `INITED` and final `ft:` figures); `-merge=1` of that corpus into an empty directory; `throw`; `spin` with `-timeout=5`; `abort`; and `args` with two `--target_arg` values. It prints one `SPIKE <check>: <result>` line per check and never exits non-zero on a check's result.
````
### New
````text
3. `tools/fuzz/spike.sh <published dir> <sharpfuzz exe>`: builds the driver; copies the publish and instruments `Darkraise.dll` with prefix `Darkraise.Imaging.Codecs`, printing the sha256 of the DLL before and after; writes a valid 4 x 4 RGBA8 PNG with `python3` (standard library `zlib`, `struct`) into a seed directory (`PngCodec.Sniff` is one uninstrumented `SequenceEqual`, so an unseeded run never passes the signature); runs, each in its own `setsid` group and each followed by `pgrep -af darkraise-fuzz` (printed) and a group kill: `return` and then `return-thread`, each for 60 s with `-print_final_stats=1`, its own output corpus directory first and the seed directory after it (print each run's `INITED` and final `ft:` figures; `SPIKE ft-growth` fails when `return`'s final `ft:` is not above its `INITED` `ft:`, and `SPIKE thread-coverage` fails when `return-thread`'s `INITED` `ft:` is below half of `return`'s or its final `ft:` is not above its own `INITED`); `-merge=1` of that corpus into an empty directory; `throw`; `spin` with `-timeout=5`; `abort`; and `args` with two `--target_arg` values. It prints one `SPIKE <check>: <result>` line per check and never exits non-zero on a check's result.
````

## A3 — Task 2
Reason: spec A5's "chooses a format outside `available`" has no test row.
Cost if wrong: one theory row.
### Old
````text
- `ContractSinkTests.cs::Each_rule_is_a_violation` (unit, theory over rows): each row breaking exactly one rule and asserting `Violation` contains that rule's Contracts fragment and no other rule's fragment (so the messages are written not to quote one another's fragments). Rows start after `Begin` with an Rgba8 8 x 8 header, except the `format` and `ChooseFormat twice` rows, which start on a new sink and call `ChooseFormat` (available [Rgba8]) before any `Begin`: a second `Begin` (`Begin twice`); plane 1 (`plane`); `y` -1 (`negative row`); `rowCount` 0 (`row count`); `y` 0 with `rowCount` 9 (`height`); `y` 2 when 0 was expected (`gap`); rows 0-1 then `y` 1 (`repeat`); stride 31, below 32 row bytes (`stride`); a span of 3 x 32 + 31 bytes for `rowCount` 4 at stride 32, one short (`span`); `Begin` with Rgb8 after `ChooseFormat` returned Rgba8 (`format`); a second `ChooseFormat` call (`ChooseFormat twice`); `ChooseFormat` after `Begin` (`ChooseFormat after Begin`); fails today because the class does not exist.
````
### New
````text
- `ContractSinkTests.cs::Each_rule_is_a_violation` (unit, theory over rows): each row breaking exactly one rule and asserting `Violation` contains that rule's Contracts fragment and no other rule's fragment (so the messages are written not to quote one another's fragments). Rows start after `Begin` with an Rgba8 8 x 8 header, except the two `format` rows and the `ChooseFormat twice` row, which start on a new `ContractSink(false)` and call `ChooseFormat` (available [Rgba8]; native Rgba8, except in the outside-`available` row) before any `Begin`: a second `Begin` (`Begin twice`); plane 1 (`plane`); `y` -1 (`negative row`); `rowCount` 0 (`row count`); `y` 0 with `rowCount` 9 (`height`); `y` 2 when 0 was expected (`gap`); rows 0-1 then `y` 1 (`repeat`); stride 31, below 32 row bytes (`stride`); a span of 3 x 32 + 31 bytes for `rowCount` 4 at stride 32, one short (`span`); `Begin` with Rgb8 after `ChooseFormat` returned Rgba8 (`format`); `ChooseFormat(Rgb8, [Rgba8])`, whose `native` answer is outside `available`, with no `Begin` (`format`); a second `ChooseFormat` call (`ChooseFormat twice`); `ChooseFormat` after `Begin` (`ChooseFormat after Begin`); fails today because the class does not exist.
````

## A4 — Task 3
Reason: xUnit enforces `Timeout` only on async tests, and fails a synchronous test that carries it.
Cost if wrong: none; an async wrapper behaves the same either way.
### Old
````text
- `FuzzOracleTests.cs::A_run_past_its_deadline_is_hang` (unit): a target spinning on a `volatile bool` the test sets in `finally`, deadline 200 ms → `Hang`, `StackTrace` null, message contains `identify: no` and `rows:`; a target calling `ThrowIfCancellationRequested` on the context token in a loop → `Hang`; the test's own `[Fact(Timeout = 30000)]` bounds it (A6); fails today because the oracle does not exist.
````
### New
````text
- `FuzzOracleTests.cs::A_run_past_its_deadline_is_hang` (unit): a target spinning on a `volatile bool` the test sets in `finally`, deadline 200 ms → `Hang`, `StackTrace` null, message contains `identify: no` and `rows:`; a target calling `ThrowIfCancellationRequested` on the context token in a loop → `Hang`; the test is an `async Task` method that awaits each `Evaluate` through `Task.Run`, so its own `[Fact(Timeout = 30000)]` bounds it (xUnit applies `Timeout` only to async tests) (A6); fails today because the oracle does not exist.
````

## A5 — Task 4
Reason: the heaviest oracle test names no deadline; 10 s can turn a slow runner into a false `Hang`.
Cost if wrong: none.
### Old
````text
- `PngDecodeTargetTests.cs::Peak_inputs_pass_within_budget` (integration, theory over interlaced and not): selector 3 and a 16,384 x 256 RGBA 16-bit PNG whose iCCP and XMP both inflate to 16,777,216 bytes, its pixel rows a repeating 4,096-byte pseudo-random pattern (fixed seed) so the file is under 1,048,576 bytes and its image data above `PngCodec`'s `rawBytes / 1032` floor (the test asserts both of the file); the verdict is `Pass` with `ExceptionType` null (the decode returned, not a typed refusal), `LastSink.RowsSeen[0]` 256, `MaxRequestBytes` exactly 33,554,432, and `IdentifyBytes`, `BufferBytes` and `HeapBytes` each at most the `png-decode` figure; the test writes the four measured numbers to its output (A4); fails today because the target does not exist.
````
### New
````text
- `PngDecodeTargetTests.cs::Peak_inputs_pass_within_budget` (integration, theory over interlaced and not): selector 3 and a 16,384 x 256 RGBA 16-bit PNG whose iCCP and XMP both inflate to 16,777,216 bytes, its pixel rows a repeating 4,096-byte pseudo-random pattern (fixed seed) so the file is under 1,048,576 bytes and its image data above `PngCodec`'s `rawBytes / 1032` floor (the test asserts both of the file), evaluated by `FuzzOracle` with `TheoryDeadline` (the per-push deadline of spec §3.1); the verdict is `Pass` with `ExceptionType` null (the decode returned, not a typed refusal), `LastSink.RowsSeen[0]` 256, `MaxRequestBytes` exactly 33,554,432, and `IdentifyBytes`, `BufferBytes` and `HeapBytes` each at most the `png-decode` figure; the test writes the four measured numbers to its output (A4); fails today because the target does not exist.
````

## A6 — Task 7
Reason: spec A14 names a driver-build failure as a tested harness error; no test covers it.
Cost if wrong: one subTest.
### Old
````text
- `test_fuzz_run.py::CampaignCommandTests::test_instrumentation_checks` (unit, subTests): the fake `sharpfuzz` receives `Darkraise.dll` then the three prefixes; exiting 1, or leaving the DLL byte-identical, makes `run.py` exit 2 with a message naming `sharpfuzz` and start no campaign (A11); fails today.
````
### New
````text
- `test_fuzz_run.py::CampaignCommandTests::test_instrumentation_checks` (unit, subTests): the fake `sharpfuzz` receives `Darkraise.dll` then the three prefixes; exiting 1, or leaving the DLL byte-identical, makes `run.py` exit 2 with a message naming `sharpfuzz` and start no campaign (A11); a fake `clang` on `PATH` exiting 1 makes `run.py` exit 2 with a message naming the driver build and start no campaign; in each of these subTests any `fuzz-report.json` written has no finding and `ledger` null (A14); fails today.
````

## A7 — Task 8
Reason: a self-test target has no store and no seeds, so its merge inputs must match the campaign's (`new` alone).
Cost if wrong: one assertion.
### Old
````text
- `test_fuzz_run.py::MergeTests::test_merge_after_report` (unit): the merge argv is the driver with `--target_arg=run=<target>`, `-timeout=10`, `-merge=1`, an empty `corpus` directory, then `new`, the committed corpus and the seeds; the report is written before the merge; a merge exit 1 sets `mergeError`, `corpusOut` null, keeps `ledger`, and exits 2 (A13); fails today.
````
### New
````text
- `test_fuzz_run.py::MergeTests::test_merge_after_report` (unit): the merge argv is the driver with `--target_arg=run=<target>`, `-timeout=10`, `-merge=1`, an empty `corpus` directory, then `new`, the committed corpus and the seeds; for `self-test-crash` the directories after `corpus` are `new` alone (spec §3.4 step 4: a self-test target has no store and no seeds); the report is written before the merge; a merge exit 1 sets `mergeError`, `corpusOut` null, keeps `ledger`, and exits 2 (A13); fails today.
````

## A8 — Task 11
Reason: Step 4 requires the self-test run ids in the commit message; Step 5's command omits them.
Cost if wrong: none.
### Old
````text
git commit -m "docs(fuzz): document the fuzz store and campaigns"
````
### New
````text
git commit -m "docs(fuzz): document the fuzz store and campaigns" -m "Self-test runs: crash <run id>, hang <run id>, overcap <run id>, contract <run id>, abort <run id>"
````

## A9 — Task 5
Reason: no instrumented code may run before `Fuzzer.LibFuzzer.Run` sets SharpFuzz's trace pointer, and this includes the oracle's worker thread (Task 1 spike: a NullReferenceException in the instrumented `PngCodec` constructor).
Cost if wrong: none; creating the oracle lazily inside the first callback behaves the same.
### Old
````text
2. The `ProjectReference` to the testing project (Contracts, `darkraise-fuzz`). `Program.Main` forwards to `FuzzCli.Main` with `Console.Out`, `Console.Error` and a campaign delegate that creates one `FuzzOracle` and calls `Fuzzer.LibFuzzer.Run` with a span action evaluating the target at `RunDeadline` and throwing `FuzzFindingException` on a non-pass verdict. The spike behaviours are removed.
````
### New
````text
2. The `ProjectReference` to the testing project (Contracts, `darkraise-fuzz`). `Program.Main` forwards to `FuzzCli.Main` with `Console.Out`, `Console.Error` and a campaign delegate that calls `Fuzzer.LibFuzzer.Run` with a span action that, on its first call, creates the one `FuzzOracle` (and touches the target's codec for the first time), then evaluates the target at `RunDeadline` and throws `FuzzFindingException` on a non-pass verdict. Nothing that runs instrumented `Darkraise.Imaging.Codecs` code (a codec constructor, a static initializer, or the oracle's worker thread) may run before `Run`: SharpFuzz sets its trace pointer inside `Run`, and instrumented code that runs earlier throws `NullReferenceException` (Task 1 spike, `return-thread`). `Program` holds no static field whose initializer constructs a codec. The spike behaviours are removed.
````

## A10 — Header
Reason: the Driver contract names only the plain link, which fails on both pool hosts without the rootless resource directory.
Cost if wrong: one argument position in `run.py`, caught by Task 7's new test.
### Old
````text
- **Driver** — `tools/fuzz/libfuzzer-dotnet.cc`; built by `clang -O2 -fsanitize=fuzzer tools/fuzz/libfuzzer-dotnet.cc -o <work>/libfuzzer-dotnet`; invoked with exactly one `--target_arg=run=<target>`.
````
### New
````text
- **Driver** — `tools/fuzz/libfuzzer-dotnet.cc`; built by `clang -O2 -fsanitize=fuzzer [-resource-dir "$FUZZ_RESOURCE_DIR"] tools/fuzz/libfuzzer-dotnet.cc -o <work>/libfuzzer-dotnet`: the argv is `clang`, `-O2`, `-fsanitize=fuzzer`, then `-resource-dir` and the variable's value as two separate arguments exactly when `FUZZ_RESOURCE_DIR` is set and non-empty in `run.py`'s environment (neither when it is unset or empty), then the driver source and `-o <work>/libfuzzer-dotnet`. The fuzz job's Link check exports `FUZZ_RESOURCE_DIR` through `$GITHUB_ENV` only when the plain link fails and a rootless copy of `libclang-rt-<N>-dev` links (spec §3.7). A non-zero `clang` exit is a harness error (exit 2, spec A14). The driver is invoked with exactly one `--target_arg=run=<target>`.
````

## A11 — Task 7
Reason: the driver build needs a fake `clang` that produces the fake driver, and a test that pins the conditional `-resource-dir`.
Cost if wrong: one test.
### Old
````text
Fakes: a fake `darkraise-fuzz` (Python script printing `list` JSON), a fake driver and a fake `sharpfuzz` written to a temporary directory, recording their argv and environment to files and printing canned libFuzzer output.
````
### New
````text
Fakes: a fake `darkraise-fuzz` (Python script printing `list` JSON), a fake driver, a fake `sharpfuzz` and a fake `clang` (first on `PATH`, copying the fake driver to its `-o` path), all written to a temporary directory. Each records its argv and environment to files, and the fakes print canned libFuzzer output.
- `test_fuzz_run.py::CampaignCommandTests::test_driver_build_resource_dir` (unit, subTests): with `FUZZ_RESOURCE_DIR` unset, and with it set to the empty string, the recorded `clang` argv is `-O2`, `-fsanitize=fuzzer`, the driver source, `-o`, `<out work>/libfuzzer-dotnet`, with no `-resource-dir`. With it set to a temporary directory path, the argv holds `-resource-dir` exactly once, directly after `-fsanitize=fuzzer` and directly followed by that path as its own argument, and is otherwise the same (Driver contract, spec §3.4 step 2). Fails today because `run.py` does not exist.
````

## A12 — Task 7
Reason: A2 adds an eighth test to the task.
Cost if wrong: none.
### Old
````text
Expected: PASS — the seven tests pass in the Python tools step.
````
### New
````text
Expected: PASS — the eight tests pass in the Python tools step.
````

## A13 — Task 10
Reason: no test stops the job rewrite from dropping the rootless fallback, and dropping it fails every campaign on both hosts.
Cost if wrong: one assertion.
### Old
````text
- `test_workflows.py::FuzzJobTests::test_fuzz_job` (unit, a new class beside the existing ones, using the file's `read` helper): the `fuzz` job has the Contracts `if`, `runs-on` and `timeout-minutes: 360`; its first step refuses `windows`, `macos`, `corpus`, `references` and `bench`, checks `fuzz` against `^[a-z0-9-]+$` and `fuzz_minutes` as an integer in 1-300, with both inputs reaching the script only through `env` (no `${{ inputs.` inside a `run:` block); a step runs `tools/ci-tool-check.sh $(python3 tools/fuzz/run.py --tools)`; the step list holds, in order, the link check, the LFS fetch with `--asset conformance.png`, the SharpFuzz tool install at `2.3.0`, the publish of `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` `-c Release -r linux-x64 --self-contained`, `python3 tools/fuzz/run.py` with `--seeds` naming the PngSuite cases directory, an `actions/upload-artifact@v4` step named for `fuzz-${{ inputs.fuzz }}` with `if: always()` and `retention-days: 90`, and an `always()` process check that fails when `pgrep -f darkraise-fuzz` finds a process; no step names `spike.sh` (A10); fails today because the job still runs the spike.
````
### New
````text
- `test_workflows.py::FuzzJobTests::test_fuzz_job` (unit, a new class beside the existing ones, using the file's `read` helper): the `fuzz` job has the Contracts `if`, `runs-on` and `timeout-minutes: 360`; its first step refuses `windows`, `macos`, `corpus`, `references` and `bench`, checks `fuzz` against `^[a-z0-9-]+$` and `fuzz_minutes` as an integer in 1-300, with both inputs reaching the script only through `env` (no `${{ inputs.` inside a `run:` block); a step runs `tools/ci-tool-check.sh $(python3 tools/fuzz/run.py --tools)`; the step list holds, in order, the link check (its script writes `FUZZ_RESOURCE_DIR=` to `$GITHUB_ENV`, and no `env` block of the job or of any step names `FUZZ_RESOURCE_DIR`), the LFS fetch with `--asset conformance.png`, the SharpFuzz tool install at `2.3.0`, the publish of `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` `-c Release -r linux-x64 --self-contained`, `python3 tools/fuzz/run.py` with `--seeds` naming the PngSuite cases directory, an `actions/upload-artifact@v4` step named for `fuzz-${{ inputs.fuzz }}` with `if: always()` and `retention-days: 90`, and an `always()` process check that fails when `pgrep -f darkraise-fuzz` finds a process; no step names `spike.sh` (A10); fails today because the job still runs the spike.
````

## A14 — Task 10
Reason: "steps per spec §3.7" read alone invites a plain link check that drops the rootless fallback `run.py` depends on.
Cost if wrong: none; it keeps a step that already works on both hosts.
### Old
````text
1. The job's steps per spec §3.7, the LFS fetch copied from the bench job's step with `--asset conformance.png`, the seeds directory `tests/assets/verification/conformance/png/cases`.
````
### New
````text
1. The job's steps per spec §3.7, the LFS fetch copied from the bench job's step with `--asset conformance.png`, the seeds directory `tests/assets/verification/conformance/png/cases`. Keep Task 1's Link check step unchanged: it tries the plain link first, then the rootless `libclang-rt-<N>-dev` copy exported as `FUZZ_RESOURCE_DIR` through `$GITHUB_ENV`. No later step may set, clear or override `FUZZ_RESOURCE_DIR`, so `run.py`'s driver build (Driver contract) sees the value the Link check exported. Replace only the Tool check's argument list, and the Spike step with the `run.py` step.
````
