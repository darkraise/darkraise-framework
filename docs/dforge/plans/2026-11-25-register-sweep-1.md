# Register sweep 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Close the owner-independent open rows of the ci-on-ghr and codec-architecture registers: registry decode resolution, BMP bit depth, PNG resource bounds and metadata buffers, the SCML budget, export-preset data loss, regression tests for the hardening fixes, and the CI test follow-ups.

**Architecture:** Each register row is one feature slice in the file that owns it: `CodecRegistry`, `BmpCodec`, `PngCodec`/`PngChunkReader`, `ScmlImport`, `ExportPresetStore`, the test helpers and `tools/ci-summary.py`. Every check is a push of `feat/register-sweep-1` to the ghr pool; throwaway `feat/register-sweep-1-*` branches carry the TRX probe, the Win32UI compile check and the per-fix mutants.

**Tech Stack:** .NET 10, C#, xUnit v3 on Microsoft Testing Platform, System.Text.Json source generation, Python 3 standard library, GitHub Actions.

**Spec:** docs/dforge/specs/2026-11-25-register-sweep-1-design.md

**Execution:** inline — `claude --model opus --effort high` — highest task total 8 (Tasks 5 and 8, risk 3) needs the Opus row

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — in place in the primary checkout (spec Decision 7, `Worktree: in-place`): `git switch -c feat/register-sweep-1` from `master`; nothing is installed, since nothing builds locally

**Plan review:** 2026-11-25 — dforge:judge-opus — executability 14 / coherence 17 / coverage 14 / assumptions 15 (round 1)

## Global Constraints

- No build or test runs on the dev host (spec Decision 6), the Python tool tests included. Every check is a push of `feat/register-sweep-1` and its pool run, read with `tools/ci-wait.sh` (exit 0 green, 1 a job failed, 3 a hosted job, 2 no run). A run's per-test failures are in the Summary step log: `gh api repos/{owner}/{repo}/actions/jobs/<job id>/logs`.
- Pushes go to `feat/**` only, each prefixed `ALLOW_PUSH=1`: `feat/register-sweep-1`, and the throwaway `feat/register-sweep-1-trx-probe`, `feat/register-sweep-1-win32ui-build` and `feat/register-sweep-1-mutant-<n>`. Throwaway branches are cut from the sweep's head, never merged, and deleted afterwards with `ALLOW_PUSH=1 git push origin --delete <branch>`. Never push `master` or a tag.
- Every check is a push, so a task commits before each push: Step 2's push carries the test commit, Step 4's the implementation. Never rewrite a pushed commit.
- The primary checkout is on `feat/register-sweep-1` for the whole run and returns to `master` only at the merge (Finish: merge). No git worktree is created. A throwaway branch is made in place and left at once: `git switch -c <throwaway>` from the sweep's head, commit, push, `git switch feat/register-sweep-1`, `git branch -D <throwaway>`.
- No new exclusion trait; no test removed (spec A17). The portable leg keeps `--minimum-expected-tests 4000`, `--timeout 3600s` and its trait filters on `feat/register-sweep-1`; only a mutant branch may narrow them (Fable ruling 24).
- Commit messages: `<type>(<scope>): <subject>`, type one of feat|fix|docs|style|refactor|test|chore|perf, subject ≤50 chars, imperative, no attribution lines. `docs/dforge/` is gitignored: `git add -f` there.
- Comments only where the why is non-obvious; never reference the task, the row or the review.
- Fable's spec rulings 1-26 (the spec's `## Review rulings`) are binding where they refine §3.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **`ManualClock`** — `tests/Darkraise.Tests/ManualClock.cs`, `internal sealed class ManualClock : TimeProvider`, namespace `Darkraise.Tests`. `TimestampFrequency` = `TimeSpan.TicksPerSecond`; `GetTimestamp()` = elapsed ticks; `GetUtcNow()` = `2026-10-16T00:00:00Z` + elapsed; `TimeSpan Elapsed`; `CreateTimer` returns a timer driven only by `Advance`; `void Advance(TimeSpan duration)` fires each timer that falls due on the way, in due order, each at its own due time (the clock reads that due time inside the callback), re-arms included, on the calling thread.
- **`PngChunkReader.Read(IByteSource source, CancellationToken cancellationToken = default)`** — the `readImageData` parameter is gone; IDAT payloads are never read by the walk; a zero-length IDAT's CRC is still checked during the walk.
- **`PngChunkReader.VerifyImageData(IByteSource source, PngFile png, CancellationToken cancellationToken)`** — CRC-checks every recorded IDAT segment in file order in 64 KiB slices, checking the token at least once per 16 slices; on a mismatch throws `MalformedFileException("The PNG IDAT chunk fails its CRC check.")`.
- **`PngChunkReader.Inflate(byte[] array, int offset, int count)`** (private) — the iCCP and iTXt readers pass the chunk array and a range.
- **`AtomicWriteChannel.PresetBackup`** — `AtomicWriteChannel.Of("preset-backup")`; its fault points are `preset-backup.temp-write`, `preset-backup.temp-written`, `preset-backup.pre-rename`.
- **Backup path** — `<presets path>.bak`, i.e. `export-presets.json.bak` beside the presets file.
- **`ScmlUpdate.Plan(..., CodecRegistry registry)`** — an `internal static` overload with the public `Plan`'s parameters plus a trailing `CodecRegistry registry`; the public `Plan` passes its default registry.
- **Budget message** — unchanged: `the project's images take more than {ByteText(maxDecodedBytes)} decoded`, through `Unreadable(file.Name, scml, …)`.
- **Throwaway branches** — `feat/register-sweep-1-trx-probe` (Task 2), `feat/register-sweep-1-win32ui-build` (Task 12), `feat/register-sweep-1-mutant-<n>` for n = 1-9 (Task 11), numbered as Task 11's table.

## Assumptions (evidence)

- `ChangeDebouncer` reports only from its timer callback, created through the injected `TimeProvider` — `src/Darkraise/Git/Watching/ChangeDebouncer.cs` constructor (`_time.CreateTimer`) and `OnTimer` (`_report(kinds)`), read 2026-11-25.
- `CrawlClient` uses only `GetUtcNow` and `Task.Delay(…, _clock)` (Fable ruling 16); whether `CrawlClientTests` depends on its old clock's fire-everything-at-target order is unverified — Task 1 verifies it.
- The pool's TRX `TestMethod@name` drops the Theory data row — portable run 45545367273, job 138975316242 (2026-11-25), lists `TileByTile_EqualsOneBuffer_ForEachPreview` three times; whether `UnitTestResult@testName` carries the row is unverified — Task 2 verifies it.
- `portable-tests.yml` builds only `tests/Darkraise.Tests/Darkraise.Tests.csproj` (`Build` step), so a Win32UI test edit is compiled by no push run — read 2026-11-25; Task 12 adds the throwaway compile check.
- `ci.yml`'s concurrency group is per ref, so mutant branches queue without cancelling each other (Fable ruling 4).
- On Linux, a .NET `FileStream` opened with `FileShare.None` takes an advisory lock that makes another .NET open of the file throw `IOException` — the codec-architecture final-fix report ("exclusive FileShare.None open after Dispose (flock on Unix)", `ByteSourceTests`), 2026-11-24; Task 8's locked-at-load row relies on it and its CI run confirms it.
- The CI line's `local:` commands are what CI runs; none is run on this host (Global Constraints, spec Decision 6).
- `ExportJsonContext` serializes camelCase (`ExportJsonContext.cs`), so the array key is `presets` — read 2026-11-25.

## Task index

1. Shared manual clock and the debouncer recorder on it
2. CI summary names Theory rows
3. Registry decodes with the codec whose sniff matched
4. BMP reports its stored bit depth and the RLE bound ruling
5. PNG checks limits before the IDAT CRC pass
6. PNG metadata inflate through CodecBuffers
7. SCML budget before decoding
8. Export presets skip bad entries and keep a backup
9. Regression tests for the PNG, GIF and DFP hardening fixes
10. Regression tests for the registry, IO, pixel and SCML hardening fixes
11. One mutant run per hardening fix
12. Windows A10 asserts real resolution

---

### Task 1: Shared manual clock and the debouncer recorder on it

**Files:**
- Create: `tests/Darkraise.Tests/ManualClock.cs`
- Create: `tests/Darkraise.Tests/ManualClockTests.cs`
- Modify: `tests/Darkraise.Tests/Git/ChangeDebouncerTests.cs` (the `Recorder` class, the private `ManualClock`, every test using `Recorder`)
- Modify: `tests/Darkraise.Tests/Crawling/CrawlClientTests.cs` (the private `ManualClock` near the end of the class)

**Interfaces:**
- Produces: `ManualClock` (Contracts).

**Items:** 2026-11-25-ci-on-ghr#4, 2026-11-25-ci-on-ghr#6

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/ManualClockTests.cs::The_test_assembly_has_one_manual_time_provider` (unit): given the `Darkraise.Tests` assembly, asserts `typeof(ManualClockTests).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(TimeProvider)))` is exactly `[typeof(ManualClock)]`; fails today because the assembly holds two private `ManualClock` classes and no shared one (it does not compile until the shared class exists, which is its failure on the first push).
- `tests/Darkraise.Tests/ManualClockTests.cs::Advance_fires_due_timers_in_order_at_their_own_due_time` (unit): given timers due at 30 ms and 10 ms, and a 10 ms timer whose callback re-arms itself for 15 ms, `Advance(40 ms)` records callback order `[10 ms timer, re-armed timer at 25 ms, 30 ms timer]` with `Elapsed` read inside each callback equal to its due time, and `Elapsed` 40 ms afterwards; `GetUtcNow()` equals `2026-10-16T00:00:00Z` + 40 ms.

- [ ] **Step 2: Run test to verify it fails**

Commit the test file alone (`test(clock): pin one shared manual clock`), then run: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, the Build step fails with CS0246 for `ManualClock` in `ManualClockTests.cs`.

- [ ] **Step 3: Implement**

1. `ManualClock` per Contracts, taking the debouncer copy's `Advance` loop (due-order, re-arm-aware) and adding `GetUtcNow`.
2. Delete both private `ManualClock` classes; both test classes use the shared one (CrawlClientTests' fixed epoch is the Contracts epoch).
3. `Recorder` takes a `ManualClock` (constructing the `ChangeDebouncer` with it as `time`) and timestamps reports with `clock.Elapsed`. `Next()` advances in 10 ms steps until a report is in `Reports`, failing with "no change was reported" after `debounce × ChangeDebouncer.MaxDelayFactor` without one. `AssertQuiet(period)` advances by `period` in 10 ms steps and asserts no report arrived. `Reports.TryTake` is called without a timeout.
4. The two `BlockingReports` tests (a report handler blocked on purpose while `Dispose` runs) keep real threads and real time; no other test in the class keeps a `Thread.Sleep`, `Stopwatch` or timed `TryTake`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(git): drive the debouncer recorder by hand`), then run: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0; the Summary step lists `ChangeDebouncerTests` and `CrawlClientTests` with no failures. If a `CrawlClientTests` test fails on the clock's ordering, that verifies the open assumption against the plan: fix the test's expectation only when the old clock's order was itself the bug, otherwise rule through the ladder. Record in the ledger the inspection line "no `Thread.Sleep`, `Stopwatch` or timed `TryTake` in `ChangeDebouncerTests` outside the two `BlockingReports` tests", with the `rg` command and its output.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 2: CI summary names Theory rows

**Files:**
- Modify: `tools/ci-summary.py` (`read_suite`, the `names` lookup)
- Modify: `tools/tests/test_ci_summary.py`
- Create: `tools/tests/fixtures/trx/theory.trx`

**Interfaces:**
- Produces: none.

**Items:** 2026-11-25-ci-on-ghr#5

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

First read the real attributes (Fable ruling 9): on the throwaway branch `feat/register-sweep-1-trx-probe`, add a step after `Test` in `portable-tests.yml` that prints, with a Python one-liner over `test-results/core/*.trx`, every `UnitTest` and `UnitTestResult` element whose `TestMethod@name` is `TileByTile_EqualsOneBuffer_ForEachPreview` (their `name`, `testName`, `className` and `id`/`testId` attributes). Push it, read the step log, delete the branch. If no `testName` carries the data row, stop the task and record the finding as a ruling instead of changing the script.

- `tools/tests/test_ci_summary.py::CiSummaryTests::test_theory_rows_are_named_by_their_display_name` (unit): given `theory.trx` — two `UnitTest`/`UnitTestResult` pairs of one Theory copied verbatim from the probe's output except that one row's outcome is set to `Failed` with an error message added, plus one Fact — asserts the rendered failure line names the failing row by its `testName` (qualified by the class when `testName` lacks it) and the slowest list holds two distinct names for the two rows, while the Fact is named `Class.Method`; fails today because both rows render as `Class.Method`.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(ci): pin Theory row names in the summary`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, the Tool tests step fails `test_theory_rows_are_named_by_their_display_name`.

- [ ] **Step 3: Implement**

1. In `read_suite`, keep both the `TestMethod` class name and name per `UnitTest` id. A result's name is its `testName` when non-empty — prefixed with `className` + `.` when `testName` does not start with `className` — else `className.name` as today.
2. Nothing else in the rendering changes.

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(ci): name Theory rows in the summary`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0; the Summary step's slowest list shows the `TileByTile_EqualsOneBuffer_ForEachPreview` rows under distinct names. Ledger: the probe run id and the attribute values copied.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 3: Registry decodes with the codec whose sniff matched

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`DetectIn`, `Detect`, `ResolveDecoder`)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryResolutionTests.cs`
- Modify: `docs/dforge/specs/2026-11-24-codec-architecture-design.md` (§3.5)
- Modify: `CHANGELOG.md` (`## [Unreleased]`)
- Modify: `docs/dforge/registers/2026-11-24-codec-architecture.md` (row #13 note)

**Interfaces:**
- Produces: decoding through the matched codec, which Task 12's `Detect` assertions read.

**Items:** 2026-11-24-codec-architecture#13

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `CodecRegistryResolutionTests.cs::A_declining_higher_priority_codec_never_decodes` (unit): given a registry of a fake `"fake"` codec `H` at priority 10 whose `Sniff` returns false and whose `Identify`/`Decode`/`DecodeRegion` throw `InvalidOperationException("H was asked")`, and a fake `"fake"` codec `L` at priority 0 whose `Sniff` matches and which decodes a 1×1 pixel of value `0x4C`, asserts `Detect` returns `L.Format` (same instance), and `Identify`, `Decode` into a `BufferSink`, `DecodeToBuffer` and `DecodeRegion` each succeed with pixel `0x4C`; a second case where both `Sniff`s miss, `H`'s `SniffWithHint` declines and `L`'s accepts `.fake`, decodes through `L` with the hint `.fake`; fails today because `ResolveDecoder` returns `Find("fake", Decode)` = `H`, which throws (wrapped as `CodecFaultException`).
- `CodecRegistryResolutionTests.cs::Find_and_Encode_still_take_the_highest_priority` (unit): with the same two codecs both encoding (H writes `0x48`, L `0x4C`), asserts `Find("fake", Encode)` is `H` and `Encode` writes `[0x48]`; and with equal priorities the earlier added wins `Find`; passes today and must keep passing (A3).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(codecs): pin decoding by the matching codec`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, `A_declining_higher_priority_codec_never_decodes` fails with `CodecFaultException`.

- [ ] **Step 3: Implement**

1. `DetectIn` returns the matching `IImageCodec?` (same order: every decoding codec's `Sniff`, then `SniffWithHint` only when all missed). `Detect` returns `DetectIn(...)?.Format`.
2. `ResolveDecoder` uses the returned codec; the `Find` call and its `CodecUnavailableException` go. The `KnownSignatures` path, the input-size, frame-index and multi-frame checks are unchanged.
3. Codec-architecture spec §3.5: "decoding then resolves `Find(id, Decode)`" becomes "decoding uses the codec whose `Sniff` (or `SniffWithHint`) matched"; the "for each operation the registry picks … the highest priority, then the earliest added" sentence is limited to encoding and `Find`, with "detection asks in that order and decoding uses the codec that matched; A10 holds when both codecs recognise the content".
4. CHANGELOG `[Unreleased]` → `### Changed`: one line saying registry decode calls use the codec whose sniff matched.
5. Row #13 note (`scripts/register set … 13 planned --note …`): "decode half fixed; AddWindowsCodecs skips a WIC codec whose id a portable codec fully covers, which removes the fallback a declining portable codec would need — revisit with the first M2 portable JPEG or TIFF codec (Fable spec ruling 20)".

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(codecs): decode with the codec that matched`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4 (`git add -f` the spec).

### Task 4: BMP reports its stored bit depth and the RLE bound ruling

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs` (`Describe`, `BmpHeader`/`MaskChannel` use)
- Modify: `src/Darkraise/Imaging/Codecs/ImageInfo.cs` (the `BitsPerSample` doc comment)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpCodecTests.cs`
- Modify: `docs/dforge/specs/2026-11-24-codec-architecture-design.md` (the "(the source depth)" clause in §3.4)
- Modify: `docs/dforge/registers/2026-11-24-codec-architecture.md` (rows #4 and #11 notes)

**Interfaces:**
- Produces: none.

**Items:** 2026-11-24-codec-architecture#4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `BmpCodecTests.cs::Identify_reports_the_stored_bit_depth` (unit, Theory): rows (built with the file's existing BMP fixture builder) 1-bit palette → 1, 4-bit palette → 4, 8-bit palette → 8, 24-bit → 8, 32-bit no masks → 8, 16-bit default → 5, `BI_BITFIELDS` 16-bit 5-6-5 → 6, `BI_BITFIELDS` 32-bit 10-10-10 → 10, `BI_BITFIELDS` with all three colour masks zero → 1, RLE4 → 4, RLE8 → 8; asserts `Identify(...).BitsPerSample` and `Decode`'s returned `ImageInfo.BitsPerSample` equal the row's value; fails today because every row reports 8.
- `BmpCodecTests.cs::An_end_of_bitmap_RLE_stream_paints_the_whole_declared_size_black` (unit): given an RLE8 BMP 300×200 whose pixel data is the two bytes `00 01`, asserts the decode is 300×200 `Bgra8` with every pixel `00 00 00 FF`; and with `DecodeLimits` `MaxPixels` 59,999, asserts `ImageLimitExceededException` and that a recording sink's `Begin` was never called. Passes today (A8 pins the ruling).

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(bmp): pin the stored bit depth`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, `Identify_reports_the_stored_bit_depth` fails for every row except the 8-bit ones.

- [ ] **Step 3: Implement**

1. `Describe` reports: palette (bit count 1, 4, 8, RLE4, RLE8) → the bit count; 24-bit and 32-bit without masks → 8; masked → the widest of the red, green and blue `MaskChannel` bit counts (lowest to highest set bit), alpha never counted, 1 when all three are zero.
2. `ImageInfo.BitsPerSample` comment: "The bit depth of one sample in the source, for a palette image the index depth; it may differ from `PixelFormat`'s."
3. Codec-architecture spec §3.4: "(the source depth)" gains ", for a palette image the index depth".
4. No behaviour of the RLE decode changes (spec §3.5 ruling).
5. Register notes: row #4 "WicCodec reports 8 or 16 whatever the stored depth; unchanged (Decision 3) — align with the Windows leg and the M2 codecs (Fable spec ruling 26)"; row #11 "BMP half closed by ruling: a BMP RLE file under 100 bytes can make the sink allocate MaxPixels × 4, so DecodeLimits is the only bound and callers with untrusted input must set it (Fable spec ruling 21)".

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(bmp): report the stored bit depth`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 5: PNG checks limits before the IDAT CRC pass

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngChunkReader.cs` (`Read`, `CrcMatches`, new `VerifyImageData`)
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngCodec.cs` (`Identify`, `Decode`)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngChunkReaderTests.cs` (five `Read(..., readImageData)` calls; `Read_ACriticalChunkWithABadCrc_IsMalformed`)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngEncoderTests.cs` (two `Read` calls)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngCodecDecodeTests.cs`

**Interfaces:**
- Produces: `PngChunkReader.Read`, `PngChunkReader.VerifyImageData` (Contracts), used by Tasks 6 and 9.

**Items:** 2026-11-24-codec-architecture#11

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `PngCodecDecodeTests.cs::A_refused_size_reads_no_image_data` (unit, Theory): rows — an IHDR of 70,000×70,000 under default limits; a 4,000×4,000 RGBA IHDR whose one IDAT holds 1,000 bytes (too small for its size) — through a recording `IByteSource` that logs every `ReadAt` range; asserts `ImageLimitExceededException` (row 1) or `MalformedFileException` (row 2), and that no logged range overlaps an IDAT payload; fails today because `Read(readImageData: true)` reads every IDAT payload for its CRC first.
- `PngCodecDecodeTests.cs::A_bad_IDAT_CRC_is_refused_before_the_sink_begins` (unit, Theory): rows — a valid PNG with one IDAT CRC byte flipped; a valid PNG with a zero-length IDAT inserted whose CRC is wrong; asserts `MalformedFileException` with message `The PNG IDAT chunk fails its CRC check.` and a recording sink whose `Begin` was never called. Passes today and must keep passing (A7).
- `PngCodecDecodeTests.cs::Cancelling_during_the_CRC_pass_stops_before_the_sink` (unit): given a PNG of 4 MiB of incompressible IDAT data within the limits, read through a source that cancels the token once a read lands past the first 2 MiB of IDAT payload, asserts `OperationCanceledException`, no sink `Begin`, and no read past 3 MiB of payload; fails today because the walk checks the token only once per 4,096 chunks, so a single large IDAT is read whole for its CRC.
- `PngChunkReaderTests.cs::VerifyImageData_refuses_a_bad_IDAT_CRC` (unit): the IDAT case of `Read_ACriticalChunkWithABadCrc_IsMalformed` moved here — `Read` succeeds on the file, `VerifyImageData` throws `MalformedFileException` `The PNG IDAT chunk fails its CRC check.`; the non-IDAT critical case stays on `Read`.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(png): pin limits before the IDAT CRC pass`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
This commit leaves out `VerifyImageData_refuses_a_bad_IDAT_CRC` (it needs `VerifyImageData` to compile); Step 4's commit adds it with the implementation.
Expected: exit 1, `A_refused_size_reads_no_image_data` and `Cancelling_during_the_CRC_pass_stops_before_the_sink` fail.

- [ ] **Step 3: Implement**

1. `Read(source, ct)` per Contracts: the `readImageData` parameter goes; IDAT payloads are not read; a zero-length IDAT still has its four CRC bytes checked during the walk (no segment recorded). Ancillary and other critical chunks keep their walk-time CRC checks. Update the nine call sites (two in `PngCodec`, five in `PngChunkReaderTests`, two in `PngEncoderTests`).
2. `VerifyImageData(source, png, ct)` per Contracts, reusing the 64 KiB slice fold; checks `ct` at least once per 16 slices.
3. `PngCodec.Decode`: `Read`, `CheckImage`, the `MaxDecompressedBytes` check, the deflate-ratio check, `VerifyImageData`, then `sink.Begin`. `Identify` is unchanged apart from the call shape.

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(png): check limits before the IDAT CRC pass`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 6: PNG metadata inflate through CodecBuffers

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngChunkReader.cs` (`ReadIccp`, the iTXt reader, `Inflate`)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngChunkReaderTests.cs`

**Interfaces:**
- Consumes: `PngChunkReader.Read` (Contracts).
- Produces: `PngChunkReader.Inflate` signature (Contracts), internal to the file.

**Items:** 2026-11-24-codec-architecture#5

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `PngChunkReaderTests.cs::Metadata_inflate_acquires_its_buffers_through_CodecBuffers` (unit): with `CodecBuffers.AcquiredForTests` recording lengths on this thread, `Read` of a PNG whose iCCP profile inflates to 300,000 bytes (larger than the first growth size) returns the same profile bytes as the fixture and records, contiguously and in this order within the inflate's requests, the 81,920-byte scratch, at least two growth requests (the first no larger than 81,920) and then the result request of exactly 300,000 (later requests by `Read` for other chunks, such as IEND's zero-length one, are not part of the inflate), with no request over `MaxMetadataBytes + 81,920`; `AcquiredForTests` is `[ThreadStatic]`, so only this thread's requests are recorded; the same holds for a compressed iTXt XMP packet; fails today because `Inflate` allocates with `new` and `MemoryStream`, so the hook sees none of them.
- `PngChunkReaderTests.cs::A_metadata_stream_past_the_cap_yields_nothing` (unit): an iCCP that inflates past 16 MiB yields `IccProfile` null and no recorded request over `PngChunkReader.MaxMetadataBytes`; passes today only for the null half.
- `PngChunkReaderTests.cs::An_uncompressed_XMP_packet_is_allocated_through_CodecBuffers` (unit): an uncompressed iTXt XMP packet of 100,000 bytes records one request of exactly 100,000; fails today because of `text.ToArray()`.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(png): pin metadata buffer acquisitions`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, the first and third tests fail on the recorded lengths.

- [ ] **Step 3: Implement**

1. `ReadIccp(byte[] chunk)` and the iTXt reader pass `(array, offset, count)` to `Inflate` per Contracts; `Inflate` reads through `new MemoryStream(array, offset, count, writable: false)`.
2. Scratch: `CodecBuffers.Rent(81_920)`, returned in `finally`. Output: a rented buffer, first no larger than the scratch, doubled by renting a larger one and copying, capped at `MaxMetadataBytes` (past the cap the result is null, as today), returned in `finally`. Result: `CodecBuffers.Allocate(length)` copied from the growth buffer. The Adler-32 check is unchanged.
3. The uncompressed iTXt copy uses `CodecBuffers.Allocate`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(png): acquire metadata buffers via CodecBuffers`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 7: SCML budget before decoding

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Anim/Scml/ScmlImport.cs` (`ReadImages`)
- Modify: `tests/Darkraise.Tests/Games/DontStarve/Anim/Scml/ScmlBudgetTests.cs`

**Interfaces:**
- Consumes: the CRC-before-sink order of Task 5 (an `Identify` reads no IDAT payload).
- Produces: none.

**Items:** 2026-11-24-codec-architecture#8

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `ScmlBudgetTests.cs::The_budget_refuses_before_decoding_the_image_that_crosses_it` (unit): an SCML project of two 64×64 images with `ScmlImportOptions.MaxDecodedImageBytes` = 20,000, the second image a PNG whose IDAT CRC is corrupt; asserts the import fails with the budget message (`the project's images take more than` … `decoded`) for the second image; fails today because the second image is decoded first and the failure reads `fails its CRC check`.
- `ScmlBudgetTests.cs::A_corrupt_image_under_the_budget_reports_its_own_failure` (unit): the same project with the default budget; asserts the failure names the second image and contains `fails its CRC check`. Passes today and must keep passing.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(scml): pin the budget before decoding`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, the first test fails with the CRC message.

- [ ] **Step 3: Implement**

1. In `ReadImages`, for a file name not yet sized: `Registry.Identify` with `ImageLimits` and `ct` inside the existing `catch` filter; add `(long)Width × Height × 4` to `decodedBytes`; past `maxDecodedBytes` throw the existing `Unreadable` budget refusal; then decode as today.
2. Remove the post-decode `decodedBytes +=` and its check, so each image counts once.

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(scml): check the image budget before decoding`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 8: Export presets skip bad entries and keep a backup

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportPresetStore.cs`
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportJsonContext.cs`
- Modify: `src/Darkraise/Imaging/Formats/AtomicFile.cs` (`AtomicWriteChannel`)
- Modify: `tests/Darkraise.Tests/Imaging/Formats/ExportPresetStoreTests.cs`

**Interfaces:**
- Produces: `AtomicWriteChannel.PresetBackup`, the backup path (Contracts).

**Items:** 2026-11-24-codec-architecture#9

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures

- [ ] **Step 1: Write the failing test**

All in `ExportPresetStoreTests.cs` (already `[Collection("VerificationHooks")]`), each on a fresh temp directory:

- `Load_skips_unreadable_entries_and_keeps_the_rest` (unit): a file whose `presets` array holds, in order, readable `a`, an unknown format, options that do not match the format, a number, an unknown `kind`, options with no `kind`, `"settings": null`, an entry with no `name`, `null`, and readable `b`; asserts `Load` returns exactly `[a, b]` in that order and does not throw; fails today because it returns empty.
- `Save_backs_up_a_file_it_did_not_read_whole` (unit, Theory): rows — the file was read in part (the mixed file above); it was locked when loaded (`FileShare.None` stream held during `Load`, released before `Save`); it changed on disk after a whole read; the store never loaded it. For each, asserts that after `Save([c])` the file `export-presets.json.bak` holds the exact bytes the presets file had before `Save`, an older `.bak` is replaced, and `Load` of a fresh store returns `[c]`; fails today because no `.bak` is written.
- `Save_writes_no_backup_after_a_whole_read_or_with_no_file` (unit): after `Load` of a wholly readable file then `Save`, and after `Save` with no file present, asserts no `.bak` exists. Passes today (the neg half of A12).
- `A_failed_backup_leaves_both_files_unchanged` (unit): `VerificationHooks.ResetForTests` arms `preset-backup.temp-write`; given a partly read file and an older `.bak`, `Save` throws, and both files are byte-identical to before; fails today because `Save` replaces the presets file.

- [ ] **Step 2: Run test to verify it fails**

Commit (`test(export): pin preset skipping and the backup`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
The test arms the fault point by its string name, `preset-backup.temp-write`, so it compiles before `AtomicWriteChannel.PresetBackup` exists.
Expected: exit 1, `Load_skips_unreadable_entries_and_keeps_the_rest`, `Save_backs_up_a_file_it_did_not_read_whole` and `A_failed_backup_leaves_both_files_unchanged` fail.

- [ ] **Step 3: Implement**

1. `ExportJsonContext` gains `[JsonSerializable(typeof(ExportPreset))]`.
2. `Load`: read the bytes (an `IOException`/`UnauthorizedAccessException` → empty, nothing remembered); parse as `JsonDocument` (failure → empty); no `presets` array → empty. Deserialize each element alone through the `ExportPreset` type info; an element is readable only when it deserializes without `JsonException`, `ArgumentException` or `NotSupportedException` and has non-null `Name` and `Settings`. When every element was readable, remember the SHA-256 of the bytes read; otherwise remember nothing.
3. `AtomicWriteChannel.PresetBackup = Of("preset-backup")`.
4. `Save`: when the presets file exists, read its bytes (a failure is thrown as `AtomicFile.Replace` translates it); when its SHA-256 differs from the remembered one, or nothing is remembered, write those bytes to `<path>.bak` through `AtomicFile.Replace(..., AtomicWriteChannel.PresetBackup)`; then replace the presets file as today; then remember the SHA-256 of the bytes written. A throw at any point leaves the presets file as it was.
5. The file's leading comment gains one sentence on the backup rule; `ExportAsViewModel` is not touched (Fable ruling 18).

- [ ] **Step 4: Run test to verify it passes**

Commit (`fix(export): skip bad presets and back up the file`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0, including the existing `ExportPresetStoreTests` (a file with one bad entry still loads as empty).

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 9: Regression tests for the PNG, GIF and DFP hardening fixes

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngChunkReaderTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngCodecDecodeTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Gif/GifCodecTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Formats/DfpIptcRoundTripTests.cs`

**Interfaces:**
- Consumes: `PngChunkReader.VerifyImageData` (Contracts).
- Produces: the test names Task 11's mutant table cites.

**Items:** 2026-11-24-codec-architecture#10

**Depends on:** Task 5

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

These guard fixes already in the tree, so each passes on `feat/register-sweep-1`; Task 11 shows each fails on its own mutant.

- `PngChunkReaderTests.cs::VerifyImageData_folds_a_large_IDAT_in_slices` (unit): a PNG with one 200,000-byte IDAT; with `CodecBuffers.AcquiredForTests` recording, `VerifyImageData` succeeds with no request over 65,536 bytes, and with one CRC byte flipped throws `The PNG IDAT chunk fails its CRC check.`
- `DfpIptcRoundTripTests.cs::An_iptc_block_over_the_cap_is_refused` (unit): a `.dfp` whose `metadata/iptc.bin` entry declares `FormatCaps.IptcBlockBytes + 1` bytes is refused with `MalformedFileException` whose message names `metadata/iptc.bin`; one of exactly `FormatCaps.IptcBlockBytes` bytes opens with that block.
- `PngCodecDecodeTests.cs::Cancelling_inside_an_Adam7_pass_stops_within_the_pass` (unit): an interlaced 512×6,000 RGBA PNG of incompressible samples, through a source wrapper armed by the sink's `Begin` that cancels the token when a read reaches pass 6 at least 1,000 rows before its end; asserts `OperationCanceledException`, no `WriteRows` call, and bytes requested after the cancel under 256 rows of pass 6 plus 65,536 (Fable ruling 5).
- `GifCodecTests.cs::Cancelling_before_LZW_stops_the_frame` (unit): a one-frame 64×64 encode into an output stream that cancels the token when it receives the graphic-control extension (`21 F9`); asserts `OperationCanceledException` and that the stream received no byte after the local colour table (Fable ruling 3).

- [ ] **Step 2: Run test to verify it fails**

Run: no red run here — the guarded fixes are present; Task 11 runs each test against its mutant.

- [ ] **Step 3: Implement**

No production change. Fixtures are built with each file's existing builders; incompressible samples come from a seeded `Random`.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(codecs): guard the PNG, GIF and DFP bounds`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0 with the four tests passing.

- [ ] **Step 5: Commit**

Already committed in Step 4.

### Task 10: Regression tests for the registry, IO, pixel and SCML hardening fixes

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Anim/Scml/ScmlUpdate.cs` (`Plan`)
- Modify: `tests/Darkraise.Tests/Games/DontStarve/Anim/Scml/ScmlUpdateTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryResolutionTests.cs`
- Modify: `tests/Darkraise.Tests/IO/ByteSourceTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Pixels/PixelBufferTests.cs`

**Interfaces:**
- Produces: `ScmlUpdate.Plan(..., CodecRegistry registry)` (Contracts); the test names Task 11's mutant table cites.

**Items:** 2026-11-24-codec-architecture#10

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `CodecRegistryResolutionTests.cs::Builder_bounds_SniffLength` (unit, Theory): a fake codec with `SniffLength` -1 and 4,097 is refused by `CodecRegistryBuilder.Add` with `ArgumentOutOfRangeException`; 0 and 4,096 are accepted.
- `CodecRegistryResolutionTests.cs::Codecs_is_read_only` (unit): `CodecRegistry.CreateDefault().Codecs` is not an `IImageCodec[]`, and casting it to `IList<IImageCodec>` and setting index 0 throws `NotSupportedException`.
- `ByteSourceTests.cs::A_read_at_or_past_the_end_does_not_seek` (unit, Theory at offsets `Length` and `Length + 10`): a `SeekableStreamSource` over a stream that throws on any `Seek` or `Position` set past its length; `ReadAt` returns 0.
- `PixelBufferTests.cs::An_allocated_plane_is_cleared` (unit): on one thread with no `await`, rent from `ArrayPool<byte>.Shared` (the pool `CodecBuffers.Rent` uses) an array of the plane's byte length, fill it with `0xAB`, return it, then `PixelBuffer.Allocate` the same size; every byte of the plane is 0.
- `ScmlUpdateTests.cs::A_codec_fault_reaches_the_caller` (unit): through the internal `Plan` overload with a registry holding a fake decoding codec whose `Sniff` matches the old project's image and whose `Decode` throws `InvalidOperationException`; asserts `CodecFaultException` leaves `Plan`; fails today only because the overload does not exist (build failure on the first push).

- [ ] **Step 2: Run test to verify it fails**

Commit the tests (`test(codecs): guard registry, IO and pixel fixes`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 1, the build fails on the missing `Plan` overload.

- [ ] **Step 3: Implement**

1. `ScmlUpdate`: an `internal static` `Plan` overload per Contracts uses the given registry wherever the class used its static `Registry`; the public `Plan` passes `Registry`. No behaviour change.
2. `FileSource`'s handle release on a failed `GetLength` gets no test (spec §3.8 ruling); the ledger records it.

- [ ] **Step 4: Run test to verify it passes**

Commit (`refactor(scml): let tests pass a codec registry`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0.

- [ ] **Step 5: Commit**

Already committed in Steps 2 and 4.

### Task 11: One mutant run per hardening fix

**Files:**
- Modify: `docs/dforge/registers/2026-11-24-codec-architecture.md` (row #10 note)

**Interfaces:**
- Consumes: the test names of Tasks 9 and 10.
- Produces: none.

**Items:** 2026-11-24-codec-architecture#10

**Depends on:** Task 9, Task 10

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because this task runs Tasks 9 and 10's tests against hand-written reverts of the fixes they guard; it adds no code to the sweep branch**

- [ ] **Step 2: Run each mutant**

For each row, from the sweep's head: `git switch -c feat/register-sweep-1-mutant-<n>`, revert exactly that fix by hand, narrow `portable-tests.yml`'s Test step to the test's class (`--filter-class`, dropping `--minimum-expected-tests`) if wanted, commit (`test(mutant): revert <fix>`), `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1-mutant-<n> && tools/ci-wait.sh`, `git switch feat/register-sweep-1`, then `git branch -D` and `ALLOW_PUSH=1 git push origin --delete feat/register-sweep-1-mutant-<n>`.

| n | Fix reverted | Test that must fail |
|---|---|---|
| 1 | `CrcMatches` rents `CodecBuffers.Rent(dataLength)` and folds the chunk in one slice | `VerifyImageData_folds_a_large_IDAT_in_slices` |
| 2 | `DfpReader.ReadEntry` cap check on `metadata/iptc.bin` | `An_iptc_block_over_the_cap_is_refused` |
| 3 | `CodecRegistryBuilder.Add` `SniffLength` range check | `Builder_bounds_SniffLength` |
| 4 | `CodecRegistry.Codecs` exposes the array | `Codecs_is_read_only` |
| 5 | `SeekableStreamSource` empty read before seeking | `A_read_at_or_past_the_end_does_not_seek` |
| 6 | the Adam7 per-256-row token check inside a pass | `Cancelling_inside_an_Adam7_pass_stops_within_the_pass` |
| 7 | `GifCodec`'s token check before LZW | `Cancelling_before_LZW_stops_the_frame` |
| 8 | `ScmlUpdate`'s `and not CodecFaultException` filter | `A_codec_fault_reaches_the_caller` |
| 9 | `PixelBuffer.Allocate` clearing rented planes | `An_allocated_plane_is_cleared` |

Expected: each run exits 1 with its row's test among the failures (other tests failing too is allowed).

- [ ] **Step 3: Implement**

Record in the ledger, per mutant, the run id and the failing tests. Set row #10's note: the nine mutant run ids, and "FileSource handle release on a failed GetLength: no test, no seam (spec §3.8)". A mutant whose test passes is a defect in that test: fix the test on `feat/register-sweep-1` and rerun that mutant.

- [ ] **Step 4: Run test to verify it passes**

Run: `git branch -r --list 'origin/feat/register-sweep-1-mutant-*'`
Expected: no output (every mutant branch deleted).

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/registers/2026-11-24-codec-architecture.md
git commit -m "docs(registers): record the hardening mutant runs"
```

### Task 12: Windows A10 asserts real resolution

**Files:**
- Modify: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` (the A10 test's final assertion and its comment)

**Interfaces:**
- Consumes: decoding through the matched codec (Task 3).
- Produces: none.

**Items:** 2026-11-24-codec-architecture#12

**Depends on:** Task 3

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Extend the test `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs::a10_the_windows_codecs_lose_to_a_portable_codec_registered_at_the_default_priority`**

- Contract: with `registry = CodecRegistry.CreateDefault().ToBuilder().AddWindowsCodecs().Build()`, asserts every `WicCodec` in `registry.Codecs` sits after every portable codec; `Detect` of a PNG fixture returns `PngCodec`'s `Format` instance, of a BMP fixture `BmpCodec`'s, of a GIF fixture `WicGifCodec`'s; and `registry.Find("gif", CodecCapabilities.Encode)` is a `GifCodec`. It would fail if `AddWindowsCodecs` registered above the default priority. It replaces the constant assertion and its comment. No leg can run it before the implementation (spec Decision 5), so its proof here is compile-only (Step 2).

- [ ] **Step 2: Run test to verify it fails**

Run: not runnable — the Windows leg waits for billing (spec Decision 5). Compile check instead: on `feat/register-sweep-1-win32ui-build`, add a step to `portable-tests.yml` running `dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -c Release -m:2 -p:EnableWindowsTargeting=true`; push with `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1-win32ui-build && tools/ci-wait.sh`, then delete the branch.
Expected: the build step succeeds; if the pool cannot build that project at all (a failure unrelated to this file), record "Win32UI test file uncompiled on the pool" in row #12's note.

- [ ] **Step 3: Implement**

The assertion change above; nothing else in the test.

- [ ] **Step 4: Run test to verify it passes**

Commit (`test(codecs): assert the Windows codecs' real rank`), push: `ALLOW_PUSH=1 git push origin HEAD:feat/register-sweep-1 && tools/ci-wait.sh`
Expected: exit 0 (the portable leg is unaffected). Row #12's note: "Windows assertion unexercised — runs with codec row #3" plus the compile-check run id.

- [ ] **Step 5: Commit**

Already committed in Step 4.
