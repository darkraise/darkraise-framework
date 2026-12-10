# Start gate Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Check R1 of the framework improvement programme with one gate script, `tools/gates/start_gate.py`: each epic spec committed on a branch that held `master` (read from master's reflog), and no change to a media- or data-owned `src/` folder before the owner confirms that programme finished; declare it as gate 11 and add the start rules to `CLAUDE.md`.

**Architecture:** One Python script with two modes. `--start` checks that `HEAD` holds `master` and runs the owned-folder check; the default mode (the merge gate) runs the owned-folder check, then the spec check, which reads the roadmap and its registers from `HEAD`, finds each unmerged epic spec's first commit, and compares it with master's reflog entry just before that commit. Confirmations live in a tracked text file. Tests build throwaway repositories with controlled commit and reflog times.

**Tech Stack:** Python 3 standard library and `git` (2.47 on the dev host), `unittest` (`tools/tests`), Markdown (`docs/dforge/gates.md`, `CLAUDE.md`).

**Spec:** docs/dforge/specs/2026-12-10-start-gate-design.md

**Execution:** inline — `claude --model opus --effort high` — Task 3 scores 7 (it changes `docs/dforge/gates.md`, read by three programmes' merges)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `bash .dforge/sdd/2026-12-10-start-gate/integration-check.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-10 — dforge:judge-opus — executability 16 / coherence 17 / coverage 18 / assumptions 17 (round 1)

## Global Constraints

- Python standard library and `git` only, like `tools/gates/conformance_pending.py` and `tools/gates/fuzz_floor.py`; every `git` call has a timeout (the existing scripts use 120 s).
- The script writes nothing: no file, ref or reflog changes, in either mode.
- `master` means the local branch `refs/heads/master`. `GATES_BASE` is not read.
- The roadmap, the registers and `tools/gates/finished-programmes.txt` are read from `HEAD` (`git show HEAD:<path>`), never from the working tree; the owned-folder check reads committed changes only.
- Owned folders are exactly the programme spec's §5 `src/` list (C5); test folders are not owned.
- Gate 11 stays last; gates 1 to 10 and the existing sentence of the requirement-prefix paragraph of `gates.md` are unchanged.
- No change to the media or data programmes' folders, worktrees or flows.
- Commits are local; no push (`CLAUDE.md` Standing Rules). Commit subjects follow `<type>(<scope>): <subject>`, at most 50 characters.
- Windows Git Bash (uncovered): a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash (uncovered): the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash (uncovered): files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash (uncovered): `awk -v name=value` processes backslash escapes in the value. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash (uncovered): Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme. Do instead: `import(pathToFileURL(path).href)`.
- macOS (uncovered): BSD `sed -i` requires a suffix argument. Do instead: write a temporary file and `mv` it over the original.
- macOS (uncovered): BSD `date` has no `date -d`. Do instead: `date -r <epoch>`, or compute in awk or Node.
- macOS (uncovered): BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **C1 Command line.** `python3 tools/gates/start_gate.py [--start] [--repo <path>]`. `--repo` defaults to the repository holding the script (`Path(__file__).resolve().parents[2]`). Any other argument is an `argparse` error (exit 2).
- **C2 Output.** Findings and green lines go to stdout, one per line. Shas are full 40-hex. Times are UTC, `YYYY-MM-DDTHH:MM:SSZ`.
  - `--start` green: `start gate: ready (<p> changed paths)`.
  - default green: `start gate: met (<j> specs judged, <s> skipped, <p> changed paths)`, where `<j> + <s>` is the number of epic specs the registers name (C6) and `<p>` the number of changed paths (C5).
  - `master <sha> is not in HEAD: merge master first` (`--start` only; `<sha>` is master's commit).
  - `owned: <path> (<programme>, not confirmed finished)`.
  - `owned: <n> paths under <programme>, confirmed <date> "<words>"` (one line per confirmed programme the run relied on, both modes).
  - `spec <path>: first commit <sha> at <time> lacks master <sha>, there since <time>` (default only; the second time is the reflog entry's).
  - Order: the `master … merge master first` line (`--start`), then `owned:` lines in path order, then the confirmation lines (media, then data), then (default mode) `spec` lines in spec path order, then the green line only when nothing failed.
- **C3 Exit codes.** 0 green; 1 at least one finding; 2 the gate cannot judge, with one line `start_gate: <cause>` on stderr. Exit 2 wins over 1, and every finding found before the cause is still printed. Causes, both modes: `no master branch`; `tools/gates/finished-programmes.txt line <n>: <reason>` (malformed). Default mode only: `master's reflog has no entry before <time> (<spec path>)`; `cannot read <path> at HEAD`; `no epic spec named in the programme's registers`; `<spec path> is not in HEAD's history`. The owned-folder check runs before the spec check.
- **C4 `tools/gates/finished-programmes.txt`.** Blank lines and lines starting with `#` are ignored. Every other line matches `^(media|data) (\d{4}-\d{2}-\d{2}) "([^"]+)"$` with a real calendar date; anything else, or a second line for the same programme, is malformed (reason names it: `unknown programme`, `bad date`, `missing quotes`, `duplicate programme <name>`; any other mismatch reads `expected <programme> <YYYY-MM-DD> "<words>"`). The tracked file holds only a `#` header saying what a line means, its format, and that a line is added only at the owner's request. Module function `parse_confirmations(text: str) -> dict[str, tuple[str, str]]` (programme → (date, words)) raises `GateError` whose text is `line <n>: <reason>`; `main` adds the `tools/gates/finished-programmes.txt ` prefix of C3.
- **C5 Owned folders and changed paths.** Changed paths: `git diff --no-renames --name-only <merge-base> HEAD`, `<merge-base>` from `git merge-base master HEAD`. Prefixes: media `src/Darkraise/Imaging/`, `src/Darkraise.Win32UI/Imaging/`, `src/Darkraise.Imaging.Editor/`; data `src/Darkraise/Data/`, `src/Darkraise.DataProvider.EFCore`, `src/Darkraise.Jobs.EFCore/`.
- **C6 Epic specs.** The roadmap `docs/dforge/roadmaps/framework-improvement.md`, read from `HEAD`: the `Register` column of its milestone table names the registers. In each register's item table, every `Assigned` cell (third column) whose text is a path under `docs/dforge/specs/` ending `.md` is an epic spec (duplicates counted once).
- **C7 Spec check.** Judged: first commit in `master..HEAD`, and path not in the tree of the gate's first commit (the oldest commit in `HEAD`'s history adding `tools/gates/start_gate.py`; no such commit, no skip on this ground). First commit: among the commits of `master..HEAD` whose diff adds the path (`git log --diff-filter=A`, renames detected so a rename counts as the add of its new path), the earliest by committer time. Master then: the newest entry of master's reflog with time strictly before that committer time. Pass: that master commit is an ancestor of the first commit or equal to it.
- **C8 Module names** shared by Tasks 1 and 2: `GateError` (exit 2), `git(repo, *args) -> str`, `parse_confirmations` (C4), `owned_findings(repo, confirmations) -> (findings: list[str], notes: list[str], changed: int)`, `main(argv) -> int`.
- **C9 Test fixture.** `tools/tests/test_start_gate.py` builds each repository in a `tempfile.TemporaryDirectory` with `git init -b master` (`-b main` for the repository that must have no `master`), with `user.name`/`user.email` set by `-c` or the repository config, `GIT_COMMITTER_DATE` and `GIT_AUTHOR_DATE` set per commit and per ref update so commit and reflog times are exact, and runs the script by `subprocess.run([sys.executable, SCRIPT, "--repo", dir, ...], timeout=60)`.

## Assumptions (evidence)

- `GIT_COMMITTER_DATE` sets the time of the reflog entry a commit or `git update-ref -m` writes: probe run 2026-12-10 with git 2.47.3 in a scratch repository printed `master@{2026-01-02T10:00:00Z}: probe` and `master@{2026-01-01T10:00:00Z}: commit: b`.
- Master's reflog is shared by every worktree and reaches 2026-10-08 (spec, Riskiest assumption; `git reflog show --date=iso-strict master`, 149 entries, 2026-12-10).
- On the current stack the owned-folder check finds 0 paths (`git diff --no-renames --name-only $(git merge-base master HEAD) HEAD -- <C5 prefixes>`, 2026-12-10), and the registers name seven epic specs, all skipped once the gate lands (six in `master` or in the gate commit's tree, plus this epic's spec, committed in `203cd35ae` before the gate): the gate's first real run is expected to print `start gate: met (0 specs judged, 7 skipped, <p> changed paths)`.
- The roadmap's milestone table has a `Register` column (`docs/dforge/roadmaps/framework-improvement.md`: `| M | Name | Exit criteria | Register | State | Note |`), each register's third column is `Assigned`, M1 names 2 specs and M2 names 5, and this epic's own register `2026-12-10-start-gate.md` is not named by the roadmap (read 2026-12-10; confirmed by the plan review).
- Three tests pin the gate list: `tools/tests/test_gates_manifest.py` (`TITLES`, the bare-requirement regex in `test_manifest_shape`), `tools/tests/test_gates_declared_acceptance.py` (`test_a1_gates_md_is_tracked_and_declares_valid_gates`, two regexes) and `tools/tests/test_data_gates_acceptance.py` (`range(1, 11)`, the title list, `assertEqual(10, len(whys))`, `PREFIX_LINE`, the bare regex in `test_a2_…`); read 2026-12-10.
- The Integration check exits non-zero today for failures foreign to this epic: at `593e42617` the tool tests fail `test_data_base_exit_acceptance` A18, `test_data_postgres_sweep_acceptance` a27, `test_jpeg_codec_acceptance` a1 and `test_simple_generate` `test_deterministic_and_covering` (`.dforge/suites/1796803848-1796268.log`), and the core host has known foreign failures (Git A12, imaging a29 among them). A failure in a test this plan added or changed is this plan's; every other one is recorded in the ledger and not fixed.

## Task index

1. The start mode and the owned-folder check
2. The merge gate's spec check
3. Gate 11, its pinned tests and the CLAUDE.md rules

---

### Task 1: The start mode and the owned-folder check

**Files:**
- Create: `tools/gates/start_gate.py`
- Create: `tools/gates/finished-programmes.txt`
- Create: `tools/tests/test_start_gate.py`

**Interfaces:**
- Consumes: none
- Produces: C1, C2 (`--start` lines, `owned:` lines), C3 (both-mode causes), C4, C5, C8, C9

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

All in `tools/tests/test_start_gate.py`, class `StartModeTests`, each building a repository per C9 with `master` and a branch checked out as `HEAD`:

- `test_ready_when_head_holds_master` (integration): `HEAD` one commit ahead of `master`, touching `README.md`; `--start` exits 0 and stdout is exactly `start gate: ready (1 changed paths)`; fails today because the script does not exist.
- `test_refuses_when_master_is_ahead` (integration): `master` has a commit `HEAD` lacks; `--start` exits 1 and stdout's first line is `master <master's full sha> is not in HEAD: merge master first`.
- `test_owned_path_fails` (integration, one subTest per row): the branch adds a file under each of `src/Darkraise/Imaging/`, `src/Darkraise.Win32UI/Imaging/`, `src/Darkraise.Imaging.Editor/` (media), `src/Darkraise/Data/`, `src/Darkraise.DataProvider.EFCore.Sqlite/`, `src/Darkraise.Jobs.EFCore/` (data); `--start` exits 1 and prints `owned: <path> (<programme>, not confirmed finished)`.
- `test_moved_out_of_owned_folder_fails` (integration): `master` holds `src/Darkraise/Data/X.cs`; the branch moves it to `src/Darkraise/Other/X.cs` unchanged; `--start` exits 1 and prints `owned: src/Darkraise/Data/X.cs (data, not confirmed finished)`.
- `test_unowned_paths_pass` (integration, one subTest per row): files under `tests/Darkraise.Tests/Imaging/`, `tests/Darkraise.Imaging.Testing/`, `tests/Darkraise.Tests/Data/`, `src/Darkraise/DataProvider/`, `src/Darkraise/Jobs/Storage/Database/`; `--start` exits 0.
- `test_confirmation_passes_and_is_printed` (integration): the branch changes `src/Darkraise/Data/X.cs` and commits `tools/gates/finished-programmes.txt` holding `data 2026-12-10 "data is done"`; exit 0, stdout holds `owned: 1 paths under data, confirmed 2026-12-10 "data is done"` and ends with `start gate: ready (2 changed paths)`.
- `test_confirmation_must_match_and_be_committed` (integration, two subTests): (a) a committed line `media 2026-12-10 "x"` with a change under `src/Darkraise/Data/`; (b) the `data` line written to the working tree only, not committed; both exit 1 with the `owned:` line for the data path.
- `test_malformed_confirmations_exit_2` (unit, one subTest per row, calling `parse_confirmations` imported from the script): `video 2026-12-10 "x"` → `GateError` whose text holds `unknown programme`; `data 2026-13-40 "x"` → `bad date`; `data 2026-12-10 x` → `missing quotes`; two `data` lines → `duplicate programme data`; the error text starts `line <n>` with the 1-based line number. Plus one integration row: such a file committed, `--start` exits 2 and stderr is `start_gate: tools/gates/finished-programmes.txt line 1: unknown programme`.
- `test_no_master_exit_2` (integration): a repository without a `master` branch; `--start` exits 2 and stderr is `start_gate: no master branch`.
- `test_tracked_file_parses` (unit): `parse_confirmations` of the repository's own `tools/gates/finished-programmes.txt` returns `{}`.
- `test_start_writes_nothing` (integration): with an `owned:` finding and with a green run, the outputs of `git status --porcelain`, `git for-each-ref` and `git reflog show master` are identical before and after `--start`.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_start_gate -v` from the repository root (or `python3 -m unittest discover -s tools/tests -p test_start_gate.py -v`)
Expected: FAIL or ERROR on every test: the script and the confirmations file do not exist.

- [ ] **Step 3: Implement**

1. `tools/gates/start_gate.py`: a module docstring in the style of `conformance_pending.py` (usage line of C1, the exit codes of C3); `GateError`, `git()` (subprocess with `timeout=120`, raising `GateError` on failure), `parse_confirmations` (C4), `owned_findings` (C5: merge-base, `--no-renames` diff, prefix match per programme, against the confirmations dict it is given), and `main(argv)` with `argparse` (`--start`, `--repo`). `--start`: `master` must exist (`git rev-parse --verify --quiet refs/heads/master`), else `GateError("no master branch")`; `git merge-base --is-ancestor master HEAD` decides the first line of C2; then `main` reads `HEAD:tools/gates/finished-programmes.txt` (absent at `HEAD`: an empty dict) and parses it, so a malformed file exits 2 after the master line is printed, and passes the dict to `owned_findings`; then the `owned:` lines and confirmation lines; exit per C3. Without `--start`, this task's `main` may exit 2 with `start_gate: default mode not yet implemented` (Task 2 replaces it).
2. `GateError` caught in `main`: print `start_gate: <cause>` to stderr, return 2 after the findings already printed.
3. `tools/gates/finished-programmes.txt`: the header of C4 only, every line starting `#`.
4. Mark the script executable (`chmod +x`); shebang `#!/usr/bin/env python3`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_start_gate.py -v`
Expected: PASS, every test of `StartModeTests`.

- [ ] **Step 5: Commit**

```bash
git add tools/gates/start_gate.py tools/gates/finished-programmes.txt tools/tests/test_start_gate.py
git commit -m "feat(gates): add the start gate's start mode"
```

### Task 2: The merge gate's spec check

**Files:**
- Modify: `tools/gates/start_gate.py` (`main`'s default mode, new spec-check functions)
- Modify: `tools/tests/test_start_gate.py` (new class `MergeModeTests`, extend `test_start_writes_nothing`)

**Interfaces:**
- Consumes: C1, C3, C4, C5, C8, C9 (Task 1)
- Produces: C2 (default lines), C3 (default-only causes), C6, C7

**Items:** 1, 2

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Class `MergeModeTests` in `tools/tests/test_start_gate.py`. Each repository holds `docs/dforge/roadmaps/framework-improvement.md` with a milestone table whose `Register` column names one or two registers, each with the item table `| # | Item | Assigned | Acceptance | State | Note |`. "The gate commit" is a commit adding `tools/gates/start_gate.py` (any content). Times are set per C9; "T" below is a fixed base time.

- `test_met_with_counts` (integration): `master` holds the roadmap, two registers, spec `a` and the gate commit; the branch, cut from `master`, adds spec `b` at T+10 (its row added to a register), and master's reflog has no move after the branch point; the default mode exits 0 with stdout exactly `start gate: met (1 specs judged, 1 skipped, 2 changed paths)` (spec `a` in `master` is skipped, `b` judged). Fails today because the default mode exits 2.
- `test_spec_miss` (integration): as above, but `master` moves to a new commit M at T+5 (`update-ref` with that time) and the branch does not hold M; exit 1 and stdout's line is `spec docs/dforge/specs/b.md: first commit <b's sha> at <T+10> lacks master <M>, there since <T+5>`.
- `test_fast_forward_after_the_spec_does_not_fail` (integration): a side branch has commits dated T+1 and T+2; the epic branch adds spec `b` at T+10 holding `master`; at T+20 `master` is fast-forwarded to the side branch (`update-ref` at T+20); exit 0 (the dates before T+10 do not matter, the reflog says master moved at T+20).
- `test_cutoff_by_the_gate_tree` (integration, two subTests): (a) spec `c` is committed on the branch at T+3 while `master` had moved at T+2 to a commit the branch lacks, and the gate commit at T+4 has `c` in its tree; `c` is skipped and the run exits 0 with `0 specs judged`; (b) spec `d` is first committed at T+12 on a side branch cut before the gate commit, lacking master's T+11 move, then merged into the epic branch; `d` is judged and the run exits 1 with its `spec` line.
- `test_epic_spec_set` (integration, three subTests): a spec path that appears only in a register's `**Covers:**` line; one in a register the roadmap does not name; one whose register row exists only in the working tree (uncommitted); the baseline is one register row naming spec `b`, committed on the branch holding `master` (judged, passing); each subTest adds one spec that lacked master, named only as described; stdout is exactly `start gate: met (1 specs judged, 0 skipped, <p> changed paths)` with `<p>` the subTest's committed path count, and the exit is 0.
- `test_merged_spec_and_head_at_master` (integration, two subTests): (a) a spec whose first commit is in `master` while master's reflog has no entry before its time is skipped and the run exits 0; (b) with one epic spec, committed in `master`, and `HEAD` at `master`'s commit, stdout is exactly `start gate: met (0 specs judged, 1 skipped, 0 changed paths)` and the exit is 0.
- `test_same_second_move_counts_after` (integration): `master` moves to M at exactly the spec commit's time T+10; the branch lacks M but holds master's previous commit; exit 0.
- `test_renamed_spec_counts_from_the_rename` (integration): spec `old.md` is added on `master` at T+1; `master` moves at T+5; the branch, holding the T+5 commit, renames it to `b.md` (named in the register) at T+10 with no content change; `b.md` is judged with first commit the rename and the run exits 0; with the branch instead lacking the T+5 move, exit 1 names the rename commit.
- `test_owned_in_default_mode` (integration): a branch with one judged, passing spec and a file under `src/Darkraise/Imaging/`; exit 1 with `owned: src/Darkraise/Imaging/<file> (media, not confirmed finished)`.
- `test_gates_base_is_ignored` (integration): one green and one red repository; for each, the default mode and `--start` are run with `GATES_BASE` unset, set to `HEAD~1`'s sha and set to `all`; stdout and exit code are identical across the three.
- `test_start_runs_no_spec_check` (integration): the repository of `test_spec_miss` after `master` has been merged into the branch again (so `HEAD` holds `master`, while spec `b`'s first commit still lacks M); `--start` exits 0 with stdout exactly `start gate: ready (2 changed paths)` (spec `b` and its register row) and the default mode exits 1 with the `spec` line.
- `test_both_findings` (integration): a spec miss and an owned path; exit 1, the `owned:` line printed before the `spec` line.
- `test_default_exit_2` (integration, one subTest per row): master's reflog expired before the judged spec's time (`git reflog expire --expire=all refs/heads/master` before the run) → stderr `start_gate: master's reflog has no entry before <time> (docs/dforge/specs/b.md)`; a register the roadmap names missing at `HEAD` → `start_gate: cannot read <register path> at HEAD`; the roadmap missing at `HEAD` → `start_gate: cannot read docs/dforge/roadmaps/framework-improvement.md at HEAD`; registers with no `docs/dforge/specs/` path → `start_gate: no epic spec named in the programme's registers`; an `Assigned` spec path never committed → `start_gate: docs/dforge/specs/x.md is not in HEAD's history`; and an owned path plus the expired reflog → exit 2 with the `owned:` line still on stdout.
- Extend `test_start_writes_nothing` to also run the default mode, with the same before and after comparison.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p test_start_gate.py -v`
Expected: `MergeModeTests` FAIL (exit 2, `default mode not yet implemented`); `StartModeTests` PASS.

- [ ] **Step 3: Implement**

1. Epic specs (C6): read the roadmap with `git show HEAD:<path>`; parse its Markdown milestone table header to find the `Register` column; read each register at `HEAD` (`cannot read …` on failure); take the third column of each item-table row; keep paths under `docs/dforge/specs/` ending `.md`, deduplicated, sorted. None at all is `GateError("no epic spec named in the programme's registers")`.
2. For each spec, in path order (C7): first commit via `git log --diff-filter=A --find-renames --format=%H%x09%ct master..HEAD -- <path>`, earliest `%ct`; if none in `master..HEAD`, check `git log --diff-filter=A --format=%H -- <path>` over `HEAD` (empty → `<path> is not in HEAD's history`; non-empty → skipped, in `master`). Gate commit: oldest of `git log --diff-filter=A --format=%H HEAD -- tools/gates/start_gate.py`; when present and `git cat-file -e <gate>:<path>` succeeds, skipped.
3. Reflog: `git reflog show --date=unix --format=%H%x09%gd refs/heads/master`, each `%gd` `master@{<unix>}`; the first entry (newest first) with time `<` the commit's `%ct`; none → `master's reflog has no entry before <time> (<path>)`. Pass when `git merge-base --is-ancestor <entry> <first>` exits 0.
4. `main` default mode: master exists (C3), owned-folder check first, then the spec check, output order and exit per C2 and C3; remove the Task 1 placeholder exit.
5. Update the module docstring's usage and exit-code lines.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p test_start_gate.py -v`
Expected: PASS, both classes.

- [ ] **Step 5: Commit**

```bash
git add tools/gates/start_gate.py tools/tests/test_start_gate.py
git commit -m "feat(gates): judge epic specs against master"
```

### Task 3: Gate 11, its pinned tests and the CLAUDE.md rules

**Files:**
- Modify: `docs/dforge/gates.md` (requirement-prefix paragraph; new `## 11. Start gate` at the end)
- Modify: `tools/tests/test_gates_manifest.py` (`TITLES`, the regex in `test_manifest_shape`, new `test_gate_11_runs_the_start_gate`)
- Modify: `tools/tests/test_gates_declared_acceptance.py` (the two regexes in `test_a1_gates_md_is_tracked_and_declares_valid_gates`)
- Modify: `tools/tests/test_data_gates_acceptance.py` (`range(1, 11)`, the title list and `assertEqual(10, len(whys))` in `test_a1_…`/`test_a2_…`, the bare regex in `test_a2_…`)
- Modify: `CLAUDE.md` (Standing Rules bullet; the `tools/gates/*.py` Build Commands line)

**Interfaces:**
- Consumes: C1, C2 (green line `start gate: met`), C4 (Tasks 1 and 2)
- Produces: gate 11 in `docs/dforge/gates.md`, as spec §2.3 gives it verbatim

**Items:** 1, 2

**Depends on:** Task 2

**Evaluation:** files 1 - spec 1 - coupling 3 - risk 2 = 7

- [ ] **Step 1: Extend the test `tools/tests/test_gates_manifest.py::test_manifest_shape`**

- `test_manifest_shape` (unit): `TITLES` ends with `"Start gate"`; fails today because `gates.md` declares ten gates.
- `test_gate_11_runs_the_start_gate` (unit, new in the same class): gate 11 is titled `Start gate`, its Command is `python3 tools/gates/start_gate.py`, Green `start gate: met`, Evidence `output`, its Applies contains `docs/dforge/roadmaps/framework-improvement.md`, its Why matches `\bframework R1\b`, and the text before `## 1.`, whitespace-squashed as `test_data_gates_acceptance.py` squashes it for `PREFIX_LINE`, contains, after the existing prefix sentence, the sentence `` `framework R<n>` are the framework improvement spec's (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`). ``; fails today because gate 11 is absent.
- The bare-requirement regexes gain `(?<!framework )` beside `(?<!data )` in `test_gates_manifest.py::test_manifest_shape`, in both regexes of `test_gates_declared_acceptance.py::test_a1_gates_md_is_tracked_and_declares_valid_gates`, and in `test_data_gates_acceptance.py`'s bare regex of `test_a2_…`; `test_data_gates_acceptance.py`'s `range(1, 11)` becomes `range(1, 12)`, its title list gains `"Start gate"` after `"NativeAOT matrix"`, and `assertEqual(10, len(whys))` becomes 11. With gate 11 absent, these fail today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_gates_manifest.py tools/tests/test_gates_declared_acceptance.py tools/tests/test_data_gates_acceptance.py -v`
Expected: FAIL in `test_manifest_shape`, `test_gate_11_runs_the_start_gate` and the two `test_data_gates_acceptance` tests that count gates.

- [ ] **Step 3: Implement**

1. `docs/dforge/gates.md`: after the sentence ending `` (`docs/dforge/specs/2026-11-28-data-module-design.md`). `` in the second paragraph, the sentence `` `framework R<n>` are the framework improvement spec's (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`). ``, wrapped at 120 columns like its neighbours; at the end of the file, gate 11 exactly as spec §2.3's fenced block, after a blank line. Gates 1 to 10 unchanged.
2. The test edits of Step 1.
3. `CLAUDE.md`, Standing Rules: one bullet, **Start gate (framework R1)**, carrying spec §2.4's four rules: run `python3 tools/gates/start_gate.py --start` before committing a framework improvement epic's spec, merge `master` on `merge master first`, stop and ask the owner on an `owned:` line (which sees only earlier epics of the stack; gate 11 checks the epic's own changes at the merge); right after the commit that first adds the spec run `python3 tools/gates/start_gate.py`, and on a `spec` line for it, while the commit is the unpushed branch tip, `git reset --soft HEAD~1`, merge `master`, commit again; run `--start` again before an amend or rebase that rewrites that commit; an unrepairable `spec` line stops the session and goes to the owner, whose ruling is recorded in the epic's register row. Build Commands: the `tools/gates/*.py` line names `start_gate.py (gate 11)` beside gates 3 and 4.
4. Run the gate on this branch: `python3 tools/gates/start_gate.py` and `python3 tools/gates/start_gate.py --start`; record both outputs in the ledger. Expected `start gate: met (0 specs judged, 7 skipped, <p> changed paths)` and `start gate: ready (<p> changed paths)`; anything else stops the task for a ruling.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools/tests/test_gates_manifest.py tools/tests/test_gates_declared_acceptance.py tools/tests/test_data_gates_acceptance.py tools/tests/test_start_gate.py -v`
Expected: PASS, apart from any test that already failed at `593e42617` for a reason outside these files (record it in the ledger).

- [ ] **Step 5: Commit**

```bash
git add docs/dforge/gates.md tools/tests/test_gates_manifest.py tools/tests/test_gates_declared_acceptance.py tools/tests/test_data_gates_acceptance.py CLAUDE.md
git commit -m "feat(gates): declare the start gate as gate 11"
```
