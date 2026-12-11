# CI for scenes and ratchet — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic M1 #6 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirement R7: "The fixed scenes and the ratchet run in CI and report the counters in the job summary." Roadmap:
`docs/dforge/roadmaps/framework-improvement.md`. Register: `docs/dforge/registers/2026-12-11-ci-scenes-ratchet.md`.
The scenes, their runner and the `scenes=true` dispatch are the frame-counters epic's
(`docs/dforge/specs/2026-12-09-frame-counters-fixed-scenes-design.md`); the budgets and `tools/scenes/budget.py` are
the performance-budgets epic's (`docs/dforge/specs/2026-12-10-performance-budgets-design.md`); the ratchet test is
the native-reference ratchet epic's (`docs/dforge/specs/2026-12-10-native-reference-ratchet-design.md`).

## Decisions

Each line is a question asked on 2026-12-11 and the owner's answer, quoted.

- Process: architectural, depth standard (the owner asked for a spec; `ci.yml` is shared by every programme). No
  fast mode was offered, since the request was for a spec.
- The finished performance-budgets branch before this epic's branch is cut: "Merge into local master
  (Recommended)" — merged as `36d500423`, not pushed; this branch, `auto/ci-scenes-ratchet`, is cut from it.
- When the fixed scenes run in CI: "Push: report; dispatch: enforce (Recommended)" — every `feat/**` push also runs
  the scenes job and writes its job summary, and a median over its ceiling is only reported there; the `scenes=true`
  dispatch checks the budgets and fails on a median over its ceiling. R8's gate (M1 #7) uses that dispatch.
- A scenes job on a push that fails for another reason (the NativeAOT publish, a scene's own checks, the window):
  "Fail the push run (Recommended)" — only the budget verdict is report-only on a push.
- How the ratchet's counts reach the job summary: "ci-summary.py reads the TRX (Recommended)" — `tools/ci-summary.py`
  finds the ratchet test's printed totals in the core suite's TRX report and adds a native-references table.

- At the spec review: when to push and dispatch: "At the end only (Recommended)" — no early CI run; after the last
  task the branch is pushed as `feat/ci-scenes-ratchet` (`ALLOW_PUSH=1`, `feat/**` only) and `scenes=true` is
  dispatched once, for A12 and A13; where the run executes: "Work in place (Recommended)"; the spec: "Approve and
  run unattended".

Early CI: none

Worktree: in-place

Finish: keep

The finish follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch, no merge and no push
unless told); the end-of-plan push above is the owner's consent for this branch.

This supersedes the frame-counters epic's decision 5 as far as it said "Nothing runs it on a push": that epic left
the job summary, a schedule and running per epic to this one.

## 1. Goal

Every `feat/**` push run shows, in its job summaries, the fixed scenes' counters with their budget verdict and the
native-reference counts against their baseline; a `scenes=true` dispatch fails when a median is over its ceiling.

No gate is added to `docs/dforge/gates.md`. Gate 5 (`Push run green`, `tools/ci-wait.sh --event push`) already
requires every job of the push run, so from this epic's merge it also requires the scenes job's publish and its
scenes' own checks, for every programme that pushes `feat/**`; gate 5's `Why` text is R8's to update.

## 2. Scope

In scope:

- `ci.yml`'s `scenes` job: it also runs on a push; a `Scene budgets` step; a `Scenes summary` step.
- `tools/scenes/summary.py`, new: the scenes job summary.
- `tools/scenes/budget.py`: its judging moves into a function the summary calls; `check`'s output and exit codes
  are unchanged.
- `tools/ci-summary.py`: a native-references section for any suite whose TRX holds the ratchet test.
- Tests in `tools/tests` (`test_scenes.py`, `test_ci_summary.py`, a new `test_scenes_summary.py`), with the two
  frame-counters acceptance tests that pin "dispatch only" rewritten (§3.5).
- `ci.yml`'s header comment, the runner's README (`tests/Darkraise.Win32UI.Scenes/README.md`) and `CLAUDE.md`'s CI
  section.

Out of scope:

- `docs/dforge/gates.md` and any gate (R8, M1 #7).
- `publish.yml` and `portable-tests.yml`: master, tags and the portable jobs run no scenes. `portable-tests.yml`
  changes nothing: the native-references section comes from `ci-summary.py`, which its Summary steps already call.
- A schedule: the owner chose per push.
- Any change to the ratchet test, its baseline, the scenes, the runner or `budgets.json`.
- Captures on Windows (R62, M1 #8).

## 3. Design

### 3.1 The scenes job

The job's condition becomes `github.event_name == 'push' || (github.event_name == 'workflow_dispatch' &&
inputs.scenes)`: a push to `feat/**` runs it beside the other push jobs, and a dispatch runs it only with
`scenes=true`, still alone (the `Refuse combined inputs` step stays). Its steps, in order:

1. `Refuse combined inputs`, checkout, `Validate the scenes arguments`, `setup-dotnet`: unchanged. On a push every
   `inputs.*` is null: the first step's condition is false, and the second gets an empty `SCENES_ARGS`, which its
   pattern accepts.
2. `Fixed scenes`: unchanged, `tools/scenes.sh $SCENES_ARGS --out "$RUNNER_TEMP/scenes"`. It has no
   `continue-on-error`: a failed publish, a scene that fails its own checks or a window that does not open fails the
   job on a push as on a dispatch.
3. `Scene budgets`, new, exactly:

   ```yaml
      # Exit 1 is the verdict "over a ceiling": a push reports it, a dispatch fails on it. Any other failure
      # (a refusal, a missing tool) fails the job on both.
      - name: Scene budgets
        if: ${{ inputs.scenes_args == '' }}
        shell: bash
        run: |
          code=0
          python tools/scenes/budget.py check "$RUNNER_TEMP/scenes/scenes.json" || code=$?
          if [ "$code" -eq 1 ] && [ "$GITHUB_EVENT_NAME" != workflow_dispatch ]; then
            echo "::warning::scene budgets: a median is over its ceiling (reported only on a push)"
            exit 0
          fi
          exit "$code"
   ```

   Its implicit `success()` skips it after a failed `Fixed scenes`, and the `if:` skips it on a dispatch with
   `scenes_args` (a partial run cannot be judged). On a push only the check's exit 1, the budget verdict, passes;
   a refusal (2) or a missing `python` (127) fails the job, as the owner ruled for any failure other than the
   verdict. On a dispatch every non-zero code fails it. The step calls `python`, as the Windows job's steps do
   (`Data runs agree`, `Summary`), and not `tools/scenes.sh --budget`, which requires `python3` on the path;
   whether a hosted Windows image has `python3` was not checked.
4. The `scenes-report` upload: unchanged (`if: always()`), so a push run's report can be kept with
   `tools/scenes.sh --keep --from` like a dispatch's.
5. `Scenes summary`, new, exactly:

   ```yaml
      - name: Scenes summary
        if: always()
        continue-on-error: true
        shell: bash
        run: |
          mode=()
          if [ "$GITHUB_EVENT_NAME" != workflow_dispatch ]; then mode=(--report-only); fi
          python tools/scenes/summary.py "$RUNNER_TEMP/scenes/scenes.json" "${mode[@]}"
   ```

6. `Shut down the build server`: unchanged.

The step comment above `Refuse combined inputs` is reworded to say that a dispatch runs the scenes alone, and that
a push runs them in their own job beside the others, whose budget verdict is reported only.

No step and no script reads `Scene budgets`' outcome or conclusion on a push: there the step concludes `success`
over a ceiling too, the job is green, `tools/ci-wait.sh --event push` exits 0 and prints nothing about it, and the
verdict is in the warning annotation, the `Scenes summary` log and the job summary only. On a dispatch,
`tools/ci-dispatch.sh --expect-step "Scene budgets"` requires the step's conclusion `success`, which a failed or
skipped step is not.

### 3.2 `tools/scenes/summary.py`

```
python tools/scenes/summary.py <report.json> [--budgets FILE] [--report-only]
```

It writes one Markdown text to standard output and, when `GITHUB_STEP_SUMMARY` names a file, appends the same text
to it, as `ci-summary.py` does (a session reads a job summary through the step's log). The text it composes is ASCII
apart from what it copies from the report, and standard output is reconfigured to UTF-8
(`sys.stdout.reconfigure(encoding="utf-8", errors="replace")`), since a Windows runner's piped output otherwise uses
the ANSI code page. `--budgets` defaults to
`tests/Darkraise.Win32UI.Scenes/budgets.json` under the repository root, as for `budget.py check`.

The text, for a report it can read:

```
### Fixed scenes

commit `<commit>`, machine `<machine>`, build `<build>`, processor `<processor>`, <processorCount> processors, `<windows>`, software render <softwareRender>, scale <scale>

| Scene | Frames | Layout | Record | Paint | Present | Frame | Action |
|---|---|---|---|---|---|---|---|
| cards-50 | 200 | 112.669 (106.929 to 116.482) | ... |

### Scene budgets

<the lines budget.py check prints, in a fenced block>
```

- A header field the report does not hold reads `unknown`.
- One row per scene of the report, in the report's order. Each counter cell is the median, then the 10th and 90th
  percentile in parentheses (`<median> (<p10> to <p90>)`), in milliseconds with three decimals; `Frames` is the
  scene's `frames`. A counter that is not an object of three numbers reads `unknown`. A scene with `failed: true` has
  its error in the `Layout` cell (`failed: <error>`) and empty cells after it; a `|` in the error is written `\|`
  and a line break as a space, so the row stays one row.
- The budget block holds exactly the lines `budget.py check` prints for the same report and budgets file. When
  `check` refuses the report, the block is replaced by one line, `not judged: <the refusal reason>`; any other
  exception from the judging gives `not judged: <type>: <message>`, as `budget.py`'s `main` does.
- With `--report-only`, a last line follows whatever the `### Scene budgets` heading holds (the block or the
  `not judged` line): `report only: a push run does not enforce the ceilings`. Without it, nothing follows.

When the report file is missing, unreadable, not a JSON object or a JSON object without a `scenes` list, the text is
`### Fixed scenes`, a blank line and `no report: <reason>` (the runner did not get as far as writing it), with no
`### Scene budgets` heading and no report-only line. Nothing the report holds makes the script print a traceback.

Exit 0 in every case above, whatever the verdict; 2 for bad usage only. It never decides the job's result.

### 3.3 `tools/scenes/budget.py`

`check`'s judging moves into a function, `judge(report_path, budgets_path)`, that returns the output lines and the
exit code, or raises `Refused`; `check` prints the lines and returns the code. Every line, code and refusal stays as
the performance-budgets spec §3.2 defines it, so `test_scenes.py`'s budget tests and that epic's acceptance tests
pass without edits. `summary.py` imports the module, as `budget.py` imports `keep.py`.

### 3.4 The native-references section of `tools/ci-summary.py`

The ratchet test is `Darkraise.Tests.Portability.Win32UINativeReferenceTests.Win32UI_native_references_match_the_baseline`.
It prints `constant: <n>`, `direct2d: <n>`, `pinvoke: <n>`, `type: <n>`, `files: <n>` and `elapsed: <s> s`, and the
TRX report of the core suite holds them in the result's `Output/StdOut` (§Riskiest assumption). Each line of that
output is matched against `^\s*(constant|direct2d|pinvoke|type|files): (\d+)\s*$`.

When a suite given with `--suite` holds a result of that test, `render` adds, after the suite sections and before
the queue line:

```
#### <suite>: native references

| Category | Baseline | Measured |
|---|---|---|
| constant | <n> | <n> |
| direct2d | <n> | <n> |
| pinvoke | <n> | <n> |
| type | <n> | <n> |
| files | <n> | <n> |

<verdict>
```

- **Baseline:** the committed `tests/Darkraise.Tests/Portability/win32ui-native-references.json`, found from the
  script's own location, or the file `DARKRAISE_NATIVE_REFERENCE_BASELINE` names (for the script's tests, as
  `DARKRAISE_SCENES_BUDGETS` is for `tools/scenes.sh`): each category's sum over `files`, and the number of entries of `files`. When it cannot be
  read, or it is not `schemaVersion` 1 with a `files` object, the Baseline column is empty and a line
  `baseline unreadable: <reason>` follows the table.
- **Measured:** each `<name>: <n>` line of the result's standard output; a category or `files` the output does not
  hold reads `not printed`.
- **Verdict:** `matches the baseline` when the result passed; `differs from the baseline` when it failed, followed
  by the failure message's lines (the differences, `unresolved:` lines and the measured file's path) in a fenced
  block: at most 20 of them, and when there are more, a 21st line `... <n> more` inside the block;
  `not run (<outcome>)` for any other outcome.
- When a suite holds several results of the test (several TRX files), the section reads the first in file order;
  no job writes two.

A suite without the test gets no section. `--same-counts` is unchanged. The script still exits 0 whatever the
section holds. Its standard output is reconfigured to UTF-8 as in §3.2, in place of today's `errors="replace"` on the
console's own encoding.

Every job whose Summary step calls `ci-summary.py` on the core suite (the Linux and macOS portable jobs, the Windows
dispatch, `publish.yml` through `portable-tests.yml`) shows the section; no workflow changes for it.

### 3.5 Tests and the earlier epics' tests

- `tools/tests/test_scenes_summary.py`, new: §3.2 on fabricated reports (whole, partial, with a failed scene, JIT,
  over a ceiling, missing, not JSON), with a budgets file in a temporary directory, the `GITHUB_STEP_SUMMARY` append
  and `--report-only`.
- `tools/tests/test_ci_summary.py`: §3.4 on new TRX fixtures under `tools/tests/fixtures/trx`, one passed and one
  failed result of the ratchet test with its `StdOut`; the passed one is cut from the TRX the dev host wrote on
  2026-12-11 (§Riskiest assumption). Baseline files sit in a temporary directory named through
  `DARKRAISE_NATIVE_REFERENCE_BASELINE`; the one test that reads the committed baseline computes the expected column
  from that file (each category's sum, the entry count) and holds no literal total, so lowering the ratchet's
  baseline fails no tool test.
- `tools/tests/test_scenes.py`, `ScenesWorkflowTests`: the job condition of §3.1 (`SCENES_IF`), the two new steps,
  their order and conditions, and the `Scene budgets` script run with a stub `python` on the path for each event and
  exit code of A3. The workflow-condition evaluator reads an unset input as `None`, so the push case passes
  `scenes_args=""`, as GitHub's comparison of a null input with `''` is true. Three of its tests pin today's job and
  change: `test_job_runs_alone_on_windows` (the condition is false on a push) takes the new condition;
  `test_arguments_reach_the_script_through_the_environment` (every line naming `inputs.scenes_args` is the
  `SCENES_ARGS:` line) is narrowed to "no `run:` text names it", allowing the one `if:` line of `Scene budgets`;
  `test_nothing_runs_it_on_a_push` is renamed to what it still checks, and its loop over other jobs also looks for
  `tools/scenes/budget.py` and `tools/scenes/summary.py`.
- `tools/tests/test_frame_counters_fixed_scenes_acceptance.py`: `test_a16_the_job_runs_only_when_scenes_is_set`
  and `test_a16_no_job_triggered_by_a_push_runs_the_script` pin "dispatch only", which the owner's decision
  replaces. They are rewritten to the new rule (a push and a `scenes=true` dispatch run it, no other dispatch does,
  and no job but `scenes` runs the script); no other test of that file, and no test of the performance-budgets
  epic, changes.

### 3.6 Documents

- `ci.yml`'s header comment: pushes to `feat/**` also run the fixed scenes on `windows-latest`, reporting their
  budget verdict.
- The runner's README gains `## In CI`: what a push run and a `scenes=true` dispatch do, the two steps, where the
  summary is, that a push's verdict is reported only (the paragraph of §3.1 on outcome and conclusion), that the
  dispatch is what a gate runs
  (`tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true`), and that a push
  run whose scenes job failed for a reason outside the change is rerun with `gh run rerun <run id> --failed`, after
  which `tools/ci-wait.sh --event push` reads the new attempt.
- `CLAUDE.md`'s CI section: its first sentence says pushes to `feat/**` run the portable suite on `ubuntu-24.04`
  and the fixed scenes on `windows-latest`, so gate 5 covers the scenes job for every programme; the `scenes=true`
  sentence names the `Scene budgets` step; the ratchet paragraph says its counts appear in the job summary.

## Acceptance

A1. [test, high] `ci.yml`'s `scenes` job runs on a push and on a `workflow_dispatch` with `scenes` set, and on no other dispatch (`windows`, `macos`, `aot`, `corpus`, `bench`, `fuzz` or `references` without `scenes`); it is the only job of any workflow that runs `tools/scenes.sh`, `tools/scenes/budget.py` or `tools/scenes/summary.py`, and `publish.yml` and `portable-tests.yml` name none of them.
A2. [test, high] The job's steps run in the order of §3.1, the two new steps as §3.1 gives them; `Scene budgets` runs `python tools/scenes/budget.py check` on `$RUNNER_TEMP/scenes/scenes.json`, implicitly only after a successful `Fixed scenes`, and is skipped, not passed, when `scenes_args` is set; `Scenes summary` runs `python tools/scenes/summary.py` on the same file with `if: always()` and `continue-on-error: true`, passing `--report-only` exactly when the event is not `workflow_dispatch`.
A3. [test, neg, high] `Scene budgets` has no `continue-on-error`; its script exits 0 for the check's exit 1 only when `GITHUB_EVENT_NAME` is not `workflow_dispatch`, printing a `::warning::` line, and exits with the check's code in every other case (0, 2 and 127 on a push; 0, 1 and 2 on a dispatch); `Fixed scenes` has no `continue-on-error`, so a runner or publish failure fails the job on a push as on a dispatch.
A4. [test, high] `summary.py` on a whole default NativeAOT report prints the header line (with `software render` and `scale`), one table row per scene with each of layout, record, paint, present, frame and action as `<median> (<p10> to <p90>)` in three decimals, then a fenced block equal to `budget.py check`'s output for the same report and budgets file; it appends the same text to the file `GITHUB_STEP_SUMMARY` names, writes standard output as UTF-8, and exits 0.
A5. [test, neg, high] `summary.py` exits 0, with no traceback, on a report over a ceiling (its block ends `budget: over <n>`); on a report `check` refuses (`not judged: <reason>`: a partial run, a JIT run, a failed scene, whose row shows `failed: <error>` with a `|` in the error escaped and a line break made a space); on a header field the report lacks (`unknown`) and a counter that is not three numbers (`unknown` cell); and on a missing file, a non-JSON file or a JSON object without a `scenes` list (`no report: <reason>`, no budget heading); it exits 2 only for bad usage.
A6. [test, high] With `--report-only` the text ends with `report only: a push run does not enforce the ceilings` after the budget block or the `not judged` line, and the `no report` text has no such line; without the option, the line is absent.
A7. [test, neg, high] `budget.py check` prints the same lines and exits with the same codes as before for every case of the performance-budgets spec: `test_scenes.py`'s budget tests and `test_performance_budgets_acceptance.py` pass with no edit.
A8. [test, high] `ci-summary.py --suite` on a suite whose TRX holds a passed result of the ratchet test adds `#### <suite>: native references` with Baseline from the committed baseline file and Measured from the result's standard output for `constant`, `direct2d`, `pinvoke`, `type` and `files`, then `matches the baseline`; the test that reads the committed baseline computes the expected column from that file (each category's sum, the entry count) and holds no literal total.
A9. [test, neg, high] A failed ratchet result shows `differs from the baseline` and at most 20 lines of its failure message, with `... <n> more` past that; a suite with two results of the test reads the first; a value the output lacks reads `not printed`; a skipped result reads `not run (<outcome>)`; an unreadable baseline gives `baseline unreadable: <reason>`; a suite without the test gets no section; in every case the script exits 0 and the results table and failure lists are as before.
A10. [test, neg, high] `ci-summary.py --same-counts` prints and exits exactly as before.
A11. [test, high] The two frame-counters tests named in §3.5 hold the new rule, and no other test of `test_frame_counters_fixed_scenes_acceptance.py` or of the performance-budgets epic is edited.
A12. [demo, high] With the branch pushed as `feat/ci-scenes-ratchet` (the local branch `auto/ci-scenes-ratchet` matches no trigger), the push run's `scenes` job succeeds and its `Scenes summary` log holds the counters table and the budget block followed by the report-only line, and the Linux portable job's `Summary` log holds `#### core: native references` with Measured equal to Baseline (today 736, 138, 530, 155 and 111) and `matches the baseline`.
A13. [demo, high] `CI_DISPATCH_BRANCH=feat/ci-scenes-ratchet tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true` exits 0, and its `Scenes summary` log holds a budget block ending `budget: within` or `budget: within (fallback)` and no report-only line; a run over a ceiling on unchanged code is dispatched again once, and a second run over a ceiling stops the demo and goes to the owner.
A14. [demo, high] `ci.yml`'s header comment, the runner's README `## In CI` section and `CLAUDE.md`'s CI section say what §3.6 lists.

## Riskiest assumption

That a scenes job on every `feat/**` push is reliable enough on hosted `windows-latest` runners that it does not
redden other programmes' push runs for reasons outside their changes (a desktop that cannot open the window, a
NativeAOT publish that fails on the image).

Evidence: all ten hosted runs kept in `tests/Darkraise.Win32UI.Scenes/results.jsonl` (lines 1 to 10, 2026-12-09 and
2026-12-10, three AMD processor models) are whole default NativeAOT runs with no failed scene, and the last of them
(run 48538369562) took 5 minutes 10 seconds from start to end (`gh run view`, 2026-12-11). The reading of the ratchet
totals from the TRX report was checked on 2026-12-11: the core test executable run with
`--filter-class Darkraise.Tests.Portability.Win32UINativeReferenceTests --report-trx` on the dev host wrote a TRX
whose result for the ratchet test holds `<Output><StdOut>constant: 736 … files: 111 …</StdOut>`, through the same
Microsoft Testing Platform TRX extension the CI jobs use. That `python` runs on the Windows runners is shown by the
Windows job's `Summary` step (`python tools/ci-summary.py`).

Not verified: ten runs are a small sample of the hosted Windows images, and none ran beside other jobs of a push run.
A push run whose scenes job fails for a reason outside the change is rerun; if that recurs, the remedy is the
owner's (the push decision above).

## Review rulings

Fable, spec review round 1 (2026-12-11; `.dforge/spec-review-2026-12-11-ci-scenes-ratchet-design-1-report.md`), 13 rulings, all applied:

- R1 R7 is met: the scenes' counters in the `scenes` job's summary, the ratchet's counts in the Linux job's summary.
- R2 The job condition on a push holds as written (null inputs, the validation pattern accepts an empty value).
- R3 `Scene budgets` lets only the check's exit 1 pass on a push; a refusal or a missing `python` fails the job.
- R4 `continue-on-error` with an expression would work, but R3 removes the need for it.
- R5 The two new steps are given as literal YAML, with no step ids.
- R6 §3.1 and the README say that nothing reads `Scene budgets`' outcome on a push.
- R7 Windows paths and `python` hold; standard output is UTF-8.
- R8 Three pinned tests of `test_scenes.py` are named in §3.5.
- R9 A8 holds no literal baseline totals; today's totals move to A12.
- R10 §1 says gate 5 now covers the scenes job for every programme; the README names the rerun command.
- R11 `summary.py`'s report-only line, wrong-shaped reports and table escaping are defined.
- R12 `summary.py` treats any judging exception as `not judged: <type>: <message>`.
- R13 Superseding the frame-counters decision 5 and rewriting its two A16 tests holds; its other six A16 tests stand.

## Critic findings

Folded into Fable's round 1: 0 Blocker, 0 High, 5 Medium, 6 Nit, all applied.

- [Medium] `continue-on-error` swallowed every failure of `Scene budgets` on a push — §3.1 step 3, A3 (R3).
- [Medium] The step condition was prose that a pinned test forbade — literal YAML, §3.5 names the tests (R5, R8).
- [Medium] A8 pinned the baseline's totals in a tool test — the expected column is computed (R9).
- [Medium] "Nothing here adds a merge gate" hid that gate 5 now covers the scenes job — §1, §3.6 (R10).
- [Medium] Non-ASCII text in a Windows step log (inference) — ASCII cells and UTF-8 output (R7).
- [Nit] §3.2 and A6 disagreed on the report-only line; wrong-shaped reports undefined — §3.2, A5, A6 (R11).
- [Nit] A12 named a branch that matches no trigger — pushed as `feat/ci-scenes-ratchet`, A13 names `CI_DISPATCH_BRANCH`.
- [Nit] A13's second over-ceiling run was undefined — it goes to the owner.
- [Nit] The header omitted `softwareRender` and `scale` — added.
- [Nit] The ratchet fixture's origin and line pattern — the fixture is cut from the captured TRX; §3.4 gives the pattern.
- [Nit] Two behaviours had no statement — `unknown` in A5; several results: the first is read, in A9.
