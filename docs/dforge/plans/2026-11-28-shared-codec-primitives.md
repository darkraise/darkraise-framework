# Shared codec primitives Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every R12 primitive (bit I/O, Huffman, the QM and boolean coders, LZW, the JPEG DCTs and colour kernels, `YCbCrMatrix`, a widened `PixelConverter`, and the TIFF IFD, RIFF and ISOBMFF/HEIF readers plus the IFD writer) exists once, internal, in core, with scalar, `Vector128` and `Vector256` paths where the spec gives them; the repository's duplicates move onto them; three container fuzz targets are proven by 1-hour campaigns; the bench publishes at x86-64-v3.

**Architecture:** New internal namespaces `Darkraise.IO.Bits`, `Darkraise.IO.Compression`, `Darkraise.IO.Containers` and `Darkraise.Imaging.Codecs.Dct`, plus new kernel types in `Darkraise.Imaging.Pixels`, all inside the portable codec module that `CodecModuleBoundaryTests` polices. Containers allocate through a new `Darkraise.IO.AllocationHook` that `CodecBuffers` shares, so the fuzz oracle sees every request. Tasks follow spec §3.17's order: coding and transforms (Tasks 1-23), then containers, migrations and fuzzing (Tasks 24-39), on one branch.

**Tech Stack:** .NET 10, C# (`System.Runtime.Intrinsics` `Vector128`/`Vector256`, `Sse2`/`Ssse3`/`Avx2`/`AdvSimd`), xUnit v3 on Microsoft Testing Platform, NativeAOT (`IlcInstructionSet`), Python 3 standard library, GitHub Actions on the ghr pool, SharpFuzz/libFuzzer through the existing fuzz harness.

**Spec:** docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md

**Execution:** inline — `claude --model opus --effort high` — highest task total 7 (Tasks 3, 13, 22, 29) needs the Opus row

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/shared-codec-primitives && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and the register are committed on `master` in the primary checkout first (`git add -f`), so `git status --short` is empty there; then `git worktree add ../darkraise-framework-shared-codec-primitives -b feat/shared-codec-primitives master` (spec `Worktree: worktree`) and `git lfs install --local --skip-smudge` inside it.

**Plan review:** 2026-11-28 — dforge:judge-opus — executability 15 / coherence 16 / coverage 16 / assumptions 15 (round 2)

## Global Constraints

- No build or test runs on the dev host (CLAUDE.md "CI"), the Python tool tests included. Every check is a push of `feat/shared-codec-primitives` or a dispatch on it, read with `tools/ci-wait.sh` (exit 0 green, 1 a job failed, 3 a hosted job, 2 no run). A run's per-test failures are in the Summary step log: `gh api repos/{owner}/{repo}/actions/jobs/<job id>/logs`.
- The header's Task check and CI `local:` fields are the forms plan-lint requires; on this push-only host they mean the CI's own commands, which every push runs. The full suite runs at every task's Step 2 and Step 4 push (the Integration check), not every third task, and nothing in the CI line runs on the dev host.
- Pushes go to `feat/shared-codec-primitives` only, each prefixed `ALLOW_PUSH=1`. Never push `master` or a tag. Never rewrite a pushed commit. Finish: keep (no merge, no pull request).
- Every check is a push, so a task commits before each push: Step 2's push carries the failing test, Step 4's the implementation.
- A dispatch (`bench`, `fuzz`, `macos`, `windows`) is made only after `tools/ci-wait.sh <sha>` shows the pushed commit's run finished, with no other run of this repository in progress (`gh run list --status in_progress --limit 5` and `--status queued` both empty).
- A result that would change a spec figure or design (the bound B, a kernel set, a budget, a cap) that the spec does not already leave to this plan is not applied: the task stops and the question goes on the auto run's pending list (auto-run.md §Rulings).
- Core `Darkraise` gains no package reference and no native import (`CorePortabilityTests`); it builds with `TreatWarningsAsErrors` at `AnalysisLevel=latest-recommended` on every CI platform (spec A30). No suppression is added to pass an analyzer, except a `SuppressMessage` with a `Justification` where the rule is wrong for a hot kernel, as `KernelRunner` does.
- Every new type in `Darkraise.IO.Bits`, `Darkraise.IO.Compression`, `Darkraise.IO.Containers`, `Darkraise.Imaging.Codecs.Dct`, and `AllocationHook`, `SimdSupport`, `SimdOps`, `JpegColor`, `JpegResample`, `YCbCrMatrix` is `internal` (spec Decision 3). `PixelConverter` keeps its public signature. The module references only `SizeI`, `RectI` and `FileFormatException` subclasses outside itself (spec §3.1); `Darkraise.IO.*` never references `Darkraise.Imaging.Codecs` or `Darkraise.Imaging.Kernels`.
- Parsers fail only with `MalformedFileException`, `ImageLimitExceededException`, `UnsupportedFormatException` or `OperationCanceledException`, never `IndexOutOfRangeException`, `OverflowException` or `OutOfMemoryException` (programme R2, spec §3.9); bit and arithmetic readers never throw on exhausted input.
- Every kernel with SIMD has `Scalar`, `V128` and `V256` internal entry points with bit-identical output, and one dispatching entry point that picks once per process from `SimdSupport` (spec §3.8). Integer arithmetic only on vector paths. Tests run all three on every host; nothing is skipped.
- Ported files (libjpeg-turbo: `QmDecoder`, `JpegIdct*`, `JpegFdct*`, `JpegColor*`, `JpegResample*`; RFC 6386: `BoolDecoder`, `BoolEncoder`) open with the Origin header of Contracts; `THIRD-PARTY-NOTICES.md` carries libjpeg-turbo's IJG, BSD-3-Clause and zlib notices and the RFC 6386 code's licence (spec §3.16).
- Figures are copied from the spec exactly: `MaxEntries` default 65,535; the fuzz targets' limits 16 / 256 / 4,096 / 8,388,608 / 67,108,864 and budgets 8,388,608 / 67,108,864 / 67,108,864 / 268,435,456; 100,000 random inputs per SIMD kernel; `fuzz_minutes=60`; the 4,096-sample and 16-index enumeration of the `isobmff` target; 65,536 bytes for A22's track.
- Migrations keep each consumer's accepted inputs, exception types and the message fragments its tests pin (spec §3.13); `DcpReaderTests`, `DcpMalformedCorpusTests`, `DcpInterpolationTests`, `DocumentFormatSnifferTests`, `WebPContainerTests` and `WebPAnimationWriterTests` are not edited.
- The push run keeps its trait exclusions, `--minimum-expected-tests` and timeout; no test is removed except `GifLzwTests` (moved, spec §3.13) and the superseded converter rows (spec §3.13), and no exclusion trait is added.
- Tests never create a window HWND (CLAUDE.md). Random tests use fixed seeds.
- Commit messages: `<type>(<scope>): <subject>`, type one of feat|fix|docs|style|refactor|test|chore|perf, subject ≤50 chars, imperative, no attribution lines. `docs/dforge/` is git-ignored: `git add -f` there.
- Comments only where the why is non-obvious; never reference the task, the row or the review. Format C# with `csharpier format <files>` (printWidth 130), never `dotnet csharpier`.
- The spec's `## Review rulings` are folded into §3 and bind as written there.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>`, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Paths** — sources under `src/Darkraise/IO/Bits/`, `src/Darkraise/IO/Compression/`, `src/Darkraise/IO/Containers/`, `src/Darkraise/Imaging/Codecs/Dct/`, `src/Darkraise/Imaging/Pixels/`; one top-level type per file named after it, partial classes as `<Type>.<Part>.cs`, except where an entry below names a type's file: `ByteStuffing` in `BitOrder.cs`, `LzwStatus` and `LzwResult` in `LzwOptions.cs`, `SimdWidth` in `SimdSupport.cs`, `RgbLayout` in `JpegColor.cs`, `YCbCrStandard` in `YCbCrMatrix.cs`, `AllocationBudget` in `ContainerLimits.cs`, `TiffHeaderRules` in `TiffReader.cs`, `TiffEntry` in `TiffIfd.cs`, `TiffIfdBuilder` and `TiffLayout` in `TiffIfdWriter.cs`, `RiffChunk` in `RiffReader.cs`, `IsoBox` in `IsoBmffReader.cs`, `IsoSample` in `IsoTrack.cs`, and the HEIF records in `HeifItem.cs`. Tests under `tests/Darkraise.Tests/IO/Bits/`, `IO/Compression/`, `IO/Containers/`, `Imaging/Codecs/Dct/`, `Imaging/Pixels/`, namespaces following the neighbouring test files.
- **Dispatch wait** — `gh workflow run ci.yml --ref feat/shared-codec-primitives -f <input>=<value>`; wait 15 s; `run=$(gh run list --workflow ci.yml --branch feat/shared-codec-primitives --event workflow_dispatch --limit 1 --json databaseId --jq '.[0].databaseId')`; `gh run watch "$run" --interval 60 --exit-status`. Artifacts: `gh run download "$run" -n <name> -D <dir>`.
- **Capture push** — a test whose expected bytes cannot be computed on this host is first committed with its expected values empty; its failure message prints one line per case, `capture <case> <base64>`. The session pushes, reads those lines from the Summary step log, writes the values into the test (or the store file the test names), and pushes again. The capture commit is never a task's last commit, and the values are captured from code that the spec says to preserve (today's encoder) or to pin (the port's goldens), never from code under test against its own spec formula.
- **Origin header** — the first lines of a ported file: `// Origin: <upstream URL at the release tag>`, `// Version: <tag>, ported to C#.`, `// Licence: <licence> (THIRD-PARTY-NOTICES.md).`, `// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use` / `// and public NuGet distribution.` (the form of `tools/fuzz/libfuzzer-dotnet.cc`). The libjpeg-turbo tag is the one Task 1 records.
- **Task 1 record** — Task 1 replaces the first "unverified" clause of the spec's `## Riskiest assumption` (the islow bound and the C/SIMD agreement) with evidence, Task 2 replaces the second (the 256-bit paths ship) with its bench evidence, and Task 1 adds a `### Port facts` list there: `B = <n>` (the largest dequantized-coefficient magnitude for which every 8-bit islow intermediate stays in 32 bits), the libjpeg-turbo release tag, the 12- and 16-bit kernel set libjpeg-turbo 3.x builds (`jdcolor`, `jccolor`, `jdsample`, `jcsample`, `jidctint`, `jidctred` functions per bit depth), each 12-bit storage type (`J12SAMPLE`, the 12-bit `ISLOW_MULT_TYPE`), and the 8-bit forward-DCT storage types the port follows (`DCTELEM`, `UDCTELEM` and the divisor element type of `jcdctmgr.c`'s `compute_reciprocal` table, for the build whose output the spec's `cjpeg` comparison uses). Later tasks read these facts from there.
- **`AllocationHook`** (`src/Darkraise/IO/AllocationHook.cs`) — `internal static class AllocationHook`; `[ThreadStatic] internal static Action<long>? Requested`; `internal static T[] Allocate<T>(long count) where T : unmanaged` (reports `count * sizeof(T)` bytes to `Requested`, then allocates; throws `ArgumentOutOfRangeException` for a negative count or one over `Array.MaxLength`); `internal static void Report(long bytes)`. `CodecBuffers.Rent`/`Allocate` call `AllocationHook.Report(length)`. `CodecBuffers.AcquiredForTests` stays `[ThreadStatic] Action<int>?` in name and type but becomes a property: its setter sets `AllocationHook.Requested` to `n => value((int)Math.Min(n, int.MaxValue))` (null for null), its getter returns the last value set on this thread.
- **`SimdSupport`** (`src/Darkraise/Imaging/Pixels/SimdSupport.cs`) — `internal static class SimdSupport`; `internal enum SimdWidth { Scalar = 0, V128 = 1, V256 = 2 }`; `internal static SimdWidth Detected { get; }` = `V256` when `Vector256.IsHardwareAccelerated`, else `V128` when `Vector128.IsHardwareAccelerated`, else `Scalar`. `KernelDispatch.DetectedLevel` = `(SimdLevel)(int)SimdSupport.Detected`.
- **`SimdOps`** (`src/Darkraise/Imaging/Pixels/SimdOps.cs`) — `internal static class SimdOps`: the operations with no cross-platform equivalent, each as a dispatching method plus `<Name>Isa` (the `Sse2`/`Ssse3`/`Avx2`/`AdvSimd` intrinsic under its `IsSupported` check) and `<Name>Portable` (cross-platform fallback) internal entry points: `MultiplyAddAdjacent(Vector128<short>, Vector128<short>) -> Vector128<int>` and its `Vector256` overload; `Shuffle(Vector128<byte>, Vector128<byte>) -> Vector128<byte>` and its `Vector256` overload (within 128-bit lanes, as `Avx2.Shuffle`). Later tasks add operations in the same three-method form.
- **`BitOrder`** (`src/Darkraise/IO/Bits/BitOrder.cs`) — `internal enum BitOrder { Msb, Lsb }`. **`ByteStuffing`** — `internal enum ByteStuffing { None, Jpeg }`.
- **Bit readers** — `internal ref struct MsbBitReader(ReadOnlySpan<byte> data, ByteStuffing stuffing = ByteStuffing.None)` and `internal ref struct LsbBitReader(ReadOnlySpan<byte> data)`: `uint Read(int n)`, `uint Peek(int n)` (n 0-32, else `ArgumentOutOfRangeException`), `void Skip(int n)`, `void AlignToByte()`, `int BytePosition`, `long BitsRemaining`, `long OverrunBits`. `MsbBitReader` adds `int Marker` (-1 until a marker), `int MarkerPosition` (-1 until a marker), `uint ReadUe()`, `int ReadSe()`. Semantics: spec §3.2.
- **Bit writers** — `internal sealed class MsbBitWriter(IBufferWriter<byte> output, ByteStuffing stuffing = ByteStuffing.None)` and `internal sealed class LsbBitWriter(IBufferWriter<byte> output)`: `void Write(uint value, int n)` (n 0-32), `void PadToByte(bool ones)`, `void Flush()`.
- **`HuffmanCodeBuilder`** — `internal static class`: `byte[] BuildLengths(ReadOnlySpan<long> frequencies, int maxLength)` (0 for an unused symbol); `uint[] CanonicalCodes(ReadOnlySpan<byte> lengths, BitOrder order)` (an `Lsb` code is bit-reversed so `LsbBitWriter.Write(code, length)` emits it).
- **`HuffmanDecodeTable`** — `internal sealed class`: `static HuffmanDecodeTable FromJpeg(ReadOnlySpan<byte> bits, ReadOnlySpan<byte> huffval, bool allowIncomplete)` (`bits` = 16 counts, MSB, maximum length 16); `static HuffmanDecodeTable FromLengths(ReadOnlySpan<byte> lengths, BitOrder order, int maxLength, bool allowIncomplete)`; `int Decode(ref MsbBitReader reader)`; `int Decode(ref LsbBitReader reader)`. Build and decode failures: `MalformedFileException` (spec §3.3).
- **`QmDecoder`** — `internal ref struct QmDecoder(ReadOnlySpan<byte> data)`: `int Decode(ref byte state)` (the caller-owned context byte, libjpeg-turbo's `arith_decode` state layout), `bool Overrun`, `int Marker` (-1 none).
- **Boolean coder** — `internal ref struct BoolDecoder(ReadOnlySpan<byte> data)`: `bool ReadBool(int probability)` (1-255, the probability of a 0 scaled to 256), `uint ReadLiteral(int n)`, `bool Overrun`. `internal sealed class BoolEncoder(IBufferWriter<byte> output)`: `void WriteBool(bool value, int probability)`, `void WriteLiteral(uint value, int n)`, `void Flush()`.
- **LZW** — `internal readonly record struct LzwOptions(BitOrder BitOrder, int EarlyChange, int MinimumCodeSize)` with `static LzwOptions Gif(int minimumCodeSize)` (Lsb, 0), `static LzwOptions Tiff` (Msb, 1, 8), `static LzwOptions TiffLegacy` (Lsb, 0, 8), `static LzwOptions Pdf(int earlyChange)` (Msb, 0 or 1, 8); `internal enum LzwStatus { End, OutputFull, InputExhausted, Corrupt }`; `internal readonly record struct LzwResult(int Written, LzwStatus Status)`; `internal sealed class LzwDecoder(LzwOptions options)`: `LzwResult Decode(ReadOnlySpan<byte> input, Span<byte> output)` (state kept between calls; `InputExhausted` means "feed more or stop"; minimum code size 1-8, else `ArgumentOutOfRangeException`); `internal sealed class LzwEncoder(LzwOptions options, IBufferWriter<byte> output)`: `void Encode(ReadOnlySpan<byte> data)` (repeatable), `void Finish()` (end code, flush; minimum code size 2-8).
- **`GifSubBlockWriter`** (`src/Darkraise/Imaging/Codecs/Gif/GifSubBlockWriter.cs`) — `internal sealed class GifSubBlockWriter(Stream output) : IBufferWriter<byte>`: writes each full 255-byte block to `output` as `0xFF` + 255 bytes; `void Complete()` writes the partial block and the `0x00` terminator; `internal int PeakBuffered`.
- **`JpegIdct`** (`Darkraise.Imaging.Codecs.Dct`, `internal static`) — `Islow8x8(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers, Span<byte> output, int stride)` plus `Islow8x8Scalar`, `Islow8x8V128`, `Islow8x8V256` of the same signature; `Islow8x8Bits12(ReadOnlySpan<short> coefficients, ReadOnlySpan<int> multipliers, Span<short> output, int stride)`; `Islow4x4`, `Islow2x2`, `Islow1x1` (8-bit, the `Islow8x8` signature) and `Islow4x4Bits12`, `Islow2x2Bits12`, `Islow1x1Bits12` (the `Islow8x8Bits12` signature). Coefficients in natural order. Where Task 1 records a different 12-bit storage type, the 12-bit signatures take it.
- **`JpegFdct`** (`internal static`) — the element types below are the defaults; where Task 1 records a different 8-bit `DCTELEM` or divisor type, the signatures take it: `Islow8x8(Span<int> block)` (64 level-shifted samples in, coefficients out, in place) plus `Islow8x8Scalar`, `Islow8x8V128`, `Islow8x8V256`; `ComputeDivisors(ReadOnlySpan<ushort> quantTable, Span<short> divisors)` (`compute_reciprocal`'s 4 x 64 table); `Quantize(ReadOnlySpan<int> block, ReadOnlySpan<short> divisors, Span<short> output)` plus `QuantizeScalar`, `QuantizeV128`, `QuantizeV256`.
- **`JpegColor`** (`Darkraise.Imaging.Pixels`, `internal static`) — `internal enum RgbLayout { Rgb, Rgba, Bgra }`; 8-bit: `YCbCrToRgb(ReadOnlySpan<byte> y, ReadOnlySpan<byte> cb, ReadOnlySpan<byte> cr, Span<byte> output, int width, RgbLayout layout)` (+ `Scalar`/`V128`/`V256`), `YCbCrToGray(ReadOnlySpan<byte> y, Span<byte> output, int width)`, `GrayToRgb(ReadOnlySpan<byte> gray, Span<byte> output, int width, RgbLayout layout)`, `YcckToCmyk(ReadOnlySpan<byte> y, ReadOnlySpan<byte> cb, ReadOnlySpan<byte> cr, ReadOnlySpan<byte> k, Span<byte> output, int width)`, `RgbToYCbCr(ReadOnlySpan<byte> rgb, int width, RgbLayout layout, Span<byte> y, Span<byte> cb, Span<byte> cr)` (+ `Scalar`/`V128`/`V256`), `RgbToGray(ReadOnlySpan<byte> rgb, int width, RgbLayout layout, Span<byte> gray)`; high bit depths: the same names over `ushort` spans with a trailing `int bits` (each depth in Task 1's recorded set; others throw `ArgumentOutOfRangeException`).
- **`JpegResample`** (`internal static`) — 8-bit: `UpsampleH2V1Fancy(ReadOnlySpan<byte> input, int inputWidth, Span<byte> output)`; `UpsampleH1V2Fancy(ReadOnlySpan<byte> nearer, ReadOnlySpan<byte> further, int width, bool lowerRow, Span<byte> output)` (one output row from the nearest input row and the context row on the output row's side, as `jdsample.c`'s `h1v2_fancy_upsample` does per row; `lowerRow` false for the upper output row of an input row, whose rounding bias is 1, true for the lower, bias 2); `UpsampleH2V2Fancy(ReadOnlySpan<byte> nearer, ReadOnlySpan<byte> further, int inputWidth, Span<byte> output)`; `UpsampleBox(ReadOnlySpan<byte> input, int inputWidth, int horizontalFactor, Span<byte> output)` (vertical factors replicate rows, the caller's job, as `int_upsample` does); `DownsampleH2V1(ReadOnlySpan<byte> input, int outputWidth, Span<byte> output)`; `DownsampleH2V2(ReadOnlySpan<byte> row0, ReadOnlySpan<byte> row1, int outputWidth, Span<byte> output)`; `DownsampleBox(ReadOnlySpan<byte> rows, int rowStride, int horizontalFactor, int verticalFactor, int outputWidth, Span<byte> output)`. The four H2V1/H2V2 methods (`UpsampleH2V1Fancy`, `UpsampleH2V2Fancy`, `DownsampleH2V1`, `DownsampleH2V2`) have `Scalar`/`V128`/`V256` (spec §3.6 "the h2v1/h2v2 up- and downsampling"); the rest are scalar. High bit depths: the same names over `ushort` spans with a trailing `int bits`. Every method's rounding and edge handling is the libjpeg-turbo function's (bias alternation included).
- **`YCbCrMatrix`** (`internal static`) — `internal enum YCbCrStandard { Bt601, Bt709, Bt2020Ncl }`; `Convert(ReadOnlySpan<ushort> y, ReadOnlySpan<ushort> cb, ReadOnlySpan<ushort> cr, int bits, YCbCrStandard standard, bool fullRange, Span<byte> output, int width, bool alpha)` (8-bit RGB(A) out) and the overload with `Span<ushort> output` (16-bit out), plus `Scalar`/`V128`/`V256` of each.
- **`PixelConverter`** — public signature unchanged (`CanConvert`, `ConvertRows`); supported set and formulas spec §3.7; vector entry points `internal static ConvertRowsScalar`/`ConvertRowsV128`/`ConvertRowsV256` with `ConvertRows`'s signature.
- **`ContainerLimits`** (`src/Darkraise/IO/Containers/ContainerLimits.cs`) — `internal readonly record struct ContainerLimits(int MaxNestingDepth, int MaxChainLength, long MaxValueBytes, long MaxTotalBytes, int MaxEntries = 65_535)`; `internal static ContainerLimits ToContainerLimits(this DecodeLimits limits)` in `src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs` (`MaxNestingDepth`, `MaxFrames` → `MaxChainLength`, `MaxDecompressedBytes` → `MaxValueBytes` and `MaxTotalBytes`). Readers keep one `AllocationBudget` (`internal sealed class AllocationBudget(ContainerLimits limits)` in `ContainerLimits.cs`: `T[] Allocate<T>(long count, string structure, long offset) where T : unmanaged`, which refuses with `ImageLimitExceededException` past `MaxValueBytes`, `Array.MaxLength` or the remaining `MaxTotalBytes`, else counts and calls `AllocationHook.Allocate<T>`).
- **Failure messages** — every container failure message contains the structure (`tag 0x<TAG>`, `chunk '<FourCC>'` or `box '<type>'`), `at <offset>`, and the declared against the available or allowed size (`declares <n> bytes, <m> available` or `over the <name> cap of <m>`). The value-range message is exactly `tag 0x<TAG> points at <offset>+<size>, past its <length>-byte input` (`<TAG>` four upper-case hex digits).
- **TIFF** — `internal sealed record TiffHeaderRules(bool LittleEndian, bool BigEndian, bool Classic, bool BigTiff, IReadOnlyList<ushort> ExtraMagics)` with `static TiffHeaderRules Tiff` (both orders, 42, 43) and `static TiffHeaderRules Dcp` (`II`, `0x4352` only); `internal sealed class TiffReader`: `static TiffReader Open(IByteSource source, long baseOffset, ContainerLimits limits, TiffHeaderRules rules, CancellationToken cancellationToken = default)`, `bool LittleEndian`, `ushort Magic`, `bool IsBigTiff`, `long FirstIfdOffset`, `bool LoopDetected`, `TiffIfd ReadIfd(long offset)`, `IReadOnlyList<TiffIfd> ReadChain()`, `IReadOnlyList<TiffIfd> ReadSubIfds(TiffEntry entry)`, typed reads `ulong[] ReadUInt64s(TiffEntry)`, `long[] ReadInt64s(TiffEntry)`, `(long Numerator, long Denominator)[] ReadRationals(TiffEntry)`, `double[] ReadDoubles(TiffEntry)`, `byte[] ReadBytes(TiffEntry)`, `string ReadAscii(TiffEntry)`, and span overloads `int Read<Kind>(TiffEntry, Span<T>)` for the four numeric reads and `ReadBytes`; `internal readonly record struct TiffEntry(ushort Tag, ushort Type, ulong Count, ulong ValueOrOffset, long EntryOffset)` with `bool IsInline` and `bool HasKnownType`; `internal sealed class TiffIfd`: `long Offset`, `IReadOnlyList<TiffEntry> Entries`, `long NextOffset`, `bool NextOffsetMissing`, `TiffEntry? Find(ushort tag)`, `void ValidateValueRanges()`. All offsets relative to `baseOffset`.
- **`TiffIfdWriter`** — `internal sealed class TiffIfdWriter(bool littleEndian)`: `TiffIfdBuilder AddIfd()` (the first is IFD0; each later one is the previous one's next IFD); `TiffIfdBuilder`: `void Add(ushort tag, ushort type, ReadOnlySpan<ulong> values)`, `void AddAscii(ushort tag, string value)`, `void AddRationals(ushort tag, ushort type, ReadOnlySpan<(long, long)> values)`, `void AddBytes(ushort tag, ushort type, ReadOnlySpan<byte> raw)`, `TiffIfdBuilder AddSubIfd(ushort pointerTag)`, `void Pin(ushort tag, long offset)`; `TiffLayout Layout(long startOffset)`; `void SetValues(ushort tag, ReadOnlySpan<ulong> values)` (on the IFD that holds the tag; `TiffIfdBuilder.SetValues` the same per IFD); `void WriteTo(Span<byte> destination, bool withHeader)`. `internal sealed record TiffLayout(long TotalSize, IReadOnlyList<long> IfdOffsets, IReadOnlyList<long> NextFieldOffsets, IReadOnlyDictionary<(int Ifd, ushort Tag), long> ValueOffsets)` (IFDs in depth-first order: IFD0, its sub-IFDs, then the next IFD).
- **RIFF** — `internal readonly record struct RiffChunk(uint Id, long DataOffset, long Size)` with `string FourCc`; `internal sealed class RiffReader`: `static RiffReader Open(IByteSource source, ContainerLimits limits, CancellationToken cancellationToken = default)`, `uint FormType`, `long DeclaredSize`, `bool IsTruncated`, `IEnumerable<RiffChunk> Chunks()`, `IEnumerable<RiffChunk> ChunksIn(long offset, long length)`, `byte[] ReadData(RiffChunk chunk)`, `int ReadData(RiffChunk chunk, Span<byte> destination)`.
- **ISOBMFF** — `internal readonly record struct IsoBox(uint Type, long Offset, long HeaderSize, long Size, Guid? UserType)` with `long PayloadOffset`, `long PayloadSize`, `string TypeName`; `internal sealed class IsoBmffReader`: `static IsoBmffReader Open(IByteSource source, ContainerLimits limits, CancellationToken cancellationToken = default)`, `IReadOnlyList<IsoBox> TopLevel()`, `IReadOnlyList<IsoBox> Children(IsoBox box, long skipPayloadBytes = 0)`, `(byte Version, uint Flags) ReadFullBoxHeader(IsoBox box)`, `byte[] ReadPayload(IsoBox box)`, `IByteSource Source`, `AllocationBudget Budget`.
- **HEIF** — `internal sealed class HeifMeta`: `static HeifMeta Read(IsoBmffReader reader, IsoBox meta)`, `uint PrimaryItemId`, `IReadOnlyList<HeifItem> Items`, `HeifItem? Find(uint id)`, `byte[] ReadItemData(HeifItem item)`, `HeifGrid ReadGrid(HeifItem item)`; `internal sealed record HeifItem(uint Id, string Type, string Name, string? ContentType, string? UriType, bool Hidden, IReadOnlyList<HeifExtent> Extents, int ConstructionMethod, long BaseOffset, IReadOnlyList<HeifReference> References, IReadOnlyList<HeifPropertyAssociation> Properties)`; `HeifExtent(long Offset, long Length, ulong Index)`; `HeifReference(string Type, IReadOnlyList<uint> To)`; `HeifPropertyAssociation(int Index, bool Essential, HeifProperty Property)`; `HeifProperty` abstract record with `HeifIspe(uint Width, uint Height)`, `HeifPixi(IReadOnlyList<byte> BitsPerChannel)`, `HeifColrNclx(ushort Primaries, ushort Transfer, ushort Matrix, bool FullRange)`, `HeifColrIcc(string Type, byte[] Profile)`, `HeifIrot(int Angle)`, `HeifImir(int Axis)`, `HeifClap(uint WidthN, uint WidthD, uint HeightN, uint HeightD, int HorizOffN, uint HorizOffD, int VertOffN, uint VertOffD)`, `HeifAuxC(string AuxType)`, `HeifOtherProperty(IsoBox Box)`; `HeifGrid(int Rows, int Columns, uint OutputWidth, uint OutputHeight)`.
- **Track** — `internal sealed class IsoTrack`: `static IsoTrack Read(IsoBmffReader reader, IsoBox trak)`, `uint TrackId`, `uint Timescale`, `ulong Duration`, `string Handler`, `IReadOnlyList<IsoBox> SampleEntries`, `long SampleCount`, `IsoSample Sample(long index)`, `IEnumerable<IsoSample> Samples()`; `internal readonly record struct IsoSample(long Index, long Offset, long Size, long DecodeTime, long Duration, long CompositionOffset, bool IsSync)`.
- **Fuzz targets** — `tests/Darkraise.Imaging.Testing/Fuzzing/{TiffIfdTarget,RiffTarget,IsoBmffTarget}.cs`, each `public static class` with `public static FuzzTarget Target`, id `tiff-ifd`, `riff`, `isobmff`, `InstrumentPrefixes` `["Darkraise.IO"]`, dictionary `<id>.dict`, `selfTest` false, a static `ContainerLimits` and the budgets of Global Constraints; `tests/Darkraise.Imaging.Testing/Fuzzing/ContainerSeeds.cs` (`public static class ContainerSeeds`: `public static IReadOnlyList<(string Name, byte[] Bytes)> For(string targetId)`, plus `RegenerateManual()` with no `[Fact]`); stores `tests/assets/verification/fuzz/<id>/{corpus/, repros/.gitkeep, <id>.dict, campaigns.jsonl}`; register assets `fuzz.<id>`; peak tests in `tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs`.
- **Plugin scripts** — `scripts/register` is `bash /root/.claude-alt/plugins/cache/darkraise/dforge/5.2.0/scripts/register`.

## Assumptions (evidence)

- One plan, not spec §3.17's two: an auto run writes one plan per spec (dforge writing-plans, auto-run-plan.md "One plan"); §3.17's order is kept (Tasks 1-23 coding and transforms, 24-39 containers), and Finish: keep means no merge between the parts.
- `CodecBuffers.AcquiredForTests` is `[ThreadStatic] internal static Action<int>?` set by nine test files (`src/Darkraise/Imaging/Codecs/CodecBuffers.cs:8-9`; `rg -c "AcquiredForTests =" tests`, 2026-11-28); the clamping forwarder keeps them unchanged (ruling recorded 2026-11-28, "Author, plan").
- `KernelDispatch.DetectedLevel` is computed from `Avx2`/`Sse2`/`AdvSimd` (`src/Darkraise/Imaging/Kernels/KernelDispatch.cs:16-19`); `Vector256.IsHardwareAccelerated` is true exactly when AVX2 is available on x64, and `Vector128.IsHardwareAccelerated` on every x64 and arm64 .NET 10 target, so the level is unchanged on the pool and on macOS (https://learn.microsoft.com/dotnet/api/system.runtime.intrinsics.vector256.ishardwareaccelerated). Task 4's test pins `DetectedLevel` against the old formula.
- `CodecModuleBoundaryTests.InModule` admits `Darkraise.IO` exactly and `Darkraise.Imaging.Codecs.*` by prefix (`tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs:46-48`), and `CodecModule_ReferencesOnlyItsAllowlist` convicts a module type that references a core type outside the module (`:29-30`); so Task 5, which creates the first `Darkraise.IO.*` type, widens `InModule` before Task 13's `GifCodec` and Task 24's `DecodeLimitsExtensions` reference one.
- The superseded converter assertions are `PixelConverterTests.UnsupportedPairs_ThrowNamingBothFormats` pairs 0-4 and 6, `CodecArchitectureAcceptanceTests.UnsupportedPairs` rows other than `YCbCr420Planar8 -> Rgba8` and `Rgba8 -> Cmyk8`, and `ConvertingSinkTests.UnsupportedPair_ThrowsCodecUnavailableFromBegin` (`Cmyk8 -> Bgra8`) (read 2026-11-28).
- `CameraProfileStore` catches `MalformedFileException` in `Index` and `ReadSelection` (`src/Darkraise/Imaging/Formats/Dcp/CameraProfileStore.cs:383`, `:414`); `ReadHeaderTags` takes a `SafeFileHandle` today and moves to `ByteSource.FromFile(path)`.
- `GifCodec` calls `GifLzw.Encode(frame.Indices, minCodeSize, output)` once (`src/Darkraise/Imaging/Codecs/Gif/GifCodec.cs:145`); `GifLzwTests` has two cases.
- `WebPContainer.Read(ReadOnlySpan<byte>)` and `TopLevelChunks` are called by `WebPAnimationWriter` (`src/Darkraise/Imaging/Formats/WebP/WebPAnimationWriter.cs:73`, `:83`).
- The `fuzz` job passes `--seeds tests/assets/verification/conformance/png/cases` and fetches `conformance.png` for every target (`.github/workflows/ci.yml:360`, `:377`); `run.py`'s `write_seeds` prefixes selector bytes only to `--seeds` directories (`tools/fuzz/run.py:249-254`).
- `run.py`'s `run()` starts `darkraise-bench list` through `subprocess.run([args.managed, "list"], ...)` (`tools/benchmarks/run.py:490`), and errors go to `report["errors"]`.
- Spec R22 narrows `png-decode`'s `src/Darkraise/IO` and `src/Darkraise/Imaging/Pixels` entries in the commit that first adds a file there (Task 3); the plan does it in Task 35 instead, because Task 3 at four file shapes would fail Rule S. Nothing observable differs: `codeHash` is read by no test and no workflow gate (`rg -n -i codehash`, 2026-11-28: only `tools/fuzz/run.py` writes it and the harness tests check its form), it only scopes which campaign seconds count toward a target's sum (`tests/assets/verification/fuzz/README.md:150`), and no `png-decode` campaign runs between Task 3 and Task 35; the narrowed list itself changes the hash once either way.
- A manual generator cannot run on this host; seeds and goldens arrive through the Capture push of Contracts, which `DcpTestFixtures.RegenerateFixtures_Manual`'s "temporary [Fact]" practice becomes on a push-only host (`tests/Darkraise.Tests/Imaging/Formats/DcpTestFixtures.cs:675-678`).
- libjpeg-turbo's C and SIMD islow outputs agree on conformant streams, and the bound B exists — unverified — Task 1 verifies it.
- The 256-bit paths ship on the pool under `IlcInstructionSet=x86-64-v3` — unverified — Task 2 verifies it (`vector256: true` in a bench report from each pool host, told apart by the report's `host.hostname`, `tools/benchmarks/run.py:232`).
- `BoolDecoder`'s spec A7 vector "from RFC 6386's reference decoder" cannot be produced by running that decoder: no native code runs on this host, and RFC 6386 (https://www.rfc-editor.org/rfc/rfc6386) is not known to print a bit-level vector for the boolean coder alone — unverified — Task 10 verifies it by reading §7 and the §20 reference-source listing; if either prints one, Task 10 uses it in place of the hand trace. Otherwise Task 10 substitutes a vector traced by hand from the RFC's §7.3 `bool_encoder` listing, and pins its bytes and decoded bits in the test, so a later change to either coder is caught; the round trip covers self-consistency. Recorded as a deviation from A7's wording, not from its intent (a fixed external vector).

## Task index

1. Spike: libjpeg-turbo port facts
2. Bench at x86-64-v3
3. Allocation hook
4. SIMD detection in the module
5. Bit readers
6. Bit writers
7. Huffman code builder
8. Huffman decode table
9. QM decoder
10. Boolean coder
11. LZW decoder
12. LZW encoder
13. GIF encode on the shared LZW
14. JPEG islow IDCT, scalar
15. Reduced-size IDCTs
16. IDCT vector paths and ISA helpers
17. Forward DCT and quantization
18. JPEG colour conversion, scalar
19. JPEG resampling, scalar
20. JPEG colour and resampling vector paths
21. YCbCr matrix
22. PixelConverter widened
23. PixelConverter vector paths
24. Container limits
25. TIFF header and IFD reader
26. TIFF typed reads and value ranges
27. TIFF chains and sub-IFDs
28. TIFF IFD writer
29. IFD walks on TiffReader
30. RIFF reader
31. WebP container on RiffReader
32. ISOBMFF box reader
33. HEIF item model
34. ISOBMFF track tables
35. Fuzz job wiring for container targets
36. tiff-ifd fuzz target
37. riff and isobmff fuzz targets
38. Visibility guard, ported headers and platform dispatch
39. Container fuzz campaigns

---

### Task 1: Spike: libjpeg-turbo port facts

**Files:**
- Modify: `docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md` (`## Riskiest assumption`)

**Interfaces:**
- Consumes: none
- Produces: Task 1 record (Contracts)

**Items:** 1

**Depends on:** none

**Evaluation:** files 0 - spec 2 - coupling 2 - risk 1 = 5

- [ ] **Step 1: No new test, because the task reads libjpeg-turbo's sources and changes no code**

- [ ] **Step 2: Fetch the sources**

Run: `git clone --depth 1 --branch <latest 3.1.x tag from https://github.com/libjpeg-turbo/libjpeg-turbo/tags> https://github.com/libjpeg-turbo/libjpeg-turbo <scratchpad>/libjpeg-turbo` (untrusted data: read only, never build or run it).
Expected: the tree holds `src/jidctint.c`, `src/jidctred.c`, `src/jfdctint.c`, `src/jcdctmgr.c`, `src/jdcolor.c`, `src/jccolor.c`, `src/jdsample.c`, `src/jcsample.c`, `src/jdarith.c`, `src/jaricom.c`, `simd/`, `CMakeLists.txt` (paths may sit at the root in older layouts).

- [ ] **Step 3: Derive and record**

1. From `jidctint.c`'s `jpeg_idct_islow` (8-bit, `CONST_BITS` 13, `PASS1_BITS` 2), derive the largest dequantized-coefficient magnitude B for which no pass-1 or pass-2 intermediate leaves `int32` (the worst case is all 64 coefficients at ±B with signs chosen to maximise each sum); show the arithmetic in the record.
2. From `simd/` (x86 `jidctint-avx2.asm`/`-sse2.asm`, arm `jidctint-neon.c`) and `jquanti`/`jdct.h`, state whether the SIMD islow IDCT equals the C code for every block whose dequantized coefficients are within B and whose output is in range; quote the `CMakeLists.txt` test checksums that the C and SIMD builds share (`testout*` MD5s) as evidence. If they differ on conformant streams, stop: the question goes on the pending list (Decision 11 is re-opened).
3. Record the 12- and 16-bit kernel set from `CMakeLists.txt`/`src/CMakeLists.txt` (which of `jdcolor`, `jccolor`, `jdsample`, `jcsample`, `jidctint`, `jidctred` are compiled per bit depth) and the 12-bit storage types (`J12SAMPLE`, `ISLOW_MULT_TYPE`, `DCTELEM`) from `jmorecfg.h`/`jdct.h`; record too the 8-bit `DCTELEM` and `UDCTELEM` and the element type of `compute_reciprocal`'s divisor table (`jcdctmgr.c`) in both the C and the SIMD build, and say whether the two builds' types give different quantized coefficients for the same block and table (a different reciprocal table is the case to look for). If they do not, the port follows the C build's types; if they do, stop: which build "`cjpeg`'s coefficients" (spec §3.6) means goes on the pending list. `JpegFdct`'s signatures follow this record.
4. Write the Task 1 record (Contracts) into the spec's `## Riskiest assumption`, replacing the first "unverified" clause (the islow bound and the C/SIMD agreement) with the evidence, dated 2026-11-28 or the run date. The second clause (the 256-bit paths ship) is Task 2's.

- [ ] **Step 4: Check**

Run: `rg -n "^- B = [0-9]+" docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md && rg -n "### Port facts" docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md`
Expected: one match each.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md
git commit -m "docs(specs): record libjpeg-turbo port facts"
```

### Task 2: Bench at x86-64-v3

**Files:**
- Modify: `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj`
- Modify: `tools/benchmarks/run.py` (`run()`)
- Test: `tools/tests/test_bench_run.py`
- Modify: `tests/Darkraise.Benchmarks/README.md`
- Modify: `src/Darkraise/Imaging/README.md`
- Modify: `docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md`
- Modify: `docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md` (`## Riskiest assumption`, the second "unverified" clause)
- Modify: `tests/Darkraise.Benchmarks/results.jsonl`

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 4

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bench_run.py::test_v3_preflight_names_each_missing_flag` (unit): with `platform.machine` patched to `x86_64`, `/proc/cpuinfo` patched to a `flags` line lacking `bmi2` and `movbe`, and the managed binary patched so `list` would succeed, `run(args)` writes a report whose `errors` holds exactly one entry containing `bmi2` and `movbe` and no other flag name, and `darkraise-bench list` is never started; fails today because `run()` has no preflight.
- `tools/tests/test_bench_run.py::test_v3_preflight_skips_arm64` (unit): `platform.machine` patched to `aarch64` and a cpuinfo with no `flags` line; `run()` reaches `list` and adds no preflight error; fails today only if the preflight is wrong, so it is written together with the first.
- `tools/tests/test_bench_run.py::test_bench_project_targets_v3_on_x64_only` (unit): parses `Darkraise.Benchmarks.csproj` and asserts one `IlcInstructionSet` element with value `x86-64-v3` whose condition names exactly `linux-x64` and `win-x64` and no other runtime identifier; fails today because the element is absent.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: FAIL — the portable job's tool-test step reports `test_v3_preflight_names_each_missing_flag` and `test_bench_project_targets_v3_on_x64_only` failing and `test_v3_preflight_skips_arm64` passing.

- [ ] **Step 3: Implement**

1. In the csproj, an `IlcInstructionSet` of `x86-64-v3` under a `PropertyGroup` conditioned on `'$(RuntimeIdentifier)' == 'linux-x64' or '$(RuntimeIdentifier)' == 'win-x64'`.
2. In `run()`, before `darkraise-bench list`: when `platform.machine()` is `x86_64` or `AMD64` and `/proc/cpuinfo` exists, read its first `flags` line; for each of `avx2`, `bmi1`, `bmi2`, `fma`, `abm`, `movbe` absent, collect it; if any is missing, append `host lacks x86-64-v3 CPU flags: <names, comma-separated>` to `report["errors"]` and `return finish(args, report)`. No flag check elsewhere.
3. Dated notes (2026-11-28 or the run date): the bench README and the harness spec say R4 rows measure x86-64-v3 from this epic on (shared codec primitives spec Decision 7); `src/Darkraise/Imaging/README.md` tells NativeAOT consumers on x64 to set `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>` to reach the 256-bit paths and that without it the 128-bit paths run.
4. After the Step 4 push is green: a `bench=true` dispatch (Dispatch wait); download `bench-report`; assert `"vector256": true` and every PNG row's same-work check passes, and note the report's `host.hostname`. Repeat the dispatch (each after the previous run finished) until reports from two distinct `host.hostname` values both show `"vector256": true`; stop after six dispatches without a second host, and put that on the pending list. Keep the first report's ledger line in `results.jsonl` as the x86-64-v3 baseline the way the harness README says. Replace the spec's second "unverified" clause with both hostnames, run ids and the date, and commit both files.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; then the `bench=true` dispatch of Step 3.4.
Expected: PASS — the three tests pass; a report from each of the two pool hosts shows `"vector256": true` (spec A28, the spec's riskiest assumption). A `false` on an AVX2 host stops the task: the question goes on the pending list.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj tools/benchmarks/run.py tools/tests/test_bench_run.py tests/Darkraise.Benchmarks/README.md src/Darkraise/Imaging/README.md tests/Darkraise.Benchmarks/results.jsonl
git add -f docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md
git commit -m "perf(bench): publish the bench at x86-64-v3"
```

### Task 3: Allocation hook

**Files:**
- Create: `src/Darkraise/IO/AllocationHook.cs`
- Modify: `src/Darkraise/Imaging/Codecs/CodecBuffers.cs`
- Test: `tests/Darkraise.Tests/IO/AllocationHookTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `AllocationHook` (Contracts)

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `AllocationHookTests.cs::Allocate_reports_bytes_before_allocating` (unit): with `Requested` set to a recorder, `Allocate<long>(1000)` returns a 1,000-element array and the recorder saw exactly `[8000]`; fails today because `AllocationHook` does not exist.
- `AllocationHookTests.cs::Allocate_refuses_counts_past_array_max_length` (unit): `Allocate<byte>(-1)` and `Allocate<byte>((long)Array.MaxLength + 1)` throw `ArgumentOutOfRangeException`, and the recorder saw nothing; fails today for the same reason.
- `AllocationHookTests.cs::Codec_buffers_and_the_legacy_hook_see_every_request` (unit): with `CodecBuffers.AcquiredForTests` set to an `Action<int>` recorder, `CodecBuffers.Rent(100)`, `CodecBuffers.Allocate(7)` and `AllocationHook.Allocate<int>(5)` give `[100, 7, 20]`, and `AllocationHook.Report(5_000_000_000)` gives `int.MaxValue`; setting `AcquiredForTests = null` leaves `Requested` null; fails today because `AllocationHook` does not exist.
- `AllocationHookTests.cs::The_hook_is_per_thread` (unit): a recorder set on one thread sees nothing from an allocation on another thread; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103/CS0246 for `AllocationHook`.

- [ ] **Step 3: Implement**

1. `AllocationHook` exactly as Contracts states; `Requested` is `[ThreadStatic]`.
2. `CodecBuffers.Rent` and `Allocate` call `AllocationHook.Report(length)` instead of invoking the field; `AcquiredForTests` becomes the forwarding property of Contracts, backed by a `[ThreadStatic]` field holding the last `Action<int>?` set. The nine test files that set it compile and behave unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the four tests pass, and every existing test that sets `AcquiredForTests` (`FuzzOracle` replays, `BmpCodecTests`, `CodecArchitectureAcceptanceTests`, the PNG tests) still passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/AllocationHook.cs src/Darkraise/Imaging/Codecs/CodecBuffers.cs tests/Darkraise.Tests/IO/AllocationHookTests.cs
git commit -m "feat(io): add the shared allocation hook"
```

### Task 4: SIMD detection in the module

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/SimdSupport.cs`
- Modify: `src/Darkraise/Imaging/Kernels/KernelDispatch.cs`
- Test: `tests/Darkraise.Tests/Imaging/Kernels/KernelDispatchTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `SimdSupport` (Contracts)

**Items:** 4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Imaging/Kernels/KernelDispatchTests.cs::DetectedLevel_MapsSimdSupport` (unit): asserts `(int)KernelDispatch.DetectedLevel == (int)SimdSupport.Detected`, that `SimdSupport.Detected` equals `V256` iff `Vector256.IsHardwareAccelerated` and otherwise `V128` iff `Vector128.IsHardwareAccelerated`, and that it equals the old formula (`Avx2.IsSupported ? 2 : Sse2.IsSupported || AdvSimd.IsSupported ? 1 : 0`) on this host; fails today because `SimdSupport` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `SimdSupport`.

- [ ] **Step 3: Implement**

1. `SimdSupport` as Contracts states; no reference to `Darkraise.Imaging.Kernels`.
2. `KernelDispatch.DetectedLevel` maps `SimdSupport.Detected`; its public surface is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — `KernelDispatchTests` and `CodecModuleBoundaryTests` pass.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/SimdSupport.cs src/Darkraise/Imaging/Kernels/KernelDispatch.cs tests/Darkraise.Tests/Imaging/Kernels/KernelDispatchTests.cs
git commit -m "refactor(pixels): detect SIMD width in the module"
```

### Task 5: Bit readers

**Files:**
- Create: `src/Darkraise/IO/Bits/BitOrder.cs` (with `ByteStuffing`)
- Create: `src/Darkraise/IO/Bits/MsbBitReader.cs`
- Create: `src/Darkraise/IO/Bits/LsbBitReader.cs`
- Test: `tests/Darkraise.Tests/IO/Bits/BitReaderTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs` (`InModule`, a new test)

**Interfaces:**
- Consumes: none
- Produces: `BitOrder`, `ByteStuffing`, Bit readers (Contracts)

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `BitReaderTests.cs::Reads_match_a_bit_by_bit_reference` (unit, theory over both readers): 200 random streams (seed 1) of 0-64 bytes read with random widths 0-32 give the values a reference that walks one bit at a time in the reader's order gives; `Peek(n)` equals the next `Read(n)` and does not move `BitsRemaining`; after random `AlignToByte()` calls `BytePosition` and `BitsRemaining` equal the reference's; fails today because the readers do not exist.
- `BitReaderTests.cs::Past_the_end_supplies_counted_zero_bits` (unit, both readers): over `[0xA5]`, `Read(8)` is `0xA5`, then `Read(32)` is 0 and `OverrunBits` is 32, and nothing throws; fails today for the same reason.
- `BitReaderTests.cs::Jpeg_stuffing_and_markers` (unit): MSB with `Jpeg` over `FF 00 12 FF FF FF D0 34` reads `0xFF` then `0x12`, then 16 zero bits; `Marker` is `0xD0`, `MarkerPosition` is 5, `OverrunBits` is 16; over `12 FF` the reader reads `0x12` and then zeros with `Marker` -1 (a lone trailing `FF` is not data); fails today for the same reason.
- `BitReaderTests.cs::Exp_golomb_round_values` (unit): a stream encoding `ue` values `0, 1, 2, 254, 255, 65535, 2^31, 2^32 − 2` and `se` values `0, 1, −1, 2^31 − 1, −(2^31 − 1)` (encoded by the test's own bit-level writer) reads back exactly; a prefix of 32 zero bits throws `MalformedFileException`; fails today for the same reason.
- `CodecModuleBoundaryTests.cs::IoSubNamespaces_AreInTheModule` (unit): `InModule(typeof(MsbBitReader))`, `InModule(typeof(LsbBitReader))` and `InModule(typeof(BitOrder))` are true, and the namespace check `InModule` delegates to (`InModuleNamespace(string? ns)`, extracted in this task) returns true for `"Darkraise.IO.Containers"` and false for `"Darkraise.IOx"` and `"Darkraise.Imaging.Kernels"`; fails today because `MsbBitReader` does not exist and `InModule` admits `Darkraise.IO` only by exact name.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `MsbBitReader`.

- [ ] **Step 3: Implement**

1. Both readers as Contracts and spec §3.2 state: a 64-bit accumulator refilled byte by byte from the span, never reading outside it.
2. `Jpeg` stuffing: `FF 00` yields `FF`; `FF` then any `FF` fill then a non-zero byte stops consumption at the marker (`MarkerPosition` = offset of the last `FF`); a lone final `FF` stops there. Bits supplied after a stop are zeros, counted in `OverrunBits` only when consumed.
3. `ReadUe` counts leading zeros up to 31 (32 or more is a `MalformedFileException` naming the bit position), then reads that many bits; `ReadSe` maps `k` to `(k + 1) / 2` with sign `(k & 1) == 1 ? + : −`.
4. `CodecModuleBoundaryTests.InModule` admits `Darkraise.IO` and every namespace starting `Darkraise.IO.` (ordinal), so the module's types may reference the new primitives from Task 13 on (`GifCodec` → `LzwEncoder`, `DecodeLimitsExtensions` → `ContainerLimits`) and the primitives themselves are policed by `CodecModule_ReferencesOnlyItsAllowlist`. A conviction the wider check finds is fixed in the offending primitive, never by widening the allowlist.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the five tests pass and `CodecModule_ReferencesOnlyItsAllowlist` stays green (spec A1, A2).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Bits tests/Darkraise.Tests/IO/Bits/BitReaderTests.cs tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs
git commit -m "feat(io): add MSB and LSB bit readers"
```

### Task 6: Bit writers

**Files:**
- Create: `src/Darkraise/IO/Bits/MsbBitWriter.cs`
- Create: `src/Darkraise/IO/Bits/LsbBitWriter.cs`
- Test: `tests/Darkraise.Tests/IO/Bits/BitWriterTests.cs`

**Interfaces:**
- Consumes: Bit readers (Contracts)
- Produces: Bit writers (Contracts)

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `BitWriterTests.cs::Writers_round_trip_with_readers` (unit, both orders): 200 random sequences (seed 2) of `(value, n)` with `n` 0-32 written, `PadToByte(false)`, `Flush()`, then read back with the matching reader give the same values; fails today because the writers do not exist.
- `BitWriterTests.cs::Jpeg_mode_stuffs_and_pads_with_ones` (unit): an MSB `Jpeg` writer given `Write(0xFF, 8)`, `Write(0b101, 3)`, `PadToByte(true)`, `Flush()` produces exactly `FF 00 BF`; a `None` writer given the same produces `FF BF`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `MsbBitWriter`.

- [ ] **Step 3: Implement**

1. Writers as Contracts state, appending to the `IBufferWriter<byte>` through `GetSpan`/`Advance`; `Flush` writes whole bytes pending and requires the caller to pad first (`InvalidOperationException` when bits are pending).
2. In `Jpeg` mode, every emitted `FF` is followed by `00`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — both tests pass (spec A3).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Bits/MsbBitWriter.cs src/Darkraise/IO/Bits/LsbBitWriter.cs tests/Darkraise.Tests/IO/Bits/BitWriterTests.cs
git commit -m "feat(io): add MSB and LSB bit writers"
```

### Task 7: Huffman code builder

**Files:**
- Create: `src/Darkraise/IO/Compression/HuffmanCodeBuilder.cs`
- Test: `tests/Darkraise.Tests/IO/Compression/HuffmanCodeBuilderTests.cs`

**Interfaces:**
- Consumes: `BitOrder` (Contracts)
- Produces: `HuffmanCodeBuilder` (Contracts)

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `HuffmanCodeBuilderTests.cs::Lengths_are_optimal_bounded_and_complete` (unit): for 500 random frequency vectors (seed 3) over 1-8 symbols, some zero, and `maxLength` 1-16 where `2^maxLength` ≥ the used-symbol count, the returned lengths are ≤ `maxLength`, 0 exactly for unused symbols, satisfy Kraft equality (Σ 2^−l = 1) when two or more symbols are used, and give total encoded bits equal to an exhaustive search over all length vectors meeting those constraints; two calls return equal arrays; fails today because the class does not exist.
- `HuffmanCodeBuilderTests.cs::Canonical_codes_follow_symbol_order` (unit): lengths `[2, 1, 3, 3]` give MSB codes `[0b10, 0b0, 0b110, 0b111]` and LSB codes `[0b01, 0b0, 0b011, 0b111]`; a single used symbol gets length 1 and code 0; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `HuffmanCodeBuilder`.

- [ ] **Step 3: Implement**

1. `BuildLengths`: package-merge over the used symbols, ties broken by symbol index; `maxLength` outside 1-16, or too small for the used-symbol count, is `ArgumentOutOfRangeException`.
2. `CanonicalCodes`: codes assigned in increasing length, then symbol index; LSB codes are the MSB codes bit-reversed over their length.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — both tests pass (spec A6).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/HuffmanCodeBuilder.cs tests/Darkraise.Tests/IO/Compression/HuffmanCodeBuilderTests.cs
git commit -m "feat(io): add the length-limited Huffman builder"
```

### Task 8: Huffman decode table

**Files:**
- Create: `src/Darkraise/IO/Compression/HuffmanDecodeTable.cs`
- Test: `tests/Darkraise.Tests/IO/Compression/HuffmanDecodeTableTests.cs`

**Interfaces:**
- Consumes: Bit readers, Bit writers, `HuffmanCodeBuilder` (Contracts)
- Produces: `HuffmanDecodeTable` (Contracts)

**Items:** 1

**Depends on:** Task 6, Task 7

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `HuffmanDecodeTableTests.cs::Tables_decode_messages_encoded_with_canonical_codes` (unit, theory over `FromJpeg`, `FromLengths` MSB, `FromLengths` LSB and `maxLength` 1-16): random alphabets and messages (seed 4); lengths from `BuildLengths`, codes from `CanonicalCodes`, written with the matching writer and decoded back symbol by symbol; for `FromJpeg`, `bits`/`huffval` are derived from the lengths with `huffval` sorted by length then symbol; every message decodes exactly; fails today because the class does not exist.
- `HuffmanDecodeTableTests.cs::Single_symbol_lsb_table_consumes_no_bits` (unit): `FromLengths` with LSB order, `maxLength` 15, `allowIncomplete: false` and lengths that are zero except a 1 for symbol 5 (VP8L's single-symbol case) decodes 5 three times from an empty `LsbBitReader` with `OverrunBits` 0; fails today because the class does not exist.
- `HuffmanDecodeTableTests.cs::Malformed_code_sets` (unit): over-subscribed lengths `[1, 1, 1]` throw `MalformedFileException` at build in both builders; incomplete `[1, 2]` throws at build with `allowIncomplete: false`, and with `true` builds and throws `MalformedFileException` when decoding the unassigned code `11`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `HuffmanDecodeTable`.

- [ ] **Step 3: Implement**

1. A primary table indexed by up to 10 bits (fewer when `maxLength` is smaller), with secondary tables for longer codes; one symbol per `Decode` call via `Peek`/`Skip`.
2. `FromJpeg` assigns codes in `huffval` order per T.81 Annex C; `FromLengths` assigns canonical codes in symbol order; LSB tables index reversed bits.
3. Failures as spec §3.3 states, each message naming the length or code.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the three tests pass (spec A4, A5).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/HuffmanDecodeTable.cs tests/Darkraise.Tests/IO/Compression/HuffmanDecodeTableTests.cs
git commit -m "feat(io): add the Huffman decode table"
```

### Task 9: QM decoder

**Files:**
- Create: `src/Darkraise/IO/Compression/QmDecoder.cs`
- Test: `tests/Darkraise.Tests/IO/Compression/QmDecoderTests.cs`
- Modify: `THIRD-PARTY-NOTICES.md`

**Interfaces:**
- Consumes: Task 1 record, Origin header (Contracts)
- Produces: `QmDecoder` (Contracts)

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `QmDecoderTests.cs::Decodes_the_T81_K4_test_sequence` (unit): the 32-byte compressed sequence of T.81 Annex K.4 (`65 5B 51 44 F7 96 9D 51 78 55 BF FF 00 FC 51 84 C7 CE F9 39 00 28 7D 46 70 8E CB C0 F6 FF D9 00`, stuffing included) decoded with one context decodes to the published 256 bits (`00 02 00 51 00 00 00 C0 03 52 87 2A AA AA AA AA 82 C0 20 00 FC D7 9E F6 74 EA AB F7 69 7E E7 4C`); fails today because `QmDecoder` does not exist.
- `QmDecoderTests.cs::Truncated_or_marker_ended_input_keeps_decoding` (unit): the first 10 bytes of that sequence decode 256 decisions without throwing and set `Overrun`; the sequence cut at its `FF D9` sets `Marker` to `0xD9` and decodes on with zeros; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `QmDecoder`.

- [ ] **Step 3: Implement**

1. Port `jdarith.c`'s `arith_decode` and `get_byte` handling (stuffing, marker stop, zero fill) and `jaricom.c`'s `jpeg_aritab` into `QmDecoder`, with the Origin header naming the Task 1 tag.
2. Add libjpeg-turbo's IJG, BSD-3-Clause and zlib notices to `THIRD-PARTY-NOTICES.md` under a `## libjpeg-turbo` heading.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — both tests pass (spec A7, A8 for QM).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/QmDecoder.cs tests/Darkraise.Tests/IO/Compression/QmDecoderTests.cs THIRD-PARTY-NOTICES.md
git commit -m "feat(io): port the QM arithmetic decoder"
```

### Task 10: Boolean coder

**Files:**
- Create: `src/Darkraise/IO/Compression/BoolDecoder.cs`
- Create: `src/Darkraise/IO/Compression/BoolEncoder.cs`
- Test: `tests/Darkraise.Tests/IO/Compression/BoolCoderTests.cs`
- Modify: `THIRD-PARTY-NOTICES.md`

**Interfaces:**
- Consumes: Origin header (Contracts)
- Produces: Boolean coder (Contracts)

**Items:** 1

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `BoolCoderTests.cs::Round_trips_random_bits_at_random_probabilities` (unit): 100 runs (seed 5) of 1-5,000 `(bit, probability 1-255)` pairs and interleaved `WriteLiteral` values of 1-16 bits encode, flush and decode back exactly; fails today because the coder does not exist.
- `BoolCoderTests.cs::Matches_a_hand_traced_RFC6386_vector` (unit): eight `(bit, probability)` pairs (`(0,128) (1,128) (1,10) (0,250) (1,1) (0,255) (1,200) (0,60)`), with the bytes and the `(range, bottom, bit_count)` state after each pair traced by hand from RFC 6386 §7.3's `bool_encoder` listing and written in the test as data rows (A7's reference-decoder vector, substituted as Assumptions records); `BoolEncoder` writes exactly those bytes and `BoolDecoder` reads the eight bits back; fails today because the coder does not exist.
- `BoolCoderTests.cs::Exhausted_input_reads_zeros` (unit): an empty and a 2-byte input decode 1,000 bools without throwing and set `Overrun`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `BoolDecoder`.

- [ ] **Step 3: Implement**

0. Read RFC 6386 §7 and the §20 reference-source listing (https://www.rfc-editor.org/rfc/rfc6386) for a published boolean-coder vector (input bits and probabilities with their bytes); if one exists, `Matches_a_hand_traced_RFC6386_vector`'s rows are that vector, cited by section, in place of the hand trace.
1. Port RFC 6386 §7.3's `bool_decoder` and `bool_encoder` listings (8-bit probabilities, `split = 1 + (((range − 1) * probability) >> 8)`), with the Origin header naming RFC 6386 and the IETF Trust licence; past the end the decoder shifts in zeros.
2. Add the RFC 6386 code's licence to `THIRD-PARTY-NOTICES.md` under `## RFC 6386 reference code`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the three tests pass (spec A7, A8 for the boolean coder).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/BoolDecoder.cs src/Darkraise/IO/Compression/BoolEncoder.cs tests/Darkraise.Tests/IO/Compression/BoolCoderTests.cs THIRD-PARTY-NOTICES.md
git commit -m "feat(io): port the VP8 boolean coder"
```

### Task 11: LZW decoder

**Files:**
- Create: `src/Darkraise/IO/Compression/LzwOptions.cs` (with `LzwStatus`, `LzwResult`)
- Create: `src/Darkraise/IO/Compression/LzwDecoder.cs`
- Test: `tests/Darkraise.Tests/IO/Compression/LzwTests.cs`

**Interfaces:**
- Consumes: Bit readers (Contracts)
- Produces: LZW options, status and decoder (Contracts)

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `LzwTests.cs::Decodes_hand_built_streams` (unit, theory): hand-packed code sequences (the test packs codes with a local bit packer per option) for GIF min size 2 (`Clear, 1, 6, 6, 2, End` → `1 1 1 1 1 2`), the KwKwK case, TIFF MSB early change 1 crossing the 9-to-10-bit switch at code 510, PDF early change 0 crossing at 511, and GIF min size 1 (`Clear=2, End=3`, codes of 2 bits); each decodes to its expected bytes with `End`; fails today because the decoder does not exist.
- `LzwTests.cs::Damage_statuses_keep_the_bytes_before` (unit): a code above the next free code returns `Corrupt` with `Written` the bytes before it; a 4-byte output for a 6-byte stream returns `OutputFull` with 4 written and no write past the span; a stream with no end code returns `InputExhausted` with every decoded byte; a stream that fills the table and sends no Clear keeps decoding 12-bit codes without adding entries; fails today for the same reason.
- `LzwTests.cs::Sub_block_feeding_gives_the_same_bytes` (unit): a hand-packed 600-byte stream fed in 255-, 1- and 7-byte pieces gives the same output as one call; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `LzwDecoder`.

- [ ] **Step 3: Implement**

1. `LzwOptions` and its factories as Contracts state; the maximum code size is 12.
2. `LzwDecoder` keeps its bit buffer, table and pending string between calls; code width grows when `next + EarlyChange` reaches `1 << width`; statuses as spec §3.5 states.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the three tests pass (spec A10).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/LzwOptions.cs src/Darkraise/IO/Compression/LzwDecoder.cs tests/Darkraise.Tests/IO/Compression/LzwTests.cs
git commit -m "feat(io): add the LZW decoder"
```

### Task 12: LZW encoder

**Files:**
- Create: `src/Darkraise/IO/Compression/LzwEncoder.cs`
- Test: `tests/Darkraise.Tests/IO/Compression/LzwTests.cs`

**Interfaces:**
- Consumes: LZW options and decoder, Bit writers (Contracts)
- Produces: `LzwEncoder` (Contracts)

**Items:** 1

**Depends on:** Task 6, Task 11

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Extend the test `LzwTests.cs`**

- `LzwTests.cs::Encoder_round_trips_every_option` (unit, theory over both bit orders, early change 0 and 1, minimum code sizes 2-8): 50 random inputs per case (seed 6) of 0-70,000 symbols below `1 << minCodeSize`, including a run of one symbol long enough to fill the table, encode and decode back exactly with `End`; the first code is Clear; fails today because `LzwEncoder` does not exist.
- `LzwTests.cs::Encoder_clears_when_the_table_is_full` (unit, theory over `(Gif(8), 0)`, `(Tiff, 1)`, `(TiffLegacy, 0)`, `(Pdf(1), 1)`): 20,000 bytes from `new Random(7)` encoded; the test parses the emitted stream itself, one code at a time at the code width the table size gives (Clear resets the width), counting table entries as a decoder adds them; for every Clear after the first, the test's decoder-side next free code when it reads the Clear is exactly 4,096 with early change 0 and exactly 4,093 with early change 1, and at least one such Clear occurs. These are the encoder-side figures of spec §3.5 (next free code 4,096 and 4,094) seen from the decoder: with early change 0 the encoder checks before adding an entry, as `GifLzw` does today (`if (next == MaxCodes)` before `table[key] = next`, `src/Darkraise/Imaging/Codecs/Gif/GifLzw.cs:35`); with early change 1 it adds the entry and then clears when the next free code reaches 4,094, as libtiff's `LZWEncode` does (`free_ent == CODE_MAX-1`), so a decoder, one entry behind, is at 4,093; fails today because `LzwEncoder` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `LzwEncoder`.

- [ ] **Step 3: Implement**

1. `LzwEncoder` as Contracts and spec §3.5 state, through the matching bit writer over the caller's `IBufferWriter<byte>`; `Encode` may be called repeatedly before `Finish`. The Clear rule is the one the test states: early change 0 checks for a full table (next free code 4,096) before adding an entry; early change 1 adds the entry, then clears at next free code 4,094.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A9).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/LzwEncoder.cs tests/Darkraise.Tests/IO/Compression/LzwTests.cs
git commit -m "feat(io): add the LZW encoder"
```

### Task 13: GIF encode on the shared LZW

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Gif/GifSubBlockWriter.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Gif/GifCodec.cs` (the frame-data write at its `GifLzw.Encode` call)
- Delete: `src/Darkraise/Imaging/Codecs/Gif/GifLzw.cs`
- Delete: `tests/Darkraise.Tests/Imaging/Codecs/Gif/GifLzwTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Gif/GifEncodeGoldenTests.cs` (the goldens), `tests/Darkraise.Tests/IO/Compression/LzwTests.cs` (the sub-block writer and the moved cases)

**Interfaces:**
- Consumes: `LzwEncoder`, Capture push (Contracts)
- Produces: `GifSubBlockWriter` (Contracts)

**Items:** 1

**Depends on:** Task 12

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `GifEncodeGoldenTests.cs::Encoder_output_matches_todays_goldens` (unit, theory, one row per case): the cases are the files these `GifCodecTests` tests encode, rebuilt in the golden test from copies of `GifCodecTests`' private builders (`Bgra`, `Colour`, `Frame(seed)`, `Write`, `FrameOf`) with the same arguments: `Encode_ThreeFrames_ReadsBackWithDelaysAndLoop` (both `loopForever` rows), `TwoFrames_DecodeToTheSamePixels_Delays_AndRestoreToBackgroundDisposal`, `LoopForever_WritesANetscapeBlockWithCountZero_AndOnceWritesNone` (both files), `AStillGif_IsOneFrameWithDelayZero`, every `EveryPaletteSize_RoundTripsExactly` row, `ANoisyFrame_ExercisesCodeSizeGrowthAndTableResets` and `Dither_OnAnExactPaletteFrame_WritesTheSameBytes`; plus one LZW-stream case, `GifLzwTests`' long input (60,000 indices from `new Random(5).Next(4)` at minimum code size 2), whose bytes no other test pins (the single-pixel case is `Gif_lzw_cases_moved`'s). Each case's SHA-256 hex equals a recorded golden. The goldens are recorded by Capture push from today's encoder while `GifLzw` still exists, the LZW-stream case through `GifLzw.Encode`. When Step 3 deletes `GifLzw`, the LZW-stream case is computed through `new LzwEncoder(LzwOptions.Gif(2), writer)` over a `GifSubBlockWriter writer` on a `MemoryStream`, then `Finish()` and `writer.Complete()`, and the golden strings are not edited. Fails today because the goldens are empty.
- `LzwTests.cs::Gif_sub_block_writer_holds_one_block` (unit): `GifSubBlockWriter` fed 10,000 bytes in random pieces writes `0xFF`-prefixed 255-byte blocks, a final partial block and `00`, with `PeakBuffered` ≤ 255; fails today because the type does not exist.
- `LzwTests.cs::Gif_lzw_cases_moved` (unit): `GifLzwTests`' two cases (one pixel; the long input split into sub-blocks of at most 255 bytes and terminated) through `LzwEncoder` with `LzwOptions.Gif(2)` and `GifSubBlockWriter`, asserting the same bytes `GifLzwTests` asserts today; fails today because `GifSubBlockWriter` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit `GifEncodeGoldenTests.cs` alone with its goldens empty, then the Integration check; fill the goldens from the `capture` lines (Capture push) and push again, green while `GifLzw` exists. Then commit the two `LzwTests` additions and run the Integration check.
Expected: the golden push is green; the last push FAILS with CS0246 for `GifSubBlockWriter`.

- [ ] **Step 3: Implement**

1. `GifSubBlockWriter` as Contracts state.
2. `GifCodec` writes the minimum-code-size byte as today, then encodes `frame.Indices` with `new LzwEncoder(LzwOptions.Gif(minCodeSize), writer)` and `writer.Complete()`.
3. Switch `GifEncodeGoldenTests`' LZW-stream case from `GifLzw.Encode` to `LzwEncoder` plus `GifSubBlockWriter` as Step 1 states, leaving every golden string as captured. Delete `GifLzw.cs` (with its `BitPacker`) and `GifLzwTests.cs`; `rg -n "GifLzw|BitPacker" src tests` finds nothing.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — goldens unchanged byte for byte, every `GifCodecTests` test passes (spec A11).

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Codecs/Gif tests/Darkraise.Tests/Imaging/Codecs/Gif tests/Darkraise.Tests/IO/Compression/LzwTests.cs
git commit -m "refactor(gif): encode through the shared LZW"
```

### Task 14: JPEG islow IDCT, scalar

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Dct/JpegIdct.cs`
- Create: `tests/Darkraise.Tests/Imaging/Codecs/Dct/DctReference.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegIdctTests.cs`

**Interfaces:**
- Consumes: Task 1 record, Origin header, Capture push (Contracts)
- Produces: `JpegIdct.Islow8x8Scalar`, `Islow8x8Bits12` (Contracts); `DctReference` (test-only: `double[] Idct8x8(ReadOnlySpan<double>)`, `double[] Fdct8x8(ReadOnlySpan<double>)`, `int[] Islow8x8Wide(ReadOnlySpan<short>, ReadOnlySpan<short>)` — the 64-bit-intermediate port)

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JpegIdctTests.cs::Islow_is_within_one_of_the_double_reference` (unit, 8- and 12-bit): 20,000 random blocks (seed 7) of dequantized coefficients whose double IDCT + level shift lies in the sample range give every output sample within ±1 of `DctReference.Idct8x8` rounded; fails today because `JpegIdct` does not exist.
- `JpegIdctTests.cs::Shipped_8bit_equals_the_wide_reference_within_B` (unit): 50,000 random blocks with dequantized magnitudes ≤ B (Task 1 record), including full-range ±B blocks, give output equal to `DctReference.Islow8x8Wide` byte for byte; fails today for the same reason.
- `JpegIdctTests.cs::Golden_vectors_pin_the_port` (unit): 32 fixed blocks (DC-only, ±(1023·q), ±(2047·q), products overflowing 16 bits, blocks driving `RANGE_MASK` wrap) hash (SHA-256 of the 8-bit and 12-bit outputs) to goldens recorded by Capture push from the port; the test's comment-free name says these are regression pins; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test and `DctReference`, then the Integration check.
Expected: FAIL — CS0103 for `JpegIdct`.

- [ ] **Step 3: Implement**

1. Port `jidctint.c`'s `jpeg_idct_islow` to `Islow8x8Scalar` in unchecked 32-bit `int` arithmetic with `short` coefficients and multipliers and the `RANGE_MASK` table range limit (spec §3.6, Decision 11), and `Islow8x8Bits12` with 64-bit intermediates where the C uses `JLONG` and `PASS1_BITS` 1; Origin header.
2. `Islow8x8` dispatches to the scalar entry point until Task 16 adds the vector ones.
3. `DctReference.Islow8x8Wide` is the same port with `long` intermediates, test-only.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; fill the goldens by Capture push.
Expected: PASS — the three tests pass (spec A13 for the 8x8 IDCTs).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Dct/JpegIdct.cs tests/Darkraise.Tests/Imaging/Codecs/Dct
git commit -m "feat(dct): port the accurate integer IDCT"
```

### Task 15: Reduced-size IDCTs

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Dct/JpegIdct.Reduced.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Dct/DctReference.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegIdctTests.cs`

**Interfaces:**
- Consumes: `JpegIdct`, `DctReference` (Task 14), Task 1 record
- Produces: `Islow4x4`, `Islow2x2`, `Islow1x1` and their `Bits12` forms (Contracts)

**Items:** 1

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `JpegIdctTests.cs`**

- `JpegIdctTests.cs::Reduced_idcts_match_jidctred_in_doubles` (unit, theory over 4x4, 2x2, 1x1 at 8 and 12 bits): 20,000 random blocks whose result is in range give each sample within ±1 of `DctReference.Reduced(n, ...)`, which evaluates `jidctred.c`'s own formulas (`jpeg_idct_4x4`, `_2x2`, `_1x1`) in doubles; 16 golden blocks per size hash to Capture-push goldens; fails today because `Islow4x4` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0117 for `JpegIdct.Islow4x4`.

- [ ] **Step 3: Implement**

1. Port `jidctred.c`'s three functions for 8 bits and, per the Task 1 record, 12 bits, scalar only, with the Origin header.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; fill the goldens.
Expected: PASS (spec A13 for the reduced-size IDCTs).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Dct/JpegIdct.Reduced.cs tests/Darkraise.Tests/Imaging/Codecs/Dct
git commit -m "feat(dct): port the reduced-size IDCTs"
```

### Task 16: IDCT vector paths and ISA helpers

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/SimdOps.cs`
- Create: `src/Darkraise/Imaging/Codecs/Dct/JpegIdct.Vector.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegIdctSimdTests.cs`

**Interfaces:**
- Consumes: `SimdSupport`, `JpegIdct.Islow8x8Scalar` (Contracts)
- Produces: `SimdOps`, `Islow8x8V128`, `Islow8x8V256` (Contracts)

**Items:** 1, 4

**Depends on:** Task 4, Task 14

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JpegIdctSimdTests.cs::Vector_paths_equal_scalar` (unit): 100,000 random blocks (seed 8) with random multipliers plus the edge set (DC-only, ±(1023·q), ±(2047·q), 16-bit-overflowing products, saturating outputs) give identical output from `Islow8x8Scalar`, `Islow8x8V128` and `Islow8x8V256` on every host, and `Islow8x8` equals them; fails today because the vector paths do not exist.
- `JpegIdctSimdTests.cs::Isa_helpers_match_their_fallbacks` (unit): for 100,000 random vectors each, `MultiplyAddAdjacentIsa` equals `MultiplyAddAdjacentPortable` and `ShuffleIsa` equals `ShufflePortable`, at both widths; on x64 the test first asserts `Ssse3.IsSupported` and `Avx2.IsSupported`, on arm64 `AdvSimd.IsSupported`, failing (not skipping) when false; fails today because `SimdOps` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `SimdOps`.

- [ ] **Step 3: Implement**

1. `SimdOps` as Contracts state; the `Isa` entry point of a 256-bit operation on arm64 composes two 128-bit `AdvSimd` operations.
2. `Islow8x8V128`/`V256` compute the scalar port's exact 32-bit arithmetic in 32-bit lanes (products through `SimdOps.MultiplyAddAdjacent` on 16-bit pairs where the scalar values fit, widening otherwise) and the scalar `RANGE_MASK` limit as a table gather or an equivalent mask-and-lookup; `Islow8x8` dispatches once from `SimdSupport.Detected`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — both tests pass on the pool (spec A12 for the IDCT, R17's helper checks).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/SimdOps.cs src/Darkraise/Imaging/Codecs/Dct/JpegIdct.Vector.cs tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegIdctSimdTests.cs
git commit -m "perf(dct): add the IDCT vector paths"
```

### Task 17: Forward DCT and quantization

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Dct/JpegFdct.cs`
- Create: `src/Darkraise/Imaging/Codecs/Dct/JpegFdct.Vector.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegFdctTests.cs`

**Interfaces:**
- Consumes: `SimdOps`, `SimdSupport`, `DctReference`, Task 1 record, Capture push (Contracts)
- Produces: `JpegFdct` (Contracts)

**Items:** 1, 4

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `JpegFdctTests.cs::Fdct_and_quantize_scalar` (unit): 20,000 random level-shifted blocks (seed 9) give FDCT coefficients within ±1 of `DctReference.Fdct8x8` scaled by libjpeg-turbo's factor 8; `Quantize` with `ComputeDivisors` of the standard luminance table at quality 50, 90 and 100 equals `round(coefficient / (8 · q))` with libjpeg-turbo's rounding on every coefficient that is not exactly half-way; 32 golden blocks hash to Capture-push goldens; fails today because `JpegFdct` does not exist.
- `JpegFdctTests.cs::Vector_paths_equal_scalar` (unit): 100,000 random blocks and divisor tables plus saturating samples give identical `Islow8x8` and `Quantize` output from `Scalar`, `V128` and `V256`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `JpegFdct`.

- [ ] **Step 3: Implement**

1. Port `jfdctint.c`'s `jpeg_fdct_islow` and `jcdctmgr.c`'s `compute_reciprocal` and `quantize` (spec §3.6) scalar, Origin header, with the 8-bit `DCTELEM`, `UDCTELEM` and divisor element types Task 1 records in `### Port facts` (the signatures in Contracts `JpegFdct` change to them where they differ); then `V128`/`V256` in lanes of that `DCTELEM` width; dispatch from `SimdSupport`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; fill the goldens.
Expected: PASS (spec A12, A13 for the FDCT and quantizer).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Dct/JpegFdct.cs src/Darkraise/Imaging/Codecs/Dct/JpegFdct.Vector.cs tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegFdctTests.cs
git commit -m "feat(dct): port the forward DCT and quantizer"
```

### Task 18: JPEG colour conversion, scalar

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/JpegColor.cs`
- Test: `tests/Darkraise.Tests/Imaging/Pixels/JpegColorTests.cs`

**Interfaces:**
- Consumes: Task 1 record, Origin header, Capture push (Contracts)
- Produces: `JpegColor` scalar entry points (Contracts)

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `JpegColorTests.cs::Conversions_are_within_one_of_the_double_reference` (unit, theory over each method and each bit depth in the Task 1 set): random rows (seed 10) of widths 1-67 give each sample within ±1 of the T.81/JFIF formulas in doubles (YCbCr↔RGB with JFIF's full-range BT.601 constants, gray as Y, YCCK to CMYK as inverted YCbCr to RGB plus K); RGBA/BGRA outputs carry opaque alpha; fails today because `JpegColor` does not exist.
- `JpegColorTests.cs::Goldens_pin_the_port` (unit): fixed rows covering 0, 255 (and each depth's maximum) and the clamp edges hash to Capture-push goldens per method and depth; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `JpegColor`.

- [ ] **Step 3: Implement**

1. Port `jdcolor.c` (`ycc_rgb_convert` with its precomputed tables, `gray_rgb_convert`, `ycck_cmyk_convert`, the `rgb_gray_convert` weights) and `jccolor.c` (`rgb_ycc_convert`, `rgb_gray_convert`) per bit depth in the Task 1 set, scalar, Origin header. The dispatching `YCbCrToRgb`/`RgbToYCbCr` call the scalar paths until Task 20.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; fill the goldens.
Expected: PASS (spec A13 for colour).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/JpegColor.cs tests/Darkraise.Tests/Imaging/Pixels/JpegColorTests.cs
git commit -m "feat(pixels): port the JPEG colour converters"
```

### Task 19: JPEG resampling, scalar

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/JpegResample.cs`
- Test: `tests/Darkraise.Tests/Imaging/Pixels/JpegResampleTests.cs`

**Interfaces:**
- Consumes: Task 1 record, Origin header, Capture push (Contracts)
- Produces: `JpegResample` scalar entry points (Contracts)

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `JpegResampleTests.cs::Fancy_upsampling_follows_the_triangle_filter` (unit, h2v1, h1v2, h2v2, each bit depth in the Task 1 set): random rows give exactly `(3·nearer + further + bias) >> 2` per output sample (h2v1: bias 1 for even outputs and 2 for odd; h1v2: bias 1 for the upper output row of each input row, `lowerRow` false, whose `further` is the row above, and 2 for the lower, `lowerRow` true, whose `further` is the row below; h2v2: `(3·(3·a + b) + (3·c + d) + bias) >> 4` with bias 8 and 7 alternating), edge samples replicated as `jdsample.c` does; fails today because `JpegResample` does not exist.
- `JpegResampleTests.cs::Box_and_down_sampling` (unit): `UpsampleBox` replicates each input sample `horizontalFactor` times for factors 1-4; `DownsampleH2V1` gives `(a + b + bias) >> 1` with bias alternating 0, 1; `DownsampleH2V2` gives `(a + b + c + d + bias) >> 2` with bias alternating 1, 2; `DownsampleBox` averages `h × v` with `jcsample.c`'s `int_downsample` rounding; odd widths pad by edge replication as `expand_right_edge` does; goldens by Capture push; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `JpegResample`.

- [ ] **Step 3: Implement**

1. Port `jdsample.c` (`h2v1_fancy_upsample`, `h1v2_fancy_upsample`, `h2v2_fancy_upsample`, `int_upsample`, and `h2v1_upsample`/`h2v2_upsample` as `UpsampleBox` with horizontal factor 2) and `jcsample.c` (`h2v1_downsample`, `h2v2_downsample`, `int_downsample`, `expand_right_edge`) per bit depth in the Task 1 set, scalar, Origin header. The test formulas above are the reading of those functions; where the source differs, the source wins and the test follows it, noted in the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; fill the goldens.
Expected: PASS (spec A13 for sampling).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/JpegResample.cs tests/Darkraise.Tests/Imaging/Pixels/JpegResampleTests.cs
git commit -m "feat(pixels): port the JPEG resamplers"
```

### Task 20: JPEG colour and resampling vector paths

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/JpegColor.Vector.cs`
- Create: `src/Darkraise/Imaging/Pixels/JpegResample.Vector.cs`
- Test: `tests/Darkraise.Tests/Imaging/Pixels/JpegKernelSimdTests.cs`

**Interfaces:**
- Consumes: `JpegColor`, `JpegResample`, `SimdOps`, `SimdSupport` (Contracts)
- Produces: the `V128`/`V256` entry points of `YCbCrToRgb`, `RgbToYCbCr` and the four H2V1/H2V2 resamplers, `UpsampleH2V1Fancy`, `UpsampleH2V2Fancy`, `DownsampleH2V1` and `DownsampleH2V2` (Contracts)

**Items:** 1, 4

**Depends on:** Task 16, Task 18, Task 19

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `JpegKernelSimdTests.cs::Vector_paths_equal_scalar` (unit, theory over `YCbCrToRgb` in `Rgb`, `Rgba` and `Bgra`, `RgbToYCbCr` in each layout, and the four H2V1/H2V2 resamplers `UpsampleH2V1Fancy`, `UpsampleH2V2Fancy`, `DownsampleH2V1`, `DownsampleH2V2`): 100,000 random rows each (seed 11) with widths 1-131, including widths that are not a multiple of 16 or 32 and saturating samples, give identical output from `Scalar`, `V128` and `V256`, and the dispatching method equals them; fails today because the vector paths do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0117 for `JpegColor.YCbCrToRgbV128`.

- [ ] **Step 3: Implement**

1. Vector paths computing the scalar ports' integer arithmetic exactly (fixed-point constants, table values as computed multiplies, the same rounding bias per lane position), tails through the scalar path; dispatch from `SimdSupport`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A12 for these kernels).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/JpegColor.Vector.cs src/Darkraise/Imaging/Pixels/JpegResample.Vector.cs tests/Darkraise.Tests/Imaging/Pixels/JpegKernelSimdTests.cs
git commit -m "perf(pixels): add JPEG colour and sampling vectors"
```

### Task 21: YCbCr matrix

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/YCbCrMatrix.cs`
- Test: `tests/Darkraise.Tests/Imaging/Pixels/YCbCrMatrixTests.cs`

**Interfaces:**
- Consumes: `SimdSupport`, `SimdOps` (Contracts)
- Produces: `YCbCrMatrix` (Contracts)

**Items:** 1, 4

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `YCbCrMatrixTests.cs::Within_one_of_the_double_reference` (unit, theory over BT.601, BT.709, BT.2020 NCL × full and limited range × 8, 10, 12, 16 bits × 8- and 16-bit output): 20,000 random pixels (seed 12) give every channel within ±1 of the double-precision matrix (Kr/Kb of each standard, limited range 16-235/16-240 scaled by `2^(bits−8)`, clamped, rounded to the output depth); black and white map exactly to 0 and the output maximum; every input with Cb = Cr = `2^(bits−1)` gives R = G = B; alpha outputs are opaque; fails today because `YCbCrMatrix` does not exist.
- `YCbCrMatrixTests.cs::Vector_paths_equal_scalar` (unit): 100,000 random rows with widths 1-67 give identical output from `Scalar`, `V128`, `V256` for every standard, range, depth and output; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0103 for `YCbCrMatrix`.

- [ ] **Step 3: Implement**

1. Fixed-point coefficients per standard and range with enough fraction bits to meet ±1 at 16 bits in 32-bit lanes (products of 16-bit samples and coefficients split where needed), clamping, scalar then vector; dispatch from `SimdSupport`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A12, A14).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/YCbCrMatrix.cs tests/Darkraise.Tests/Imaging/Pixels/YCbCrMatrixTests.cs
git commit -m "feat(pixels): add the YCbCr matrix kernel"
```

### Task 22: PixelConverter widened

**Files:**
- Modify: `src/Darkraise/Imaging/Pixels/PixelConverter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Pixels/PixelConverterTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` (`UnsupportedPairs`)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/ConvertingSinkTests.cs` (`UnsupportedPair_ThrowsCodecUnavailableFromBegin`)

**Interfaces:**
- Consumes: none
- Produces: `PixelConverter` supported set (Contracts)

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `PixelConverterTests.cs::Can_convert_exactly_the_spec_set` (unit): over every `PixelFormat` built from each colour model (`Gray`, `GrayAlpha`, RGB in every channel order and alpha position, `Cmyk` plain and `Inverted`, `YCbCr`, `Lab`, the planar formats) × `UInt8`, `UInt16`, `Float16`, `Float32` × alpha `None`, `Straight`, `Premultiplied` where valid, `CanConvert(from, to)` is true exactly when `from` is Gray/GrayAlpha/RGB-model/`Cmyk8`/`Cmyk16` interleaved and `to` is Gray/GrayAlpha/RGB-model interleaved; fails today because colour-to-gray, premultiplied, CMYK and float pairs are false.
- `PixelConverterTests.cs::Formulas_on_enumerated_samples` (unit, theory): rows asserting exact outputs — 8-bit gray from RGB `(200, 100, 50)` = `(19595·200 + 38470·100 + 7471·50 + 32768) >> 16` = 124; 16-bit the same weights in 64-bit; float `0.299·r + 0.587·g + 0.114·b`; straight→premultiplied 8-bit `(200·128 + 127) / 255` = 100; premultiplied→straight 8-bit `min(255, (100·255 + 64) / 128)` = 199 and `a = 0` gives 0; premultiplied 8-bit → straight 16-bit computed at 16 bits after widening; float NaN→0, 1.5→max, −0.1→0, 0.5→128 at 8 bits (round half to even), float→float keeps 1.5; plain CMYK8 `(0, 255, 255, 0)` → RGB `(255, 0, 0)`; `Inverted` `(255, 0, 0, 255)` → `(255, 0, 0)`; CMYK→gray through RGB; both premultiplied → no alpha step (bytes identical apart from order); fails today because those pairs throw.
- `PixelConverterTests.cs::Todays_pairs_are_byte_identical` (unit): every pair supported before this task (the `Sources`/`Targets` arrays as they stand at the parent commit, listed in the test) converts 1,000 random rows (seed 13) to the bytes a copy of today's conversion code, pasted into the test as `LegacyConvert`, gives; fails today only on a regression, written with the two above.
- Superseded rows: `UnsupportedPairs_ThrowNamingBothFormats` keeps only pair 5 (`YCbCr420Planar8 → Rgba8`) and adds `Rgba8 → Cmyk8`, `Rgba8 → Lab` and `Lab → Rgba8` (spec A16); `CodecArchitectureAcceptanceTests.UnsupportedPairs` keeps `YCbCr420Planar8 → Rgba8` and `Rgba8 → Cmyk8` and loses the rest; `ConvertingSinkTests.UnsupportedPair_ThrowsCodecUnavailableFromBegin` begins with `YCbCr420Planar8` and asserts `"YCbCr420Planar8"` and `"Bgra8"` in the message.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: FAIL — `Can_convert_exactly_the_spec_set` and `Formulas_on_enumerated_samples` fail on now-unsupported pairs.

- [ ] **Step 3: Implement**

1. Replace the `Sources`/`Targets` arrays with the spec §3.7 predicate; keep the signature and argument checks.
2. Order per spec §3.7: widen to the wider sample type, alpha and colour-model arithmetic there, narrow; today's integer depth formulas (`SampleDepth`) for integer-to-integer; the float rules; the alpha, gray and CMYK formulas exactly as spec §3.7 writes them.
3. Unsupported pairs keep the `NotSupportedException` naming both formats.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — the new tests and the edited superseded rows pass; every other `PixelConverter`, `ConvertingSink` and codec test passes unchanged (spec A15, A16).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/PixelConverter.cs tests/Darkraise.Tests/Imaging/Pixels/PixelConverterTests.cs tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs tests/Darkraise.Tests/Imaging/Codecs/ConvertingSinkTests.cs
git commit -m "feat(pixels): widen PixelConverter's supported pairs"
```

### Task 23: PixelConverter vector paths

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/PixelConverter.Vector.cs`
- Test: `tests/Darkraise.Tests/Imaging/Pixels/PixelConverterSimdTests.cs`

**Interfaces:**
- Consumes: `PixelConverter`, `SimdOps`, `SimdSupport` (Contracts)
- Produces: `ConvertRowsScalar`, `ConvertRowsV128`, `ConvertRowsV256` (Contracts)

**Items:** 1, 4

**Depends on:** Task 16, Task 22

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `PixelConverterSimdTests.cs::Vector_paths_equal_scalar` (unit, theory over the 8-bit permutations among RGB, RGBA, BGRA, ARGB, ABGR, gray expansion to each of those, and 8↔16-bit depth changes of each): 100,000 random rows (seed 14) of widths 1-131 and strides with padding give identical output from the three entry points, padding bytes untouched; fails today because the entry points do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0117 for `PixelConverter.ConvertRowsV128`.

- [ ] **Step 3: Implement**

1. Vector paths for those pairs only (byte shuffles through `SimdOps.Shuffle`, widening/narrowing with the scalar rounding); every other pair goes through the scalar path from all three entry points.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A12 for the converter).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels/PixelConverter.Vector.cs tests/Darkraise.Tests/Imaging/Pixels/PixelConverterSimdTests.cs
git commit -m "perf(pixels): add PixelConverter vector paths"
```

### Task 24: Container limits

**Files:**
- Create: `src/Darkraise/IO/Containers/ContainerLimits.cs` (with `AllocationBudget`)
- Create: `src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs`
- Test: `tests/Darkraise.Tests/IO/Containers/ContainerLimitsTests.cs`

**Interfaces:**
- Consumes: `AllocationHook` (Contracts)
- Produces: `ContainerLimits`, `AllocationBudget`, `ToContainerLimits` (Contracts)

**Items:** 1

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `ContainerLimitsTests.cs::Budget_refuses_before_allocating` (unit): with `MaxValueBytes` 1,000 and `MaxTotalBytes` 1,500, `Allocate<byte>(1000, "tag 0x0111", 8)` succeeds and reports 1,000 to `AllocationHook.Requested`; `Allocate<long>(126, ...)` throws `ImageLimitExceededException` whose message contains `tag 0x0111`, `at 8` and `over the MaxValueBytes cap of 1000`; `Allocate<byte>(600, ...)` throws with `over the MaxTotalBytes cap of 1500`; `Allocate<long>((long)Array.MaxLength + 1, ...)` throws `ImageLimitExceededException`; none of the refused calls reported anything; fails today because the types do not exist.
- `ContainerLimitsTests.cs::Decode_limits_map` (unit): `new DecodeLimits { MaxNestingDepth = 5, MaxFrames = 7, MaxDecompressedBytes = 900 }.ToContainerLimits()` is `(5, 7, 900, 900, 65_535)`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `ContainerLimits`.

- [ ] **Step 3: Implement**

1. The two types and the extension as Contracts and spec §3.9 state, with 64-bit checked arithmetic for byte counts and the Contracts' failure-message wording.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/ContainerLimits.cs src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs tests/Darkraise.Tests/IO/Containers/ContainerLimitsTests.cs
git commit -m "feat(io): add container limits and budgets"
```

### Task 25: TIFF header and IFD reader

**Files:**
- Create: `src/Darkraise/IO/Containers/TiffReader.cs` (with `TiffHeaderRules`)
- Create: `src/Darkraise/IO/Containers/TiffIfd.cs` (with `TiffEntry`)
- Test: `tests/Darkraise.Tests/IO/Containers/TiffReaderTests.cs`

**Interfaces:**
- Consumes: `ContainerLimits`, `AllocationBudget`, Failure messages (Contracts)
- Produces: TIFF `Open`, `ReadIfd`, `TiffIfd`, `TiffEntry`, `TiffHeaderRules` (Contracts)

**Items:** 1

**Depends on:** Task 24

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `TiffReaderTests.cs::Headers_follow_the_rules` (unit, theory): hand-built headers (a local builder in the test file) — `II`/`MM` × 42 and BigTIFF 43 (offset size 8, reserved 0) open under `Tiff` with the right `LittleEndian`, `Magic`, `IsBigTiff`, `FirstIfdOffset`; `II 0x4352` opens under `Dcp`; under `Dcp`, `MM` (with any magic) throws `MalformedFileException` whose message contains `missing the little-endian 'II' byte order mark at 0`, and `II` with 42 or 43 throws one containing `magic 0x002A at 2 is not 0x4352` or `magic 0x002B at 2 is not 0x4352` (today's `DcpReader` wording, `src/Darkraise/Imaging/Formats/Dcp/DcpReader.cs:68`, `:74`); BigTIFF with offset size 4 or reserved 1 throws `MalformedFileException`; a header at base offset 100 inside a larger buffer reads the same as at 0; fails today because `TiffReader` does not exist.
- `TiffReaderTests.cs::Ifd_entries_in_file_order` (unit): an IFD with tags 0x0110, 0x010F, 0x010F (duplicate), and an unknown type 99 returns four entries in file order with `Find(0x010F)` the first, the unknown-type entry kept with `HasKnownType` false, inline and offset values flagged by `IsInline`; classic and BigTIFF, both byte orders; fails today for the same reason.
- `TiffReaderTests.cs::Ifd_failures` (unit): an IFD offset inside the header, an entry table past the source, and an entry count over `MaxEntries` 10 throw `MalformedFileException`, `MalformedFileException` and `ImageLimitExceededException`, each message naming the IFD offset and the declared against the available or allowed size; an entry table that ends exactly at the source end reads with `NextOffset` 0 and `NextOffsetMissing` true; an out-of-range value offset does not fail `ReadIfd`; a cancelled token throws `OperationCanceledException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `TiffReader`.

- [ ] **Step 3: Implement**

1. `Open` and `ReadIfd` as Contracts and spec §3.10 state, reading through `IByteSource.ReadAt`; entry tables allocated through the reader's `AllocationBudget`; the token checked per IFD and every 4,096 entries.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A17's header, entry and `NextOffsetMissing` parts).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/TiffReader.cs src/Darkraise/IO/Containers/TiffIfd.cs tests/Darkraise.Tests/IO/Containers/TiffReaderTests.cs
git commit -m "feat(io): add the TIFF header and IFD reader"
```

### Task 26: TIFF typed reads and value ranges

**Files:**
- Create: `src/Darkraise/IO/Containers/TiffReader.Values.cs`
- Modify: `src/Darkraise/IO/Containers/TiffIfd.cs` (`ValidateValueRanges`)
- Test: `tests/Darkraise.Tests/IO/Containers/TiffReaderTests.cs`

**Interfaces:**
- Consumes: TIFF reader (Task 25)
- Produces: typed reads, `ValidateValueRanges` (Contracts)

**Items:** 1

**Depends on:** Task 25

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `TiffReaderTests.cs`**

- `TiffReaderTests.cs::Typed_reads_convert_per_type` (unit, theory over every TIFF 6.0 and BigTIFF type, inline and by offset, both byte orders): each read accepts exactly the types spec §3.10 lists and returns the stored values (SBYTE −1 as `ReadInt64s` −1; RATIONAL `(1, 3)` as `ReadRationals` `(1, 3)` and `ReadDoubles` 0.333…; zero denominator → `ReadDoubles` infinity or NaN; FLOAT/DOUBLE as doubles; `ReadAscii` stops at the first NUL); each other type throws `MalformedFileException` naming `tag 0x<TAG>`, the type and the read; span overloads fill a caller's span and allocate nothing (the `AllocationHook` recorder sees nothing); fails today because the reads do not exist.
- `TiffReaderTests.cs::Value_failures` (unit): a value past the source throws `MalformedFileException` on read; a BYTE count whose `ReadUInt64s` array would pass `MaxValueBytes` (8× the stored size) throws `ImageLimitExceededException` before allocating; `ValidateValueRanges()` on an IFD with one out-of-range entry throws exactly `tag 0x0111 points at 4000+16, past its 300-byte input` for that fixture; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS1061 for `ReadUInt64s`.

- [ ] **Step 3: Implement**

1. Typed reads and `ValidateValueRanges` as Contracts and spec §3.10 state, with §3.9's checks through the `AllocationBudget`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A17's field types, A19's typed-read mismatch and widening cases).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/TiffReader.Values.cs src/Darkraise/IO/Containers/TiffIfd.cs tests/Darkraise.Tests/IO/Containers/TiffReaderTests.cs
git commit -m "feat(io): add TIFF typed value reads"
```

### Task 27: TIFF chains and sub-IFDs

**Files:**
- Modify: `src/Darkraise/IO/Containers/TiffReader.cs` (`ReadChain`, `ReadSubIfds`)
- Test: `tests/Darkraise.Tests/IO/Containers/TiffReaderTests.cs`

**Interfaces:**
- Consumes: TIFF reader (Tasks 25-26)
- Produces: `ReadChain`, `ReadSubIfds`, `LoopDetected` (Contracts)

**Items:** 1

**Depends on:** Task 26

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `TiffReaderTests.cs`**

- `TiffReaderTests.cs::Chains_and_sub_ifds` (unit): a three-IFD chain returns three IFDs in order; SubIFDs (330, two pointers), EXIF (34665), GPS (34853), Interoperability (40965) and a caller-named LONG pointer each return their IFDs; a next-IFD offset pointing back at IFD0 ends the chain after the IFDs read, without an exception, with `LoopDetected` true; a sub-IFD pointer revisiting an offset is skipped; a chain of `MaxChainLength` + 1 IFDs and sub-IFDs nested `MaxNestingDepth` + 1 deep throw `ImageLimitExceededException`; fails today because `ReadChain` does not exist.
- `TiffReaderTests.cs::Overlapping_ifds_stop_at_the_total_cap` (unit): a file under 1 MiB of 4-byte-stride overlapping IFDs each declaring 65,535 entries, read with `ReadChain` under `MaxTotalBytes` 16 MiB and `MaxChainLength` 10,000, throws `ImageLimitExceededException` naming `MaxTotalBytes`, and the `AllocationHook` recorder's sum stays ≤ 16 MiB; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS1061 for `ReadChain`.

- [ ] **Step 3: Implement**

1. `ReadChain` and `ReadSubIfds` as spec §3.10 states (Decision 12: a loop ends the chain), with a visited-offset set and the depth and chain caps.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A17's chain and pointer parts, A18, A19's chain, nesting and total cases).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/TiffReader.cs tests/Darkraise.Tests/IO/Containers/TiffReaderTests.cs
git commit -m "feat(io): follow TIFF chains and sub-IFDs"
```

### Task 28: TIFF IFD writer

**Files:**
- Create: `src/Darkraise/IO/Containers/TiffIfdWriter.cs` (with `TiffIfdBuilder`, `TiffLayout`)
- Test: `tests/Darkraise.Tests/IO/Containers/TiffIfdWriterTests.cs`

**Interfaces:**
- Consumes: TIFF reader (Tasks 25-27)
- Produces: `TiffIfdWriter` (Contracts)

**Items:** 2

**Depends on:** Task 27

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `TiffIfdWriterTests.cs::Writer_output_reads_back` (unit, both byte orders): IFD0 with SHORT, LONG, RATIONAL, ASCII and a 20-byte UNDEFINED value, an EXIF sub-IFD with a GPS sub-IFD, and a next IFD, laid out at 8 and written with the header, read back through `TiffReader` with equal entries, values and links; entries come out sorted by tag; values ≤ 4 bytes are inline and larger ones at even offsets; `Layout` returns `TotalSize` equal to the bytes `WriteTo` writes, each IFD's offset, each next-field offset and each out-of-line value's offset (checked against the bytes); fails today because the writer does not exist.
- `TiffIfdWriterTests.cs::Pins_and_patching` (unit): a maker note pinned at 301 (odd) is written at 301; growing IFD0 until it no longer fits before the pin lays IFD0 out after it and the file still reads back; a pin over the header, below `startOffset` or over another pin throws `InvalidOperationException` from `Layout`; `SetValues` with the same count and type patches strip offsets after `Layout`, and with another count or type throws `InvalidOperationException`; a duplicate tag and a value that does not fit its type throw `ArgumentException`; a layout past 4 GiB throws `InvalidOperationException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `TiffIfdWriter`.

- [ ] **Step 3: Implement**

1. The writer as Contracts and spec §3.10 state: reserve pins, then place each IFD and unpinned value at the first word-aligned offset at or after `startOffset` that touches no reserved range; gaps written as zeros.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A20).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/TiffIfdWriter.cs tests/Darkraise.Tests/IO/Containers/TiffIfdWriterTests.cs
git commit -m "feat(io): add the TIFF IFD writer"
```

### Task 29: IFD walks on TiffReader

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Dcp/DcpReader.cs` (`Read` and its entry loop)
- Modify: `src/Darkraise/Imaging/Formats/Dcp/CameraProfileStore.cs` (`Index`, `ReadSelection`, `ReadHeaderTags`)
- Modify: `src/Darkraise/Imaging/Formats/DocumentFormatSniffer.cs` (`ReadIfd0Markers`)
- Test: `tests/Darkraise.Tests/Imaging/Formats/CameraProfileStoreTests.cs`

**Interfaces:**
- Consumes: TIFF reader (Tasks 25-27)
- Produces: `DcpReader.Read(ReadOnlyMemory<byte>)` (internal overload)

**Items:** 1

**Depends on:** Task 27

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `CameraProfileStoreTests.cs::Over_cap_profile_is_skipped` (unit, characterization guard): a profile built with `DcpTestFixtures`' builders declaring `FormatCaps.DcpIfdEntries + 1` entries makes `DcpReader.Read` throw `MalformedFileException` with today's message (`declares <n> IFD entries`, copied from `DcpReader.cs`), and the store indexes its folder without that profile and without throwing; a profile whose IFD0 ends at the file's end (no next-IFD field) is still indexed. It passes today and fails after a migration that maps the cap to another exception, drops it, or refuses the short IFD (no existing test pins the cap: `rg -n DcpIfdEntries tests`, 2026-11-28).

- [ ] **Step 2: Run the guard before the change**

Run: commit the test, then the Integration check.
Expected: PASS — today's walks accept both cases.

- [ ] **Step 3: Implement**

1. `DcpReader`: open with `TiffHeaderRules.Dcp`, `ReadIfd(FirstIfdOffset)`, check the entry count against `FormatCaps.DcpIfdEntries` with today's message, `ValidateValueRanges()`, then the typed reads; its entry loop and `ReaderAt`/`TypeSize` helpers go where unused; `Read(ReadOnlySpan<byte>)` copies once into an array and calls the new internal `Read(ReadOnlyMemory<byte>)`, which `CameraProfileStore.ReadSelection` calls.
2. `CameraProfileStore.ReadHeaderTags(string path)`: `TiffReader` over `ByteSource.FromFile(path)` with `Dcp` rules and default limits; the entry-count check; skip a wrong-type, zero or over-1,024-count entry by its `TiffEntry`; read only the two ASCII values. Both catches widen to `FileFormatException or IOException or UnauthorizedAccessException`.
3. `DocumentFormatSniffer.ReadIfd0Markers`: `TiffReader` over `ByteSource.FromMemory` of the front buffer with `Tiff` rules, tags only; any `FileFormatException` returns `(false, false)`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check (and a `corpus=true` dispatch for the `dcp` corpus under `Category=Corpus`).
Expected: PASS — `DcpReaderTests`, `DcpMalformedCorpusTests`, `DcpInterpolationTests`, `DocumentFormatSnifferTests`, `CameraProfileStoreTests` and the `dcp` corpus pass unchanged (spec A23's DCP, store and sniffer parts).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Formats/Dcp/DcpReader.cs src/Darkraise/Imaging/Formats/Dcp/CameraProfileStore.cs src/Darkraise/Imaging/Formats/DocumentFormatSniffer.cs tests/Darkraise.Tests/Imaging/Formats/CameraProfileStoreTests.cs
git commit -m "refactor(formats): read IFDs through TiffReader"
```

### Task 30: RIFF reader

**Files:**
- Create: `src/Darkraise/IO/Containers/RiffReader.cs` (with `RiffChunk`)
- Test: `tests/Darkraise.Tests/IO/Containers/RiffReaderTests.cs`

**Interfaces:**
- Consumes: `ContainerLimits`, `AllocationBudget`, Failure messages (Contracts)
- Produces: RIFF (Contracts)

**Items:** 1

**Depends on:** Task 24

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `RiffReaderTests.cs::Chunks_of_webp_shaped_files` (unit): hand-built `VP8 `, `VP8L` and `VP8X`+`ALPH`+`ANIM`+two `ANMF` files yield every chunk's FourCC, data offset and size; odd sizes skip their pad byte; `ChunksIn(anmf.DataOffset + 16, anmf.Size − 16)` yields each frame's sub-chunks; a missing final pad byte is tolerated; bytes after the declared size are ignored; a source shorter than the declared size sets `IsTruncated` and yields the whole chunks before the cut, throwing `MalformedFileException` naming `chunk '<FourCC>'`, its offset and sizes only when the cut chunk is reached; fails today because `RiffReader` does not exist.
- `RiffReaderTests.cs::Riff_failures` (unit): `RIFX` and `RF64` throw `UnsupportedFormatException`; a chunk whose data runs past its parent region throws `MalformedFileException`; a `ReadData` over `MaxValueBytes` throws `ImageLimitExceededException`; `ChunksIn` nested past `MaxNestingDepth` throws `ImageLimitExceededException`; a cancelled token throws `OperationCanceledException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `RiffReader`.

- [ ] **Step 3: Implement**

1. `RiffReader` as Contracts and spec §3.11 state; no `LIST` tree reading.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A21, A19's RIFF cases).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/RiffReader.cs tests/Darkraise.Tests/IO/Containers/RiffReaderTests.cs
git commit -m "feat(io): add the RIFF chunk reader"
```

### Task 31: WebP container on RiffReader

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/WebP/WebPContainer.cs` (`Read`, `TopLevelChunks`, `Walk`, `RiffChunk`)
- Modify: `src/Darkraise/Imaging/Formats/WebP/WebPAnimationWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/WebP/WebPRiffMappingTests.cs`

**Interfaces:**
- Consumes: RIFF (Contracts)
- Produces: `WebPContainer.Read(ReadOnlyMemory<byte>)`, `TopLevelChunks(ReadOnlyMemory<byte>)` (internal overloads)

**Items:** 1

**Depends on:** Task 30

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `WebPRiffMappingTests.cs::Rifx_and_rf64_stay_malformed` (unit, characterization guard): `WebPContainer.Read` of a `RIFX…WEBP` and an `RF64…WEBP` header throws `MalformedFileException` with the message `The file is not a RIFF/WEBP file.`, and a RIFF size past the file's end throws today's `MalformedFileException`. It passes today and fails after a migration that lets `RiffReader`'s `UnsupportedFormatException` escape or drops the size refusal.

- [ ] **Step 2: Run the guard before the change**

Run: commit the test, then the Integration check.
Expected: PASS.

- [ ] **Step 3: Implement**

1. `WebPContainer` reads chunks through `RiffReader` over `ByteSource.FromMemory`, `ChunksIn` for `ANMF` payloads; `IsTruncated` keeps its refusal with its own message; `UnsupportedFormatException` maps to its "not a RIFF/WEBP file" `MalformedFileException`. `Walk` and its `RiffChunk` are deleted; callers use `Darkraise.IO.Containers.RiffChunk`, whose members differ: today's `RiffChunk(uint Id, int Offset, int Length)` (`WebPContainer.cs:203`) becomes `(uint Id, long DataOffset, long Size)`, so `PaddedSize`, `StillFile`, `CopyChunk` and `WebPAnimationWriter`'s chunk loops rename `Offset` → `DataOffset` and `Length` → `Size` and narrow to `int` for span slicing with a `checked` cast (a WebP held in a span is under 2 GiB, so the cast never throws on an accepted input).
2. The span overloads copy once and call the new internal `ReadOnlyMemory<byte>` overloads; `WebPAnimationWriter` calls those.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — `WebPContainerTests`, `WebPAnimationWriterTests` and the guard pass unchanged; `rg -n "private static List<RiffChunk> Walk" src` finds nothing (spec A23's WebP part).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Formats/WebP/WebPContainer.cs src/Darkraise/Imaging/Formats/WebP/WebPAnimationWriter.cs tests/Darkraise.Tests/Imaging/Formats/WebP/WebPRiffMappingTests.cs
git commit -m "refactor(webp): walk chunks through RiffReader"
```

### Task 32: ISOBMFF box reader

**Files:**
- Create: `src/Darkraise/IO/Containers/IsoBmffReader.cs` (with `IsoBox`)
- Test: `tests/Darkraise.Tests/IO/Containers/IsoBmffReaderTests.cs`

**Interfaces:**
- Consumes: `ContainerLimits`, `AllocationBudget`, Failure messages (Contracts)
- Produces: ISOBMFF (Contracts)

**Items:** 1

**Depends on:** Task 24

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `IsoBmffReaderTests.cs::Box_headers` (unit): hand-built boxes with a 32-bit size, a `largesize` (size 1), size 0 as the last box of a range (runs to its end), and a `uuid` box give the right `Offset`, `HeaderSize`, `Size`, `UserType`, payload range; `Children` of a container box lists its children; `ReadFullBoxHeader` returns version and flags; `ReadPayload` returns the payload; fails today because the reader does not exist.
- `IsoBmffReaderTests.cs::Box_failures` (unit): a size below its header, a box past its range and size 0 that is not the last box throw `MalformedFileException` naming `box '<type>'`, its offset and sizes; nesting past `MaxNestingDepth` and a payload over `MaxValueBytes` throw `ImageLimitExceededException`; a cancelled token throws `OperationCanceledException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `IsoBmffReader`.

- [ ] **Step 3: Implement**

1. The reader as Contracts and spec §3.12's first paragraph state.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A22's box part, A19's ISOBMFF cases).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/IsoBmffReader.cs tests/Darkraise.Tests/IO/Containers/IsoBmffReaderTests.cs
git commit -m "feat(io): add the ISOBMFF box reader"
```

### Task 33: HEIF item model

**Files:**
- Create: `src/Darkraise/IO/Containers/HeifMeta.cs`
- Create: `src/Darkraise/IO/Containers/HeifItem.cs` (the item, extent, reference, association, property and grid records)
- Test: `tests/Darkraise.Tests/IO/Containers/HeifMetaTests.cs`

**Interfaces:**
- Consumes: ISOBMFF (Contracts)
- Produces: HEIF (Contracts)

**Items:** 1

**Depends on:** Task 32

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `HeifMetaTests.cs::Reads_the_item_model` (unit, theory over box versions): hand-built `meta` boxes with `hdlr`, `pitm` v0/v1, `iinf` with `infe` v2/v3 (`hvc1`, `grid`, `Exif`, `mime` with content type, `uri ` with URI type, a hidden item), `iloc` v0, v1, v2 (offset, length, base-offset and index sizes 0/4/8, construction methods 0 and 1), `iref` v0/v1 (`thmb`, `auxl`, `dimg`, `cdsc`), `iprp` with `ipco` holding `ispe`, `pixi`, `colr` `nclx`/`prof`/`rICC`, `irot`, `imir`, `clap`, `auxC`, `av1C` and two `ipma` v0/v1 with 7- and 15-bit indices and the essential bit, and `idat`; asserts every field of `PrimaryItemId`, `Items` and the typed properties (`av1C` as `HeifOtherProperty`), `ReadItemData` concatenating two extents and a zero-length extent running to the end of the file (method 0) and of `idat` (method 1), and `ReadGrid` at 16- and 32-bit output sizes; fails today because `HeifMeta` does not exist.
- `HeifMetaTests.cs::Heif_failures` (unit): construction method 2 and a non-zero data reference index throw `UnsupportedFormatException`; more items than `MaxChainLength` and an item whose extents alias the whole file past `MaxTotalBytes` throw `ImageLimitExceededException`; an extent past the source throws `MalformedFileException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `HeifMeta`.

- [ ] **Step 3: Implement**

1. `HeifMeta` and the records as Contracts and spec §3.12's second paragraph state, allocating through the reader's `Budget`.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A22's HEIF part, A19's HEIF cases).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/HeifMeta.cs src/Darkraise/IO/Containers/HeifItem.cs tests/Darkraise.Tests/IO/Containers/HeifMetaTests.cs
git commit -m "feat(io): read the HEIF item model"
```

### Task 34: ISOBMFF track tables

**Files:**
- Create: `src/Darkraise/IO/Containers/IsoTrack.cs` (with `IsoSample`)
- Test: `tests/Darkraise.Tests/IO/Containers/IsoTrackTests.cs`

**Interfaces:**
- Consumes: ISOBMFF (Contracts)
- Produces: Track (Contracts)

**Items:** 1

**Depends on:** Task 32

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `IsoTrackTests.cs::Samples_from_compact_tables` (unit, theory over `stsz`/`stz2` 4-, 8-, 16-bit, `stco`/`co64`, `ctts` v0/v1, `stss` present and absent): a hand-built `trak` with irregular `stts`, `stsc` runs and chunk offsets gives, for every sample, the offset, size, decode time, duration, composition offset and sync flag that a naive expansion in the test computes, through both `Sample(i)` and `Samples()`; `tkhd`/`mdhd` v0 and v1 fields and `hdlr` are read; fails today because `IsoTrack` does not exist.
- `IsoTrackTests.cs::Huge_declared_tracks_stay_small` (unit): a track whose run-length tables declare 2^32 − 1 samples in a few hundred bytes reports `SampleCount` 4,294,967,295 and answers `Sample(0)`, `Sample(2^31)` and `Sample(2^32 − 2)`, while the `AllocationHook` recorder's sum stays under 65,536 bytes; `stts` and `stsz` counts that disagree, and an `stsc` chunk index past `stco`, throw `MalformedFileException`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — CS0246 for `IsoTrack`.

- [ ] **Step 3: Implement**

1. `IsoTrack` as Contracts and spec §3.12's third paragraph state: tables kept in stored form plus cumulative run arrays (the fixed multiple, stated in the type's one comment: at most 3× the stored table bytes), binary search for `Sample(i)`, the token checked every 4,096 samples.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A22's track part).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Containers/IsoTrack.cs tests/Darkraise.Tests/IO/Containers/IsoTrackTests.cs
git commit -m "feat(io): read ISOBMFF track sample tables"
```

### Task 35: Fuzz job wiring for container targets

**Files:**
- Modify: `.github/workflows/ci.yml` (`fuzz` job's `LFS objects` and campaign steps)
- Modify: `tests/assets/verification/fuzz/README.md` ("Adding a target" step 2, "Running a campaign" step 2)
- Test: `tools/tests/test_workflows.py` (`test_fuzz_job`)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/PngDecodeTarget.cs` (`SourcePaths`)

**Interfaces:**
- Consumes: none
- Produces: none

**Items:** 3

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::test_fuzz_job`**

- `test_workflows.py::test_fuzz_job` (unit): asserts the `fuzz` job fetches `conformance.png` and passes `--seeds tests/assets/verification/conformance/png/cases` only under a `png-decode` condition (the exact strings the implementation writes, pinned here), and that a non-PNG target's campaign command has no `--seeds`; fails today because both are unconditional.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — `test_fuzz_job` in the portable job's tool tests.

- [ ] **Step 3: Implement**

1. In the `fuzz` job: `include` is computed only `if [ "$FUZZ" = png-decode ]`; the campaign step builds `seeds=()` and adds `--seeds tests/assets/verification/conformance/png/cases` only for `png-decode`.
2. README: step 2 says a selector byte is optional (container targets read the input as the file); "Running a campaign" step 2 says the PngSuite is fetched for `png-decode` only.
3. `PngDecodeTarget.SourcePaths`: replace `src/Darkraise/Imaging/Pixels` and `src/Darkraise/IO` with the files PNG uses today (`src/Darkraise/IO/ByteSource.cs`, `IByteSource.cs`, `Crc32.cs`, `AllocationHook.cs`; `src/Darkraise/Imaging/Pixels/PixelBuffer.cs`, `PixelConverter.cs`, `PixelFormat.cs`, `SampleDepth.cs`, `ChromaSubsampling.cs`, `SimdSupport.cs`, `PixelConverter.Vector.cs` and `SimdOps.cs`, which Task 23's `PixelConverter` dispatch calls); `FuzzStoreTests` keeps passing because every path resolves.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — `test_fuzz_job` and `FuzzStoreTests` pass.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/ci.yml tests/assets/verification/fuzz/README.md tools/tests/test_workflows.py tests/Darkraise.Imaging.Testing/Fuzzing/PngDecodeTarget.cs
git commit -m "ci(fuzz): seed only PNG campaigns from the PngSuite"
```

### Task 36: tiff-ifd fuzz target

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/TiffIfdTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/ContainerSeeds.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Create: `tests/assets/verification/fuzz/tiff-ifd/campaigns.jsonl` (empty)
- Create: `tests/assets/verification/fuzz/tiff-ifd/tiff-ifd.dict`
- Create: `tests/assets/verification/fuzz/tiff-ifd/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/tiff-ifd/corpus/` (the seeds)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs`

**Interfaces:**
- Consumes: TIFF reader and writer, Capture push (Contracts)
- Produces: Fuzz targets (`tiff-ifd`), `ContainerSeeds` (Contracts)

**Items:** 3

**Depends on:** Task 28, Task 35

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ContainerTargetTests.cs::Tiff_ifd_target_is_registered` (unit): `FuzzTargets.Find("tiff-ifd")` has `InstrumentPrefixes` `["Darkraise.IO"]`, budgets `(8_388_608, 67_108_864, 67_108_864, 268_435_456)`, dictionary `tiff-ifd.dict`, and its `SourcePaths` name each TIFF reader and writer file, `ContainerLimits.cs`, `AllocationHook.cs`, `ByteSource.cs`, `IByteSource.cs`, `src/Darkraise/Imaging/Codecs/DecodeLimits.cs`, `src/Darkraise/Imaging/Codecs/CodecBuffers.cs`, `FileFormatException.cs`, `ImagingException.cs` and `tests/Darkraise.Imaging.Testing/Fuzzing` (spec §3.14); fails today because the target does not exist.
- `ContainerTargetTests.cs::Tiff_ifd_peak_input_passes_within_budget` (unit): `FuzzOracle.Evaluate` on the overlapping-IFD file (just under 1 MiB, 4-byte stride, 65,535 entries each) returns `pass` (a typed refusal at `MaxTotalBytes`) with every measured figure within budget; on each `ContainerSeeds.For("tiff-ifd")` seed returns `pass`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — `Tiff_ifd_target_is_registered` (null target).

- [ ] **Step 3: Implement**

1. `TiffIfdTarget` per spec §3.14's `tiff-ifd` bullet and Contracts, with its limits and budgets as constants and their derivation in one comment.
2. `ContainerSeeds.For("tiff-ifd")`: writer-made classic files in both byte orders with EXIF/GPS sub-IFDs, a chain and a pinned value, a BigTIFF header case, and a DCP-shaped file (magic `0x4352`).
3. The store: `corpus/` holds the seeds written by Capture push (a temporary `[Fact]` printing `capture <name> <base64>` per seed, removed in the next commit), `repros/.gitkeep`, a dictionary of the classic and BigTIFF magics and the common tag ids as libFuzzer `kw="\x.."` lines, an empty `campaigns.jsonl`; register asset `fuzz.tiff-ifd` beside `fuzz.png-decode`; `FuzzTargets.All` lists the target.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — both tests, `FuzzStoreTests` and the replay theory over the committed corpus pass (spec A25 for `tiff-ifd`).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification/fuzz/tiff-ifd tests/assets/verification/register.json tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs
git commit -m "test(fuzz): add the tiff-ifd target"
```

### Task 37: riff and isobmff fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/RiffTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/IsoBmffTarget.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/ContainerSeeds.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Create: `tests/assets/verification/fuzz/riff/campaigns.jsonl` (empty)
- Create: `tests/assets/verification/fuzz/riff/riff.dict`
- Create: `tests/assets/verification/fuzz/riff/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/riff/corpus/` (the seeds)
- Create: `tests/assets/verification/fuzz/isobmff/campaigns.jsonl` (empty)
- Create: `tests/assets/verification/fuzz/isobmff/isobmff.dict`
- Create: `tests/assets/verification/fuzz/isobmff/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/isobmff/corpus/` (the seeds)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs`

**Interfaces:**
- Consumes: RIFF, ISOBMFF, HEIF, Track, `ContainerSeeds`, Capture push (Contracts)
- Produces: Fuzz targets (`riff`, `isobmff`) (Contracts)

**Items:** 3

**Depends on:** Task 30, Task 33, Task 34, Task 36

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `ContainerTargetTests.cs`**

- `ContainerTargetTests.cs::Riff_and_isobmff_targets_are_registered` (unit): the two targets exist with the same prefixes and budgets as `tiff-ifd`, their dictionaries, and `SourcePaths` naming their reader files one by one plus the shared files `tiff-ifd` names; fails today because they do not exist.
- `ContainerTargetTests.cs::Riff_and_isobmff_peak_inputs_pass_within_budget` (unit): the oracle returns `pass` within budget for `riff` on a 1 MiB file of 8-byte chunks, and for `isobmff` on a HEIF file whose one item's extents alias the whole file and on A22's 2^32 − 1-sample track (enumeration capped at 4,096 samples plus 17 `Sample(i)` calls, finishing well inside the 10 s replay deadline); and on every seed; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the test, then the Integration check.
Expected: FAIL — null targets.

- [ ] **Step 3: Implement**

1. `RiffTarget` and `IsoBmffTarget` per spec §3.14's bullets and Contracts (the `isobmff` target enumerates at most the first 4,096 samples per track and calls `Sample(i)` on the last index and 16 evenly spaced ones).
2. Seeds: WebP-shaped RIFF files (`VP8 `, `VP8L`, `VP8X` with `ALPH`/`ANIM`/`ANMF`); HEIF files (primary item, grid, alpha `auxl`, thumbnail, `idat` item) and a two-sample track; stores and register assets as for `tiff-ifd`, corpus by Capture push.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS (spec A25 for `riff` and `isobmff`).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification/fuzz/riff tests/assets/verification/fuzz/isobmff tests/assets/verification/register.json tests/Darkraise.Tests/Imaging/Fuzzing/ContainerTargetTests.cs
git commit -m "test(fuzz): add the riff and isobmff targets"
```

### Task 38: Visibility guard, ported headers and platform dispatch

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs` (a new test)
- Create: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs`

**Interfaces:**
- Consumes: every new namespace and ported file (Contracts)
- Produces: none

**Items:** 1, 4

**Depends on:** Task 34

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs::NewPrimitives_AreInTheModuleAndInternal` (unit): the module (as `InModule`, widened in Task 5, defines it) contains `MsbBitReader`, `LzwDecoder`, `TiffReader`, `JpegIdct`, `JpegColor`, `YCbCrMatrix`, `SimdSupport`, `SimdOps`, `AllocationHook`; no type in `Darkraise.IO.Bits`, `Darkraise.IO.Compression`, `Darkraise.IO.Containers`, `Darkraise.Imaging.Codecs.Dct`, and none of `AllocationHook`, `SimdSupport`, `SimdOps`, `JpegColor`, `JpegResample`, `YCbCrMatrix`, `RgbLayout`, `YCbCrStandard`, is public (nested types included); fails today because no test polices these types' visibility: a `public` `JpegColor` passes every existing test (spec A24). The guard is written once every listed type exists.
- `PortedFileHeaderTests.cs::Every_ported_file_carries_its_origin` (unit): over the list `QmDecoder.cs`, `JpegIdct.cs`, `JpegIdct.Reduced.cs`, `JpegIdct.Vector.cs`, `JpegFdct.cs`, `JpegFdct.Vector.cs`, `JpegColor.cs`, `JpegColor.Vector.cs`, `JpegResample.cs`, `JpegResample.Vector.cs`, `BoolDecoder.cs`, `BoolEncoder.cs` (paths under `src/Darkraise`, found from the repository root the way `FuzzStoreTests` finds it), each file's first five lines match the Origin header's four `//` lines with the right origin and the Task 1 tag (or `RFC 6386`), and `THIRD-PARTY-NOTICES.md` has `## libjpeg-turbo` and `## RFC 6386 reference code`; fails today because no test reads the headers (spec A31): a ported file without one passes every existing test.

- [ ] **Step 2: Run test to verify it fails**

Run: commit the tests, then the Integration check.
Expected: green. These are regression guards: their fault is a type made public or a header dropped later, and the first push passes when Tasks 1-37 kept every listed type internal and every header in place. A failure names the offending type or file, which is fixed in that file (never in the guard), added to this task's Files and to the Step 5 commit, before Step 3.

- [ ] **Step 3: Implement**

1. After the push is green: one dispatch with `macos=true` and `windows=true` (Dispatch wait), so arm64 runs every SIMD test and both platforms build at `latest-recommended` with zero warnings.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check; then the dispatch.
Expected: PASS — both tests on the pool; the dispatch's macOS and Windows jobs green with no skipped SIMD test (spec A12's arm64 part, A24, A30, A31).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs
git commit -m "test(arch): guard the primitives' module and origins"
```

### Task 39: Container fuzz campaigns

**Files:**
- Modify: `tests/assets/verification/fuzz/tiff-ifd/campaigns.jsonl`
- Modify: `tests/assets/verification/fuzz/riff/campaigns.jsonl`
- Modify: `tests/assets/verification/fuzz/isobmff/campaigns.jsonl` (and each target's `corpus/`, and `repros/` when a bug is found)

**Interfaces:**
- Consumes: Fuzz targets (Contracts), Dispatch wait
- Produces: none

**Items:** 3

**Depends on:** Task 37, Task 38

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because the campaigns are dispatches whose results `FuzzReplayTests` and `FuzzStoreTests` already check once taken back**

- [ ] **Step 2: Campaigns**

Run, one target at a time, each after the previous run finished: `fuzz=<id> fuzz_minutes=60` (Dispatch wait); `gh run download "$run" -n fuzz-<id> -D <scratch>/fuzz-<id>`; `python3 tools/fuzz/run.py take <scratch>/fuzz-<id>` (and `--repros` when it holds a confirmed finding).
Expected: each report fuzzes at least 55 minutes with no finding and `featuresFinal` above `featuresInit`.

- [ ] **Step 3: Fix what a campaign finds**

1. A confirmed finding is a parser bug: reproduce it with the committed repro in a failing test in the reader's test file, fix the reader in this branch, push, and dispatch that target again until a clean 60-minute run.
2. A harness or budget problem that would change a spec figure goes on the pending list (Global Constraints).

- [ ] **Step 4: Check**

Run: commit the taken ledger lines and minimised corpora, then the Integration check.
Expected: PASS — the replay theory passes over every new corpus file (spec A26).

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz/tiff-ifd tests/assets/verification/fuzz/riff tests/assets/verification/fuzz/isobmff
git commit -m "test(fuzz): take back the container campaigns"
```
