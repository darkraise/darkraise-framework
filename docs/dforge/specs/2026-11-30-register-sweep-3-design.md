# Register sweep 3 — design

**Written 2026-11-30.** Closes `docs/dforge/registers/2026-11-27-fuzz-harness.md` #10 and #11, and builds
`docs/dforge/registers/2026-11-29-aot-matrix.md` #12. #12 then moves to `verify`, because its pool evidence arrives
only with the owner's end-of-epic push (A11). darkraise-framework at `a610755c9`, branch `auto/register-sweep-2`, in
the worktree `/root/repositories/darkraise-framework-aot-matrix`.

**Execution strategy:** sequential — inline execution

**Depth:** standard — interface

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-30).

1. **Process.** "Full dforge flow (Recommended)". The interface trigger: the fuzz ledger line in `campaigns.jsonl`
   gains `runAttempt`, which gate 4 (`tools/gates/fuzz_floor.py`) reads outside `tools/fuzz/run.py`.
2. **AOT #12, marked "owner decides".** Answer: **"Include it (Recommended)"**, at the cost of a second NativeAOT
   publish on every push.
3. **Branch.** Sweep 2 is finished on `auto/register-sweep-2` (22 commits), unpushed and unmerged; its end-of-epic push
   is the owner's bench #20. Answer: **"Stack on sweep 2 (Recommended)"**: sweep 3 commits on top of
   `auto/register-sweep-2` in this worktree, and the one end-of-epic push and CI run cover both sweeps.
4. **Fuzz #10 approach.** Answer: **"Run id + attempt (Recommended)"**: the report and the ledger line carry
   `runAttempt`, a missing attempt counts as 1, and `take` and gate 4's `unique_runs` key on the pair. Rejected: keep
   the `runId` key and document re-dispatching (gate 4 still passes over the crash).
5. **Fuzz #11 approach.** Answer: **"Catch and write (Recommended)"**: `campaign()` records a `harnessError` field,
   sets the ledger line to null, writes the report with the findings classified so far, and still exits 2. Rejected:
   writing the report once before `classify` (it would say zero findings while `findings/` holds artifacts), and a
   `harness-error` finding kind (a harness fault would read as a code finding). Decision 7 refines "sets the ledger
   line to null".
6. **AOT #12 approach.** Answer: **"Add a v3 leg (Recommended)"**: a second publish at `x86-64-v3` and a
   `--expect v128,v256` run with its own `aot-v3` summary suite; the default publish and run stay. Rejected: replacing
   the default publish (the default-instruction-set x64 build would then run natively only on the hosted legs).
7. **A harness error after the ledger line exists** (Fable, undecided 1). Answer: **"Leave the ledger
   (Recommended)"**: the handler leaves `ledger` as it is. Every error Decision 5 was written for happens before
   `run.py:550`, the only place that sets the line, so the line is already null for them. A later error (a merge that
   cannot start, a failed summary write) keeps the line, as a merge failure does today.
8. **Fuzz artifact name per attempt** (Fable, undecided 2). Answer: **"fuzz-<target>-<attempt> (Recommended)"**:
   the upload is named `fuzz-<target>-<attempt>`, so every attempt's report can be downloaded.

Early CI: none (owner rule 2026-11-29: CI runs once per epic, at its end; this sweep's run is the owner's push).

Finish: keep

Worktree: in-place

Out of scope, each blocked on the owner: codec-architecture #3 and #12, ci-on-ghr #3, aot-matrix #1-#3 and
shared-codec-primitives #1 and #4 (one hosted `windows`, `macos` and `aot` dispatch at the M1 close, after billing);
gates-declared #6 (the v2.0.1 tag); bench #8 and #20 (the end-of-epic push and bench dispatch); the eight M1 roadmap
rows (the milestone audit).

## 1. Where it stands (read 2026-11-30)

- `tools/fuzz/run.py:529` sets `runId` from `GITHUB_RUN_ID` alone. A re-run attempt of a workflow run keeps the run
  id, so `take` (`:594-597`) refuses the second attempt's report when the first is already in `campaigns.jsonl`.
  Gate 4's `unique_runs` (`tools/gates/fuzz_floor.py:76-82`) also keys on `runId`, and keeps the first line it meets.
  So when attempt 1 was clean and taken and attempt 2 finds a crash, the crash cannot be recorded, and gate 4 goes on
  counting attempt 1's clean CPU-seconds at the current hash. Every attempt also uploads under the same artifact name
  (`ci.yml:402`), and which one `gh run download <run id> -n fuzz-<target>` returns is unknown. The bench ledger
  already keys on run id plus attempt (`tools/benchmarks/run.py:153-157` reads `GITHUB_RUN_ATTEMPT`; `:620-645`
  validates it and refuses a repeated pair). That is the model here.
- `run_steps` (`run.py:535`) calls `classify` before its first `write_report` (`:551`). `classify` raises
  `HarnessError` when a replay exits 1 with no verdict line (`:367`), when a replay exits 2 (`:371`), or when the
  replay cannot start (`:353`). Then `campaign()` (`:480-504`) catches only `Cancelled`. The job exits 2 and uploads
  `findings/` and `libfuzzer.log` (`ci.yml:399-407`), but with no `fuzz-report.json`, so the log figures and the
  classifications already made are lost. `HarnessError` derives from `Exception` (`:49`), and `Cancelled` from
  `BaseException` (`:53`).
- The pool's Linux job publishes `darkraise-aot` at NativeAOT's default instruction set and runs it with
  `--expect v128` (`.github/workflows/portable-tests.yml:93-106`). The 256-bit paths run natively only in `ci.yml`'s
  hosted win-x64 v3 leg, which is blocked on billing and has never run. `publish.yml` calls `portable-tests.yml`
  (`publish.yml:7`), and its release job needs it (`:16`).

## 2. Design

### U1 Run attempt in the fuzz ledger (fuzz #10)

- `run.py` reads `GITHUB_RUN_ATTEMPT` by the bench's rule, independently of `GITHUB_RUN_ID`: a decimal integer above 0
  becomes that integer, and anything else, including an unset variable, becomes null. So a local run, where the
  variable is unset, has a null attempt. `new_report` gains `"runAttempt": None`; `run_steps` sets it next to `runId`,
  and `ledger_line` copies it, after `runId`.
- `take` validates the ledger line's attempt before anything is written. Null or absent passes; a positive `int` that
  is not a `bool` passes; anything else (`0`, `-1`, `"2"`, `true`, `1.0`) is refused with a `HarnessError` naming the
  value. A `campaigns.jsonl` line is taken under the pair (`runId`, `runAttempt or 1`), so an absent field counts as
  1. `take` refuses a report whose pair is already in the file, naming the run id and the attempt, and accepts a
  different attempt of a taken run id. Its success line names the attempt when the line has one.
- Gate 4's `ledger_lines` refuses (harness error, exit 2) a committed line whose `runAttempt` is present and invalid by
  `take`'s rule, naming the target and the line number. `unique_runs` keys on the pair. Two lines with the same pair
  that disagree on `codeHash`, `cpuSeconds` or `findings` stay a harness error. The message keeps `runId <id>` and
  adds the attempt. The "line <runId> not counted" message names the attempt when the line has one. Different
  attempts of one run id are different campaigns: with no findings, both attempts' `cpuSeconds` count toward the
  floor; when either has findings at the current hash, the target is below the floor ("findings at the current hash").
- `ci.yml`'s fuzz upload is named `fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}` (Decision 8), and the README's
  download command uses that name.
- No `schemaVersion` change: every committed line and every older report has no `runAttempt`, and both readers treat
  that as attempt 1.
- Pinned tests this changes: the exact ledger key sets in `tools/tests/test_fuzz_run.py:380-381` and `:404`, and in
  `tools/tests/test_fuzz_harness_acceptance.py:360-364`; the conflict message in `tools/tests/test_fuzz_floor.py:154`
  (it still contains `runId r1`); the artifact name in `tools/tests/test_workflows.py:613`.

### U2 Report after a harness error (fuzz #11)

- `new_report` gains `"harnessError": None`. A report without the key (every older report, and the `take` fixtures at
  `tools/tests/test_fuzz_run.py:661` and `tools/tests/test_fuzz_harness_acceptance.py:539`) reads as null.
- `classify` takes the report and appends each finding to `report["findings"]` and each slow unit to
  `report["slowUnits"]` as soon as it is classified, so a later error leaves the earlier ones in the report.
- `campaign()` catches `HarnessError` and any other `Exception` raised by `run_steps`. `Cancelled` keeps its own
  handler, and `KeyboardInterrupt` and `SystemExit` are not caught. The handler stops every child process group
  (`stop_all`), sets `report["harnessError"]` (the `HarnessError` message, or `repr(error)` for any other exception)
  and writes the report. It leaves `report["ledger"]` as it is (Decision 7): null for every error before `run.py:550`,
  which covers the driver build, instrumentation, `classify` and a run with no `Done` line, and kept for a later one.
  An `OSError` from the handler's own write is printed to stderr. Either way the handler then re-raises the original
  error, so `main` prints the message it prints today and exits 2. A harness error before `startedAt` leaves a report
  with `runId` null.
- `take` keeps its one null-ledger refusal, and that message names `harnessError` when it is set. A report with a
  ledger line and a `harnessError` (an error after the campaign ended) is takeable, as a merge failure's report is
  today.
- The job summary is not changed: the step fails with exit 2, and the uploaded report now says why.

### U3 Pool x86-64-v3 leg (AOT #12)

In `.github/workflows/portable-tests.yml`'s `linux` job, between "AOT tests (linux-x64)" and "Publish the data test
app", so the native compiler still never runs beside the database servers:

- **Publish the AOT test app (x86-64-v3)**, `id: aot-v3`, `if: ${{ !cancelled() && steps.build.outcome == 'success' }}`
  (independent of the default publish, as in `ci.yml`'s hosted leg), `timeout-minutes: 15`:
  `dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -p:IlcInstructionSet=x86-64-v3 -o "$RUNNER_TEMP/aot-v3" -m:2`.
  It repeats the tool check line (`tools/ci-tool-check.sh clang pkg:zlib=zlib1g-dev`), so this leg fails with the
  tool's message rather than a linker error when the default publish's check failed. The id `aot-v3` does not contain
  `aot.`, which `tools/tests/test_aot_matrix_acceptance.py:270-271` matches as a substring.
- **AOT tests (linux-x64, x86-64-v3)**, `if: ${{ !cancelled() && steps.aot-v3.outcome == 'success' }}`,
  `timeout-minutes: 10`: `"$RUNNER_TEMP/aot-v3/darkraise-aot" --expect v128,v256 --minimum-expected-checks <n>
  --results "$GITHUB_WORKSPACE/test-results/aot-v3/aot.trx"`. `<n>` is the number every other `darkraise-aot` run
  passes (67 today). `AotWorkflowTests`' row for `portable-tests.yml` (`tests/Darkraise.Tests/Aot/AotWorkflowTests.cs:9`)
  rises from 1 to 2 legs, so a v3 step that lost the option fails it.
- **Summary** adds `--suite aot-v3=test-results/aot-v3` when `steps.aot-v3.outcome` is `success`, beside the `aot`
  suite. The v3 results stay out of `test-results/aot`, because `ci-summary.py` reads every TRX under a suite's
  directory and would merge the two runs into one row.
- Gate 10's command is unchanged. The v3 step has no `continue-on-error`, so a failed or skipped run turns the push run
  red, and gate 5 catches that.

A pool host without AVX2, BMI2, FMA or MOVBE fails this leg. A binary built for x86-64-v3 refuses to start on such a
CPU (`docs/dforge/specs/2026-11-29-aot-matrix-design.md:103`): the step aborts with the runtime's own message, no TRX is
written, and the Summary row reads `aot-v3 | no results`. `--expect` only catches a build that is not at v3. The job
log's "Machine name" line names the host. Because `publish.yml` calls this workflow, such a host blocks master and tag
publishing as well as `feat/**` pushes. The two remedies: expose the flags to that host's VMs, or revert the two steps.

### U4 Documents and registers

- `tests/assets/verification/fuzz/README.md`: under "Taking a campaign back", the download command uses
  `fuzz-<target>-<attempt>`, and the refusals name the run id plus attempt, the invalid attempt and the null ledger
  line with its `harnessError`. Under "Ledger and R3", the field list adds `runAttempt`, null for a local run and
  counted as 1 when absent. The paragraph on which campaigns get no ledger line says that a harness error still writes
  the report, with `harnessError` and the findings classified before it. It also says what to do with such a report
  when it holds findings: act on it rather than wait. Either re-run the job, since the new attempt is its own campaign
  and can be taken with `--repros`, or fix the finding from the artifact's `findings/`. Gate 4 does not see those
  findings.
- Fuzz spec `docs/dforge/specs/2026-11-27-fuzz-harness-design.md`, each edit marked "amended 2026-11-30, register
  sweep 3":
  - §3.5: the report's `runAttempt` and `harnessError` fields, the ledger's `runAttempt`, the artifact name, and the
    null-ledger clause ("a harness error before the campaign ended", which stays true under Decision 7, plus the
    report it now leaves).
  - The `take` sentence in §3.4's last paragraph.
  - A14: "writes no finding" becomes "writes no ledger line, and its report lists only the findings classified before
    the error".
  - A15: "refuses a duplicate `runId`" becomes "refuses a run id and attempt already taken".
- `tests/Darkraise.AotTests/README.md`: the platform table gains the pool row (linux-x64,
  `-r linux-x64 -p:IlcInstructionSet=x86-64-v3`, `--expect v128,v256`); the text says that the pool runs both builds
  on every push; the dev-host block (`:73-82`) adds the v3 publish and run commands.
- `CLAUDE.md` CI section: after "runs it (`AOT tests (linux-x64)`, `--expect v128`)", add the v3 publish and its
  `AOT tests (linux-x64, x86-64-v3)` run with `--expect v128,v256`.
- Registers: fuzz #10 and #11 and aot-matrix #12 are assigned this spec when it is committed. In the final task fuzz
  #10 and #11 close, with notes naming their unit and acceptance numbers. aot-matrix #12 moves to `verify` with
  "A11 owed: the end-of-epic push", and the note written when A11 passes names the host that ran it. This spec's path
  is added to both registers' `**Covers:**` lines.

## Acceptance

A1. [test, high] A campaign run with `GITHUB_RUN_ATTEMPT=2` writes `runAttempt` 2 in `fuzz-report.json` and in its ledger line; with the variable unset, `0`, `-1` or `x`, `runAttempt` is null in both.
A2. [test, high] `run.py take` appends a report whose run id is in `campaigns.jsonl` under another attempt (including a committed line with no `runAttempt` against a report with attempt 2), and its success line names the attempt. It refuses a report whose run id and attempt (an absent attempt counting as 1) both match a line, naming the run id and the attempt, without changing the file.
A3. [test, neg, high] `run.py take` refuses a ledger line whose `runAttempt` is `0`, `-1`, `"2"`, `true` or `1.0` with exit 2 and a message naming the value, no traceback, and nothing appended or copied.
A4. [test, high] Gate 4 reports `below floor — findings at the current hash` and exits 1 for a target whose ledger holds a clean 3600-second line and a line with findings for the same run id at attempts 1 and 2, at the current code hash; with two clean 1800-second attempts of one run id, the floor is met.
A5. [test, neg, high] Gate 4 exits 2 for two lines with the same run id and attempt that disagree on `codeHash`, `cpuSeconds` or `findings` (the message names the run id and the attempt), and for a line whose `runAttempt` is present and invalid (the message names the target and the line number). A line without `runAttempt` is read as attempt 1, so the existing fixtures and the committed ledgers give the same verdicts as before.
A6. [test, high] When a replay in `classify` exits 2, or exits 1 with no verdict line, `run.py` exits 2 and leaves a `fuzz-report.json` whose `harnessError` names the error, whose `ledger` is null, whose log figures (`execs`, `featuresFinal`, `libFuzzerExit`) are filled in, and whose `findings` hold every artifact classified before the failing one.
A7. [test, high] An unexpected exception raised inside `run_steps` before the ledger line is set, and a harness error before the campaign starts (a failed driver build), each leave a report with `harnessError` set and `ledger` null, and `run.py` exits 2; for the driver-build failure, `runId` is null. A harness error raised after the ledger line is set (the merge driver failing to start) leaves a report with both `harnessError` and the ledger line, which `take` accepts.
A8. [test, neg, high] `run.py take` refuses a report with a null ledger line whose `harnessError` is set, naming the error, and appends and copies nothing. A cancelled campaign still writes a report with `cancelled` true and `harnessError` null. No process of the campaign's process groups is left running after a harness error. When the handler's own report write fails, stderr still shows the original error, and the exit code is 2.
A9. [test, high] `portable-tests.yml`'s `linux` job has "Publish the AOT test app (x86-64-v3)" (`id: aot-v3`, gated on the build alone, 15-minute timeout, the tool check line, `-r linux-x64 -p:IlcInstructionSet=x86-64-v3 -o "$RUNNER_TEMP/aot-v3" -m:2`) and "AOT tests (linux-x64, x86-64-v3)" (gated on `aot-v3`, 10-minute timeout, `--expect v128,v256`, the same `--minimum-expected-checks` as every other `darkraise-aot` run, results under `test-results/aot-v3/`). Both come after "AOT tests (linux-x64)" and before "Publish the data test app". The Summary step adds the `aot-v3` suite when `aot-v3` succeeded, and `AotWorkflowTests` requires two legs in `portable-tests.yml`.
A10. [test, neg, high] The default "Publish the AOT test app" and "AOT tests (linux-x64)" steps are unchanged (`-o "$RUNNER_TEMP/aot"`, `--expect v128`, results in `test-results/aot/aot.trx`), and no v3 result is written under `test-results/aot/`.
A11. [demo, high] On the end-of-epic push of `feat/register-sweep-2` (owner row bench #20), the pool run is green, both AOT runs passed, and its job summary lists the `aot` and `aot-v3` suites with the same number of checks; the job log's "Machine name" line names the host.
A12. [demo, high] The fuzz README, fuzz spec §3.4, §3.5, A14 and A15, the AOT test README and CLAUDE.md's CI section say what U1-U3 state. Fuzz #10 and #11 are closed, and aot-matrix #12 is at `verify` with A11 owed, each with a note naming its unit and acceptance numbers.
A13. [demo, high] On the dev host, under the memory cap, the default publish and then a publish with `-p:IlcInstructionSet=x86-64-v3` into a second output directory both succeed from one checkout. The v3 binary exits 0 with `--expect v128,v256 --minimum-expected-checks 67`, and the default binary still exits 0 with `--expect v128`.
A14. [test, high] `ci.yml`'s fuzz upload step is named `fuzz-${{ inputs.fuzz }}-${{ github.run_attempt }}`, and the fuzz README's download command uses `fuzz-<target>-<attempt>`.

## Riskiest assumption

That the x86-64-v3 build of `darkraise-aot` passes on both pool hosts. It has three parts:

1. **The hosts expose AVX2, BMI2, FMA and MOVBE to their VMs.** If one does not, every push that lands on it turns
   red, and so does `publish.yml`. Evidence:
   - aot-matrix register row #12 (found 2026-11-29, "Both pool hosts have AVX2").
   - Sweep 2 Decision 2 (`docs/dforge/specs/2026-11-29-register-sweep-2-design.md`): both pool hosts, `primary` and
     `secondary-25-10-2028`, passed the bench tool tests that read the real `/proc/cpuinfo`'s x86-64-v3 flags on
     every push before sweep 2.
   - Bench ledger run 46100372661 (`tests/Darkraise.Benchmarks/results.jsonl` line 4): `vector256: true` on
     `secondary-25-10-2028`, for a NativeAOT build at x86-64-v3. This is the only host-level proof on record.
   - For `primary`, no recorded run id was found on 2026-11-30: the jobs API names the queue-mode runners
     (`ghr-darkraise-framework-*`), not the host.

   A11 confirms whichever host takes the end-of-epic push. The other host is confirmed by the first later push that
   lands on it.
2. **The 67 checks pass at 256 bits under NativeAOT on linux-x64.** No v3 build has run on linux-x64 yet, and the
   hosted win-x64 v3 leg has never run either.
3. **A second publish into the same `obj` picks up the new instruction set.**

Parts 2 and 3 are unverified, and the plan's first task verifies them (A13). The dev host (`dev-linux`, AMD Ryzen 9
8945HX) lists `avx2`, `bmi2`, `fma` and `movbe` in `/proc/cpuinfo` (read 2026-11-30).

## Review rulings

Fable, spec review round 1 (`.dforge/spec-review-2026-11-30-register-sweep-3-design-1-report.md`):

- Decisions 1-6 are carried out. Gate 4's invalid-attempt refusal, `take`'s harness-error message and the handler
  catching every `Exception` are accepted as consistent with them.
- Acceptance: A5 names the target and the line number; a local v3 run is added (A13).
- Riskiest assumption kept, with the v3 build itself added as parts 2 and 3.
- aot-matrix #12 goes to `verify` with A11 owed, not closed. Fuzz #10 and #11 close.
- Gate 10's command is unchanged; gate 5 catches a red v3 step.
- No change to the `linux` job's timeout: the default publish took 46 s on the dev host, so the second costs one to
  two minutes.
- `GITHUB_RUN_ATTEMPT` is read independently of `GITHUB_RUN_ID`, and a local run's null attempt follows from that.
- A report with no `harnessError` key reads as null.
- `AotWorkflowTests`' `portable-tests.yml` row rises to 2 legs.
- The failure of a host without the flags is the binary refusing to start, not `--expect`.
- "`run_steps` clears both lists" is dropped: `new_report` creates them empty.
- U4 also amends fuzz spec A15 and §3.5's null-ledger clause.
- The pinned tests the design changes are named in U1 and U3.

## Critic findings

Folded into Fable's round 1: 0 Blocker, 0 High, 6 Medium, 3 Nit, all taken into the design.

- [Medium] No proof of the v3 build before the owner's push: A13 and riskiest assumption parts 2 and 3.
- [Medium] aot-matrix #12 closed before A11: it moves to `verify` (U4, A12).
- [Medium] The handler nulled a ledger line that survives a late error today: Decision 7, U2, A7.
- [Medium] No way to download a second attempt's artifact: Decision 8, U1, A14.
- [Medium] Findings in a harness-error report are outside the ledger: the fuzz README says to act on them (U4).
- [Medium] U3's failure path had the wrong mechanism and no remedy: U3's last paragraph.
- [Nit] The handler's own write failure hid the original error: U2, A8.
- [Nit] The line number belongs in `ledger_lines`: U1.
- [Nit] `take`'s success line and gate 4's "not counted" line name the attempt: U1, A2.
