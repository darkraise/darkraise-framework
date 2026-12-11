# Programme gates declared Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Declare the framework programme's merge gates in `docs/dforge/gates.md`: gate 12 `Ratchet held` (no native-reference total, scene ceiling or goal rises without an owner ruling) and gate 13 `Scene budgets` (a `scenes=true` dispatch within every ceiling, one rerun for an over report), and make gate 5 apply to `src/Darkraise.Win32UI/`.

**Architecture:** Two new gate scripts in `tools/gates/` beside `conformance_pending.py` and `start_gate.py`: `ratchet_held.py` reads the two baseline files from git at a base and at `HEAD` (or every first-parent step under `--all`) by its own minimal shape and checks rises against `tools/gates/ratchet-rulings.txt`; `scene_budgets.py` wraps `tools/ci-dispatch.sh` and reads the over verdict from its stdout. The manifest, its tests and two documents name them.

**Tech Stack:** Python 3 standard library, git, `unittest`.

**Spec:** docs/dforge/specs/2026-12-11-programme-gates-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Task 4), whose floor is Opus at high effort.

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `bash .dforge/sdd/2026-12-11-programme-gates/integration-check.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-11 — dforge:judge-opus — executability 14 / coherence 16 / coverage 15 / assumptions 15 (round 1)

## Global Constraints

- Python standard library only; each new script is run as `python3 tools/gates/<name>.py` and exposes `main(argv) -> int`, called from its `__main__` block with `sys.argv[1:]` and passed to `sys.exit`.
- No change to `.github/`, `src/`, `tools/scenes/` (`budget.py` included), `tests/Darkraise.Tests/Portability/`, `tests/Darkraise.Win32UI.Scenes/budgets.json` or `tests/Darkraise.Win32UI.Scenes/Scenes/` (spec §2, A19).
- `tools/gates/ratchet-rulings.txt` is committed holding only `#` comment lines (A19).
- Gates 1 to 11 keep their titles and `Command`s; only gate 5's `Applies` and `Why` and the header's first sentence change among them (spec §3.3, A1).
- Tool tests never call the real `gh`, the real `tools/ci-dispatch.sh`, `dotnet`, or the network; git runs only in temporary repositories, except the guard of Task 3, which reads the working tree's files.
- No push and no dispatch: the spec's `Early CI: none`; the end-of-epic push and gates are the owner's.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call (dforge's `dr_native_path`, `plugins/dforge/scripts/lib/native-path.sh`), and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Do instead: import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Do instead: write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Do instead: use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- The Integration check can exit non-zero for failures foreign to this epic (earlier epics recorded tool-test failures in `test_data_base_exit_acceptance`, `test_data_postgres_sweep_acceptance`, `test_jpeg_codec_acceptance` and `test_simple_generate`, and core-host failures such as Git A12). A failure in a test this plan added or changed is this plan's; every other one is recorded in the ledger and not fixed.

## Contracts

- **Paths:** `NATIVE = "tests/Darkraise.Tests/Portability/win32ui-native-references.json"`, `BUDGETS = "tests/Darkraise.Win32UI.Scenes/budgets.json"`, `RULINGS = "tools/gates/ratchet-rulings.txt"`, `RULE_FILES = ("tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs", "tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs", "tests/Darkraise.Tests/Portability/NativeReferenceBaseline.cs")`, all repository-relative, module constants of `ratchet_held.py`.
- **`ratchet_held.py` command line:** `python3 tools/gates/ratchet_held.py [--base <sha> | --all] [--repo <path>]`; `GATES_BASE` read only when neither flag is given (`all` means `--all`, any other non-empty value a base); `--repo` defaults to the working directory. Base modes per spec §3.1 "Pairs compared": a named base gives one pair (file at base, file at `HEAD`); `--all` gives, per file, each commit of `git log --first-parent --format=%H -- <path>` (oldest first) paired with the file at `<commit>^1` (a commit with no parent compares the file with nothing, with no `^1` lookup); no base and no flag uses `git merge-base master HEAD`, and when that equals `HEAD` behaves as `--all`.
- **Values printed** are `str()` of the parsed JSON number (`5.0`, `16.7`, `100`), or `none`. Numbers compare as numbers (`6` equals `6.0`).
- **Rise:** a record of `kind` (`native`, `ceiling` or `goal`), `subject` (a tuple: `(kind_name,)`, `(machine, set, scene, counter)` or `(machine, scene, counter)`), `older`, `newer` (a number or `None`) and `commit` (the sha7 under `--all`, else `None`). Its text, after `raised: ` or `ruled: `: `native <kind> <older> -> <newer>`, `ceiling <machine> "<set>" <scene> <counter> <older> -> <newer|none>`, `goal <machine> <scene> <counter> <older> -> <newer|none>`, followed by ` at <sha7>` when `commit` is set. Task 1 builds the list of rises; Task 2 filters it through the rulings.
- **`ratchet_held.py` stdout**, in order: `note:` lines (`note: new kind <kind>` from Task 1, `note: counting rules changed: <path>` from Task 2), sorted; then one line per rise, `raised: <text>` or `ruled: <text> (<date>)`, sorted by kind in the order native, ceiling, goal, then by subject, then by commit order; then the verdict: `ratchet: held (base <sha7>)` with a base, `ratchet: held (<n> versions since <sha7>)` under `--all` (`<n>` the number of `git log --first-parent` entries over both files, `<sha7>` the oldest of them), or `ratchet: raised <n>` (`<n>` the uncovered rises). Exit 0 held, 1 raised.
- **`ratchet_held.py` refusals:** exit 2, nothing after the refusal on stdout and no `ratchet:` line, one stderr line `ratchet_held: <reason>`. Reasons: `<path> is absent at HEAD`; `<path> at <sha7>: <what is wrong>` (not JSON, or not the minimal shape of spec §3.1 "Reading": native `files` an object of objects of kind to a non-negative int, not bool; budgets `machines` an object of objects, `goals` scene to counter to positive number, `processors` an object of sets, `fallback` a set, a set an object whose `ceilings` is scene to counter to positive number); `unknown base <value>`; `base <sha7> is HEAD`; `<RULINGS> line <n>: <reason>`; `git <args>: <stderr>`.
- **Rulings file** (`RULINGS`, read with `git show HEAD:<RULINGS>`, never from the working tree; absent at `HEAD` means no rulings): UTF-8 lines, `#` lines and blank lines ignored, other lines tab-separated: `native<TAB><kind><TAB><value><TAB><YYYY-MM-DD><TAB><words>`, `ceiling<TAB><machine><TAB><set><TAB><scene><TAB><counter><TAB><value|none><TAB><YYYY-MM-DD><TAB><words>`, `goal<TAB><machine><TAB><scene><TAB><counter><TAB><value|none><TAB><YYYY-MM-DD><TAB><words>`. `<value>` is a number, `none` allowed for ceiling and goal; `<words>` non-empty. A rise is covered when a ruling has its kind, the same subject and a value equal to its `newer`.
- **`scene_budgets.py`:** `python3 tools/gates/scene_budgets.py [--repo <path>]`, `--repo` defaulting to the working directory. It runs `[<repo>/tools/ci-dispatch.sh, "--expect-step", "Fixed scenes", "--expect-step", "Scene budgets", "scenes=true"]` with the working directory `<repo>` and the inherited environment, stdout piped and echoed line by line as it arrives, stderr not captured. Over line: a stdout line where `re.search(r"budget: over [0-9]+", line)` matches. Output and exits per spec §3.2 steps 1 to 4, the exact lines `scene budgets: within`, `scene budgets: over on the first run, dispatching once more`, `scene budgets: within on the rerun (first run over)`, `scene budgets: over twice`, `scene budgets: dispatch failed (exit <rc>)`; a negative return code (a signal) prints `exit <rc>` with the negative value and exits 1.

## Assumptions (evidence)

- A raised ceiling in today's history does not exist and no native-reference total ever rose: `budgets.json` has one commit (`a6ba517a0`), and the native baseline's two commits only lowered `direct2d` 155 to 138 and `type` 274 to 155 (git log and a Python sum, 2026-12-11). So A10 holds once the script is right.
- No Win32UI file outside `Imaging/` and no scene names a namespace of spec §3.2's computed set: a Python scan of the tree on 2026-12-11 built the set (adding `Darkraise.IO*`, `Darkraise.Jobs.Storage.Database`, `Darkraise.Games.*`) and found no violation.
- `tools/tests/test_data_gates_acceptance.py::GatesManifestAcceptance` pins 11 gates (`range(1, 12)`, the titles list, `len(whys) == 11`); the start-gate epic extended it for gate 11, so Task 4 extends it for 12 and 13 (read 2026-12-11).
- `tools/tests/test_gates_declared_acceptance.py` checks only that gates are numbered contiguously from 1, so it needs no change (read 2026-12-11).
- `tools/ci-wait.sh` prints a red run's failed-step logs on stdout (`tools/ci-wait.sh:77-95`) and `ci-dispatch.sh` does not redirect it; `budget.py` prints `budget: over <n>` optionally followed by ` (fallback)` (`tools/scenes/budget.py:169`).
- `tools/tests` tests are discovered by `python3 -m unittest discover -s tools/tests`; one file runs with `-p '<file>'`.
- The acceptance statements that read the real repository (A10, A19) are written in `tools/tests/test_programme_gates_acceptance.py` (spec §3.5) by dforge:executing-plans' acceptance QA phase, which turns every `test` statement of the spec into a test after the last task, as it did for the previous epics' `test_*_acceptance.py` files.

## Task index

1. Ratchet comparison
2. Ratchet rulings and notes
3. Scene budgets gate
4. Gates declared in the manifest and documents

---

### Task 1: Ratchet comparison

**Files:**
- Create: `tools/gates/ratchet_held.py`
- Create: `tools/tests/test_ratchet_held.py`

**Interfaces:**
- Consumes: nothing from another task.
- Produces: the `ratchet_held.py` command line, base modes, Rise, stdout and refusals of Contracts (without rulings and the counting-rules note, which Task 2 adds).

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

The test module builds temporary git repositories (`git init -b master`, user name and email set per repository) and commits JSON documents at `NATIVE` and `BUDGETS`; it runs the script with `subprocess.run([sys.executable, <tools/gates/ratchet_held.py>, "--repo", <dir>, ...], env=<os.environ without GATES_BASE>)` unless a test sets `GATES_BASE`. Fixtures: native base `{"schemaVersion": 1, "files": {"A.cs": {"pinvoke": 2, "constant": 1}}}`; budgets base `{"schema": 1, "machines": {"hosted": {"goals": {"s": {"frame": 16.7}}, "processors": {"P 1": {"lines": [1], "ceilings": {"s": {"frame": 5.0}}}}, "fallback": {"lines": [1], "ceilings": {"s": {"frame": 9.0}}}}}}`. Each test below commits the base, then the change on top, and runs with `--base <base sha>` unless it says otherwise.

- `tools/tests/test_ratchet_held.py::RatchetHeldTests::test_lower_or_equal_is_held` (integration): `pinvoke` 2 to 1, ceiling 5.0 to 4.0, goal unchanged; asserts exit 0, no `raised:` line, last line `ratchet: held (base <base sha7>)`; fails today because the script does not exist.
- `::test_native_total_rise` (integration): `pinvoke` 2 to 3; asserts exit 1, a line `raised: native pinvoke 2 -> 3`, last line `ratchet: raised 1`; fails today because the script does not exist.
- `::test_ceiling_and_goal_rises` (integration, a table): ceiling `P 1` 5.0 to 6.0 gives `raised: ceiling hosted "P 1" s frame 5.0 -> 6.0`; goal 16.7 to 20 gives `raised: goal hosted s frame 16.7 -> 20`; each exit 1 with `ratchet: raised 1`; fails today because the script does not exist.
- `::test_moved_renamed_and_new_kind` (integration): `A.cs` renamed to `B.cs` with `pinvoke` 1 and a new `C.cs` with `pinvoke` 1 and `constant` 1, plus `D.cs` with `{"com": 1}`; asserts exit 0, a line `note: new kind com`, verdict `ratchet: held (base <sha7>)`; fails today because the script does not exist.
- `::test_removals_raise` (integration, a table, each case alone on the base): scene `s` removed from `P 1`'s ceilings gives `raised: ceiling hosted "P 1" s frame 5.0 -> none` (the processor keeps its own set, so the fallback does not apply); `P 1` removed gives `raised: ceiling hosted "P 1" s frame 5.0 -> 9.0` (now the fallback applies); `fallback` removed gives `raised: ceiling hosted "fallback" s frame 9.0 -> none`; the goal removed gives `raised: goal hosted s frame 16.7 -> none`; machine `hosted` removed gives exactly three `raised:` lines (`"P 1" ... -> none`, `"fallback" ... -> none`, the goal `-> none`) and `ratchet: raised 3`; each exits 1; fails today because the script does not exist.
- `::test_new_processor_set_against_fallback` (integration, a table): a new set `P 2` with `s.frame` 10.0 gives `raised: ceiling hosted "P 2" s frame 9.0 -> 10.0`, exit 1; with 8.0, exit 0 and no `raised:` line; fails today because the script does not exist.
- `::test_new_keys_lines_and_schema_held` (integration): adds machine `owner`, scene `t`, counter `action` on `s` in `P 1`, changes `lines` to `[1, 2]`, sets `schema` 2 and `schemaVersion` 2 and adds a top-level key `comment`; asserts exit 0 and verdict `ratchet: held (base <sha7>)`; fails today because the script does not exist.
- `::test_all_compares_each_first_parent_step` (integration): commits c1 (both files, base fixtures), c2 (`pinvoke` 2 to 1), c3 (`pinvoke` 1 to 2); run with `--all`, then with no flag and `GATES_BASE=all`; both print `raised: native pinvoke 1 -> 2 at <c3 sha7>` and `ratchet: raised 1`, exit 1; fails today because the script does not exist.
- `::test_all_held_counts_versions` (integration): c1 is the root commit and adds both files (compared with nothing, not a git failure), c2 (`pinvoke` 2 to 1); `--all` prints `ratchet: held (3 versions since <c1 sha7>)`, exit 0; fails today because the script does not exist.
- `::test_default_base` (integration): `master` at c1; branch `work` at c2 with `pinvoke` 2 to 3; no flag, no `GATES_BASE`: `raised: native pinvoke 2 -> 3` with no ` at ` suffix, exit 1; then `master` fast-forwarded to c2 and checked out: the same rise ends ` at <c2 sha7>` (the empty change set ran as `--all`); fails today because the script does not exist.
- `::test_base_flag_equals_env` (integration): `--base <c1>` and `GATES_BASE=<c1>` give identical stdout and exit code; fails today because the script does not exist.
- `::test_refusals` (integration, a table): `NATIVE` deleted at `HEAD`; native `files` a list at `HEAD`; budgets `machines` a list at the base; a set without `ceilings`; a ceiling `0`; `--base 0000000`; `--base HEAD`. Each exits 2, stderr's one line starts `ratchet_held: `, and no stdout line starts `ratchet:`; fails today because the script does not exist.
- `::test_file_absent_at_base_is_not_compared` (integration): the base holds only `NATIVE`, `HEAD` adds `BUDGETS`; asserts exit 0, `ratchet: held (base <sha7>)`; fails today because the script does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_ratchet_held.py' -v`
Expected: FAIL (every test: the script does not exist)

- [ ] **Step 3: Implement**

1. `tools/gates/ratchet_held.py`: argument parsing per Contracts (`--base` and `--all` mutually exclusive; `--repo`); a git helper in the shape of `tools/gates/conformance_pending.py`'s `git(repo, *args)` (raising on failure, so every git failure becomes `ratchet_held: git <args>: <stderr>` and exit 2).
2. Pair building per Contracts' base modes: resolve a named base with `git rev-parse --verify <base>^{commit}` (failure: `unknown base <value>`), refuse one equal to `HEAD`; read a version with `git show <commit>:<path>`, treating "exists on disk but not in commit" as absent (`git cat-file -e` first). `HEAD` lacking a file refuses with `<path> is absent at HEAD`.
3. Reading: parse JSON and check only the minimal shape of Contracts' refusals; ignore every other key.
4. Rules of spec §3.1 over the older version's keys: native totals per kind (and `note: new kind` for kinds only the newer side has, a note printed once per kind); effective ceilings per machine over processors named on either side plus `fallback`; goals. A newer value `None` or higher is a Rise.
5. Output per Contracts: notes, rises as `raised:` lines, verdict; exit 0 or 1. Keep rise building in a function that returns the list, so Task 2 can filter it.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p 'test_ratchet_held.py' -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/gates/ratchet_held.py tools/tests/test_ratchet_held.py
git commit -m "feat(gates): compare ratchet baselines with the base"
```

### Task 2: Ratchet rulings and notes

**Files:**
- Modify: `tools/gates/ratchet_held.py`
- Create: `tools/gates/ratchet-rulings.txt`
- Modify: `tools/tests/test_ratchet_held.py`

**Interfaces:**
- Consumes: Task 1's Rise list and output (Contracts).
- Produces: the rulings file and the `ruled:` and `note: counting rules changed:` lines of Contracts.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

A new class `RatchetRulingsTests` in `tools/tests/test_ratchet_held.py`, reusing Task 1's repository helper; the rulings file is committed at `RULINGS` with the change it rules on, unless a case says otherwise.

- `::RatchetRulingsTests::test_ruling_covers_a_rise` (integration, a table): `native\tpinvoke\t3\t2026-12-11\tOwner: allowed` with `pinvoke` 2 to 3 prints `ruled: native pinvoke 2 -> 3 (2026-12-11)`; `ceiling\thosted\tP 1\ts\tframe\t6\t2026-12-11\tok` with 5.0 to 6.0 prints `ruled: ceiling hosted "P 1" s frame 5.0 -> 6.0 (2026-12-11)`; `goal\thosted\ts\tframe\tnone\t2026-12-11\tok` with the goal removed prints `ruled: goal hosted s frame 16.7 -> none (2026-12-11)`; each exits 0 with verdict `ratchet: held (base <sha7>)`; fails today because rulings are not read.
- `::test_ruling_with_another_value_does_not_cover` (integration): a native ruling of value 4 with `pinvoke` 2 to 3 leaves `raised: native pinvoke 2 -> 3`, no `ruled:` line, and exit 1; it passes before this task too, and pins that matching is by value, which an implementation matching the subject alone would break.
- `::test_ruling_under_all` (integration): history c1, c2 (`pinvoke` 2 to 1), c3 (1 to 2) and a ruling `native\tpinvoke\t2\t...`; `--all` prints `ruled: native pinvoke 1 -> 2 at <c3 sha7> (<date>)` and `ratchet: held (...)`, exit 0; fails today because rulings are not read.
- `::test_comments_blank_and_absent_file` (integration): a file of only `# ...` lines and blank lines, and no file at all, each leave a rise raised with exit 1 and exit no 2; it passes before this task too, and pins that comment and blank lines are skipped and an absent file means no rulings, which a parser refusing them would break.
- `::test_malformed_rulings` (integration, a table): a line with three fields, a first field `width`, a date `11-12-2026`, a value `abc`, a native value `none`, empty words; each exits 2 with stderr `ratchet_held: tools/gates/ratchet-rulings.txt line <n>: ` followed by a reason, `<n>` the 1-based line number; fails today because the file is not read.
- `::test_counting_rules_note` (integration): with `--base`, a change to `tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs` alone prints `note: counting rules changed: tests/Darkraise.Tests/Portability/Win32UINativeReferences.cs` before the verdict and exits 0; with that change and `pinvoke` 2 to 3 it exits 1; under `--all` the same history prints no `note: counting rules changed` line; fails today because notes are not computed.
- `::test_uncommitted_ruling_does_not_cover` (integration): a matching native ruling written to the working tree but not committed leaves `raised: native pinvoke 2 -> 3` and exit 1; fails today only through Task 2's code reading the working tree, so it pins that the file is read at `HEAD`.
- `::test_committed_rulings_file_has_no_ruling` (unit): the repository's own `tools/gates/ratchet-rulings.txt` exists and every line is blank or starts with `#`; fails today because the file does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_ratchet_held.py' -v`
Expected: FAIL in `test_ruling_covers_a_rise`, `test_ruling_under_all`, `test_malformed_rulings`, `test_counting_rules_note` and `test_committed_rulings_file_has_no_ruling`; the three pinning cases and `RatchetHeldTests` PASS

- [ ] **Step 3: Implement**

1. Rulings parsing per Contracts: read `git show HEAD:<RULINGS>` as UTF-8 when present at `HEAD`; validate each non-comment line's field count by kind, the date with `datetime.date.fromisoformat`, the value as a number (or `none` for ceiling and goal), non-empty words; a failure refuses with `tools/gates/ratchet-rulings.txt line <n>: <reason>`.
2. Coverage: a rise matching a ruling's kind, subject and value (numeric equality, `none` matching `None`) prints `ruled: <text> (<date>)` in place of `raised:` and does not count toward `ratchet: raised <n>`; the verdict is held when no uncovered rise remains.
3. Notes: with a base (not `--all`), each of `RULE_FILES` whose blob differs between the base and `HEAD` (`git diff --quiet <base> HEAD -- <path>` exit 1) prints `note: counting rules changed: <path>`; notes never change the exit code.
4. `tools/gates/ratchet-rulings.txt`: comment lines only, stating the format of Contracts' rulings file, that a line is added only with the owner's words quoted from the epic's register, and that gate 12 of `docs/dforge/gates.md` reads it.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p 'test_ratchet_held.py' -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/gates/ratchet_held.py tools/gates/ratchet-rulings.txt tools/tests/test_ratchet_held.py
git commit -m "feat(gates): accept owner-ruled ratchet rises"
```

### Task 3: Scene budgets gate

**Files:**
- Create: `tools/gates/scene_budgets.py`
- Create: `tools/tests/test_scene_budgets_gate.py`

**Interfaces:**
- Consumes: nothing from another task; `tools/ci-dispatch.sh`'s command line and exits as they are.
- Produces: the `scene_budgets.py` command line, lines and exits of Contracts.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

The dispatch tests create a temporary directory holding an executable fake `tools/ci-dispatch.sh` (bash) that appends one line per call to `calls.log`: its arguments joined by a tab, then a tab and the value of `CI_DISPATCH_BRANCH`, then, for call `<k>` (counted by the log's lines), prints the file `out-<k>.txt` to stdout and `err-<k>.txt` to stderr when present and exits with the code in `rc-<k>.txt`. The script is run with `subprocess.run([sys.executable, <tools/gates/scene_budgets.py>, "--repo", <dir>], capture_output=True, text=True, env=<os.environ plus CI_DISPATCH_BRANCH=feat/x>)`. The over line used is `scenes\tScene budgets\t2026-12-11T10:00:00.0000000Z budget: over 2 (fallback)`.

- `tools/tests/test_scene_budgets_gate.py::SceneBudgetsGateTests::test_within` (integration): call 1 prints `run ok` and exits 0; asserts one call whose argument list is exactly `["--expect-step", "Fixed scenes", "--expect-step", "Scene budgets", "scenes=true"]` with `CI_DISPATCH_BRANCH` `feat/x`, stdout holds `run ok` before the last line `scene budgets: within`, exit 0; fails today because the script does not exist.
- `::test_over_then_within` (integration): call 1 prints the over line and exits 1, call 2 exits 0; asserts two calls with identical arguments, stdout holds `scene budgets: over on the first run, dispatching once more` then `scene budgets: within on the rerun (first run over)` as the last line, exit 0; fails today because the script does not exist.
- `::test_over_twice` (integration): calls 1 and 2 print the over line and exit 1 (an `rc-3.txt` of 0 is present); asserts exactly two calls, last line `scene budgets: over twice`, exit 1; fails today because the script does not exist.
- `::test_other_failures_are_not_rerun` (integration, a table): call 1 exits 1 printing `step 'Scene budgets' concluded success in no job`; call 1 exits 2; call 1 exits 1 with the over line only in `err-1.txt`. Each asserts one call, last stdout line `scene budgets: dispatch failed (exit <rc>)` and that exit code; fails today because the script does not exist.
- `::test_second_dispatch_failure` (integration): call 1 over, call 2 exits 2; asserts two calls, last line `scene budgets: dispatch failed (exit 2)`, exit 2; fails today because the script does not exist.
- `tools/tests/test_scene_budgets_gate.py::ExcludedFoldersGuardTests::test_guard_reports_a_reaching_file` (unit): the test module's guard function `reaching_files(root)` builds the set from `Darkraise.Imaging`, `Darkraise.Data`, `Darkraise.Win32UI.Imaging`, then repeatedly adds the namespace (from its `namespace` declaration) of each `.cs` file under `<root>/src/Darkraise/` outside `Imaging/`, `Data/`, `bin/` and `obj/` whose text names a member (a `Darkraise(\.\w+)+` match equal to a member or starting with a member followed by `.`) until nothing is added, and returns each `.cs` file under `<root>/src/Darkraise.Win32UI/` outside `Imaging/`, `bin/` and `obj/`, or under `<root>/tests/Darkraise.Win32UI.Scenes/` outside `bin/` and `obj/`, that names a member, with the names. Given a temporary tree holding `src/Darkraise/IO/A.cs` (`namespace Darkraise.IO;` and `using Darkraise.Imaging;`) and `tests/Darkraise.Win32UI.Scenes/S.cs` (`using Darkraise.IO;`), it asserts the result is exactly `S.cs` with `Darkraise.IO`; given the same tree without the `using` in `S.cs`, an empty result; fails today because the guard is not written.
- `::test_scenes_reach_no_excluded_namespace` (unit): `reaching_files(<repository root>)` is empty, and the set it built holds `Darkraise.IO` (so the walk ran over the real tree); fails today because the guard is not written.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_scene_budgets_gate.py' -v`
Expected: FAIL (the script and the guard do not exist)

- [ ] **Step 3: Implement**

1. `tools/gates/scene_budgets.py` per Contracts: a `dispatch(repo)` that starts the process with `subprocess.Popen(..., stdout=PIPE, text=True)`, writes each stdout line to `sys.stdout` and flushes as it arrives, and returns the return code and whether an over line was seen.
2. `main(argv)`: parse `--repo`; first dispatch; branch per spec §3.2 steps 2 to 4; at most two dispatches; a negative return code exits 1 after printing `scene budgets: dispatch failed (exit <rc>)`.
3. Guard: `reaching_files(root)` lives in the test module and returns the built set beside the result; the script has no guard code.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p 'test_scene_budgets_gate.py' -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/gates/scene_budgets.py tools/tests/test_scene_budgets_gate.py
git commit -m "feat(gates): dispatch the scene budgets with one rerun"
```

### Task 4: Gates declared in the manifest and documents

**Files:**
- Modify: `docs/dforge/gates.md`
- Modify: `tools/tests/test_gates_manifest.py`
- Modify: `tools/tests/test_data_gates_acceptance.py`
- Modify: `tests/Darkraise.Win32UI.Scenes/README.md`
- Modify: `CLAUDE.md`

**Interfaces:**
- Consumes: the two scripts' command lines and output lines (Contracts), from Tasks 1 to 3.
- Produces: gates 12 and 13 and the gate 5 change of spec §3.1 to §3.3.

**Items:** 1
**Depends on:** Task 1, Task 2, Task 3
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_gates_manifest.py::GatesManifestTests::test_manifest_shape`**

- `test_manifest_shape` (unit): `TITLES` gains `Ratchet held` and `Scene budgets`; fails today because the manifest holds 11 gates.
- `tools/tests/test_gates_manifest.py::GatesManifestTests::test_gate_12_holds_the_ratchet` (unit): gate 12's `Command` is `python3 tools/gates/ratchet_held.py`, `Applies` is `always`, `Evidence` is `output`, its `Green` contains `ratchet: held` and `tools/gates/ratchet-rulings.txt`, its `Why` contains `framework R5` and `framework R6`; fails today because gate 12 does not exist.
- `::test_gate_13_dispatches_the_scene_budgets` (unit): gate 13's `Command` is `python3 tools/gates/scene_budgets.py`, `Evidence` is `output`, it has no `Known-flaky` field, its `Green` contains `scene budgets: within` and `scene budgets: within on the rerun (first run over)`, the backticked paths of its `Applies` (every `` `...` `` span, in order) equal exactly `src/Darkraise.Win32UI/`, `src/Darkraise.Win32UI/Imaging/`, `src/Darkraise/`, `src/Darkraise/Imaging/`, `src/Darkraise/Data/`, `src/Darkraise.Win32UI.Generators/`, `tests/Darkraise.Win32UI.Scenes/`, `tools/scenes/`, `tools/scenes.sh`, `.github/workflows/ci.yml`, `Directory.Build.props`, `tests/Directory.Build.props`, `global.json`, and its `Why` contains `over twice`, `framework R6` and `framework R7`; fails today because gate 13 does not exist.
- `::test_gate_5_covers_win32ui` (unit): the header's whitespace-squashed text contains `Gates 5, 6 and 13 are evaluated on a pushed`; gate 5's `Applies` contains `src/Darkraise.Win32UI/` and `src/Darkraise.Win32UI.Generators/`; its `Why` contains `framework R5`, `framework R7` and `gate 13`; fails today because neither is written.
- `tools/tests/test_data_gates_acceptance.py::GatesManifestAcceptance::test_a1_manifest_declares_nine_gates_with_the_prefix_line_and_its_tool_tests_pass` and `::test_a2_each_data_requirement_and_each_bare_requirement_is_named_in_a_why`: `range(1, 12)` becomes `range(1, 14)`, the titles list gains `Ratchet held` and `Scene budgets`, `len(whys)` 11 becomes 13; they fail once the manifest holds 13 gates unless extended, and nothing else in the file changes.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_gates_manifest.py' -v`
Expected: FAIL (`test_manifest_shape` and the three new tests)

- [ ] **Step 3: Implement**

1. `docs/dforge/gates.md`: the header's `Gates 5 and 6 are evaluated on a pushed` becomes `Gates 5, 6 and 13 are evaluated on a pushed`; gate 5's `Applies` lists `src/Darkraise.Win32UI/` and `src/Darkraise.Win32UI.Generators/` after `src/Darkraise/`; gate 5's `Why` ends with the sentence of spec §3.3; gates 12 and 13 appended verbatim from spec §3.1 and §3.2 (their fenced manifest blocks, whose `Why` lines name `framework R5 and framework R6` and `framework R6 and framework R7`).
2. `tools/tests/test_data_gates_acceptance.py`: only the three pins above.
3. `tests/Darkraise.Win32UI.Scenes/README.md` per spec §3.4: §Budgets' sentence "The merge gate's rerun rule is its own (R8)." becomes the gate 13 rule and the rulings-file sentence; §In CI's "The dispatch is what a gate runs" names gate 13 and `tools/gates/scene_budgets.py`.
4. `CLAUDE.md`'s `tools/gates/*.py` line adds `ratchet_held.py (gate 12, rulings in ratchet-rulings.txt)` and `scene_budgets.py (gate 13)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p 'test_gates_manifest.py' -v && python3 -m unittest discover -s tools/tests -p 'test_data_gates_acceptance.py' -v && python3 -m unittest discover -s tools/tests -p 'test_gates_declared_acceptance.py' -v && python3 tools/gates/ratchet_held.py --all`
Expected: PASS for the three files, and the script prints `ratchet: held (` and exits 0

- [ ] **Step 5: Commit**

```bash
git add docs/dforge/gates.md tools/tests/test_gates_manifest.py tools/tests/test_data_gates_acceptance.py tests/Darkraise.Win32UI.Scenes/README.md CLAUDE.md
git commit -m "docs(gates): declare the ratchet and scene budget gates"
```
