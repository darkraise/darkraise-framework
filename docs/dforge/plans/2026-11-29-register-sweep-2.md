# Register sweep 2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Close the owner-independent M1 follow-ups: the export-preset BOM defect, the fuzz ledger rule and acceptance tests, the conformance test gaps, and the benchmark harness defects and test gaps.

**Architecture:** Ten feature slices, one per spec unit or pair of units, each with its own tests: C# fixes in core and the bench app with xUnit tests in `Darkraise.Tests`; Python fixes in `tools/fuzz/run.py`, `tools/benchmarks/run.py` and `tools/ci-tool-check.sh` with `unittest` tests in `tools/tests`; a C seam in `png_bench.c` tested by an opt-in compile-and-run test that the pool cannot skip; documents last; one push and one `bench=true` dispatch at the end.

**Tech Stack:** C# / .NET 10 (`net10.0`), xUnit v3 on Microsoft Testing Platform, Python 3 (`unittest`), C (libpng, zlib), bash, GitHub Actions on the ghr pool.

**Spec:** docs/dforge/specs/2026-11-29-register-sweep-2-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8 (Task 7, risk 3 for the shell and sudo hardening), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 1500 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "(FullyQualifiedName~Darkraise.Tests.Benchmarks.|FullyQualifiedName~Darkraise.Imaging.Tests.Fuzzing.|FullyQualifiedName~Darkraise.Imaging.Tests.Formats.)&Category!=Corpus&Category!=Timing"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests (last passed in 51 s) and a namespace filter on the suite's own dll, on the dev host under the memory cap (spec Decision 7)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-2 && tools/ci-wait.sh --event push`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the run works in place in `../darkraise-framework-aot-matrix` on `feat/register-sweep-2` (spec `Worktree: in-place`), where the spec and registers are committed (`fb2f9a6c2`); the first Task check restores and builds. The dev host has no `cc` or `pkg-config`, so `png_bench` compiles first on the pool (Task 10).

**Plan review:** 2026-11-30 — dforge:judge-opus — executability 15 / coherence 18 / coverage 18 / assumptions 15 (round 2)

## Global Constraints

- Core (`src/Darkraise`) uses only the .NET BCL; `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` hold there.
- C# files are formatted with the standalone `csharpier format <files>` (printWidth 130), per file, never folder-wide (aot-matrix register row 11).
- Commits are local, `<type>(<scope>): <subject>`, subject at most 50 characters, no attribution lines; the only push is Task 10's, of `feat/register-sweep-2` with `ALLOW_PUSH=1`.
- Builds and filtered tests on the dev host run under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%`, `-m:2`, an explicit timeout, then `dotnet build-server shutdown`.
- Specs and documents edited after their epic are marked "amended 2026-11-29, register sweep 2".
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on; convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Tool-spec part pattern** (Task 7; Task 5's workflow step passes conforming specs): each part of a tool spec (command, apt package, pkg-config module) must `re.fullmatch` / match `^[A-Za-z0-9][A-Za-z0-9.+_-]*$`; `tools/ci-tool-check.sh` exits 2 otherwise; `load_table` reports it as a harness error.
- **Natives key pattern** (Task 7): `^[A-Za-z0-9][A-Za-z0-9._-]*$`.
- **Bench report fields** (Tasks 7, 8, 9): `runAttempt` (positive integer or null, from `GITHUB_RUN_ATTEMPT`; missing or null counts as 1), copied into the ledger line; `host.cpuinfoPath` (the path the CPU flags and model name were read from); `host.system` (`platform.system()`, always present; Linux-only host keys null off Linux); per row `stderr: {"managed": [...], "native": [...]}` (last 20 non-empty lines of that side's round-one process).
- **`BENCH_CPUINFO`** (Tasks 8, 9): when set, `run.py` reads the CPU flags and model name from that file instead of `/proc/cpuinfo`; an unreadable file is the existing "none readable" refusal.
- **Bench messages** (Tasks 7, 8): `input not pinned by hash: <name>`; `cannot read the report: <reason>`; load warning `::warning::` when `loadavgAfter`'s one-minute figure is above 2.0.
- **`PNG_BENCH_CORRUPT_ENCODE`** (Task 5): a test-only C define; `encode_body` writes one row from an altered copy (one byte XORed with 0xFF), `image->pixels` unchanged; the token occurs in none of `tests/Darkraise.Benchmarks/rows.json`, `tools/benchmarks/run.py`, `.github/workflows/*`.
- **Fuzz warning** (Task 2): a finding-free campaign whose `featuresFinal == featuresInit` prints a `::warning::` line containing `no new coverage` to stderr and the job summary.

## Assumptions (evidence)

- Both pool hosts have `cc`, `pkg-config`, libpng and zlib development files: successful `bench` jobs ran on `primary` (run 45963963898) and `secondary-25-10-2028` (run 46003742767), read 2026-11-29 from their "Machine name" lines, and the bench job's tool check needs no sudo there. Task 10's push confirms it (A22).
- The dev host has no C compiler (`cc` absent, checked 2026-11-29), so Task 5's compile-and-run test skips locally and runs first on the pool push; a red push is fixed and pushed again (spec Decision 7).
- `JsonDocument.Parse(byte[])` rejects a UTF-8 BOM (`'0xEF' is an invalid start of a value`, probe 2026-11-29), which Task 1's test reproduces.
- The fuzz `ledger_line` needs only `seconds`, `workers` and the finding count, and `tools/gates/fuzz_floor.py` reads only `runId`, `codeHash`, `cpuSeconds`, `findings`, `sourcePaths` (Fable round 1, `run.py:401-415`, `fuzz_floor.py:79-115`).
- The suite's namespaces: `Darkraise.Imaging.Tests.Fuzzing` (`FuzzReplayTests.cs:5`, `fuzz-harness.acceptance.cs:11`), `Darkraise.Imaging.Tests.Formats` (`ExportPresetStoreTests.cs:11`) and `Darkraise.Tests.Benchmarks` (`BenchCommandTests.cs:8`), read 2026-11-30; the Task check's filter names these three.
- `png_bench` prints `png.<operation>` as its result's `row` (`png_bench.c:299`); the test stub does the same (`tools/tests/test_bench_run.py:83`).

## Task index

1. Export presets accept a byte order mark
2. Fuzz ledger line for every ended campaign
3. Fuzz acceptance tests reach their statements
4. Conformance tests to the spec's full statement
5. png_bench refusals and the encode seam
6. One row registry in the managed bench CLI
7. run.py table, corpus and ledger validation
8. run.py reports, measurement checks and test gaps
9. Bench, fuzz and AOT documents
10. Push and bench dispatch

---

### Task 1: Export presets accept a byte order mark

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportPresetStore.cs` (`Load`)
- Test: `tests/Darkraise.Tests/Imaging/Formats/ExportPresetStoreTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 2026-11-24-codec-architecture#23

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `ExportPresetStoreTests.cs::Load_FileWithUtf8ByteOrderMark_ReturnsEveryPreset_AndSaveWritesNoBackup` (unit): given a store file holding `EF BB BF` followed by the JSON of two valid presets, asserts `Load()` returns both presets by name and that a following `Save` of the same presets leaves no `export-presets.json.bak`; fails today because `JsonDocument.Parse` throws on the BOM and `Load` returns an empty list.
- `ExportPresetStoreTests.cs::Load_ByteOrderMarkFollowedByNonJson_ReturnsNoPresets_AndSaveKeepsBackup` (unit): given `EF BB BF` followed by `not json`, asserts `Load()` returns an empty list without throwing and `Save` writes a `.bak` holding the original bytes; passes today and pins A2 against a BOM strip that swallows errors.

- [ ] **Step 2: Run test to verify it fails**

Run the Task check with the filter narrowed to `FullyQualifiedName~ExportPresetStoreTests`.
Expected: FAIL in the first test (zero presets).

- [ ] **Step 3: Implement**

1. In `Load`, after `File.ReadAllBytes`, parse the span after a leading `EF BB BF` when present (`bytes.AsMemory(3)`), else the whole array.
2. `_wholeHash` stays `SHA256.HashData(bytes)` over the whole file, so `Save`'s backup rule is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run the same command. Expected: PASS, and the rest of `ExportPresetStoreTests` still passes.

- [ ] **Step 5: Commit**

`git commit -m "fix(imaging): accept a BOM in export presets"` with the two files.

### Task 2: Fuzz ledger line for every ended campaign

**Files:**
- Modify: `tools/fuzz/run.py` (the `fed` condition after `parse_log`, `write_summary`)
- Modify: `tests/assets/verification/fuzz/README.md` (`:149-151` and the ledger field list), `docs/dforge/specs/2026-11-27-fuzz-harness-design.md` (§3.5)
- Test: `tools/tests/test_fuzz_run.py`, `tools/tests/test_fuzz_harness_acceptance.py`

**Interfaces:**
- Consumes: none
- Produces: Contracts "Fuzz warning"

**Items:** 2026-11-27-fuzz-harness#3

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `test_fuzz_run.py::test_flat_features_get_a_ledger_line_and_a_warning` (unit; replaces the test at `:426-433` that pins the growth rule): given a finding-free log ending on the Done line with `execs > 0` and `featuresFinal == featuresInit > 0`, run with `--summary <file>` the way `test_summary` (`:416-423`) does, asserts the report has a ledger line, stderr holds `::warning::run.py: no new coverage` and the summary file holds `no new coverage`; fails today because the growth rule withholds the line.
- `test_fuzz_run.py::test_finding_without_feature_figures_gets_a_ledger_line` (unit): given a log with a crash artifact and no `INITED` or `ft:` line, asserts the report's ledger line exists with null `execs`/`featuresFinal` fields allowed and `run.py take` on that report exits 0 and appends the line; fails today with "the report has no ledger line".
- `test_fuzz_run.py::test_finding_with_flat_features_gets_a_ledger_line` (unit): a finding with `featuresFinal == featuresInit` gets its line; fails today.
- `test_fuzz_run.py::test_finding_free_campaign_without_executions_gets_no_ledger_line` (unit): table of `execs` 0, `featuresFinal` null and 0, each with no finding: no ledger line; passes today and pins A5.
- `test_fuzz_harness_acceptance.py::test_fuzzing_project_pins_no_trim_and_no_ready_to_run` (unit): reads `tests/Darkraise.Fuzzing/Darkraise.Fuzzing.csproj` (locate it with `git ls-files '*Darkraise.Fuzzing.csproj'`) and asserts `PublishTrimmed` and `PublishReadyToRun` are `false`; passes today and fails if either line is removed (A26).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_fuzz_run.py -v`. Expected: FAIL in the first three.

- [ ] **Step 3: Implement**

1. Replace the `fed` condition: with findings, a clean, non-self-test, ended campaign always gets `ledger_line(report)`; without findings it needs the Done line, `execs > 0` and a non-null `featuresFinal > 0`.
2. When there is no finding and `featuresFinal == featuresInit`, print `::warning::run.py: no new coverage (ft <n>)` to stderr and add the same line to the summary; the ledger line is still written.
3. README and fuzz spec §3.5: the rule, the warning, the guards (sharpfuzz's byte-identical refusal, the csproj pin), and that `execs` and `featuresFinal` may be null in a line with findings; mark the spec edit "amended 2026-11-29, register sweep 2".

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(fuzz): write a ledger line for every ended run"` with the five files.

### Task 3: Fuzz acceptance tests reach their statements

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzReplayTests.cs` (`CommittedInputs`, `Replay`, `Committed_inputs_pass`)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs` (A7 at `:616-617`, A9 at `:872-897`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 2026-11-27-fuzz-harness#4, 2026-11-27-fuzz-harness#5

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Extend the test `fuzz-harness.acceptance.cs::a7_mode_1_reaches_the_bgra_unpack_and_mode_2_the_region_decode`**

- Added assertions for selectors 1 and 4: verdict `Pass`, `BeginSeen` true and `RowsSeen[0] == 4`; they would fail if `Emit` stopped before writing rows under `Bgra8` (checked by temporarily returning after `Begin` while writing the test, then reverted). Fix line 616's indent.

- [ ] **Step 2: Extend the test `fuzz-harness.acceptance.cs::a9_a_committed_input_that_does_not_pass_fails_its_row`**

- Rewritten against a temporary store under `Path.GetTempPath()/fuzz-store-<guid>` deleted in `finally`: one row per committed file; the crash input's row fails; a target with no committed input yields one skipped row; after the test `tests/assets/verification/fuzz/self-test-crash` does not exist. Fails today to compile, because `CommittedInputs(storeRoot, targets)` and `Replay(storeRoot, input)` do not exist.

- [ ] **Step 3: Implement**

1. Add `internal static` `CommittedInputs(string storeRoot, IEnumerable<FuzzTarget> targets)` and `Replay(string storeRoot, ...)` following `FuzzStoreTests.CheckStore`; the public members call them with `VerificationAssets.Path` and keep the `!SelfTest` filter in the public `CommittedInputs()`.
2. Format both files with `csharpier format`.

- [ ] **Step 4: Run test to verify it passes**

Run the Task check. Expected: PASS; `git status --short tests/assets` prints nothing.

- [ ] **Step 5: Commit**

`git commit -m "test(fuzz): reach the A7 and A9 statements"` with the two files.

### Task 4: Conformance tests to the spec's full statement

**Files:**
- Test: `tools/tests/test_conformance_generate.py`, `tools/tests/test_workflows.py`, `tools/tests/test_native_references.py`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 2026-11-27-conformance-corpora#8

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

- `test_conformance_generate.py` (unit; extends `test_writes_a_sorted_manifest`, `test_aborts_on_an_unexpected_exit` and `test_verify_reports_strict_and_notice_differences`): the manifest test asserts `set(manifest["reference"]) == REFERENCE_FIELDS` and `manifest["reference"]["library"] == "none"`; the stub's crash path writes `stub crashed` to stderr and the abort test asserts the case, the status and `stub crashed`; the verify test gains a case with two strict differences and asserts both case names are listed. The stderr part fails today because the stub writes none.
- `test_workflows.py::test_references_validation_step_runs` (integration): runs the "Validate the references value" step's script from `ci.yml` under `bash -e` in a temporary directory holding `conformance/png/source.json` and a `GITHUB_OUTPUT` file, the way `run_verify_step` runs the verify step; `png` and `png:verify` exit 0 and write `format=png`; `PNG`, `png;x`, `png:verify:verify`, `../png` exit 1 with `bad references value`; `jpeg` exits 1 naming `source.json`; new.
- `test_native_references.py` (unit): a module function `offenders(path, text) -> list[str]` returns `"<path>:<line>"` for each match of `\b(?:DllImport|LibraryImport)\s*\(([^)]*)\)` over the whole text whose argument holds `png` (case-insensitive; the line of the attribute's first character), plus each `"libpng` literal when `path` is outside `tests/` or `text` holds an import; `test_no_project_names_libpng` calls it for every tracked `.cs` file and still asserts `[]`. Table cases on synthetic text: `src/A.cs` with `[DllImport(\n    "libpng16")]` on lines 3-4 gives `["src/A.cs:3"]`; `src/B.cs` holding `var n = "libpng";` on line 2 gives `["src/B.cs:2"]`; `tests/C.cs` holding the same literal and no import gives `[]`; `tests/D.cs` holding an import of `kernel32` and a `"libpng` literal on line 5 gives `["tests/D.cs:5"]`. Fails today because `offenders` does not exist and the scan is line by line.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_conformance_generate.py tools/tests/test_native_references.py -v`. Expected: FAIL in the stderr and two-line cases.

- [ ] **Step 3: Implement**

1. The stub's crash path writes `stub crashed` to stderr; the scan becomes whole-file with the literal rule above. Only test code changes.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "test(conformance): harden A10, A12 and A17"` with the three files.

### Task 5: png_bench refusals and the encode seam

**Files:**
- Modify: `tools/benchmarks/png_bench.c` (argument parsing, the decode pre-pass, `encode_body`, the libpng warning callback, `message` buffers)
- Modify: `.github/workflows/portable-tests.yml` (a step before "Tool tests")
- Test: `tools/tests/test_benchmark_corpus.py` (`PngBenchSourceTests` and a new compile-and-run class), `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: none (the new step passes specs that already match Contracts "Tool-spec part pattern", which Task 7 enforces)
- Produces: Contracts "`PNG_BENCH_CORRUPT_ENCODE`"

**Items:** 2026-11-27-portable-benchmark-harness#3, 2026-11-27-portable-benchmark-harness#4, 2026-11-27-portable-benchmark-harness#12, 2026-11-27-portable-benchmark-harness#13, 2026-11-27-portable-benchmark-harness#15, 2026-11-27-portable-benchmark-harness#16

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `test_benchmark_corpus.py::PngBenchBuildTests` (integration, skipped unless `cc` and `pkg-config --exists libpng zlib`): builds `png_bench.c` with the `rows.json` build string (placeholders substituted by the test) into a temporary directory, and a second binary with ` -DPNG_BENCH_CORRUPT_ENCODE` appended. Cases: decode of a palette, a 4-bit grey and an 8-bit RGB with `tRNS` PNG (built in Python) each exits non-zero with stderr holding `palette`, `bit depth` and `tRNS` respectively; decode of 8-bit grey, RGB and RGBA exits 0; `--passes 4611686018427387904` with a nonexistent input path exits non-zero with stderr naming `--passes` and not the path; `--passes 1 --passes 2` exits non-zero with stderr holding `repeated option --passes`; an ancillary chunk with a bad CRC puts a libpng warning on stderr; the encode result's `settings.deflate` is level -1, strategy 0, window bits 15, memory level 8, buffer size 1048576; the normal binary's encode checksum of an 8-bit RGBA input equals its decode checksum; the corrupt binary's encode checksum differs. Fails today (no refusals, no define) on a host with the tools; skips on the dev host.
- `test_benchmark_corpus.py::PngBenchSourceTests::test_corrupt_define_is_never_built` (unit, never skipped): the token `PNG_BENCH_CORRUPT_ENCODE` occurs in `png_bench.c` and in none of `tests/Darkraise.Benchmarks/rows.json`, `tools/benchmarks/run.py`, `.github/workflows/*`; fails today because the source lacks it.
- `test_workflows.py::test_portable_linux_job_checks_bench_tools_before_tool_tests` (unit): the Linux job of `portable-tests.yml` has a step running `tools/ci-tool-check.sh cc=gcc pkg-config pkg:libpng=libpng-dev pkg:zlib=zlib1g-dev` immediately before "Tool tests"; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_benchmark_corpus.py tools/tests/test_workflows.py -v`. Expected: FAIL in the source and workflow tests; `PngBenchBuildTests` skipped on the dev host.

- [ ] **Step 3: Implement**

1. Argument parsing: refuse `--passes` above `SIZE_MAX / sizeof(double)` (message naming `--passes`) and any repeated option (`repeated option <name>`), before any file is read.
   The decode refusals' messages hold `palette`, `bit depth` or `tRNS`.
2. The decode operation's pre-pass checks colour type, bit depth and `tRNS` after `png_read_info` (a flag on the header read), before warmup; the encode operation, which decodes in RGBA mode, is unchanged.
3. `message` buffers written between `setjmp` and `longjmp` become `static`; the warning callback prints `libpng warning: <text>` to stderr.
4. Under `#ifdef PNG_BENCH_CORRUPT_ENCODE`, `encode_body` writes its first row from a copy with one byte XORed with 0xFF.
5. Add the tool-check step to `portable-tests.yml`'s Linux job before "Tool tests".

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS, `PngBenchBuildTests` skipped here; it runs on the pool in Task 10.

- [ ] **Step 5: Commit**

`git commit -m "fix(bench): refuse unequal work in png_bench"` with the four files.

### Task 6: One row registry in the managed bench CLI

**Files:**
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs` (`RowIds`, the run dispatch, option parsing, the `catch`), `tests/Darkraise.Benchmarks/Rows/PngEncodeRow.cs`
- Test: `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`, `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 2026-11-27-portable-benchmark-harness#4, 2026-11-27-portable-benchmark-harness#6, 2026-11-27-portable-benchmark-harness#12, 2026-11-27-portable-benchmark-harness#13, 2026-11-27-portable-benchmark-harness#15, 2026-11-27-portable-benchmark-harness#16

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `BenchCommandTests.cs::Run_EveryListedId_RoutesToItsOwnRow` (unit, theory over `list`'s ids): `bytesOut` is null exactly for the ids whose `rows.json` operation is `decode`, and an id not in `list` exits 2 with `unknown row <id>`; passes today and pins the routing, because a new id added to `list` today falls through to the encode row.
- `BenchCommandTests.cs::Run_OptionsOtherThanEmptyObject_AreRefused` (unit): `--options '{"a":1}'` and `--options '{'` each exit non-zero with a message quoting the value; `--options '{}'` runs; fails today for `{"a":1}` parsed as JSON.
- `BenchCommandTests.cs::Run_RepeatedOption_IsRefused` (unit): `--passes 1 --passes 2` exits 2 with stderr holding `repeated option --passes`; fails today (last wins).
- `BenchCommandTests.cs::Run_Failure_NamesTheExceptionType` (unit): a corrupt PNG input prints a message starting with the exception's type name; fails today.
- `BenchCommandTests.cs::Run_ErrorInputs_ExitNonZero` (unit, table): an option without its value, a missing required option and `run` without a row each exit 2 with stderr starting `usage: darkraise-bench`; `--passes x` exits 2 with stderr `--passes is not an integer: x`, not starting `usage:`; the first three pass today and pin the parser through the rewrite, and the `--passes x` row fails today (it prints the usage line).
- `BenchRowsTests.cs::Encode_DifferentEncoder_GivesDifferentChecksum` (unit): the internal `PngEncodeRow.Run` overload with an encoder that writes different valid pixels gives a checksum different from the default encoder's; `bytesOut` equals the length of an independent `registry.Encode` of the same pixels; fails today to compile (no overload).
- `BenchRowsTests.cs` fixtures: colour type 2 and grey inputs from `tests/Darkraise.Imaging.Testing/PngFixture.cs`; expected checksums computed by the test's own FNV-1a helper over literal pixel bytes, not by `Checksum` from the code under test.

- [ ] **Step 2: Run test to verify it fails**

Run the Task check with the filter narrowed to `FullyQualifiedName~Darkraise.Tests.Benchmarks.`. Expected: build error, then FAIL.

- [ ] **Step 3: Implement**

1. One `(string Id, Func<CodecRegistry, IReadOnlyList<byte[]>, int, int, RowResult> Run)` array serves `list` and `run`; an unknown id prints `unknown row <id>` and exits 2.
2. `--options` must equal `{}` literally; a repeated option prints `repeated option <name>` and exits 2; a non-integer count prints `<name> is not an integer: <value>` and exits 2; the `catch` prints `<ExceptionType>: <message>`.
3. `PngEncodeRow` gains `internal static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes, Action<PixelBuffer, Stream> encode)`; the existing `Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)` calls it with the registry encoder.
4. Format the four files with `csharpier format`.

- [ ] **Step 4: Run test to verify it passes**

Run the same command. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(bench): route each row id to its own row"` with the four files.

### Task 7: run.py table, corpus and ledger validation

**Files:**
- Modify: `tools/benchmarks/run.py` (`load_table`, the build substitution, `read_corpus`, `commit`, `virtualization`, `ledger`), `tools/ci-tool-check.sh`
- Test: `tools/tests/test_bench_run.py`, `tools/tests/test_ci_tool_check.py`

**Interfaces:**
- Consumes: none
- Produces: Contracts "Tool-spec part pattern", "Natives key pattern", `runAttempt` of "Bench report fields", "Bench messages" (the first two)

**Items:** 2026-11-27-portable-benchmark-harness#12, 2026-11-27-portable-benchmark-harness#13, 2026-11-27-portable-benchmark-harness#14, 2026-11-27-portable-benchmark-harness#16

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security, lang-bash, lang-python

- [ ] **Step 1: Write the failing test**

- `test_bench_run.py::TableTypeTests` (unit, table): a list `id`, a string `bar`, a boolean `bar`, a zero `bar`, a list `native`, a non-string `operation`, a string `tools`, a non-boolean `gated`, a non-object `options`, a natives key `../x`, a tool spec `-x`: each run ends with exit 2 and a report holding one harness error naming the key, no traceback on stderr; fails today with `TypeError` tracebacks.
- `test_bench_run.py::test_build_paths_are_quoted` (integration): a stub source in a directory named `with space $x` builds and runs; fails today (the shell splits the path).
- `test_bench_run.py::test_corpus_sha256_mismatch_is_refused` (unit): a same-size corpus file with different bytes is refused naming the file, and a pin without `sha256` is refused with `input not pinned by hash: <name>`; the fixture's `pin()` writes hashes; fails today.
- `test_bench_run.py::LedgerTests` (unit, table; each report written with the four host facts): a missing report, a non-JSON report and a report without `rows` each print `cannot read the report: ...` and exit non-zero without a traceback; a commit of `""` or `None` (git failing, timing out or missing, by patching the git call), a run id `local` or empty, a null `hostname`, `cpu`, `pinnedCpu` or `virtualization`, and a corrupt `results.jsonl` line are each refused; a second `runAttempt` of a kept run id is accepted, the same attempt twice refused, and a line without `runAttempt` counts as attempt 1. Fails today on most rows.
- `test_bench_run.py::test_run_attempt_recorded` (unit, table): a run with `GITHUB_RUN_ATTEMPT=2` gives a report with `runAttempt == 2` and a `ledger` line with `runAttempt == 2`; `GITHUB_RUN_ATTEMPT` of `0`, `x` and unset each give `runAttempt` null in the report; fails today (no field).
- `test_bench_run.py::test_virtualization_unknown_is_none` (unit): with `systemd-detect-virt` missing or printing nothing, `virtualization()` returns `None`; fails today (`"unknown"`).
- `test_ci_tool_check.py` (unit, table): `-x`, `a=-x`, `pkg:-x=y`, `pkg:x=-y`, `pkg:x*=y` each exit 2 before any install; `cc=gcc pkg-config pkg:libpng=libpng-dev pkg:zlib=zlib1g-dev` passes the usage check; fails today for the first four and the glob.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_bench_run.py tools/tests/test_ci_tool_check.py -v`. Expected: FAIL in the cases above.

- [ ] **Step 3: Implement**

1. `load_table` checks every key's type as the spec's U7 lists, the natives key pattern and the tool-spec pattern (`re.fullmatch`), raising the existing harness error type so `run()` writes a report.
2. `shlex.quote` `{source}` and `{out}` in the build command.
3. `read_corpus` hashes each file against its `sha256` pin; a missing hash is refused.
4. `commit()` returns `None` on a non-zero exit, a timeout or a missing git; `virtualization()` returns `None` when the command is missing, times out or prints nothing.
5. `run` records `runAttempt` from `GITHUB_RUN_ATTEMPT` (positive integer or null); the ledger line copies it; `ledger` reads the report inside one guarded block, refuses the cases above, and dedupes on run id plus attempt (missing or null is 1).
6. `ci-tool-check.sh` checks each part against the pattern in its usage loop and exits 2 otherwise.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(bench): validate the table, corpus and ledger"` with the four files.

### Task 8: run.py reports, measurement checks and test gaps

**Files:**
- Modify: `tools/benchmarks/run.py` (report creation, `host_block`, `missing_v3_flags`, `loadavg`, `summary_lines`, `run_side`, `measure`, `report_row`, the `--summary` writer)
- Test: `tools/tests/test_bench_run.py` (`Fixture`, the stub)

**Interfaces:**
- Consumes: Contracts "Bench report fields" (`runAttempt` from Task 7)
- Produces: Contracts "Bench report fields" (`cpuinfoPath`, `system`, `stderr`), "`BENCH_CPUINFO`", the load warning of "Bench messages"

**Items:** 2026-11-27-portable-benchmark-harness#9, 2026-11-27-portable-benchmark-harness#11, 2026-11-27-portable-benchmark-harness#13, 2026-11-27-portable-benchmark-harness#15, 2026-11-27-portable-benchmark-harness#19

**Depends on:** Task 7

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `test_bench_run.py::test_fixture_runs_never_read_the_host_cpuinfo` (unit): every subprocess `Fixture` starts has `BENCH_CPUINFO` set and `GITHUB_RUN_ATTEMPT` removed; a run whose `BENCH_CPUINFO` file lacks `avx2` ends with the x86-64-v3 harness error; an unreadable `BENCH_CPUINFO` is refused; the report's `host.cpuinfoPath` is the path given. Fails today (no variable).
- `test_bench_run.py::test_stopped_report_names_its_host` (unit): the x86-64-v3 refusal's report has a host block with `system`, a toolchain holding only `cc`, and the summary prints the host line after the harness errors; a run in process through `run_in_process` (extended with a `system` argument) with `platform.system` patched to `Darwin` is refused with a harness error, its host block has the same keys with the Linux-only ones null, `system == "Darwin"` and the hostname set, and patched readers of `/proc/cpuinfo`, `/proc/loadavg`, `os.sched_getaffinity` and `systemd-detect-virt` record no call; fails today (host null).
- `test_bench_run.py::test_summary_lines_also_on_stdout` (unit): `--summary` appends lines to the file and prints the same lines to stdout; fails today.
- `test_bench_run.py::test_row_keeps_stderr_tails` (unit): a successful row whose stub prints 25 stderr lines keeps the last 20 per side under `stderr.managed` and `stderr.native`; a timed-out stub that prints before sleeping keeps its partial stderr; a stub that prints nothing to stderr gives `stderr == {"managed": [], "native": []}`; fails today.
- `test_bench_run.py::test_load_warning_and_unreadable_loadavg` (unit, in process with `loadavg()` patched): `loadavgAfter` one-minute 2.5 prints `::warning::` and the exit code is unchanged; `loadavg()` returning `None` does not fail the run; fails today (raises, never judged).
- `test_bench_run.py::test_result_identity_and_stable_sizes` (unit, table): a managed result with another `row`, a native result whose `row` is not `png.<operation>`, a result with the wrong `side`, and an encode stub whose `bytesOut` differs between rounds on one side (error names the side, input index and both sizes) are each refused; fails today.
- `test_bench_run.py` gap tests (unit; each passes today and pins an untested path through the rewrite):
  - `test_bytes_out_validation` (table): an encode stub printing two sizes for three inputs, and one printing a zero size, each give the row error `managed returned an invalid bytesOut: expected 3 positive sizes`.
  - `test_encode_row_alone_skips_cross_check`: `--rows png.encode` ends with the row's `error` null and no harness error.
  - `test_zero_and_negative_counts_refused` (table): `--rounds 0`, `--passes 0` and `--warmup -1` each exit 2 with stderr holding `--rounds and --passes must be at least 1, --warmup at least 0`.
  - `test_resolve_corpus_branches` (table): an unknown corpus id gives `unknown corpus <id>`; a `pathGlob` not ending `/**` gives `has pathGlob <glob>, not <dir>/**` (the read-error and size branches are already pinned by `test_input_checks` and `test_malformed_results_and_corpus_fail_the_row_and_keep_the_report`).
  - `test_native_process_failures` (table): a native stub exiting 3 gives the row error `native process exited 3` with its stderr tail kept; one printing `not json` gives `native printed no single JSON object`.
  - `test_os_error_paths`: a `--managed` path that does not exist gives the row error starting `managed process could not start:`; in process with `BUILD_TIMEOUT` patched to 0.1 and a build that sleeps 5 s, the native's error starts `native png failed to build: timed out after`.
  - `test_malformed_tables` (table): a row missing `gated` gives `every row needs id, corpus, native, operation, compare, options, bar, gated`; a row naming native `nope` gives `names an unknown native nope`; a native without `build` gives `needs a source and a build`.
  - `test_summary_gated_text`: a gated row over its bar prints `(gated)` in its summary line and an ungated row over its bar prints `(not gated)`.
  - Delete `test_table_row_not_listed`.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_bench_run.py -v`. Expected: FAIL in the new behaviour tests.

- [ ] **Step 3: Implement**

1. One CPU-info path (`BENCH_CPUINFO` or `/proc/cpuinfo`) for flags and model name, recorded as `cpuinfoPath`; an unreadable file is the "none readable" refusal.
2. Fill the host block and toolchain (`cc`) right after the report is created; a non-Linux host keeps the same keys with Linux-only ones null and `system` always set; `summary_lines` tolerates nulls and prints the host line after harness errors.
3. `loadavg()` returns `None` on error; judge `loadavgAfter`'s one-minute figure above 2.0 with a `::warning::` line.
4. Keep per-side stderr tails of round one; check result `side` and `row`; in `measure`, require equal `bytesOut` across rounds per side; `report_row` takes round one's sizes.
5. `--summary` also prints its lines to stdout.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(bench): name the host and check each result"` with the two files.

### Task 9: Bench, fuzz and AOT documents

**Files:**
- Modify: `docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md` (§2, §3.3, §3.7), `tests/Darkraise.Benchmarks/README.md`, `CLAUDE.md` (the AOT command line), `tests/Darkraise.AotTests/README.md` (`:74`)

**Interfaces:**
- Consumes: Contracts "Bench report fields", "`BENCH_CPUINFO`", "Bench messages"
- Produces: none

**Items:** 2026-11-27-portable-benchmark-harness#5, 2026-11-27-portable-benchmark-harness#7, 2026-11-27-portable-benchmark-harness#10, 2026-11-27-portable-benchmark-harness#11

**Depends on:** Task 2, Task 5, Task 7, Task 8

**Evaluation:** files 2 - spec 1 - coupling 1 - risk 0 = 4

- [ ] **Step 1: No new test, because the edits are prose no script reads; `tools/tests/test_bench_run.py` and `test_benchmark_corpus.py` still pass after them**

- [ ] **Step 2: Edit**

1. Bench spec §3.3's build string adds `zlib` (review record amendment A4); §2 says the libpng version differs by host and each report records it; §3.7's report schema, ledger line and refusals gain `runAttempt`, `host.cpuinfoPath`, `host.system`, row `stderr`, the run-id-plus-attempt dedupe and Task 7's refusals, with its A8 and A18 descriptions following; each edit marked "amended 2026-11-29, register sweep 2".
2. Bench README: the ledger fields and new report fields; the decode checksum is from a second RGBA decode, not the timed one; the managed side runs at x86-64-v3 while `png_bench` uses the distribution's libpng and zlib; the load threshold 2.0; `BENCH_CPUINFO`; placeholders are substituted quoted and written bare; the bench job refuses six other inputs (`:73`).
3. CLAUDE.md's "(the dev host and the pool have no AVX2)" and `tests/Darkraise.AotTests/README.md:74` become "the default build uses 128-bit paths only; the dev host and both pool hosts have AVX2, which `-p:IlcInstructionSet=x86-64-v3` reaches".

- [ ] **Step 3: Verify**

Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS.

- [ ] **Step 4: Commit**

`git commit -m "docs(bench): amend the spec and READMEs"` with the four files.

### Task 10: Push and bench dispatch

**Files:**
- Modify: `docs/dforge/registers/2026-11-27-portable-benchmark-harness.md` (#8 note and the closing notes), `docs/dforge/registers/2026-11-27-fuzz-harness.md`, `docs/dforge/registers/2026-11-27-conformance-corpora.md`, `docs/dforge/registers/2026-11-24-codec-architecture.md`

**Interfaces:**
- Consumes: every earlier task's commits
- Produces: none

**Items:** 2026-11-27-portable-benchmark-harness#8

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9

**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because this task observes CI runs; A22 and A23 are read from their logs**

- [ ] **Step 2: Push and wait**

Run the Integration check. Expected: the pool run green; its log shows the tool-check step passed and `PngBenchBuildTests` ran (not `skipped`). A red run is fixed in a new commit and pushed again; A22 is read on the last commit.

- [ ] **Step 3: Dispatch the bench job**

Run: `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true`. Expected: exit 0; the report artifact holds both PNG rows and no error; `gh run view <id> --log` holds the summary lines `run.py --summary` printed.

- [ ] **Step 4: Record**

Write the summary lines into bench #8's note; give each closed row a note naming, per sub-finding, its spec unit (U1-U10) or the spec's Decision 6 ruling (A24).

- [ ] **Step 5: Commit**

`git commit -m "docs(registers): record register sweep 2 runs"` with the register files.
