# Game format and project defects Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the audited defects D29 to D31 and D42 with the four found beside them (register rows 5 to 7 and 12), bring the five changed decoders up to gate 7 (caps, cancellation, `FileFormatException` failures, a fuzz target each) and add DXT3 to the KTEX reader, writer and block patcher, each defect with a regression test seen failing first.

**Architecture:** One admission check in `KtexPixels` decides, before any pixel buffer exists, whether a KTEX level is decodable, well formed, within the caller's `DecodeLimits` and at least half present; both KTEX decoders call it and flip rows in place. The single-stream Space Rangers decompressors read through `InflateBuffer` (moved to `Darkraise.Helpers`) under a token-checking stream, and the chunked one refuses a declared size above 1,032 times its input. Each of the five entry points keeps its signature and gains an overload taking `DecodeLimits` and a `CancellationToken`; `DstFormatException` and `ResFormatException` derive from `FileFormatException`. DXT3 is a third block coder beside DXT1 and DXT5.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`: `System.IO.Compression`), xUnit v3 (`tests/Darkraise.Tests`), `Darkraise.Testing` (`tests/Darkraise.Core.Tests`, JIT and NativeAOT), SharpFuzz and libFuzzer through `ci.yml` dispatches, Pillow 12.3.0 for one fixture, GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`).

**Spec:** docs/dforge/specs/2026-12-08-game-format-project-defects-design.md

**Execution:** inline — `claude --model opus --effort high` — five tasks score 8 and carry risk 3 (Tasks 4, 5, 6, 10 and 11 change how an untrusted declared size is admitted)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-improvement`

**Plan review:** 2026-12-08 — dforge:judge-opus — executability 15 / coherence 17 / coverage 18 / assumptions 15 (round 1)

## Global Constraints

- Nothing changes under `src/Darkraise/{Imaging,IO,Data,Jobs,Net,Text}`, `src/Darkraise.Win32UI` or the editor (spec §2). `FileFormatException`, `ImageLimitExceededException` and `DecodeLimits` are used from the game folders and never edited. `InflateBuffer` keeps its code: only its folder and namespace move.
- No file or directory that a fuzz target existing at the merged base `22966354e` lists in its `SourcePaths` changes (A39), and no public type is added under `src/Darkraise/Games` (gate 8): every helper this plan adds to `src` is `internal` or `private`. New public surface is exactly the five overloads of Contracts C4.
- Out of scope and not fixed (spec §2, register rows 9 to 11 and 13): the public `BlockCompression.DecodeBc1` and `DecodeBc3` called directly and their unchecked `width * height * 4`; `KtexBlockPatch`'s own refusals and its unchecked `w * h * 4`; a PKG directory size of 0x80000000 or more; `GaiFrameDecoder`'s unchecked slice; `Zlib.PackZL01` and `PackZL02`; limits or a token passed by the framework's own callers (`GaiFrameDecoder`, `PkgEntryExtractor`, `DatFileLoader`, `BuildPagePixels`, `ColourCube`). A problem met there is reported in the task's ledger line, not fixed.
- Each regression test is run and seen to fail on the code before its fix (spec §4). A test that cannot fail before the fix is reported in the task's ledger line, not kept silently. Tests this plan calls a guard pass before and after.
- On the code before the fixes, the tests of A2, A14 and A15 each allocate 2 GiB: each failing run is made once, alone, filtered to that one test. `tools/test.sh` cannot exclude a test, so the rest of such a class is then run with a filter that names every other test, one `FullyQualifiedName~<Class>.<test>` alternative each (both hosts match it as a substring of `Namespace.Class.Method`); the task's Step 2 gives the command.
- An existing test changes only where this plan names it: `KtexEncoderTests.FormatsTheDecoderCannotOpen_AreRefused` loses its `Dxt3` row (Task 8), three Git test files gain one `using` (Task 3), and `PngDecodeTargetTests` and `FuzzStoreTests` gain the `games-` ids and family (Tasks 12 and 13). Any other existing test that fails means the code is wrong.
- KTEX tests go to `tests/Darkraise.Tests/Games/DontStarve` (xUnit, `using Xunit;`). Space Rangers tests go to `tests/Darkraise.Core.Tests/Games/SpaceRanger` on `Darkraise.Testing` (the usings the neighbouring files have, never `using Xunit;`), so each runs under the JIT and in the NativeAOT host. The fuzz targets' tests go to `tests/Darkraise.Tests/Games/DontStarve` and `tests/Darkraise.Tests/Games/SpaceRanger` (xUnit). No test added here carries `Category=Timing`.
- "Allocates less than N" is measured as the difference of `GC.GetAllocatedBytesForCurrentThread()` around one synchronous call, with the input built before the first reading, as `tests/Darkraise.Core.Tests/Git/InflateBufferTests.cs` does, and after one unmeasured call with the same input (the first throw of an exception type in a process allocates its message and stack trace machinery, which is not the code's cost).
- `Assert.Throws<T>` matches the exact type. A cancellation is asserted with `Assert.ThrowsAny<OperationCanceledException>`.
- `Darkraise` stays BCL-only with no native import, `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a change adds no warning (`tools/warnings.sh core`). Each new public overload has a doc comment naming its limits and its exceptions.
- Builds and test runs on this host run under the memory cap with an explicit timeout. `tools/test.sh` applies the cap itself; a filtered run is `timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"` (alternatives joined with `|`, each starting `FullyQualifiedName~`). Any other `dotnet` command is wrapped as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout <s> <command> -m:2` and followed by `dotnet build-server shutdown`. Never run two core suites at once (earlyoom ends both, exit 143).
- The Integration check exits non-zero today for failures foreign to this epic (Task 1 records the list). They are expected, reported in the ledger line and not fixed; a failure in a class this plan added or changed is this plan's.
- This session is worktree-isolated: the guard refuses `bash -c '... git ...'` and any line that chains a git command with another command. Run every git command as its own plain call from `/root/repositories/darkraise-framework-improvement`. `fd` is not installed: use `rg --files`.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Comments: none by default; one only where the reason is not obvious from the code. Existing comments stay unless their code goes or they become wrong.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. `docs/dforge` is git-ignored: its files are staged with `git add -f`.
- Pushes: none before Task 14. Task 14 pushes once with `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/game-format-project-defects` (explicit refspec, no force; spec decision 10, consented 2026-12-08). Task 15 dispatches the five fuzz campaigns and may push the same way after each fixed finding (decision 12, consented 2026-12-08). Never `master`, never a tag, no merge (`Finish: keep`), no other worktree (`Worktree: in-place`).
- The run is unattended: nothing is asked of the owner. A choice the spec does not settle goes up the ruling ladder and is recorded with `scripts/auto-run ruling add`. Kill only processes this session started; wait for long commands as background tasks, never in a sleep loop.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as A<n>. `DST` is `src/Darkraise/Games/DontStarve`, `SR` is `src/Darkraise/Games/SpaceRanger`. "The pattern" for test payloads is byte `i` = `i * 31 % 251`. `Array.MaxLength` is 2,147,483,591.

- **C1 Exception bases** (Task 1). `DstFormatException(long offset, string reason) : FileFormatException($"{reason} (offset {offset})")` in `DST/Anim/KleiBinary.cs`; `ResFormatException : FileFormatException` in `SR/Res/ResFormatException.cs`, both constructors kept (`(string formatName, long offset, string message)` and the same with `Exception inner`). Names, `sealed`, `Offset`, `Reason` and `FormatName` are unchanged.
- **C2 `InflateBuffer`** (Task 3). `src/Darkraise/Helpers/InflateBuffer.cs`, namespace `Darkraise.Helpers`, `internal static class InflateBuffer` with `internal const int SinglePassLimit = 16 * 1024 * 1024` and `public static byte[] Read(Stream source, int size, Func<Stream> reopen, string subject)`. It throws `InvalidDataException` for a stream shorter or longer than `size`; above `SinglePassLimit` it counts the stream first and reads again from `reopen()`.
- **C3 `TokenCheckedStream`** (Task 4). `SR/Res/Compression/TokenCheckedStream.cs`: `internal sealed class TokenCheckedStream(Stream inner, CancellationToken cancellationToken) : Stream`, read-only and not seekable. Every `Read` overload calls `cancellationToken.ThrowIfCancellationRequested()` and then reads `inner`; disposing it disposes `inner`; `Write`, `Seek`, `SetLength`, `Length` and `Position` throw `NotSupportedException`.
- **C4 The five overloads** (§3.6). Each existing signature stays and calls its overload with `DecodeLimits.Default` and `CancellationToken.None`.
  - `public static bool KtexDecoder.TryDecode(ReadOnlySpan<byte> bytes, out KtexImage? image, DecodeLimits limits, CancellationToken cancellationToken = default)` (Task 11)
  - `public byte[] KtexFile.Decode(int level, KtexAlpha alpha, DecodeLimits limits, CancellationToken cancellationToken = default)` (Task 10)
  - `public static byte[]? Zlib.UnpackZL(byte[] src, DecodeLimits limits, CancellationToken cancellationToken = default)` (Task 4)
  - `public static byte[] Zl01Stream.Decompress(ReadOnlySpan<byte> input, DecodeLimits limits, CancellationToken cancellationToken = default)` (Task 5)
  - `public static byte[] ZlibChunkStream.Decompress(ReadOnlySpan<byte> input, int expectedSize, int chunkHeaderSize, DecodeLimits limits, CancellationToken cancellationToken = default)` (Task 6)
  - Every overload: null `limits` is an `ArgumentNullException`; then the token is checked once before anything is allocated; a cancelled token ends the call with `OperationCanceledException`, never wrapped in a format exception.
- **C5 Decompressor refusals.** Format names are `zl01`, `zl02` and `pkg`. In order, for a declared size `n`: `n > Array.MaxLength` is `ResFormatException` at offset 4 (malformed); then `n > limits.MaxDecompressedBytes` is `ImageLimitExceededException`; then the stream rule. An `InvalidDataException` from `InflateBuffer` or from `ZLibStream` becomes `ResFormatException` at offset 8 with it as `InnerException`. A header cut short or a wrong magic in `Zl01Stream.Decompress` is `ResFormatException` at offset 0; a ZL signature with fewer than 8 bytes in `UnpackZL` is `ResFormatException` at offset 4. In `ZlibChunkStream.Decompress` the declared size is the `expectedSize` argument, its two size refusals and the ratio refusal (`expectedSize > 1032L * input.Length`) report offset 0, a failure inside a chunk reports the offset of that chunk's length field, and a short result reports the offset at which reading stopped.
- **C6 KTEX admission** (Task 10; all in `KtexPixels`, `DST/Formats/KtexFile.cs`).
  - `internal static bool Decodes(KtexPixelFormat format)`: true for `Dxt1`, `Dxt3`, `Dxt5`, `Rgba`, `Rgb`.
  - `internal static long BytesNeeded(KtexPixelFormat format, int width, int height, int pitch)`: 0 when `width <= 0` or `height <= 0`; else the table of §3.1, in `long`.
  - `internal enum KtexAdmission { Admitted, UnknownFormat, Malformed, OverLimit, Short }` and `internal static KtexAdmission Admit(KtexPixelFormat format, int width, int height, int pitch, long present, DecodeLimits limits)`, deciding in this order: `UnknownFormat` when `!Decodes(format)`; `Malformed` when a dimension is negative, or `(long)width * height * 4` or `BytesNeeded` exceeds `Array.MaxLength`; `OverLimit` when `width > limits.MaxWidth`, `height > limits.MaxHeight` or `(long)width * height > limits.MaxPixels`; `Short` when `2 * present < BytesNeeded`; else `Admitted`.
  - `DecodeStored(KtexPixelFormat format, ReadOnlySpan<byte> data, int width, int height, int pitch, CancellationToken cancellationToken = default)`, `internal static void FlipInPlace(byte[] rgba, int width, int height, CancellationToken cancellationToken = default)` and `Demultiply(byte[] rgba, CancellationToken cancellationToken = default)`. `Flip(byte[] rgba, int width, int height)` keeps its signature and its copy.
  - `internal static byte[] BlockCompression.DecodeBc1(ReadOnlySpan<byte> data, int width, int height, CancellationToken cancellationToken)` and the same for `DecodeBc3`; the public three-argument ones call them with `CancellationToken.None`.
- **C7 DXT3 coders** (Task 8; `DST/Formats/BlockCompression.cs`, all `internal static`). `byte[] DecodeBc2(ReadOnlySpan<byte> data, int width, int height, CancellationToken cancellationToken = default)`; `void DecodeBc2Block(ReadOnlySpan<byte> src16, Span<byte> rgba64)`; `byte[] EncodeBc2(byte[] rgba, int width, int height)`; `void EncodeBc2Block(byte[] rgba, int width, int height, int gx, int gy, Span<byte> dst16)`; `void EncodeBc2Block(ReadOnlySpan<byte> block64, Span<byte> dst16)`. A block is 8 alpha bytes (four bits a pixel, row order, low nibble first) then the 8-byte colour block read in four-colour mode. Read: alpha = nibble * 17. Write: nibble = `(a * 15 + 127) / 255`.
- **C8 Fuzz targets** (Tasks 12 and 13; `tests/Darkraise.Imaging.Testing/Fuzzing`, namespace `Darkraise.Imaging.Testing.Fuzzing`). Classes `KtexDecodeTarget` (`games-ktex-decode`), `KtexFileTarget` (`games-ktex-file`), `ZlUnpackTarget` (`games-zl-unpack`), `Zl01Target` (`games-zl01`), `ZlChunksTarget` (`games-zl-chunks`), each a `public static class` with `public const int MaxInputBytes = 1_048_576`, `public static FuzzTarget Target { get; }`, `public static DecodeLimits Limits { get; }` and `public static IReadOnlyList<(string Name, byte[] Bytes)> Seeds()`. Budgets are `new FuzzBudgets(0, 0, 0, 67_108_864)`, `Dictionary` null, `SelfTest` false, `Expected` null. KTEX limits: `MaxWidth` and `MaxHeight` 4,096, `MaxPixels` 4,194,304. Decompressor limits: `MaxDecompressedBytes` 33,554,432. The `games-zl-chunks` input is byte 0 (chunk header size: 0 when even, 8 when odd), bytes 1 to 4 (expected size, little-endian, top bit cleared), then the chunks.
- **C9 Names.** The merged base is `22966354e`. The pushed branch is `origin feat/game-format-project-defects`. The plan's workspace is the directory `scripts/sdd-workspace docs/dforge/plans/2026-12-08-game-format-project-defects.md` prints; Task 1 writes `baseline-failures.txt`, `baseline-totals.txt`, `tools-tests-baseline.txt` and `fuzz-floor-base.txt` there, and Tasks 14 and 15 read them.

## Assumptions (evidence)

- Riskiest assumption (spec): real `ZL01` data declares exactly the size it inflates to. Unverified by a real file: none is on this host. The owner confirmed it at the spec review (decision 7) and register row 13 keeps the check with a real DAT file and GAI animation open until the programme merges, so no task of this plan verifies it; the spec's fallback applies if that check fails.
- Ruling (Opus, 2026-12-08, `.dforge/rulings-preexec-1796701624-2096692-11194-1-report.md`): A37's "a heap figure of 16 MiB or more" is inexact for the KTEX targets. An input under 1,048,576 bytes holds at most 262,139 DXT1 blocks at the half rule, so `TryDecode` allocates at most 16,776,896 bytes, and A37's own 4,000,000-pixel level is 16,000,000. Task 12 asserts 16,000,000 bytes or more for the two KTEX targets and Task 13 asserts 33,554,432 or more for the three decompressor targets; the `HeapCeiling` bound is as written.
- Planning decision: the spec's first-task duties (baseline, merged-tree check) share Task 1 with the two exception bases, so that the task ends on a commit and a test.
- Planning decision: the end-of-epic push and the fuzz dispatches are done inside the auto run, as the Net epic's Task 12 did, because the owner consented to exactly these in spec decisions 10 and 12 and the owner's instructions outrank the auto run's "no push" default.
- Planning decision: DXT3 (Tasks 8 and 9) is built before the admission check (Tasks 10 and 11), so the half-boundary and limit tests cover five formats when first written. Task 8's level decoder takes its token parameter from the start (C7).
- Planning decision: the starting corpus of each fuzz store is written once from the target's `Seeds()` by a temporary test that is deleted before the commit, as the data programme's first corpus was committed without a generator (`git show --stat 631c1172d`, 2026-12-08). Corpus files are named by the SHA-1 of their content, as libFuzzer names them.
- `master` changed none of the epic's files: the spec's check of 2026-12-08 ran before the merge. Unverified on the merged tree — Task 1 verifies it.
- No existing fuzz target lists a path under `src/Darkraise/Git`, `src/Darkraise/Helpers` or `src/Darkraise/Games` in its `SourcePaths`. Unverified — Task 1 verifies it with `rg`.
- `tools/test.sh` caps itself since the merge of `master` (`rg -n systemd-run tools/test.sh`, lines 82 to 89, 2026-12-08), so the Integration check is not wrapped.
- `.dforge/suites.tsv` (read 2026-12-08) holds no passing row for the Integration check (every run exited 1 on foreign failures), and `docs/dforge/gates.md` has no `Tier: task` gate, so the Task check line is rule 4.
- The LFS corpus is not fetched in this worktree (`git lfs ls-files` marks its files `-`, 2026-12-08), so the Integration check excludes `Category=Corpus`; gate 6 runs when the programme branch merges (spec §5).
- `DstFormatException` and `ResFormatException` are sealed and have no subclass, and `Darkraise.Imaging.FileFormatException` has the constructor `(string message, Exception? inner = null)` (`src/Darkraise/Imaging/FileFormatException.cs`, read 2026-12-08), so C1 is a change of base only.
- `InflateBuffer` is used by `src/Darkraise/Git/Objects/{PackFile,LooseObjectReader}.cs` and by `tests/Darkraise.Core.Tests/Git/{InflateBufferTests,PackedObjectReadTests,LooseObjectReaderTests}.cs` and by nothing else (`rg -l InflateBuffer src tests`, 2026-12-08).
- `Zl01Stream` and `ZlibChunkStream` have no test file today (`rg -l 'Zl01Stream|ZlibChunkStream' tests` finds none, 2026-12-08), so Tasks 5 and 6 create them; `ZlibTests.cs`, `DatFileLoaderTests.cs` and `ModComparatorTests.cs` exist and are extended.
- `ZlibChunkStream.Compress(ReadOnlySpan<byte> input, int chunkSize = DefaultChunkSize)` writes each chunk as a 4-byte length, 8 header bytes and the zlib data (`SR/Res/Compression/ZlibChunkStream.cs`, read 2026-12-08), so its output is read back with `chunkHeaderSize` 8.
- `BlockCompression.DecodeColorBlock(block, colors, out indices, allowAlpha: false)` reads a colour block in four-colour mode with bit-replicated 5:6:5 endpoints and `(2 * a + b) / 3` interpolation (read 2026-12-08). That this equals Pillow 12.3.0's DXT3 colour decoding is unverified — Task 8 verifies it with the known-answer test; if only the colour bytes differ, the choice between the existing reader and Pillow's rounding goes up the ruling ladder before anything in the existing reader changes.
- Pillow 12.3.0 is installed on this host (`python3 -I -c "import PIL; print(PIL.__version__)"` printed `12.3.0`, 2026-12-08), and it opens a 16 x 16 `DXT3` file built with the header fields Task 8 Step 2 lists over the fixture's 256 bytes: a script doing that printed size `(16, 16)` and 1,024 RGBA bytes (2026-12-08).
- `Darkraise.Imaging.Testing` sees the internals of `Darkraise` (`src/Darkraise/Darkraise.csproj` names it in `InternalsVisibleTo`, read 2026-12-08), but the five targets call only the public overloads of C4.
- `FuzzOracle.Evaluate(FuzzTarget target, ReadOnlyMemory<byte> input, TimeSpan deadline)` returns a `FuzzVerdict` with `Kind`, `ExceptionType`, `BufferBytes`, `HeapBytes` and `MaxRequestBytes` (`tests/Darkraise.Imaging.Testing/Fuzzing/{FuzzOracle,FuzzVerdict}.cs`, `FuzzVerdict.cs:20` for `long MaxRequestBytes`, read 2026-12-08).
- `DecodeLimits.CheckImage(int width, int height)` exists and throws `ImageLimitExceededException` for a width, a height or a pixel count over its limits (`src/Darkraise/Imaging/Codecs/DecodeLimits.cs:47`, read 2026-12-08); C6's `OverLimit` is those three conditions.
- `tools/test.sh` prints each failing test as a line starting `failed ` (`tools/test.sh:184`, read 2026-12-08), and the framework host matches a `--filter` as a substring of `Namespace.Class.Method` (`dotnet tests/Darkraise.Core.Tests/bin/Debug/net10.0/darkraise-core-tests.dll --list-tests --filter ZlibTests.PackZL01_Empty` listed one test, 2026-12-08).
- Whether `CLAUDE.md`'s 17,802 and 5,062 include the `Category=Corpus` tests is unknown (commit `eb5e7cedd` wrote them without saying), so Task 14 does not replace them with a run's totals: it adds to each the difference between Task 14's and Task 1's totals of the same command.
- A file shorter than 16 bytes makes `DatCryptor.TryDecrypt` return null, so `DatFileLoader.FromDatFile` returns null for it without throwing (`src/Darkraise/Games/SpaceRanger/Cryptography/DatCryptor.cs:112`, `Loaders/DatFileLoader.cs:32`, read 2026-12-08).
- `KtexBlockPatch.Apply` takes its new level 0 top-down in stored (premultiplied) values and reports `changedBlocks` by stored index, stored block row times blocks per row plus column, top-down row `y` being stored row `h - 1 - y` (`src/Darkraise/Games/DontStarve/Formats/KtexBlockPatch.cs`, the overload's doc comment and loop, read 2026-12-08).
- `PngDecodeTargetTests` asserts `FuzzTargets.All`'s ids against its `Ids` array in order, and `FuzzStoreTests` picks a target's requirement family by its id prefix (`data-` or the codecs' `R3`, `R11`) (read 2026-12-08). The new register assets carry requirement `R68` (spec §3.6).
- `tools/ci-dispatch.sh` refuses a second dispatch of one commit, so Task 15 uses `gh workflow run` (spec §3.6); `gh` is signed in on this host (handoff of 2026-12-08). How many findings the campaigns return is unknown; the spec ends the run at three fix rounds for one target.
- The preflight of 2026-12-08 warned of 14% free disk space. A build that fails for lack of space is a blocker to report, not to work around by deleting files this session did not create.

## Task index

1. Baseline and the exception bases
2. Remove Darkraise.WpfEx.MaterialDesign
3. Move InflateBuffer to Darkraise.Helpers
4. UnpackZL reads its declared size
5. Zl01Stream.Decompress reads its declared size
6. ZlibChunkStream.Decompress refuses an impossible size
7. The comparator reads .pkg and unloadable .dat bytes
8. DXT3 block coders, decode and encode
9. DXT3 in the block patcher and the block delta
10. KTEX admission in KtexFile.Decode
11. KTEX admission in KtexDecoder.TryDecode
12. KTEX fuzz targets
13. Space Rangers fuzz targets
14. Documentation, checks and the push run
15. Fuzz campaigns

---

### Task 1: Baseline and the exception bases

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Anim/KleiBinary.cs` (the `DstFormatException` declaration)
- Modify: `src/Darkraise/Games/SpaceRanger/Res/ResFormatException.cs`
- Test: `tests/Darkraise.Tests/Games/DontStarve/Anim/KleiBinaryTests.cs`
- Create: `tests/Darkraise.Core.Tests/Games/SpaceRanger/ResFormatExceptionTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C1; the three baseline files of C9.

**Items:** 8

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Games/DontStarve/Anim/KleiBinaryTests.cs::DstFormatException_is_a_file_format_exception` (unit): given `new DstFormatException(7, "bad")`, asserts `exception is Darkraise.Imaging.FileFormatException` is true, `Message` is `bad (offset 7)`, `Offset` is 7 and `Reason` is `bad`; fails today because the base is `Exception`.
- `tests/Darkraise.Core.Tests/Games/SpaceRanger/ResFormatExceptionTests.cs::ResFormatException_is_a_file_format_exception` (unit): given `new ResFormatException("zl01", 4, "m")` and `new ResFormatException("pkg", 9, "m2", inner)` with `inner` an `InvalidDataException`, asserts each `is Darkraise.Imaging.FileFormatException`, that `FormatName`, `Offset` and `Message` are the arguments, and that the second's `InnerException` is the same instance as `inner`; fails today because the base is `System.Exception`.

- [ ] **Step 2: Take the baseline, then run the tests to verify they fail**

1. Run `git diff --stat 22966354e^1 22966354e -- src/Darkraise/Games src/Darkraise/Git/Objects src/Darkraise/Helpers src/Darkraise.WpfEx.MaterialDesign src/Darkraise.WpfEx/Mvvm/WindowManager.cs tools/gates/src-projects.txt tests/Darkraise.Tests/Games tests/Darkraise.Core.Tests/Games tests/Darkraise.Core.Tests/Git tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Imaging/Fuzzing tests/assets/verification/fuzz`. Expected: no output for the `src` and `tools` paths. Output under a `tests` path is read: it must not touch a file this plan changes; if it does, re-read that file before its task and say so in the ledger line.
2. Run `rg -n 'Darkraise/Git|Darkraise/Helpers|Darkraise/Games|FuzzTargets\.cs|register\.json|fuzz/README' tests/Darkraise.Imaging.Testing/Fuzzing`. Expected: no output, so no existing target hashes a file this plan changes (A39's premise).
3. Run `python3 tools/gates/fuzz_floor.py` and save its output as `fuzz-floor-base.txt` in the workspace (C9).
4. Run `python3 -m unittest discover -s tools/tests -v` and save the names of its failing tests as `tools-tests-baseline.txt`.
5. Run the Integration check as a background task, wait for it to end before item 6 (never two suites at once), and save the names of its failing tests (the lines starting `failed `) as `baseline-failures.txt` and each host's total, passed, failed and skipped counts as `baseline-totals.txt` (Task 14 needs them for the documented counts). Expected: exit 1 with failures only in classes this plan does not change; a failing class under `Games`, `Git` or `Imaging/Fuzzing` is reported in the ledger line before any edit.
6. Run `timeout 1800 tools/test.sh --project core "FullyQualifiedName~DstFormatException_is_a_file_format_exception|FullyQualifiedName~ResFormatException_is_a_file_format_exception"`. Expected: both FAIL on the `is FileFormatException` assertion.

- [ ] **Step 3: Implement**

1. `DstFormatException`: change the base to `Darkraise.Imaging.FileFormatException` with the same message expression. Nothing else in `KleiBinary.cs` changes.
2. `ResFormatException`: change the base to `Darkraise.Imaging.FileFormatException`; both constructors pass their message, and the second its inner exception, to the base.
3. Run `rg -n 'catch \((FileFormatException|ImagingException)' src` and confirm no such catch encloses a call into `src/Darkraise/Games` (spec §3.5); report any that does in the ledger line.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~DstFormatException|FullyQualifiedName~ResFormatException|FullyQualifiedName~KleiBinaryTests"`
Expected: PASS (A34: every test that asserts either type passes unchanged).

- [ ] **Step 5: Commit**

Stage the four files, then `git commit -m "fix(games): base format exceptions on the engine's"`.

### Task 2: Remove Darkraise.WpfEx.MaterialDesign

**Files:**
- Delete: `src/Darkraise.WpfEx.MaterialDesign` (the whole folder, 40 files)
- Modify: `tools/gates/src-projects.txt` (the line `src/Darkraise.WpfEx.MaterialDesign/Darkraise.WpfEx.MaterialDesign.csproj`)
- Modify: `src/Darkraise.WpfEx/Mvvm/WindowManager.cs` (the doc comment above `CreateWindow`)
- Modify: `CLAUDE.md` (the `Darkraise.WpfEx.MaterialDesign` entry under "External Dependency Projects")

**Interfaces:**
- Consumes: nothing.
- Produces: nothing a later task consumes.

**Items:** 4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because nothing compiles the project (it is in neither `Darkraise Framework.slnx` nor any project reference), so its removal has no behaviour to pin; gate 2's command and the solution build are the checks**

- [ ] **Step 2: Record the state before**

Run: `git ls-files src/Darkraise.WpfEx.MaterialDesign`
Expected: 40 paths.

- [ ] **Step 3: Implement**

1. `git rm -r -q src/Darkraise.WpfEx.MaterialDesign`.
2. Delete the project's line from `tools/gates/src-projects.txt`.
3. In `WindowManager.cs`, the comment reads "Override in subclasses (e.g., DarkraiseWindowManager) to customize window creation."; drop the parenthesis so that it names no type.
4. Delete the `**Darkraise.WpfEx.MaterialDesign**` bullet from `CLAUDE.md`. The AutomationHelper sample and its `MaterialDesignThemes` package reference are not touched.

- [ ] **Step 4: Verify**

Run each, and expect:
- `git ls-files src/Darkraise.WpfEx.MaterialDesign` prints nothing.
- `rg -n --hidden 'WpfEx\.MaterialDesign' -g '!.git/**' -g '!.dforge/**' -g '!.superpowers/**' -g '!docs/dforge/**' -g '!CHANGELOG.md'` prints nothing.
- `rg -n 'DarkraiseWindowManager' src` prints nothing.
- Gate 2's command (`docs/dforge/gates.md`), written to a script file in the scratchpad and run with `bash <file>` because it pipes a git command, prints `no new project`: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && echo "no new project"`.
- `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 tools/build.sh` ends with no error; then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

`git commit -m "chore(wpfex): remove the MaterialDesign project"` (A20; register row 4).

### Task 3: Move InflateBuffer to Darkraise.Helpers

**Files:**
- Move: `src/Darkraise/Git/Objects/InflateBuffer.cs` to `src/Darkraise/Helpers/InflateBuffer.cs`
- Modify: `src/Darkraise/Git/Objects/PackFile.cs`, `src/Darkraise/Git/Objects/LooseObjectReader.cs` (one `using` each, where missing)
- Modify: `tests/Darkraise.Core.Tests/Git/InflateBufferTests.cs`, `PackedObjectReadTests.cs`, `LooseObjectReaderTests.cs` (one `using` each)

**Interfaces:**
- Consumes: nothing.
- Produces: C2.

**Items:** 5

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: No new test, because the move changes no behaviour and `tests/Darkraise.Core.Tests/Git/InflateBufferTests.cs::Read_*`, with the loose and packed object tests beside it, fail to compile or fail if the type is lost or altered**

- [ ] **Step 2: Run the guards before the move**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~InflateBuffer|FullyQualifiedName~LooseObjectReader|FullyQualifiedName~PackedObjectRead"`
Expected: PASS; note the count.

- [ ] **Step 3: Implement**

1. `git mv src/Darkraise/Git/Objects/InflateBuffer.cs src/Darkraise/Helpers/InflateBuffer.cs`.
2. Change its namespace line to `namespace Darkraise.Helpers;`. No other line of the file changes (`git diff -M --stat` shows one changed line).
3. Add `using Darkraise.Helpers;` to the two callers and the three test files that need it. The tests keep their folder and namespace, because `tests/Darkraise.Core.Tests/migration-baseline.txt` pins their ids.

- [ ] **Step 4: Run the guards after the move**

Run the Step 2 command. Expected: PASS with the same count (A27).

- [ ] **Step 5: Commit**

`git commit -m "refactor(core): move InflateBuffer to Helpers"`.

### Task 4: UnpackZL reads its declared size

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Cryptography/Zlib.cs` (`UnpackZL`)
- Create: `src/Darkraise/Games/SpaceRanger/Res/Compression/TokenCheckedStream.cs`
- Modify: `src/Darkraise/Games/SpaceRanger/Loaders/DatFileLoader.cs` (`FromDatFile`)
- Create: `tests/Darkraise.Core.Tests/Games/SpaceRanger/TokenCheckedStreamTests.cs`
- Test: `tests/Darkraise.Core.Tests/Games/SpaceRanger/ZlibTests.cs`, `tests/Darkraise.Core.Tests/Games/SpaceRanger/DatFileLoaderTests.cs`

**Interfaces:**
- Consumes: C1, C2.
- Produces: C3; `Zlib.UnpackZL`'s overload of C4; the refusals of C5 for `zl01` and `zl02`.

**Items:** 2, 8

**Depends on:** Task 1, Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

In `ZlibTests.cs`. "Packed" is `Zlib.PackZL01` or `Zlib.PackZL02`; a size field is rewritten at bytes 4 to 7, little-endian for `ZL01` and big-endian for `ZL02`.

- `::UnpackZL_round_trips_at_each_size` (unit, guard): given the pattern at 0, 1 and 1,048,576 bytes packed each way, asserts `UnpackZL` returns the original bytes (A8); passes before and after.
- `::UnpackZL_refuses_a_huge_declared_size` (unit): given each signature, each declared size of 2,147,483,591, 2,147,483,592 and 4,294,967,295, and each payload of (a) the zlib stream of an empty input and (b) the sixteen bytes 0x00 to 0x0F, asserts `ResFormatException` with `FormatName` `zl01` or `zl02`, `Offset` 8 for 2,147,483,591 and 4 for the other two, and less than 1,048,576 bytes allocated (A9); fails today because `UnpackZL` never reads the size (it returns the inflated bytes, or throws `InvalidDataException` for payload b).
- `::UnpackZL_refuses_a_stream_longer_than_declared` (unit): given 100 pattern bytes packed each way with the size rewritten to 99, asserts `ResFormatException`, `Offset` 8, `InnerException` an `InvalidDataException` (A10); fails today because 100 bytes are returned.
- `::UnpackZL_refuses_a_stream_shorter_than_declared` (unit): the same with the size rewritten to 101 (A11); fails today because 100 bytes are returned.
- `::UnpackZL_short_or_foreign_buffers` (unit): asserts null for a 3-byte buffer, for the 6 bytes `ABCDEF` and for 12 bytes starting `ABCD`, and `ResFormatException` with `FormatName` `zl01` and `Offset` 4 for `ZL01` followed by 2 bytes (A12); fails today because the 3-byte buffer throws an argument exception.
- `::UnpackZL_applies_the_limit` (unit): given 65,536 zero bytes packed each way, asserts `ImageLimitExceededException` and less than 32,768 bytes allocated with `new DecodeLimits { MaxDecompressedBytes = 65_535 }`, and the original bytes with 65,536 (A31); fails today because the overload does not exist.
- `::UnpackZL_cancelled_before_the_call` (unit): given 65,536 pattern bytes packed and an already cancelled token, asserts `OperationCanceledException` and less than 8,192 bytes allocated (A32).
- `::UnpackZL_old_signature_matches_default_limits` (unit): asserts `UnpackZL(src)` equals `UnpackZL(src, DecodeLimits.Default)` for a valid buffer, that both throw `ResFormatException` for the 101 buffer above, and that `UnpackZL(src, null!)` throws `ArgumentNullException` (A33).
- `::UnpackZL_corrupt_stream_keeps_its_cause` (unit): given a `ZL01` header declaring 100 followed by sixteen bytes 0x00 to 0x0F, asserts `ResFormatException` whose `InnerException` is an `InvalidDataException` (A35); fails today because the `InvalidDataException` itself is thrown.

In `DatFileLoaderTests.cs`:

- `::FromDatFile_names_the_file_of_a_mismatched_stream` (integration): given a DAT file written as `SaveToDatFile` writes one (the test first asserts the untouched file loads), rebuilt with the size field of its `ZL01` buffer raised by one before encryption, asserts `FromDatFile` throws `ResFormatException` whose `Message` starts with the file's path, whose `FormatName` is `zl01`, and whose `InnerException` is a `ResFormatException` (A11, A25); fails today because the file loads.
- Guard: `::SaveToDatFile_ThenFromDatFile_RoundTrips` and the other existing tests of the file pass unchanged (A16).

In `TokenCheckedStreamTests.cs` (the class is internal; `darkraise-core-tests` sees the internals of `Darkraise`). "The inner stream" is a `MemoryStream` over the 16 bytes 0x00 to 0x0F:

- `::Read_passes_the_inner_bytes_through` (unit): with `CancellationToken.None`, asserts `Read(byte[], 0, 16)` returns 16 and fills the buffer with 0x00 to 0x0F, that on a fresh pair `Read(Span<byte>)` of 16 does the same, and that on a fresh pair `ReadByte()` returns 0; fails today because `TokenCheckedStream` does not exist.
- `::Read_checks_the_token_before_the_inner_stream` (unit): with the token of a `CancellationTokenSource` cancelled before the read, asserts each of `Read(byte[], 0, 16)`, `Read(Span<byte>)` and `ReadByte()` throws `OperationCanceledException` (`Assert.ThrowsAny`) and that the inner stream's `Position` is still 0 after each; then, with a source cancelled after a first `Read` of 8 bytes returned 8, asserts the next `Read` throws and the inner `Position` stays 8. A stream that never checks the token fails this test.
- `::Dispose_disposes_the_inner_stream` (unit): after disposing the `TokenCheckedStream`, asserts the inner stream's `CanRead` is false.
- `::Is_read_only_and_not_seekable` (unit): asserts `CanRead` true, `CanSeek` false and `CanWrite` false, and that `Write`, `Seek`, `SetLength`, `Length` and the `Position` getter and setter each throw `NotSupportedException` (C3).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ZlibTests|FullyQualifiedName~DatFileLoaderTests|FullyQualifiedName~TokenCheckedStreamTests"`
Expected: the guard and the existing tests PASS; every new test FAILS (the ones that need the overload fail to compile until Step 3 item 1 adds it as a stub that calls the old code, then fail on their assertions).

- [ ] **Step 3: Implement**

1. `TokenCheckedStream` as C3; `Read(byte[], int, int)`, `Read(Span<byte>)` and `ReadByte()` each check the token first.
2. `UnpackZL(src, limits, cancellationToken)`: null check and token check (C4); null for fewer than 4 bytes or another signature; then, in C5's order, the cut header, the array limit and the caller's limit; then `InflateBuffer.Read` over a `ZLibStream` on a `TokenCheckedStream` over a read-only `MemoryStream` of the bytes after the header, with a `reopen` that builds the same chain again and a `subject` that names the format. `InvalidDataException` is caught and rethrown as C5 says; `OperationCanceledException` is not caught. `ArgumentNullException.ThrowIfNull(src)` is added for the array.
3. `UnpackZL(src)` calls the overload with `DecodeLimits.Default` and `CancellationToken.None`. Its doc comment and the overload's name the limit read (`MaxDecompressedBytes`) and the three exception types.
4. `FromDatFile`: catch the `ResFormatException` of `UnpackZL` and throw `new ResFormatException(e.FormatName, e.Offset, $"{filePath}: {e.Message}", e)`.
5. `PackZL01` and `PackZL02` do not change.

- [ ] **Step 4: Run the tests to verify they pass**

Run the Step 2 command. Expected: PASS. Then `tools/warnings.sh core` reports no warning under `src/Darkraise/Games`.

- [ ] **Step 5: Commit**

`git commit -m "fix(spacerangers): bound UnpackZL by its header"` (D30).

### Task 5: Zl01Stream.Decompress reads its declared size

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Res/Compression/Zl01Stream.cs` (`Decompress`)
- Create: `tests/Darkraise.Core.Tests/Games/SpaceRanger/Zl01StreamTests.cs`

**Interfaces:**
- Consumes: C1, C2, C3.
- Produces: `Zl01Stream.Decompress`'s overload of C4; the refusals of C5 for `zl01`.

**Items:** 5, 8

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

In `Zl01StreamTests.cs`; a size field is rewritten at bytes 4 to 7, little-endian.

- `::Decompress_round_trips_at_each_size` (unit, guard): the pattern at 0, 1 and 1,048,576 bytes through `Compress` and `Decompress` returns the original bytes (A13).
- `::Decompress_refuses_a_huge_declared_size` (unit): given declared sizes 2,147,483,591, 2,147,483,592 and 4,294,967,295 over (a) the zlib stream of an empty input and (b) the sixteen bytes 0x00 to 0x0F, asserts `ResFormatException` with `FormatName` `zl01`, `Offset` 8 for the first size and 4 for the others, and less than 1,048,576 bytes allocated (A14); fails today because `new byte[expectedSize]` runs first. Each failing run allocates 2 GiB: run this test alone.
- `::Decompress_refuses_a_mismatched_stream` (unit): given 100 pattern bytes compressed, with the size rewritten to 99, to 101 and to 0, asserts `ResFormatException` at `Offset` 8 each time; and `Decompress(Compress([]))` returns an empty array (A24); fails today because the output is cut at 99, padded to 101, or returned empty for 0.
- `::Decompress_refuses_a_bad_header` (unit): given 7 bytes, and 8 bytes starting `ZL02`, asserts `ResFormatException` at `Offset` 0; fails today because `InvalidDataException` is thrown.
- `::Decompress_applies_the_limit` (unit): 65,536 zero bytes compressed: `ImageLimitExceededException` and less than 32,768 bytes allocated at `MaxDecompressedBytes` 65,535; the original bytes at 65,536 (A31).
- `::Decompress_cancelled_before_the_call` (unit): 65,536 pattern bytes compressed and a cancelled token: `OperationCanceledException`, less than 8,192 bytes allocated (A32).
- `::Decompress_old_signature_matches_default_limits` (unit): equal results for a valid input, `ResFormatException` from both for the 101 input, `ArgumentNullException` for null limits (A33).
- `::Decompress_corrupt_stream_keeps_its_cause` (unit): a header declaring 100 followed by sixteen bytes 0x00 to 0x0F: `ResFormatException` whose `InnerException` is an `InvalidDataException` (A35).

- [ ] **Step 2: Run the tests to verify they fail**

Run `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Zl01StreamTests.Decompress_refuses_a_huge_declared_size"` once, alone. Expected: FAIL (`OutOfMemoryException` or `OverflowException`, or the run killed at the memory cap: record which). Then run every other test of the class: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Zl01StreamTests.Decompress_round_trips_at_each_size|FullyQualifiedName~Zl01StreamTests.Decompress_refuses_a_mismatched_stream|FullyQualifiedName~Zl01StreamTests.Decompress_refuses_a_bad_header|FullyQualifiedName~Zl01StreamTests.Decompress_applies_the_limit|FullyQualifiedName~Zl01StreamTests.Decompress_cancelled_before_the_call|FullyQualifiedName~Zl01StreamTests.Decompress_old_signature_matches_default_limits|FullyQualifiedName~Zl01StreamTests.Decompress_corrupt_stream_keeps_its_cause"`. Expected: the guard PASSES, the others FAIL.

- [ ] **Step 3: Implement**

1. `Decompress(input, limits, cancellationToken)`: null check and token check (C4); the header and magic checks, now `ResFormatException` at offset 0; the array limit and the caller's limit (C5); then `InflateBuffer.Read` as in Task 4, over the bytes after the header copied once to an array (a span cannot back a stream). A declared size of zero takes the same path.
2. `Decompress(input)` calls the overload with the defaults. Doc comments as in Task 4.
3. `Compress` does not change. `GaiFrameDecoder` does not change.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Zl01StreamTests|FullyQualifiedName~Gai"`
Expected: PASS, the existing GAI tests included.

- [ ] **Step 5: Commit**

`git commit -m "fix(spacerangers): bound Zl01Stream by its header"` (register row 5).

### Task 6: ZlibChunkStream.Decompress refuses an impossible size

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Res/Compression/ZlibChunkStream.cs` (`Decompress`, `DecompressChunk`)
- Create: `tests/Darkraise.Core.Tests/Games/SpaceRanger/ZlibChunkStreamTests.cs`

**Interfaces:**
- Consumes: C1.
- Produces: `ZlibChunkStream.Decompress`'s overload of C4; the refusals of C5 for `pkg`.

**Items:** 6, 8

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

In `ZlibChunkStreamTests.cs`; "three chunks" is `Compress(pattern of 3,000 bytes, chunkSize: 1000)`, read with `chunkHeaderSize` 8.

- `::Decompress_round_trips_three_chunks` (unit, guard): returns the 3,000 original bytes (A15).
- `::Decompress_refuses_a_size_the_input_cannot_hold` (unit): given 32 zero bytes and `expectedSize` 2,147,483,591, asserts `ResFormatException` with `FormatName` `pkg` and less than 65,536 bytes allocated (A15); fails today because the array is allocated first. The failing run allocates 2 GiB: run it alone.
- `::Decompress_applies_the_limit` (unit): `Compress` of 65,536 zero bytes: `ImageLimitExceededException` and less than 32,768 bytes allocated at `MaxDecompressedBytes` 65,535; the original bytes at 65,536 (A31).
- `::Decompress_cancelled_before_the_call` (unit): `Compress` of 65,536 pattern bytes and a cancelled token: `OperationCanceledException`, less than 8,192 bytes allocated (A32).
- `::Decompress_old_signature_matches_default_limits` (unit): equal results for the three chunks; `ResFormatException` from both when the last chunk is cut off and 3,000 is still expected; `ArgumentNullException` for null limits (A33).
- `::Decompress_reports_malformed_chunks` (unit): each of these is a `ResFormatException` with `FormatName` `pkg`: the three chunks with the zlib bytes of the second replaced by 0xFF bytes (`InnerException` an `InvalidDataException`); a chunk whose length field is 4 read with `chunkHeaderSize` 8; the three chunks cut so that two bytes remain where the third length is due; a first chunk whose length field exceeds the bytes that follow (A35). Fails today because these throw `InvalidDataException` or `ArgumentOutOfRangeException`.
- `::Decompress_keeps_its_argument_checks` (unit, guard): `expectedSize` -1 and `chunkHeaderSize` -1 each throw `ArgumentOutOfRangeException` through both signatures (A35).

- [ ] **Step 2: Run the tests to verify they fail**

Run `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ZlibChunkStreamTests.Decompress_refuses_a_size_the_input_cannot_hold"` once, alone. Expected: FAIL after allocating 2 GiB (`InvalidDataException`, or the run killed at the cap: record which). Then run every other test of the class: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ZlibChunkStreamTests.Decompress_round_trips_three_chunks|FullyQualifiedName~ZlibChunkStreamTests.Decompress_applies_the_limit|FullyQualifiedName~ZlibChunkStreamTests.Decompress_cancelled_before_the_call|FullyQualifiedName~ZlibChunkStreamTests.Decompress_old_signature_matches_default_limits|FullyQualifiedName~ZlibChunkStreamTests.Decompress_reports_malformed_chunks|FullyQualifiedName~ZlibChunkStreamTests.Decompress_keeps_its_argument_checks"`. Expected: the two guards PASS, the others FAIL.

- [ ] **Step 3: Implement**

1. `Decompress(input, expectedSize, chunkHeaderSize, limits, cancellationToken)`: the two argument checks first, unchanged; null check and token check (C4); `expectedSize == 0` returns empty; then, before the output is allocated, the array limit, the caller's limit and the ratio refusal of C5.
2. The loop keeps its two rules (a short result is refused, the output stops at `expectedSize`) and checks the token once per chunk. A chunk length that cannot be read (one to three bytes left), exceeds the remaining input or is below `chunkHeaderSize`, a corrupt chunk (`InvalidDataException` from `ZLibStream`, kept as the inner exception) and a short result are each a `ResFormatException` with the offsets of C5.
3. `Decompress(input, expectedSize, chunkHeaderSize = 0)` calls the overload with the defaults. `Compress` and `PkgEntryExtractor` do not change.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ZlibChunkStreamTests|FullyQualifiedName~Pkg"`
Expected: PASS, the existing PKG tests included.

- [ ] **Step 5: Commit**

`git commit -m "fix(spacerangers): refuse impossible chunk sizes"` (register row 6).

### Task 7: The comparator reads .pkg and unloadable .dat bytes

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Services/ModComparator.cs` (`CompareModsAsync`'s file-type switch; `CompareDatFileAsync(ModFile, ModFile, ...)`)
- Test: `tests/Darkraise.Core.Tests/Games/SpaceRanger/ModComparatorTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: nothing a later task consumes.

**Items:** 3, 12

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Each test builds two mod folders in a temporary directory and scans them the way `ModScannerTests.cs` builds and scans a mod, then calls `CompareModsAsync`. "The diff for F" is the `FileDiff` whose `FileName` is F's relative path.

- `::CompareMods_reports_a_pkg_with_one_changed_byte` (integration): given `data.pkg` of 4,096 pattern bytes in both mods with byte 2,000 changed in one, asserts the diff for `data.pkg` exists and is `Modified` (A17); fails today because only the lengths are compared.
- `::CompareMods_reports_no_diff_for_equal_pkgs` (integration, guard): given the same 4,096 bytes in both, asserts the result is null when no other file differs, and holds no diff for `data.pkg` when a second, differing file is added (A18).
- `::CompareMods_reports_a_pkg_of_another_length` (integration, guard): 4,096 against 4,097 bytes: the diff exists and is `Modified` (A19).
- `::CompareMods_reports_an_unloadable_dat_that_differs` (integration): given `main.dat` (type `MainDat`, which takes the DAT arm) holding the 12 bytes 0x01 to 0x0C, which `DatFileLoader.FromDatFile` returns null for because a file under 16 bytes is not a DAT (the test asserts that null first), in two cases (unloadable on both sides with the last byte 0x0C against 0x0D; those 12 bytes on one side and a DAT written by `SaveToDatFile` on the other), asserts the diff for that file exists and is `Modified` (A28); fails today because a null load is reported as unchanged.
- `::CompareMods_reports_no_diff_for_equal_unloadable_dats` (integration, guard): the same 12 unloadable bytes as `main.dat` in both mods: no diff for that file (A29).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModComparatorTests"`
Expected: the three guards and the existing tests PASS; the A17 and A28 tests FAIL.

- [ ] **Step 3: Implement**

1. Remove the `ModFileType.Pkg` arm of the switch in `CompareModsAsync`, so a `.pkg` takes the default arm, `CompareBinaryFilesAsync`. `CompareFileLengthAsync` stays public and unchanged.
2. In `CompareDatFileAsync(ModFile, ModFile, ...)`, where either loaded file is null, return `await CompareBinaryFilesAsync(newFile, oldFile, cancellationToken)` instead of null.
3. A `ResFormatException` from `FromDatFile` is not caught here: it ends the comparison naming the file (§3.5).

- [ ] **Step 4: Run the tests to verify they pass**

Run the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(spacerangers): compare pkg and bad dat bytes"` (D31, register row 12).

### Task 8: DXT3 block coders, decode and encode

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Formats/BlockCompression.cs` (the five members of C7)
- Modify: `src/Darkraise/Games/DontStarve/Formats/KtexFile.cs` (`KtexPixels.DecodeStored`, `KtexPixels.EncodeStored`)
- Modify: `src/Darkraise/Games/DontStarve/Formats/Ktex.cs` (`KtexEncoder.MaxWidth`, its message and the class doc comments)
- Create: `tests/Darkraise.Tests/Games/DontStarve/KtexDxt3Tests.cs`
- Test: `tests/Darkraise.Tests/Games/DontStarve/KtexEncoderTests.cs`, `tests/Darkraise.Tests/Games/DontStarve/Anim/KleiAtlasPackerTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C7; `KtexPixels.DecodeStored` and `EncodeStored` routing `Dxt3`.

**Items:** 14

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

The fixture level is 16 x 16, sixteen blocks in row order. For block `k` (0 to 15): the alpha nibble of pixel `i` (0 to 15, row order) is `(k + i) % 16`, and alpha byte `j` is `nibble(2j) | nibble(2j + 1) << 4`; `hi = 0x8410 + k * 0x0841` and `lo = 0x0421 + k * 0x0020`; an even `k` stores `c0 = hi, c1 = lo` and an odd `k` stores `c0 = lo, c1 = hi` (little-endian 16-bit each); the four index bytes are the sequence `0x1B, 0x6C, 0xB1, 0xC6` with its order rotated left by `k % 4` positions (the bytes themselves unchanged: `k % 4 == 1` stores `0x6C, 0xB1, 0xC6, 0x1B`).

- `KtexDxt3Tests.cs::Decode_matches_pillow` (unit): given a `KtexFile` of format `Dxt3` with one 16 x 16 level (pitch 64) holding those 256 bytes, asserts `Decode(0, KtexAlpha.Premultiplied)` equals Pillow's 1,024 RGBA bytes with the sixteen rows in reverse order (A42). The expected bytes are a base64 constant in the test file, under a comment holding the Python script that made them and its command; fails today because `DecodeStored` returns null for `Dxt3` and `Decode` throws `NotSupportedException`.
- `::Block_coders_agree_with_the_level_coders` (unit): for each block `k`, `DecodeBc2Block` gives the 4 x 4 pixels `DecodeBc2` gives at that block; and for a 16 x 16 pattern image, `EncodeBc2Block(rgba, 16, 16, gx, gy, dst)` and `EncodeBc2Block(block64, dst)` over the same sixteen pixels write the 16 bytes `EncodeBc2` writes for that block.
- `::Encode_round_trips_alpha_levels` (unit): given a 16 x 16 straight image whose pixel `p` is `(200, 100, 50, p)`, asserts `KtexEncoder.Encode(rgba, 16, 16, KtexPixelFormat.Dxt3)` has format number 1 in its header word (`(header >> 4) & 0x1F`), one level of 256 bytes, and that `KtexDecoder.TryDecode` returns true with `Width` and `Height` 16 and alpha `((p * 15 + 127) / 255) * 17` at every pixel `p`, so 0 and 255 come back exactly and the row order is the source's; and that `Encode(..., mipCount: 5)` parses to five levels of `ceil(w / 4) * ceil(h / 4) * 16` bytes, each of which `KtexFile.Decode` returns as `w * h * 4` bytes (A43); fails today because `MaxWidth(Dxt3)` throws `NotSupportedException`.
- `::MaxWidth_and_width_refusal` (unit): `KtexEncoder.MaxWidth(KtexPixelFormat.Dxt3)` is 16,380, and `Encode` of a 16,381 x 1 image as `Dxt3` throws `ArgumentOutOfRangeException` (A44).
- `KleiAtlasPackerTests.cs::ToKtex_writes_dxt3_both_decoders_read` (unit): given a page built as the neighbouring tests build one, asserts `ToKtex(page, KtexPixelFormat.Dxt3)` has `Format` `Dxt3`, that `Decode(0, KtexAlpha.Straight)` returns `w * h * 4` bytes and that `KtexDecoder.TryDecode(file.ToBytes(), out image)` is true with the page's size (A44); fails today with `NotSupportedException`.

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Games/DontStarve/KtexEncoderTests.cs::FormatsTheDecoderCannotOpen_AreRefused`**

- Remove its `[InlineData(KtexPixelFormat.Dxt3)]` row; `Rgb` and `Unknown` stay and still expect `NotSupportedException` (A1, A44).

- [ ] **Step 2: Make the fixture, then run the tests to verify they fail**

1. Write the Python script in the scratchpad: it builds the 256 bytes above, prefixes a DDS header (magic `DDS `, then a 124-byte header, all little-endian 32-bit fields and zero where not named: header size 124 at offset 0, flags 0x00081007 at 4, height 16 at 8, width 16 at 12, linear size 256 at 16, the pixel format's size 32 at 72, its flags 0x4 (four-character code) at 76, the code `DXT3` at 80 and caps 0x1000 at 104). If Pillow refuses the file, its error names the field: correct the header, not the 256 bytes, opens the file with `PIL.Image.open`, converts to `RGBA` and prints the base64 of `tobytes()`. Run it with `python3 -I <script> <scratch dir>`.
2. Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~KtexDxt3Tests|FullyQualifiedName~KtexEncoderTests|FullyQualifiedName~KleiAtlasPackerTests"`. Expected: the new tests FAIL with `NotSupportedException` (or do not compile until Step 3 item 1 adds the members as stubs); the existing ones PASS.

- [ ] **Step 3: Implement**

1. The five members of C7. The decoders read alpha as C7 says and colour through the existing colour-block reader in four-colour mode (`allowAlpha: false`); the level decoder checks the token once per row of blocks and stops reading where the data ends, leaving the rest transparent, as `DecodeBc3` does. The level encoder encodes block rows in parallel through the existing `ForRows`, as `EncodeBc3` does; colour goes through the existing colour-block writer.
2. `KtexPixels.DecodeStored` routes `Dxt3` to `DecodeBc2` and `EncodeStored` routes it to `EncodeBc2`.
3. `KtexEncoder.MaxWidth(Dxt3)` returns the `Dxt5` value; its `NotSupportedException` message and the doc comments of `KtexEncoder` and `KtexDecoder` name DXT3. `Encode`, `KtexFile.FromLevels` and `KleiAtlasPacker.ToKtex` need no other change; the comment "MaxWidth above admits only Dxt1, Dxt5 and Rgba" is corrected.
4. If `Decode_matches_pillow` differs from Pillow only in colour bytes, stop: that is the assumption this task verifies, and the choice goes up the ruling ladder before `DecodeColorBlock` or `Rgb565` is touched.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Games.DontStarve"`
Expected: PASS apart from tests in `baseline-failures.txt`.

- [ ] **Step 5: Commit**

`git commit -m "feat(dontstarve): read and write DXT3 textures"`.

### Task 9: DXT3 in the block patcher and the block delta

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Formats/KtexBlockPatch.cs` (both `Apply` overloads, `DecodeBlocks`, `PatchLevel`)
- Modify: `src/Darkraise/Games/DontStarve/Formats/KtexBlockDelta.cs` (the format guard of `Diff(before, after, changedBlocks)`)
- Test: `tests/Darkraise.Tests/Games/DontStarve/Anim/KtexBlockPatchTests.cs`, `tests/Darkraise.Tests/Games/DontStarve/Anim/KtexBlockDeltaTests.cs`

**Interfaces:**
- Consumes: C7.
- Produces: nothing a later task consumes.

**Items:** 14

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

"The page" is `KtexFile.Parse(KtexEncoder.Encode(rgba, 64, 64, KtexPixelFormat.Dxt3, mipCount: 7))` for a 64 x 64 pattern image; "the edit" is `page.Decode(0, KtexAlpha.Premultiplied)` (top-down, stored values, which is what `Apply` takes) with every byte of every pixel in the rectangle `new AtlasRect(8, 8, 8, 8)` (top-down x 8 to 15, y 8 to 15) XORed with 0x80, so each of its four blocks differs. `changedBlocks` holds stored indices, stored block row times 16 plus column, top-down row `y` being stored row `63 - y`: the rectangle's blocks are 194, 195, 210 and 211.

- `KtexBlockPatchTests.cs::Dxt3_page_patches_block_by_block` (unit): asserts `Apply(page, edit)` and `Apply(page, edit, [that rectangle], out changedBlocks)` return files with equal `ToBytes()`; that `changedBlocks` equals `[194, 195, 210, 211]`; that every block of every level that is not above a changed block (`BlocksAbove`) keeps its 16 stored bytes; and that `DecodeBlocks(patched, changedBlocks, buffer)`, with `buffer` the page's old level 0 pixels, leaves `buffer` equal to the patched file's decoded level 0 (A45); fails today because both `Apply` overloads and `DecodeBlocks` refuse `Dxt3`.
- `KtexBlockPatchTests.cs::Unpatchable_formats_are_still_refused` (unit, guard): a page whose format number is 3, and one whose format number is 7, each make `Apply(page, pixels)` throw `NotSupportedException` (A46).
- `KtexBlockDeltaTests.cs::Dxt3_block_diff_equals_the_whole_diff` (unit, guard): `Diff(page, patched, changedBlocks).Apply(page, reverse: false).ToBytes()` equals `Diff(page, patched).Apply(page, reverse: false).ToBytes()` and both equal `patched.ToBytes()` (A45). It passes before the fix too, because the fallback gives the same delta: it is reported as a guard in the ledger line.
- Guard: every existing test of both files passes unchanged, which holds the DXT1, DXT5, RGBA and RGB pages to the bytes they had (A46).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~KtexBlockPatchTests|FullyQualifiedName~KtexBlockDeltaTests"`
Expected: `Dxt3_page_patches_block_by_block` FAILS with `NotSupportedException`; the guards and the existing tests PASS.

- [ ] **Step 3: Implement**

1. In `KtexBlockPatch`, every place that chooses between the DXT1 and DXT5 coders (the format guards of both `Apply` overloads and of `DecodeBlocks`, the block size in `PatchLevel`, and each decode and encode call) chooses among three: `Dxt1` (8 bytes, the Bc1 coders), `Dxt3` (16 bytes, the Bc2 coders of C7), `Dxt5` (16 bytes, the Bc3 coders).
2. In `KtexBlockDelta.Diff(before, after, changedBlocks)`, the guard that sends everything but `Dxt1` and `Dxt5` to the whole comparison also admits `Dxt3`.
3. Every other refusal, message and the unchecked `w * h * 4` stay as they are (register row 9).

- [ ] **Step 4: Run the tests to verify they pass**

Run the Step 2 command. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(dontstarve): patch DXT3 pages by block"`.

### Task 10: KTEX admission in KtexFile.Decode

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Formats/KtexFile.cs` (`KtexFile.Decode`, `KtexPixels`)
- Modify: `src/Darkraise/Games/DontStarve/Formats/BlockCompression.cs` (the two token overloads of C6)
- Create: `tests/Darkraise.Tests/Games/DontStarve/KtexAdmissionTests.cs`

**Interfaces:**
- Consumes: C1, C7.
- Produces: C6; `KtexFile.Decode`'s overload of C4.

**Items:** 1, 7, 8

**Depends on:** Task 1, Task 8

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

In `KtexAdmissionTests.cs`. `Level(format, w, h, pitch, data)` is a `KtexFile` whose header word carries the format number and one `KtexMip`. "The five formats" are `Dxt1`, `Dxt3`, `Dxt5`, `Rgba`, `Rgb`; a complete 8 x 8 level of each comes from `KtexFile.FromLevels` and needs 32, 64, 64, 256 and 192 bytes.

- `::BytesNeeded_follows_the_table` (unit): asserts `BytesNeeded` returns 32 for (`Dxt1`, 8, 8), 16 for (`Dxt1`, 5, 3), 64 for (`Dxt3`, 8, 8) and (`Dxt5`, 8, 8), 28 for (`Rgba`, 3, 2, pitch 16), 24 for (`Rgba`, 3, 2, pitch 12) and for pitch 0, 19 for (`Rgb`, 3, 2, pitch 10), 18 for (`Rgb`, 3, 2, pitch 9), 2,147,483,648 for (`Dxt1`, 65535, 65535), and 0 for each of the five formats at 0 x 8 and 8 x 0 (A7).
- `::Admit_decides_in_order` (unit): with default limits unless stated, asserts `UnknownFormat` for format number 3 at -1 x 8; `Malformed` for (`Dxt1`, -1, 8) and for (`Dxt1`, 65535, 65535) with 8 bytes present; `OverLimit` for (`Dxt1`, 64, 64) with 0 bytes present and `MaxWidth` 63; `Short` for (`Dxt1`, 8, 8) with 15 present; `Admitted` with 16 present and for (`Dxt1`, 0, 8) with 0 present.
- `::Decode_at_half_and_below` (unit): for each of the five formats, the complete 8 x 8 level cut to exactly half its bytes decodes to 256 bytes, and cut one byte shorter throws `DstFormatException` with `Offset` 0 whose message holds `8 x 8`, the bytes held and the bytes needed (A4); fails today because the shorter level decodes.
- `::Decode_refuses_a_level_no_array_holds` (unit): `Level(Dxt1, 65535, 65535, 0, 8 bytes)` throws `DstFormatException` with less than 1,048,576 bytes allocated (A5); fails today with `OverflowException`.
- `::Decode_refuses_negative_dimensions_and_unknown_formats` (unit): for each of the five formats, -1 x 8 and 8 x -1 throw `DstFormatException`; for format numbers 3, 6, 7 and 31, levels of 8 x 8, -1 x 8 and 65535 x 65535 throw `DstFormatException` with `Offset` 4 (A26); fails today with `NotSupportedException` or another type.
- `::Decode_of_a_zero_dimension_is_empty` (unit, guard): each of the five formats at 0 x 8 and 8 x 0 with no data returns an empty array (A7).
- `::Decode_allocates_one_pixel_buffer` (unit): a complete 1024 x 1024 `Dxt5` level decodes with less than 6,291,456 bytes allocated (A6); fails today because the flip allocates a second 4 MiB buffer.
- `::Decode_applies_the_limits` (unit): for a complete 64 x 64 `Dxt5` level, `MaxWidth` 63, `MaxHeight` 63 and `MaxPixels` 4,095 each throw `ImageLimitExceededException` with less than 8,192 bytes allocated, and limits of 64, 64 and 4,096 decode it to 16,384 bytes (A30); and `Level(Dxt1, 16385, 16385, 0, 8 bytes)` throws `ImageLimitExceededException` under the default limits with less than 1,048,576 bytes allocated (§3.5).
- `::Decode_cancelled_before_the_call` (unit): the 64 x 64 level and a cancelled token: `OperationCanceledException`, less than 8,192 bytes allocated (A32).
- `::Decode_old_signature_matches_default_limits` (unit): equal arrays for a complete level, `DstFormatException` from both for a short one, `ArgumentNullException` for null limits (A33).
- `::Complete_levels_decode` (unit, guard): each of the five formats' complete 8 x 8 level decodes to 256 bytes through `Decode` (A1).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~KtexAdmissionTests"` after Step 3 item 1's members exist as stubs that keep today's behaviour.
Expected: the two guards PASS; the others FAIL as their contracts say.

- [ ] **Step 3: Implement**

1. `Decodes`, `BytesNeeded`, `KtexAdmission` and `Admit` as C6.
2. `Decode(level, alpha, limits, cancellationToken)`: null check and token check (C4); `Mips[level]` (an index outside `Mips` stays an argument exception); `Admit` with the level's `Data.Length` as the bytes present. `UnknownFormat` throws `DstFormatException` at offset 4 naming the format number; `Malformed` and `Short` throw `DstFormatException` at offset 0 naming the level, its dimensions, the bytes held and the bytes needed; `OverLimit` throws through `limits.CheckImage(width, height)`. Then `DecodeStored` with the token, `FlipInPlace`, and `Demultiply` with the token for straight alpha.
3. `Decode(level, alpha)` calls the overload with the defaults. Doc comments name `MaxWidth`, `MaxHeight`, `MaxPixels` and the exception types.
4. Token checks: the DXT1 and DXT5 decoders once per row of blocks, through the internal overloads of C6 that the public `DecodeBc1` and `DecodeBc3` now call with `CancellationToken.None`; the raw decoder and `FlipInPlace` once per row; `Demultiply` once per band of at most 65,536 pixels. An admitted level whose data ends early still decodes the pixels its data covers and leaves the rest transparent.
5. `Flip` keeps its copy for `KtexBlockPatch.Apply` and `KtexFile.FromLevels`; `KtexBlockPatch` and `KtexDecoder` are not edited in this task.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Games.DontStarve"`
Expected: PASS apart from tests in `baseline-failures.txt`; `KtexFileTests.Parse_IsStrict_TryDecode_StaysTolerant` passes unchanged. Then `tools/warnings.sh core` reports no warning under `src/Darkraise/Games`.

- [ ] **Step 5: Commit**

`git commit -m "fix(dontstarve): admit KTEX levels before decoding"` (register row 7).

### Task 11: KTEX admission in KtexDecoder.TryDecode

**Files:**
- Modify: `src/Darkraise/Games/DontStarve/Formats/Ktex.cs` (`KtexDecoder.TryDecode`)
- Test: `tests/Darkraise.Tests/Games/DontStarve/KtexAdmissionTests.cs`

**Interfaces:**
- Consumes: C6.
- Produces: `KtexDecoder.TryDecode`'s overload of C4.

**Items:** 1, 8

**Depends on:** Task 10

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

`File(format, w, h, pitch, declaredSize, data)` is the 8-byte magic and header word (one level), the 10-byte level header and the data.

- `::TryDecode_refuses_a_header_only_texture` (unit): `File(Dxt1, 16384, 16384, 0, 134217728, no data)` returns false with a null image and less than 1,048,576 bytes allocated (A2); fails today because two 1 GiB buffers are allocated. The failing run allocates 2 GiB: run it alone.
- `::TryDecode_at_half_and_below` (unit): for each of the five formats, the complete 8 x 8 file cut to exactly half of level 0's bytes (the declared size unchanged) returns true with `Width` 8, `Height` 8 and the format, and one byte shorter returns false (A3); fails today because the shorter file returns true.
- `::TryDecode_refuses_unknown_formats` (unit, guard): format numbers 3, 6, 7 and 31 return false (A26).
- `::TryDecode_allocates_one_pixel_buffer` (unit): a complete 1024 x 1024 `Dxt5` file decodes with less than 6,291,456 bytes allocated (A6); fails today because of the flip's copy.
- `::TryDecode_applies_the_limits` (unit): for a complete 64 x 64 `Dxt5` file, `MaxWidth` 63, `MaxHeight` 63 and `MaxPixels` 4,095 each return false with less than 8,192 bytes allocated; 64, 64 and 4,096 return true (A30).
- `::TryDecode_keeps_its_own_ceiling` (unit, guard): a 16385 x 8 file returns false under limits that allow 65,535 px.
- `::TryDecode_cancelled_before_the_call` (unit): the 64 x 64 file and a cancelled token: `OperationCanceledException`, less than 8,192 bytes allocated (A32).
- `::TryDecode_old_signature_matches_default_limits` (unit): the same result and equal pixels for a complete file, false from both for a short one, `ArgumentNullException` for null limits (A33).
- `::Complete_textures_decode_through_TryDecode` (unit, guard): the `KtexEncoder.Encode` output for `Dxt1`, `Dxt3`, `Dxt5` and `Rgba`, and a `FromLevels(Rgb, ...)` file's bytes, each return true (A1).

- [ ] **Step 2: Run the tests to verify they fail**

With the overload present as a stub that keeps today's behaviour, run `timeout 1800 tools/test.sh --project core "FullyQualifiedName~KtexAdmissionTests.TryDecode_refuses_a_header_only_texture"` once, alone. Expected: FAIL after allocating 2 GiB, or the run killed at the cap: record which. Then run the class's other `TryDecode` tests and Task 10's: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~KtexAdmissionTests.TryDecode_at_half_and_below|FullyQualifiedName~KtexAdmissionTests.TryDecode_refuses_unknown_formats|FullyQualifiedName~KtexAdmissionTests.TryDecode_allocates_one_pixel_buffer|FullyQualifiedName~KtexAdmissionTests.TryDecode_applies_the_limits|FullyQualifiedName~KtexAdmissionTests.TryDecode_keeps_its_own_ceiling|FullyQualifiedName~KtexAdmissionTests.TryDecode_cancelled_before_the_call|FullyQualifiedName~KtexAdmissionTests.TryDecode_old_signature_matches_default_limits|FullyQualifiedName~KtexAdmissionTests.Complete_textures_decode_through_TryDecode|FullyQualifiedName~KtexAdmissionTests.BytesNeeded_follows_the_table|FullyQualifiedName~KtexAdmissionTests.Admit_decides_in_order|FullyQualifiedName~KtexAdmissionTests.Decode_|FullyQualifiedName~KtexAdmissionTests.Complete_levels_decode"`. Expected: the guards and Task 10's tests PASS; the others FAIL.

- [ ] **Step 3: Implement**

1. `TryDecode(bytes, out image, limits, cancellationToken)`: null check and token check (C4); the magic, level-count, header-length and 16384 px checks unchanged; level 0's declared size clamped to what the buffer holds, as today, is the bytes present; anything but `Admitted` from `Admit` returns false; then `DecodeStored` with the token, `FlipInPlace` and `Demultiply` with the token.
2. `TryDecode(bytes, out image)` calls the overload with the defaults. Doc comments name the limits, the unchanged 16384 px ceiling and `OperationCanceledException`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Games.DontStarve"`
Expected: PASS apart from tests in `baseline-failures.txt`.

- [ ] **Step 5: Commit**

`git commit -m "fix(dontstarve): refuse KTEX files short of data"` (D29).

### Task 12: KTEX fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/KtexDecodeTarget.cs`, `tests/Darkraise.Imaging.Testing/Fuzzing/KtexFileTarget.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs` (two lines, after `PostgresConnectionStringTarget.Target`)
- Create: `tests/assets/verification/fuzz/games-ktex-decode/campaigns.jsonl` (empty) and `tests/assets/verification/fuzz/games-ktex-file/campaigns.jsonl` (empty), and beside each `corpus/.gitkeep`, `repros/.gitkeep` and the seed files in `corpus/`
- Modify: `tests/assets/verification/register.json` (two assets), `tests/assets/verification/fuzz/README.md` (one sentence)
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs` (`Ids`), `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzStoreTests.cs` (the requirement family)
- Create: `tests/Darkraise.Tests/Games/DontStarve/KtexFuzzTargetTests.cs`

**Interfaces:**
- Consumes: the KTEX overloads of C4.
- Produces: C8 for the two KTEX targets; the `games-` requirement family (`R68`) in `FuzzStoreTests`.

**Items:** 8

**Depends on:** Task 11

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

In `KtexFuzzTargetTests.cs`, each a theory over `games-ktex-decode` and `games-ktex-file`, evaluated with `new FuzzOracle().Evaluate(target, input, FuzzOracle.TheoryDeadline)`.

- `::Targets_are_registered` (unit): `FuzzTargets.Find(id)` is not null; its `Budgets` equal `new FuzzBudgets(0, 0, 0, 67_108_864)`; `Expected` and `Dictionary` are null; `SelfTest` is false; `InstrumentPrefixes` is `["Darkraise.Games.DontStarve"]` (A36, A38); fails today because the targets do not exist.
- `::Peak_input_passes_within_budget` (integration): given one 2000 x 2000 `Dxt1` level declaring and holding 1,000,001 bytes (an input of 1,000,019 bytes), asserts `Kind` is `Pass`, `ExceptionType` is null, `BufferBytes` and `MaxRequestBytes` are 0, and `HeapBytes` is at least 16,000,000 and at most 67,108,864 (A37, as ruled in Assumptions).
- `::Malformed_inputs_pass` (integration): each of these ends with `Kind` `Pass`: an empty input; the first 10 bytes of a seed; a seed with its last byte inverted; a complete 4100 x 8 `Dxt1` texture (over `MaxWidth`); an input of 1,048,577 bytes; an 8 x 8 texture whose format number is 3 (A38).
- `::Seeds_pass_without_an_exception` (integration): every entry of the target's `Seeds()` ends as `Pass` with `ExceptionType` null, and `Seeds()` names `dxt1`, `dxt3`, `dxt5`, `rgba`, `chain` and `rgb`.

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs::Registry_lists_every_target`**

- `Ids` gains `games-ktex-decode` and `games-ktex-file` after `data-postgres-connstring`; fails until `FuzzTargets.All` lists them in that order.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~KtexFuzzTargetTests|FullyQualifiedName~Darkraise.Tests.Imaging.Fuzzing"`
Expected: the new tests do not compile or FAIL; note the existing fuzzing tests' result as the guard.

- [ ] **Step 3: Implement**

1. The two target classes as C8. `KtexDecodeTarget.Run` returns for an input over `MaxInputBytes`, else calls `KtexDecoder.TryDecode(input.Span, out _, Limits, context.CancellationToken)`. `KtexFileTarget.Run` returns for an input over `MaxInputBytes`, else `KtexFile.Parse(input.ToArray())` and `Decode(level, KtexAlpha.Straight, Limits, context.CancellationToken)` for every level. Neither catches anything: the oracle applies the codec rule.
2. `SourcePaths`, each a file: `src/Darkraise/Games/DontStarve/Formats/Ktex.cs`, `KtexFile.cs` and `BlockCompression.cs` beside it, `src/Darkraise/Games/DontStarve/Anim/KleiBinary.cs`, the target's own file, and `FuzzTarget.cs`, `FuzzOracle.cs` and `FuzzVerdict.cs` of the `Fuzzing` folder. Never a directory.
3. `Seeds()`: an 8 x 8 pattern image through `KtexEncoder.Encode` as `Dxt1`, `Dxt3`, `Dxt5` and `Rgba`; a 16 x 16 `Dxt5` image with `mipCount: 2`; and an 8 x 8 `Rgb` file from `KtexFile.FromLevels(...).ToBytes()`.
4. `FuzzTargets.All` lists both. `FuzzStoreTests` picks `["R68"]` for an id starting `games-`. The README's sentence about the data targets' requirement gains the `games-` family and `R68`.
5. The two stores and their register assets `fuzz.games-ktex-decode` and `fuzz.games-ktex-file`, shaped as `fuzz.data-postgres-scram` is (`kind` `corpus`, `requirementIds` `["R68"]`, `owningDoc` `fuzz/README.md`, `pathGlob` `fuzz/<id>/**`, `storage` `git`, `gate` `commit`). If `.gitattributes` lists the stores by name, add these as their neighbours are listed.
6. The starting corpus: a temporary test writes each seed to `tests/assets/verification/fuzz/<id>/corpus/<lower-case SHA-1 hex of its bytes>`; run it once, then delete it before staging.

- [ ] **Step 4: Run the tests to verify they pass**

Run the Step 2 command with `|FullyQualifiedName~gates_declared` added.
Expected: PASS, with `FuzzStoreTests`, `FuzzCliTests`, `FuzzReplayTests` (which now replays the seeds), `ContainerTargetTests` and the own-file guard of `gates-declared.acceptance.cs` included (A36). A guard that fails names what a store or a `SourcePaths` entry lacks: fix that, not the guard.

- [ ] **Step 5: Commit**

Stage the listed files and both stores (`git status --short` shows no temporary test), then `git commit -m "test(games): add the KTEX fuzz targets"`.

### Task 13: Space Rangers fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/ZlUnpackTarget.cs`, `Zl01Target.cs`, `ZlChunksTarget.cs` in the same folder
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs` (three lines, after the KTEX targets)
- Create: `tests/assets/verification/fuzz/games-zl-unpack/campaigns.jsonl`, `tests/assets/verification/fuzz/games-zl01/campaigns.jsonl` and `tests/assets/verification/fuzz/games-zl-chunks/campaigns.jsonl` (each empty), and beside each `corpus/.gitkeep`, `repros/.gitkeep` and the seed files in `corpus/`
- Modify: `tests/assets/verification/register.json` (three assets)
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs` (`Ids`)
- Create: `tests/Darkraise.Tests/Games/SpaceRanger/ZlFuzzTargetTests.cs`

**Interfaces:**
- Consumes: the three decompressor overloads of C4; C5; the `games-` family of Task 12.
- Produces: C8 for the three decompressor targets.

**Items:** 8

**Depends on:** Task 4, Task 5, Task 6, Task 12

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

In `ZlFuzzTargetTests.cs` (xUnit), each a theory over `games-zl-unpack`, `games-zl01` and `games-zl-chunks`. "The chunk prefix" for an expected size `n` is the byte 1 followed by `n` as four little-endian bytes.

- `::Targets_are_registered` (unit): as Task 12's, with `InstrumentPrefixes` `["Darkraise.Games.SpaceRanger", "Darkraise.Helpers.InflateBuffer"]` (A36, A38); fails today because the targets do not exist.
- `::Peak_input_passes_within_budget` (integration): given 33,554,432 zero bytes as `Zlib.PackZL01` writes them, as `Zl01Stream.Compress` writes them, and as the chunk prefix for 33,554,432 followed by `ZlibChunkStream.Compress(zeros, chunkSize: 1_048_576)`, asserts the input is under 1,048,576 bytes, `Kind` is `Pass`, `ExceptionType` is null, `BufferBytes` and `MaxRequestBytes` are 0, and `HeapBytes` is at least 33,554,432 and at most 67,108,864 (A37).
- `::Malformed_inputs_pass` (integration): each ends with `Kind` `Pass`: an empty input; the first 6 bytes of a seed; a seed with its last byte inverted; a seed whose declared size is rewritten to 33,554,433 (over the limit); an input of 1,048,577 bytes; and, for `games-zl-chunks`, an input of 4 bytes (A38).
- `::Seeds_pass_without_an_exception` (integration): every entry of the target's `Seeds()` ends as `Pass` with `ExceptionType` null.

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs::Registry_lists_every_target`** (the test Task 12 extended)

- `Ids` gains `games-zl-unpack`, `games-zl01` and `games-zl-chunks` after `games-ktex-file`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~ZlFuzzTargetTests|FullyQualifiedName~Darkraise.Tests.Imaging.Fuzzing"`
Expected: the new tests do not compile or FAIL.

- [ ] **Step 3: Implement**

1. The three target classes as C8. Each `Run` returns for an input over `MaxInputBytes`. `ZlUnpackTarget` calls `Zlib.UnpackZL(input.ToArray(), Limits, token)`; `Zl01Target` calls `Zl01Stream.Decompress(input.Span, Limits, token)`; `ZlChunksTarget` returns for an input under 5 bytes, reads the prefix as C8 says and calls `ZlibChunkStream.Decompress(rest, expectedSize, chunkHeaderSize, Limits, token)`.
2. `SourcePaths`, each a file: the decoder's own file (`Zlib.cs`, `Zl01Stream.cs` or `ZlibChunkStream.cs`); `TokenCheckedStream.cs` and `src/Darkraise/Helpers/InflateBuffer.cs` for the first two; the file that declares `SpanReader` for the third; `src/Darkraise/Games/SpaceRanger/Res/ResFormatException.cs`; the target's own file; `FuzzTarget.cs`, `FuzzOracle.cs` and `FuzzVerdict.cs`.
3. `Seeds()`: 1,000 pattern bytes as `PackZL01` and as `PackZL02` write them (`zl01`, `zl02`); as `Zl01Stream.Compress` writes them (`zl01`); and the chunk prefix for 3,000 followed by `ZlibChunkStream.Compress(pattern of 3,000 bytes, chunkSize: 1000)` (`three-chunks`).
4. `FuzzTargets.All`, the three stores, their register assets and the starting corpus, each exactly as Task 12's Step 3 items 4 to 6 do for the KTEX targets (`requirementIds` `["R68"]`, corpus files named by SHA-1, the temporary writer test deleted before staging).

- [ ] **Step 4: Run the tests to verify they pass**

Run the Step 2 command with `|FullyQualifiedName~gates_declared` added. Expected: PASS, the store, replay and own-file guards included (A36).

- [ ] **Step 5: Commit**

`git commit -m "test(games): add the Space Rangers fuzz targets"`.

### Task 14: Documentation, checks and the push run

**Files:**
- Modify: `CHANGELOG.md` (under `[Unreleased]`)
- Modify: `CLAUDE.md` (the two test counts; the `Darkraise.Core.Tests` entry's count)

**Interfaces:**
- Consumes: the baseline files of C9; every earlier task's commits.
- Produces: the pushed branch of C9, which Task 15 dispatches on.

**Items:** 8

**Depends on:** Task 1, Task 2, Task 7, Task 9, Task 13

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because the task writes prose no script reads and runs the checks; the Integration check and gate 2's command are what would catch a fault**

- [ ] **Step 2: Run the checks**

1. Run the Integration check in the background. Compare its failing tests with `baseline-failures.txt`: none outside that list fails (A23). Read both hosts' totals and subtract `baseline-totals.txt`'s: the two differences are the tests this epic added to each host.
2. `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 tools/build.sh` builds the solution with no error, and `tools/warnings.sh core` reports no warning this epic added (A21); then `dotnet build-server shutdown`.
3. `python3 -m unittest discover -s tools/tests -v`: no failing test outside `tools-tests-baseline.txt`.
4. `git diff --name-only 22966354e HEAD`, read against the `SourcePaths` of the targets that existed at `22966354e` (their files at that commit): no changed path is one of them or lies under one; and `python3 tools/gates/fuzz_floor.py` prints, for each of those targets, the line saved in `fuzz-floor-base.txt` (A39).

- [ ] **Step 3: Write the documentation**

1. `CHANGELOG.md`, under `[Unreleased]`: every item spec §3.5 marks **Breaking**, in its own words; the two exception types' new base; the five overloads of C4 with the limits each reads; DXT3 reading, writing and patching; the `.pkg` comparison with its cost (every unchanged pair is now read in full); the unloadable `.dat` comparison; the removed `Darkraise.WpfEx.MaterialDesign` project (A22).
2. `CLAUDE.md`: in the "Suite size" line and the `Darkraise.Core.Tests` entry, each documented count (17,802 on xUnit, 5,062 in `darkraise-core-tests`) plus that host's difference from Step 2 item 1, never a run's raw total (the documented figures' basis is not recorded, and this run excludes `Category=Corpus`); the "~41,000" stays unless the sum crosses a thousand. Its `Darkraise.WpfEx.MaterialDesign` entry is already gone (Task 2).
3. Write `gate7-lines.md` in the workspace: one table with, for each of the five entry points, the file and line of each limit check, each token check and each refusal of §3.6, for the final review to copy (A41).

- [ ] **Step 4: Commit, push and wait for the push run**

1. `git commit -m "docs: record the game format changes"`.
2. `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/game-format-project-defects`.
3. Run `tools/ci-wait.sh --event push` as a background task and wait for its notification. Expected: the Linux job succeeds. A failure in a file this plan changed is fixed with its test, committed and pushed the same way, and the run awaited again; a failure foreign to the plan (compare the job's failed tests with `baseline-failures.txt`) is reported in the ledger line and does not stop the task.

- [ ] **Step 5: Record**

The ledger line names the pushed commit, the run's id and its conclusion, and each check of Step 2 with its result.

### Task 15: Fuzz campaigns

**Files:**
- Modify: `tests/assets/verification/fuzz/games-ktex-decode/campaigns.jsonl` and `corpus/`, and the same in the four other `games-` stores
- On a finding only: the decoder file at fault, its test file and the store's `repros/`

**Interfaces:**
- Consumes: the pushed branch of C9; C8; `fuzz-floor-base.txt`.
- Produces: nothing.

**Items:** 8

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because the task runs campaigns and commits their ledgers; a finding gets its own regression test, the repro that `FuzzReplayTests` replays, written with its fix in Step 4**

- [ ] **Step 2: Dispatch the five campaigns**

Only after Task 14's push run is green. For each of `games-ktex-decode`, `games-ktex-file`, `games-zl-unpack`, `games-zl01` and `games-zl-chunks`, one after another:

1. `gh workflow run ci.yml --ref feat/game-format-project-defects -f fuzz=<id> -f fuzz_minutes=61`.
2. `gh run list --workflow ci.yml --branch feat/game-format-project-defects --event workflow_dispatch --limit 1 --json databaseId,createdAt`, run 10 seconds after the dispatch and again every 10 seconds, at most twelve times, from one script file started as a background task (never a loop in the session), until it shows a run created after that dispatch; record the id against the target before the next dispatch. If no run appears in those two minutes, dispatch that target once more and look again; a second miss is reported in the ledger line and the target's campaign is counted as not run, and the task goes on with the other targets.

Then start `tools/ci-wait.sh --run <id>` for each run as its own background task (about 70 minutes each, the five at the same time) and wait for the notifications.

- [ ] **Step 3: Take each artifact**

For each finished run: `gh run download <id> -D <scratchpad>/fuzz/<id>`, then `python3 tools/fuzz/run.py take <the artifact's directory>` (add `--repros` when its `fuzz-report.json` lists a finding). Replay locally with `timeout 1800 tools/test.sh --project core "FullyQualifiedName~FuzzReplayTests|FullyQualifiedName~FuzzStoreTests"`. Expected: PASS. Commit the clean campaigns' ledger lines and corpora: `git commit -m "test(games): record the fuzz campaigns"`.

- [ ] **Step 4: Fix a finding**

A finding of any exception type outside `FileFormatException`, an overcap or a hang is a defect of this epic. Fix the decoder, with the repro as its regression test (seen failing before the fix through `FuzzReplayTests`), in one commit with the repro; push with Task 14's command; dispatch again every target whose `SourcePaths` the fix changed, as in Step 2, and take it as in Step 3. One target gets at most three fix rounds: after the third, no fourth is started, the finding is added to the register as a deferred row (`scripts/register add <register> "<the finding>" --state deferred --note "fuzz: three fix rounds"`) and the ledger line says so.

- [ ] **Step 5: Check the floor**

Run: `python3 tools/gates/fuzz_floor.py`
Expected: for each of the five `games-` targets a line of 3,600 s or more at the current hash, and no `below floor` line naming one; each store's `campaigns.jsonl` holds a line with `findings` 0 whose `runId` is a run of the pushed branch (A40); the lines of the targets that existed at `22966354e` equal `fuzz-floor-base.txt` (A39). The ledger commits change no source path, so no further push is needed.
