# Register sweep 3 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make a re-run attempt of a fuzz campaign its own ledger entry, leave a report behind after a fuzz harness error, and run the x86-64-v3 build of `darkraise-aot` on the pool on every push.

**Architecture:** `tools/fuzz/run.py` gains a `runAttempt` field (report and ledger line) and a `harnessError` field (report). `take` and gate 4 (`tools/gates/fuzz_floor.py`) key ledger lines on run id plus attempt. `.github/workflows/portable-tests.yml`'s `linux` job gains a second NativeAOT publish at x86-64-v3 with its own run and summary suite. `ci.yml`'s fuzz artifact name carries the attempt.

**Tech Stack:** Python 3 standard library (`unittest`), GitHub Actions YAML, xUnit v3 (`Darkraise.Tests`), NativeAOT (.NET 10).

**Spec:** docs/dforge/specs/2026-11-30-register-sweep-3-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (Task 2, a shared data shape in the fuzz ledger), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Aot.&Category!=Corpus&Category!=Timing"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests (last passed in 63 s) and a namespace filter on the core suite's own dll, on the dev host under the memory cap

**Integration check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tools/test.sh --project core -c Release --exclude-trait Category=Corpus --timeout 1800`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the run works in place in `/root/repositories/darkraise-framework-aot-matrix` on `auto/register-sweep-2` (spec `Worktree: in-place`, Decision 3), where the spec is committed (`ee8bd50a6`)

**Plan review:** 2026-11-30 — dforge:judge-opus (panel fallback: agy quota, codex off) — executability 12 / coherence 17 / coverage 17 / assumptions 13 (round 1)

## Global Constraints

- Nothing is pushed and no workflow is dispatched: CI runs once per epic at its end, through the owner's push (bench #20). A11 is owed to that push.
- Builds, publishes and filtered test runs on the dev host run under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2`, an explicit timeout, then `dotnet build-server shutdown`.
- Python tools use the standard library only. A harness error exits 2 with a message on stderr and never a traceback. Exit 1 of `run.py` means a finding.
- A committed `campaigns.jsonl` line or a report without `runAttempt` counts as attempt 1; one without `harnessError` reads as null. `schemaVersion` stays 1.
- C# is formatted with the standalone `csharpier format <files>` (printWidth 130), never `dotnet csharpier`.
- `docs/dforge/` is git-ignored; tracked files there are committed with `git add -f`.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution lines.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **C1 `runAttempt`.** `run.py` reads `GITHUB_RUN_ATTEMPT` independently of `GITHUB_RUN_ID`: a value matching `[0-9]+` whose integer is above 0 becomes that `int`; anything else, unset included, is `None`. The report (`new_report`) has the key `"runAttempt"`, placed right after `"runId"`, default `None`; `run_steps` sets it next to `runId`. `ledger_line` emits `"runAttempt"` right after `"runId"`.
- **C2 valid attempt.** A `runAttempt` is valid when it is absent, `None`, or an `int` above 0 that is not a `bool`. The pair key of a line is `(runId, runAttempt or 1)`.
- **C3 `take` messages** (each a `HarnessError`, exit 2): invalid attempt `runAttempt <value!r> is not a positive integer`; repeated pair `runId <id> attempt <n> is already in <campaigns path>`; null ledger `the report has no ledger line`, followed by ` (harness error: <harnessError>)` when `harnessError` is set. Success line on stderr: `run.py: appended <runId> to <campaigns path>` when the attempt is null or absent, `run.py: appended <runId> attempt <n> to <campaigns path>` otherwise.
- **C4 gate 4 messages** (each a `GateError`, exit 2, unless noted): invalid committed attempt `<path relative to repo> line <number>: runAttempt <value!r> is not a positive integer`; conflicting pair `<target>: two ledger lines for runId <id> attempt <n> disagree`; the not-counted note (output, not an error) `<target>: <path> missing at HEAD (line <runId> not counted)`, or `(line <runId> attempt <n> not counted)` when the line has an attempt.
- **C5 `harnessError`.** The report has the key `"harnessError"`, default `None`, placed right after `"mergeError"`. On a `HarnessError` it holds `str(error)`, and on any other `Exception` from `run_steps` it holds `repr(error)`.
- **C6 workflow names.** Fuzz upload artifact `name: fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}`. Pool steps `Publish the AOT test app (x86-64-v3)` (`id: aot-v3`) and `AOT tests (linux-x64, x86-64-v3)`; output dir `$RUNNER_TEMP/aot-v3`; results `$GITHUB_WORKSPACE/test-results/aot-v3/aot.trx`; Summary suite `--suite aot-v3=test-results/aot-v3`.

## Assumptions (evidence)

- The v3 build of `darkraise-aot` passes its 67 checks at 256 bits on linux-x64, and a second publish into the same `obj` picks up `-p:IlcInstructionSet=x86-64-v3`: unverified — Task 1 verifies it (A13). The dev host lists `avx2`, `bmi2`, `fma` and `movbe` (`/proc/cpuinfo`, read 2026-11-30).
- Both pool hosts expose AVX2, BMI2, FMA and MOVBE: spec §Riskiest assumption part 1. The only host-level proof is `tests/Darkraise.Benchmarks/results.jsonl` line 4 (`secondary-25-10-2028`). A11 confirms it at the owner's push.
- Every ledger line is written at `tools/fuzz/run.py:550` (`report["ledger"] = ledger_line(report)`), so every error before it leaves the line null (read 2026-11-30).
- No test calls `classify` directly (`rg "classify\(" tools/tests` printed nothing, 2026-11-30).
- `tests/Darkraise.Tests/Aot/AotWorkflowTests.cs:9` holds `[InlineData("portable-tests.yml", 1)]`, and `tools/tests/test_workflows.py:613` pins `name: fuzz-${{ inputs.fuzz }}` (read 2026-11-30).

- Plan review round 1 scored executability 12 and assumptions 13 (borderline): every Important and Minor finding was fixed in the plan, and the round cap is 1, so the fixes go unreviewed by a second round.
- `tools/tests/test_fuzz_run.py`'s `Fixture.environment` keeps every inherited variable through `mock.patch.dict(os.environ, ...)` (`:259`, `:269`), so a CI job's `GITHUB_RUN_ATTEMPT` reaches the run unless the fixture pops it (Task 2).

## Task index

1. Workflow steps: pool x86-64-v3 leg and fuzz artifact name
2. Run attempt in the fuzz report, ledger line and take
3. Gate 4 keys on run id and attempt
4. Report after a harness error
5. Documents and registers

---

### Task 1: Workflow steps: pool x86-64-v3 leg and fuzz artifact name

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (the `linux` job, after the step `AOT tests (linux-x64)`, and its `Summary` step)
- Modify: `.github/workflows/ci.yml` (the `fuzz` job's `actions/upload-artifact@v4` step)
- Modify: `tests/Darkraise.Tests/Aot/AotWorkflowTests.cs` (`[InlineData("portable-tests.yml", 1)]`)
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: none
- Produces: C6

**Items:** 2026-11-29-aot-matrix#12, 2026-11-27-fuzz-harness#10

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 0: Verify the v3 build on the dev host (A13)**

Under the memory cap, from this checkout: `export AOT_OUT=$(mktemp -d); export AOT_V3=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 && timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -p:IlcInstructionSet=x86-64-v3 -o "$AOT_V3" -m:2'; dotnet build-server shutdown`, then `"$AOT_V3/darkraise-aot" --expect v128,v256 --minimum-expected-checks 67` and `"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks 67`.
Expected: both publishes succeed; both runs exit 0. If the v3 run fails, stop: the spec's riskiest assumption is false, and the run goes up the ruling ladder before any workflow change. Delete both directories afterwards; record the two exit codes and the check counts in `.dforge/sdd/2026-11-30-register-sweep-3/progress.md`.

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::test_pool_publishes_and_runs_the_aot_app`**

- `tools/tests/test_workflows.py::test_pool_publishes_and_runs_the_aot_app` (unit): given `portable-tests.yml`, asserts the `linux` job has the step `Publish the AOT test app (x86-64-v3)` with `id: aot-v3`, `if: ${{ !cancelled() && steps.build.outcome == 'success' }}`, `timeout-minutes: 15`, the line `tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev` and `dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -p:IlcInstructionSet=x86-64-v3 -o "$RUNNER_TEMP/aot-v3" -m:2`; the step `AOT tests (linux-x64, x86-64-v3)` with `if: ${{ !cancelled() && steps.aot-v3.outcome == 'success' }}`, `timeout-minutes: 10`, `"$RUNNER_TEMP/aot-v3/darkraise-aot"`, `--expect v128,v256 `, `--minimum-expected-checks` and `--results "$GITHUB_WORKSPACE/test-results/aot-v3/aot.trx"`; both steps sit after `AOT tests (linux-x64)` and before `Publish the data test app`; the Summary script holds `if [ "${{ steps.aot-v3.outcome }}" = success ]; then suites+=(--suite aot-v3=test-results/aot-v3); fi`; the existing assertions on the default steps stay as they are (A10), and no step other than the default run's writes under `test-results/aot/`; fails today because the v3 steps do not exist.
- Extend the test `tools/tests/test_workflows.py::test_fuzz_job` (unit): the expected upload line becomes `name: fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}` (A14); fails today because the name has no attempt.
- Extend the test `tests/Darkraise.Tests/Aot/AotWorkflowTests.cs::Every_leg_expects_every_registered_check` (unit): the `portable-tests.yml` row requires 2 legs; fails today because the file names `--minimum-expected-checks` once.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools.tests.test_workflows -v`, then the header's Task check (its filter holds `AotWorkflowTests`)
Expected: FAIL in the two extended Python tests (the v3 steps and the artifact name are missing) and in the `portable-tests.yml` row of `Every_leg_expects_every_registered_check`.

- [ ] **Step 3: Implement**

1. In `portable-tests.yml`'s `linux` job, insert the two steps of C6 directly after `AOT tests (linux-x64)`, with the `if`, `timeout-minutes` and commands of the Step 1 contract, and `--minimum-expected-checks 67` (the default run's value). The publish step's `run:` is a block with the tool check line, then the publish command. The test step's `run:` is a folded `>-` block, as the default run's is. Comment: one line above the publish step saying that it is gated on the build alone, so one red leg does not hide the other.
2. In the `Summary` step, add the `aot-v3` line right after the `aot` line.
3. In `ci.yml`'s fuzz upload step, change `name:` to `fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}`.
4. In `AotWorkflowTests.cs`, change the row to `[InlineData("portable-tests.yml", 2)]`; run `csharpier format tests/Darkraise.Tests/Aot/AotWorkflowTests.cs`.
5. Gate 10's command and every other step stay unchanged.

- [ ] **Step 4: Run the Task check to verify it passes**

Run: the header's Task check.
Expected: PASS, including `AotWorkflowTests` and `tools/tests/test_aot_matrix_acceptance.py` (the id `aot-v3` does not contain `aot.`).

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tests/Darkraise.Tests/Aot/AotWorkflowTests.cs tools/tests/test_workflows.py
git commit -m "chore(ci): run the x86-64-v3 AOT build on the pool"
```

### Task 2: Run attempt in the fuzz report, ledger line and take

**Files:**
- Modify: `tools/fuzz/run.py` (`new_report`, `run_steps`, `ledger_line`, `take`, a new `run_attempt()` beside `utc_now`)
- Test: `tools/tests/test_fuzz_run.py` (including `Fixture.environment`), `tools/tests/test_fuzz_harness_acceptance.py`

**Interfaces:**
- Consumes: none
- Produces: C1, C2, C3 (attempt and success messages)

**Items:** 2026-11-27-fuzz-harness#10

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing tests**

- `tools/tests/test_fuzz_run.py::RunAttemptTests::test_report_and_ledger_carry_the_attempt` (integration, through the existing campaign fixture, whose `environment()` now pops `GITHUB_RUN_ATTEMPT` unless the test passes it, as `tools/tests/test_bench_run.py:122-123` does, because CI sets it in every job): given a clean, finding-free campaign run with `GITHUB_RUN_ATTEMPT=2`, asserts `report["runAttempt"] == 2` and `report["ledger"]["runAttempt"] == 2`, with `runAttempt` the key right after `runId` in both; with the variable unset, `"0"`, `"-1"` and `"x"` (one subTest each), both are `None` (A1); fails today because the key does not exist.
- `tools/tests/test_fuzz_run.py::RunAttemptTests::test_take_keys_on_run_id_and_attempt` (unit, the existing `take` fixture): given a `campaigns.jsonl` holding a line for `runId` `r1` with no `runAttempt`, asserts `take` appends a report for `r1` with attempt 2 and prints `run.py: appended r1 attempt 2 to <path>`; that a report for a new run id `r2` with a null attempt is appended with the plain line `run.py: appended r2 to <path>`; that a report for `r1` with attempt 1, and one with a null attempt, are refused with exit 2 and `runId r1 attempt 1 is already in <path>`, leaving the file byte-identical (A2); fails today because `take` refuses any report for `r1`.
- `tools/tests/test_fuzz_run.py::RunAttemptTests::test_take_refuses_an_invalid_attempt` (unit): given ledger lines whose `runAttempt` is `0`, `-1`, `"2"`, `true` and `1.0` (one subTest each), asserts exit 2, stderr holding `runAttempt <repr> is not a positive integer` (`0`, `-1`, `'2'`, `True`, `1.0`) and no `Traceback`, an unchanged `campaigns.jsonl` and an empty `repros/` (A3); fails today because the attempt is not read.
- Extend the exact ledger key sets pinned in `tools/tests/test_fuzz_run.py` (near `:380-381` and `:404`) and `tools/tests/test_fuzz_harness_acceptance.py` (near `:360-364`) with `runAttempt`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools.tests.test_fuzz_run tools.tests.test_fuzz_harness_acceptance -v`
Expected: FAIL in the three new tests and the extended key sets.

- [ ] **Step 3: Implement**

1. Add `run_attempt()` to `run.py` with C1's rule (the bench's `tools/benchmarks/run.py:153-157` is the model).
2. `new_report`: add `"runAttempt": None` right after `"runId"`. `run_steps`: set `report["runAttempt"] = run_attempt()` on the line after `report["runId"]`. `ledger_line`: emit `"runAttempt"` right after `"runId"`.
3. `take`: before reading `campaigns.jsonl`, validate the ledger's attempt by C2, raising C3's invalid message. Read every existing line's pair by C2 (an absent or null attempt is 1), and refuse the report's pair with C3's repeated message. Print C3's success line. Everything else in `take` stays as it is.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `python3 -m unittest tools.tests.test_fuzz_run tools.tests.test_fuzz_harness_acceptance -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz/run.py tools/tests/test_fuzz_run.py tools/tests/test_fuzz_harness_acceptance.py
git commit -m "fix(fuzz): key taken campaigns on run attempt"
```

### Task 3: Gate 4 keys on run id and attempt

**Files:**
- Modify: `tools/gates/fuzz_floor.py` (`ledger_lines`, `unique_runs`, `valid_lines`)
- Test: `tools/tests/test_fuzz_floor.py`

**Interfaces:**
- Consumes: C1, C2
- Produces: C4

**Items:** 2026-11-27-fuzz-harness#10

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing tests**

- `tools/tests/test_fuzz_floor.py::AttemptTests::test_a_crashing_attempt_fails_the_floor` (integration, the existing fixture repository): given one target whose ledger holds a clean 3600-second line for `runId` `r1` with no `runAttempt` and a line for `r1` with `runAttempt` 2 and `findings` 1, both at the current code hash, asserts exit 1 and the output line `<target>: below floor — findings at the current hash` (A4); fails today because the second line is collapsed into the first.
- `tools/tests/test_fuzz_floor.py::AttemptTests::test_two_clean_attempts_add_up` (integration): given two clean 1800-second lines for `r1` at attempts 1 and 2, asserts exit 0 and `fuzz floor: met` (A4); fails today because only the first counts.
- `tools/tests/test_fuzz_floor.py::AttemptTests::test_an_invalid_committed_attempt_is_a_harness_error` (integration): given a ledger whose second line has `runAttempt` `0`, `-1`, `"2"`, `true` or `1.0` (one subTest each), asserts exit 2, stderr `fuzz_floor: tests/assets/verification/fuzz/<target>/campaigns.jsonl line 2: runAttempt <repr> is not a positive integer` (`0`, `-1`, `'2'`, `True`, `1.0`) and no `Traceback` in stderr (A5); fails today because the field is not read.
- Extend the conflict row of the existing table near `tools/tests/test_fuzz_floor.py:154`: two lines for `r1` at attempt 2 that disagree on `cpuSeconds` give exit 2 and a message holding `runId r1 attempt 2` (A5); the existing row still matches `runId r1`.
- Extend the `deleted` row of `tools/tests/test_fuzz_floor.py::test_below_floor_reasons` with a second subTest whose line has `runAttempt` 2: the note reads `t1: a.cs missing at HEAD (line r1 attempt 2 not counted)` (C4).
- Existing fixtures with no `runAttempt` keep their verdicts (A5): no change to them.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools.tests.test_fuzz_floor -v`
Expected: FAIL in the three new tests and the extended row.

- [ ] **Step 3: Implement**

1. `ledger_lines`: for each parsed line, validate `runAttempt` by C2, raising C4's invalid message with the file's line number (blank lines keep counting, as `enumerate` does today).
2. `unique_runs`: key on `(line["runId"], line.get("runAttempt") or 1)`; the conflict message is C4's.
3. `valid_lines`: the not-counted note names the attempt when the line has one (C4).
4. `verdict` and the floor are unchanged: distinct attempts are distinct lines, so their `cpuSeconds` add up and any finding fails the target.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `python3 -m unittest tools.tests.test_fuzz_floor -v`, then `python3 tools/gates/fuzz_floor.py` on this checkout
Expected: the tests PASS; the gate's output and exit code equal those captured before Step 3 (run `python3 tools/gates/fuzz_floor.py` once before Step 3 and record both outputs in `.dforge/sdd/2026-11-30-register-sweep-3/progress.md`).

- [ ] **Step 5: Commit**

```bash
git add tools/gates/fuzz_floor.py tools/tests/test_fuzz_floor.py
git commit -m "fix(gates): count each fuzz run attempt apart"
```

### Task 4: Report after a harness error

**Files:**
- Modify: `tools/fuzz/run.py` (`new_report`, `classify`, `run_steps`, `campaign`, `take`)
- Test: `tools/tests/test_fuzz_run.py`

**Interfaces:**
- Consumes: C1, C3 (the null-ledger message)
- Produces: C5

**Items:** 2026-11-27-fuzz-harness#11

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing tests**

- `tools/tests/test_fuzz_run.py::HarnessErrorReportTests::test_replay_refusal_leaves_a_report` (integration, the existing campaign fixture with two artifacts in `findings/`, whose fake replay classifies the first and exits 2 on the second; a second subTest exits 1 with no verdict line): asserts exit 2, a `fuzz-report.json` whose `harnessError` contains `darkraise-fuzz replay refused` (and `exited 1 with no verdict line` in the second subTest), `ledger` null, `execs`, `featuresFinal` and `libFuzzerExit` not null, and `findings` holding exactly the first artifact (A6); fails today because no report is written.
- `tools/tests/test_fuzz_run.py::HarnessErrorReportTests::test_unexpected_errors_and_early_failures_leave_a_report` (integration): given a fake replay whose verdict line lacks `kind` (a `KeyError` inside `classify`), asserts exit 2, `harnessError` starting `KeyError(` and `ledger` null; given a driver build that fails, asserts exit 2, `harnessError` set and `runId` null (A7); fails today because no report is written.
- `tools/tests/test_fuzz_run.py::HarnessErrorReportTests::test_a_late_error_keeps_the_ledger_line` (integration): given a clean campaign with `mock.patch.object(run, "merge", side_effect=run.HarnessError("cannot start the merge"))` (the `run` module the fixture loads), asserts exit 2, `harnessError` set and `ledger` not null, and that `take` on the artifact appends its line (A7); fails today because no report carries `harnessError`.
- `tools/tests/test_fuzz_run.py::HarnessErrorReportTests::test_take_refuses_a_harness_error_report` (unit, the `take` fixture): given a report with `ledger` null and `harnessError` `"boom"`, asserts exit 2, stderr `the report has no ledger line (harness error: boom)`, an unchanged `campaigns.jsonl` and no `repros/` file; a report without the `harnessError` key keeps the plain message (A8); fails today because the message never names the error.
- `tools/tests/test_fuzz_run.py::HarnessErrorReportTests::test_handler_write_failure_keeps_the_original_error` (unit): given a campaign whose `build_driver` is patched to raise `HarnessError("first")` and whose `write_report` is patched to raise `OSError("disk full")` (the dev host runs as root, so a permission-based fixture cannot fail the write), asserts exit 2 and stderr holding both `run.py: cannot write the report: disk full` and `run.py: first` (A8); fails today because no handler exists.
- Extend the existing cancellation test in `tools/tests/test_fuzz_run.py` with `report["harnessError"] is None`, and the existing no-leftover-process assertion of the harness-error test with the replay-refusal path (A8).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools.tests.test_fuzz_run -v`
Expected: FAIL in the new tests.

- [ ] **Step 3: Implement**

1. `new_report`: add `"harnessError": None` right after `"mergeError"` (C5).
2. `classify(published, target_id, work, log_text, report)`: append each finding to `report["findings"]` and each slow unit to `report["slowUnits"]` as soon as it is classified; return nothing. `run_steps` calls it in place of the assignment.
3. `campaign()`: after the `Cancelled` handler, catch `HarnessError` and `Exception` from `run_steps`. The handler calls `stop_all()`, sets `report["harnessError"]` by C5, leaves `report["ledger"]` as it is, and writes the report; an `OSError` from that write is printed to stderr as `run.py: cannot write the report: <error>`. It then re-raises the original error, so `main` prints it and exits 2.
4. `take`: the null-ledger refusal is C3's, naming `harnessError` when it is set.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `python3 -m unittest tools.tests.test_fuzz_run tools.tests.test_fuzz_harness_acceptance -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/fuzz/run.py tools/tests/test_fuzz_run.py
git commit -m "fix(fuzz): write the report after a harness error"
```

### Task 5: Documents and registers

**Files:**
- Modify: `tests/assets/verification/fuzz/README.md` ("Taking a campaign back", "Ledger and R3")
- Modify: `docs/dforge/specs/2026-11-27-fuzz-harness-design.md` (§3.4's `take` sentence, §3.5, A14, A15)
- Modify: `tests/Darkraise.AotTests/README.md` (the platform table, the dev-host block)
- Modify: `CLAUDE.md` (the CI section's AOT sentence)
- Modify: `docs/dforge/registers/2026-11-27-fuzz-harness.md`, `docs/dforge/registers/2026-11-29-aot-matrix.md`

**Interfaces:**
- Consumes: C1-C6
- Produces: none

**Items:** 2026-11-27-fuzz-harness#10, 2026-11-27-fuzz-harness#11, 2026-11-29-aot-matrix#12

**Depends on:** Task 1, Task 2, Task 3, Task 4

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: No new test, because these are prose files no script reads, and the register file is checked by `scripts/register check`**

- [ ] **Step 2: Write the documents**

1. Fuzz README: the upload step in the job's step list (`:91`) and the download command both use `fuzz-<target>-<attempt>`; the download command becomes `gh run download <run id> -n fuzz-<target>-<attempt> -D /tmp/fuzz-<target>`; `take`'s refusals name the run id and attempt already present, an invalid `runAttempt`, and a null ledger line (naming `harnessError`); the ledger field list adds `runAttempt` (null for a local run, counted as 1 when absent); the no-ledger paragraph says that a harness error still writes the report with `harnessError` and the findings classified before it, that such a report with findings is acted on (re-run the job, whose new attempt is its own campaign and can be taken with `--repros`, or fix the finding from the artifact's `findings/`), and that gate 4 does not see those findings.
2. Fuzz spec `docs/dforge/specs/2026-11-27-fuzz-harness-design.md`, each edit marked "amended 2026-11-30, register sweep 3":
   - §3.5's report field list adds `runAttempt` (after `runId`) and `harnessError` (after `mergeError`); the ledger field list adds `runAttempt` after `runId`; the artifact is `fuzz-<target>-<attempt>`; the null-ledger clause keeps "a harness error before the campaign ended" and adds that such a campaign still writes its report with `harnessError` and the findings classified before the error.
   - §3.4's last paragraph: "refusing a `runId` already present" becomes "refusing a run id and attempt already present (an absent attempt counts as 1), an invalid attempt".
   - A14: "writes no finding and no ledger line" becomes "writes no ledger line, and its report lists only the findings classified before the error".
   - A15: "refuses a duplicate `runId`" becomes "refuses a run id and attempt already taken".
3. AOT README: a pool row `linux-x64, x86-64-v3 (pool) | -r linux-x64 -p:IlcInstructionSet=x86-64-v3 | --expect v128,v256`; one sentence that the pool runs both builds on every push and that a host without the flags aborts the v3 binary at start (the Summary row reads `aot-v3 | no results`, the host is in the job log's "Machine name" line); the dev-host block adds the v3 publish into a second directory and its `--expect v128,v256` run.
4. CLAUDE.md: after "runs it (`AOT tests (linux-x64)`, `--expect v128`)", add "then publishes it again at `-p:IlcInstructionSet=x86-64-v3` and runs that build (`AOT tests (linux-x64, x86-64-v3)`, `--expect v128,v256`)".
5. Registers: `register set` fuzz #10 and #11 `done`, each with a note naming its tasks, units and acceptance numbers (#10: Tasks 1-3, U1, A1-A5, A14; #11: Task 4, U2, A6-A8); aot-matrix #12 `verify`, note `U3 (Task 1): A9, A10, A13 (Task 1 Step 0 results); A11 owed: the end-of-epic push (bench #20)`. Run `scripts/register check` on both.

- [ ] **Step 3: Run the Integration check**

Run: the header's Integration check.
Expected: PASS

- [ ] **Step 4: Commit**

```bash
git add tests/assets/verification/fuzz/README.md tests/Darkraise.AotTests/README.md CLAUDE.md
git add -f docs/dforge/specs/2026-11-27-fuzz-harness-design.md docs/dforge/registers/2026-11-27-fuzz-harness.md docs/dforge/registers/2026-11-29-aot-matrix.md
git commit -m "docs(fuzz): record run attempts and the v3 leg"
```
