# Performance budgets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Commit owner-set per-processor ceilings and goals for the five fixed scenes and a Python check that judges a scenes report against them.

**Architecture:** `tools/scenes/budget.py` imports `keep.py`'s report check and adds two commands: `check` judges one report against `tests/Darkraise.Win32UI.Scenes/budgets.json`, and `propose` computes ceilings from kept lines of `results.jsonl`. `budgets.json` holds the `hosted` machine's goals, three processor sets and a fallback, each naming the result lines it came from. `tools/scenes.sh --budget` runs the check after a run or on a downloaded report.

**Tech Stack:** Python 3 standard library (`json`, `decimal`, `argparse` or hand parsing as `keep.py` does), bash (Git Bash on Windows), `unittest`.

**Spec:** docs/dforge/specs/2026-12-10-performance-budgets-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Task 4).

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `bash .dforge/sdd/2026-12-10-performance-budgets/integration-check.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-10 — dforge:judge-opus — executability 15 / coherence 17 / coverage 16 / assumptions 16 (round 1)

## Global Constraints

- Python standard library only; `tools/scenes/keep.py` is not edited (spec §3.2 step 1, ruling 15).
- Nothing under `.github/` changes and `docs/dforge/gates.md` stays as it is: the CI wiring is R7's and the gate R8's (spec §2, A13).
- No change under `src/` or to the runner's C# code (`tests/Darkraise.Win32UI.Scenes/*.cs`).
- `tests/Darkraise.Win32UI.Scenes/results.jsonl` is only appended to; no task rewrites or reorders its lines (spec §3.1).
- A ceiling changes only in a commit the owner approved; no test compares `budgets.json` with `propose` over the whole results file (spec §3.1, A2).
- Tool tests live in `tools/tests/test_scenes.py`, run by `python3 -m unittest discover -s tools/tests -v` on every push; they never build or run `dotnet` (the file's `StubDotnetTestCase` puts a logging stub first on the path).
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call (dforge's `dr_native_path`, `plugins/dforge/scripts/lib/native-path.sh`), and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`. In `tools/scenes.sh` the existing `winpath` helper of `tools/lib.sh` (`cygpath -w`) converts paths handed to `python3`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Do instead: import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Do instead: write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Do instead: use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- The Integration check exits non-zero today for failures foreign to this epic: the tool tests carried four foreign failures at `af84cd6f8` (`test_data_base_exit_acceptance` A18, `test_data_postgres_sweep_acceptance` a27, `test_jpeg_codec_acceptance` a1, `test_simple_generate` `test_deterministic_and_covering`, as recorded by the ratchet and start-gate epics), and the core host has known foreign failures (Git A12, imaging a29 among them). A failure in a test this plan added or changed is this plan's; every other one is recorded in the ledger and not fixed.

## Contracts

- **Module:** `tools/scenes/budget.py`, executable as `python3 tools/scenes/budget.py <command> ...` and importable by tests through `importlib.util.spec_from_file_location` (as `load_keep()` in `tools/tests/test_scenes.py` does). Before `import keep` it puts its own directory first on `sys.path`, so both ways find `keep.py`.
- **`BUDGETED`**: a dict in catalog order (`keep.DEFAULT_FRAMES`'s order) of scene id to a tuple of counters: `cards-50` → `("frame", "action")`, `list-scroll` → `("frame",)`, `animation` → `("frame",)`, `code-edit-10mb` → `("frame", "action")`, `grid-sort-100k` → `("frame", "action")`.
- **`DEFAULT_BUDGETS`**: `<repository root>/tests/Darkraise.Win32UI.Scenes/budgets.json`, the root being two directories above `budget.py`.
- **`ceiling(median) -> float`**: `Decimal(str(median)) * Decimal("1.2")`, quantized to `Decimal("0.1")` with `ROUND_CEILING`, returned as `float`. `ceiling(10.0) == 12.0`, `ceiling(10.01) == 12.1`.
- **`ceilings(reports) -> dict`**: for a non-empty list of report dicts, `{scene: {counter: ceiling(highest median of that counter across the reports)}}` over `BUDGETED`, scenes in catalog order and counters in `BUDGETED` order.
- **`Refused`**: the exception every refusal raises inside `budget.py`; `main` turns it into one standard-error line `budget refused: <reason>` and exit 2. A `keep.Refused` from `keep.read_report` or `keep.check` is caught and its message reused unchanged. `main` also catches any other `Exception` and exits 2 with `budget refused: <type>: <message>`, so no error exits 1.
- **Report values** (spec §3.2 step 2): every budgeted counter of every scene holds `{"median": <int or float, not bool, >= 0>}`, and `processor` is a `str` whose `strip()` is non-empty.
- **Budgets file validity** (spec §3.1): a JSON object with exactly the keys `schema` (== 1) and `machines` (an object). Each machine's set has exactly the keys `goals`, `processors` and optionally `fallback`. `goals` and every `ceilings` hold exactly the scene ids of `BUDGETED`, each exactly its `BUDGETED` counters, each an int or float (not bool) `> 0`. `processors` is an object (possibly empty) of name to `{lines, ceilings}` with exactly those two keys, and so is `fallback`. Every `lines` is a non-empty list of ints (not bool) `>= 1`, strictly ascending.
- **`check` command:** `python3 tools/scenes/budget.py check <report.json> [--budgets FILE]`. Order: read and `keep.check` the report; validate report values; read and validate the whole budgets file; pick the machine's set; pick `processors[report["processor"]]`, else `fallback`, else refuse. Only after every refusal point has passed is anything printed, to standard output:
  - line 1: `ceilings: <processor>` or `ceilings: fallback (no set for <processor>)`;
  - one line per scene in catalog order and counter in `BUDGETED` order: `<scene> <counter> median <m:.3f> ceiling <c:.1f> <within|over> goal <g:.1f> <met|missed>`, `within` when `median <= ceiling` and `met` when `median <= goal`, compared unrounded;
  - `goals: met` or `goals: missed <n>`;
  - `budget: within` or `budget: over <n>`, followed by ` (fallback)` when the fallback's ceilings were used.
  - Exit 0 when no counter is over its ceiling, 1 when one or more are, 2 for bad usage or a refusal (`usage: budget.py check <report.json> [--budgets FILE] | budget.py propose <results.jsonl> --machine NAME [--from-line N]` on standard error for bad usage).
- **`propose` command:** `python3 tools/scenes/budget.py propose <results.jsonl> --machine NAME [--from-line N]`. Reads lines `N` (default 1) to the end, numbering every line of the file from 1. A blank line is skipped with `skipped line <n>: blank`; a line that is not JSON, fails `keep.check`, fails the report-value rule, or names another machine is skipped with `skipped line <n>: <reason>` on standard error (another machine's line reads `skipped line <n>: machine <name>`). Prints to standard output `json.dumps({"processors": {...}, "fallback": {...}}, indent=2)` and a newline: `processors` holds, in ordinal order of processor name, an entry `{"lines": [...], "ceilings": ceilings(those reports)}` for each processor with at least two lines read; `fallback` is `{"lines": [...], "ceilings": ceilings(every report read)}`. Exit 0; 2 for bad usage (`N` not an integer or below 1 included), an unreadable file, or no line read.
- **`tools/scenes.sh`** (spec §3.4): new flag `--budget`; `--from FILE` needs exactly one of `--keep` and `--budget`. Budgets file: `${DARKRAISE_SCENES_BUDGETS:-tests/Darkraise.Win32UI.Scenes/budgets.json}`, passed as `--budgets "$(winpath ...)"`. Bad usage, exit 2, before any build, on standard error:
  - `--from FILE needs --keep or --budget`;
  - `--keep and --budget cannot be combined`;
  - `--budget runs every scene at its default frame count: drop the scene ids, --frames and --jit` (with `--budget`, no `--from`, and any of scene ids, `--frames`, `--jit`);
  - `--budget needs --machine NAME: the report names the machine` (with `--budget`, no `--from`, `GITHUB_ACTIONS` not `true`, no `--machine`); this rule runs before the off-Windows refusal, so it is tested on Linux;
  - `--budget needs python3 on the path`.
  `--budget --from FILE` runs `budget.py check` on that file on any system and exits with its code. After a Windows run that exited 0, `--budget` checks `$OUT/scenes.json` and exits with check's code; after a non-zero run it checks nothing and exits with the runner's code.

## Assumptions (evidence)

- `keep.check(report)` raises `keep.Refused` with a readable reason and returns `None` on a whole default NativeAOT run; it checks schema, build, machine, scene ids, `failed`, `frames` and `warmup` only (`tools/scenes/keep.py`, `def check`, read 2026-12-10).
- `keep.DEFAULT_FRAMES` lists the five scene ids in catalog order, and `test_default_counts_match_the_catalog` already holds it equal to `SceneCatalog.cs` (`tools/tests/test_scenes.py`, read 2026-12-10).
- `tests/Darkraise.Win32UI.Scenes/results.jsonl` holds ten hosted lines; processors by line: Family 25 Model 17 on 1, 2, 6, 10; Family 26 Model 2 on 3, 5; Family 25 Model 1 on 4, 7, 8, 9; lines 2 to 10 carry commit `4066ca4e4f3ac48571251b9fb5af6cad911e4d15` (python one-off over the file, 2026-12-10; committed in `64fe9b355`).
- The existing scenes tests pass with ten lines: `python3 -m unittest tools.tests.test_scenes tools.tests.test_frame_counters_fixed_scenes_acceptance` ran 31 tests OK on 2026-12-10.
- `tools/scenes.sh` refuses `--from` without `--keep` today with `--from FILE needs --keep`, and `test_keep_usage` asserts only that `--keep` appears in that message (`tools/tests/test_scenes.py`, `def test_keep_usage`), so the new message `--from FILE needs --keep or --budget` keeps it passing.
- `tools/lib.sh` defines `winpath` (`cygpath -w` with a pass-through fallback) and `ON_WINDOWS` (read 2026-12-10).
- The after-run path of `tools/scenes.sh --budget` (checking `$OUT/scenes.json` after a zero exit, the runner's code after a non-zero one) has no suite test: it needs a real Windows run with `dotnet`, which the tool tests never start. It is three lines beside the `--keep` after-run path, which is untested the same way; R7's CI epic runs it on the hosted runner.
- A blank line in `results.jsonl` is reported by `propose` as `skipped line <n>: blank` rather than ignored, so every line number the file holds is accounted for (plan review round 1); `keep.py` never writes one.
- The test helper `report()` in `tools/tests/test_scenes.py` builds a whole default report with every frame median 6.0, every action median 2.5, processor `Example CPU` and machine `hosted`; tests of `check` therefore write their own budgets file rather than use the committed one (ruling 6).

## Task index

1. budget.py check
2. budget.py propose
3. The hosted budgets
4. scenes.sh --budget and documents

---

### Task 1: budget.py check

**Files:**
- Create: `tools/scenes/budget.py`
- Test: `tools/tests/test_scenes.py`

**Interfaces:**
- Consumes: `keep.check`, `keep.Refused`, `keep.DEFAULT_FRAMES` (`tools/scenes/keep.py`, unchanged).
- Produces: Contracts **Module**, **`BUDGETED`**, **`DEFAULT_BUDGETS`**, **`Refused`**, **Report values**, **Budgets file validity**, **`check` command**.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

A new class `ScenesBudgetCheckTests(unittest.TestCase)` in `tools/tests/test_scenes.py`, with three module-level helpers that Task 4 reuses: `load_budget()` (as `load_keep()`), `budgets(ceiling=10.0, goal=8.0, processors=("Example CPU",), fallback=True)` that builds a valid budgets object for machine `hosted` with every budgeted counter at those values (each set's `lines` `[1, 2]`), and `run_check(directory, report, budgets)` that writes the report and the budgets to that directory and runs `python3 tools/scenes/budget.py check <report> --budgets <file>` as a subprocess (timeout 60).

- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_within` (integration): given `report()` and `budgets(ceiling=10.0, goal=8.0)`, asserts exit 0, standard error empty, and standard output exactly: `ceilings: Example CPU`, then the eight lines `cards-50 frame median 6.000 ceiling 10.0 within goal 8.0 met`, `cards-50 action median 2.500 ceiling 10.0 within goal 8.0 met`, `list-scroll frame median 6.000 ceiling 10.0 within goal 8.0 met`, `animation frame median 6.000 ceiling 10.0 within goal 8.0 met`, `code-edit-10mb frame median 6.000 ceiling 10.0 within goal 8.0 met`, `code-edit-10mb action median 2.500 ceiling 10.0 within goal 8.0 met`, `grid-sort-100k frame median 6.000 ceiling 10.0 within goal 8.0 met`, `grid-sort-100k action median 2.500 ceiling 10.0 within goal 8.0 met` in that order, then `goals: met`, then `budget: within` (A5); fails today because `budget.py` does not exist.
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_fallback` (integration): given `report()` and `budgets(processors=())` with a fallback, asserts line 1 `ceilings: fallback (no set for Example CPU)`, the last line `budget: within (fallback)` and exit 0 (A6).
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_over_one_ceiling` (integration): given `report()` with `grid-sort-100k` frame median 10.5 and `budgets(ceiling=10.0, goal=20.0)`, asserts the line `grid-sort-100k frame median 10.500 ceiling 10.0 over goal 20.0 met`, the last line `budget: over 1`, exit 1 (A7).
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_equal_is_within_and_met` (integration): given `report()` with `cards-50` frame median 10.0 and `budgets(ceiling=10.0, goal=10.0)`, asserts its line ends `ceiling 10.0 within goal 10.0 met` and exit 0 (spec §3.2 step 5).
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_rounding_does_not_hide_over` (integration): given `report()` with `list-scroll` frame median 3.93 and a budgets object whose `list-scroll` frame ceiling is 3.9, the other ceilings 10.0 and every goal 8.0, asserts the line `list-scroll frame median 3.930 ceiling 3.9 over goal 8.0 met` and exit 1 (ruling 9).
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_goal_missed_alone_passes` (integration): given `report()` with every frame median set to 4.0 except the `cards-50` frame median left at 6.0 (the action medians stay 2.5) and `budgets(ceiling=10.0, goal=5.0)`, asserts that line ends `goal 5.0 missed`, the line `goals: missed 1`, the last line `budget: within`, exit 0 (A8).
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_refusals` (integration, one `subTest` per row): each row is a report change or a budgets change; asserts exit 2, standard output empty, and standard error exactly one line beginning `budget refused: `. Rows (A9): `build` `jit`, whose standard error is exactly `budget refused: build is 'jit': only a NativeAOT build is kept` (keep.py's reason unchanged, ruling 15); a report path that does not exist, whose standard error begins `budget refused: cannot read `; one scene with `frames` 3; `animation` removed; `code-edit-10mb` with `failed` true; `machine` `owner-pc` (no set); `processor` `Other CPU` with `budgets(processors=("Example CPU",), fallback=False)`; `processor` key deleted; `processor` `""`; `processor` `"  "`; `grid-sort-100k` action `median` deleted; `cards-50` frame `median` `"6"`; `cards-50` frame `median` `true`; `cards-50` frame `median` `-1`; budgets path that does not exist; budgets file holding `not json`; `schema` 2; `goals` without `animation`; a `ceilings` without `cards-50` `action`; a `ceilings` with `list-scroll` `action`; a ceiling `0`; a goal `-1`; a ceiling `"10"`; a ceiling `true`; an extra key `note` in the machine set; an extra key in a processor entry; `lines` `[]`; `lines` `[2, 1]`; `lines` `[0]`; a second machine `other` whose set lacks `goals` (ruling 8).
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_usage` (integration): no arguments, `check` without a report, and `check r.json --budgets` without a value each exit 2 with `usage:` on standard error.
- `tools/tests/test_scenes.py::ScenesBudgetCheckTests::test_budgeted_matches_the_catalog` (unit): asserts `list(load_budget().BUDGETED)` equals the scene ids `re.findall(r'new SceneDefinition\("([a-z0-9-]+)", (\d+),', ...)` reads from `SceneCatalog.cs` (as `test_default_counts_match_the_catalog` reads them), and `BUDGETED["cards-50"] == ("frame", "action")`, `BUDGETED["list-scroll"] == ("frame",)`, `BUDGETED["animation"] == ("frame",)`, `BUDGETED["code-edit-10mb"] == ("frame", "action")`, `BUDGETED["grid-sort-100k"] == ("frame", "action")` (A11).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes.ScenesBudgetCheckTests -v`
Expected: FAIL or ERROR on every test: `tools/scenes/budget.py` does not exist.

- [ ] **Step 3: Implement**

1. `tools/scenes/budget.py` (report read with `keep.read_report`) with a module docstring in `keep.py`'s style (usage lines, exit codes), `sys.path.insert(0, <its own directory>)`, `import keep`, and the Contracts' `BUDGETED`, `DEFAULT_BUDGETS` and `Refused`.
2. A report check that calls `keep.check` (re-raising `keep.Refused` as `Refused` with the same message) and then the Report values rule.
3. A budgets reader that raises `Refused` for an unreadable file, invalid JSON or any breach of Budgets file validity, naming the path of the bad value in the reason (for example `machines.hosted.fallback.ceilings.cards-50.action: not a positive number`), and validates every machine's set.
4. The `check` command exactly as Contracts' **`check` command** gives it: every refusal before the first printed line; numbers formatted `.3f` for the median and `.1f` for ceiling and goal; verdicts on unrounded values.
5. `main(argv)` parsing `check <report> [--budgets FILE]` by hand as `keep.py` does; `propose` is added in Task 2 (until then the word `propose` is bad usage). `Refused` → `budget refused: <reason>` on standard error, exit 2; any other `Exception` → `budget refused: <type>: <message>`, exit 2. `if __name__ == "__main__": sys.exit(main(sys.argv[1:]))`. Mark the file executable (`chmod +x`, `git add --chmod=+x`).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes -v`
Expected: PASS, the existing scenes tests included.

- [ ] **Step 5: Commit**

```bash
git add tools/scenes/budget.py tools/tests/test_scenes.py
git commit -m "feat(scenes): check a scenes report against budgets"
```

### Task 2: budget.py propose

**Files:**
- Modify: `tools/scenes/budget.py`
- Test: `tools/tests/test_scenes.py`

**Interfaces:**
- Consumes: Contracts **`BUDGETED`**, **Report values**, **`Refused`** (Task 1); `keep.check`.
- Produces: Contracts **`ceiling(median)`**, **`ceilings(reports)`**, **`propose` command**.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

A new class `ScenesBudgetProposeTests(unittest.TestCase)` in `tools/tests/test_scenes.py` that writes a results file of `report()` lines (each `json.dumps(..., separators=(",", ":"))`) to a temporary directory and runs `python3 tools/scenes/budget.py propose <file> --machine hosted [...]` (timeout 60).

- `tools/tests/test_scenes.py::ScenesBudgetProposeTests::test_ceiling_rounding` (unit): asserts `ceiling(10.0) == 12.0`, `ceiling(10.01) == 12.1`, `ceiling(3.66) == 4.4`, `ceiling(176.554) == 211.9`, `ceiling(0.0) == 0.0` (A10); fails today because `ceiling` is not defined.
- `tools/tests/test_scenes.py::ScenesBudgetProposeTests::test_per_processor_and_fallback` (integration): given five lines — 1 and 3 `processor` `A` with `cards-50` frame medians 10.0 and 11.0, 2 and 4 `processor` `B` with every median 6.0/2.5 as `report()` builds it, 5 `processor` `C` with `cards-50` frame median 20.0 — asserts exit 0, that standard output parses as JSON with keys `processors` and `fallback` only, `processors` keys `["A", "B"]` in that order (C has one line), `processors.A.lines == [1, 3]`, `processors.A.ceilings["cards-50"]["frame"] == 13.2`, `processors.B.lines == [2, 4]`, `processors.B.ceilings["cards-50"]["frame"] == 7.2`, `processors.B.ceilings["cards-50"]["action"] == 3.0`, `fallback.lines == [1, 2, 3, 4, 5]`, `fallback.ceilings["cards-50"]["frame"] == 24.0`, every `ceilings` holding exactly the `BUDGETED` scenes and counters, and standard error empty (A10).
- `tools/tests/test_scenes.py::ScenesBudgetProposeTests::test_skipped_lines` (integration): given line 1 a valid `hosted` report, line 2 `not json`, line 3 a `jit` report, line 4 a report with `machine` `owner-pc`, line 5 a report whose `cards-50` frame median is `"x"`, line 6 blank, line 7 a valid `hosted` report, asserts exit 0, `fallback.lines == [1, 7]`, and standard error holding exactly five lines beginning `skipped line 2: `, `skipped line 3: `, `skipped line 4: machine owner-pc`, `skipped line 5: `, and the line `skipped line 6: blank` (A10, ruling 10).
- `tools/tests/test_scenes.py::ScenesBudgetProposeTests::test_from_line` (integration): given ten valid lines of one processor, `--from-line 3` gives `fallback.lines == [3, 4, 5, 6, 7, 8, 9, 10]` and that processor's `lines` the same; `--from-line 11` exits 2 (no line left); `--from-line 0`, `--from-line -1` and `--from-line x` exit 2 with `usage:` on standard error (A15).
- `tools/tests/test_scenes.py::ScenesBudgetProposeTests::test_propose_refusals` (integration): a results path that does not exist exits 2 with `budget refused: ` on standard error; a file of only `jit` lines exits 2 with `budget refused: ` and its `skipped line` lines on standard error; `propose` without `--machine` exits 2 with `usage:`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes.ScenesBudgetProposeTests -v`
Expected: FAIL or ERROR on every test: `ceiling` is undefined and `propose` is bad usage.

- [ ] **Step 3: Implement**

1. `ceiling(median)` and `ceilings(reports)` as Contracts gives them (`decimal.Decimal`, `ROUND_CEILING`).
2. The `propose` command as Contracts' **`propose` command** gives it, reusing Task 1's report check (keep check plus Report values) for each line and grouping by `processor` in ordinal order; `--from-line` parsed by hand (an integer `>= 1`, else bad usage).
3. `main` dispatches `propose`; the usage line names both commands.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/scenes/budget.py tools/tests/test_scenes.py
git commit -m "feat(scenes): propose ceilings from kept reports"
```

### Task 3: The hosted budgets

**Files:**
- Create: `tests/Darkraise.Win32UI.Scenes/budgets.json`
- Test: `tools/tests/test_scenes.py`

**Interfaces:**
- Consumes: Contracts **Budgets file validity**, **`ceilings(reports)`**, **`propose` command**, **`check` command** (Tasks 1 and 2).
- Produces: `tests/Darkraise.Win32UI.Scenes/budgets.json`, the file `DEFAULT_BUDGETS` names.

**Items:** 1
**Depends on:** Task 1, Task 2
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

A new class `ScenesHostedBudgetsTests(unittest.TestCase)` in `tools/tests/test_scenes.py` whose `setUp` reads the committed `tests/Darkraise.Win32UI.Scenes/budgets.json` and `results.jsonl`, so every test errors while `budgets.json` is missing.

- `tools/tests/test_scenes.py::ScenesHostedBudgetsTests::test_file_is_valid_and_shaped` (unit): asserts that `budget.py check` on line 1 of `results.jsonl` (written to a temporary file) with the default budgets exits 0 or 1 but not 2 (the committed file is valid), that the file's `schema` is 1, its only machine is `hosted`, its `processors` keys are exactly `AMD64 Family 25 Model 1 Stepping 1, AuthenticAMD`, `AMD64 Family 25 Model 17 Stepping 1, AuthenticAMD` and `AMD64 Family 26 Model 2 Stepping 1, AuthenticAMD`, with `lines` `[4, 7, 8, 9]`, `[1, 2, 6, 10]` and `[3, 5]` respectively, and `fallback.lines == [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]` (A1); fails today because `budgets.json` does not exist.
- `tools/tests/test_scenes.py::ScenesHostedBudgetsTests::test_goals` (unit): asserts `goals` equal `{"cards-50": {"frame": 16.7, "action": 16.7}, "list-scroll": {"frame": 16.7}, "animation": {"frame": 16.7}, "code-edit-10mb": {"frame": 16.7, "action": 16.7}, "grid-sort-100k": {"frame": 16.7, "action": 100}}` (A4).
- `tools/tests/test_scenes.py::ScenesHostedBudgetsTests::test_ceilings_follow_their_lines` (unit): for the fallback and each processor entry, every named line of `results.jsonl` passes `keep.check` and the Report values rule, names `hosted` and, for a processor entry, that processor; and the entry's `ceilings` equal `ceilings(<those reports>)` (A2). Nothing reads lines the entry does not name, so a kept line appended later changes no outcome.
- `tools/tests/test_scenes.py::ScenesHostedBudgetsTests::test_first_ten_lines` (unit): asserts the first ten lines of `results.jsonl` pass `keep.check` with machine `hosted`, and lines 2 to 10 carry commit `4066ca4e4f3ac48571251b9fb5af6cad911e4d15` (A3).
- `tools/tests/test_scenes.py::ScenesHostedBudgetsTests::test_spec_table` (unit): asserts the committed ceilings equal spec §3.5's table: Family 25 Model 17 `cards-50` frame 150.4 and action 138.8, `list-scroll` frame 4.4, `animation` frame 7.0, `code-edit-10mb` frame 33.5 and action 13.0, `grid-sort-100k` frame 3.9 and action 49.0; Family 26 Model 2: 109.8, 100.6, 2.6, 5.4, 24.9, 8.5, 3.3, 36.2; Family 25 Model 1 and fallback: 211.9, 197.3, 5.1, 9.1, 36.8, 13.3, 5.1, 61.8 (the ceilings the owner approved at the spec review).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes.ScenesHostedBudgetsTests -v`
Expected: ERROR on every test: `budgets.json` does not exist.

- [ ] **Step 3: Implement**

1. Run `python3 tools/scenes/budget.py propose tests/Darkraise.Win32UI.Scenes/results.jsonl --machine hosted` and check its numbers against spec §3.5's table; a difference stops the task (it is a defect in Task 2 or in the table, ruled before anything is committed).
2. Write `tests/Darkraise.Win32UI.Scenes/budgets.json`: `{"schema": 1, "machines": {"hosted": {"goals": <A4's goals>, "processors": <propose's processors>, "fallback": <propose's fallback>}}}`, two-space indent, `\n` line ends, one trailing newline.
3. Run `budget.py check` on each of the ten lines of `results.jsonl` (each written to a temporary file) and confirm every one prints `budget: within` (a line on its own processor's set) and exits 0; record the ten outcomes in the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Scenes/budgets.json tools/tests/test_scenes.py
git commit -m "test(scenes): set the hosted scene budgets"
```

### Task 4: scenes.sh --budget and documents

**Files:**
- Modify: `tools/scenes.sh`
- Modify: `tests/Darkraise.Win32UI.Scenes/README.md`
- Modify: `CLAUDE.md` (the `tools/scenes.sh` line under Build Commands)
- Test: `tools/tests/test_scenes.py`

**Interfaces:**
- Consumes: Contracts **`check` command** (Task 1), `budgets.json` (Task 3).
- Produces: Contracts **`tools/scenes.sh`**.

**Items:** 1
**Depends on:** Task 1, Task 3
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

A new class `ScenesBudgetScriptTests(StubDotnetTestCase)` in `tools/tests/test_scenes.py`, writing reports and a budgets file to its temporary directory and setting `DARKRAISE_SCENES_BUDGETS` to that file and `DARKRAISE_SCENES_RESULTS` to a temporary results path in `self.env`.

- `tools/tests/test_scenes.py::ScenesBudgetScriptTests::test_budget_from_file` (integration): with `budgets(ceiling=10.0, goal=8.0)` (Task 1's helper), `tools/scenes.sh --budget --from <report()>` exits 0 and its standard output ends with `budget: within`; with the `grid-sort-100k` frame median at 10.5 it exits 1 and ends with `budget: over 1`; with a `jit` report it exits 2 and standard error holds `budget refused: `; in every case `dotnet` was not called (the stub's log does not exist) (A12); fails today because `--budget` is an unknown option.
- `tools/tests/test_scenes.py::ScenesBudgetScriptTests::test_budget_usage` (integration, one `subTest` per row): each exits 2, does not call `dotnet`, creates no results file, and its standard error contains the given text: `--from <r>` → `--from FILE needs --keep or --budget`; `--keep --budget --from <r>` → `--keep and --budget cannot be combined`; `--keep --budget` → `--keep and --budget cannot be combined`; `--budget cards-50` → `--budget runs every scene at its default frame count`; `--budget --frames 3` → the same text; `--budget --jit` → the same text (A12, ruling 5). `--budget` with `GITHUB_ACTIONS` removed from `self.env` → `--budget needs --machine NAME`. On a system other than Windows, `--budget --machine x` exits 2 with `scenes=true` on standard error (the existing off-Windows refusal), and `dotnet` is not called.
- `test_keep_usage` (existing) keeps passing unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes.ScenesBudgetScriptTests -v`
Expected: FAIL: `--budget` is refused as `unknown option: --budget`.

- [ ] **Step 3: Implement**

1. `tools/scenes.sh`: the header comment gains the `--budget` lines (usage, `--budget --from FILE` on any system, `DARKRAISE_SCENES_BUDGETS`, the exit codes) and `-h` still prints the whole header (adjust its `sed -n` range). Parse `--budget`; then, before anything else runs, the usage rules of Contracts' **`tools/scenes.sh`** in this order: `--from` without either flag, `--keep` with `--budget`, `python3` missing, `--budget` with scene ids, `--frames` or `--jit` and no `--from`, `--budget` without `--machine` outside CI and no `--from`. `--budget --from FILE` runs `python3 tools/scenes/budget.py check "$(winpath "$FROM")" --budgets "$(winpath "$BUDGETS")"` and exits with its code, before the off-Windows refusal. The `--budget` machine rule reads `GITHUB_ACTIONS` itself (CI's machine is always `hosted`), so it runs before the off-Windows refusal. After the run, when the runner exited 0 and `--budget` was given, check `$OUT/scenes.json` the same way and exit with check's code.
2. `tests/Darkraise.Win32UI.Scenes/README.md`: a `Budgets` section as spec §3.6 gives it — the file and its machine, processor and fallback sets, the two counters, ceiling (enforced) and goal (reported), `lines`, `check` and `propose` (`--from-line`), `tools/scenes.sh --budget`, how a new machine's or processor's set is added, what to do with a report over its ceiling on unchanged code (dispatch again; an over report is not kept unless the owner rules it the new baseline; a ceiling is raised only by the owner; a processor whose reports exceed the fallback gets a set from two kept reports and `propose`, approved by the owner; the gate's rerun rule is R8's), and how a ceiling comes down after a scene gets faster (kept runs of the faster commit and `propose --from-line <the first of them>`, approved by the owner).
3. `CLAUDE.md`: the `tools/scenes.sh` line under Build Commands shows `[--budget]` in its synopsis and adds "`--budget` checks the run's report, or with `--from` a downloaded one on any system, against `tests/Darkraise.Win32UI.Scenes/budgets.json` through `tools/scenes/budget.py`". No other line of `CLAUDE.md` changes.
4. Run `git diff --stat 4066ca4e4 HEAD -- .github docs/dforge/gates.md` and confirm it prints nothing (A13); record it in the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_scenes -v`
Expected: PASS.
Run: `bash .dforge/sdd/2026-12-10-performance-budgets/integration-check.sh`
Expected: no failure outside the foreign set named in Global Constraints.

- [ ] **Step 5: Commit**

```bash
git add tools/scenes.sh tools/tests/test_scenes.py tests/Darkraise.Win32UI.Scenes/README.md CLAUDE.md
git commit -m "feat(scenes): check budgets from tools/scenes.sh"
```
