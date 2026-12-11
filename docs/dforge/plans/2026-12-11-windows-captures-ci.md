# Windows captures in CI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A `captures` dispatch of `ci.yml` renders named demo pages (or the showcase) in dark and light on `windows-latest` and uploads the PNGs, and `tools/ci-capture.sh` brings them back to the Linux host and prints their local paths.

**Architecture:** Two new `workflow_dispatch` inputs and a `captures` job in `.github/workflows/ci.yml` that runs the existing `tools/capture.sh` under Git Bash; the other jobs' conditions learn the new input. `tools/ci-dispatch.sh` writes the run id it chose to a file named by `CI_DISPATCH_RUN_FILE`; the new `tools/ci-capture.sh` validates its arguments by the same rules as the job, dispatches through `ci-dispatch.sh`, downloads the artifact with `gh run download` and prints the manifest's rows. `tools/capture.sh` refuses off Windows and names the new script.

**Tech Stack:** GitHub Actions YAML, bash (Git Bash on `windows-latest`, GNU bash on the dev host), `gh` CLI, Python 3 `unittest` for the tool tests.

**Spec:** docs/dforge/specs/2026-12-11-windows-captures-ci-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (Task 1), whose floor is Opus at high effort.

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `bash .dforge/sdd/2026-12-11-windows-captures-ci/integration-check.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Early CI:** after task 1 — consented 2026-12-11

**Worktree setup:** none

**Plan review:** 2026-12-11 — dforge:judge-opus — executability 12 / coherence 16 / coverage 16 / assumptions 15 (round 1)

## Global Constraints

- No C# change, and no change to `publish.yml`, `portable-tests.yml` or `docs/dforge/gates.md` (spec §2).
- Every dispatch input reaches a shell only through `env:`, never as interpolated script text (spec §3.2 step 3, A4).
- Steps 1, 3, 5 and 7 of the `captures` job declare `shell: bash` (the default shell on `windows-latest` is PowerShell).
- Pushes go only to `feat/windows-captures-ci`, with `ALLOW_PUSH=1` (the spec's `Early CI: first — consented 2026-12-11`; the same consent covers A14 and A16); never push `master`, a tag or another branch. A dispatch uses `CI_DISPATCH_BRANCH=feat/windows-captures-ci`, because the local branch is `auto/windows-captures-ci`.
- Tool tests never call the real `gh`, the real network or `dotnet`; git runs only in temporary repositories (`CiFixture` in `tools/tests/test_ci_wait.py`).
- Every Python evaluation of a workflow condition this plan changes passes `captures=""` explicitly: the evaluator in `tools/tests/test_aot_matrix_acceptance.py` (`eval_condition`, around line 205) reads an input it is not given as `None`, and `None != ''` is true where GitHub's empty default is not.
- When the riskiest assumption's check (Task 1, Step 6) fails because `tools/capture.sh` or the harness does not work on the hosted runner, or cannot run, stop: `scripts/auto-run stop --reason "captures do not run on windows-latest: <what failed>"`. The spec rules out a C# change, so the design has no fix for it. A fault in this plan's own YAML or bash is fixed in the task.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call (dforge's `dr_native_path`, `plugins/dforge/scripts/lib/native-path.sh`), and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Do instead: import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Do instead: write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Do instead: use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- The Integration check can exit non-zero for failures foreign to this epic (earlier epics recorded tool-test failures in `test_data_base_exit_acceptance`, `test_data_postgres_sweep_acceptance`, `test_jpeg_codec_acceptance` and `test_simple_generate`, Imaging rows on unfetched LFS objects, and core-host failures such as Git A12). A failure in a test this plan added or changed is this plan's; every other one is recorded in the ledger and not fixed.

## Contracts

- **Inputs** (`ci.yml` `on.workflow_dispatch.inputs`, after `scenes_args`): `captures` and `captures_args`, `type: string`, `default: ''`, with the descriptions of spec §3.1 verbatim.
- **Job** `captures`: `if: github.event_name == 'workflow_dispatch' && inputs.captures != ''`, `runs-on: windows-latest`, `timeout-minutes: 60`. Steps in order: `Refuse combined inputs`; `actions/checkout@v4` (`lfs: false`); `Validate the capture inputs`; `actions/setup-dotnet@v4` (`dotnet-version: 10.0.x`); `Captures`; `actions/upload-artifact@v4` (`if: always()`, `name: captures`, `path: ${{ runner.temp }}/captures`, `retention-days: 30`, `if-no-files-found: warn`, `overwrite: true`); `Shut down the build server` (`if: always()`, `run: dotnet build-server shutdown || true`).
- **Refusal** of the captures job: `if: ${{ inputs.references != '' || inputs.corpus || inputs.bench || inputs.fuzz != '' || inputs.scenes }}`, printing `::error::captures runs only beside windows, macos and aot: unset references, corpus, bench, fuzz and scenes`, exit 1.
- **Validation step** env: `CAPTURES: ${{ inputs.captures }}`, `CAPTURES_ARGS: ${{ inputs.captures_args }}`, `LC_ALL: C`. Accepts per spec §3.1 and §3.2 step 3; on a refusal prints one line `::error::captures: rejected <printf %q of the part>` (pages) or `::error::captures_args: rejected <printf %q of the token>` (options), or `::error::captures: --showcase takes no captures_args`, and exits 1.
- **Values table** `tools/tests/capture_values.py` (Task 1): `ACCEPTED` and `REJECTED`, each a list of `(captures, captures_args)` string pairs covering every rule of spec §3.1 and §3.2 step 3 (at least: one label; a label with a space, `&` and `:`; an index; three comma-separated parts with spaces; `--showcase`; each option alone and all four together in another order; two presets; three densities; two states; `--size 1400x900`; rejected: empty part `Card,,Button`, a part `-x`, a part holding a tab, a part holding `é`, `--showcase` with `--preset flat`, `--mode dark`, `--preset glass`, `--density compat`, `--state -x`, `--state a b`, `--size 12345x10`, `--size 10x`, `--preset flat --preset default`, a missing value `--preset`, and a part holding a newline, `Card\n::warning::x`). A third list, `WORKFLOW_REJECTED`, holds the pairs only the workflow can see, because the wrapper's argv cannot express them: a space inside one option's value, `--state a b`. The wrapper's argv for an `ACCEPTED` or `REJECTED` pair (Task 2) is the `captures_args` tokens split on spaces followed by the `captures` parts split on commas (or `--showcase`); the workflow test runs all three lists.
- **Captures step** (env as the validation step's): for pages it runs `tools/capture.sh --mode dark,light $CAPTURES_ARGS --out "$RUNNER_TEMP/captures" "$CAPTURES"`, for `--showcase` `tools/capture.sh --showcase --out "$RUNNER_TEMP/captures"`; then copies `.superpowers/run/capture-build.log` and `.superpowers/run/capture-run.log` into `$RUNNER_TEMP/captures` when present; when `manifest.tsv` exists appends `## Captures` and one line per row (`- <preset>/<density>/<mode> #<index> <label>` for pages, `- <target>/<mode>` for the showcase, `- ERROR: <text>` for an `ERROR:` row) to `$GITHUB_STEP_SUMMARY`, `\r` stripped; then exits 1, after `::error::` lines, when `capture.sh` exited non-zero (`::error::capture.sh exited <rc>`), when the manifest holds an `ERROR:` row (`::error::capture error: <row text>`), or for pages when a requested part has no row (`::error::no capture for page <part>`); a numeric part matches the index column, any other the label column equal to it or starting with it followed by ` [`, case ignored.
- **Manifests** (written by the harnesses, CRLF): pages, tab-separated `preset density mode index label file center=#RRGGBB`; showcase, `target mode file center=#RRGGBB`; an error row has `ERROR: <text>` in the file column. Columns are read by position, never as "the last column"; test fixtures carry the `center=` column.
- **Other jobs:** the concurrency group becomes `ci-${{ github.ref }}-${{ github.event_name }}-${{ inputs.references }}-${{ inputs.corpus }}-${{ inputs.bench }}-${{ inputs.bench_rows }}-${{ inputs.fuzz }}-${{ inputs.aot }}-${{ inputs.scenes }}-${{ inputs.scenes_args }}-${{ inputs.captures }}-${{ inputs.captures_args }}-${{ inputs.fuzz != '' && github.run_id || '' }}`; `bench`'s refusal `if` appends ` || inputs.captures != ''` inside the `${{ }}` and its message becomes `bench runs alone: unset windows, macos, corpus, references, aot, fuzz, scenes and captures`; `fuzz`'s `COMBINED` appends ` || inputs.captures != ''` and its message becomes `fuzz runs alone: unset windows, macos, corpus, references, bench, aot, scenes and captures`; `scenes`'s refusal `if` appends ` || inputs.captures != ''` and its message becomes `scenes runs alone: unset windows, macos, corpus, references, bench, fuzz, aot and captures`; `portable`'s `if` is `github.event_name != 'workflow_dispatch' || (inputs.references == '' && !inputs.bench && inputs.fuzz == '' && !inputs.scenes && (inputs.captures == '' || inputs.windows || inputs.macos || inputs.aot))`.
- **`CI_DISPATCH_RUN_FILE`** (Task 2): when set and non-empty, `tools/ci-dispatch.sh` writes `<run id>\n` to it right after the run is chosen (after the second listing), before `ci-wait.sh` runs.
- **`tools/ci-capture.sh`** (Task 2) command line, steps, messages and exits: spec §3.4 verbatim. Run file `<out>/.ci-dispatch-run`; an `--out` directory holding only that file counts as empty (it is what a refused dispatch leaves), so it is not refused and the file is deleted before the dispatch. `<out>` is resolved to an absolute path before anything is printed. Refusal lines (stderr, exit 2): `usage: tools/ci-capture.sh [--preset P] [--density D] [--state S] [--size WxH] [--out DIR] <page label|index>... | [--out DIR] --showcase`; `ci-capture: <rule text naming the rejected value>`; `ci-capture: <out> exists and is not empty`; `no run was dispatched; if gh refused the dispatch, the branch's ci.yml may predate the captures input`. Output lines: `capture errors:`, `captured N page(s):`, per row `  <preset>/<density>/<mode>  #<index>  <label>` (pages) or `  <target>/<mode>` (showcase) and then the absolute local PNG path on its own line; `no manifest in the artifact`; `no page matched: <pages>`; `no captures were downloaded from run <id>`. Exits 0, 1, 2 per spec §3.4 step 6.
- **Fake `gh run download`** (Task 2): `gh run download <id> -n <name> -D <dir>` copies the scenario's `artifacts["<id>"]["<name>"]` map of relative path to text content into `<dir>`, creating it; with no such entry it prints `no valid artifacts found to download` to stderr and exits 1.
- **`tools/capture.sh` off Windows** (Task 3): exit 2 before building, printing `tools/capture.sh runs the demo and needs Windows; from this host use tools/ci-capture.sh on a pushed feat/** branch`; `-h`/`--help` unchanged.

## Assumptions (evidence)

- The hosted `windows-latest` runner opens real Win32UI windows: the `scenes` job of runs 48530407244 and 48538369562 (`feat/performance-budgets`, 2026-12-10) concluded success (`gh api .../runs/<id>/jobs`, 2026-12-11).
- `tools/capture.sh` and the demo harness produce PNGs on that runner: unverified — Task 1 verifies it (Step 6).
- The harness renders through a CPU DC render target (`samples/Darkraise.Win32UIDemo/CaptureHarness.cs:375-391`), writes its manifest with `StringBuilder.AppendLine` (CRLF on Windows), and `ParsePages` drops a part that matches no page (`CaptureHarness.cs:449-467`) — read 2026-12-11 by the spec review.
- `capture.sh` joins its page arguments with commas into `DRUI_CAPTURE_PAGES` and reads the manifest with `read` into named fields (`tools/capture.sh`, read 2026-12-11).
- `tools/tests/test_workflows.py` has the helpers `read`, `jobs`, `steps`, `step_script` and runs a step's script through `bash -e -c` (`test_references_validation_step_runs`, read 2026-12-11).
- `tools/tests/test_scenes.py` pins the scenes refusal condition and message (lines 33-37, asserted near 788 and 792, evaluated near 806), and `tools/tests/test_fuzz_harness_acceptance.py` pins the concurrency group, the portable condition and the bench refusal (lines 33-44, asserted near 92-94) — read 2026-12-11.
- The fake `gh` answers from a JSON scenario and logs each argv (`tools/tests/fixtures/fake-gh/gh`, read 2026-12-11); `CiFixture` builds a pushed temporary repository (`tools/tests/test_ci_wait.py`).
- `gh run download <id> -n <name> -D <dir>` exists in the installed `gh` (2.46, per `tools/ci-dispatch.sh`'s comment) — the manual's flags; Task 1 Step 6 uses it against the real run.
- An `--out` holding only `.ci-dispatch-run` counts as empty: spec §3.4 deletes that file before the dispatch, which can only matter when such a directory is accepted; a refused dispatch leaves exactly that file (plan review round 1, 2026-12-11).
- Plan review round 1 scored executability 12 (borderline): its six Important findings (a wrapper-inexpressible rejected row, the stale-run-file test, the Captures step's argv and log checks, `-eo pipefail`, a newline row, `--commit` needing a SHA) and four Minor ones are fixed in the plan text; the review cap is 1 at depth standard, so no second round runs.

## Task index

1. Captures job in ci.yml
2. Run file and ci-capture.sh
3. capture.sh off Windows and documents
4. End-to-end captures

---

### Task 1: Captures job in ci.yml

**Files:**
- Modify: `.github/workflows/ci.yml`
- Create: `tools/tests/capture_values.py`
- Modify: `tools/tests/test_workflows.py`
- Modify: `tools/tests/test_scenes.py`
- Modify: `tools/tests/test_fuzz_harness_acceptance.py`
- Modify: `tools/tests/test_aot_matrix_acceptance.py`

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts **Inputs**, **Job**, **Refusal**, **Validation step**, **Values table**, **Captures step**, **Other jobs**.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::CapturesJobTests::test_inputs_and_job` (unit): given `ci.yml`, asserts the inputs `captures` and `captures_args` (string, default `''`), the job's `if`, `runs-on: windows-latest`, `timeout-minutes: 60`, the step names in Contracts order, `shell: bash` on steps 1, 3, 5 and 7, and the upload's `name`, `path`, `if: always()` and `overwrite: true`; fails today because ci.yml has no `captures` input or job.
- `tools/tests/test_workflows.py::CapturesJobTests::test_values_only_through_env` (unit): given the job's steps, asserts no `run:` text contains `inputs.` or `${{`, and the validation and Captures steps' `env` map `CAPTURES` and `CAPTURES_ARGS` to the inputs with `LC_ALL: C`; fails today because the job does not exist.
- `tools/tests/test_workflows.py::CapturesJobTests::test_validation_step_runs` (integration): given the validation step's script run through `bash --noprofile --norc -eo pipefail -c` (how GitHub runs a `shell: bash` step) with each `capture_values.ACCEPTED` pair, asserts exit 0; with each `REJECTED` and `WORKFLOW_REJECTED` pair, asserts exit 1 and a stdout line starting `::error::captures` and no second line starting `::` (a part holding a newline must not start a workflow command); fails today because the step does not exist.
- `tools/tests/test_workflows.py::CapturesJobTests::test_captures_step_checks_the_manifest` (integration): given the Captures step's script run through `bash --noprofile --norc -eo pipefail -c` in a temporary checkout copy where `tools/capture.sh` is a stub that writes its argv, one argument per line, to a file, writes a chosen CRLF `manifest.tsv` (with its `center=` column) and PNG into its `--out` and exits a chosen code, with `RUNNER_TEMP` and `GITHUB_STEP_SUMMARY` set: with `CAPTURES="Card,Button"` and `CAPTURES_ARGS="--preset flat --size 1400x900"` the stub's argv is exactly `--mode`, `dark,light`, `--preset`, `flat`, `--size`, `1400x900`, `--out`, `<RUNNER_TEMP>/captures`, `Card,Button`; with `CAPTURES=--showcase` it is exactly `--showcase`, `--out`, `<RUNNER_TEMP>/captures`; with `.superpowers/run/capture-build.log` and `capture-run.log` present in the copy, both appear in `<RUNNER_TEMP>/captures` after the step, also when the stub exits 1; a good page manifest for `Card` exits 0 and the summary holds `## Captures` and `- default/comfortable/dark #3 Card`; a manifest with an `ERROR:` row exits 1 with `::error::capture error:`; `CAPTURES="Card,Nope"` with rows only for Card exits 1 with `::error::no capture for page Nope`; a stub exit of 1 exits 1 with `::error::capture.sh exited 1`; a label row `Image Editor: Surfaces [dialog-ImageSize]` satisfies the part `image editor: surfaces`; the summary is written in every case where the manifest exists; fails today because the step does not exist.
- `tools/tests/test_workflows.py::CapturesJobTests::test_combinations` (unit): with `eval_condition()` from `test_aot_matrix_acceptance.py`, given a dispatch with `captures="Card"` plus each of `windows`, `macos`, `aot`, asserts the captures job runs and its refusal step does not; plus each of `references="png"`, `corpus`, `bench`, `fuzz="x"`, `scenes`, asserts the refusal step's condition is true; the `bench`, `fuzz` and `scenes` refusals are true with `captures="Card"`; a push and a dispatch with `captures=""` skip the job; fails today because none of these conditions name `captures`.
- `tools/tests/test_workflows.py::CapturesJobTests::test_portable_and_concurrency` (unit): asserts `portable`'s `if` and the concurrency group equal the Contracts strings, a dispatch of only `captures="Card"` skips `portable`, and with `windows`, `macos` or `aot` too runs it; fails today because neither names `captures`.
- Update, not duplicate, the pins in `test_scenes.py` (scenes refusal condition and message), `test_fuzz_harness_acceptance.py` (`CONCURRENCY_GROUP`, `PORTABLE_IF`, `BENCH_REFUSAL_IF` and the bench message) and every `eval_condition()` call in these files and `test_aot_matrix_acceptance.py` that evaluates a changed condition, to pass `captures=""`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p 'test_workflows.py' -k CapturesJobTests -v`
Expected: FAIL or ERROR in every `CapturesJobTests` test (no `captures` input or job).

- [ ] **Step 3: Implement**

1. `ci.yml` `on.workflow_dispatch.inputs`: add the two inputs after `scenes_args` (Contracts **Inputs**).
2. Add the job `captures` after the `scenes` job, as Contracts **Job**, **Refusal**, **Validation step** and **Captures step** state. The validation script: under `LC_ALL=C`, `--showcase` alone (with empty `CAPTURES_ARGS`) passes; otherwise split `CAPTURES` on commas, trim each part, refuse an empty part, a leading `-`, any byte outside 0x20-0x7E; split `CAPTURES_ARGS` on spaces into option and value pairs and refuse an unknown option, a missing value, a repeated option, or a value outside spec §3.1's table (`--preset` `(default|flat)(,(default|flat))*`; `--density` of the three names likewise; `--state` `[A-Za-z0-9][A-Za-z0-9_.-]*(,[A-Za-z0-9][A-Za-z0-9_.-]*)*`; `--size` `[0-9]{1,4}x[0-9]{1,4}`). Each refusal prints its Contracts line through `printf %q` and exits 1.
3. The Captures step runs `capture.sh` without letting `-e` stop the step (capture its exit code), then copies the logs, writes the summary from the manifest (stripping `\r`), checks the three failure conditions and exits 1 after printing every `::error::` line that applies.
4. Edit the concurrency group, the three refusals and `portable`'s `if` exactly as Contracts **Other jobs** states; update the header comment's first paragraph to name the captures dispatch ("a captures dispatch renders named demo pages on windows-latest").
5. Create `tools/tests/capture_values.py` with `ACCEPTED` and `REJECTED` (Contracts **Values table**).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -p 'test_workflows.py' -v; timeout 900 python3 -m unittest discover -s tools/tests -p 'test_scenes.py'; timeout 900 python3 -m unittest discover -s tools/tests -p 'test_fuzz_harness_acceptance.py'; timeout 900 python3 -m unittest discover -s tools/tests -p 'test_aot_matrix_acceptance.py'; python3 -c "import yaml,sys; yaml.safe_load(open('.github/workflows/ci.yml'))"`
Expected: every run OK; the YAML loads.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/ci.yml tools/tests/capture_values.py tools/tests/test_workflows.py tools/tests/test_scenes.py tools/tests/test_fuzz_harness_acceptance.py tools/tests/test_aot_matrix_acceptance.py
git commit -m "feat(ci): capture demo pages from a dispatch"
```

- [ ] **Step 6: Verify the riskiest assumption on the hosted runner**

1. `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/windows-captures-ci` (the spec's consented early push; it also starts a push run, which is not the epic's gate run).
2. `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-dispatch.sh --expect-step Captures captures=Card`, then the same with `captures=--showcase`.
3. For each run (`gh run list --workflow ci.yml --event workflow_dispatch --commit "$(git rev-parse HEAD)" --limit 2 --json databaseId`), `gh run download <id> -n captures -D <scratch dir>` and open every PNG with the Read tool.

Expected: both dispatches exit 0; `Card` gives two PNGs (dark, light) showing the Card page; `--showcase` gives the launcher and four apps in dark and light. Record the run ids and what the PNGs showed in the ledger. A failure of this plan's YAML or bash is fixed here and the dispatch repeated; a failure of `capture.sh` or the harness on the runner stops the run (Global Constraints).

### Task 2: Run file and ci-capture.sh

**Files:**
- Modify: `tools/ci-dispatch.sh`
- Create: `tools/ci-capture.sh`
- Modify: `tools/tests/fixtures/fake-gh/gh`
- Modify: `tools/tests/test_ci_wait.py`
- Create: `tools/tests/test_ci_capture.py`

**Interfaces:**
- Consumes: Contracts **Values table**, **Manifests** (Task 1).
- Produces: Contracts **`CI_DISPATCH_RUN_FILE`**, **`tools/ci-capture.sh`**, **Fake `gh run download`**.

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_ci_wait.py::CiWaitTests::test_run_file_holds_the_run_id` (integration): given a `CiFixture` scenario whose dispatch creates run 101, with `CI_DISPATCH_RUN_FILE` set to a temporary path, asserts the file reads `101\n` and the exit code and stdout equal those of the same scenario without the variable, and in a scenario where `--expect-step` names a step that did not succeed (exit 1) the file still reads `101\n`; fails today because `ci-dispatch.sh` ignores the variable.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_dispatch_inputs` (integration): given the fake `gh`, a green run 101 and an artifact with a CRLF page manifest and two PNGs, asserts the logged `workflow run` argv holds `-f captures=Card,Margins & padding` and `-f captures_args=--size 1400x900` for `--size 1400x900 Card "Margins & padding"`, holds no `captures_args` for `Card` alone, and holds `-f captures=--showcase` for `--showcase`; fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_green_run_prints_local_paths` (integration): for `Card` with `--out <tmp>/out` (and once more with a relative `--out` from the fixture's working directory), asserts exit 0, a stdout line `captured 2 page(s):`, the row lines `  default/comfortable/dark  #3  Card` and `  default/comfortable/light  #3  Card` each followed by the absolute path of an existing file under `<tmp>/out`, and no `\r` in stdout; fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_refusals_call_no_gh` (integration): for every `capture_values.REJECTED` pair mapped to argv (Contracts), plus no arguments, `--showcase Card`, `--bogus x`, a page `a,b` (passed as one argument), and an existing non-empty `--out`, asserts exit 2, a stderr line starting `usage:` or `ci-capture:`, and an empty fake-`gh` log; fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_accepted_values_dispatch` (integration): for every `capture_values.ACCEPTED` pair mapped to argv, asserts the script reaches the dispatch (a `workflow run` line in the fake-`gh` log); fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_unpushed_head` (integration): after a local commit not pushed, asserts exit 2, the `no run was dispatched` line, and no `workflow run` in the log; fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_red_and_empty_runs` (integration, one subTest per row): a red run with an artifact whose manifest has an `ERROR: boom` row prints `capture errors:` and `ERROR: boom` and exits 1; a red run with no artifact prints `no captures were downloaded from run 101` and exits 1; a green run with an artifact holding PNGs but no manifest prints `no manifest in the artifact` and each PNG path and exits 1; a green run whose manifest has only `ERROR:` rows prints `no page matched: Card` and exits 1; fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_stale_run_file_and_branch` (integration): with an `--out` holding only a stale `.ci-dispatch-run` that names run 7, and a dispatch the fake `gh` refuses (`workflow run` exits 1), asserts a `workflow run` line in the log (the directory counted as empty), exit 2, the `no run was dispatched` line, no `run download` in the log, and no `.ci-dispatch-run` left in `--out`; with `CI_DISPATCH_BRANCH=feat/x` on a local branch named otherwise, asserts the `workflow run` argv names `--ref feat/x`; fails today because the script does not exist.
- `tools/tests/test_ci_capture.py::CiCaptureTests::test_default_output_directory` (integration): with no `--out`, asserts the printed PNG paths lie under the repository root's `.superpowers/run/ci-capture-` (`tools/lib.sh`'s `RUN_DIR`, the repository holding the script, not the fixture's working directory) followed by a `YYYYmmdd-HHMMSS` stamp; the test removes that directory; fails today because the script does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p 'test_ci_capture.py' -v; timeout 600 python3 -m unittest discover -s tools/tests -p 'test_ci_wait.py' -v`
Expected: every new test FAILs or ERRORs; the existing `test_ci_wait.py` tests pass.

- [ ] **Step 3: Implement**

1. `tools/ci-dispatch.sh`: after the second listing settles `new` on one id, and before `ci-wait.sh` runs, write `$new` and a newline to `$CI_DISPATCH_RUN_FILE` when it is set and non-empty; extend the header comment with one sentence on the variable.
2. `tools/tests/fixtures/fake-gh/gh`: add `run download` (Contracts **Fake `gh run download`**); a scenario may make `workflow run` fail (exit 1, stderr text) for the refused-dispatch test.
3. `tools/ci-capture.sh` (bash, `set -uo pipefail`, executable, sourcing `tools/lib.sh` for `RUN_DIR`): parse and check the arguments, applying the rules of spec §3.1 and §3.2 step 3 under `LC_ALL=C` (the same accepted and rejected values as the workflow's validation step); refuse a page holding a comma and an existing `--out` holding anything besides `.ci-dispatch-run`; create the output directory, delete `<out>/.ci-dispatch-run`, run `tools/ci-dispatch.sh` with `CI_DISPATCH_RUN_FILE=<out>/.ci-dispatch-run`, `captures=<pages joined by commas>` and `captures_args=<options>` only when options were given, its output passed through; then follow spec §3.4 steps 3 to 6, stripping `\r` from the manifest and resolving `<out>` to an absolute path first and printing `<out>/<file>`; a directory holding only `.ci-dispatch-run` counts as empty.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p 'test_ci_capture.py' -v; timeout 600 python3 -m unittest discover -s tools/tests -p 'test_ci_wait.py' -v; bash -n tools/ci-capture.sh tools/ci-dispatch.sh`
Expected: OK.

- [ ] **Step 5: Commit**

```bash
git add tools/ci-dispatch.sh tools/ci-capture.sh tools/tests/fixtures/fake-gh/gh tools/tests/test_ci_wait.py tools/tests/test_ci_capture.py
git commit -m "feat(tools): fetch CI captures to the Linux host"
```

### Task 3: capture.sh off Windows and documents

**Files:**
- Modify: `tools/capture.sh`
- Modify: `tools/tests/test_ci_capture.py`
- Modify: `CLAUDE.md`
- Modify: `CHANGELOG.md`
- Modify: `.claude/skills/demo-entry/SKILL.md`

**Interfaces:**
- Consumes: Contracts **`tools/ci-capture.sh`** (its command line, for the documents).
- Produces: Contracts **`tools/capture.sh` off Windows**.

**Items:** 1

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_ci_capture.py::CaptureOffWindowsTests::test_refuses_before_building` (integration, skipped when `os.name == "nt"`): given `tools/capture.sh Card` run with `PATH` holding a fake `dotnet` that records any call, asserts exit 2, the Contracts line in the output, and no recorded `dotnet` call; and `tools/capture.sh --help` exits 0 with its usage; fails today because `capture.sh` starts the build off Windows.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p 'test_ci_capture.py' -k CaptureOffWindows -v`
Expected: FAIL (`capture.sh` reaches the build).

- [ ] **Step 3: Implement**

1. `tools/capture.sh`: after argument parsing (so `-h`/`--help` still exits 0 first), when `ON_WINDOWS` is empty print the Contracts line and exit 2, before `STAMP` and the build.
2. `CLAUDE.md`: the Build Commands line and the CI section sentences of spec §3.7 (inputs, job on `windows-latest`, sharing a run with `windows`/`macos`/`aot` only, a captures-only dispatch skipping the portable suite, the `captures` artifact), the rule "CI runs once per epic, pushed at its end" gaining the mid-epic capture push sentence of spec §3.7, and the standing rule "A visual change is looked at before it is reported done" naming `tools/ci-capture.sh "<Page>"` on the pushed `feat/**` branch (`ALLOW_PUSH=1`) for the Linux host.
3. `CHANGELOG.md`: one entry in its newest section, in the file's existing style, for `tools/ci-capture.sh`, the `captures` dispatch and `capture.sh`'s refusal off Windows.
4. `.claude/skills/demo-entry/SKILL.md`: beside `tools/capture.sh --mode dark,light "<Page label>"`, the Linux route `tools/ci-capture.sh "<Page label>"` on a pushed `feat/**` branch.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p 'test_ci_capture.py' -v; bash -n tools/capture.sh`
Expected: OK.

- [ ] **Step 5: Commit**

```bash
git add tools/capture.sh tools/tests/test_ci_capture.py CLAUDE.md CHANGELOG.md .claude/skills/demo-entry/SKILL.md
git commit -m "feat(tools): point capture.sh at CI off Windows"
```

### Task 4: End-to-end captures

**Files:**
- Modify: `docs/dforge/registers/2026-12-11-windows-captures-ci.md`

**Interfaces:**
- Consumes: Contracts **`tools/ci-capture.sh`**, **Job** (Tasks 1 and 2).
- Produces: nothing.

**Items:** 1

**Depends on:** Task 3

**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: No new test, because A14 and A16 are demo statements a person checks by looking at the PNGs; every script path they exercise is covered by Task 2's tests**

- [ ] **Step 2: Push the branch**

Run: `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/windows-captures-ci`
Expected: the push succeeds (a fast-forward of the branch Task 1 pushed).

- [ ] **Step 3: Capture two pages with an option**

Run: `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --size 1400x900 Card "Margins & padding"`
Expected: exit 0, `captured 4 page(s):`, four local PNG paths; open each with the Read tool: Card and Margins & padding, dark and light, 1400 by 900.

- [ ] **Step 4: Capture the showcase**

Run: `CI_DISPATCH_BRANCH=feat/windows-captures-ci timeout 3600 tools/ci-capture.sh --showcase`
Expected: exit 0; the launcher and four apps in dark and light; open each PNG with the Read tool.

- [ ] **Step 5: Record and commit**

Record both run ids and what each PNG showed in the ledger, then note them on the register row (`scripts/register set docs/dforge/registers/2026-12-11-windows-captures-ci.md 1 doing --note "A14 run <id>, A16 run <id>: PNGs checked"`).

```bash
git add -f docs/dforge/registers/2026-12-11-windows-captures-ci.md
git commit -m "docs(registers): record the end-to-end captures"
```
