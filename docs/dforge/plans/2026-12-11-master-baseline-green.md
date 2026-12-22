# Master Baseline Green Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make master's own suites green (core xUnit host, framework host, tool tests) so gate 5 measures the branch it gates again.

**Architecture:** Each red test is fixed at its root cause. Epic-scoped acceptance checks that diff a pinned base to `HEAD` are bounded to their own epic's range; the Mimetype test asserts the runtime-independent outcome and gains a direct test of `ReadCapped`; Git A12 is reproduced and fixed at whichever of two hypotheses holds; the tool tests get an exact filter, an epic range, a narrowed suppression guard and a skip for unfetched LFS inputs.

**Tech Stack:** C# (.NET 10, xUnit v3 in `Darkraise.Tests`, `Darkraise.Testing` in `Darkraise.Core.Tests`), Python 3 `unittest` (tools/tests), git.

**Spec:** docs/dforge/specs/2026-12-11-master-baseline-green-design.md

**Execution:** inline — `claude --model opus --effort high` — highest total 5 (Tasks 2, 3, 4, 6); Opus for Task 2, which reproduces a timing-dependent failure

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none
**Plan review:** 2026-12-11 — dforge:judge-opus — executability 11 / coherence 13 / coverage 15 / assumptions 12 (round 1)

## Global Constraints

- Work in place on `feat/framework-improvement` in `/root/repositories/darkraise-framework-improvement`; commits are local; `ALLOW_PUSH=1 git push origin feat/framework-improvement` only in Task 8 (the `feat/**` exception of CLAUDE.md's Standing Rules).
- Every build, publish or direct test executable run is wrapped by hand: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout <s> <command>`; `tools/test.sh` caps itself. Raw `dotnet` builds pass `--disable-build-servers`; never run `dotnet build-server shutdown` from this linked worktree (it ends other sessions' servers).
- Never run two test suites at once on the dev host (earlyoom kills concurrent suites).
- A10: no test this epic touches is deleted or given a `Skip` to turn green, beyond Task 7's skip of an unfetched LFS input that names the fetch; a changed assertion is named with its reason in the commit body.
- A fix is made at the root cause; a test is changed only where the spec (§3) shows the test, not the product, is wrong.
- `tests/Darkraise.Tests` never writes `using Darkraise.Testing;`; `tests/Darkraise.Core.Tests` runs on `Darkraise.Testing` (README: `src/Darkraise.Testing/README.md`).
- `csharpier format <files>` (standalone CLI, printWidth 130) on every C# file changed, except the QA acceptance files `*-qa.acceptance.cs`, which the owner keeps out of csharpier (webp-codec register row 85): format only the lines you add there by hand to the file's style.
- Windows Git Bash: A native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Do instead: convert the path with `cygpath -m` before the call.
- Windows Git Bash: The same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Do instead: normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: Files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Do instead: pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Do instead: pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Do instead: import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Do instead: write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Do instead: use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Do instead: resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Epic range.** The work an epic did, as `(B, C)` plus its own paths: `B` is the base the QA file already pins (`QaRepo.Base`, `Sq.Base`, `WebPBase`, `GifQa.BaseSha`, `BASE`), `C` is the epic's end commit named in the Assumptions table below. The epic's own paths are `git log --first-parent --no-merges --name-only --format= B..C`: the files its own commits touched, so the `Merge branch 'master' into <epic>` commits and whatever they carried are excluded however the epic later reached master. A check bounded to its epic range diffs `git diff B C -- <its own paths that fall under the check's roots>` (never `HEAD`) and reads file contents with `git show C:<path>` (never the working tree). Each file stores `C` as a full 40-character constant beside its base constant, with a one-line comment naming the commit's subject.
- **Unfetched LFS input.** A file whose first line is `version https://git-lfs.github.com/spec/v1`. A tool test that needs such a file skips with the message `LFS objects not fetched: git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"`.

## Assumptions (evidence)

- Push run 48716320869's Linux job (149751755380) holds every CI failure this plan fixes; its runtime is 10.0.16 and SDK 10.0.405 (log read 2026-12-11). The dev host runs 10.0.15 (`dotnet --list-runtimes`, 2026-12-11).
- Row 3's cause (the runtime cuts a stored entry at its declared size) is unverified — Task 1 verifies it.
- Row 5's cause (hypothesis a: the consumer runs after the outer slot is released; b: a throwing trace listener swallows the warning) is unverified — Task 2 verifies it.
- The tool-test failures were read from dev-host runs on 2026-12-11 (spec §3.4): `test_data_postgres_sweep_acceptance` a27 `(4, 0, 0, 4)`, `test_data_base_exit_acceptance` A18 `0 != 1`, `test_jpeg_codec_acceptance` a1 105 LFS pointers, `test_simple_generate` `basn6a08.png is a Git LFS pointer`, `core_suite_migration_acceptance.py` A3/A4/A7/A9.
- CI's Tool tests step runs before .NET is set up and after `git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"` (`.github/workflows/portable-tests.yml:60-72`).
- `fork-look.acceptance.cs` already bounds its check by `PlanBase`/`PlanTip` (`tests/Darkraise.Core.Tests/fork-look.acceptance.cs:104-135`).
- The spec records `Early CI: none`; Task 8's push is the final push run A9 names, not an early run, and the feat/** push is allowed by CLAUDE.md's Standing Rules.

- Epic end commits `C` (`git log --grep "complete <slug>" master`, 2026-12-11): png-apng `4543d5f3e` (docs(plans): complete png-apng, 2026-12-03), simple-formats `d4a6e7dbf` (2026-12-09), webp-codec `7366ff5fb` (2026-12-07), data-base-exit `c2c17802d` (2026-12-06), core-suite-migration's last code commit is `MIGRATED = 2a6771a25` in `tools/tests/core_suite_migration_acceptance.py` (its comment: "The migration's last commit"). gif-codec has no completion commit: `C` is the second parent of `a9f07b16d Merge branch 'auto/gif-codec'` — unverified that it holds every gif commit; Task 4 verifies it with `git log --first-parent --no-merges --oneline <base>..a9f07b16d^2` naming gif work only. Merges into master are not used: `fb6c367da` and `92f3510b2` are first-parent merges on master but bring epic commits that master's first parent already held (2026-12-11 ancestry check), so a merge's `(M^1, M)` is not a reliable range.
- `GitRunner.RunStreamingAsync`'s contract (`src/Darkraise/Git/Execution/GitRunner.cs`, the comment above it): "a git run it starts while git runs belongs to this run's slot, so it is admitted at once and traced". A consumer called after git exited is outside the run by contract, so A12 under hypothesis (a) is a test fault and Task 2 fixes the test.
- Review scores 11-15 (round 1, borderline on executability, coherence and assumptions): every Important finding was fixed in place; the depth's cap is 2 and no score was 8 or below, so no second round runs.

## Task index

1. Mimetype rejection on any runtime
2. Git Ep04 A12 in the framework host
3. Bound png-apng a27 and simple-formats a29 to their epic ranges
4. Bound the webp and gif QA checks to their epic ranges
5. Core suite migration acceptance on the current tree
6. Data tool tests: the sweep filter and the ledger range
7. Tool tests skip unfetched LFS inputs
8. Push run and corpus dispatch

---

### Task 1: Mimetype rejection on any runtime

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Formats/MalformedCorpusTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 3

**Depends on:** none

**Evaluation:** files 0 - spec 2 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Formats/MalformedCorpusTests.cs::MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard`**

First verify the cause. Download the .NET 10.0.16 runtime for linux-x64 into a private directory (not the installed one), build `tests/Darkraise.Tests` (Debug, capped, `--disable-build-servers`), and run `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter-method "*MimetypeDeclaresUndersized*"` twice: with the installed runtime (expect pass) and with `DOTNET_ROOT=<private dir>` (expect the CI message `Not a .dfp: unexpected mimetype content.`). If 10.0.16 does not reproduce it, stop and send the difference up the ruling ladder: the spec's cause is wrong.

- `MalformedCorpusTests.cs::MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard` (integration, extended): given `mimetype-declares-undersized.dfp`, asserts a `FileFormatException` whose message contains `mimetype` (case-insensitive) and `engine.Store.Pool.ResidentBytes == 0`, without asserting `exceeds`; renamed to `MimetypeDeclaresUndersized_IsRejected` with its comment rewritten to say the runtime cuts a stored entry at its declared size on 10.0.16 and returns the whole entry on 10.0.15, so the message depends on the runtime; fails today on 10.0.16 because it asserts `exceeds`.
- `MalformedCorpusTests.cs::ReadCapped_RefusesAStreamThatProducesMoreThanTheCap` (unit, new): given a stream whose first `Read` fills the buffer with 64 KiB and whose second `Read` throws `InvalidOperationException("read past the cap")`, `DfpReader.ReadCapped(stream, 256, "mimetype")` throws `MalformedFileException` with message `'mimetype' exceeds the 256-byte cap.` and `Read` was called exactly once; show it catches the guard's removal by deleting the guard line temporarily (the test then fails on the `InvalidOperationException`, at once), then restore it.

- [ ] **Step 2: Run the tests to verify the extended one fails on 10.0.16**

Run (capped): `DOTNET_ROOT=<private dir> tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter-class "Darkraise.Imaging.Tests.Formats.MalformedCorpusTests"`
Expected: on 10.0.16 the fixture test FAILS on its `exceeds` assertion; the `ReadCapped` test FAILS with the guard line deleted.

- [ ] **Step 3: Implement**

1. In the fixture test, drop the `exceeds` assertion and keep the `mimetype` and resident-bytes assertions; rename as above; rewrite the comment above it (the `DfpReader.cs:177` paragraph) to the runtime-dependent explanation.
2. Add the `ReadCapped` test with a private endless stream class in the same file (counts `Read` calls). `DfpReader.ReadCapped` is `internal static`, and `src/Darkraise/Darkraise.csproj` grants internals to `Darkraise.Tests`.
3. Do not change `DfpReader`.

- [ ] **Step 4: Run the tests to verify they pass**

Run (capped): the Step 2 command with and without `DOTNET_ROOT=<private dir>`.
Expected: PASS on both runtimes.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Formats/MalformedCorpusTests.cs
git commit -m "test(imaging): reject the undersized mimetype on any runtime"
```
Body: the runtime change (10.0.16 cuts a stored entry at its declared size), the dropped `exceeds` assertion and why, the new direct `ReadCapped` test.

### Task 2: Git Ep04 A12 in the framework host

**Files:**
- Modify: `tests/Darkraise.Core.Tests/Git/ep04-git-process-execution.acceptance.cs`
- Modify: `tests/Darkraise.Core.Tests/Git/GitTraceTests.cs`
- Modify: `tests/Darkraise.Core.Tests/Git/m1-framework-hardening.acceptance.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 4, 5

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Core.Tests/Git/ep04-git-process-execution.acceptance.cs::a12_no_deadlock_for_log_loops_and_in_flow_runs`**

Build `tests/Darkraise.Core.Tests` in Release (capped, `--disable-build-servers`) and run `tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests --filter a12_no_deadlock` ten times, then the Git namespace, then the full host with `--not-trait Category=Timing`, then `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build -- --coverage --filter a12_no_deadlock`. Record each result. If none fails on the dev host, add temporary instrumentation (not committed) that records, in A12's nested call, whether `GitProcessScheduler`'s flow slot is set and released, and run under `taskset -c 0-1` to change timing. Decide:
- (a) holds when the nested call sees no unreleased flow slot (the outer git exited and its slot was released before the consumer ran);
- (b) holds when the flow slot is unreleased and the warning is traced but a throwing listener stopped `Trace.TraceWarning` before A12's listener.
If neither holds, stop and send the evidence up the ruling ladder.

- `ep04-git-process-execution.acceptance.cs::a12_no_deadlock_for_log_loops_and_in_flow_runs` (integration, existing): passes ten consecutive filtered runs, one full host run and one `--coverage` run; fails today in CI with `Assert.Single() Failure: The collection did not contain any items` at the `QA12-nested` warning assertion.

- [ ] **Step 2: Run the test to verify it fails**

Run: the reproduction from Step 1 that failed (the command and count recorded there).
Expected: FAIL as in CI, or the instrumentation showing the condition of (a) or (b).

- [ ] **Step 3: Implement**

1. Under (a): the product is right by contract (`RunStreamingAsync`'s comment: "a git run it starts while git runs belongs to this run's slot"); the test's premise is wrong. A12's outer run becomes a git that writes output and then keeps running until the nested run is done: `cat-file --batch` with `StandardInputStream` set to a test-gated stream that yields the line `HEAD\n` and then blocks until the consumer's nested run has returned, then ends. The consumer's first call starts the nested run while `cat-file` is still running; every existing assertion (`outer.Success`, `nestedDone`, exactly one `QA12-nested` warning, slots freed) stays. Files: `ep04-git-process-execution.acceptance.cs` only.
2. Under (b): A12's warning listener is inserted first (`Trace.Listeners.Insert(0, listener)`), so a throwing listener later in the list cannot stop it; if that does not make the reproduction pass, the classes that install a throwing listener (`GitTraceTests` in `GitTraceTests.cs`, the class of `m1-framework-hardening.acceptance.cs`) join A12's `Ep04Acceptance` collection. Files: `ep04-git-process-execution.acceptance.cs`, and the two others only in the second case.
3. `GitTrace.Warning` keeps swallowing listener exceptions (hardening A1 pins it).

- [ ] **Step 4: Run the test to verify it passes**

Run (capped): `darkraise-core-tests --filter a12_no_deadlock` ten times; the full host once with `--not-trait Category=Timing`; the `--coverage` run once; then `tools/test.sh --project core TestingPlatformToolingAcceptance` (a10, A7 of the spec).
Expected: all PASS; a10 passes.

- [ ] **Step 5: Commit**

Under (a) or (b) with the insert only:
```bash
git add tests/Darkraise.Core.Tests/Git/ep04-git-process-execution.acceptance.cs
git commit -m "test(git): hold A12's outer run while its nested run starts"
```
Under (b) with the collection: also `git add tests/Darkraise.Core.Tests/Git/GitTraceTests.cs tests/Darkraise.Core.Tests/Git/m1-framework-hardening.acceptance.cs`, subject `test(git): isolate A12 from throwing trace listeners`. Body: the hypothesis that held, the reproduction, what changed.

### Task 3: Bound png-apng a27 and simple-formats a29 to their epic ranges

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/png-apng-qa.acceptance.cs`
- Modify: `tests/Darkraise.Tests/Imaging/simple-formats-qa.acceptance.cs`

**Interfaces:**
- Consumes: Contracts — Epic range
- Produces: none

**Items:** 1, 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `png-apng-qa.acceptance.cs::a27_every_folder_with_an_added_public_declaration_makes_cs1591_an_error`**

Ranges per Contracts: png-apng `(QaRepo.Base, 4543d5f3e)`, simple-formats `(Sq.Base, d4a6e7dbf)` (Assumptions).

- `png-apng-qa.acceptance.cs::a27_every_folder_with_an_added_public_declaration_makes_cs1591_an_error` and `::a27_every_added_public_declaration_has_a_doc_comment` (integration, existing): pass on the current tree, which holds undocumented public declarations in `src/Darkraise/Git` and `src/Darkraise/Jobs` from later epics; fail today naming `GitInvocation`, `GitProcessScheduler`, `GitRunner`, `GitSchedulerSnapshot`, `GitTree` and Jobs files.
- `png-apng-qa.acceptance.cs::a27_the_range_check_names_an_undocumented_declaration_of_its_range` (integration, new, A3): given `AddedPublicDeclarations` run over a range that does add an undocumented public declaration in a folder without the CS1591 rule (find one in history, e.g. the commit that added `GitSchedulerSnapshot`; record its hashes as constants), asserts the folder check reports that file; fails today because `AddedPublicDeclarations` takes no range.
- `simple-formats-qa.acceptance.cs::a29_no_project_and_no_native_import_are_added_and_the_core_is_strict` (integration, existing): passes with `tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj` present; fails today on that project.
- `simple-formats-qa.acceptance.cs::a29_the_range_check_names_a_project_its_range_adds` (integration, new, A3): given the project check run over the frame-counters range that added `Darkraise.Win32UI.Scenes.csproj` (find it with `git log --diff-filter=A -- tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj`), asserts the check reports that `.csproj`; fails today because the check takes no range.

- [ ] **Step 2: Run the tests to verify they fail**

Run (capped): `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter-class "Darkraise.Imaging.Tests.PngApngQaAcceptanceTests" --filter-class "Darkraise.Imaging.Tests.SimpleFormatsQaAcceptanceTests"` after a Debug build of `tests/Darkraise.Tests`; on this worktree the corpus-reading tests of those classes (simple-formats a27 reads the gif-encode LFS corpus) fail or skip on pointers: compare against the same run on master before the change and judge only the named tests.
Expected: the two existing a27 facts and a29 FAIL as in CI; the two new tests fail to compile or fail until the range parameter exists.

- [ ] **Step 3: Implement**

1. png-apng: give `AddedPublicDeclarations` a `(start, end)` range; it diffs `start end` and reads each file with `git show end:<file>`; the two a27 facts pass png-apng's range constants. Other uses of `QaRepo.Base` in the file that diff to `HEAD` get the same range when they judge "what the epic added"; ones that read the whole current core on purpose stay.
2. simple-formats: factor a29's project and `src-projects.txt` checks into a method taking `(B, C)`; a29 passes simple-formats' range; the `TreatWarningsAsErrors`, `AnalysisLevel` and native-import lines keep reading the current tree (they hold for the whole core). Sort the file's other `Sq.Base` uses the same way as png-apng's: a27's `Sq.Git("diff", "--name-only", Sq.Base, "HEAD", "--", "tests/assets/verification/conformance/gif-encode")` and the `Sq.Git("show", $"{Sq.Base}:tests/Darkraise.Benchmarks/rows.json")` comparison judge what the epic added and move to the range; any that pins the whole current tree stays with a comment saying so.
3. Comments name how each range was found (Contracts).

- [ ] **Step 4: Run the tests to verify they pass**

Run (capped): the Step 2 command, then `tools/test.sh --project core PngApngQaAcceptanceTests SimpleFormatsQaAcceptanceTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/png-apng-qa.acceptance.cs tests/Darkraise.Tests/Imaging/simple-formats-qa.acceptance.cs
git commit -m "test(imaging): bound the png and simple-format checks to their epics"
```
Body: the fault (pinned base to `HEAD` judges every later epic), the ranges and how they were found, the assertions kept on the current tree.

### Task 4: Bound the webp and gif QA checks to their epic ranges

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec-qa.acceptance.cs`
- Modify: `tests/Darkraise.Tests/Imaging/gif-codec-qa.acceptance.cs`

**Interfaces:**
- Consumes: Contracts — Epic range
- Produces: none

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/webp-codec-qa.acceptance.cs::a27_the_change_adds_no_project_to_src`**

Ranges per Contracts: webp `(WebPBase, 7366ff5fb)`; gif `(GifQa.BaseSha, a9f07b16d^2)` after verifying, with `git log --first-parent --no-merges --oneline <GifQa.BaseSha>..a9f07b16d^2`, that the commits listed are gif work (if not, send the range up the ruling ladder).

The scratch commit (A2), made on a throwaway branch: `git switch -c scratch/baseline-green-a2`, create `tests/Scratch/Scratch.csproj` (a minimal SDK project), `src/Scratch/Scratch.csproj` plus its line in `tools/gates/src-projects.txt`, and `src/Darkraise/Scratch/ScratchType.cs` holding an undocumented `public class ScratchType`; `git add` exactly those four paths and commit; nothing builds them (the QA checks read git, not the build). Afterwards `git switch feat/framework-improvement` and `git branch -D scratch/baseline-green-a2`.

- `webp-codec-qa.acceptance.cs::a27_the_change_adds_no_project_to_src` (integration, existing, A2): passes on the scratch commit; fails today on it because it diffs `WebPBase` to `HEAD`.
- `webp-codec-qa.acceptance.cs::a24_the_ledger_holds_a_clean_campaign_of_61_minutes_for_webp_decode_and_every_target_the_branch_changed_and_the_floor_is_met` and `::a25_the_bench_table_has_the_six_exact_webp_rows_against_a_webp_native_and_keeps_the_existing_rows` (existing): each is read first; one that judges what the webp epic added (its diff of `WebPBase` to `HEAD`) moves to the epic range and passes on the scratch commit; one that pins a property of the whole current tree stays and says so in a comment.
- `gif-codec-qa.acceptance.cs::a27_the_change_adds_no_project_to_src` (integration, existing, A2): same scratch commit, same expectation.
- `gif-codec-qa.acceptance.cs::a25_the_bench_table_has_exact_gif_rows_against_a_gif_native_and_keeps_the_existing_rows` and `::a31_every_single_frame_golden_of_the_encode_golden_tests_is_unchanged_from_master` (existing): read and sorted as for webp a24 and a25.

- [ ] **Step 2: Run the tests to verify they fail**

Run (capped), on the scratch branch: `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter-class "*WebPCodecQaAcceptanceTests" --filter-class "*GifCodecQaAcceptanceTests" --filter-class "*PngApngQaAcceptanceTests" --filter-class "*SimpleFormatsQaAcceptanceTests"` (built from feat/framework-improvement; the tests read git at run time).
Expected: the webp and gif checks named above FAIL on the scratch commit (record which); png-apng and simple-formats, bounded by Task 3, pass apart from LFS-pointer failures also present on master.

- [ ] **Step 3: Implement**

1. Each check that judges what its epic added reads the epic range (`git diff start end`, `git show end:path`) instead of `HEAD` and the working tree, with the range constants beside `WebPBase`/`GifQa.BaseSha`.
2. Checks that read the current tree on purpose stay.

- [ ] **Step 4: Run the tests to verify they pass**

Run (capped): the Step 2 command on the scratch branch (PASS), then on `feat/framework-improvement` without the scratch commit (PASS); delete the scratch branch.
Expected: PASS on both.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/webp-codec-qa.acceptance.cs tests/Darkraise.Tests/Imaging/gif-codec-qa.acceptance.cs
git commit -m "test(imaging): bound the webp and gif checks to their epics"
```

### Task 5: Core suite migration acceptance on the current tree

**Files:**
- Modify: `tools/tests/core_suite_migration_acceptance.py`

**Interfaces:**
- Consumes: Contracts — Epic range
- Produces: none

**Items:** 6

**Depends on:** none

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Extend the test `tools/tests/core_suite_migration_acceptance.py::A3_NoSuppressionInTheHost.test_A3_host_has_no_suppression`**

The migration's range is `(BASE, MIGRATED)`, the constants the file already holds (`BASE = "4fd027d7d"`, `MIGRATED = "2a6771a2501706051766ba2fc1e2c90769d390db"`).

- `core_suite_migration_acceptance.py::A3_NoSuppressionInTheHost.test_A3_the_guard_refuses_trim_aot_and_analysis_suppressions` (unit, new, A11): given the module-level constant `SUPPRESSION` (the regex moved out of `test_A3_host_has_no_suppression`, which uses it too) applied to the strings `#pragma warning disable IL2026`, `[UnconditionalSuppressMessage("Trimming", "IL2026")]`, `[SuppressMessage("Reliability", "CA2000")]`, `#pragma warning disable SYSLIB0011` and `#pragma warning disable CS0618`, asserts the first four match and the last does not; fails today because `CS0618` matches.
- `::A3_NoSuppressionInTheHost.test_A3_host_has_no_suppression` (existing): passes with `tests/Darkraise.Core.Tests/Text/TextEncryptorTests.cs` as it is; fails today naming that file.
- `::A4_TheXunitProjectKeepsOnlyWhatTheSpecNames.*` and `::A7_MovedFilesDifferOnlyByTheNamedEdits.*` (existing): pass when they read the tree at the migration range's end (`git ls-tree`/`git show <end>:`), not the working tree; fail today on `Portability/JobRecordSurfaceTests.cs` and a WebP test file later epics added.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools/tests/core_suite_migration_acceptance.py -k A3 -k A4 -k A7`
Expected: FAIL as in the spec §3.4.

- [ ] **Step 3: Implement**

1. A3: the `#pragma warning (disable|restore)` and `SuppressMessage|UnconditionalSuppressMessage` alternatives match only when the rule id is in the families its `NoWarn` clause names (`IL\d{4}`, `AOT\d+`, `CA2\d{3}`, `SYSLIB\d+`); a `SuppressMessage` attribute matches when its arguments name such an id or the category `Trimming`/`AOT`.
2. A4 and A7: replace working-tree reads (`ls_files`, `read`) of the moved and kept files with reads at `MIGRATED` (`git ls-tree -r --name-only MIGRATED`, `git show MIGRATED:<path>`).
3. A9 is left as it is: it runs CI's Tool tests step and is red only through rows 7-10 (Tasks 6-7).

- [ ] **Step 4: Run the tests to verify they pass**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 python3 -m unittest tools/tests/core_suite_migration_acceptance.py`
Expected: every test PASS except A9 until Tasks 6-7 land (rerun A9 after Task 7).

- [ ] **Step 5: Commit**

```bash
git add tools/tests/core_suite_migration_acceptance.py
git commit -m "test(tools): read the migration snapshot at its own commit"
```

### Task 6: Data tool tests: the sweep filter and the ledger range

**Files:**
- Modify: `tools/tests/test_data_postgres_sweep_acceptance.py`
- Modify: `tools/tests/test_data_base_exit_acceptance.py`

**Interfaces:**
- Consumes: Contracts — Epic range
- Produces: none

**Items:** 7, 9

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_data_postgres_sweep_acceptance.py::AllocationTestsSkipInDebug.test_a27_debug_skips_both_allocation_tests_naming_the_release_command_and_release_passes_both`**

- `test_data_postgres_sweep_acceptance.py::AllocationTestsSkipInDebug.test_a27_debug_skips_both_allocation_tests_naming_the_release_command_and_release_passes_both` (integration, existing, A12): passes with `(2, 0, 0, 2)` in Debug and `(2, 0, 2, 0)` in Release while `tests/Darkraise.Tests/Data/Drivers/MySql/ReaderTests.cs::Reading_rows_allocates_nothing_per_row(bool text)` exists; fails today with `(4, 0, 0, 4)`.
- `test_data_base_exit_acceptance.py::A18_BenchmarkLedger.test_A18_the_branch_adds_one_ledger_line_holding_the_data_postgres_rows` (integration, existing): passes on `feat/framework-improvement` by comparing `tests/Darkraise.Benchmarks/results.jsonl` read with `git show` at both ends of the data-base-exit range: `C = c2c17802d` (Assumptions) and `B` the commit before the epic's ledger line (`git log --format=%H -S'data.postgres.' -- tests/Darkraise.Benchmarks/results.jsonl`, the oldest such commit, then its parent), stored as constants; fails today with `0 != 1`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools/tests/test_data_base_exit_acceptance.py -k A18` and `DARKRAISE_TEST_CAPPED=1 systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 python3 -m unittest tools/tests/test_data_postgres_sweep_acceptance.py -k a27_debug`
Expected: FAIL as above.

- [ ] **Step 3: Implement**

1. Sweep: `FILTER` names the two PostgreSQL tests so the MySQL theory is not selected: the `tools/test.sh` filter text takes `FullyQualifiedName~` alternatives (CLAUDE.md build commands); use the PostgreSQL reader class's and the driver acceptance class's qualified names. The skip-message assertions keep their test names.
2. A18: both sides are read with `git show B:<path>` and `git show C:<path>` (no working-tree read, no `_merge_base()`), constants with a comment naming how they were found; the assertion text stays. A19 has the same `_merge_base()`-against-working-tree pattern and is green today: bound it the same way in this task, so it does not go red on the next ledger line.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 commands.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/tests/test_data_postgres_sweep_acceptance.py tools/tests/test_data_base_exit_acceptance.py
git commit -m "test(tools): pin the data sweep filter and ledger range"
```

### Task 7: Tool tests skip unfetched LFS inputs

**Files:**
- Modify: `tools/tests/test_jpeg_codec_acceptance.py`
- Modify: `tools/tests/test_simple_generate.py`

**Interfaces:**
- Consumes: Contracts — Unfetched LFS input
- Produces: none

**Items:** 8, 10

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Extend the test `tools/tests/test_jpeg_codec_acceptance.py::JpegCodecAcceptance.test_a1_every_corpus_file_present_matches_its_manifest_hash`**

- `test_jpeg_codec_acceptance.py::JpegCodecAcceptance.test_a1_every_corpus_file_present_matches_its_manifest_hash` (unit, existing): counts each pointer as absent; on this worktree, where the jpeg files are pointers, fewer than 101 files are checked, so it skips with the Contracts message (its `checked > 100` floor would otherwise fail); with the commit-gate LFS objects fetched it passes, checking the fetched count (record it; `conformance.jpeg-full` is a generated nightly asset per `tests/assets/verification/register.json`, so only `jpeg` cases may be fetched — if fewer than 101 are, the floor counts files that exist as non-pointers and the skip stays, recorded in the commit body); fails today listing 105 pointer files.
- `test_simple_generate.py::BmpGenerateTests.test_deterministic_and_covering` (integration, existing): skips with the Contracts message when any of `BMP_INPUTS` is a pointer; fails today with `bmp_generate.py: conformance/png/cases/basn6a08.png is a Git LFS pointer; fetch the corpus`.
- Both pass in full after `git lfs pull --include "$(python3 tools/lfs-include.py --gate commit)"` (A8); verify, and if a jpeg-full file the commit gate does not fetch is still a pointer, a1 counts it absent.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python3 -m unittest tools/tests/test_jpeg_codec_acceptance.py -k a1` and `python3 -m unittest tools/tests/test_simple_generate.py`
Expected: FAIL as above.

- [ ] **Step 3: Implement**

1. A small `is_lfs_pointer(path)` helper in each file (the first line equals `version https://git-lfs.github.com/spec/v1`; each test file is self-contained, as tools/tests files are).
2. jpeg a1 skips pointers; in `test_simple_generate.py` only `BmpGenerateTests` reads LFS inputs (`BMP_INPUTS`): its tests call `self.skipTest(<Contracts message>)` when any of `BMP_INPUTS` is a pointer; the other formats' generator tests read no LFS file and are unchanged.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the Step 2 commands (expect PASS or the named skip), then fetch the commit-gate LFS objects and run it again (expect PASS, no skip), then `python3 -m unittest tools/tests/core_suite_migration_acceptance.py -k A9` (expect PASS).
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/tests/test_jpeg_codec_acceptance.py tools/tests/test_simple_generate.py
git commit -m "test(tools): skip unfetched LFS inputs"
```

### Task 8: Push run and corpus dispatch

**Files:**
- Modify: `docs/dforge/registers/2026-12-11-master-baseline-green.md`

**Interfaces:**
- Consumes: none
- Produces: none

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7

**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

- [ ] **Step 1: No new test, because this task runs the existing suites and CI over the earlier tasks' fixes and changes no code**

- [ ] **Step 2: Run the integration check**

Run: `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`
Expected: no failure among the rows' tests; any other failure is checked against master and recorded as a new register row, not fixed silently.

- [ ] **Step 3: Push and wait**

Run: `ALLOW_PUSH=1 git push origin feat/framework-improvement`, then `tools/ci-wait.sh --event push`; then `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true`.
Expected: the push run's `portable / linux` job green, its core xUnit, framework JIT, framework coverage and tool-test steps included (A9); the corpus run green on these rows.

- [ ] **Step 4: Record**

Set each register row `done` with its evidence (run ids, test names) via `scripts/register set`; a row CI leaves red goes back to its task through the ruling ladder.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/registers/2026-12-11-master-baseline-green.md
git commit -m "docs(registers): record the baseline green runs"
```
