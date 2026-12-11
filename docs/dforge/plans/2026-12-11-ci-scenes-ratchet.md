# CI for scenes and ratchet Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Run the fixed scenes on every `feat/**` push and report their counters and budget verdict in the job summary, fail a `scenes=true` dispatch over a ceiling, and show the native-reference ratchet's counts against its baseline in every summary that lists the core suite.

**Architecture:** `tools/scenes/summary.py` (new) renders one scenes report as Markdown and reuses `budget.py`'s judging through a new `judge()` function; `ci.yml`'s `scenes` job runs on a push too and gains the `Scene budgets` and `Scenes summary` steps the spec gives verbatim. `tools/ci-summary.py` reads the ratchet test's printed totals from the core suite's TRX and adds a native-references table; no workflow changes for that.

**Tech Stack:** Python 3 standard library, bash (Git Bash on Windows), GitHub Actions YAML, `unittest`.

**Spec:** docs/dforge/specs/2026-12-11-ci-scenes-ratchet-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (Task 3).

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `bash .dforge/sdd/2026-12-11-ci-scenes-ratchet/integration-check.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-11 — dforge:judge-opus — executability 15 / coherence 17 / coverage 17 / assumptions 17 (round 1)

## Global Constraints

- Python standard library only. `tools/scenes/keep.py` is not edited; `tools/scenes/budget.py` changes only by moving `check`'s judging into `judge()` (spec §3.3).
- `docs/dforge/gates.md`, `.github/workflows/publish.yml` and `.github/workflows/portable-tests.yml` do not change (spec §2).
- No change under `src/`, to the ratchet test or its baseline, to the runner's C# code, to `budgets.json` or to `results.jsonl` (spec §2).
- No test of `tools/tests/test_performance_budgets_acceptance.py` and no budget test of `tools/tests/test_scenes.py` (`ScenesBudgetCheckTests`, `ScenesBudgetProposeTests`, `ScenesBudgetScriptTests`, `ScenesHostedBudgetsTests`) is edited (A7). In `tools/tests/test_frame_counters_fixed_scenes_acceptance.py` only the two A16 tests Task 3 names change (A11).
- No tool test holds a literal total of the committed native-reference baseline: the expected Baseline column is computed from the committed file (A8). Measured values come from the test's own fixtures and may be literal.
- Steps that run on the Windows runner call `python`, never `python3` and never `tools/scenes.sh --budget` (spec §3.1).
- Text the two summary scripts compose is ASCII apart from values copied from their inputs, and each reconfigures standard output with `sys.stdout.reconfigure(encoding="utf-8", errors="replace")` (spec §3.2, §3.4).
- Tool tests never build or run `dotnet`, and never run the real scenes runner.
- Pushing: only Task 4 pushes, only to `feat/ci-scenes-ratchet`, with `ALLOW_PUSH=1`; `master` and tags are never pushed (spec Decisions, `CLAUDE.md`).
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call (dforge's `dr_native_path`, `plugins/dforge/scripts/lib/native-path.sh`), and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`. The new steps pass `$RUNNER_TEMP`, which the runner sets in Windows form, as the existing win-x64 steps do.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Do instead: import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Do instead: write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Do instead: use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- The Integration check can exit non-zero for failures foreign to this epic (earlier epics recorded tool-test failures in `test_data_base_exit_acceptance`, `test_data_postgres_sweep_acceptance`, `test_jpeg_codec_acceptance` and `test_simple_generate`, and core-host failures such as Git A12). A failure in a test this plan added or changed is this plan's; every other one is recorded in the ledger and not fixed.

## Contracts

- **`budget.judge(report_path, budgets_path) -> (list[str], int)`** in `tools/scenes/budget.py`: does everything `check` did before printing (same order of refusals, raising `Refused`) and returns the output lines and the exit code (0 none over, 1 one or more over). `check(report_path, budgets_path)` becomes `lines, code = judge(...)`, `print("\n".join(lines))`, `return code`. Output text, codes and refusal messages are byte-for-byte those of the performance-budgets spec §3.2.
- **`summary.py` command line:** `python tools/scenes/summary.py <report.json> [--budgets FILE] [--report-only]`. `--budgets` defaults to `budget.DEFAULT_BUDGETS`. Exit 0 in every case but bad usage (no report path, an unknown option, `--budgets` without a value, a second positional), which exits 2 with `usage: summary.py <report.json> [--budgets FILE] [--report-only]` on standard error and nothing on standard output. `summary.py` exposes `main(argv) -> int`, which its `__main__` block calls with `sys.argv[1:]` and passes to `sys.exit`. It puts its own directory first on `sys.path` and imports `budget` (and through it `keep`), as `budget.py` imports `keep`.
- **`summary.py` text** (one string, ending with one newline; written to standard output and appended to the file `GITHUB_STEP_SUMMARY` names, when set and non-empty, opened with `encoding="utf-8"`):
  - readable report (a JSON object holding a `scenes` list):
    ```
    ### Fixed scenes

    commit `<commit>`, machine `<machine>`, build `<build>`, processor `<processor>`, <processorCount> processors, `<windows>`, software render <softwareRender>, scale <scale>

    | Scene | Frames | Layout | Record | Paint | Present | Frame | Action |
    |---|---|---|---|---|---|---|---|
    <one row per scene, in the report's order>

    ### Scene budgets

    <budget part>
    ```
    A header value the report lacks (or holds as `null`) is written `unknown` in its place, keeping the backticks around it. `softwareRender` is written `true` or `false`; numbers as Python's `str()` of the JSON value (`4`, `1`, `1.25`).
  - a `scenes` element that is not a JSON object gives the row `| unknown | unknown | unknown | unknown | unknown | unknown | unknown | unknown |`; an object without `id` reads `unknown` in the first cell.
  - a row: `| <id> | <frames> | <layout> | <record> | <paint> | <present> | <frame> | <action> |`, each counter cell `f"{median:.3f} ({p10:.3f} to {p90:.3f})"` when the counter is an object whose `median`, `p10` and `p90` are numbers (int or float, not bool), else `unknown`; `<frames>` is the scene's `frames` or `unknown`. A scene whose `failed` is `true` is `| <id> | <frames> | failed: <error> |  |  |  |  |  |`, `<error>` being the scene's `error` with `|` replaced by `\|` and each `\r\n`, `\n` or `\r` by one space (`None` reads `unknown`).
  - budget part, judged: a fenced block, the line ```` ``` ````, the lines `judge()` returned, the line ```` ``` ````. Refused: the one line `not judged: <reason>` (the `Refused` message); any other exception: `not judged: <ExceptionType>: <message>`.
  - with `--report-only`, after the budget part: a blank line and `report only: a push run does not enforce the ceilings`.
  - unreadable report (missing or unreadable file, not JSON, not a JSON object, no `scenes` list): `### Fixed scenes`, a blank line, `no report: <reason>`, with no `### Scene budgets` and no report-only line, whatever the options. Reasons: `cannot read <path>: <strerror>`, `<path> is not JSON: <error>`, `<path> holds no scenes list`.
- **Native-references section of `tools/ci-summary.py`:**
  - `RATCHET_TEST = "Darkraise.Tests.Portability.Win32UINativeReferenceTests.Win32UI_native_references_match_the_baseline"`, matched against the name `result_name()` gives a TRX result.
  - Baseline file: the environment variable `DARKRAISE_NATIVE_REFERENCE_BASELINE` when set and non-empty, else `<repository root>/tests/Darkraise.Tests/Portability/win32ui-native-references.json`, the root being one directory above `tools/`. Valid when it is a JSON object with `schemaVersion` == 1 (int, not bool) and `files` an object whose values are objects of category to int; baseline values: each category's sum over `files` (0 when no file has it) and `files` = the number of entries of `files`.
  - Measured: each line of the result's `Output/StdOut` matching `^\s*(constant|direct2d|pinvoke|type|files): (\d+)\s*$`.
  - `read_suite` keeps, per suite, the first ratchet result in file order: its outcome, its `StdOut` text and its `ErrorInfo/Message` text.
  - Section, for each `--suite` in order whose suite holds a ratchet result, after every per-suite section (unreadable, failed, slowest) and before the blank line and queue line, written like the other sections as a blank line, the heading, a blank line, then the table:
    ```
    #### <suite>: native references

    | Category | Baseline | Measured |
    |---|---|---|
    | constant | <b> | <m> |
    | direct2d | <b> | <m> |
    | pinvoke | <b> | <m> |
    | type | <b> | <m> |
    | files | <b> | <m> |
    ```
    then a blank line, `baseline unreadable: <reason>` (only when the baseline cannot be read or is invalid; every `<b>` is then empty, so a row reads `| constant |  | 736 |`), then the verdict: `matches the baseline` for `Passed`; for an outcome in `FAILED`, `differs from the baseline`, a blank line, ```` ``` ````, the message's lines (`message.strip().splitlines()`), at most 20, then `... <n> more` when `n` lines were left out, then ```` ``` ````; for any other outcome `not run (<outcome>)`. A measured value the output lacks is `not printed`.
  - `--same-counts` and every existing line of `render` are unchanged; the script exits 0 in `--suite` mode whatever the section holds.
- **Workflow steps of the `scenes` job** (`.github/workflows/ci.yml`), in this order: `Refuse combined inputs`, `actions/checkout@v4`, `Validate the scenes arguments`, `actions/setup-dotnet@v4`, `Fixed scenes`, `Scene budgets`, the `scenes-report` upload, `Scenes summary`, `Shut down the build server`. Job `if:` is `github.event_name == 'push' || (github.event_name == 'workflow_dispatch' && inputs.scenes)`. `Scene budgets` and `Scenes summary` are the spec §3.1 YAML, verbatim, with no `id:`.

## Assumptions (evidence)

- The core suite's TRX holds the ratchet test's printed totals in `Output/StdOut`: the dev host's `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter-class Darkraise.Tests.Portability.Win32UINativeReferenceTests --report-trx` wrote `<StdOut>constant: 736\ndirect2d: 138\npinvoke: 530\ntype: 155\nfiles: 111\nelapsed: 20.5 s\n</StdOut>` (2026-12-11); the CI core step uses the same `--report-trx` (`portable-tests.yml`, `Test` step).
- The TRX of that run is kept at `/var/tmp/claude/claude-0/s/748384215570/scratchpad/trx/Darkraise.Tests_net10.0_x64.trx`; if it is gone when Task 2 runs, Task 2 regenerates it with the same command (after `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Debug -m:2 --disable-build-servers` under the memory cap) before cutting the fixture.
- `python` runs on the Windows runner under `shell: bash`: `ci.yml`'s `windows` job `Summary` step runs `python tools/ci-summary.py` (2026-12-11 read).
- The workflow-condition helper `eval_condition` (`tools/tests/test_aot_matrix_acceptance.py`) reads an unset input as `None`, so workflow tests pass `scenes_args=""` for the push case, as GitHub compares a null input equal to `''` (Fable ruling R2).
- `tools/ci-dispatch.sh --expect-step` requires the named step's conclusion `success` in some job (`tools/ci-dispatch.sh` header); `tools/ci-wait.sh --event push` exits 0 when every job succeeded or was skipped (its header).
- The ten hosted scenes runs of `results.jsonl` lines 1 to 10 are whole runs with no failed scene, and run 48538369562's scenes job took 5 min 10 s (`gh run view`, 2026-12-11).

## Task index

1. Scenes summary script
2. Native references in the CI summary
3. Scenes job on a push, with its budget and summary steps
4. Push run and scenes dispatch

---

### Task 1: Scenes summary script

**Files:**
- Modify: `tools/scenes/budget.py` (the `check` function)
- Create: `tools/scenes/summary.py`
- Test: `tools/tests/test_scenes_summary.py` (new)

**Interfaces:**
- Consumes: nothing from another task; `keep.py` and `budget.py` as they are.
- Produces: `budget.judge`, the `summary.py` command line and its text (Contracts), used by Task 3's `Scenes summary` step.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

`tools/tests/test_scenes_summary.py` runs `summary.py` as a subprocess (`sys.executable`), with `GITHUB_STEP_SUMMARY` pointing at a file in a temporary directory, on reports built by `test_scenes.py`'s `report()` (import it from `test_scenes`; schema 1, `build` `nativeaot`, the five scenes at their default frames and warm-up 30, each counter `{median, p10, p90}`), with `machine` set to `hosted` and, for the cases that need a processor with a set, `processor` set to `AMD64 Family 25 Model 17 Stepping 1, AuthenticAMD` (a set of the committed `budgets.json`); the builder's own `Example CPU` has no set and is judged against the fallback, and a budgets file written to the temporary directory by copying `tests/Darkraise.Win32UI.Scenes/budgets.json` and setting ceilings where a case needs them. Every case also checks the exit code and that standard output equals the summary file's content.

- `tools/tests/test_scenes_summary.py::test_a_whole_report_renders_the_header_table_and_budget_block` (integration): given a whole report from a processor with a set and every median within its ceiling, asserts the text starts with `### Fixed scenes\n\n`, its third line is the exact header line of Contracts for that report (with `software render false, scale 1`), the table header and separator lines are exact, the `cards-50` row is `| cards-50 | 200 | <layout median:.3f> (<p10:.3f> to <p90:.3f>) | ... |` for the report's values, there are exactly five rows in report order, `### Scene budgets` is followed by a fenced block whose lines equal `budget.py check`'s standard output for the same two files (run as a subprocess), exit 0, and the summary file holds the same text; fails today because `summary.py` does not exist.
- `tools/tests/test_scenes_summary.py::test_over_a_ceiling_still_exits_zero` (integration): a report with one budgeted median above its ceiling; asserts the block's last line is `budget: over 1` and exit 0.
- `tools/tests/test_scenes_summary.py::test_a_report_check_refuses_is_not_judged` (integration, table): rows for a run with `--frames 3` (`frames` 3 on a scene), a JIT run (`build` `jit`), and a failed scene (`failed` true, `error` `"window\r\nlost | twice"`); asserts the budget part is exactly one line starting `not judged: ` (the JIT row ends with keep.py's reason, compared with `budget.py check`'s `budget refused: ` text minus that prefix), the failed scene's row is `| <id> | <frames> | failed: window lost \| twice |  |  |  |  |  |`, and exit 0.
- `tools/tests/test_scenes_summary.py::test_missing_values_read_unknown` (integration, table): a report without `processor` and `scale`, and one scene whose `paint` is `null`; asserts the header holds `` processor `unknown` `` and `scale unknown`, that scene's `Paint` cell is `unknown`; a second row, a report whose `scenes` is `[1, {"frames": 3}]`, asserts the rows `| unknown | unknown | unknown | unknown | unknown | unknown | unknown | unknown |` and one starting `| unknown | 3 | `; both exit 0 with no `Traceback` on standard error.
- `tools/tests/test_scenes_summary.py::test_an_unexpected_judging_error_is_not_judged` (integration): no budgets file that passes validation makes `judge` raise anything but `Refused`, so the case runs `summary.py` through a small wrapper script in the temporary directory that imports `budget` from `tools/scenes`, replaces `budget.judge` with a function raising `RuntimeError("boom")`, and calls `summary.main`; asserts the budget part is the line `not judged: RuntimeError: boom` and exit 0. (`summary.py` therefore exposes `main(argv) -> int`, called by its `__main__` block with `sys.argv[1:]`.)
- `tools/tests/test_scenes_summary.py::test_no_report` (integration, table): a missing path, a file holding `{not json`, a file holding `[]`, and a file holding `{"schema": 1}`; asserts the text is exactly `### Fixed scenes\n\nno report: <reason>\n` with the reason starting `cannot read `, ending ` is not JSON: ...` (prefix `<path> is not JSON: `), `<path> holds no scenes list` and `<path> holds no scenes list`, with and without `--report-only`, no `### Scene budgets`, exit 0.
- `tools/tests/test_scenes_summary.py::test_report_only_follows_the_budget_part` (integration, table): `--report-only` on the whole report and on the JIT report; asserts the text ends `\n\nreport only: a push run does not enforce the ceilings\n` in both; without the option, `report only:` appears nowhere.
- `tools/tests/test_scenes_summary.py::test_bad_usage_exits_two` (unit, table): no arguments, `--budgets` without a value, `--unknown`, two report paths; asserts exit 2, standard output empty, standard error `usage: summary.py <report.json> [--budgets FILE] [--report-only]`.
- `tools/tests/test_scenes_summary.py::test_standard_output_is_utf8` (integration): a whole report whose `processor` is `"AMD Ryzen\u2122"` run with `PYTHONIOENCODING` unset and `PYTHONUTF8=0`, `LC_ALL=C`; asserts the raw standard-output bytes decode as UTF-8 and hold `Ryzen\u2122` encoded in UTF-8.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools/tests/test_scenes_summary.py -v`
Expected: FAIL (every test), `summary.py` does not exist.

- [ ] **Step 3: Implement**

1. In `tools/scenes/budget.py`, split `check(report_path, budgets_path)` into `judge(report_path, budgets_path)`, returning `(lines, code)` as Contracts says, and a `check` that prints `"\n".join(lines)` and returns the code. Nothing else in the file changes; the module docstring gains one sentence naming `judge`.
2. Create `tools/scenes/summary.py` with a module docstring giving its usage and exit codes, the argument parsing of Contracts (hand-parsed, as `budget.py`'s `parse_check` does), the report reading (its own: `json.load` with the three reasons of Contracts; it does not call `keep.read_report`, whose refusals differ), the header, rows and budget part exactly as Contracts gives them, and the output to standard output (after `sys.stdout.reconfigure(encoding="utf-8", errors="replace")`) and to `GITHUB_STEP_SUMMARY`. The budget part calls `budget.judge(report_path, budgets)`, catching `budget.Refused` and then `Exception`.
3. What must not change: `budget.py check`'s output and codes (A7; `test_scenes.py`'s budget tests and `test_performance_budgets_acceptance.py` cover them).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools/tests/test_scenes_summary.py tools/tests/test_scenes.py tools/tests/test_performance_budgets_acceptance.py -v`
Expected: PASS, with no edit to the last two files.

- [ ] **Step 5: Commit**

```bash
git add tools/scenes/budget.py tools/scenes/summary.py tools/tests/test_scenes_summary.py
git commit -m "feat(scenes): render a scenes report as a job summary"
```

### Task 2: Native references in the CI summary

**Files:**
- Modify: `tools/ci-summary.py` (`read_suite`, `render`, `main`)
- Create: `tools/tests/fixtures/trx/native-references-passed.trx`, `tools/tests/fixtures/trx/native-references-failed.trx`
- Test: `tools/tests/test_ci_summary.py`

**Interfaces:**
- Consumes: nothing from another task.
- Produces: the native-references section (Contracts); no other task reads it.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Fixtures: `native-references-passed.trx` is cut from the TRX the dev host wrote on 2026-12-11 (Assumptions): its `TestRun`, `Times`, the one `UnitTestResult` of `Win32UI_native_references_match_the_baseline` with its `Output/StdOut` as written, and that test's `UnitTest` definition; `computerName`, `storage` and `codeBase` attributes are rewritten to neutral values (`fixture`, `/fixture/Darkraise.Tests.dll`). `native-references-failed.trx` is the same with `outcome="Failed"`, `StdOut` `constant: 737`, `direct2d: 138`, `pinvoke: 530`, `type: 155` (no `files:` line), and an `ErrorInfo/Message` of 25 lines `Controls/F<i>.cs constant: baseline 1, measured 2` (i = 1..25). The new tests use the class's `suite_dir` and `run_script`, with `DARKRAISE_NATIVE_REFERENCE_BASELINE` set in the environment where a case names a baseline file (`run_script` gains an optional `env` mapping merged into its environment, and removes `DARKRAISE_NATIVE_REFERENCE_BASELINE` from the copied environment unless that mapping sets it).

- `tools/tests/test_ci_summary.py::test_native_references_against_the_committed_baseline` (integration): suite `core` with the passed fixture and no variable set; asserts the lines `#### core: native references`, `| Category | Baseline | Measured |`, `|---|---|---|`, then for each of `constant`, `direct2d`, `pinvoke`, `type` the row `| <c> | <sum of that category over the committed file's files> | <the fixture's value> |` and `| files | <len(files)> | 111 |`, the sums computed in the test from `tests/Darkraise.Tests/Portability/win32ui-native-references.json` (no literal total in the test), then `matches the baseline`; the section sits after `#### core: slowest` and before `queue time: unknown`; exit 0; fails today because `render` writes no such section.
- `tools/tests/test_ci_summary.py::test_native_references_differ_and_cap_the_message` (integration): the failed fixture with a baseline file in the temporary directory; asserts the `files` row's Measured is `not printed`, the verdict line `differs from the baseline` followed by a fenced block holding exactly the first 20 message lines and `... 5 more`, and the results table row for the suite counts one failed test as before.
- `tools/tests/test_ci_summary.py::test_native_references_unreadable_baseline` (integration, table): `DARKRAISE_NATIVE_REFERENCE_BASELINE` naming a missing file, a file holding `{not json`, and a file holding `{"schemaVersion": 2, "files": {}}`; asserts `| constant |  | 736 |`, a line starting `baseline unreadable: `, `matches the baseline`, and exit 0.
- `tools/tests/test_ci_summary.py::test_native_references_only_for_a_suite_with_the_test` (integration): suites `core` (passed fixture) and `editor` (`failing.trx`); asserts `#### core: native references` once and no `editor: native references`; and a skipped variant (the passed fixture rewritten in the test to `outcome="NotExecuted"`) gives `not run (NotExecuted)`.
- `tools/tests/test_ci_summary.py::test_two_ratchet_results_read_the_first` (integration): the passed and the failed fixture copied into one suite directory (`a-passed.trx`, `b-failed.trx`); asserts one section, whose verdict is `matches the baseline`.
- Extend `tools/tests/test_ci_summary.py::test_same_counts_passes_for_equal_totals_and_skips`: add the passed fixture as both suites of `--same-counts`; asserts the two count lines and `same counts: a and b` only, no `native references` text, exit 0 (A10).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools/tests/test_ci_summary.py -v`
Expected: the five new tests FAIL (no section); every existing test passes.

- [ ] **Step 3: Implement**

1. `read_suite(directory)`: while reading results, keep the first result whose `result_name` equals `RATCHET_TEST` as `suite["ratchet"] = (outcome, stdout_text, message_text)` (`None` when no file holds one); `StdOut` and `ErrorInfo/Message` read with `findtext(..., default="")`.
2. A baseline reader returning `(values, None)` or `(None, reason)` per Contracts, and a renderer for the section; `render` appends the sections after the per-suite loop and before `queue_line()`.
3. `main`: `sys.stdout.reconfigure(encoding="utf-8", errors="replace")` in place of `errors="replace"` alone; the module docstring mentions the section and the variable.
4. What must not change: the results table, failed, slowest and unreadable sections, the queue line, `--same-counts` and every existing test.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools/tests/test_ci_summary.py -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/ci-summary.py tools/tests/test_ci_summary.py tools/tests/fixtures/trx/native-references-passed.trx tools/tests/fixtures/trx/native-references-failed.trx
git commit -m "feat(ci): report native-reference counts in the summary"
```

### Task 3: Scenes job on a push, with its budget and summary steps

**Files:**
- Modify: `.github/workflows/ci.yml` (header comment; the `scenes` job)
- Modify: `tests/Darkraise.Win32UI.Scenes/README.md` (new `## In CI` section)
- Modify: `CLAUDE.md` (CI section)
- Test: `tools/tests/test_scenes.py` (`ScenesWorkflowTests`), `tools/tests/test_frame_counters_fixed_scenes_acceptance.py` (two A16 tests)

**Interfaces:**
- Consumes: `summary.py`'s command line (Contracts, Task 1).
- Produces: the workflow steps of Contracts, which Task 4 runs on CI.

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

In `ScenesWorkflowTests` (helpers `jobs`, `steps`, `step_script`, `job_value`, `stripped`, `script_of`, `eval_condition` as the file already imports them). `SCENES_IF` becomes `"github.event_name == 'push' || (github.event_name == 'workflow_dispatch' && inputs.scenes)"`. A helper runs a step's script with `bash` in a temporary directory whose first `PATH` entry holds a stub `python` that appends its arguments, one per line, to `$STUB_LOG` and exits `$STUB_CODE`, with `RUNNER_TEMP` set to the temporary directory and `GITHUB_EVENT_NAME` per case.

- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_job_runs_alone_on_windows` (unit, rewritten): asserts the job `if:` equals the new `SCENES_IF`; `eval_condition` is true for `push` (with `scenes_args=""`) and for `workflow_dispatch` with `scenes=True`, false for `workflow_dispatch` with `scenes=False` and for each of `windows`, `macos`, `aot`, `corpus`, `bench` set without `scenes`, and for `fuzz="decode"` and `references="png"` without `scenes`; the refusal step checks stay as they are; fails today because the condition is dispatch only.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_step_order` (unit): the step names and `uses:` lines, in order, equal Contracts' list; fails today because the two steps do not exist.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_scene_budgets_step` (unit): exactly one step named `Scene budgets`; its lines hold `if: ${{ inputs.scenes_args == '' }}` and `shell: bash`, no `continue-on-error` and no `id:`; `eval_condition` of its `if` is true for `push` with `scenes_args=""` and for a dispatch with `scenes_args=""`, false for a dispatch with `scenes_args="cards-50"`.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_scene_budgets_passes_only_the_verdict_on_a_push` (integration, table of `(event, stub code, expected exit, warning)`): `push` 0→0, 1→0 with a line starting `::warning::scene budgets:` on standard output, 2→2, 127→127; `workflow_dispatch` 0→0, 1→1, 2→2; each run's stub log is `tools/scenes/budget.py`, `check`, `<RUNNER_TEMP>/scenes/scenes.json`, and no `::warning::` appears outside the push 1 row (A3).
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_scenes_summary_step` (integration): exactly one step named `Scenes summary` holding `if: always()`, `continue-on-error: true` and `shell: bash`; run with the stub (code 0), its log is `tools/scenes/summary.py`, `<RUNNER_TEMP>/scenes/scenes.json`, `--report-only` for `push` and the same without `--report-only` for `workflow_dispatch` (A2).
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_arguments_reach_the_script_through_the_environment` (unit, narrowed): every job line naming `inputs.scenes_args` is either `ARGS_ENV` or `if: ${{ inputs.scenes_args == '' }}` (that one exactly once), and no step's `run:` script names `inputs.scenes_args`; the validation-step checks stay.
- `tools/tests/test_scenes.py::ScenesWorkflowTests::test_only_the_scenes_job_runs_the_scene_tools` (unit, renamed from `test_nothing_runs_it_on_a_push`): the concurrency-group and `portable` checks stay; no other `ci.yml` job, and neither `portable-tests.yml` nor `publish.yml`, names `tools/scenes.sh`, `tools/scenes/budget.py` or `tools/scenes/summary.py` (A1).
- `tools/tests/test_frame_counters_fixed_scenes_acceptance.py::ScenesWorkflow::test_a16_the_job_runs_on_a_push_or_a_scenes_dispatch` (unit, rewrites `test_a16_the_job_runs_only_when_scenes_is_set`): with the file's `evaluate`, the job condition is true for `push` and for a dispatch with `scenes=True`, false for a dispatch with `scenes=False` and with `windows=True` alone, and false for `pull_request` and `schedule`.
- `tools/tests/test_frame_counters_fixed_scenes_acceptance.py::ScenesWorkflow::test_a16_no_other_job_runs_the_script` (unit, rewrites `test_a16_no_job_triggered_by_a_push_runs_the_script`): its body as today (no other job and no other workflow names `scenes.sh`); only the name changes, since the old name states the replaced rule.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools/tests/test_scenes.py tools/tests/test_frame_counters_fixed_scenes_acceptance.py -v`
Expected: the rewritten condition tests, `test_step_order`, `test_scene_budgets_step`, `test_scene_budgets_passes_only_the_verdict_on_a_push`, `test_scenes_summary_step` and the narrowed `test_arguments_reach_the_script_through_the_environment` (its `if:` line is missing) FAIL; the two renamed tests pass.

- [ ] **Step 3: Implement**

1. `.github/workflows/ci.yml`: the header comment says pushes to `feat/**` also run the fixed scenes on `windows-latest` and report their budget verdict; the `scenes` job `if:` per Contracts; the comment above `Refuse combined inputs` per spec §3.1 (a dispatch runs the scenes alone; a push runs them in their own job beside the others, its budget verdict reported only); the `Scene budgets` step after `Fixed scenes` and the `Scenes summary` step after the upload, both verbatim from spec §3.1 including the comment above `Scene budgets`, indented as the job's other steps.
2. `tests/Darkraise.Win32UI.Scenes/README.md`: a `## In CI` section after `## Budgets`, with what spec §3.6's README bullet lists (push run and dispatch, the two steps, the summary, report-only on a push and the paragraph of spec §3.1 on outcome and conclusion, the gate command `tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true`, and the rerun `gh run rerun <run id> --failed` followed by `tools/ci-wait.sh --event push`).
3. `CLAUDE.md` CI section: the first sentence says pushes to `feat/**` run the portable suite on `ubuntu-24.04` and the fixed scenes on `windows-latest` (so gate 5 covers the scenes job for every programme); the `scenes=true` sentence names the `Scene budgets` step and the `Scenes summary`; the `Win32UINativeReferenceTests` paragraph (Testing & Build Gotchas) says its counts appear in every job summary that lists the core suite.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools/tests/test_scenes.py tools/tests/test_frame_counters_fixed_scenes_acceptance.py tools/tests/test_workflows.py -v`
Expected: PASS. Then `python3 -c "import yaml,sys; yaml.safe_load(open('.github/workflows/ci.yml'))"` exits 0.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/ci.yml tests/Darkraise.Win32UI.Scenes/README.md CLAUDE.md tools/tests/test_scenes.py tools/tests/test_frame_counters_fixed_scenes_acceptance.py
git commit -m "feat(ci): run the fixed scenes on every push"
```

### Task 4: Push run and scenes dispatch

**Files:**
- Modify: none (the branch is pushed; nothing is committed)

**Interfaces:**
- Consumes: the workflow steps of Contracts (Task 3), the summary text (Task 1) and the native-references section (Task 2).
- Produces: the run ids and logs A12 and A13 are judged on, recorded in the ledger.

**Items:** 1

**Depends on:** Task 1, Task 2, Task 3

**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Covered by Task 3's test `test_scene_budgets_passes_only_the_verdict_on_a_push`**

The fault this task would expose that no local test can: the steps of Task 3 failing on a real Windows runner (`python` missing, a Windows path in `$RUNNER_TEMP` the scripts cannot open, a non-UTF-8 log), or the core TRX on CI lacking the ratchet's `StdOut`. The local test pins the script's logic; this task runs it on the hosted runners.

- [ ] **Step 2: Bring the branch up to master**

Run: `git merge-base --is-ancestor master HEAD && echo "contains master"`; when it prints nothing, `git merge master` (resolve, rerun the Integration check), so the push satisfies gate 1.

- [ ] **Step 3: Push and wait for the push run**

Run: `ALLOW_PUSH=1 git push origin auto/ci-scenes-ratchet:feat/ci-scenes-ratchet`, then `timeout 5400 tools/ci-wait.sh --event push`.
Expected: exit 0. Then read the logs: `gh run view <run id> --log --job <scenes job id>` holds, in the `Scenes summary` step, `### Fixed scenes`, five table rows, `### Scene budgets`, a fenced block ending `budget: within`, `budget: within (fallback)` or `budget: over <n>`, and `report only: a push run does not enforce the ceilings`; the Linux portable job's `Summary` step log holds `#### core: native references`, Measured equal to Baseline on every row (today 736, 138, 530, 155, 111) and `matches the baseline` (A12). A red job whose cause is outside this change (a runner fault, a foreign test) is rerun once with `gh run rerun <run id> --failed`; a failure in this change is fixed, committed, and the push repeated.

- [ ] **Step 4: Dispatch the scenes**

Run: `CI_DISPATCH_BRANCH=feat/ci-scenes-ratchet timeout 3600 tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true`
Expected: exit 0, and its `Scenes summary` log holds a block ending `budget: within` or `budget: within (fallback)` and no report-only line (A13). Over a ceiling: dispatch once more; a second run over a ceiling stops the task and goes to the owner (spec A13).

- [ ] **Step 5: Record**

Record both run ids, their conclusions and the summary lines quoted above in the ledger. Nothing is committed.
