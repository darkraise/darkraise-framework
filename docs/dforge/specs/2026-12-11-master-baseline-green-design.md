# Master baseline green — design

**Execution strategy:** sequential — inline execution
**Depth:** light — unenumerable,approach

Epic M1 #9 of the framework improvement programme (`docs/dforge/registers/2026-12-06-m1-framework-improvement-foundations.md`).
Register: `docs/dforge/registers/2026-12-11-master-baseline-green.md` (one row per failure). Since 2026-12-05 every
epic's gate 5 (push run green, `docs/dforge/gates.md` §5) has been red on the same failures, and each epic deferred
them as foreign (webp-codec rows 80 and 85, data-relationships rows 73 and 76, simple-formats rows 53 and 54,
data-job-storage row 20, data-mysql-driver row 19, frame-counters row 6, windows-captures row 3). This epic makes
master's own suites green so gate 5 measures the branch it gates again.

## Decisions

Each line is a question asked on 2026-12-11 and the owner's answer, quoted.

- Who fixes the baseline-red tests, and when: "Dedicated epic here, now (Recommended)" — one epic in
  `../darkraise-framework-improvement` on `feat/framework-improvement`, fixed before the next epic merges. The owner's
  ruling covers editing tests of other programmes (imaging QA files, the Git acceptance files, the tool tests);
  the standing "foreign tests untouched" rule of 2026-12-02 applied to the testing worktree and does not bind here.
- Process: "Full dforge flow (Recommended)" — architectural, depth light (`unenumerable`: the files a fix touches are
  known only once each failure is debugged; `approach`: how an epic-scoped acceptance check is bounded).
- The data programme's tool tests (`tools/tests/test_data_*`) are fixed here: the owner rule of 2026-11-29 keeps
  `src/Darkraise/Data`, the data test projects and the EF Core projects in `../darkraise-framework-ef`, and names no
  file under `tools/tests`; this epic touches none of the paths it names.
- How epic-scoped acceptance checks are bounded (§3.1): "All four files (Recommended)" — png-apng, simple-formats,
  webp and gif are each bounded to their own epic's range (A2 confirmed).
- core_suite_migration A3's reach: "Narrow A3 (Recommended)" — its `#pragma` and `SuppressMessage` clauses take the
  trim, AOT, `CA2` and `SYSLIB` families its `NoWarn` clause names (A11 confirmed).
- Early CI on the pushed branch: "No early run (Recommended)".

Early CI: none

Finish: keep

Worktree: in-place

## 1. Scope

In scope: every failure of register rows 1-10, and the latent copies of row 1's fault named in §3.1. A fix is made
at the root cause; a test is changed only where §3 shows the test, not the product, is wrong. Out of scope: the
intermittent coverage-profiler crash of `TestingPlatformToolingAcceptance.a10` (`COMException 0x80131130`,
testing-platform-tooling register row 20) and other load-sensitive timeouts (data-entity-model row 41), unless one
reappears in this epic's runs; a reappearance becomes a new register row, not silent scope.

## 2. Evidence

- Push run 48716320869 (`feat/windows-captures-ci`, 2026-12-11), job `portable / linux` 149751755380, on SDK 10.0.405
  and runtime 10.0.16: core xUnit host red on `SimpleFormatsQaAcceptanceTests.a29`, both `PngApngQaAcceptanceTests.a27`
  facts, `MalformedCorpusTests.MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard` and
  `TestingPlatformToolingAcceptance.a10`; `Framework tests (JIT)` and `Framework coverage` red on Git Ep04 A12 alone.
  a10's failure is A12's: the coverage child it starts failed 1 of 5118, A12, `Assert.Single() Failure: The collection
  did not contain any items` at `ep04-git-process-execution.acceptance.cs:1089`, after 477 ms.
- The dev host runs runtime 10.0.15 (SDK 10.0.404), where the Mimetype test passes (data-job-storage row 20: green on
  SDK 10.0.404, red since 10.0.405).

## 3. Design per failure

### 3.1 Epic-scoped acceptance checks that judge every later epic (rows 1, 2)

`SimpleFormatsQaAcceptanceTests.a29` diffs `Base..HEAD` and refuses any added `.csproj`, `.slnx` or `.sln` and any new
line of `tools/gates/src-projects.txt`; frame counters added `tests/Darkraise.Win32UI.Scenes/Darkraise.Win32UI.Scenes.csproj`.
`PngApngQaAcceptanceTests.a27` (`AddedPublicDeclarations`) diffs `Base..HEAD` over `src/Darkraise` and finds public
declarations other epics added (`src/Darkraise/Git`, `src/Darkraise/Jobs`). Both checks were written to judge what
their epic added; with `HEAD` as the end, they judge everything merged since. The epic branches also merged master
into themselves, so even `Base..<epic tip>` holds other work.

Fix: each such check reads the range its epic brought into master, from the first parent of the epic's merge commit
to that merge commit (or, for an epic that reached master by fast-forward, from its pinned base to its last commit),
and reads file contents at the range's end rather than the working tree. `fork-look.acceptance.cs`
already pins both ends (`PlanBase`, `PlanTip`). Candidates per file, each range confirmed from the branch history by the plan's first §3.1 task (the merge
commits below came from `git log --merges --grep`; some epics may have reached master by fast-forward):

| File | Candidate merge into master |
|---|---|
| `tests/Darkraise.Tests/Imaging/png-apng-qa.acceptance.cs` | `fb6c367da` |
| `tests/Darkraise.Tests/Imaging/simple-formats-qa.acceptance.cs` | unknown: no merge commit found by message; the plan's task finds the range |
| `tests/Darkraise.Tests/Imaging/webp-codec-qa.acceptance.cs` | `92f3510b2` |
| `tests/Darkraise.Tests/Imaging/gif-codec-qa.acceptance.cs` | `a9f07b16d` |

webp and gif pass today but diff `Base..HEAD` the same way (`webp-codec-qa.acceptance.cs:3520`, `:3686`, `:3696`;
`gif-codec-qa.acceptance.cs:3469`) and turn red the next time any epic adds a project; they are fixed with the rest.
Checks that read the current tree on purpose (a29's `TreatWarningsAsErrors` and native-import lines, which hold for
the whole core) keep reading it. Rejected: documenting `src/Darkraise/Git` and `src/Darkraise/Jobs` to satisfy a27,
because it cannot satisfy a29 and leaves the next undocumented folder to break png-apng's test again (documentation
coverage is gate 8's job); skipping the checks after merge, because it loses what they pin about their own epic.

### 3.2 Mimetype rejection on runtime 10.0.16 (row 3)

The fixture `mimetype-declares-undersized.dfp` stores a 300-byte mimetype entry whose central directory declares 64.
On runtime 10.0.15 `ZipArchiveEntry.Open()` returns all 300 bytes for a stored entry, `ReadCapped` crosses its
256-byte cap and the reader throws `'mimetype' exceeds the 256-byte cap.`. On 10.0.16 the stream ends at the
declared 64 bytes, as `DfpReader.ReadEntryCapped`'s comment already says .NET does for deflated entries, and
`ValidateMimetype` throws `Not a .dfp: unexpected mimetype content.` The file is still refused with nothing resident;
only the message differs. The cause is inference from the two messages until Task 1 of this row reproduces it with
runtime 10.0.16 (`DOTNET_ROOT` at a private runtime copy).

Fix, in `tests/Darkraise.Tests/Imaging/Formats/MalformedCorpusTests.cs`: the fixture test asserts the outcome that
holds on every runtime (a `FileFormatException` naming the mimetype, nothing resident), and a new test drives
`DfpReader.ReadCapped` directly with a stream that produces more than the cap, so the overshoot guard keeps a test
that does not depend on `ZipArchive`. `DfpReader` is not changed unless the reproduction shows a real defect.

### 3.3 Git Ep04 A12 and TestingPlatformToolingAcceptance.a10 (rows 4, 5)

A12's nested run is admitted without the in-flow warning in 477 ms, so it was not deadlocked: it took the normal
admission path. `GitProcessScheduler.AcquireAsync` admits in flow only while `FlowSlot.Value` is an unreleased slot.
Two hypotheses, neither verified: (a) `RunStreamingAsync` calls the consumer after `git rev-parse` exited and its slot
was released, so the nested run is an ordinary run and the test's premise ("while every slot is held") does not hold
on a fast host; (b) a trace listener that throws (`GitTraceTests`, `m1-framework-hardening.acceptance.cs` A1) is
installed ahead of A12's, and `GitTrace.Warning` swallows the exception before A12's listener runs. Both classes
already disable parallelization, which weakens (b). The task reproduces A12 in `darkraise-core-tests` (alone, in the
Git namespace, in the full run, under `--coverage`), finds which holds, and fixes the cause: under (a) the test holds
the outer slot until its consumer returns (or the product admits in flow for a consumer that runs after exit, if the
scheduler's contract says it should); under (b) the listener-installing tests share one collection.

a10 is red only through A12 (§2). Its fix is A12's; a10 is accepted by its own run passing.

### 3.4 Tool tests red on the dev host (rows 6-10)

Run on the dev host 2026-12-11, one module at a time under the memory cap (logs in the session scratchpad):

- `test_data_postgres_sweep_acceptance` a27 (row 7): `FILTER = "Reading_rows_allocates|a21_reading_rows"` now also
  matches the MySQL driver's `Reading_rows_allocates_nothing_per_row(bool text)` theory (two rows), so the expected
  `(2, 0, 0, 2)` reads `(4, 0, 0, 4)`. Fix: the filter names the PostgreSQL tests by their qualified names.
- `test_data_base_exit_acceptance` A18 (row 9): "the branch adds exactly one ledger line" compares
  `tests/Darkraise.Benchmarks/results.jsonl` with the merge base of the current branch, true only on the epic's own
  branch (0 lines here). Fix: the §3.1 bound, the epic's merge range. `test_data_base_exit` itself passes.
- `test_jpeg_codec_acceptance` a1 (row 8): 105 corpus files "present" whose hash differs from the manifest are Git
  LFS pointers in this worktree; the test counts a pointer as a present file. Fix: an unfetched pointer counts as
  absent, as the repository's other corpus checks treat it (`DARKRAISE_CONFORMANCE_GATES` skips unfetched LFS files).
- `test_simple_generate` (row 10): `bmp_generate.py` stops on `conformance/png/cases/basn6a08.png is a Git LFS pointer;
  fetch the corpus`; the test fails instead of skipping. Fix: the test skips, naming the fetch, when an input is an
  unfetched pointer; it runs whole where the inputs are fetched (CI's commit-gate LFS set, or `git lfs pull` here).
- `core_suite_migration_acceptance.py` A3/A4/A7/A9 (row 6): kept out of CI's discovery on purpose (its header);
  A4 (`the portability folder holds only four files`) and A7 (`every baseline file was moved with history`) compare
  the migration's snapshot with the current tree, which later epics grew (`Portability/JobRecordSurfaceTests.cs`, a
  WebP test file): the §3.1 fault, fixed the same way (read the tree at the migration's merge). A3
  (`host has no suppression`) refuses every `#pragma warning disable`, and catches `CS0618` around the tests of the
  deliberately obsolete `TextEncryptor.DecryptUnauthenticated`/`MigrateUnauthenticated`
  (`tests/Darkraise.Core.Tests/Text/TextEncryptorTests.cs`, added by the text-defects fixes `85fd8d3d6`, `cc6ae10b2`).
  The guard exists for trim, AOT and analysis suppressions, and its own `NoWarn` clause already names those families
  (`IL`, `AOT`, `CA2`, `SYSLIB`); its `#pragma` and `SuppressMessage` clauses are narrowed to the same families. A9
  runs CI's Tool tests step and is red only through rows 7-10.

Rows 8 and 10 are accepted twice: skipped with the reason on a checkout without the LFS objects, and passing with them
fetched (`git lfs pull --include` of the named files).

## 4. Verification

- Each row: the named test passes on the dev host (`tools/test.sh` with a filter, or `python3 -m unittest` for a
  tool test), and fails before its fix where the fault reproduces here.
- The whole branch: `tools/test.sh --project core` on the dev host, and one push run of `feat/framework-improvement`
  (`tools/ci-wait.sh`) whose `portable / linux` job is green, the corpus dispatch (`corpus=true`) green on these rows.

## Acceptance

A1. [test, high] `SimpleFormatsQaAcceptanceTests.a29` and both `PngApngQaAcceptanceTests.a27` facts pass on master with the Scenes project, the Git and the Jobs public declarations present.
A2. [test, neg, confirmed] Adding a new `.csproj` under `tests/` and an undocumented public type under `src/Darkraise/` on a branch turns none of the png-apng, simple-formats, webp and gif QA tests red.
A3. [test, high] Each epic-scoped check still fails when its own epic's range holds the fault it pins (an added project for simple-formats a29, an undocumented public declaration in png-apng's range for a27), shown by the check run against a scratch commit range.
A4. [test, high] `MalformedCorpusTests.MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard` passes on runtime 10.0.15 and on 10.0.16.
A5. [test, high] A test feeds `DfpReader.ReadCapped` a stream producing more than its cap and gets a `MalformedFileException` naming the cap, after reading at most one buffer past it.
A6. [test, high] Git Ep04 A12 passes ten consecutive filtered runs of `darkraise-core-tests` (`--filter` on A12), then one full host run under the JIT and one with `--coverage`.
A7. [test, high] `TestingPlatformToolingAcceptance.a10` passes on the dev host and in the push run.
A8. [test, high] Every tool test named in register rows 6-10 passes on the dev host with the LFS objects they read fetched, and rows 8 and 10 skip with a reason naming the fetch where those objects are pointers.
A9. [test, high] A push run of the branch has `portable / linux` green, its core xUnit, framework JIT, framework coverage and tool-test steps included.
A10. [test, neg, high] No test this epic touches is deleted or given a `Skip` to turn green, beyond A8's skip of an unfetched LFS input that names the fetch; a changed assertion is named with its reason in the commit body.
A11. [test, neg, confirmed] `core_suite_migration_acceptance.py` A3 still fails for a `#pragma warning disable IL2026` or a `SuppressMessage` of a trim, AOT, `CA2` or `SYSLIB` rule in the host, and no longer fails for `CS0618` around a test of an obsolete API.
A12. [test, high] `test_data_postgres_sweep_acceptance` a27 counts exactly the two PostgreSQL allocation tests while the MySQL reader theory exists.

## Riskiest assumption

That each red test is red for a cause this epic can reach from the repository. Evidence for rows 1-5: the failure
messages of push run 48716320869 (§2), read 2026-12-11, name a range or a message the code explains. Row 3's runtime
cause and row 4's hypothesis are unverified — the plan's first task for each verifies it.
