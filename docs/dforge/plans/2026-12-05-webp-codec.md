# WebP Codec Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `Darkraise.Imaging.Codecs.WebP.WebPCodec` a portable, built-in WebP codec: decode of lossy VP8 (with ALPH), lossless VP8L and composited animation equal to libwebp 1.6.0's RGBA byte for byte with browser-like recovery, and encode of stills and animations byte-identical to libwebp 1.6.0, with the untrusted-input duties of M2 register #14 and the programme duties (three conformance corpora, fuzz, bench, NativeAOT, documentation, notices).

**Architecture:** Reference tools first: libwebp 1.6.0 built from its pin with SIMD and run-time dispatch off records its answer to every row of spec Ruling 17 and generates the decode corpora before any C#. The decoder is a chunk walk (`WebPChunkWalker`, the one source of frame count, animation, metadata and structural warnings), VP8L, VP8 and ALPH decoders ported file by file from libwebp, and a compositor. The encoder side starts with a reference that compiles the pinned ARM optimized-routines maths, the `conformance/webp-encode` corpus generated from libwebp, and a bit-exact C# port of those maths; the VP8L, VP8, ALPH, mux and animation encoders are then ported until every corpus case is byte-identical. Removal of the old API, registry and export wiring, bench, fuzz, NativeAOT, documentation and CI evidence close it.

**Tech Stack:** .NET 10 BCL (core `Darkraise`, no native import, `System.Runtime.Intrinsics` for decode kernels), xUnit v3 on Microsoft Testing Platform, Python 3 tools with `unittest`, C (libwebp 1.6.0 release tarball, ARM optimized-routines), GitHub Actions on hosted runners, Git LFS, SharpFuzz/libFuzzer.

**Spec:** docs/dforge/specs/2026-12-05-webp-codec-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8, with risk-3 tasks (the untrusted chunk walk, the VP8L and VP8 bitstream decoders, the shared `BoolDecoder`, compositing and recovery, the fuzz target)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted Linux (ubuntu-24.04), Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-05 — dforge:judge-opus — executability 11 / coherence 12 / coverage 16 / assumptions 12 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); the change adds no project (gate 2: `tools/gates/src-projects.txt` unchanged).
- `Darkraise.csproj` keeps `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; the core builds with zero warnings (`tools/warnings.sh core` adds none). Every new public type and member carries XML documentation (CS1591 is an error under `src/Darkraise/Imaging`).
- Reference: libwebp `1.6.0` from `https://storage.googleapis.com/downloads.webmproject.org/releases/webp/libwebp-1.6.0.tar.gz` (SHA-256 recorded by Task 1), git tag `v1.6.0` of `https://github.com/webmproject/libwebp.git` as `mirror`, BSD-3, pinned under `sources` in `tests/assets/verification/conformance/webp/source.json`; built with a direct `cc -O2 -ffp-contract=off` of its sources for baseline x86-64 (no `-march`), with `WEBP_ENABLE_SIMD` off and every reference tool switching libwebp's CPU dispatch off at run time (spec Ruling 11). `conformance/webp-suite`, `conformance/webp-encode` and the `webp` bench native pin the same archive.
- Maths (spec Ruling 13): one pinned ARM optimized-routines release (MIT; `math/exp.c`, `log.c`, `pow.c` and their data files; tag and SHA-256 recorded by Task 17 under `sources` of `conformance/webp-encode/source.json`) is compiled into `webp-encode-reference` and `webp_bench`, built without `-mfma` and with `-ffp-contract=off`. Every C library maths call in `src/Darkraise/Imaging/Codecs/WebP/` goes through `WebPMath` (Task 19), a C# port of those files with `__FP_FAST_FMA` undefined. No file under `Codecs/WebP/` calls a transcendental or fused member of `Math`, `MathF`, `double` or `float` (`Pow`, `Log`, `Log2`, `Log10`, `Exp`, `Cbrt`, trigonometric members, `FusedMultiplyAdd`, `MultiplyAddEstimate`); `Sqrt`, `Abs`, `Floor`, `Ceiling`, `Min`, `Max` are allowed. No ported expression is rewritten into a fused multiply-add.
- libwebp decides every row of spec Ruling 17. The decoder implements the record Task 2 writes (`tools/conformance/webp_ruling17.json`, restated in `tests/assets/verification/conformance/README.md` `### WebP: Ruling 17 record`) as written, so the corpus compares at zero tolerance. A case where the decoder deliberately differs from libwebp (every damaged animation libwebp refuses, Ruling 17 (n)) is listed in `conformance/webp/source.json` `excluded` with its reason, gets a hand-computed test and a register row; no new manifest field is added.
- Decode errors: malformed input fails only with `MalformedFileException`, an unsupported bitstream with `UnsupportedFormatException`, limits with `ImageLimitExceededException`; a frame index at or past `FrameCount` is `ArgumentOutOfRangeException`. Everything else is recovered (spec Decision 6, Ruling 18) with exactly the warnings of Contracts. A corrupt later frame inside a complete ANMF chunk is delivered as the canvas after the previous frame's disposal, counted, with one `webp.corrupt-frame-data` (owner, Decision 24).
- Every frame is delivered as `Rgba8`, straight alpha, at the canvas size; the canvas starts transparent black and the ANIM background colour never reaches a pixel; a file without the animation flag is a still (`FrameCount` 1, `Animation` null, delay zero); a file with the animation flag reports `Animation` whatever its frame count.
- Loop count: `AnimationInfo.LoopCount` = ANIM loop count unchanged both ways (plays, 0 forever). Delays: ANMF milliseconds as stored, 0 included, no floor; the encoder writes `EncodeFrame.Delay` truncated to whole milliseconds, 0 to 16,777,215.
- Encoders are byte-identical to libwebp 1.6.0 (owner, Decision 26) with spec Ruling 12's configuration: `WebPConfigInit` defaults except `quality = Quality`, `method = Effort`, `lossless = Lossless`, `exact = Exact`; pictures imported with `WebPPictureImportRGBA`/`ImportBGRA` into `use_argb = 1`; animations through `WebPAnimEncoder` with `WebPAnimEncoderOptionsInit` defaults except `loop_count`, `kmin`/`kmax`, that `config`, `allow_mixed` 0, `minimize_size` 0; libwebpmux assembly when metadata is written, the minimal EXIF of `ExifOrientation.Stamp` included. Encoder arithmetic follows the ported C, integer where libwebp is integer, and has no vector path in this epic.
- Ported files: every file ported from libwebp or optimized-routines opens with an origin header in the form of `src/Darkraise/IO/Compression/BoolDecoder.cs:1-5`, its origin line in GitHub form (`// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/<path>` or `https://github.com/ARM-software/optimized-routines/blob/<tag>/math/<file>`), version, licence (BSD-3 with libwebp's additional IP rights grant, or MIT) and the owner's attestation line, and joins `PortedFileHeaderTests`' `Ported` table. Files written here (`WebPCodec.cs`, `WebPEncoderOptions.cs`, `WebPChunkWalker.cs`, `WebPFile.cs`, `WebPCheckpoints.cs`) carry none and are on the guard's allowlist (Task 35).
- Shared primitives (spec Ruling 21): `BoolDecoder.cs` gains only Task 9's members; libwebp-derived encoder code goes into `BoolEncoder.LibWebP.cs` and `HuffmanCodeBuilder.LibWebP.cs` (Task 21), never into the existing files. These files stay unchanged: `src/Darkraise/IO/Containers/RiffReader.cs`, `ContainerLimits.cs`, `src/Darkraise/Imaging/Codecs/IImageCodec.cs`, `ImageInfo.cs`, `DecodeLimits.cs`, `DecodeLimitsExtensions.cs`, and `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs`, `FuzzOracle.cs`, `ContractSink.cs`, `FuzzVerdict.cs`. Before changing a shared file a task runs `rg -l '<file name>' tests/assets/verification/fuzz/*/campaigns.jsonl` and records each target found in the ledger; Task 36 runs that target's campaign too.
- Tolerance is zero on every decode conformance row (`tolerances.json` row `conformance/webp`, depth 16, `maxPerChannelDelta` 0, `meanDelta` 0); no `pending` mark remains in `conformance/webp` after Task 16, nor in `conformance/webp-encode` after Task 28 (gate 3).
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` for raw `dotnet` calls and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` shut it down themselves). Never run two core suites at once (earlyoom kills them with exit 143). `/tmp` is a small shared tmpfs: export `TMPDIR=$HOME/.cache/darkraise-tmp` (created first) for `generate.py`, NativeAOT publishes and fuzz runs. A killed `ilc` leaves a partial `.o` under `obj/.../native/`: delete it before the next publish.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Portable WebP unit tests live in `tests/Darkraise.Tests/Imaging/Codecs/WebP/` (namespace `Darkraise.Imaging.Tests.Codecs.WebP`); hand-built RIFF streams come from `WebPStreamBuilder` in that folder (Task 5); encoder tests read structure through `WebPTestReader.List` (Task 20). Acceptance statements map to `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (Task 5 creates it; Contracts names the filling task of each).
- No test outside the imaging folders is edited (`tests/Darkraise.Tests/Games/DontStarve`, every Data and Testing test stay as they are); a failure there is a finding for the owner. `tests/Darkraise.Imaging.Testing` and `tests/Darkraise.Imaging.Editor.Testing` are imaging folders. Exceptions the spec names (§7, §8): `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` and `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs` (Task 5), `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` and `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (Tasks 5, 14 and 34), `tests/Darkraise.AotTests/Modules/SimdChecks.cs` and `SimdChecks.WebP.cs` (Task 14), `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs` (Task 32), `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs` (Tasks 9 and 21), `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` and `CodecDocumentationTests.cs` (Task 35), and the tests of spec §7's list (Tasks 16, 20, 29 and 30).
- Commits stay local. The branch `feat/webp-codec` is pushed with `ALLOW_PUSH=1 git push -u origin feat/webp-codec` only in Task 36 (the owner chose no early CI run), and again there only to answer a failed dispatch; `master` and tags are never pushed. Commit messages are `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no AI attribution. `docs/dforge` is git-ignored: stage new files there with `git add -f`, and commit tracked ones by path.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**Acceptance file:** `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs`, class `WebPCodecAcceptanceTests` in namespace `Darkraise.Imaging.Tests`, one `[Fact]` per statement named `A<n>_<short>`, each calling the tests that prove it; until its filling task lands a fact carries `Skip = "Task <N>"`. Filling tasks: A4, A5, A6, A7, A11, A35 → Task 15; A1, A2, A3, A8, A12, A23, A29 → Task 16; A20 → Task 20; A17 → Task 23; A36 → Task 25; A15, A33 → Task 27; A9, A13, A16, A19, A21 → Task 28; A34 → Task 29; A14, A30, A31 → Task 30; A18 → Task 31; A25 → Task 32; A10, A24 → Task 33; A22, A26 → Task 34; A27, A28, A32 → Task 35. A statement with dispatch evidence (A2, A18, A22, A24, A25, A26, A31, A36) has its fact call the local half's test; Task 36 records the dispatch runs in the register rows, not in the fact.

**Public API (`Darkraise.Imaging.Codecs.WebP`, spec §2):**
- `WebPCodec` — `public sealed class WebPCodec : IImageCodec`, stateless. `Capabilities` = `Decode | MultiFrameDecode` from Task 5, `| Encode | MultiFrameEncode` from Task 20; `MetadataSupport` = `IccProfile | Exif | Xmp` (Task 6); `EncodeFormats` = `Bgra8, Rgba8` (Task 20); `Sniff`: `RIFF`, four bytes, `WEBP` (12 bytes). The decoder offers an `IFormatChoosingSink` `Rgba8` (native) and `Bgra8`.
- `WebPEncoderOptions` — the existing `public sealed record : EncoderOptions` keeps `Lossless` and `Quality` and gains `init` properties `Effort` (`int`, 0-6, default 4), `Exact` (`bool`, default false), `LoopCount` (`int`, 0-65,535, default 0), `MaxKeyframeDistance` (`int`, ≥ 0, default 0) (Task 20); an out-of-range value throws `ArgumentOutOfRangeException` from the `init` accessor.
- Warning codes (`DecodeWarning.Code`): `webp.truncated` — message `the input ends at byte <offset> inside <chunk fourcc or "the RIFF header">`; structural, from `Identify` and every decode. `webp.corrupt-frame-data` — message `frame <i>, ANMF chunk at byte <offset>: <detail>`; only from a decode that decoded that frame.
- `ExportService`: `WebPOptions(Lossless, Quality)` → `WebPEncoderOptions { Lossless, Quality }` as today; with `MetadataPolicy.Preserve` EXIF and XMP reach the encoder, IPTC warns `export.metadata-not-carried` (Task 30).

**Internal decode units (`src/Darkraise/Imaging/Codecs/WebP/`):**
- `WebPChunkWalker` — `internal static WebPFile Walk(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)` (Task 5; Task 6 adds metadata). Uses `RiffReader` with `limits.ToContainerLimits() with { MaxEntries = (int)Math.Min(4L * limits.MaxFrames + 1024, int.MaxValue) }`. Throws only the three decode exceptions and `OperationCanceledException`.
- `WebPFile` — `internal sealed class`: `int CanvasWidth`, `int CanvasHeight`, `bool IsAnimation` (the VP8X animation flag), `int LoopCount`, `IReadOnlyList<WebPFrameRecord> Frames`, `byte[]? Icc`, `byte[]? Exif` (without `Exif\0\0`), `byte[]? Xmp`, `int Orientation` (1-8), `IReadOnlyList<DecodeWarning> Warnings` (structural only), `IReadOnlyList<WebPChunkListing> Chunks` (fourcc, offset, size; the structure listing of spec §6).
- `WebPFrameRecord` — `internal sealed record WebPFrameRecord(long AnmfOffset, int X, int Y, int Width, int Height, int DurationMs, bool Blend, bool DisposeToBackground, long AlphaOffset, int AlphaSize, long ImageOffset, int ImageSize, bool Lossless, bool CutOff)`; `AnmfOffset` is -1 for a still; `AlphaOffset` -1 and `AlphaSize` 0 without ALPH; `CutOff` marks the frame the input cuts (its available bytes end at the source length).
- Cut-off rule (every bitstream decoder below): the caller passes `cutOff` = the frame record's `CutOff`. With `cutOff` false, short data is `MalformedFileException`; with `cutOff` true, short data returns normally with `rowsDecoded` (or `RowsAvailable`) set to the rows libwebp's incremental decoder outputs for that input. An invalid code is `MalformedFileException` either way. A complete decode reports every row (`height`). `charged` is the running total charged against `limits.MaxDecompressedBytes` for the decode; a decoder adds each buffer it sizes and throws `ImageLimitExceededException` before allocating when the total would pass the limit or a buffer would pass `Array.MaxLength`.
- `Vp8LDecoder` — `internal static void Decode(ReadOnlySpan<byte> data, int width, int height, Span<uint> argb, Vp8LDecodeMode mode, bool cutOff, DecodeLimits limits, ref long charged, CancellationToken ct, out int rowsDecoded)`; `Vp8LDecodeMode` — `internal enum`: `Image`, `AlphaGreen` (ALPH method 1: no header, green channel) (Task 7 entropy; Task 8 transforms and cut rows).
- `BoolDecoder` additions (Task 9, `src/Darkraise/IO/Compression/BoolDecoder.cs`): `public readonly long BitsConsumed` property (bits shifted out since construction), `internal readonly record struct BoolDecoderState(int Position, uint Range, uint Value, int BitCount, bool Overrun)`, `public BoolDecoderState Save()` and `public BoolDecoder(ReadOnlySpan<byte> data, BoolDecoderState state)`; `Overrun` unchanged.
- `Vp8Decoder` — `internal sealed class Vp8Decoder`: `internal static Vp8FrameHeader ReadHeader(ReadOnlySpan<byte> data)` (throws `MalformedFileException` or `UnsupportedFormatException`; Task 10); constructor `internal Vp8Decoder(ReadOnlyMemory<byte> data, bool cutOff, DecodeLimits limits, ref long charged)` (reads the header and partitions, charges its row caches and contexts into `charged`; Task 10); `internal void DecodeRows(Span<byte> y, int yStride, Span<byte> u, Span<byte> v, int uvStride, CancellationToken ct)` filling full-size filtered YUV 4:2:0 planes in libwebp's row order with its filter delay (Task 11); `internal int RowsAvailable` (luma rows valid after `DecodeRows`: `height` for a complete stream, libwebp's `last_y` for a cut one; Task 11); `internal void DecodeRgba(Span<byte> rgba, int stride, CancellationToken ct)` running `DecodeRows` then `Vp8Upsampler.ToRgba` over the valid rows, alpha 255 (Task 12). `Vp8Dsp` — scalar transforms, predictors and filters (Task 11). `Vp8Upsampler.ToRgba(...)` — fancy upsampling and `dsp/yuv.h` conversion into `Rgba8` rows (Task 12).
- `WebPAlphaDecoder` — `internal static void Decode(ReadOnlySpan<byte> alph, int width, int height, Span<byte> alphaPlane, bool cutOff, DecodeLimits limits, ref long charged, CancellationToken ct, out int rowsDecoded)` (Task 13; the cut-off rule above).
- `WebPCompositor` — `internal sealed class` owning the `Rgba8` canvas: `void Prepare(int index)` (frame `index - 1`'s dispose-to-background), `void Draw(int index, ReadOnlySpan<byte> frameRgba)` (blend as `BlendPixelNonPremult` or overwrite) (Task 15).
- `WebPCheckpoints` — `internal static class` with `[ThreadStatic] internal static Action<WebPCheckpoint, long>? Hook`, invoked at every cancellation check after the token is checked; `WebPCheckpoint` — `internal enum`: `Walk` (input offset), `Vp8Row` (macroblock row), `Vp8LRows` (pixel row), `Vp8LGroups` (groups read), `Vp8LTransform` (row), `AlphaRows` (row), `Frame` (frame index), `Composite` (row), `EncodeRows` (row), `EncodePixels` (pixels), `EncodeFrame` (frame index), `EncodeCandidate` (candidate index) (Task 5 creates it; later tasks call it).
- `[ThreadStatic] internal static int WebPCodec.BitstreamDecodersCreated` — counts VP8, VP8L and ALPH decoder constructions (the A3 seam: Task 5 declares it, Tasks 7, 10 and 13 increment it, Tasks 15 and 16 assert it).

**Internal encode units (`src/Darkraise/Imaging/Codecs/WebP/`):**
- `WebPMath` — `internal static double Exp(double x)`, `Log(double x)`, `Pow(double x, double y)` (Task 19), bit-identical to the pinned optimized-routines.
- `BoolEncoder` partial (`src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs`): `internal void WriteSignedLibWebP(int value, int bits)` (`VP8PutSignedBits`) and `internal void FinishLibWebP()` (`VP8BitWriterFinish`, writing its final bytes to the encoder's `IBufferWriter<byte>`); the existing `WriteBool`/`WriteLiteral` arithmetic is used as it is; `HuffmanCodeBuilder` partial (`HuffmanCodeBuilder.LibWebP.cs`): `internal static void BuildLibWebP(ReadOnlySpan<uint> histogram, int maxLength, Span<byte> lengths, Span<ushort> codes)` (port of `utils/huffman_encode_utils.c` `VP8LCreateHuffmanTree`) (Task 21).
- `Vp8LBitWriter` — `internal sealed class`, port of `VP8LBitWriter` (Task 22).
- `Vp8LEncoder` — `internal static byte[] Encode(ReadOnlySpan<uint> argb, int width, int height, WebPEncoderOptions options, bool forAlpha, CancellationToken ct)` returns the VP8L chunk payload only, no RIFF or chunk header (the signature byte and image header included unless `forAlpha`) (Tasks 22-23); its stage entry `internal static void EncodeImageInternal(Vp8LBitWriter writer, ReadOnlySpan<uint> argb, int width, int height, Vp8LEntropyConfig config, CancellationToken ct)` keeps libwebp's name and takes the post-transform image (Task 22); `Vp8LEntropyConfig` — `internal readonly record struct Vp8LEntropyConfig(int Quality, int Method, bool LowEffort, bool UseCache, int CacheBits, int HistogramBits)`.
- `Vp8Encoder` — `internal static byte[] Encode(WebPPicture picture, WebPEncoderOptions options, CancellationToken ct)` returns the VP8 chunk payload only (the key frame: frame header, first partition, token partitions), no RIFF or chunk header (Tasks 24-25); `[ThreadStatic] internal static Action<int, int, long>? Vp8Encoder.MacroblockHook` (partition, macroblock index, bytes written to that partition before the macroblock) for the mismatch report (Task 25); `WebPPicture` — `internal sealed class` holding the YUVA planes made by `WebPPicture.FromArgb(ReadOnlySpan<uint> argb, int width, int height, bool exact)` (Task 24).
- A path of `WebPCodec.Encode` not yet ported throws `NotSupportedException` with message `WebP <lossless|lossy|alpha|metadata|animation> encode lands in Task <N>` (Task 20 until Task 28).
- `WebPAlphaEncoder` — `internal static byte[] Encode(ReadOnlySpan<byte> alpha, int width, int height, WebPEncoderOptions options, CancellationToken ct)` returns the ALPH payload (Task 26).
- Container ownership: the encoders return payloads only, and exactly two units write container bytes. `WebPSimpleWriter` writes the file libwebp's `WebPEncode` returns; `WebPMuxWriter` writes every still with ICC, EXIF or XMP and every animation, as libwebpmux reassembles them.
- `WebPSimpleWriter` — `internal static byte[] Write(ReadOnlySpan<byte> image, bool lossless, ReadOnlySpan<byte> alph, int width, int height)`: RIFF plus `VP8L` (`vp8l_enc.c` `WriteImage`'s headers, Task 23); RIFF plus `VP8 ` (`syntax_enc.c` `PutRIFFHeader`/`PutVP8Header`, Task 25); RIFF plus `VP8X`, `ALPH` and `VP8 ` when `alph` is non-empty (`PutVP8XHeader`/`PutAlphaChunk`, Task 26). `WebPCodec.Encode` writes a still without metadata through it, and Task 28 sizes each animation candidate by its output length, as `anim_encode.c` sizes `WebPEncode`'s output.
- `WebPMuxWriter` — `internal static void WriteStill(Stream output, ReadOnlySpan<byte> image, bool lossless, ReadOnlySpan<byte> alph, int width, int height, ImageMetadata? metadata)` and `WriteAnimation(Stream output, IReadOnlyList<WebPEncodedFrame> frames, int canvasWidth, int canvasHeight, int loopCount, ImageMetadata? metadata)` (Task 27; Task 28 adds the animation form); `WebPEncodedFrame` — `internal sealed record WebPEncodedFrame(int X, int Y, int Width, int Height, int DurationMs, bool Blend, bool DisposeToBackground, byte[] Image, bool Lossless, byte[]? Alph)`.
- `WebPAnimEncoder` — `internal sealed class` porting `anim_encode.c` (Task 28).
- `WebPTestReader.List(ReadOnlySpan<byte> file)` → `WebPListing(int CanvasWidth, int CanvasHeight, uint VP8XFlags, int? LoopCount, IReadOnlyList<WebPListedChunk> Chunks, IReadOnlyList<WebPListedFrame> Frames)`; `WebPListedChunk(string FourCc, long Offset, int Size)`; `WebPListedFrame(int X, int Y, int Width, int Height, int DurationMs, bool Blend, bool DisposeToBackground, bool Lossless, bool HasAlph, int Vp8LTransforms, int ColorCacheBits, int HuffmanGroups)` (`Vp8LTransforms` a bit set: 1 predictor, 2 cross-colour, 4 subtract-green, 8 colour indexing) (Task 20, in `tests/Darkraise.Imaging.Testing/WebPTestReader.cs`, built on `WebPChunkWalker`).

**Tools (`tools/conformance/`):**
- `generate.py` `FORMATS` entries `webp` (`{"source": "webp_reference.c", "build": "libwebp", "tolerance": "conformance/webp", "kind": "decode"}`), `webp-suite` (same with `"suite": "libwebp-test-data"`), `webp-encode` (`{"source": "webp_encode_reference.c", "build": "libwebp-optroutines", "tolerance": "conformance/webp", "kind": "encode"}`); build recipes `libwebp` (Task 1) and `libwebp-optroutines` (Task 17); `ENCODE_CASE_CAPS["webp-encode"] = 600`; `--tools` for each prints `cc=gcc python3 curl git-lfs`; `--build-only` accepts the two new recipes.
- `webp_reference <in.webp> <out-prefix> [--incremental]` — exit 0 writing `<out-prefix>-<k>.pam` per composited frame (`TUPLTYPE RGB_ALPHA`, `MAXVAL 65535`, sample `v × 257`; `WebPDecodeRGBA` for a still, `WebPAnimDecoder` for an animation, `WebPIDecode` with rows past `last_y` zero under `--incremental`) and printing one JSON line `{"frames": n, "width": w, "height": h, "loopCount": l, "durationsMs": [...], "lastY": y|null, "iccSha256": s|null, "exifSha256": s|null, "xmpSha256": s|null}`; exit 2 printing `libwebp: <VP8StatusCode name or "demux failed">` when libwebp refuses; `--version` prints `libwebp 1.6.0`. Stage dumps for a VP8 still: `webp_reference --dump-mb0 <in.webp>` (Task 10) prints one JSON line `{"macroblocks": [{"ySegment", "isI4x4", "ymode", "imodes": [16 ints]|null, "uvmode", "skip", "coeffs": [384 ints]}]}` for every macroblock of row 0 in order, `coeffs` the 384 values of the macroblock's `VP8MBData.coeffs_` after `ParseResiduals`, in libwebp's storage order; `webp_reference --dump-yuv <in.webp> <out-prefix>` (Task 11) writes `<out-prefix>.y` (`width × height` bytes) and `<out-prefix>.u`, `<out-prefix>.v` (`((width + 1) / 2) × ((height + 1) / 2)` bytes each) from `WebPDecodeYUV`, rows packed without padding. Fixtures: `tests/Darkraise.Tests/Imaging/Codecs/WebP/vp8-mb0.json` (Task 10) and `vp8-yuv.json` (Task 11: `{"<case id>": {"ySha256", "uSha256", "vSha256"}}` for every case of `Yuv_matches_libwebp`'s theory).
- `webp_generate.py --out <dir> [--probes]` — writes `<id>.webp` deterministically (libwebp's `cwebp`/`img2webp` built from the pin for bitstreams, a Python RIFF writer for container cases) and `cases.json` (`[{"id", "frames": n, "loopCount": l|null, "durationsMs": [...], "expect": "decode" | "refuse" | "unsupported", "warnings": [...], "incremental": bool}]`). `--probes` writes the Ruling 17 probes, ids `r17-<row>-<name>` for rows `a`-`p` (Task 2 lists every id in `webp_ruling17.json`). Without `--probes` it adds the matrix groups (prefixes): `lossy-q<0|50|100>-m<0-6>`, `lossy-seg<1-4>`, `lossy-filter-<simple|strong>-s<0-7>`, `lossy-part<1|2|4|8>`, `alpha-c<0|1>-f<none|h|v|grad>`, `alpha-levels`, `lossless-<predictor|crosscolor|subgreen|palette>`, `lossless-cache<0|4|10>`, `lossless-pal<2|4|16|256>`, `size-<w>x<h>` (1-17), `vp8x-`, `anim-blend<0|1>-dispose<0|1>`, `anim-edge-`, `anim-keyframes`, `anim-identical`, `meta-<icc|exif|exif-prefix|xmp|all>`, `warn-truncated-<lossy|lossless|alpha>`.
- `tools/conformance/webp_ruling17.json` (Task 2): an object keyed by row (`a`-`p`, with `n-still`, `n-anim` for row (n)), each `{"expected": str, "libwebp": str, "source": "<libwebp file>:<function>", "probes": [ids], "verdict": "as expected" | "excluded" | "owner"}`; row `l` adds `"lastY": {"<probe id>": int}`; row `p` adds `"maxSide": {"vp8": int, "vp8l": int, "canvas": int}`; key `ruling14` holds `{"gif2webpLines": str, "verdict": "as expected" | "owner"}`.
- `conformance/webp/manifest.json` cases (the existing schema): a multi-frame case carries `frames` (`references/<id>-<k>.pam`), `loopCount` and `delayTicks` (`durationsMs[k] × 10_000`); a still carries one `reference`; a damaged case carries `warnings`; a refused file is `outcome: "refuse"` with `referenceMessage`. Task 3 writes every case with `"pending": "webp-codec#1: the decoder lands in Task 16"`; Task 16 removes every mark.
- `webp_encode_reference <case.json> <out.webp>` (Task 17; libwebp with the pinned optimized-routines, spec Ruling 12's configuration) — exit 0 writing the encode; `--version` prints `libwebp 1.6.0 optimized-routines <tag>`; `--log-maths <file>` appends one line per libm call `webp_maths_log.h` wraps, `<fn> <site> <arg-hex> [<arg2-hex>] <result-hex>` (`<site>` is `<libwebp path>:<line>`, e.g. `src/enc/quant_enc.c:212`; IEEE 754 bits, 16 lowercase hex digits each). Stage dumps, each writing `<out-prefix>.json` (and the named binary file) for one case: `--dump-vp8l <case.json> <out-prefix>` (Task 22: the crunch configuration libwebp keeps: `{"transforms": [names in order], "cacheBits", "histoBits", "groups", "transformBits", "refsSha256", "codeLengthsSha256", "entropySha256", "outputSha256"}`, where `entropySha256` is the SHA-256 of the bytes a fresh `VP8LBitWriter` holds after `EncodeImageInternal` alone writes into it and `VP8LBitWriterFinish` pads it to a byte, `refsSha256` hashes the backward references as `(kind, length, value)` triples of little-endian `int32`, and `codeLengthsSha256` the code lengths of every group's five codes in order, one byte each, and `<out-prefix>.argb`, the little-endian ARGB `EncodeImageInternal` receives); `--dump-vp8 <case.json> <out-prefix>` (Task 24: `{"yuvaSha256", "segments", "segmentMapSha256", "segmentParams": [...], "probas": [...] (the coefficient probabilities when the first coding pass starts), "firstPassModesSha256", "final": {"modesSha256", "probasSha256", "filterLevels", "sharpness", "partitionSizes"}}`); `--dump-alpha <case.json> <out-prefix>` (Task 26: `{"method", "filter", "payloadSha256"}`); `--selftest-bitwriter <seed>` and `--selftest-huffman <seed>` (Task 21) print one JSON line: the bytes of a seeded random `VP8PutBit`/`VP8PutBits`/`VP8PutSignedBits` sequence after `VP8BitWriterFinish`, and the lengths and codes `VP8LCreateHuffmanTree` builds for seeded histograms at limit 15 and 7. Fixtures the tests read are committed under `tests/Darkraise.Tests/Imaging/Codecs/WebP/stages/<case>.<vp8l|vp8|alpha>.json` (and `.argb`).
- `tools/conformance/webp_maths_log.h` (Task 17): force-included into libwebp's `src/enc`, `src/mux`, `src/utils` and `src/dsp` compiles of `webp_encode_reference`; logs only while `--log-maths` is open.
- `tools/conformance/webp_encode_files.json` (Task 17): `{"files": [{"path": "src/...c", "port": "<repository path of the C# port>" | null, "reason": str}], "maths": [{"site", "fn", "port": "WebPMath.<Fn>" | "exact", "unreachable": str|absent}], "sorts": [{"site", "call": "qsort" | "bsearch", "comparator", "totalOrder": true, "why"}], "records": {"kminKmax", "identicalMerge", "firstFrameCrop", "bgraImport": {"quote", "source": "<path>:<function>"}}}`.
- `tools/conformance/webp-encode-host/Program.cs` (Task 18, built by `generate.py`'s `encode_host` as `gif-encode-host` is): `stamp <case.json> <exif-out>` writes `ExifOrientation.Stamp` of the case's EXIF and orientation; `encode <case.json> <out.webp>` runs `WebPCodec.Encode`; `decode <in.webp> <out-prefix>` writes the managed decoder's frames as `webp_reference` does.
- `conformance/webp-encode/maths.log` (Task 18): the sorted unique `--log-maths` lines over every case; `source.json` gains `simdOnMatches` (bool) and `simdOnChecked` (ISO date) (Task 18).
- `natives.webp.build` in `tests/Darkraise.Benchmarks/rows.json` (Task 32): one shell string in the form of the `libjpeg-turbo` native's, run by `tools/benchmarks/run.py`'s `build_natives` with `{source}` and `{out}`: it fetches libwebp 1.6.0 and the optimized-routines release from the URLs of `conformance/webp-encode/source.json` `sources`, checks each against that file's SHA-256 with `sha256sum -c`, compiles libwebp with `-O2` and SIMD and run-time dispatch on (no `notes.simdOffFlags`), compiles optimized-routines' `exp.c`, `log.c`, `pow.c` and data files with `-O2 -ffp-contract=off`, and links `{source}` (`tools/benchmarks/webp_bench.c`) against both ahead of libm.
- Encode mismatch artifacts: the WebP encode theory writes `<id>.managed.webp` and `<id>.expected.webp` under `DARKRAISE_ENCODE_ARTIFACTS` (the test's temporary directory when unset) and fails with `first difference at byte <n> in chunk <fourcc> at <offset>`, adding `, partition <p>, macroblock <m>` inside a VP8 token partition from Task 25 on; `WebPEncodeCorpus` (`tests/Darkraise.Imaging.Testing/WebPEncodeCorpus.cs`) loads `encode.json` as `GifEncodeCorpus` does (Task 18).
- `conformance/webp-encode/encode.json` case: `{"id", "source": "sources/<name>.pam" | ["sources/<name>-<k>.pam", ...], "durationsMs": [...]|null, "options": {"lossless", "quality", "effort", "exact", "loopCount", "maxKeyframeDistance"}, "metadata": {"icc", "exif", "xmp"}|null, "orientation": int, "sha256", "pending": str|absent}` with `references/<id>.webp` libwebp's output. Case groups (prefixes): `size-<1x1|7x3|33x65>-`, `photo-<lossy|lossless>-q<0|25|50|75|90|100>-m<0-6>`, `pal<2|256>-`, `alpha-`, `exact-<0|1>-`, `anim-<sprite|pan|clear|identical|allsame|cropped-first>-k<0|1|3>`, `meta-`, `rgba-bgra-`. Task 18 writes every case with `"pending": "webp-codec#2: Task <23|25|26|27|28>"`, the task that turns it green.

**Bench (`tests/Darkraise.Benchmarks`):** native `webp` (`tools/benchmarks/webp_bench.c`, the command-line and output protocol of `png_bench.c`, libwebp SIMD on, linked with the pinned optimized-routines); rows `webp.decode.lossy`, `webp.decode.lossless`, `webp.decode.alpha`, `webp.decode.anim`, `webp.encode.lossy`, `webp.encode.lossless` (quality 75, effort 4), corpus `benchmark.webp`, `compare` `exact`, `bar` 2.0, `gated` false.

**Fuzz:** target `webp-decode` (`tests/Darkraise.Imaging.Testing/Fuzzing/WebPDecodeTarget.cs`, asset `fuzz.webp-decode`, store `tests/assets/verification/fuzz/webp-decode/`): a selector byte then the file; `selector % 2 == 0` runs `DecodeFrames` over every frame, odd runs `Decode` of frame `(selector / 2) % FrameCount`; limits start from `gif-decode`'s. Seams as `GifDecodeTarget` has them: `internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec)` and `[ThreadStatic] internal static Action<string, int>? RunHook`.

**NativeAOT checks (`tests/Darkraise.AotTests/Modules/CodecChecks.cs`):** `("Imaging/Codecs/WebP", "WebP identify reads a still and an animation")` and `typeof(WebPCodec)` in `CodecChecks.Codecs` (Task 5), `("Imaging/Codecs/WebP", "WebP lossy, alpha, lossless and animated decode")`, `("Imaging/Codecs/WebP", "WebP encodes give pinned hashes")` (Task 34); decode SIMD kernel checks `("Imaging/Codecs/WebP", "simd Vp8Dsp.<Method>")` and `("Imaging/Codecs/WebP", "simd Vp8Upsampler.<Method>")` in `tests/Darkraise.AotTests/Modules/SimdChecks.WebP.cs`, each listed in `CheckRegistryTests`' `PrimitiveSimdChecks` (Task 14).

## Assumptions (evidence)

- The riskiest assumption (a C# port of libwebp 1.6.0's encoders is byte-identical on every CI leg) — unverified — Task 19 verifies the maths bit for bit on every call the reference makes over the encode corpus before any encoder is ported, and Tasks 23 and 25 end with byte identity on a lossless and a lossy encode; each stops the run for the owner (`scripts/auto-run stop --reason`) if it cannot be reached.
- Spec Ruling 13 compiles optimized-routines into `webp_reference` too; the plan links it only where a libm transcendental is reached (the encode reference and the bench), because libwebp's decode path calls none — unverified — Task 1's integration test asserts `nm -u webp_reference` lists no `exp`, `log` or `pow`; if it lists one, the ledger records it and Task 17 (which pins optimized-routines) links the pin into `webp_reference` too, as the spec says.
- A direct `cc` build for baseline x86-64 defines `__SSE2__`, so the CMake option `WEBP_ENABLE_SIMD=OFF` that spec Ruling 11 names has no direct equivalent; which flags keep libwebp 1.6.0's SSE2 paths out is unverified — Task 1 quotes `src/dsp/cpu.h` and records them in `source.json` `notes.simdOffFlags`.
- libwebp 1.6.0 is the newest tag (`git ls-remote --tags https://github.com/webmproject/libwebp.git`, 2026-12-05). Its run-time dispatch switch (`cwebp -noasm`'s mechanism), gif2webp's loop arithmetic, `WebPAnimEncoder`'s sanitizer, the demuxer's verdicts and the animation encoder's canvases are from memory (Fable, inference) — unverified — Tasks 1, 2 and 17 quote each from the source.
- `BoolDecoder` exposes only `Overrun` and is a `ref struct` over one span (`src/Darkraise/IO/Compression/BoolDecoder.cs:11-25`, read 2026-12-05), so Task 9 adds the bit count and the resumable state.
- `ExportService` builds the carried metadata from EXIF, XMP and IPTC only (`src/Darkraise/Imaging/Formats/Export/ExportService.cs:221-225`, read 2026-12-05); ICC on export is deferred (register row 7).
- `generate.py --materialize` refuses a case with frame references (`tools/conformance/generate.py:329-333`, read 2026-12-05); Task 4 adds per-frame hashes or excludes the suite's animated files.
- A frames manifest row needs `loopCount` and `delayTicks` (`tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs:67-68`, read 2026-12-05).
- `ModuleGuardTests.cs:18` and `aot-matrix.acceptance.cs:1398` allowlist `Imaging/Codecs/WebP` as options-only ("the codec's epic removes the entry"), and `ModuleGuardTests.Every_codec_in_core_is_checked` fails for any `IImageCodec` that `CodecChecks.Codecs` does not list (`ModuleGuardTests.cs:85-99`, read 2026-12-05); a covered folder that keeps its allowlist entry is itself a problem (`ModuleGuard.cs:49-50`). So Task 5, which creates `WebPCodec`, adds its first check and removes both entries.
- `ExportService` already carries EXIF and XMP and warns for IPTC through `MetadataSupport` for every codec (`ExportService.cs:218-229`, `263-280`, read 2026-12-05), so Task 30 adds tests and corrects documentation there, not export code.
- `ImageCompare.Ssim` is an 11×11 Gaussian SSIM on Rec.709 luma (`tests/Darkraise.Imaging.Testing/ImageCompare.cs:87-98`, read 2026-12-05), not A18's 8×8 BT.601 definition, so Task 31 adds `LumaSsim`.
- `BoolEncoder` is `internal sealed class BoolEncoder(IBufferWriter<byte> output)` and `HuffmanCodeBuilder` `internal static class`, neither `partial` (`src/Darkraise/IO/Compression/BoolEncoder.cs:13`, `HuffmanCodeBuilder.cs:5`, read 2026-12-05), so Task 21 adds the `partial` keyword to each declaration, the only edit to those two files.
- Generated corpora (register `storage` `generated`) are rebuilt by `portable-tests.yml`'s materialize step for every such asset (`.github/workflows/portable-tests.yml:80-88`), so `webp-suite` needs only the fetch cache Task 36 adds.
- `ExportServiceTests.ExportAsync_WebP_ThrowsCodecUnavailable` (`tests/Darkraise.Tests/Imaging/Formats/ExportServiceTests.cs:215`) asserts the unavailable path on the default registry; Task 20, whose `Capabilities` gain `Encode`, changes it to a registry without WebP.
- The full core suite has no passing row in `.dforge/suites.tsv` for the Integration check's key (last three runs exit 1 in 575-825 s, read 2026-12-05), so the Task check is rule 4.
- Baseline failures (the suite's state before this branch changed code): the last full core run, at `f101620fa` (an ancestor of this branch's HEAD; `.dforge/suites/1796455356-1659664.log`, read 2026-12-05), reports `total 22930 failed 1`, the one failure `Darkraise.Tests.Data.DataContextSavingAcceptance.a24_publishing_the_data_test_app_with_native_aot_reports_zero_trim_and_aot_warnings`; the framework host passed 4220 of 4220. Every run expected to pass the full core suite (Tasks 16 and 30, the Integration check) passes except that test; any other failure is a regression of this branch, and a failure of that test is a finding for the owner, not an edit (Global Constraints: foreign tests). From Task 33 until Task 36 takes the `webp-decode` campaign, fuzz-floor gate tests that read the live store (`tools/gates/fuzz_floor.py`) may also fail with `webp-decode: below floor`, as the GIF epic's did; Task 36 re-runs them.
- No `campaigns.jsonl` line lists `BoolDecoder.cs`, `BoolEncoder.cs`, `HuffmanCodeBuilder.cs`, `HuffmanDecodeTable.cs` or `LsbBitReader.cs` (Fable, 2026-12-05); Tasks 9 and 21 check again before changing them.
- The encoder has no vector path in this epic: the bench rows are not gated (bar 2.0, `gated` false), so R4 does not need one; A26's kernel checks cover the decode kernels of Task 14.
- The Win32UI and editor tests run only on the `windows=true` dispatch of Task 36; Task 30 relies on that dispatch for them.
- Callers of the four old public types in darkfoto and the modder are unverified (no checkout on this host); the owner chose removal now (Decision 25), and `CHANGELOG.md` names the replacement.
- Early CI: the owner chose "No early run" at the spec review (2026-12-05), so the header has no `Early CI:` line.
- Plan review round 1 (2026-12-05, `dforge:judge-opus`; the panel returned no list: agy quota, codex off) scored executability 11, coherence 12 and assumptions 12, borderline: every one of its 12 Important findings was fixed in place (class-name test filters, `simd ` check names, the decoders' `cutOff` contract, one owner per container writer, Task 29's paths and `RiffKit.cs`, the baseline failure, the SIMD-off flags, `entropySha256`, committed YUV hashes, the `Array.MaxLength` row, the `--dump-mb0`/`--dump-yuv` options), with the Task 32 bench-native build moved into `rows.json`; no second round runs, because the review rule runs one only after a Critical finding or a score of 8 or below.

## Task index

1. WebP reference build and decode reference tool
2. Ruling 17 record from libwebp
3. The conformance/webp corpus
4. The conformance/webp-suite corpus
5. Chunk walk, structural warnings and Identify
6. Metadata in the walk
7. VP8L entropy decoding
8. VP8L transforms and cut lossless stills
9. BoolDecoder bit count and resumable state
10. VP8 header, modes and tokens
11. VP8 reconstruction and loop filters
12. Fancy upsampling and cut lossy stills
13. ALPH decoding
14. Decode vector kernels
15. Compositing, frame recovery and the decode entry points
16. Decode conformance, limits, concurrency and engine open
17. Encode reference, optimized-routines pin and the closed file list
18. The conformance/webp-encode corpus and its theory
19. Deterministic maths port and its bit-for-bit probe
20. Encoder options, Encode entry checks and the test reader
21. libwebp bit writer and Huffman code partials
22. VP8L encoder: entropy and backward references
23. VP8L encoder: transforms, Exact and lossless identity
24. VP8 encoder: colour conversion, analysis and mode decision
25. VP8 encoder: tokens, filters and lossy identity
26. ALPH encoding and lossy-with-alpha
27. Still assembly: VP8X and metadata chunks
28. Animation encoder
29. Removal of the old WebP API
30. Default registry, export and the test inventory
31. Benchmark corpus benchmark.webp and the size targets
32. Bench rows and the webp native
33. Fuzz target webp-decode
34. NativeAOT checks
35. Documentation, notices and the origin-header guard
36. CI evidence: push, references, Windows, macOS, AOT, corpus, bench and fuzz

---

### Task 1: WebP reference build and decode reference tool

**Files:**
- Create: `tools/conformance/webp_reference.c`
- Create: `tests/assets/verification/conformance/webp/source.json`
- Modify: `tools/conformance/generate.py` (`FORMATS`, the `libwebp` build recipe, `--tools`, `--build-only`)
- Test: `tools/tests/test_webp_generate.py`

**Interfaces:**
- Consumes: none.
- Produces: Contracts › Tools: the `libwebp` recipe, `webp_reference`, `FORMATS` entries `webp` and `webp-suite`.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_webp_generate.py::test_formats_entries` (unit): asserts `generate.FORMATS["webp"] == {"source": "webp_reference.c", "build": "libwebp", "tolerance": "conformance/webp", "kind": "decode"}` and that `webp-suite` names the same build; fails today because the entries do not exist.
- `...::test_build_only_refuses_other_recipes` (unit): `generate.py --build-only jpeg` exits 2 with the message naming `libpng-apng`, `libnsgif-giflib`, `libwebp` and `libwebp-optroutines`; fails today because the message lists two recipes.
- `...::test_libwebp_build_flags` (unit): the recipe's compile command for a fake source holds `-O2`, `-ffp-contract=off`, every flag of `source.json` `notes.simdOffFlags` (a non-empty list) and no `-march`; fails today because the recipe does not exist.
- `...::test_reference_decodes_a_still_and_an_animation` (integration, skipped unless `WEBP_REFERENCE` names a built tool): given a 2×2 lossless still and a 2-frame animation written by the pinned `cwebp`/`img2webp`, asserts exit 0, one and two PAMs with `MAXVAL 65535`, and the JSON line's `frames`, `loopCount` and `durationsMs`; `nm -u` of the tool lists none of `exp`, `log` and `pow` (the decode path makes no call the optimized-routines pin of spec Ruling 13 would change); fails today because the tool does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_webp_generate -v`
Expected: FAIL (`KeyError: 'webp'`).

- [ ] **Step 3: Implement**

1. Fetch `libwebp-1.6.0.tar.gz` and record its SHA-256 in `source.json` `sources` (`url`, `sha256`, `licence` `BSD-3-Clause`, `mirror` the git tag).
2. Read `src/dsp/cpu.h` (and `cmake/cpu.cmake` for what `WEBP_ENABLE_SIMD=OFF` does) in the 1.6.0 archive; record under `source.json` `notes.simdOffFlags` the compiler flags that keep every `WEBP_USE_SSE2`/`WEBP_USE_SSE41`/`WEBP_HAVE_*` path out of a direct `cc` build on x86-64, where the compiler defines `__SSE2__` (for example `-mno-sse4.1` or the macro `cpu.h` tests), quoting the `cpu.h` lines in `notes.simdOffQuote`; the recipe passes exactly those flags. If no flag can keep SSE2 out on x86-64, record that, keep the run-time switch of the next step as the only one, and state it in the ledger as a ruling (the reference still runs one deterministic path).
3. The `libwebp` recipe compiles `src/{dec,demux,dsp,utils,enc,mux,sharpyuv}` and `imageio`/`examples` objects the tools need with `cc -O2 -ffp-contract=off` plus `notes.simdOffFlags`, archives the libwebp objects with `ar rcs` into `libwebp.a` (so a link map lists only the objects a tool pulls in), and links the tools against it; quote in `source.json` `notes` the 1.6.0 mechanism that turns run-time CPU dispatch off (`VP8GetCPUInfo` set to NULL, as `cwebp -noasm` does) and apply it in `webp_reference.c`'s `main` before any decode.
4. `webp_reference.c` implements Contracts' protocol, including `--incremental` (feed `WebPIDecode` the whole cut input, write rows `< last_y`, zero the rest) and the exit-2 message.
5. Build `cwebp`, `img2webp`, `gif2webp` and `dwebp` from the same archive for Tasks 2-4.

- [ ] **Step 4: Run test to verify it passes**

Run: `export TMPDIR=$HOME/.cache/darkraise-tmp; mkdir -p $TMPDIR; timeout 1800 python3 tools/conformance/generate.py --build-only webp && WEBP_REFERENCE=<printed path> timeout 300 python3 -m unittest tools.tests.test_webp_generate -v`
Expected: PASS, the integration test run, not skipped.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/generate.py tools/conformance/webp_reference.c tools/tests/test_webp_generate.py tests/assets/verification/conformance/webp/source.json
git commit -m "test(webp): build the libwebp 1.6.0 reference"
```

### Task 2: Ruling 17 record from libwebp

**Files:**
- Create: `tools/conformance/webp_generate.py` (`--probes`)
- Create: `tools/conformance/webp_ruling17.json`
- Modify: `tests/assets/verification/conformance/README.md` (`### WebP: Ruling 17 record`)
- Test: `tools/tests/test_webp_ruling17.py`

**Interfaces:**
- Consumes: Contracts › Tools: `webp_reference`, the `libwebp` recipe (Task 1).
- Produces: Contracts › Tools: `webp_generate.py --probes`, `webp_ruling17.json`.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_webp_ruling17.py::test_every_row_recorded` (unit): loads `webp_ruling17.json`, asserts keys `a`-`m`, `n-still`, `n-anim`, `o`, `p` and `ruling14`, each with non-empty `expected`, `libwebp`, `source` and a `verdict` in the three allowed values, and that every probe id listed exists in `webp_generate.py --probes`' `cases.json`; fails today because neither file exists.
- `...::test_probes_are_deterministic` (unit): two runs of `webp_generate.py --probes --out <d>` give byte-identical files; fails today.
- `...::test_record_matches_reference` (integration, skipped unless `WEBP_REFERENCE` is set): reruns `webp_reference` (with `--incremental` for row (l)) on every probe and asserts the outcome (exit code, frame count, `lastY`) equals the record's `libwebp` field; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_webp_ruling17 -v`
Expected: FAIL (file not found).

- [ ] **Step 3: Implement**

1. `webp_generate.py --probes`: one probe per case of spec Ruling 17 rows (a)-(p) (row (l): a cut at each listed point of a still and of an animation; row (m): a short VP8L stream, an invalid VP8L code, a VP8 partition whose last boolean needs its final byte; row (n): the still and animation cases; row (o): each listed structural defect in frame 2 of 3; row (p): a VP8L side of 16,384 and a canvas side of 16,384), RIFF framing by a Python writer so sizes and pads are exact.
2. Run `webp_reference` on each; read the libwebp function that decides it; write the row. Row (p) records `maxSide`. `ruling14` quotes `examples/gif2webp.c`'s loop-count lines.
3. Restate the table in the README.
4. Exit rule: any row whose `libwebp` differs from `expected`, other than the animation rows of (n) that the spec pre-rules as `excluded`, and a `ruling14` that disagrees with spec Ruling 14, gets verdict `owner` and stops the run: `scripts/auto-run stop --reason "Ruling 17 row <r>: libwebp <answer>"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `WEBP_REFERENCE=<path> timeout 600 python3 -m unittest tools.tests.test_webp_ruling17 -v`
Expected: PASS; no verdict `owner`.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/webp_generate.py tools/conformance/webp_ruling17.json tools/tests/test_webp_ruling17.py tests/assets/verification/conformance/README.md
git commit -m "test(webp): record libwebp's Ruling 17 answers"
```

### Task 3: The conformance/webp corpus

**Files:**
- Modify: `tools/conformance/webp_generate.py` (matrix groups)
- Modify: `tools/conformance/generate.py` (`webp` decode generation, 4 MiB cap)
- Create: `tests/assets/verification/conformance/webp/manifest.json` (with `cases/` and `references/` beside it)
- Create: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPManifestGuardTests.cs`
- Modify: `tests/assets/verification/register.json` (asset `conformance.webp`, storage `lfs`, gate `commit`)
- Modify: `tests/assets/verification/tolerances.json` (`conformance/webp` at zero)
- Modify: `tools/gates/conformance_pending.py` (`webp` → `src/Darkraise/Imaging/Codecs/WebP/`)

**Interfaces:**
- Consumes: Contracts › Tools: `webp_ruling17.json`, `webp_reference` (Tasks 1-2).
- Produces: Contracts › Tools: `conformance/webp/manifest.json` with pending marks.

**Items:** 1
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `WebPManifestGuardTests.cs::Every_group_has_a_case` (unit, theory over Contracts' `webp_generate.py` prefixes and every Ruling 17 row whose verdict is `as expected`): asserts at least one manifest case id starts with the prefix or is the row's probe; fails today because the manifest does not exist.
- `...::Damaged_cases_carry_only_decodable_warnings` (unit): every case with `warnings` is a still whose `expect` is `decode`; every `excluded` entry of `source.json` has a non-empty `reason` and a `register` field holding a row number that `docs/dforge/registers/2026-12-05-webp-codec.md` lists; fails today.
- `...::Frames_rows_carry_delay_ticks` (unit): every `frames` case has `loopCount` and `delayTicks` equal to `durationsMs × 10,000`; fails today.
- `tools/tests/test_webp_generate.py::test_corpus_under_cap` (unit): the generated directory is at most 4,194,304 bytes (`source.json` `byteCap`); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPManifestGuard"`
Expected: FAIL (manifest missing).

- [ ] **Step 3: Implement**

1. Add the matrix groups of Contracts to `webp_generate.py` from small synthetic sources (deterministic gradients and noise from a fixed seed).
2. `generate.py webp`: generate, reference each case (`--incremental` where `incremental`), write the manifest with `pending` marks, `delayTicks`, `warnings`, `refuse` outcomes, and fail over `byteCap`.
3. Register the asset, the tolerance row and the pending-gate mapping. Add the `webp` corpus to `.gitattributes` LFS patterns as the GIF corpus is.
4. For each `excluded` entry of `source.json` (the damaged animations libwebp refuses, Ruling 17 (n)), add its register row: `bash <plugin-root>/scripts/register add docs/dforge/registers/2026-12-05-webp-codec.md "<case id>: excluded from conformance/webp, <reason>" --assigned docs/dforge/plans/2026-12-05-webp-codec.md --acceptance "its hand-computed test" --state planned`, and write the row's number into the entry's `register` field.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3600 python3 tools/conformance/generate.py webp && timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPManifestGuard|FullyQualifiedName~Conformance" && timeout 300 python3 -m unittest tools.tests.test_webp_generate -v`
Expected: PASS; the conformance theory skips every `pending` case.

- [ ] **Step 5: Commit**

```bash
git add tools tests/assets/verification tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPManifestGuardTests.cs .gitattributes
git commit -m "test(webp): generate the conformance/webp corpus"
```

### Task 4: The conformance/webp-suite corpus

**Files:**
- Modify: `tools/conformance/generate.py` (`webp-suite`: fetch by commit, md5 cross-check, `materialize` per-frame hashes)
- Create: `tests/assets/verification/conformance/webp-suite/` (`manifest.json`, `source.json`)
- Modify: `tests/assets/verification/register.json` (asset `conformance.webp-suite`, storage `generated`, gate `nightly`)
- Modify: `tools/gates/conformance_pending.py` (`webp-suite`)
- Test: `tools/tests/test_webp_suite.py`

**Interfaces:**
- Consumes: Contracts › Tools: `webp_reference` (Task 1).
- Produces: the `conformance/webp-suite` manifest.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_webp_suite.py::test_fetch_failure_is_distinct` (unit): with the fetch stubbed to fail, generation exits non-zero with a message holding the URL and the expected SHA-256 and the word `fetch`, not `conformance`; fails today.
- `...::test_md5_mismatch_stops` (unit): with one stubbed `dwebp` output differing from `libwebp_tests.md5`, generation exits non-zero naming that file and the output format; fails today.
- `...::test_materialize_frames` (unit): a manifest case with `frames` and per-frame `frameSha256` materializes every frame file; one without hashes is refused with the existing message; fails today because `materialize` refuses every `frames` case.
- `...::test_byte_cap_and_pixel_bound` (unit): `source.json` has `byteCap`; a stubbed file over 16 Mi pixels lands in `excluded` with a reason; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_webp_suite -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Fetch the 131 `.webp` files of libwebp-test-data at commit `06ddd96e276c2c638a72d39d3c0f340afd61978c` from `chromium.googlesource.com/webm/libwebp-test-data`; record each SHA-256 in the manifest and the provenance in `source.json`; never commit the files.
2. Cross-check: `dwebp` of each file listed in `libwebp_tests.md5` in the format its sum was made from (`-pam` or `-ppm`; record which in `source.json`) equals the sum.
3. List the animated and largest files; animated files get `frameSha256` per frame; files over 16 Mi pixels go to `excluded` with a register row each (`scripts/register add docs/dforge/registers/2026-12-05-webp-codec.md "<file>: excluded from webp-suite, over 16 Mi pixels" --state deferred`).
4. `byteCap`: measure the generated directory and set the cap to that size plus a quarter.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_webp_suite -v && timeout 3600 python3 tools/conformance/generate.py webp-suite`
Expected: PASS; the cross-check passes for every listed file.

- [ ] **Step 5: Commit**

```bash
git add tools tests/assets/verification/conformance/webp-suite tests/assets/verification/register.json
git add -f docs/dforge/registers/2026-12-05-webp-codec.md
git commit -m "test(webp): add the libwebp-test-data suite"
```

### Task 5: Chunk walk, structural warnings and Identify

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPChunkWalker.cs`
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPFile.cs`
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPCheckpoints.cs`
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (Sniff, Capabilities, Identify; decode members throw `NotSupportedException` until Task 15)
- Create: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPStreamBuilder.cs`
- Create: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs`
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (`typeof(WebPCodec)` in `Codecs`, the identify check)
- Modify: `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` and `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs` (drop the `Imaging/Codecs/WebP` allowlist entries; `Every_codec_in_core_is_checked`'s expected list gains the WebP line)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPChunkWalkerTests.cs`

**Interfaces:**
- Consumes: Task 2's record (rows (a)-(f), (h), (i), (k), (l), (n), (o), (p)).
- Produces: Contracts › Internal decode units: `WebPChunkWalker.Walk`, `WebPFile`, `WebPFrameRecord`, `WebPCheckpoints`; the warning code `webp.truncated`; the acceptance file.

**Items:** 1, 3
**Depends on:** Task 3
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `WebPChunkWalkerTests.cs::Walk_records_frames` (unit): a builder animation of three ANMF frames (rectangles (0,0,4,4), (2,2,3,5), (0,6,1,1), durations 0, 1 and 16,777,215 ms, blend/dispose pairs (1,0), (0,1), (1,1), frame 1 with ALPH, frame 2 lossless) gives each `WebPFrameRecord` field equal to those values and offsets equal to the builder's; fails today because `WebPChunkWalker` does not exist.
- `...::Identify_reports_animation_loop_and_still` (unit, theory): ANIM loop 0, 1, 65,535 → `Animation.LoopCount` equal; a simple-format lossy still and a VP8X still → `FrameCount` 1, `Animation` null, `PixelFormat` `Rgba8`, `BitsPerSample` 8; an animation flag with one frame → `FrameCount` 1 with `Animation` set; fails today because `WebPCodec` does not exist.
- `...::Truncation_points` (unit, theory over Task 2's row (l) record): each cut point gives the record's frame count and exactly one `webp.truncated` whose message is `the input ends at byte <offset> inside <fourcc>`; a still or frame 0 cut before its bitstream header → `MalformedFileException`; fails today.
- `...::Refusals` (unit, theory): not `RIFF`…`WEBP`, a cut VP8X, no image chunk, row (e)'s canvas mismatch, each row (o) defect in frame 2 → `MalformedFileException`; a VP8 inter frame, VP8 version 4 and VP8L version 1 → `UnsupportedFormatException`; fails today.
- `...::Silent_recoveries` (unit, theory over rows (a), (b), (c), (i), (n-still)): bytes past the RIFF size, an odd chunk with and without its final pad, an unknown chunk at the top level and inside ANMF, a duplicate ANIM, an overrunning EXIF after a still's image → no warning and the record's frames; fails today.
- `...::Limits_before_allocation` (unit, theory): frame `MaxFrames + 1` → `ImageLimitExceededException`; more chunks than `4 × MaxFrames + 1,024` → `ImageLimitExceededException`; a canvas past `MaxWidth` and a frame past `MaxPixels` → `ImageLimitExceededException` with no `AllocationHook` request over 1 KiB before the throw; `MaxFrames` = `int.MaxValue` gives a cap of `int.MaxValue`; a side over row (p)'s `maxSide` → as the record; fails today.
- `...::Walk_checks_cancellation` (unit): with `WebPCheckpoints.Hook` recording `Walk`, 5,000 unknown chunks give a check at chunk 4,096 and a 3 MiB file of large chunks a check at least every 1 MiB; a token cancelled at the first check ends `Walk` with `OperationCanceledException` and no later check; fails today.
- `...::Identify_reads_no_bitstream` (unit): `Identify` of a 3-frame animation leaves `WebPCodec.BitstreamDecodersCreated` at 0 (the counter is declared here and incremented by Tasks 7, 10 and 13); fails today.
- `webp-codec.acceptance.cs`: every fact skipped by its filling task (Contracts).
- `ModuleGuardTests.Every_codec_in_core_is_checked` and `a12_the_real_folders_are_covered` (existing): fail as soon as `WebPCodec` exists, until `CodecChecks.Codecs` lists it, the identify check of Contracts covers `Imaging/Codecs/WebP`, both allowlist entries are gone, and the second assertion's expected list also holds `Darkraise.Imaging.Codecs.WebP.WebPCodec: no codec check lists this codec`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: FAIL (does not compile until the types exist, then fails per contract).

- [ ] **Step 3: Implement**

1. `WebPStreamBuilder`: a fluent writer of RIFF/WEBP, VP8X with flags, ICCP, ANIM, ANMF with sub-chunks, ALPH, VP8 and VP8L chunks holding supplied bitstreams or minimal valid headers, EXIF, XMP, unknown chunks, odd sizes with or without pads, and truncation at any byte; it records each chunk's offset.
2. `WebPChunkWalker.Walk` by spec §3 Chunk walk over `RiffReader` with Contracts' limits: the recovery contract around `RiffReader.IsTruncated` (read the cut chunk's header itself), Ruling 17's rows as recorded, the bitstream header parse that sizes each frame, `CheckImage` on canvas and frames, the frame list grown as met, the checkpoint cadence of spec §4 (1 MiB, 4,096 chunks).
3. `WebPCodec`: `Sniff`, `Capabilities`, `Identify` from the walk.
4. The acceptance file with all 36 facts skipped.
5. The AOT identify check (a builder still and a two-frame animation: `FrameCount`, `Animation`, size), `typeof(WebPCodec)` in `CodecChecks.Codecs`, and the two allowlist entries removed (Contracts › NativeAOT checks).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~WebPCodecAcceptanceTests|FullyQualifiedName~ModuleGuard|FullyQualifiedName~AotMatrixAcceptanceTests|FullyQualifiedName~CheckRegistry"`, then `tools/warnings.sh core`
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot
git commit -m "feat(webp): walk WebP chunks and identify frames"
```

### Task 6: Metadata in the walk

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPChunkWalker.cs` (ICCP, EXIF, XMP, orientation)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (`MetadataSupport`, `Identify`'s metadata)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPMetadataTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPChunkWalker`, `WebPFile` (Task 5).
- Produces: `WebPFile.Icc`, `Exif`, `Xmp`, `Orientation`.

**Items:** 1
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `WebPMetadataTests.cs::Chunks_reported_byte_exact` (unit): a VP8X file with ICCP, EXIF and XMP gives `ImageInfo` ICC, EXIF and XMP equal to the payloads; an EXIF payload starting `Exif\0\0` is reported without those six bytes (row (j)); fails today because the walker skips them.
- `...::Orientation_from_exif` (unit, theory): EXIF with tag 0x0112 = 1-8 (both byte orders) → `Orientation` equal; no EXIF → 1; fails today.
- `...::Duplicates_first_kept` (unit): two XMP chunks → the first reported, and no `AllocationHook` request over 1 KiB for the second (row (i)); fails today.
- `...::Metadata_limit` (unit): ICC, EXIF and XMP together past `MaxMetadataBytes` → `ImageLimitExceededException` before any buffer of their size (`AllocationHook`); fails today.
- `...::Cut_metadata_kept_out` (unit): the input ending inside an EXIF chunk reports no EXIF and one `webp.truncated` (A35's metadata half); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPMetadata"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The walk keeps the first ICCP, EXIF and XMP, charging their declared sizes against `MaxMetadataBytes` before reading; strips `Exif\0\0`; reads tag 0x0112 as `PngCodec` reads it.
2. `MetadataSupport` = `IccProfile | Exif | Xmp`; `Identify` reports them.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP
git commit -m "feat(webp): read ICC, EXIF and XMP chunks"
```

### Task 7: VP8L entropy decoding

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LDecoder.cs` (port of `src/dec/vp8l_dec.c`: header, Huffman groups, entropy image, LZ77, colour cache)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LDecoderTests.cs`

**Interfaces:**
- Consumes: `HuffmanDecodeTable`, `LsbBitReader` (unchanged), `WebPCheckpoints` (Task 5).
- Produces: Contracts › `Vp8LDecoder.Decode`, `Vp8LDecodeMode` (no transforms yet: an image with a transform bit throws `NotSupportedException` until Task 8).

**Items:** 1, 3
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `Vp8LDecoderTests.cs::Decodes_libwebp_lossless_without_transforms` (unit, theory over the `lossless-cache<0|4|10>` and `size-` cases whose VP8L header has no transform, read from `conformance/webp`): the ARGB output equals the case's reference PAM converted to ARGB; fails today because `Vp8LDecoder` does not exist.
- `...::Invalid_code_and_short_data` (unit, theory over row (m)'s probes): an invalid Huffman code and a stream ending early inside a complete chunk → `MalformedFileException`; fails today.
- `...::Huffman_group_bound_before_building` (unit): a hand-built header declaring 65,536 groups under `MaxDecompressedBytes` 1 MiB → `ImageLimitExceededException` before any table allocation over 1 KiB (`AllocationHook`); the bound derives from `HuffmanDecodeTable`'s 10-bit primary table; fails today.
- `...::Checks_cancellation` (unit): with `WebPCheckpoints.Hook` recording, a 64×64 image gives a `Vp8LRows` check every 16 rows and a 300-group image a `Vp8LGroups` check at group 256; a token cancelled at the first check ends the decode with `OperationCanceledException`; fails today.
- `...::AlphaGreen_mode` (unit): `Vp8LDecodeMode.AlphaGreen` over a header-less stream decodes the green channel of a known 3×3 image; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8LDecoder"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port `vp8l_dec.c`'s header, `ReadHuffmanCodes` (building tables with `HuffmanDecodeTable`), entropy image, `DecodeImageData` with LZ77 distance mapping and the colour cache, charging buffers against `MaxDecompressedBytes` as each is sized (spec §4), with the origin header of Global Constraints.
2. Increment `WebPCodec.BitstreamDecodersCreated` on construction.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP
git commit -m "feat(webp): decode VP8L entropy-coded images"
```

### Task 8: VP8L transforms and cut lossless stills

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LTransforms.cs` (port of `dsp/lossless.c`'s inverse transforms and `vp8l_dec.c`'s transform reading)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/Vp8LDecoder.cs` (transforms, rows decoded at a cut)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LTransformTests.cs`

**Interfaces:**
- Consumes: Contracts › `Vp8LDecoder` (Task 7).
- Produces: `Vp8LDecoder.Decode` complete, `rowsDecoded` for a cut stream.

**Items:** 1
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `Vp8LTransformTests.cs::Every_lossless_case_decodes` (unit, theory over every `lossless-` and `size-` case of `conformance/webp` with a VP8L image): output equals the reference; fails today because transforms throw `NotSupportedException`.
- `...::Each_predictor_mode` (unit, theory over modes 0-13): a hand-built 4×4 predictor image with one mode gives hand-computed ARGB; fails today.
- `...::Colour_indexing_bundling` (unit, theory over palette sizes 2, 4, 16, 256): a hand-built bundled image gives the palette colours at the hand-computed positions; fails today.
- `...::Cut_lossless_still_rows` (unit, theory over the `warn-truncated-lossless` cases and row (l)'s VP8L cut probes): with `cutOff` true, `rowsDecoded` equals the record's `lastY`; the same input with `cutOff` false → `MalformedFileException`; fails today.
- `...::Transform_cancellation` (unit): a 64-row predictor image gives a `Vp8LTransform` check every 16 rows; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8LTransform"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port transform reading and the inverse predictor (14 modes), cross-colour, subtract-green and colour indexing with pixel bundling, applied in libwebp's order row-batch by row-batch as `vp8l_dec.c` does, so a cut stream yields the rows libwebp's incremental decoder reports.
2. Transform data is charged as sized (spec §4).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP
git commit -m "feat(webp): invert VP8L transforms"
```

### Task 9: BoolDecoder bit count and resumable state

**Files:**
- Modify: `src/Darkraise/IO/Compression/BoolDecoder.cs` (`BitsConsumed`, `BoolDecoderState`, `Save`, the resuming constructor)
- Test: `tests/Darkraise.Tests/IO/Compression/BoolDecoderStateTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs` (one row)

**Interfaces:**
- Consumes: none.
- Produces: Contracts › `BoolDecoder` additions.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `BoolDecoderStateTests.cs::Resumed_decoder_continues_identically` (unit): over 4 KiB of random bytes with random probabilities, decoding 1,000 booleans, `Save()`, constructing a new decoder from the same span and the state, then 2,000 more gives the same 3,000 booleans as one uninterrupted decoder; fails today because `Save` does not exist.
- `...::BitsConsumed_counts_shifted_bits` (unit): after reading known literals from a hand-computed RFC 6386 stream, `BitsConsumed` equals the hand-computed count; fails today.
- `shared-codec-primitives.acceptance.cs` (one new `[Fact]` in `SharedCodecPrimitivesAcceptanceCompression`, beside the `RfcBoolDecoder` rows): over the same random streams those rows use, a `BoolDecoder` rebuilt from `Save()` after every 7th boolean gives exactly `RfcBoolDecoder`'s booleans and the same final `Overrun`; fails today because `Save` does not exist. The existing overrun rows stay as they are and keep passing.
- Before editing, run `rg -l 'BoolDecoder.cs' tests/assets/verification/fuzz/*/campaigns.jsonl` and record any target in the ledger.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~BoolDecoder"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. Count bits shifted out in the normalisation loop; `Save` copies position, range, value, bit count and `Overrun`; the resuming constructor restores them over the given span. The JPEG/VP8 callers stay unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~BoolDecoder|FullyQualifiedName~SharedCodecPrimitivesAcceptance"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/BoolDecoder.cs tests/Darkraise.Tests/IO/Compression/BoolDecoderStateTests.cs tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs
git commit -m "feat(io): let BoolDecoder save and resume"
```

### Task 10: VP8 header, modes and tokens

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Decoder.cs` (port of `vp8_dec.c`, `tree_dec.c`, `quant_dec.c`: frame header, segment and filter headers, partitions, intra modes, coefficient tokens, dequantisation)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Tables.cs` (probability and quantiser tables)
- Modify: `tools/conformance/webp_reference.c` (`--dump-mb0`)
- Create: `tests/Darkraise.Tests/Imaging/Codecs/WebP/vp8-mb0.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8DecoderHeaderTests.cs`

**Interfaces:**
- Consumes: Contracts › `BoolDecoder` additions (Task 9), `WebPCheckpoints` (Task 5).
- Produces: `Vp8Decoder.ReadHeader`, `Vp8FrameHeader`, per-macroblock modes and dequantised coefficients consumed by Task 11.

**Items:** 1, 3
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `Vp8DecoderHeaderTests.cs::Header_fields` (unit, theory over `lossy-seg<1-4>`, `lossy-filter-*` and `lossy-part<1|2|4|8>` cases): `ReadHeader` gives the segment count, filter type and level, sharpness and partition count the case name states; fails today because `Vp8Decoder` does not exist.
- `...::Modes_and_tokens_match_libwebp` (unit): for the `lossy-q50-m4` case, the first macroblock row's intra modes and dequantised coefficients equal the fixture `vp8-mb0.json` (Contracts › Tools, `--dump-mb0`) field for field; fails today.
- `...::End_of_data_verdict` (unit, theory over row (m)'s VP8 probes): the decoder's end-of-data verdict derived from `BitsConsumed` matches libwebp's (`MalformedFileException` where libwebp refuses, a decode where it accepts, including the partition needing its final byte); fails today.
- `...::Refusals` (unit): a partition size past the chunk → `MalformedFileException`; a non-key frame and version 4 → `UnsupportedFormatException`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8DecoderHeader"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Add `--dump-mb0` to `webp_reference.c` by Contracts, rebuild with `export TMPDIR=$HOME/.cache/darkraise-tmp; timeout 1800 python3 tools/conformance/generate.py webp --build-only`, and write the fixture once: `<printed webp_reference> --dump-mb0 tests/assets/verification/conformance/webp/cases/lossy-q50-m4.webp > tests/Darkraise.Tests/Imaging/Codecs/WebP/vp8-mb0.json`.
2. Port the header, segment, filter, quantiser and probability-update parsing, the token partitions (each a `BoolDecoder` resumed from its saved state per macroblock row), intra-mode and token reading and dequantisation, with origin headers.
3. The constructor of Contracts › `Vp8Decoder` increments `WebPCodec.BitstreamDecodersCreated` and charges the row caches and contexts into `charged` (spec §4).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP tools/conformance/webp_reference.c
git commit -m "feat(webp): parse VP8 headers, modes and tokens"
```

### Task 11: VP8 reconstruction and loop filters

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Dsp.cs` (port of `dsp/dec.c` scalar: inverse DCT and WHT, intra predictors, simple and complex loop filters)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Frame.cs` (port of `frame_dec.c`: reconstruction and filtering with libwebp's filter delay)
- Modify: `tools/conformance/webp_reference.c` (`--dump-yuv`)
- Create: `tests/Darkraise.Tests/Imaging/Codecs/WebP/vp8-yuv.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8ReconstructionTests.cs`

**Interfaces:**
- Consumes: Task 10's modes and coefficients.
- Produces: `Vp8Decoder.DecodeRows` filtered YUV 4:2:0 rows, `RowsAvailable`.

**Items:** 1
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `Vp8ReconstructionTests.cs::Yuv_matches_libwebp` (unit, theory over `lossy-q<0|50|100>-m<0-6>` and `lossy-filter-*` cases): `DecodeRows` over the case file gives Y, U and V planes (packed without padding) whose SHA-256 values equal the case's `ySha256`, `uSha256` and `vSha256` in the fixture `vp8-yuv.json` (Contracts › Tools, `--dump-yuv`); every case of the theory has an entry, and no environment variable changes the rows; fails today.
- `...::Each_predictor_and_filter` (unit, theory): every 16×16, 4×4 and chroma predictor and both filters on hand-built blocks give values from RFC 6386's reference formulas; fails today.
- `...::Macroblock_row_cancellation` (unit): a 64×64 image gives a `Vp8Row` check per macroblock row; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8Reconstruction"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Add `--dump-yuv` to `webp_reference.c` by Contracts, rebuild (`generate.py webp --build-only`), run it over every case of the theory and write each case's three plane hashes (`sha256sum` of the written files) into `vp8-yuv.json`, once.
2. Port the scalar DSP functions and `frame_dec.c`'s row loop: reconstruct, delay, filter, emit rows; a cut partition leaves `RowsAvailable` at the rows libwebp would output.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP tools/conformance/webp_reference.c
git commit -m "feat(webp): reconstruct and filter VP8 macroblocks"
```

### Task 12: Fancy upsampling and cut lossy stills

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Upsampler.cs` (port of `dsp/upsampling.c` fancy upsampler and `dsp/yuv.h` fixed-point conversion)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/Vp8Decoder.cs` (RGBA output path)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8UpsamplerTests.cs`

**Interfaces:**
- Consumes: Task 11's YUV rows.
- Produces: `Vp8Upsampler.ToRgba`, Contracts › `Vp8Decoder.DecodeRgba`; lossy stills decode to `Rgba8` with alpha 255.

**Items:** 1
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `Vp8UpsamplerTests.cs::Every_lossy_case_decodes` (unit, theory over every `lossy-` and `size-` case of `conformance/webp` whose image is VP8 without ALPH): RGBA equals the reference PAM; fails today.
- `...::Odd_sizes` (unit, theory over widths and heights 1-17): the edge columns and rows equal the references; fails today.
- `...::Cut_lossy_still_rows` (unit, theory over `warn-truncated-lossy` and row (l)'s VP8 cut probes): with `cutOff` true, `RowsAvailable` and the rows `DecodeRgba` writes equal the record's `lastY`; the same input with `cutOff` false → `MalformedFileException`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8Upsampler"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port the fancy upsampler (two-row pairing, edge handling) and `VP8YuvToRgb` arithmetic; wire it after the filter delay so a cut still outputs exactly libwebp's `last_y` rows.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP
git commit -m "feat(webp): convert VP8 output to RGBA"
```

### Task 13: ALPH decoding

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPAlphaDecoder.cs` (port of `alpha_dec.c` and `dsp/filters.c` unfiltering)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPAlphaDecoderTests.cs`

**Interfaces:**
- Consumes: Contracts › `Vp8LDecoder` `AlphaGreen` mode (Task 7).
- Produces: Contracts › `WebPAlphaDecoder.Decode`.

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `WebPAlphaDecoderTests.cs::Each_filter_hand_computed` (unit, theory over none, horizontal, vertical, gradient): a hand-built 4×3 raw plane gives hand-computed values (A4's ALPH half); fails today because the decoder does not exist.
- `...::Every_alpha_case_decodes` (unit, theory over `alpha-c<0|1>-f*` and `alpha-levels`): RGBA of the still equals the reference; fails today.
- `...::Row_g_record` (unit, theory over row (g)'s probes): ALPH with VP8L ignored; an unknown method or filter → the record's verdict; fails today.
- `...::Unfilter_cancellation` (unit): a 600-row plane gives an `AlphaRows` check every 256 rows; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPAlphaDecoder"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port the ALPH header, method 0 and method 1 (through `Vp8LDecoder` `AlphaGreen`), the four unfilters, and the merge into the RGBA rows; increment `BitstreamDecodersCreated`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP
git commit -m "feat(webp): decode ALPH alpha planes"
```

### Task 14: Decode vector kernels

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Dsp.Vector.cs`
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Upsampler.Vector.cs` (`Vector128`, and `Vector256` where it pays: inverse transforms, loop filters, upsampling)
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.WebP.cs` (`RegisterWebP`, one check per vector kernel)
- Modify: `tests/Darkraise.AotTests/Modules/SimdChecks.cs` (call `RegisterWebP(checks)` beside `RegisterPrimitives(checks)`)
- Modify: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` (each new check added to `PrimitiveSimdChecks`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8VectorKernelTests.cs`

**Interfaces:**
- Consumes: Task 11's and Task 12's scalar kernels.
- Produces: Contracts › NativeAOT kernel checks.

**Items:** 1
**Depends on:** Task 13
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `Vp8VectorKernelTests.cs::Kernel_agrees_with_scalar` (unit, theory over each kernel × {scalar, 128, 256}): 10,000 random inputs give outputs equal to the scalar twin; fails today because the vector files do not exist.
- `SimdGuardTests` (existing): fails once the vector files exist and until every `Vp8Dsp`/`Vp8Upsampler` method that references a vector type is named by a check `simd <Type>.<Method>` (the guard covers `<Method>`, `<Method>Scalar`, `<Method>V128` and `<Method>V256` under one check), every type using `Vector256` also uses `Vector128`, and no method calls an x86 intrinsic without an Arm one.
- `CheckRegistryTests.The_module_checks_exist` (existing): with each new `("Imaging/Codecs/WebP", "simd Vp8Dsp.<Method>")` or `("Imaging/Codecs/WebP", "simd Vp8Upsampler.<Method>")` row added to `PrimitiveSimdChecks`, fails until `SimdChecks.WebP.cs` registers it.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8VectorKernel|FullyQualifiedName~SimdGuard"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Vector paths named `<Method>V128` and `<Method>V256` beside `<Method>Scalar`, selected by `Vector128.IsHardwareAccelerated`/`Vector256.IsHardwareAccelerated`, each bit-exact with its scalar twin, written with the cross-platform `Vector128`/`Vector256` operators (an x86 intrinsic only with its Arm twin).
2. `SimdChecks.WebP.cs`: one check per kernel, module `Imaging/Codecs/WebP`, name `simd <Type>.<Method>`, running each width on fixed inputs against the scalar result as `SimdChecks.Primitives.cs` does for `JpegIdct.Islow8x8`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~SimdGuard|FullyQualifiedName~CheckRegistry"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests tests/Darkraise.AotTests/Modules/SimdChecks.cs tests/Darkraise.AotTests/Modules/SimdChecks.WebP.cs
git commit -m "perf(webp): vectorise VP8 decode kernels"
```

### Task 15: Compositing, frame recovery and the decode entry points

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPCompositor.cs`
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (`Decode`, `DecodeFrames`, `IFormatChoosingSink`, recovery, `webp.corrupt-frame-data`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPDecodeTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPChunkWalker`, `Vp8LDecoder`, `Vp8Decoder`, `Vp8Upsampler`, `WebPAlphaDecoder`.
- Produces: Contracts › `WebPCompositor`, `WebPCodec.Decode`/`DecodeFrames`; acceptance facts A4, A5, A6, A7, A11, A35 filled.

**Items:** 1, 3
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `WebPDecodeTests.cs::Blend_and_dispose_pairs` (unit, theory over the four blend × dispose pairs and a frame at each canvas edge): hand-built frames give hand-computed canvases; the ANIM background colour never reaches a pixel (A4); fails today because `Decode` throws `NotSupportedException`.
- `...::Cut_still_and_animation` (unit): a lossy still cut inside VP8 data decodes to the record's rows, the rest transparent black, one `webp.truncated`; a four-frame animation cut inside frame 3 gives frames 0-2 and one `webp.truncated`, from `Identify` and both decodes (A5); fails today.
- `...::Corrupt_later_frame_is_counted` (unit): a four-frame animation whose frame 2 holds an invalid VP8L code in a complete ANMF gives four frames, frame 2 equal to the canvas after frame 1's disposal, frame 3 decoded, one `webp.corrupt-frame-data` with message `frame 2, ANMF chunk at byte <offset>: <detail>` (A6); fails today.
- `...::Refusals_and_frame_zero` (unit, theory of A7's cases): each refusal type and exception, the animation cut inside frame 0's image data giving one partial frame with `FrameCount` 1 and `Animation` set; fails today.
- `...::Frame_selection_and_region` (unit, A11's cases): `DecodeFrames` from frame 2, a sink returning null from `BeginFrame(3, …)`, `Region` cropping, a still's delay zero, `Bgra8` through `IFormatChoosingSink` equal to `Rgba8` with red and blue swapped; fails today.
- `...::Truncation_points_end_to_end` (unit, theory over row (l), A35): frame count and frames equal the record, one `webp.truncated`, the same from `Identify` and every decode, no partial metadata; fails today.
- `...::Decode_buffers_charged` (unit): a decode whose frame buffers pass `MaxDecompressedBytes` → `ImageLimitExceededException` before allocation; `Decode(Frame = 0)` of a 500-frame file whose frames together pass the limit succeeds; a 100-frame 1920×1080 lossless animation of full-canvas frames decodes under the default limits; a VP8X file declaring a 32,768 × 16,385 canvas with `MaxPixels`, `MaxWidth`, `MaxHeight` and `MaxDecompressedBytes` raised to their type's maximum, whose `Rgba8` canvas (2,147,614,720 bytes) passes `Array.MaxLength` (2,147,483,591), → `ImageLimitExceededException` before allocation (A8's `Array.MaxLength` case); fails today.
- `...::Composite_cancellation` (unit): a `Frame` check per frame and a `Composite` check every 256 rows of a blend; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPDecodeTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `WebPCompositor` as `anim_decode.c`: transparent canvas, dispose-to-background of the previous frame's rectangle, `BlendPixelNonPremult` or overwrite; it is a port, so it carries the origin header of Global Constraints and joins `PortedFileHeaderTests`' `Ported` table.
2. Each bitstream decoder gets `cutOff` = the frame record's `CutOff` and the decode's running `charged` (Contracts › cut-off rule). `Decode(Frame = N)` composites 0..N; `DecodeFrames` composites once and delivers from `request.Frame`; spec §3 Errors' recovery: a cut still keeps its rows, a cut frame and later frames are absent, frame 0 cut inside its data is kept partial, a corrupt later frame inside a complete chunk is drawn as nothing with one `webp.corrupt-frame-data` (Decision 24), a corrupt frame 0 is `MalformedFileException`.
3. Fill acceptance facts A4, A5, A6, A7, A11, A35.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~WebPCodecAcceptanceTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): composite frames and recover damage"
```

### Task 16: Decode conformance, limits, concurrency and engine open

**Files:**
- Modify: `tests/assets/verification/conformance/webp/manifest.json` (remove every `pending` mark)
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`CreateDefault` adds `WebPCodec`; `KnownButUnclaimed` drops `webp`)
- Modify: `src/Darkraise/Imaging/Documents/DocumentManager.cs` (one `RecoveredCorruptData` per `webp.*` warning, if not already generic)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPConformanceTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPCodec` decode (Task 15), the manifest (Task 3).
- Produces: the decoding default registry; acceptance facts A1, A2, A3, A8, A12, A23, A29 filled.

**Items:** 1, 3
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- The conformance theory (existing `ConformanceRunner`) over `conformance/webp`: fails today on every case once its `pending` mark is removed, until the decoder agrees (A1).
- `WebPConformanceTests.cs::Identify_agrees_with_decode` (unit, theory over every case): `FrameCount`, `Animation`, `PixelFormat`, ICC, EXIF, XMP, orientation and structural warnings equal across `Identify`, `Decode` and `DecodeFrames`, and `Identify` leaves `BitstreamDecodersCreated` at 0 (A3); fails until the marks are removed and the decoder agrees.
- `...::Frame_out_of_range` (unit): `CodecRegistry.Decode`, `DecodeToBuffer`, `DecodeRegion` and `DecodeFrames` with `Frame` = `FrameCount` throw `ArgumentOutOfRangeException`, as does `WebPCodec.Decode` (A12); fails today because the default registry has no WebP decoder.
- `...::Parallel_equals_serial` (unit): one `WebPCodec` decoding 8 corpus files (lossy, alpha, lossless, animated) on parallel threads gives the serial pixels (A23); fails today.
- `...::DocumentManager_opens_webp` (integration): a three-frame WebP opens as composited frame 0 with one `FirstFrameOnly`; a truncated lossy still opens with a `RecoveredCorruptData` whose text contains `webp.truncated` (A29); fails today.
- `...::Suite_local_half` (unit, `Category=Corpus`): every non-excluded `conformance/webp-suite` case decodes equal to its references when materialized (A2's local half); skipped where the suite is absent.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPConformance|FullyQualifiedName~Conformance"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Remove every `pending` mark; fix every disagreement in the decoder (never in the manifest) until the theory passes.
2. Register `WebPCodec` in `CreateDefault()`; drop `webp` from `KnownButUnclaimed`; map `webp.*` warnings in `DocumentManager` if its mapping is per format.
3. Fill A1, A2, A3, A8 (calling Tasks 5, 6, 7 and 15's limit tests), A12, A23, A29.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core --exclude-trait Category=Corpus`
Expected: PASS on the full core suite except the baseline failure of Assumptions (`DataContextSavingAcceptance.a24_…`). A test that fails because the default registry now decodes WebP or no longer lists `webp` in `KnownButUnclaimed` is changed in this task only if it is in spec §7's list: it builds a registry without `WebPCodec` and keeps testing what it tested; every such change is listed in the ledger. A failing test outside that list and outside the imaging folders is not edited: it is a finding for the owner, recorded in the ledger.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging tests/assets/verification/conformance/webp tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): ship the WebP decoder in the registry"
```

### Task 17: Encode reference, optimized-routines pin and the closed file list

**Files:**
- Create: `tools/conformance/webp_encode_reference.c`
- Create: `tools/conformance/webp_maths_log.h`
- Create: `tools/conformance/webp_encode_files.json`
- Create: `tests/assets/verification/conformance/webp-encode/source.json`
- Modify: `tools/conformance/generate.py` (`FORMATS["webp-encode"]`, the `libwebp-optroutines` recipe, `ENCODE_CASE_CAPS`, `--tools`, `--build-only`)
- Test: `tools/tests/test_webp_encode_reference.py`

**Interfaces:**
- Consumes: Contracts › Tools: the `libwebp` recipe and `webp_reference` (Task 1).
- Produces: Contracts › Tools: the `libwebp-optroutines` recipe, `webp_encode_reference` with `--log-maths`, `webp_maths_log.h`, `webp_encode_files.json`.

**Items:** 2
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_webp_encode_reference.py::test_formats_entry_and_cap` (unit): asserts `generate.FORMATS["webp-encode"] == {"source": "webp_encode_reference.c", "build": "libwebp-optroutines", "tolerance": "conformance/webp", "kind": "encode"}` and `generate.ENCODE_CASE_CAPS["webp-encode"] == 600`; fails today because the entry does not exist.
- `...::test_optroutines_build_flags` (unit): the recipe's compile commands for a fake source tree hold `-O2` and `-ffp-contract=off`, hold neither `-mfma` nor `-march`, compile optimized-routines' `math/exp.c`, `math/log.c`, `math/pow.c` and their data files into the executable, pass `-include <path>/webp_maths_log.h` to the libwebp `src/enc`, `src/mux`, `src/utils` and `src/dsp` compiles, and keep Task 1's SIMD-off flags on every libwebp source; fails today because the recipe does not exist.
- `...::test_source_pins` (unit): `conformance/webp-encode/source.json` `sources` holds a libwebp entry equal to `conformance/webp/source.json`'s and an `optimized-routines` entry with `url`, `tag`, a 64-hex-digit `sha256` and `licence` `MIT`; fails today because the file does not exist.
- `...::test_closed_list_shape` (unit): `webp_encode_files.json` has the four keys of Contracts; every `files[*].port` is `null` with a non-empty `reason` or a path under `src/Darkraise/Imaging/Codecs/WebP/` or one of `src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs`, `HuffmanCodeBuilder.LibWebP.cs`; every `maths[*].site` names a file in `files`; every `sorts[*].totalOrder` is `true` with a non-empty `why`; `records` has `kminKmax`, `identicalMerge`, `firstFrameCrop` and `bgraImport`, each with `quote` and `source`; fails today because the file does not exist.
- `...::test_closed_list_equals_link_map` (integration, skipped unless `WEBP_ENCODE_REFERENCE` names a built tool with its `.map` beside it): the set of libwebp `.c` objects the linker map holds equals the set of `files[*].path`; fails today because the tool does not exist.
- `...::test_reference_protocol` (integration, same skip): `--version` prints `libwebp 1.6.0 optimized-routines <tag>` with `source.json`'s tag; a 3×2 RGBA case with `lossless` true encodes twice to identical bytes that `webp_reference` decodes to the source exactly; `--log-maths <file>` over a lossy 33×65 case appends lines matching `^(exp|log|pow) \S+:\d+ [0-9a-f]{16}( [0-9a-f]{16})? [0-9a-f]{16}$`; `nm` of the binary lists `exp`, `log` and `pow` as defined (`T`) symbols; fails today because the tool does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_webp_encode_reference -v`
Expected: FAIL (`KeyError: 'webp-encode'`).

- [ ] **Step 3: Implement**

1. Pin optimized-routines: the newest release tag from `git ls-remote --tags https://github.com/ARM-software/optimized-routines.git`, its release tarball's SHA-256, URL, tag and `MIT` in `source.json` `sources` beside libwebp's entry (copied from Task 1's).
2. Recipe `libwebp-optroutines`: Task 1's `libwebp.a` (SIMD off; an archive, so the link map lists only the objects the tool pulls in) plus the three optimized-routines files and their data files, compiled with `-O2 -ffp-contract=off` and `__FP_FAST_FMA` undefined, linked ahead of libm so libwebp's `exp`, `log` and `pow` resolve to them; `-Wl,-Map,<tool>.map` writes the link map beside the tool.
3. `webp_maths_log.h`: macros mapping each libm call the closed list finds to a wrapper that calls the real function and, while the log is open, appends Contracts' line with `__FILE__` (made repository-relative) and `__LINE__`.
4. `webp_encode_reference.c` by Contracts: it reads the case JSON (PAM sources, options, metadata paths, the EXIF the host stamped), switches libwebp's CPU dispatch off as `webp_reference.c` does (Task 1's quoted mechanism), applies Global Constraints' encoder configuration line by line (`WebPConfigInit`; `quality`, `method`, `lossless`, `exact`; `WebPPictureImportRGBA` with `use_argb = 1`; `WebPAnimEncoder` with `WebPAnimEncoderOptionsInit` defaults except `loop_count`, `kmin`/`kmax` from `maxKeyframeDistance` (0 keeps the defaults, 1 gives `kmax = 1`, `n` ≥ 2 gives `kmax = n`, `kmin = n - 1`), `allow_mixed` 0 and `minimize_size` 0 for two or more frames; `WebPMuxSetChunk` for ICCP, EXIF, XMP and `WebPMuxAssemble` when metadata is present) and writes the file.
5. `webp_encode_files.json` from the link map: each linked libwebp `.c` file with its C# port (the file Tasks 19-28 create for it) or `null` with its reason (decode-only, or not reached under this configuration); every libm call site in those files (`exp`, `log`, `pow` and any other found by `rg -n '\b(exp|expf|log|logf|log2|pow|powf|sqrt|fabs|floor|ceil)\s*\('`; `sqrt`, `fabs`, `floor` and `ceil` marked `exact`); every `qsort` and `bsearch` call with its comparator quoted and why it is a total order; the four `records` quoted from `src/mux/anim_encode.c` (the option sanitizer's `kmin`/`kmax`, the merge of identical frames, frame 0's crop) and `src/enc/picture_csp_enc.c` (`WebPPictureImportBGRA`).
6. Exit rule: a comparator with ties, or a `kminKmax` quote under which `kmax = n` for `n` ≥ 2 leaves `kmin` other than `n - 1`, stops the run: `scripts/auto-run stop --reason "webp_encode_files.json <record>: <quote>"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `export TMPDIR=$HOME/.cache/darkraise-tmp; mkdir -p $TMPDIR; timeout 1800 python3 tools/conformance/generate.py --build-only webp-encode && WEBP_ENCODE_REFERENCE=<printed path> WEBP_REFERENCE=<Task 1's path> timeout 300 python3 -m unittest tools.tests.test_webp_encode_reference -v`
Expected: PASS, both integration tests run, not skipped.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/generate.py tools/conformance/webp_encode_reference.c tools/conformance/webp_maths_log.h tools/conformance/webp_encode_files.json tools/tests/test_webp_encode_reference.py tests/assets/verification/conformance/webp-encode/source.json
git commit -m "test(webp): build the libwebp encode reference"
```

### Task 18: The conformance/webp-encode corpus and its theory

**Files:**
- Modify: `tools/conformance/generate.py` (`webp-encode` generation: sources, case selection, the maths log, the SIMD-on check, `:verify`)
- Create: `tools/conformance/webp-encode-host/Program.cs`
- Create: `tests/assets/verification/conformance/webp-encode/encode.json` (with `sources/`, `references/` and `maths.log` beside it)
- Create: `tests/Darkraise.Imaging.Testing/WebPEncodeCorpus.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs` (`WebP_encodes_to_its_recorded_hash`, the mismatch report)
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceManifestTests.cs` (the WebP group guard)
- Modify: `tests/assets/verification/register.json` (asset `conformance.webp-encode`, storage `lfs`, gate `commit`)
- Modify: `.gitattributes`
- Test: `tools/tests/test_webp_encode_corpus.py`

**Interfaces:**
- Consumes: Contracts › Tools: `webp_encode_reference`, `webp_encode_files.json` (Task 17); `WebPChunkWalker` and `WebPFile.Chunks` (Task 5) for the report.
- Produces: Contracts › Tools: `encode.json` with pending marks, `maths.log`, `simdOnMatches`, `webp-encode-host`; Contracts › Encode mismatch artifacts, `WebPEncodeCorpus`.

**Items:** 2
**Depends on:** Task 17
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `EncodeConformanceManifestTests.cs::WebP_groups_have_cases` (unit, theory over Contracts' `encode.json` prefixes): at least one case per prefix; every `pending` mark is `webp-codec#2: Task <n>` with `n` in 23, 25, 26, 27, 28; at most 600 cases and 8,388,608 bytes; `photo-lossy-q75-m<e>` and `photo-lossless-q75-m<e>` exist for every `e` in 0-6; `anim-allsame-k0` and `anim-cropped-first-k0` exist; fails today because `encode.json` does not exist.
- `EncodeConformanceTests.cs::WebP_encodes_to_its_recorded_hash` (unit, theory over every case): encodes the case's sources with its options and metadata through `WebPCodec.Encode` and asserts the SHA-256 equals `sha256`; a case with `pending` is skipped with its mark as the reason; fails today because `WebPEncodeCorpus` does not exist.
- `...::WebP_mismatch_report` (unit): given an expected file and a copy with one byte changed inside its VP8L payload, the report writes both files under `DARKRAISE_ENCODE_ARTIFACTS` and returns `first difference at byte <n> in chunk VP8L at <offset>` with the changed byte's offset and the chunk's; fails today because the report helper does not exist.
- `tools/tests/test_webp_encode_corpus.py::test_maths_log_deduplicated` (unit): the collection step turns log text with repeated and unsorted lines into sorted unique lines and drops none of the distinct sites; fails today because the step does not exist.
- `...::test_every_maths_site_logged` (unit): every `maths` entry of `webp_encode_files.json` not marked `exact` has a `maths.log` line with its site, or an `unreachable` reason; fails today because `maths.log` does not exist.
- `...::test_simd_check_recorded` (unit): `source.json` has a boolean `simdOnMatches` and an ISO date `simdOnChecked`; fails today.
- `...::test_generation_deterministic` (integration, skipped unless `WEBP_ENCODE_REFERENCE` is set): two generations into different directories give identical `encode.json`, references and `maths.log`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~EncodeConformance" ; timeout 300 python3 -m unittest tools.tests.test_webp_encode_corpus -v`
Expected: FAIL (no `encode.json`, no `WebPEncodeCorpus`).

- [ ] **Step 3: Implement**

1. Sources under `sources/` as 8-bit `RGB_ALPHA` PAMs: 1×1, 7×3 and 33×65 gradients; a 256×256 crop of the `png-encode` corpus's photograph; a 2-colour and a 256-colour image; the crop under a generated alpha mask with fully transparent regions of varied colour; a 10×10 sprite moving across a static 64×64 background for 8 frames; an 8-frame pan; an animation that clears to transparent; one with two identical consecutive frames; one of four identical frames; one whose frame 0 has a 4-pixel transparent border; ICC, EXIF (orientation 6) and XMP payloads.
2. Case selection over quality (0, 25, 50, 75, 90, 100) × effort (0-6) × lossless × `Exact` × `MaxKeyframeDistance` (0, 1, 3), the metadata and orientation cases and `rgba-bgra-` twins (a `Bgra8` source flag in the case), at most 600, including every effort at quality 75 for the photograph crop, lossy and lossless (A36).
3. Per case: `webp-encode-host stamp` writes the stamped EXIF; `webp_encode_reference` writes `references/<id>.webp`; `sha256` recorded; `pending` set to the task that turns it green: lossless stills Task 23, lossy stills Task 25, lossy with alpha Task 26, metadata and `rgba-bgra-` cases Task 27, animations Task 28.
4. `--log-maths` over every case, collected into `maths.log`; a non-exact site with no logged call gets a case that reaches it, or `unreachable` with the reason in `webp_encode_files.json` when no option reaches it.
5. The SIMD-on check (spec §8): the same reference built with libwebp's SIMD and dispatch on encodes every case; `simdOnMatches` records whether every hash is unchanged, `simdOnChecked` the date.
6. `:verify` (Task 36 runs it): regenerate and require every `sha256` unchanged; then `webp-encode-host encode` writes each case's managed output, `webp_reference` decodes it, and its frames must equal `webp-encode-host decode`'s.
7. `WebPEncodeCorpus`, the theory and the report of Step 1; register the asset and its LFS pattern.

- [ ] **Step 4: Run test to verify it passes**

Run: `export TMPDIR=$HOME/.cache/darkraise-tmp; timeout 3600 python3 tools/conformance/generate.py webp-encode && timeout 900 tools/test.sh --project core "FullyQualifiedName~EncodeConformance" && WEBP_ENCODE_REFERENCE=<path> timeout 3600 python3 -m unittest tools.tests.test_webp_encode_corpus -v`
Expected: PASS; every WebP encode case skipped with its pending mark.

- [ ] **Step 5: Commit**

```bash
git add tools tests/assets/verification tests/Darkraise.Imaging.Testing/WebPEncodeCorpus.cs tests/Darkraise.Tests/Imaging/Conformance .gitattributes
git commit -m "test(webp): generate the webp-encode corpus"
```

### Task 19: Deterministic maths port and its bit-for-bit probe

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPMath.cs` (port of optimized-routines `math/exp.c`, `log.c`, `pow.c`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPMathData.cs` (their data tables)
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`Ported` rows)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPMathTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPMathGuardTests.cs`

**Interfaces:**
- Consumes: `maths.log` (Task 18), `webp_encode_files.json` `maths` (Task 17).
- Produces: Contracts › `WebPMath`.

**Items:** 2
**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `WebPMathTests.cs::Every_logged_call_matches` (unit): for every line of `conformance/webp-encode/maths.log`, `WebPMath.Exp`, `Log` or `Pow` of the logged argument bits returns the logged result bits; on failure the message holds the first mismatching line and the number of mismatches; fails today because `WebPMath` does not exist.
- `...::Special_values` (unit, theory): `Exp` of ±0, +∞, -∞, NaN, 709.8 and -745.2; `Log` of ±0, -1, +∞, NaN and the smallest subnormal; `Pow` of (±0, -1), (-8, 1/3), (-2, 3), (1, NaN), (NaN, 0) and (+∞, -2) return the results the C source's special-case branches give, listed in the test with their bits; fails today.
- `WebPMathGuardTests.cs::No_forbidden_maths_member` (unit): no `.cs` file under `src/Darkraise/Imaging/Codecs/WebP/`, nor `BoolEncoder.LibWebP.cs` or `HuffmanCodeBuilder.LibWebP.cs`, holds a call of a member of `Math`, `MathF`, `double` or `float` named in Global Constraints' forbidden list (or any other transcendental or fused member: `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, `Atan`, `Atan2`, `Sinh`, `Cosh`, `Tanh`, `ScaleB`, `ILogB`, `Exp2`, `Exp10`); the scanner's self-test finds `Math.Pow(` and `double.FusedMultiplyAdd(` in a sample and ignores `Math.Sqrt(` and `Math.Abs(`; fails today because the scanner does not exist (A27's maths half).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPMath"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. Port the three files and their data from the pinned tag line by line, taking the branches where `__FP_FAST_FMA` is undefined, with `BitConverter.DoubleToUInt64Bits`/`UInt64BitsToDouble` for the bit manipulation, no `Math` transcendental and no fused multiply-add; origin headers per Global Constraints (MIT); rows in `PortedFileHeaderTests`' `Ported` table.
2. The guard scanner of Step 1 (a regular expression over the source text, comments and strings excluded).
3. Exit rule: a logged line that still mismatches when the port follows its C source line by line stops the run: `scripts/auto-run stop --reason "WebPMath: <fn> <arg bits> gives <bits>, reference <bits>"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPMath|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs
git commit -m "feat(webp): port the pinned exp, log and pow"
```

### Task 20: Encoder options, Encode entry checks and the test reader

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPEncoderOptions.cs` (`Effort`, `Exact`, `LoopCount`, `MaxKeyframeDistance`, validation, XML docs)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (`Capabilities`, `EncodeFormats`, `Encode`: frame checks, the copy of each pulled frame, dispatch)
- Create: `tests/Darkraise.Imaging.Testing/WebPTestReader.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Formats/ExportServiceTests.cs` (`ExportAsync_WebP_ThrowsCodecUnavailable` builds a registry without `WebPCodec`)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A20)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPEncoderOptionsTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPEncodeEntryTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPTestReaderTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPChunkWalker`, `WebPFile` (Task 5); `WebPStreamBuilder` (Task 5).
- Produces: Contracts › Public API `WebPEncoderOptions` and `WebPCodec`'s encode members; the `NotSupportedException` message of Contracts; `WebPTestReader.List`; acceptance fact A20.

**Items:** 2
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `WebPEncoderOptionsTests.cs::Defaults` (unit): `new WebPEncoderOptions()` has `Lossless` false, `Quality` 75, `Effort` 4, `Exact` false, `LoopCount` 0 and `MaxKeyframeDistance` 0; fails today because `Effort` does not exist.
- `...::Out_of_range_refused` (unit, theory): `Quality` -1 and 101, `Effort` -1 and 7, `LoopCount` -1 and 65,536 and `MaxKeyframeDistance` -1 each throw `ArgumentOutOfRangeException` whose `ParamName` is the property; `Quality` 0 and 100, `Effort` 0 and 6, `LoopCount` 65,535 and `MaxKeyframeDistance` `int.MaxValue` are accepted; fails today.
- `WebPEncodeEntryTests.cs::Refusals_write_nothing` (unit, theory): an empty frame sequence, a second frame of another size, a second frame of another format, a `Gray8` frame, a side of 16,384, a delay of -1 ms and one of 16,777,216 ms each throw `ArgumentException` and leave the output stream at length 0; fails today because `WebPCodec` has no encode path.
- `...::Capabilities_and_formats` (unit): `Capabilities` includes `Encode` and `MultiFrameEncode`; `EncodeFormats` is exactly `Bgra8`, `Rgba8`; a valid lossless still throws `NotSupportedException` with message `WebP lossless encode lands in Task 23`; fails today.
- `WebPTestReaderTests.cs::Lists_chunks_and_frames` (unit): a `WebPStreamBuilder` animation of two frames (frame 0 lossless VP8L with a subtract-green transform and 4 colour-cache bits, frame 1 lossy with ALPH) gives the canvas size, the VP8X flags, the loop count, every chunk in order with the builder's offsets and sizes, and frame records with `Vp8LTransforms` 4 and `ColorCacheBits` 4 for frame 0 and `HasAlph` true for frame 1; fails today because `WebPTestReader` does not exist.
- `ExportServiceTests.cs::ExportAsync_WebP_ThrowsCodecUnavailable` (existing, changed here): passes today; once `Capabilities` has `Encode` it fails on the default registry, so it builds `CodecRegistry.CreateDefault()` without `WebPCodec` and keeps asserting the unavailable path (spec §7).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPEncoderOptions|FullyQualifiedName~WebPEncodeEntry|FullyQualifiedName~WebPTestReader"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. The four `init` properties validating their range, and the existing `Quality` accessor changed to report `nameof(Quality)` as `ParamName` (today it reports `value`), as every accessor does; XML docs that state the buffering of spec §5 (every frame's encoded candidate and the animation encoder's canvases held until the sequence ends; the caller's buffer copied when pulled and never kept), the merge of identical consecutive frames and the all-identical animation written as a still (loop count and delay lost), the `LoopCount` rule (plays, 0 forever; a GIF read as 65,536 plays is passed as 65,535), `Exact` (with false, the colour of fully transparent pixels may change in a lossless encode and is cleared in a lossy one) and the `MaxKeyframeDistance` mapping (0 libwebp's default, 1 every frame a keyframe, `n` ≥ 2 `kmax = n`, `kmin = n - 1`).
2. `Encode` checks spec §5 Errors before it writes a byte, copies each pulled frame into an owned `Rgba8` buffer (swapping red and blue for `Bgra8`), and dispatches by Contracts: two or more frames → animation (Task 28); metadata present → Task 27; lossless → Task 23; lossy with alpha below 255 anywhere → Task 26; lossy → Task 25; each path not yet ported throws Contracts' `NotSupportedException`.
3. `WebPTestReader.List` by Contracts over `WebPChunkWalker.Walk`, reading each lossless frame's VP8L header, transform bits, colour-cache bits and Huffman group count.
4. Change `ExportAsync_WebP_ThrowsCodecUnavailable` as Step 1 says; fill A20.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~ExportServiceTests|FullyQualifiedName~WebPCodecAcceptanceTests"`, then `tools/warnings.sh core`
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Imaging.Testing/WebPTestReader.cs tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): add encoder options and Encode checks"
```

### Task 21: libwebp bit writer and Huffman code partials

**Files:**
- Create: `src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs` (port of `utils/bit_writer_utils.c` `VP8PutSignedBits` and `VP8BitWriterFinish`)
- Create: `src/Darkraise/IO/Compression/HuffmanCodeBuilder.LibWebP.cs` (port of `utils/huffman_encode_utils.c` `VP8LCreateHuffmanTree`, with `OptimizeHuffmanForRle` and `ConvertBitDepthsToSymbols`)
- Modify: `src/Darkraise/IO/Compression/BoolEncoder.cs` and `HuffmanCodeBuilder.cs` (the `partial` keyword only)
- Modify: `tools/conformance/webp_encode_reference.c` (`--selftest-bitwriter`, `--selftest-huffman`)
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`Ported` rows)
- Test: `tests/Darkraise.Tests/IO/Compression/LibWebPWriterTests.cs` with `libwebp-writers.json` beside it
- Test: `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs` (one row)

**Interfaces:**
- Consumes: `BoolEncoder.WriteBool`, `WriteLiteral` (unchanged); `webp_encode_reference` (Task 17).
- Produces: Contracts › `BoolEncoder` and `HuffmanCodeBuilder` partials.

**Items:** 2
**Depends on:** Task 17
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- Before editing, run `rg -l 'BoolEncoder.cs|HuffmanCodeBuilder.cs' tests/assets/verification/fuzz/*/campaigns.jsonl` and record any target in the ledger.
- `LibWebPWriterTests.cs::Bit_writer_matches_libwebp` (unit, theory over the three seeds of `libwebp-writers.json`): replaying the seed's sequence through `WriteBool`, `WriteLiteral` and `WriteSignedLibWebP`, then `FinishLibWebP`, writes exactly the vector's bytes; fails today because `FinishLibWebP` does not exist.
- `...::Huffman_lengths_and_codes_match_libwebp` (unit, theory over the vectors' histograms at limits 15 and 7, among them an all-zero histogram, a single symbol and a histogram that forces the limit): `BuildLibWebP` gives the vector's lengths and codes; fails today.
- `shared-codec-primitives.acceptance.cs` (one new `[Fact]` in `SharedCodecPrimitivesAcceptanceCompression`): `typeof(BoolEncoder)` declares `WriteSignedLibWebP(int, int)` and `FinishLibWebP()`, `typeof(HuffmanCodeBuilder)` declares `BuildLibWebP`, and each member's source file (read through the repository root as `CheckRegistryTests` reads sources) is the `.LibWebP.cs` file whose first line is a libwebp origin line; fails today because the members do not exist. The existing `BuildLengths` and `BoolEncoder` rows stay as they are and keep passing; Step 4 also checks that `git diff --stat` on `BoolEncoder.cs` and `HuffmanCodeBuilder.cs` shows one changed line each (the `partial` keyword).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~LibWebPWriter"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. `--selftest-bitwriter <seed>` and `--selftest-huffman <seed>` in the reference by Contracts; three seeds' output written once into `libwebp-writers.json`.
2. The two partials with libwebp origin headers and `Ported` rows; `partial` added to the two existing declarations, nothing else changed in those files.
3. Exit rule: if a bit-writer vector shows that `WriteBool`'s arithmetic, not only the finish, differs from `VP8PutBit`, stop the run (Ruling 21 forbids a second copy): `scripts/auto-run stop --reason "BoolEncoder: WriteBool differs from VP8PutBit at byte <n>"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~LibWebPWriter|FullyQualifiedName~BoolEncoder|FullyQualifiedName~HuffmanCode|FullyQualifiedName~SharedCodecPrimitivesAcceptance|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`, then `git diff --stat $(git merge-base HEAD master) -- src/Darkraise/IO/Compression/BoolEncoder.cs src/Darkraise/IO/Compression/HuffmanCodeBuilder.cs`
Expected: PASS; no new warning; the diff shows `1 insertion(+), 1 deletion(-)` for each of the two files.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression tools/conformance/webp_encode_reference.c tests/Darkraise.Tests/IO/Compression tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs
git commit -m "feat(io): add libwebp's bit writer finish and codes"
```

### Task 22: VP8L encoder: entropy and backward references

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LBitWriter.cs` (`VP8LBitWriter`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LEncoder.cs` (`vp8l_enc.c`: `EncodeImageInternal`, `EncodeImageNoHuffman`, `StoreHuffmanCode`, `StoreImageToBitMask`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LBackwardRefs.cs` (`backward_references_enc.c`, `backward_references_cost_enc.c`, the encode side of `utils/color_cache_utils.c`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LHistogram.cs` (`histogram_enc.c` and the `dsp/lossless_enc.c` entropy functions it calls)
- Modify: `tools/conformance/webp_encode_reference.c` (`--dump-vp8l`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LEncoderEntropyTests.cs`, fixtures `stages/<case>.vp8l.json` and `.argb`

**Interfaces:**
- Consumes: Contracts › `HuffmanCodeBuilder.BuildLibWebP` (Task 21), `WebPMath` (Task 19), `Vp8LDecoder` (Tasks 7-8, for round trips), `WebPCheckpoints` (Task 5).
- Produces: Contracts › `Vp8LBitWriter`, `Vp8LEncoder.EncodeImageInternal`, `Vp8LEntropyConfig`.

**Items:** 2, 3
**Depends on:** Task 21
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `Vp8LEncoderEntropyTests.cs::Entropy_stage_matches_libwebp` (unit, theory over the fixtures of `photo-lossless-q75-m0`, `-m4`, `-m6`, a `pal256-` case and a `size-7x3-` case): `EncodeImageInternal` over the fixture's `.argb` with its `cacheBits`, `histoBits` and the case's quality and method gives a backward-reference list, group count and code lengths whose hashes equal `refsSha256`, `groups` and `codeLengthsSha256`, and, written into a fresh `Vp8LBitWriter` and finished to a byte boundary, bytes whose SHA-256 equals `entropySha256`; fails today because `Vp8LEncoder` does not exist.
- `...::Entropy_only_round_trip` (unit, theory over effort 0-6 × {1×1, 7×3, 33×65, the photograph crop}): a VP8L header followed by `EncodeImageInternal` over the untransformed image decodes through `Vp8LDecoder` to the input exactly; fails today.
- `...::Cancellation` (unit): with `WebPCheckpoints.Hook` recording, a 1,500×1,000 encode gives an `EncodeRows` check at least every 16 rows of each pass and an `EncodePixels` check at least every 1,048,576 pixels of the backward-reference search; a token cancelled at the first check ends it with `OperationCanceledException` and no later check (A9's lossless half); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8LEncoderEntropy"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. `--dump-vp8l` by Contracts; dump the five fixture cases once and commit them.
2. Port the bit writer, `EncodeImageInternal` and what it calls (hash chain, LZ77 standard, RLE and box searches, the cost-based optimisation at higher methods, colour-cache bit choice, histogram building, clustering and merging with libwebp's random generator, Huffman code storage), keeping libwebp's integer arithmetic and calling `WebPMath` for every libm call `webp_encode_files.json` lists; origin headers and `Ported` rows.
3. Buffers are sized as libwebp sizes them, with the checkpoints of spec §4.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tools/conformance/webp_encode_reference.c tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): entropy-code VP8L images"
```

### Task 23: VP8L encoder: transforms, Exact and lossless identity

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LPredictorEncoder.cs` (`predictor_enc.c`: predictor and cross-colour search)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8LPalette.cs` (`utils/palette.c` and `vp8l_enc.c`'s palette and pixel bundling)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/Vp8LEncoder.cs` (`EncoderAnalyze`, the crunch configurations, subtract-green, transform order, `exact`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPSimpleWriter.cs` (the lossless form: `WriteImage`'s RIFF and `VP8L` chunk headers)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (the lossless still path)
- Modify: `tests/assets/verification/conformance/webp-encode/encode.json` (remove the `Task 23` marks)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A17)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LEncoderTests.cs`

**Interfaces:**
- Consumes: Contracts › `Vp8LEncoder.EncodeImageInternal` (Task 22), `WebPTestReader` (Task 20).
- Produces: Contracts › `Vp8LEncoder.Encode`, `WebPSimpleWriter.Write` (lossless form); lossless stills from `WebPCodec.Encode`; acceptance fact A17.

**Items:** 2
**Depends on:** Task 22
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `Vp8LEncoderTests.cs::Transform_stage_matches_libwebp` (unit, theory over Task 22's five fixtures): the transforms chosen, in order, equal the fixture's `transforms`, and the image handed to `EncodeImageInternal` equals the fixture's `.argb`; fails today because transforms are not ported.
- `EncodeConformanceTests.WebP_encodes_to_its_recorded_hash` (existing, rows marked `Task 23`): fails on each such case once its mark is removed, until the encoder agrees.
- `...::Lossless_round_trip` (unit, theory over effort 0-6 × `Exact` false and true × {the photograph crop under its alpha mask, a 2-colour image, 33×65}): `WebPCodec.Encode` then `Decode` gives the input exactly, except that with `Exact` false the colour of pixels whose alpha is 0 may differ (A17 first half); fails today because lossless encode throws `NotSupportedException`.
- `...::Transform_search_cancellation` (unit): with `WebPCheckpoints.Hook` recording, a 1,500×1,000 lossless encode at effort 4 gives an `EncodeRows` check at least every 16 rows of the predictor search and of the cross-colour search; a token cancelled at the first such check ends it with `OperationCanceledException` and no later check; fails today.
- `...::Corpus_uses_every_tool` (unit): `WebPTestReader.List` over the managed outputs of every lossless still case finds each of the four `Vp8LTransforms` bits, a non-zero `ColorCacheBits` and `HuffmanGroups` above 1 in at least one output each (A17 second half); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8LEncoderTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port `EncoderAnalyze` (palette detection, entropy-mode analysis), the crunch configurations per method, subtract-green, the predictor and cross-colour searches with their tile bits, colour indexing with bundling, the `exact` handling of transparent pixels, keeping the smallest result as libwebp does, with `Vp8LEncoder.Encode` returning the payload only; `WriteImage`'s RIFF and `VP8L` chunk headers go into `WebPSimpleWriter.Write` (Contracts › container ownership; never VP8X for a lossless still); origin headers and `Ported` rows.
2. Wire the lossless still path of `WebPCodec.Encode` (`Vp8LEncoder.Encode`, then `WebPSimpleWriter.Write` to the stream); remove the `Task 23` marks; fill A17.
3. Exit rule: if `photo-lossless-q75-m4` is not byte-identical once the port follows the C line by line, stop the run: `scripts/auto-run stop --reason "VP8L encode: photo-lossless-q75-m4 differs at byte <n> (<chunk>)"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~EncodeConformance|FullyQualifiedName~WebPCodecAcceptanceTests|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; every `Task 23` case passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/assets/verification/conformance/webp-encode/encode.json tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): encode lossless stills like libwebp"
```

### Task 24: VP8 encoder: colour conversion, analysis and mode decision

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPPicture.cs` (`picture_csp_enc.c` RGBA to YUVA without sharp YUV, `picture_tools_enc.c` `WebPCleanupTransparentArea`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncIterator.cs` (`iterator_enc.c`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncAnalysis.cs` (`analysis_enc.c`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncQuant.cs` (`quant_enc.c`, with the `cost_enc.c` and `dsp/cost.c` tables)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncDsp.cs` (`dsp/enc.c` scalar: forward and inverse transforms, encoder predictors, `SSE`, `Disto4x4`, `CollectHistogram`)
- Modify: `tools/conformance/webp_encode_reference.c` (`--dump-vp8`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8EncoderAnalysisTests.cs`, fixtures `stages/<case>.vp8.json`

**Interfaces:**
- Consumes: Contracts › `WebPMath` (Task 19), `WebPCheckpoints` (Task 5).
- Produces: Contracts › `WebPPicture`; the analysis and the mode decision consumed by Task 25.

**Items:** 2, 3
**Depends on:** Task 23
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `Vp8EncoderAnalysisTests.cs::Yuva_matches_libwebp` (unit, theory over the fixtures of `photo-lossy-q75-m4`, `photo-lossy-q0-m0`, `photo-lossy-q100-m6`, and an `alpha-` case at `Exact` false and true): `WebPPicture.FromArgb` gives Y, U, V and A planes whose SHA-256 equals `yuvaSha256`; fails today because `WebPPicture` does not exist.
- `...::Segments_match_libwebp` (unit, same theory): the analysis gives the fixture's `segments`, `segmentParams` and `segmentMapSha256`; fails today.
- `...::First_pass_modes_match_libwebp` (unit, same theory): with the fixture's `probas` in effect, the first coding pass's mode decision gives per-macroblock type, intra modes and skip flags whose hash equals `firstPassModesSha256`; fails today.
- `...::Cancellation_per_macroblock_row` (unit): a 64×64 lossy picture gives an `EncodeRows` check per macroblock row of the analysis and of the mode-decision pass; a token cancelled at the first ends it with `OperationCanceledException` (A9's lossy half); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8EncoderAnalysis"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. `--dump-vp8` by Contracts; dump the five fixtures once and commit them.
2. Port the picture conversion (libwebp's `use_argb` import, `WebPPictureARGBToYUVA` arithmetic, the transparent-area cleanup when `exact` is false), the iterator, the analysis (alpha and DCT histograms, k-means segment assignment, `VP8SetSegmentParams` through `WebPMath`), and the mode decision at every `method` (`VP8Decimate`, RD scoring with the cost tables, i16/i4/UV choice, skip), with origin headers and `Ported` rows; integer where libwebp is integer.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tools/conformance/webp_encode_reference.c tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): analyse VP8 pictures and choose modes"
```

### Task 25: VP8 encoder: tokens, filters and lossy identity

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncTokens.cs` (`token_enc.c`, `tree_enc.c`)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncFilter.cs` (`filter_enc.c`, over `Vp8Dsp`'s loop filters)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8EncFrame.cs` (`frame_enc.c`: `StatLoop`, `VP8EncLoop`, `VP8EncTokenLoop`, probability updates)
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Encoder.cs` (`webp_enc.c`'s driver and `syntax_enc.c`'s frame header and partitions; `MacroblockHook`)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPSimpleWriter.cs` (the lossy form: `PutRIFFHeader`, `PutVP8Header`)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (the lossy still path)
- Modify: `tests/assets/verification/conformance/webp-encode/encode.json` (remove the `Task 25` marks)
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs` (the report names partition and macroblock)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A36)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8EncoderTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPEncodeEffortTests.cs`

**Interfaces:**
- Consumes: Task 24's analysis and mode decision; Contracts › `BoolEncoder` partial (Task 21), `Vp8Dsp` (Task 11).
- Produces: Contracts › `Vp8Encoder.Encode`, `Vp8Encoder.MacroblockHook`, `WebPSimpleWriter.Write` (lossy form); lossy stills from `WebPCodec.Encode`; acceptance fact A36.

**Items:** 2
**Depends on:** Task 24
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `Vp8EncoderTests.cs::Final_stage_matches_libwebp` (unit, theory over Task 24's five fixtures): the final pass's modes and coefficient probabilities, each segment's filter level and the sharpness, and every partition size equal the fixture's `final` block; fails today because `Vp8Encoder` does not exist.
- `EncodeConformanceTests.WebP_encodes_to_its_recorded_hash` (existing, rows marked `Task 25`): fails on each once its mark is removed, until the encoder agrees.
- `EncodeConformanceTests.cs::WebP_mismatch_names_macroblock` (unit): a managed lossy output and a copy with one byte flipped inside the first token partition give a report ending `, partition 0, macroblock <m>` where `<m>` is the macroblock `MacroblockHook` recorded as covering that byte; fails today.
- `...::Coding_pass_cancellation` (unit): an `EncodeRows` check per macroblock row of `StatLoop` and of the token loop; a token cancelled at the first ends it with `OperationCanceledException`; fails today.
- `WebPEncodeEffortTests.cs::Every_effort_encodes_and_decodes` (unit, theory over effort 0-6 × lossy and lossless): the photograph crop's encode equals `references/photo-<lossy|lossless>-q75-m<e>.webp` and decodes through `WebPCodec.Decode` (A36's managed half; the libwebp half is `:verify` in Task 36); fails today because lossy encode throws `NotSupportedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8EncoderTests|FullyQualifiedName~WebPEncodeEffort"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port token recording and coding, probability statistics and updates, the filter strength search, the coding loops for each method (`StatLoop` when libwebp runs it), the frame and partition headers, finishing each partition with `FinishLibWebP`, with `Vp8Encoder.Encode` returning the `VP8 ` payload only; `VP8WriteBitstream`'s RIFF and `VP8 ` chunk headers go into `WebPSimpleWriter.Write` (VP8X and ALPH only from Task 26); origin headers and `Ported` rows.
2. `MacroblockHook` and the report's partition and macroblock (offsets inside the payload shifted by the 20 bytes of RIFF and chunk header); wire the lossy still path (`Vp8Encoder.Encode`, then `WebPSimpleWriter.Write`); remove the `Task 25` marks; fill A36.
3. Exit rule: if `photo-lossy-q75-m4` is not byte-identical once the port follows the C line by line, stop the run: `scripts/auto-run stop --reason "VP8 encode: photo-lossy-q75-m4 differs at byte <n> (<chunk>, macroblock <m>)"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~EncodeConformance|FullyQualifiedName~WebPCodecAcceptanceTests|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; every `Task 23` and `Task 25` case passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/assets/verification/conformance/webp-encode/encode.json tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): encode lossy stills like libwebp"
```

### Task 26: ALPH encoding and lossy-with-alpha

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPAlphaEncoder.cs` (`alpha_enc.c`, `utils/filters_utils.c` `WebPEstimateBestFilter`, the forward filters of `dsp/filters.c`)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPSimpleWriter.cs` (`syntax_enc.c`'s `PutVP8XHeader` and `PutAlphaChunk`)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/Vp8LEncoder.cs` (`forAlpha`: the alpha plane as green, no header)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (the alpha path)
- Modify: `tools/conformance/webp_encode_reference.c` (`--dump-alpha`)
- Modify: `tests/assets/verification/conformance/webp-encode/encode.json` (remove the `Task 26` marks)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPAlphaEncoderTests.cs`, fixtures `stages/<case>.alpha.json`

**Interfaces:**
- Consumes: Contracts › `Vp8LEncoder.Encode` (Task 23), `Vp8Encoder.Encode` (Task 25), `WebPAlphaDecoder` (Task 13).
- Produces: Contracts › `WebPAlphaEncoder.Encode`, `WebPSimpleWriter.Write` (VP8X and ALPH form); lossy stills with alpha.

**Items:** 2
**Depends on:** Task 25
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `WebPAlphaEncoderTests.cs::Payload_matches_libwebp` (unit, theory over the `alpha-` cases' fixtures): the method, the chosen filter and the ALPH payload's SHA-256 equal the fixture's; fails today because `WebPAlphaEncoder` does not exist.
- `EncodeConformanceTests.WebP_encodes_to_its_recorded_hash` (existing, rows marked `Task 26`): fails on each once its mark is removed, until the encoder agrees.
- `...::Opaque_frame_writes_no_alph` (unit): a lossy encode of an image whose alpha is 255 everywhere lists neither VP8X nor ALPH through `WebPTestReader.List`; the same image with one pixel at alpha 254 lists VP8X with the alpha flag and ALPH before `VP8 `; fails today because lossy with alpha throws `NotSupportedException`.
- `...::Each_forward_filter` (unit, theory over none, horizontal, vertical, gradient): a hand-built 4×3 plane filtered gives hand-computed values, and `WebPAlphaDecoder` undoes them to the plane; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPAlphaEncoder"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. `--dump-alpha` by Contracts; dump the `alpha-` fixtures once and commit them.
2. Port ALPH encoding at `WebPConfigInit`'s alpha defaults (compression 1, the default filter choice, quality 100 so no level reduction), the filter estimate and forward filters, `forAlpha` in `Vp8LEncoder`, and the VP8X plus ALPH layout of `syntax_enc.c` in `WebPSimpleWriter.Write` when `alph` is non-empty; origin headers and `Ported` rows; remove the `Task 26` marks.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~EncodeConformance|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; every `Task 23`, `Task 25` and `Task 26` case passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tools/conformance/webp_encode_reference.c tests/assets/verification/conformance/webp-encode/encode.json tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): encode alpha planes like libwebp"
```

### Task 27: Still assembly: VP8X and metadata chunks

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPMuxWriter.cs` (`mux/muxedit.c`, `muxinternal.c`, `muxread.c`: `WriteStill`)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (the metadata path: ICC, EXIF and XMP of `EncoderOptions.Metadata`, `ExifOrientation.Stamp` of frame 0's orientation as `PngCodec` writes it)
- Modify: `tests/assets/verification/conformance/webp-encode/encode.json` (remove the `Task 27` marks)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A15, A33)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPMuxWriterTests.cs`

**Interfaces:**
- Consumes: Contracts › `Vp8LEncoder.Encode`, `Vp8Encoder.Encode`, `WebPAlphaEncoder.Encode` (Tasks 23-26), `WebPTestReader` (Task 20).
- Produces: Contracts › `WebPMuxWriter.WriteStill`; acceptance facts A15 and A33.

**Items:** 2
**Depends on:** Task 26
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `WebPMuxWriterTests.cs::Metadata_round_trip` (unit, theory over lossy, lossy-with-alpha and lossless): a still encoded with ICC, EXIF (orientation 1) and XMP and frame 0 orientation 6 gives, from `Identify`, the same ICC and XMP bytes, EXIF whose tag 0x0112 is 6, and `Orientation` 6 (A14's encode half); fails today because a still with metadata throws `NotSupportedException`.
- `...::Chunk_order_and_flags` (unit): `WebPTestReader.List` of such a lossy-with-alpha still lists `VP8X`, `ICCP`, `ALPH`, `VP8 `, `EXIF`, `XMP ` in that order with the ICC, alpha, EXIF and XMP flags set; metadata holding only IPTC writes the simple format with no VP8X; fails today.
- `...::Orientation_without_exif` (unit): no EXIF and frame 0 orientation 3 writes an EXIF chunk equal to `ExifOrientation.Stamp(null, 3)`; fails today.
- `...::Rgba_equals_bgra` (unit, theory over lossy, lossy-with-alpha and lossless stills with ICC and XMP): an `Rgba8` frame and its `Bgra8` twin encode to identical bytes (A33); fails today because a still with metadata throws `NotSupportedException`.
- `EncodeConformanceTests.WebP_encodes_to_its_recorded_hash` (existing, rows marked `Task 27`: the `meta-` and `rgba-bgra-` cases): fails on each once its mark is removed, until the assembly agrees.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPMuxWriter"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. Port what `WebPMuxCreate`, `WebPMuxSetChunk` and `WebPMuxAssemble` do to one encoded still: read its image (and ALPH), add ICCP, EXIF and XMP, write VP8X with its flags and canvas, and order the chunks as libwebpmux does; origin header and `Ported` row.
2. `WebPCodec.Encode` sends a still through `WriteStill` (with the encoders' payloads) when ICC, EXIF or XMP is present or the stamped EXIF is non-empty, and through `WebPSimpleWriter.Write` otherwise; IPTC is not written.
3. Remove the `Task 27` marks; fill A15 (calling the encode theory and Tasks 23, 25 and 26's tests) and A33.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~EncodeConformance|FullyQualifiedName~WebPCodecAcceptanceTests|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; every still case of `webp-encode` passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/assets/verification/conformance/webp-encode/encode.json tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): write VP8X and metadata chunks"
```

### Task 28: Animation encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPAnimEncoder.cs` (`mux/anim_encode.c`)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPMuxWriter.cs` (`WriteAnimation`: VP8X, ICCP, ANIM, ANMF, EXIF, XMP)
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (two or more frames)
- Modify: `tests/assets/verification/conformance/webp-encode/encode.json` (remove the `Task 28` marks)
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceManifestTests.cs` (no WebP case keeps a mark)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A9, A13, A16, A19, A21)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPAnimEncoderTests.cs`

**Interfaces:**
- Consumes: Contracts › the still encoders (Tasks 23-26), `WebPMuxWriter.WriteStill` (Task 27), `WebPTestReader` (Task 20).
- Produces: Contracts › `WebPAnimEncoder`, `WebPMuxWriter.WriteAnimation`, `WebPEncodedFrame`; acceptance facts A9, A13, A16, A19, A21.

**Items:** 2, 3
**Depends on:** Task 27
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `WebPAnimEncoderTests.cs::Listing_matches_libwebp` (unit, theory over every `anim-` case): `WebPTestReader.List` of the managed output equals that of `references/<id>.webp` (canvas, flags, loop count, every frame's rectangle, duration, blend, dispose and lossless flag); fails today because two or more frames throw `NotSupportedException`.
- `EncodeConformanceTests.WebP_encodes_to_its_recorded_hash` (existing, rows marked `Task 28`): fails on each once its mark is removed, until the encoder agrees.
- `EncodeConformanceManifestTests.cs::WebP_has_no_pending_case` (unit): no `webp-encode` case has `pending`; fails today because the `Task 28` marks remain.
- `...::Sprite_animation` (unit, A19): a 10×10 sprite moving over a static 64×64 background for 8 lossless frames lists frames 1-7 with rectangles smaller than the canvas and decodes to the input frames; two identical consecutive frames of 40 and 60 ms come back as one frame of 100 ms; with `MaxKeyframeDistance` 3 no run of more than 2 frames lies between frames written full-canvas without blending; fails today.
- `...::Loop_and_delays_round_trip` (unit, theory over `LoopCount` 0, 1 and 65,535 with delays 0, 1 and 16,777,215 ms): decoding gives `Animation.LoopCount` and the delays unchanged (A13's encode half); a delay of 1.9 ms is written and read back as 1 ms (Ruling 15's truncation); fails today.
- `...::All_identical_frames_become_a_still` (unit): four identical frames list as one frame with no ANIM chunk, as `anim-allsame-k0`'s reference does; fails today.
- `...::Buffer_rewritten_between_frames` (unit, A21): a frame source that rewrites one buffer after each pull gives an animation that decodes to the frames as each was pulled; fails today.
- `...::Encoder_cancellation` (unit): an `EncodeFrame` check per frame and an `EncodeCandidate` check per candidate; a token cancelled at the first `EncodeFrame` check ends the encode with `OperationCanceledException` and an empty output stream; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPAnimEncoder"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port `anim_encode.c` for Ruling 12's options: the canvases it keeps, sub-frame rectangle search, blend and dispose candidates encoded with the still encoders and the smallest kept (a candidate's size is the length of `WebPSimpleWriter.Write`'s output for its payloads, as `anim_encode.c` measures `WebPEncode`'s output; `WebPEncodedFrame` keeps the chosen payloads), keyframe placement by `kmin`/`kmax`, the merge of identical frames with summed durations, the single-frame result written as a still, and frame 0's crop; checkpoints `EncodeFrame` and `EncodeCandidate`; origin header and `Ported` row.
2. `WriteAnimation` as libwebpmux assembles an animation (ANIM loop count and the background colour libwebp writes, ANMF headers, metadata chunks and flags).
3. `WebPCodec.Encode` routes two or more frames here, writing nothing until every frame is encoded; remove the `Task 28` marks; fill A9 (calling the cancellation tests of Tasks 5, 7, 8, 11, 13, 15, 22, 24, 25 and this task), A13 (Task 5's loop test and this task's), A16, A19 and A21.
4. Exit rule: an `anim-` case that still differs once the port follows `anim_encode.c` line by line stops the run: `scripts/auto-run stop --reason "WebP animation encode: <id> differs at byte <n> (<chunk>)"`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~EncodeConformance|FullyQualifiedName~WebPCodecAcceptanceTests|FullyQualifiedName~PortedFileHeader"`, then `tools/warnings.sh core`
Expected: PASS; every `webp-encode` case passes and none is pending.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/assets/verification/conformance/webp-encode/encode.json tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): encode animations like libwebp"
```

### Task 29: Removal of the old WebP API

**Files:**
- Delete: `src/Darkraise/Imaging/Formats/WebP/WebPContainer.cs` (`WebPContainer`, `WebPContainerInfo`, `WebPFrame`)
- Delete: `src/Darkraise/Imaging/Formats/WebP/WebPAnimationWriter.cs`
- Modify: `CHANGELOG.md` (`### Removed`)
- Modify: `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs` (the row naming `WebPContainer` names the walker)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A34)
- Delete: `tests/Darkraise.Tests/Imaging/Formats/WebP/WebPContainerTests.cs` (its cases move into rows of `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPChunkWalkerTests.cs`)
- Delete: `tests/Darkraise.Tests/Imaging/Formats/WebP/WebPRiffMappingTests.cs` (its cases move into rows of `WebPChunkWalkerTests.cs`)
- Delete: `tests/Darkraise.Tests/Imaging/Formats/WebP/WebPAnimationWriterTests.cs` (its cases move into rows of `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPAnimEncoderTests.cs`)
- Delete: `tests/Darkraise.Tests/Imaging/Formats/WebP/RiffKit.cs` (used only by the three files above; a moved row that needs one of its byte builders (`U16`, `U24`, `U32`, `Chunk`, `Riff`, `Vp8x`, `Vp8lStill`) uses `WebPStreamBuilder`'s, adding the missing one there)
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPChunkWalkerTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPAnimEncoderTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPStreamBuilder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPPublicSurfaceTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPChunkWalker` (Task 5), `WebPCodec.Encode` of several frames (Task 28).
- Produces: the public surface of Contracts › Public API only; acceptance fact A34.

**Items:** 3
**Depends on:** Task 28
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- Before editing, run `rg -l 'Formats/WebP' tests/assets/verification/fuzz/*/campaigns.jsonl` and record any target in the ledger.
- `WebPPublicSurfaceTests.cs::Only_codec_and_options_are_public` (unit): the exported types of the `Darkraise` assembly whose namespace is `Darkraise.Imaging.Codecs.WebP` or `Darkraise.Imaging.Formats.WebP` are exactly `WebPCodec` and `WebPEncoderOptions`; fails today because `WebPContainer`, `WebPContainerInfo`, `WebPFrame` and `WebPAnimationWriter` are public.
- `...::Changelog_names_the_replacement` (unit): `CHANGELOG.md`'s first version section has a `### Removed` entry naming the four types and `WebPCodec.Encode` as the replacement; fails today.
- Moved rows: each case of the three old test files under `tests/Darkraise.Tests/Imaging/Formats/WebP/` becomes a row of the walker's or the animation encoder's tests unless an existing row already asserts the same input and outcome; the ledger lists each old case with its new row or the row that covers it.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPPublicSurface"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Move the rows (Step 1), then delete the two source files, the three old test files and `RiffKit.cs`; `tests/Darkraise.Tests/Imaging/Formats/WebP/` is left empty and goes.
2. `CHANGELOG.md` `### Removed`: the four types, their replacement (`WebPCodec` identify and decode for the container reader, `WebPCodec.Encode` of several frames for the writer), naming darkfoto and darkraise-modder as the consumers to check.
3. Fill A34.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebP|FullyQualifiedName~SharedCodecPrimitivesAcceptance|FullyQualifiedName~WebPCodecAcceptanceTests"`, then `tools/build.sh "Darkraise Framework.slnx"` under the memory cap (no project still names the removed types)
Expected: PASS; the build reports no error.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Formats/WebP tests/Darkraise.Tests/Imaging CHANGELOG.md
git commit -m "refactor(webp): remove the old WebP container API"
```

### Task 30: Default registry, export and the test inventory

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportSettings.cs` (the XML doc that says the engine ships no WebP codec)
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportOptionsViewModels.cs` (the same comment)
- Modify: `tests/Darkraise.Imaging.Testing/FixtureWebPCodec.cs` (its summary: a host-routing stand-in)
- Modify (spec §7's inventory, each to build a registry without `WebPCodec` where it asserts the unsupported or unclaimed state): portable `ExportServiceGifWebPTests`, `WebPOpenTests`, `FixtureWebPCodecTests`, `RegistryOpenPortableTests`, `PlacedSourceLoaderTests`, `RawDecoderSeamTests`, `CodecArchitectureAcceptanceTests`, `CodecRegistryOperationTests`; Windows `CodecArchitectureAcceptanceTests`, `RegistryExportTests`, `DocumentMetadataTests`; editor `ExportAsViewModelTests`, `ExportPortTests`, `AnimExport.acceptance.cs` A27; `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A14, A30, A31)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPRegistryTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPCodec` decode and encode (Tasks 16, 28), `ExportService`'s `WebPOptions` mapping.
- Produces: acceptance facts A14, A30, A31 (local half).

**Items:** 1, 2
**Depends on:** Task 29
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- The inventory first: `rg -l -i webp` over `tests/Darkraise.Tests`, `tests/Darkraise.Core.Tests`, `tests/Darkraise.Win32UI.Tests`, `tests/Darkraise.Imaging.Editor.Tests`, `tests/Darkraise.Imaging.Testing`, `tests/Darkraise.Imaging.Editor.Testing` and `tests/Darkraise.AotTests`, recorded in the ledger with each file's verdict (changed by Tasks 16, 20 or 29, changed here, unaffected); a file outside spec §7's list that needs a change and lies outside the imaging folders is a finding for the owner, not an edit.
- `WebPRegistryTests.cs::Default_registry_ships_webp` (unit, A30): `CodecRegistry.CreateDefault()` identifies, decodes and encodes a 33×65 WebP lossy and lossless; `KnownButUnclaimed` holds no `webp`; a `FixtureWebPCodec` registered above `CodecPriority.Default` takes WebP; one added after `CreateDefault()` at `CodecPriority.Default` does not; fails today because the test file does not exist (it proves A30 over Tasks 16-28's code, so its first run may pass, which Step 2 records).
- `...::Export_carries_exif_and_xmp` (integration, A14's export half): an editor-free `ExportService` exports a document holding EXIF, XMP and IPTC to WebP lossy and lossless with `MetadataPolicy.Preserve`; the file's EXIF and XMP equal the document's (EXIF orientation-stamped) and the warnings hold one `export.metadata-not-carried` for IPTC; fails today for the same reason.
- `...::Default_registry_encodes_for_the_editor` (unit, A31's local half): the registry `ExportFormats.For` reads reports a WebP encoder; fails today for the same reason.
- The Windows and editor tests of the inventory fail on a `windows=true` dispatch from Task 28 on, because the default host now encodes WebP; they run in Task 36.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPRegistry"`
Expected: a compile failure before the file exists; once written, PASS or FAIL is recorded in the ledger (a failure is a defect of Tasks 16-28, fixed here).

- [ ] **Step 3: Implement**

1. Change each inventory test as Files says, keeping what it tested.
2. Correct the three documentation spots (spec §7); do not change `EngineOptions.WebPUnavailableNote` or `ExportService.NoWebPEncoderNote`.
3. Fill A14 (calling Task 6's and Task 27's tests and this task's export test), A30 and A31 (its fact calls the local half).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus`, then `tools/build.sh "Darkraise Framework.slnx"` under the memory cap
Expected: PASS on the full core suite except the baseline failure of Assumptions; the solution builds, the Windows and editor test projects included.

- [ ] **Step 5: Commit**

```bash
git add src tests
git commit -m "test(webp): ship WebP in the default registry"
```

### Task 31: Benchmark corpus benchmark.webp and the size targets

**Files:**
- Create: `tools/benchmarks/webp_corpus.py` (in `gif_corpus.py`'s form)
- Create: `tests/assets/verification/benchmark/webp/` (`images/`, `source.json`)
- Create: `tests/Darkraise.Imaging.Testing/LumaSsim.cs`
- Modify: `tests/assets/verification/register.json` (asset `benchmark.webp`, `pathGlob` `benchmark/webp/**`, storage `lfs`, gate `milestone`)
- Modify: `.gitattributes`
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A18)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPSizeTargetTests.cs`
- Test: `tools/tests/test_benchmark_corpus.py` (WebP rows)

**Interfaces:**
- Consumes: Contracts › `webp_encode_reference` (Task 17), `WebPCodec.Encode` (Task 28).
- Produces: the `benchmark.webp` corpus Task 32 reads; acceptance fact A18.

**Items:** 2
**Depends on:** Task 30
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_benchmark_corpus.py::WebPCorpus::test_every_file_matches_its_pin` and `::test_source_json` (unit, as the GIF rows): every file under `benchmark/webp/images` has the SHA-256 and size `source.json` records and a `derivedFrom` naming a `benchmark.png` photograph; the corpus holds 24 lossy, 24 lossless and 24 lossy-with-alpha stills and four animations (three 8-frame pans, one 60-frame sprite animation); fails today because the corpus does not exist.
- `LumaSsim` (in `WebPSizeTargetTests.cs::Luma_ssim_known_values`, unit): two equal images give 1.0; a hand-built 8×8 pair gives the value computed by hand from A18's formula (BT.601 luma, 8×8 windows, K1 0.01, K2 0.03, L 255); fails today because `LumaSsim` does not exist.
- `WebPSizeTargetTests.cs::Sizes_within_targets` (integration, `Category=Corpus`): over the 24 photographs at quality 75 and effort 4, the managed lossy encodes total at most 1.10 times the corpus's lossy files with a mean `LumaSsim` (both decoded by the managed decoder, against the source PNG) at least the corpus files'; the managed lossless encodes total at most 1.05 times the corpus's lossless files (A18); fails today because the corpus does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_benchmark_corpus -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `webp_corpus.py`: from `benchmark/png/images`, through `webp_encode_reference` (Ruling 12's configuration), the 24 lossy and 24 lossless stills at quality 75 and effort 4, the 24 photographs under a generated alpha mask encoded lossy, three 8-frame pans of a 384×384 window across one photograph and a 60-frame sprite animation, with `source.json` recording origin, licence, settings, `derivedFrom`, frames, size and SHA-256 per file.
2. Register the asset and its LFS pattern; `LumaSsim`; the size test; fill A18.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 python3 tools/benchmarks/webp_corpus.py && timeout 300 python3 -m unittest tools.tests.test_benchmark_corpus -v && timeout 1800 tools/test.sh --project core "FullyQualifiedName~WebPSizeTarget"`
Expected: PASS, the `Category=Corpus` test included (the corpus is local).

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/webp_corpus.py tests/assets/verification tests/Darkraise.Imaging.Testing/LumaSsim.cs tests/Darkraise.Tests/Imaging tools/tests/test_benchmark_corpus.py .gitattributes
git commit -m "test(webp): add benchmark.webp and size targets"
```

### Task 32: Bench rows and the webp native

**Files:**
- Create: `tools/benchmarks/webp_bench.c` (the command line and output protocol of `png_bench.c`)
- Modify: `tests/Darkraise.Benchmarks/rows.json` (`natives.webp`, six rows)
- Modify: `tests/Darkraise.Benchmarks/Rows/` (the WebP rows' managed side, as the GIF rows')
- Modify: `tests/Darkraise.Benchmarks/README.md` (the WebP rows; the encode rows' native per `simdOnMatches`)
- Modify: `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A25)
- Test: `tools/tests/test_bench_run.py` (WebP rows)

**Interfaces:**
- Consumes: `benchmark.webp` (Task 31); `simdOnMatches` (Task 18); Contracts › Bench.
- Produces: Contracts › Bench; acceptance fact A25 (local half).

**Items:** 2
**Depends on:** Task 31
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `BenchRowsTests.cs` (extend its row table): the six rows of Contracts › Bench exist with corpus `benchmark.webp`, native `webp`, `compare` `exact`, `bar` 2.0, `gated` false, encode options quality 75 and effort 4, and every existing row is unchanged; fails today because the rows do not exist.
- `tools/tests/test_bench_run.py::test_webp_native_build` (unit): `natives.webp.build` holds the libwebp and optimized-routines URLs and SHA-256 values of `conformance/webp-encode/source.json` `sources` (so the pins cannot drift), checks both with `sha256sum -c`, holds none of `notes.simdOffFlags` and no `-march`, holds `-ffp-contract=off` on the optimized-routines compile, and names `{source}` and `{out}`; when `source.json`'s `simdOnMatches` is false the encode rows name a native `webp-simd-off` built the same way plus `notes.simdOffFlags`, and the README says so; fails today because `natives.webp` does not exist.
- `...::test_webp_rows_plan` (unit): `run.py --plan --rows 'webp.*'` lists the six rows with native `webp`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_bench_run -v && timeout 900 tools/test.sh --project core "FullyQualifiedName~BenchRows"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `webp_bench.c`: `WebPDecodeRGBA` and `WebPAnimDecoder` for the decode rows, `WebPEncode` with Ruling 12's configuration for the encode rows, in `png_bench.c`'s protocol.
2. `rows.json`'s `natives.webp` by Contracts › Tools and the six rows; the managed rows; the README.
3. Fill A25 (its fact calls `BenchRowsTests`' WebP rows; the dispatch is Task 36's).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_bench_run -v && timeout 900 tools/test.sh --project core "FullyQualifiedName~BenchRows|FullyQualifiedName~WebPCodecAcceptanceTests"`, then `export TMPDIR=$HOME/.cache/darkraise-tmp; mkdir -p $TMPDIR; python3 -c "import json, sys; sys.path.insert(0, 'tools/benchmarks'); import run; n = json.load(open('tests/Darkraise.Benchmarks/rows.json'))['natives']['webp']; print(run.build_command(n['build'], n['source'], sys.argv[1]))" "$TMPDIR/webp_bench" | timeout 1800 bash`
Expected: PASS; the native builds (exit 0, `$TMPDIR/webp_bench` exists).

- [ ] **Step 5: Commit**

```bash
git add tools tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs
git commit -m "perf(webp): add the WebP bench rows"
```

### Task 33: Fuzz target webp-decode

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/WebPDecodeTarget.cs`
- Create: `tests/assets/verification/fuzz/webp-decode/campaigns.jsonl` (empty, with `seeds/` and `webp-decode.dict` beside it)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs` (registration)
- Modify: `tests/assets/verification/register.json` (asset `fuzz.webp-decode`)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A10, A24)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/WebPDecodeTargetTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPCodec` decode (Task 16); Contracts › Fuzz.
- Produces: Contracts › Fuzz; acceptance facts A10 and A24 (local half).

**Items:** 3
**Depends on:** Task 32
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `WebPDecodeTargetTests.cs::Selector_chooses_every_frame_or_one` (unit): with `RunHook` recording, selector 0 runs `("frames", -1)` and selector 5 on a 3-frame file runs `("frame", 2)`; fails today because `WebPDecodeTarget` does not exist.
- `...::Registered_with_its_store` (unit): `FuzzTargets` lists `webp-decode` with store `tests/assets/verification/fuzz/webp-decode/`, the register holds `fuzz.webp-decode`, and the target's source paths are `src/Darkraise/Imaging/Codecs/WebP`, `src/Darkraise/IO/Compression/BoolDecoder.cs`, `HuffmanDecodeTable.cs`, `src/Darkraise/IO/Bits/LsbBitReader.cs`, `src/Darkraise/IO/Containers/RiffReader.cs`, `ContainerLimits.cs` and the shared codec files `GifDecodeTarget` lists; fails today.
- `...::Disagreement_is_a_violation` (unit, theory): a stand-in codec (through `TargetFor`) whose decode reports another `FrameCount`, `Animation` or `PixelFormat` than its `Identify`, or whose sink sees a frame past the one requested, gives a verdict outside the expected set; fails today.
- `...::Seeds_and_damaged_cases_fail_only_as_expected` (unit, theory over every seed and every `conformance/webp` case with `warnings` or `outcome` `refuse`): the target fails, if at all, only with `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException` (A10); fails today.
- `...::Worst_seed_runs_under_two_seconds` (unit, `Category=Timing`): the measured worst-case seed `fuzz-worst.webp` runs both selectors under the target's limits in under 2 seconds; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPDecodeTarget"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. `WebPDecodeTarget` by Contracts, its limits starting from `gif-decode`'s, with a remarks block stating each budget as `GifDecodeTarget`'s does.
2. Seeds: every `conformance/webp` case under `MaxFileBytes`, copied into `seeds/`; the dictionary of chunk fourccs and VP8/VP8L signatures.
3. Measure the slowest input the limits admit (a large lossless frame with many Huffman groups, a long animation of full-canvas blends), add it as `fuzz-worst.webp`, and lower the limits until both selectors run under 2 seconds; record the measurement in the remarks.
4. Register the target and asset; fill A10 and A24 (the campaign is Task 36's).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPDecodeTarget|FullyQualifiedName~Fuzz|FullyQualifiedName~WebPCodecAcceptanceTests"`
Expected: PASS, the `Timing` test included.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification tests/Darkraise.Tests/Imaging
git commit -m "test(webp): add the webp-decode fuzz target"
```

### Task 34: NativeAOT checks

**Files:**
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (the decode and encode checks of Contracts)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A22, A26)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` (runs every check under the JIT)

**Interfaces:**
- Consumes: Contracts › `WebPCodec` decode and encode (Tasks 16, 28); Task 14's kernel checks.
- Produces: Contracts › NativeAOT checks; acceptance facts A22 and A26 (local half).

**Items:** 1, 2
**Depends on:** Task 33
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `CheckRegistryTests` (existing; extend its expected check list with the two new names): under the JIT, `WebP lossy, alpha, lossless and animated decode` decodes four in-app sources encoded by `WebPCodec` and compares each frame's SHA-256 with a pinned value, and `WebP encodes give pinned hashes` encodes an in-app source lossy, lossless and as a 3-frame animation, compares each file's SHA-256 with a pinned value and decodes it back; fails today because neither check exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~CheckRegistry"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The two checks with their pinned hashes (taken from a JIT run and equal to `webp_encode_reference`'s output for the same sources, which a one-off run of the reference confirms; record the confirmation in the ledger).
2. Fill A22 (its fact calls the encode theory and `CheckRegistryTests`) and A26 (`CheckRegistryTests`, `ModuleGuardTests`, `SimdGuardTests`).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~CheckRegistry|FullyQualifiedName~ModuleGuard|FullyQualifiedName~SimdGuard|FullyQualifiedName~WebPCodecAcceptanceTests"`, then the NativeAOT publish of CLAUDE.md (`AOT_OUT`, under the memory cap) and `"$AOT_OUT/darkraise-aot" --expect v128 --module Imaging/Codecs/WebP`, then the same publish with `-p:IlcInstructionSet=x86-64-v3` and `--expect v128,v256`, then `dotnet build-server shutdown`
Expected: PASS; both native runs pass every WebP check.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests
git commit -m "test(webp): add NativeAOT decode and encode checks"
```

### Task 35: Documentation, notices and the origin-header guard

**Files:**
- Modify: `src/Darkraise/Imaging/README.md` (`## WebP` with a sample; the codec table)
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (the XML doc of `CreateDefault`)
- Modify: `src/Darkraise.Imaging.Editor/README.md` (a host WebP codec is added above `CodecPriority.Default`)
- Modify: `THIRD-PARTY-NOTICES.md` (libwebp's licence with its additional IP rights grant; optimized-routines' MIT licence)
- Modify: `CHANGELOG.md` (`### Added` WebPCodec; a **Breaking** `### Changed` entry by Ruling 22 with the consumer line "darkfoto and darkraise-modder add their WebP codec above `CodecPriority.Default` or drop it")
- Modify: `CLAUDE.md` (principle 1a and the `Imaging/` line)
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs` (`README:webp`)
- Modify: `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs` (A27, A28, A32)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPOriginHeaderTests.cs`

**Interfaces:**
- Consumes: every ported file of Tasks 7-28 and its `Ported` row; Task 19's maths guard.
- Produces: acceptance facts A27, A28, A32; register row 5's release-notes entry.

**Items:** 2, 5
**Depends on:** Task 34
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `WebPOriginHeaderTests.cs::Every_ported_file_has_its_header` (unit): every `.cs` file under `src/Darkraise/Imaging/Codecs/WebP/` except the allowlist `WebPCodec.cs`, `WebPEncoderOptions.cs`, `WebPChunkWalker.cs`, `WebPFile.cs`, `WebPCheckpoints.cs`, plus `BoolEncoder.LibWebP.cs` and `HuffmanCodeBuilder.LibWebP.cs`, opens with an origin line `// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/` or `https://github.com/ARM-software/optimized-routines/blob/<pinned tag>/math/`, and is a row of `PortedFileHeaderTests`' `Ported` table; every allowlisted file carries no origin line; fails today because the guard does not exist (it fails on any ported file a task left without its row).
- `CodecDocumentationTests.cs` (extend): a `README:webp` sample that decodes every frame of a WebP animation, encodes a lossless still and a lossy animation, equal to the README's `## WebP` block; fails today because the README has no such section.
- `PortedFileHeaderTests` (existing): passes once `THIRD-PARTY-NOTICES.md` names both origins; fails today because the notices do not.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPOriginHeader|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The README section by spec §8 (decode every frame, the loop and delay rules, `Exact`, the identical-frame merge, the buffering, encode a lossless still and a lossy animation) and the codec table's WebP row; every statement a `rg -i webp` over `src/`, `CLAUDE.md`, `CHANGELOG.md` and the READMEs finds that calls WebP a host codec or says the engine ships none is corrected.
2. The notices, the `CHANGELOG.md` entries, the `CreateDefault` XML doc and the editor README paragraph (spec Ruling 22).
3. The guard; fill A27 (gate 2's command, `CorePortabilityTests`, `tools/warnings.sh core` and Task 19's maths guard), A28 and A32; register row 5 is discharged by the `CHANGELOG.md` entries.

- [ ] **Step 4: Run test to verify it passes**

Run: `git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && timeout 900 tools/test.sh --project core "FullyQualifiedName~WebP|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~CorePortability|FullyQualifiedName~WebPCodecAcceptanceTests"`, then `tools/warnings.sh core`
Expected: no diff; PASS; no warning.

- [ ] **Step 5: Commit**

```bash
git add src THIRD-PARTY-NOTICES.md CHANGELOG.md CLAUDE.md tests/Darkraise.Tests/Imaging
git commit -m "docs(webp): document the codec and its notices"
```

### Task 36: CI evidence: push, references, Windows, macOS, AOT, corpus, bench and fuzz

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (cache the libwebp-test-data fetch keyed by commit `06ddd96e276c2c638a72d39d3c0f340afd61978c`; upload `DARKRAISE_ENCODE_ARTIFACTS` when a WebP encode case fails)
- Modify: `tests/assets/verification/fuzz/webp-decode/campaigns.jsonl` (the campaign line)
- Modify: `docs/dforge/registers/2026-12-05-webp-codec.md` (dispatch evidence)
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: every earlier task.
- Produces: the dispatch evidence of A2, A18, A22, A24, A25, A26, A31 and A36, gate 4's ledger line.

**Items:** 1, 2, 3
**Depends on:** Task 35
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::test_references_validation_step_runs`**

- Two added assertions, as new methods beside it: `test_webp_suite_fetch_is_cached` (unit): the materialize step of `portable-tests.yml` is preceded by an `actions/cache` step whose key holds `libwebp-test-data-06ddd96e276c2c638a72d39d3c0f340afd61978c`; `test_encode_artifacts_uploaded` (unit): the core test step exports `DARKRAISE_ENCODE_ARTIFACTS` and a later `if: failure()` step uploads that directory; both fail today because neither step exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_workflows -v`
Expected: FAIL on the two new methods.

- [ ] **Step 3: Implement**

1. The two workflow steps; `timeout 300 python3 -m unittest tools.tests.test_workflows -v` passes; commit `ci(webp): cache the suite and keep encode diffs`.
2. Gate 1: `git merge master` (no fast-forward needed), the Integration check green after it.
3. `ALLOW_PUSH=1 git push -u origin feat/webp-codec`; `tools/ci-wait.sh --event push` exits 0 (gate 5).
4. Dispatches, each with `tools/ci-dispatch.sh` and its `--expect-step`: `references=webp:verify`; `references=webp-encode:verify` (A22's reference half, A36's libwebp half); `corpus=true` (gate 6, A2, A18); `windows=true` (A22, A31: the Win32UI and editor suites with Task 30's inventory); `macos=true` (A22); `aot=true` (A22, A26); `bench=true bench_rows=webp.*` (A25); `fuzz=webp-decode fuzz_minutes=61`, then `python3 tools/fuzz/run.py take <artifact dir>` and a commit of the ledger line, plus one campaign for each target the ledger records from Tasks 9, 21 and 29's checks; `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met` (A24).
5. A failed dispatch is fixed in a commit (debugging by dforge:systematic-debugging), pushed with `ALLOW_PUSH=1`, and the failed dispatch is run again; a failure that needs the owner stops the run: `scripts/auto-run stop --reason "<dispatch>: <failure>"`.
6. Record each run's id and conclusion in the register rows: `scripts/register set docs/dforge/registers/2026-12-05-webp-codec.md <row> planned --note "<dispatch> run <id> green"` for rows 1, 2 and 3.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_workflows -v && python3 tools/gates/fuzz_floor.py && python3 tools/gates/conformance_pending.py`
Expected: PASS; `fuzz floor: met`; `conformance pending: none`.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz/webp-decode/campaigns.jsonl
git add -f docs/dforge/registers/2026-12-05-webp-codec.md
git commit -m "test(webp): record the CI and fuzz evidence"
```
