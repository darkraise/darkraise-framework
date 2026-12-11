# Windows captures in CI — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

Epic M1 #8 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirement R62: "A `ci.yml` dispatch input captures named demo pages on a Windows runner in dark and light and
uploads the PNGs, so a visual change made on the Linux host is looked at before it is reported done." Roadmap:
`docs/dforge/roadmaps/framework-improvement.md`. Register: `docs/dforge/registers/2026-12-11-windows-captures-ci.md`.
The capture harness (`samples/Darkraise.Win32UIDemo/CaptureHarness.cs`, the showcase's
`ShowcaseCaptureHarness.cs`) and `tools/capture.sh` exist and are not changed except where §3.5 says.

## Decisions

Each line is a question asked on 2026-12-11 and the owner's answer, quoted.

- The finished programme-gates branch before this epic's branch is cut: "Claude merges locally (Recommended)" —
  merged into local master as `898419eb0`, not pushed; this branch, `auto/windows-captures-ci`, is cut from it.
- Process: "Full dforge flow (Recommended)" — architectural, depth standard (`interface`: the `ci.yml` dispatch
  inputs and `tools/ci-dispatch.sh` are used by every programme's sessions).
- What the captures dispatch input accepts: "Pages plus a few options (Recommended)" — `captures=<page labels or
  indexes, comma-separated>`, always dark and light; a second input `captures_args` takes a validated subset of
  `tools/capture.sh`'s options (`--preset`, `--density`, `--state`, `--size`). The showcase travels as
  `captures=--showcase` rather than as an option, because the job starts only on a non-empty `captures` (§3.1).
- Whether a captures dispatch may share a run with other inputs: "With windows/macos/aot only (Recommended)" —
  `captures` may share a run with the Windows, macOS and AOT suites; scenes, bench, fuzz and references keep running
  alone, and their refusal lists gain `captures`.
- How a session on the Linux host gets the PNGs back: "tools/ci-capture.sh wrapper (Recommended)" — a new script
  dispatches `captures` on the pushed branch through `tools/ci-dispatch.sh` (which learns to report its run id),
  waits, downloads the `captures` artifact with `gh run download` and prints each PNG path as `capture.sh` does.

- At the spec review: mid-epic capture pushes against "CI runs once per epic, pushed at its end": "Allow, not the
  gate run (Recommended)" — a `feat/**` push made to capture is allowed mid-epic; its push run is not the epic's gate
  run and is cancelled by the next push (§3.7). When the plan may push and dispatch: "After the first task
  (Recommended)" — task 1 builds the job, pushes `feat/windows-captures-ci` (`ALLOW_PUSH=1`) and dispatches captures
  for one page and for `--showcase`. Where the run executes: "Work in place (Recommended)". The spec: "Approve and run
  unattended".

Early CI: first — consented 2026-12-11

Worktree: in-place

Finish: keep

The finish follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch, no merge and no push
unless told); the early push above is the owner's consent for `feat/windows-captures-ci`, which A14 and A16 use too.

## 1. Goal

From the Linux host, `tools/ci-capture.sh "<Page>"` on a pushed `feat/**` branch returns local PNGs of that demo page
in dark and light, rendered on `windows-latest`, so the standing rule "a visual change is looked at before it is
reported done" can be met without a Windows machine. Exit 0 means every page asked for has a PNG from this run.

## 2. Scope

In scope:

- `.github/workflows/ci.yml`: the inputs `captures` and `captures_args`, the job `captures`, the concurrency group,
  the refusal steps of `bench`, `fuzz` and `scenes`, the `portable` job's condition, the header comment.
- `tools/ci-dispatch.sh`: `CI_DISPATCH_RUN_FILE`.
- `tools/ci-capture.sh` (new).
- `tools/capture.sh`: refuse off Windows before building.
- Tests: `tools/tests/test_workflows.py`, `tools/tests/test_ci_wait.py`, `tools/tests/test_ci_capture.py` (new),
  `tools/tests/fixtures/fake-gh/gh` (gains `run download`), and the three files that pin or evaluate the conditions
  this change edits: `tools/tests/test_scenes.py`, `tools/tests/test_fuzz_harness_acceptance.py`,
  `tools/tests/test_aot_matrix_acceptance.py`.
- Documents: `CLAUDE.md` (Build Commands, CI, the visual-change standing rule), `CHANGELOG.md`,
  `.claude/skills/demo-entry/SKILL.md`.

Out of scope: any C# change (the harnesses already render offscreen through `Window.CaptureClient`, a CPU DC render
target); a capture on a push; comparing captures against stored goldens; `publish.yml` and `portable-tests.yml`;
`docs/dforge/gates.md` (no gate is added: R62 is a tool, not a merge gate).

## 3. Design

### 3.1 The inputs

```yaml
      captures:
        description: Capture these demo pages (labels or indexes, comma-separated; or --showcase) in dark and light on windows-latest.
        type: string
        default: ''
      captures_args:
        description: Capture options (--preset, --density, --state, --size); empty for the defaults.
        type: string
        default: ''
```

`captures` holds either page labels or indexes separated by commas, or the single value `--showcase` (every Win32UI
Showcase window). An empty `captures` runs no capture: the harness reads an empty page list as every page, so the job
never starts without one. Every real page label is ASCII with spaces, `&` and `:` at most, and none holds a comma or
starts with `-` (checked by the spec review against the demo's registrations).

`captures_args` is a space-separated list of these options, each at most once, in any order:

| Option | Value |
|---|---|
| `--preset` | `default` or `flat`, comma-separated |
| `--density` | `compact`, `comfortable` or `spacious`, comma-separated |
| `--state` | names of `[A-Za-z0-9][A-Za-z0-9_.-]*`, comma-separated |
| `--size` | `<width>x<height>`, each 1 to 4 digits |

`--mode` is not accepted: the job always passes `--mode dark,light`. With `captures=--showcase`, `captures_args` must
be empty.

These rules, the page rules of §3.2 step 3 and the `--showcase` rule are one table of accepted and rejected values in
the tests, applied both to the workflow's validation step and to `tools/ci-capture.sh` (§3.4), so the two cannot drift.

### 3.2 The `captures` job

On `windows-latest`, `timeout-minutes: 60`, when `github.event_name == 'workflow_dispatch' && inputs.captures != ''`.
A push never runs it. Steps 1, 3, 5 and 7 declare `shell: bash` (the default shell on `windows-latest` is PowerShell),
in order:

1. **Refuse combined inputs** — fails with `::error::captures runs only beside windows, macos and aot: unset
   references, corpus, bench, fuzz and scenes` when any of `references`, `corpus`, `bench`, `fuzz` or `scenes` is set.
2. `actions/checkout@v4` with `lfs: false`.
3. **Validate the capture inputs** — both values reach the shell only through `env:` (`CAPTURES`, `CAPTURES_ARGS`,
   and `LC_ALL=C`, so the character ranges mean the same under Git Bash and in the Linux tests), never as interpolated
   script text. `CAPTURES` passes when it is exactly `--showcase` with an empty `CAPTURES_ARGS`, or when every
   comma-separated part, trimmed, is non-empty, does not start with `-`, and holds only printable ASCII characters
   (0x20 to 0x7E). `CAPTURES_ARGS` passes when it splits into option and value pairs of §3.1's table with no option
   repeated. A failure prints `::error::` naming the rejected part through `printf %q` (a part may hold a newline, which
   would start a second workflow command) and exits 1.
4. `actions/setup-dotnet@v4` with `dotnet-version: 10.0.x`.
5. **Captures** — `tools/capture.sh --mode dark,light $CAPTURES_ARGS --out "$RUNNER_TEMP/captures" "$CAPTURES"`
   for pages (`CAPTURES_ARGS` unquoted on purpose: the validated value splits into options; the pages stay one
   argument, which `capture.sh` passes on as the comma-separated list the harness splits), or
   `tools/capture.sh --showcase --out "$RUNNER_TEMP/captures"` for `--showcase`. Then, whatever `capture.sh` returned:
   - `capture.sh`'s logs, `.superpowers/run/capture-build.log` and `.superpowers/run/capture-run.log`, are copied into
     `$RUNNER_TEMP/captures` when they exist, so they come back with the artifact;
   - when `manifest.tsv` exists, a `## Captures` section is appended to `$GITHUB_STEP_SUMMARY`: one line per manifest
     row (for pages: preset, density, mode, index and label; for the showcase: target and mode), then each `ERROR:`
     row;
   - the step fails when `capture.sh` exited non-zero, when the manifest holds an `ERROR:` row, or, for pages, when a
     requested part has no manifest row (`ParsePages` drops a label or index that matches no page without a word):
     a numeric part matches the index column, any other part a label column that equals it or starts with it followed
     by ` [`, ignoring case. The failure names each such part.
6. `actions/upload-artifact@v4`, `if: always()`, name `captures`, path `${{ runner.temp }}/captures`,
   `retention-days: 30`, `if-no-files-found: warn`, `overwrite: true` (a re-run of the job uploads the name again).
7. **Shut down the build server** — `if: always()`, `dotnet build-server shutdown || true`.

### 3.3 The rest of `ci.yml`

- The concurrency group gains `${{ inputs.captures }}` and `${{ inputs.captures_args }}`, so two captures dispatches of
  one branch with different pages do not cancel each other.
- The refusal conditions and messages of `bench`, `fuzz` and `scenes` gain `inputs.captures != ''` and the word
  `captures`. The `references` job has no refusal step and keeps none: in a run with `references` and `captures`, the
  captures job's own refusal step turns the run red while the references job still runs.
- `portable`'s condition becomes, in full:
  `github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '' && !inputs.scenes && (inputs.captures == '' || inputs.windows || inputs.macos || inputs.aot))`.
  A dispatch whose only run input is `captures` skips the portable suite, as the references, bench, fuzz and scenes
  dispatches do; otherwise `tools/ci-dispatch.sh`, which waits for the whole run, would hold the PNGs back for the
  length of that suite. The push run stays the gate.
- The header comment names the captures dispatch.

### 3.4 `tools/ci-dispatch.sh` and `tools/ci-capture.sh`

`tools/ci-dispatch.sh`: when `CI_DISPATCH_RUN_FILE` is set and non-empty, the script writes the dispatched run's id
and a newline to that file as soon as the id is chosen, before it waits. Unset, nothing it prints or returns changes.

`tools/ci-capture.sh`:

```
tools/ci-capture.sh [--preset P] [--density D] [--state S] [--size WxH] [--out DIR] <page label|index>...
tools/ci-capture.sh [--out DIR] --showcase
```

1. Usage and values are checked before anything else, and every refusal exits 2 without calling `gh` or `git push`:
   no page and no `--showcase`; `--showcase` beside a page or a capture option; an unknown option or an option without
   a value; a page that contains a comma (the harness splits the list on commas; use its index instead); and
   everything the workflow's validation step refuses (§3.1, §3.2 step 3). An `--out` directory that exists and is not
   empty is refused too, so an earlier call's pictures can never be read as this call's. The default output directory
   is `.superpowers/run/ci-capture-<YYYYmmdd-HHMMSS>` under the checkout (`tools/lib.sh`'s `RUN_DIR`).
2. It deletes the run file `<out>/.ci-dispatch-run` if present, then runs `tools/ci-dispatch.sh
   captures=<pages joined by commas>` (`captures=--showcase` for the showcase), adding `captures_args=<the options,
   space-separated>` only when there are options, with `CI_DISPATCH_RUN_FILE=<out>/.ci-dispatch-run`.
   `CI_DISPATCH_BRANCH`, when set, reaches `ci-dispatch.sh` unchanged (a local `auto/*` branch pushed as `feat/*`
   needs it). `ci-dispatch.sh`'s own output is passed through before the listing. It never pushes: a HEAD that is not
   pushed gets `ci-dispatch.sh`'s refusal.
3. When `ci-dispatch.sh` exits without having written a run id, `ci-capture.sh` prints
   `no run was dispatched; if gh refused the dispatch, the branch's ci.yml may predate the captures input` and exits 2.
4. With a run id, it runs `gh run download <id> -n captures -D <out>` whatever the run's result.
5. It reads the downloaded `manifest.tsv` with every `\r` stripped (the harness writes it on Windows with
   `AppendLine`, so it is CRLF) and prints what `tools/capture.sh` prints: the `ERROR:` rows under `capture errors:`,
   then `captured N page(s):`, and for each row the same two lines `capture.sh` prints (the description line, then the
   file's path), the path being the PNG's absolute local path. With no manifest in the artifact (what a `capture.sh`
   timeout leaves), it prints `no manifest in the artifact` and the path of each PNG found. With a manifest of no good
   row it prints `capture.sh`'s `no page matched: <pages>` line.
6. Exit: 2 as in steps 1 and 3; otherwise 0 when `ci-dispatch.sh` exited 0 and the manifest lists at least one PNG
   that was downloaded, and 1 in every other case: a red or unfinished run (after printing what step 5 prints), or a
   green run with no artifact or no PNG (`no captures were downloaded from run <id>`). An unfinished run needs
   `ci-wait.sh`'s 600-second settle loop, so it is untested by design.

### 3.5 `tools/capture.sh`

Off Windows (`ON_WINDOWS` empty in `tools/lib.sh`), `capture.sh` exits 2 before building, printing
`tools/capture.sh runs the demo and needs Windows; from this host use tools/ci-capture.sh on a pushed feat/** branch`.
`-h` and `--help` still print the usage on any system. Today it builds the demo and then fails to run it.

### 3.6 Tests

- `tools/tests/test_workflows.py`, a new class `CapturesJobTests`: the inputs and their defaults; the job's
  condition, runner and timeout; the refusal step's condition; every value read only through `env:`; `shell: bash` on
  steps 1, 3, 5 and 7; the steps' order; the `--mode dark,light` argument; the artifact's name, `if: always()`,
  `overwrite: true` and path; the concurrency group; the three refusal lists; the `portable` condition.
- The validation step and the Captures step's checks (an `ERROR:` row, a requested part with no row, the summary
  written before the step fails) are run through bash from the workflow text, as `test_references_validation_step_runs`
  (`tools/tests/test_workflows.py:177-209`) and the fuzz job's input step test run theirs, against §3.1's table of
  accepted and rejected values and CRLF manifests.
- The tests that pin the changed strings are updated, not duplicated: `tools/tests/test_scenes.py` (the scenes refusal
  condition and message), `tools/tests/test_fuzz_harness_acceptance.py` (the concurrency group, the `portable`
  condition, the bench refusal) and the existing `test_workflows.py` tests. Every Python evaluation of a changed
  condition passes `captures=""` explicitly, because the evaluator reads an input it is not given as `None`, and
  `None != ''` is true where GitHub's empty default is not (`tools/tests/test_aot_matrix_acceptance.py:205-216`, `:413`).
- `tools/tests/test_ci_wait.py`: `CI_DISPATCH_RUN_FILE` holds the run id after a dispatch; unset, the output and the
  exit code are those of today's tests.
- `tools/tests/test_ci_capture.py` (new), on the `CiFixture` git origin and the fake `gh`, which gains
  `run download <id> -n <name> -D <dir>` (copying the files the scenario names for that run and artifact, or exiting 1
  with `no valid artifacts found to download` when it names none); its manifests are CRLF: the inputs the dispatch
  sends for pages, options and `--showcase`, with no `captures_args` when there are no options; §3.1's table, each
  refusal with no `gh` call logged; a non-empty `--out`; a stale run file deleted; `CI_DISPATCH_BRANCH` reaching the
  dispatch; an unpushed HEAD; a green run; a red run with and without an artifact; an artifact with no manifest; a
  manifest with an `ERROR:` row; the default output directory (the test removes what it made); `capture.sh` off
  Windows (skipped on Windows).

### 3.7 Documents

`CLAUDE.md`:

- Build Commands gains `tools/ci-capture.sh [--preset P] [--density D] [--state S] [--size WxH] [--out DIR]
  <page>... | --showcase  # from Linux: the captures dispatch on the pushed branch; downloads the dark and light PNGs
  and prints their paths`.
- The CI section names the `captures` and `captures_args` dispatch inputs, the `captures` job on `windows-latest`, what
  it may share a run with, that a captures-only dispatch skips the portable suite, and the `captures` artifact.
- The standing rule "A visual change is looked at before it is reported done" adds: on the Linux host,
  `tools/ci-capture.sh "<Page>"` on the pushed `feat/**` branch (`ALLOW_PUSH=1`).
- The rule "CI runs once per epic, pushed at its end" gains: a `feat/**` push made mid-epic to run a captures
  dispatch is allowed; its push run is not the epic's gate run, and the next push cancels it.

`CHANGELOG.md` records `tools/ci-capture.sh`, the captures dispatch and `capture.sh`'s refusal off Windows.
`.claude/skills/demo-entry/SKILL.md` names `tools/ci-capture.sh` beside `tools/capture.sh` for the Linux host.

## Acceptance

A1. [test, high] `ci.yml` declares the dispatch inputs `captures` and `captures_args`, both strings defaulting to
empty, and a job `captures` on `windows-latest` with a 60-minute timeout that runs only on a `workflow_dispatch` whose
`captures` is not empty, its script steps under `shell: bash`.
A2. [test, neg, high] A push never runs the `captures` job, and a dispatch with an empty `captures` skips it.
A3. [test, high] The job runs `tools/capture.sh --mode dark,light` with the validated options, `--out` under
`$RUNNER_TEMP` and the pages (or `tools/capture.sh --showcase`), and uploads that directory, PNGs, `manifest.tsv` and
`capture.sh`'s logs, as the artifact `captures` even when an earlier step failed.
A4. [test, neg, high] Neither input is interpolated into script text; the validation step refuses an empty page part,
a part starting with `-`, a non-printable or non-ASCII character, `--showcase` beside options, an option outside
§3.1's table, a repeated option and a malformed value, and accepts every form §3.1 allows.
A5. [test, high] A dispatch of `captures` with `windows`, `macos` or `aot` runs the captures job and those suites; with
`references`, `corpus`, `bench`, `fuzz` or `scenes` the run fails in a refusal step, and the refusal conditions of
`bench`, `fuzz` and `scenes` include `captures`.
A6. [test, high] A dispatch whose only run input is `captures` skips the `portable` job; one that also sets `windows`,
`macos` or `aot` runs it.
A7. [test, high] The concurrency group includes `captures` and `captures_args`.
A8. [test, high] The Captures step fails when `capture.sh` exits non-zero, when `manifest.tsv` holds an `ERROR:` row, or
when a requested page has no manifest row, naming that page; the job summary lists each captured row and each error.
A9. [test, high] With `CI_DISPATCH_RUN_FILE` set, `tools/ci-dispatch.sh` writes the dispatched run's id to that file
before waiting; unset, its output and exit codes are unchanged.
A10. [test, high] `tools/ci-capture.sh` dispatches `captures=<pages joined by commas>`, with `captures_args=<options>`
only when options are given (or `captures=--showcase`), downloads the run's `captures` artifact into the output
directory (default `.superpowers/run/ci-capture-<stamp>`), prints `captured N page(s):` with each row's line and
absolute local PNG path from a CRLF manifest, and exits 0 for a green run.
A11. [test, neg, high] `tools/ci-capture.sh` never pushes: an unpushed HEAD exits 2 with no dispatch, and every usage
error and every value the workflow's validation refuses exits 2 with no `gh` call.
A12. [test, high] For a red run `tools/ci-capture.sh` still downloads and prints what the artifact holds, `ERROR:` rows
included, and exits 1; an artifact with no manifest prints `no manifest in the artifact` and its PNG paths and exits
1; a run with no artifact or no PNG prints `no captures were downloaded from run <id>` and exits 1.
A13. [test, neg, high] Off Windows, `tools/capture.sh <page>` exits 2 before building and names
`tools/ci-capture.sh`; `--help` still prints the usage.
A14. [demo, high] On the pushed branch, `tools/ci-capture.sh --size 1400x900 Card "Margins & padding"` returns four PNGs
from `windows-latest`, each page in dark and light, that open and show those pages at 1400 by 900.
A15. [demo, high] `CLAUDE.md` lists `tools/ci-capture.sh` under Build Commands, names the captures inputs and job in its
CI section, and its visual-change rule names `tools/ci-capture.sh` for the Linux host; `CHANGELOG.md` and the
demo-entry skill name it too.
A16. [demo, high] On the pushed branch, `tools/ci-capture.sh --showcase` returns the showcase's PNGs (the launcher and
its four apps, dark and light) that open and show those windows.
A17. [test, neg, high] `tools/ci-capture.sh` refuses an `--out` directory that exists and is not empty, and deletes a
stale run file before it dispatches, so no earlier run's pictures are reported as this run's.

## Riskiest assumption

`tools/capture.sh` builds and runs the Win32UI demo and the showcase under Git Bash on a hosted `windows-latest` runner
and writes PNGs. Evidence for it: the hosted runner opens real Win32UI windows (the `scenes=true` dispatches of
`feat/performance-budgets` on 2026-12-10, runs 48530407244 to 48538369562, all green, checked 2026-12-11 with
`gh api .../runs/<id>/jobs`); the harness renders offscreen through a CPU DC render target, not the on-screen surface
(`samples/Darkraise.Win32UIDemo/CaptureHarness.cs:375-391`); and the Windows job already runs the repository's bash
scripts under Git Bash (`.github/workflows/ci.yml:97`, `tools/test.sh`). No capture has run on a hosted runner, so it
is unverified — the plan's first task verifies it, with a captures dispatch of one page and of `--showcase`. When that
check fails, or cannot run because no early CI run is allowed, the plan stops and returns to the spec: the scope rules
out a C# change, so a failure here has no fix inside this design.

## Review rulings

Fable's spec review, round 1, 2026-12-11 (22 rulings, critic folded in), each applied above:

- Decisions gloss vs §3.1 on `--showcase`: keep `captures=--showcase`; the gloss now says why.
- `references` has no refusal step: §3.3 says the captures job's own refusal turns such a run red.
- §3.4's exit codes can be met from `ci-dispatch.sh`'s and `ci-wait.sh`'s codes: mapping kept.
- An unfinished run needs `ci-wait.sh`'s 600-second loop: untested by design (§3.4 step 6).
- Every real page label passes §3.2's page rule: no change.
- Every real state name passes; the `--state` pattern now starts with a letter or digit.
- §3.2 step 5 against `capture.sh` and both manifest formats: correct, no change.
- `shell: bash` on steps 1, 3, 5 and 7, pinned by a test.
- `LC_ALL=C` in the validation step; a rejected part printed through `printf %q`.
- A requested page with no manifest row fails the Captures step, named.
- The `## Captures` summary is written whenever a manifest exists, before the step fails.
- `overwrite: true` on the upload.
- `portable`'s condition written in full.
- A6 ruled yes: a captures-only dispatch skips `portable`; its question removed.
- `test_scenes.py`, `test_fuzz_harness_acceptance.py` and `test_aot_matrix_acceptance.py` added to scope; every
  evaluation of a changed condition passes `captures=""`.
- The test precedent cited is `test_references_validation_step_runs` and the fuzz input step test.
- `ci-capture.sh` names its run file, deletes it before the dispatch, refuses a non-empty `--out`; the default directory
  is under `RUN_DIR` and its test removes what it made.
- The manifest is CRLF: `ci-capture.sh` strips `\r`; the test manifests are CRLF.
- No manifest in the artifact: `no manifest in the artifact` and the PNGs found, exit 1; no good row: `no page
  matched`.
- `ci-capture.sh` refuses locally everything the validation step refuses; one table drives both tests.
- `ci-dispatch.sh`'s output passes through; `captures_args` omitted when empty; `CI_DISPATCH_BRANCH` reaches the
  dispatch; a dispatch refusal prints the hint about an older `ci.yml`.
- A14 names a second page with a space and an option; A16 added for `--showcase`; A13's test skipped on Windows;
  `CHANGELOG.md` and the demo-entry skill added to §3.7; the riskiest assumption says the plan stops when its check
  fails or cannot run.

## Critic findings

Folded into Fable's round 1: 0 Blocker, 0 High, 8 Medium, 9 Nit. Every Medium and every Nit is applied by the rulings
above, except the Medium on mid-epic pushes, which the owner decided at the spec review (`## Decisions`, §3.7).

- [Medium] A misspelt or out-of-range page among several was dropped silently — the Captures step now fails naming it.
- [Medium] A reused `--out` could show an earlier run's pictures — refused, and the run file is deleted first.
- [Medium] Three existing test files go red — in scope, with the `captures=""` rule.
- [Medium] The steps named no shell — `shell: bash`.
- [Medium] The downloaded manifest is CRLF — stripped; CRLF fixtures.
- [Medium] The riskiest assumption had no failure outcome and `--showcase` no demo — stop and return to the spec;
  A16.
- [Medium] The wrapper dispatched values the job refuses — refused locally from one table.
- [Medium] The documented route pushes mid-epic against "CI runs once per epic" — owner: allowed, not the gate run.
- [Nit] Decisions gloss and §3.1 disagreed on `--showcase` — gloss reworded.
- [Nit] "Whatever the artifact holds" was undefined without a manifest — defined.
- [Nit] The cited test precedent did not exist — replaced; `LC_ALL=C`.
- [Nit] The `portable` clause's placement was open — the full expression is given.
- [Nit] A branch cut before this epic has no `captures` input; `CI_DISPATCH_BRANCH` unmentioned — hint and variable.
- [Nit] A re-run could not upload the artifact again — `overwrite: true`.
- [Nit] `--state --out`, a huge `--size`, a newline in an error line — pattern, 4-digit bound, `printf %q`.
- [Nit] `CHANGELOG.md` and the demo-entry skill missing — added.
- [Nit] The build and run logs stayed on the runner — copied into the artifact.
