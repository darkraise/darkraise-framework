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
- No test outside the imaging folders is edited (`tests/Darkraise.Tests/Games/DontStarve`, every Data and Testing test stay as they are); a failure there is a finding for the owner. `tests/Darkraise.Imaging.Testing` and `tests/Darkraise.Imaging.Editor.Testing` are imaging folders. Exceptions the spec names (§7, §8): `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` and `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs` (Task 34), `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` and `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (Tasks 14 and 34), `tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs` (Task 32), `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs` (Tasks 9 and 21), `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` and `CodecDocumentationTests.cs` (Task 35), and the tests of spec §7's list (Tasks 29 and 30).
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
- `Vp8LDecoder` — `internal static void Decode(ReadOnlySpan<byte> data, int width, int height, Span<uint> argb, Vp8LDecodeMode mode, DecodeLimits limits, ref long charged, CancellationToken ct, out int rowsDecoded)`; `Vp8LDecodeMode` — `internal enum`: `Image`, `AlphaGreen` (ALPH method 1: no header, green channel). Throws `MalformedFileException` on an invalid code or short data unless `CutOff` recovery is asked through `rowsDecoded` (Task 7 entropy; Task 8 transforms and cut rows).
- `BoolDecoder` additions (Task 9, `src/Darkraise/IO/Compression/BoolDecoder.cs`): `public readonly long BitsConsumed` property (bits shifted out since construction), `internal readonly record struct BoolDecoderState(int Position, uint Range, uint Value, int BitCount, bool Overrun)`, `public BoolDecoderState Save()` and `public BoolDecoder(ReadOnlySpan<byte> data, BoolDecoderState state)`; `Overrun` unchanged.
- `Vp8Decoder` — `internal sealed class Vp8Decoder`: `static Vp8FrameHeader ReadHeader(ReadOnlySpan<byte> data)` (Task 10), `void DecodeRows(Span<byte> y, Span<byte> u, Span<byte> v, ..., CancellationToken ct)` producing filtered YUV 4:2:0 rows with libwebp's filter delay, and `int RowsAvailable` for a cut stream (Tasks 10-12). `Vp8Dsp` — scalar transforms, predictors and filters (Task 11). `Vp8Upsampler.ToRgba(...)` — fancy upsampling and `dsp/yuv.h` conversion into `Rgba8` rows (Task 12).
- `WebPAlphaDecoder` — `internal static void Decode(ReadOnlySpan<byte> alph, int width, int height, Span<byte> alphaPlane, CancellationToken ct, out int rowsDecoded)` (Task 13).
- `WebPCompositor` — `internal sealed class` owning the `Rgba8` canvas: `void Prepare(int index)` (frame `index - 1`'s dispose-to-background), `void Draw(int index, ReadOnlySpan<byte> frameRgba)` (blend as `BlendPixelNonPremult` or overwrite) (Task 15).
- `WebPCheckpoints` — `internal static class` with `[ThreadStatic] internal static Action<WebPCheckpoint, long>? Hook`, invoked at every cancellation check after the token is checked; `WebPCheckpoint` — `internal enum`: `Walk` (input offset), `Vp8Row` (macroblock row), `Vp8LRows` (pixel row), `Vp8LGroups` (groups read), `Vp8LTransform` (row), `AlphaRows` (row), `Frame` (frame index), `Composite` (row), `EncodeRows` (row), `EncodePixels` (pixels), `EncodeFrame` (frame index), `EncodeCandidate` (candidate index) (Task 5 creates it; later tasks call it).
- `[ThreadStatic] internal static int WebPCodec.BitstreamDecodersCreated` — counts VP8, VP8L and ALPH decoder constructions (the A3 seam; Task 15).

**Internal encode units (`src/Darkraise/Imaging/Codecs/WebP/`):**
- `WebPMath` — `internal static double Exp(double x)`, `Log(double x)`, `Pow(double x, double y)` (Task 19), bit-identical to the pinned optimized-routines.
- `BoolEncoder` partial (`src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs`): `internal byte[] FinishLibWebP()` (libwebp's `VP8BitWriterFinish`); `HuffmanCodeBuilder` partial (`HuffmanCodeBuilder.LibWebP.cs`): `internal static void BuildLibWebP(ReadOnlySpan<uint> histogram, int maxLength, Span<byte> lengths, Span<ushort> codes)` (port of `utils/huffman_encode_utils.c` `VP8LCreateHuffmanTree`) (Task 21).
- `Vp8LEncoder` — `internal static byte[] Encode(ReadOnlySpan<uint> argb, int width, int height, WebPEncoderOptions options, bool forAlpha, CancellationToken ct)` returns the VP8L bitstream (header included unless `forAlpha`) (Tasks 22-23).
- `Vp8Encoder` — `internal static byte[] Encode(WebPPicture picture, WebPEncoderOptions options, CancellationToken ct)` returns the VP8 key frame (Tasks 24-25); `WebPPicture` — `internal sealed class` holding the YUVA planes made by `WebPPicture.FromArgb(ReadOnlySpan<uint> argb, int width, int height, bool exact)` (Task 24).
- `WebPAlphaEncoder` — `internal static byte[] Encode(ReadOnlySpan<byte> alpha, int width, int height, WebPEncoderOptions options, CancellationToken ct)` returns the ALPH payload (Task 26).
- `WebPMuxWriter` — `internal static void WriteStill(Stream output, ReadOnlySpan<byte> image, bool lossless, ReadOnlySpan<byte> alph, int width, int height, ImageMetadata? metadata)` and `WriteAnimation(Stream output, IReadOnlyList<WebPEncodedFrame> frames, int canvasWidth, int canvasHeight, int loopCount, ImageMetadata? metadata)` (Task 27; Task 28 adds the animation form); `WebPEncodedFrame` — `internal sealed record WebPEncodedFrame(int X, int Y, int Width, int Height, int DurationMs, bool Blend, bool DisposeToBackground, byte[] Image, bool Lossless, byte[]? Alph)`.
- `WebPAnimEncoder` — `internal sealed class` porting `anim_encode.c` (Task 28).
- `WebPTestReader.List(ReadOnlySpan<byte> file)` → `WebPListing(int CanvasWidth, int CanvasHeight, uint VP8XFlags, int? LoopCount, IReadOnlyList<WebPListedChunk> Chunks, IReadOnlyList<WebPListedFrame> Frames)`; `WebPListedChunk(string FourCc, long Offset, int Size)`; `WebPListedFrame(int X, int Y, int Width, int Height, int DurationMs, bool Blend, bool DisposeToBackground, bool Lossless, bool HasAlph, int Vp8LTransforms, int ColorCacheBits, int HuffmanGroups)` (`Vp8LTransforms` a bit set: 1 predictor, 2 cross-colour, 4 subtract-green, 8 colour indexing) (Task 20, in `tests/Darkraise.Imaging.Testing/WebPTestReader.cs`, built on `WebPChunkWalker`).

**Tools (`tools/conformance/`):**
- `generate.py` `FORMATS` entries `webp` (`{"source": "webp_reference.c", "build": "libwebp", "tolerance": "conformance/webp", "kind": "decode"}`), `webp-suite` (same with `"suite": "libwebp-test-data"`), `webp-encode` (`{"source": "webp_encode_reference.c", "build": "libwebp-optroutines", "tolerance": "conformance/webp", "kind": "encode"}`); build recipes `libwebp` (Task 1) and `libwebp-optroutines` (Task 17); `ENCODE_CASE_CAPS["webp-encode"] = 600`; `--tools` for each prints `cc=gcc python3 curl git-lfs`; `--build-only` accepts the two new recipes.
- `webp_reference <in.webp> <out-prefix> [--incremental]` — exit 0 writing `<out-prefix>-<k>.pam` per composited frame (`TUPLTYPE RGB_ALPHA`, `MAXVAL 65535`, sample `v × 257`; `WebPDecodeRGBA` for a still, `WebPAnimDecoder` for an animation, `WebPIDecode` with rows past `last_y` zero under `--incremental`) and printing one JSON line `{"frames": n, "width": w, "height": h, "loopCount": l, "durationsMs": [...], "lastY": y|null, "iccSha256": s|null, "exifSha256": s|null, "xmpSha256": s|null}`; exit 2 printing `libwebp: <VP8StatusCode name or "demux failed">` when libwebp refuses; `--version` prints `libwebp 1.6.0`.
- `webp_generate.py --out <dir> [--probes]` — writes `<id>.webp` deterministically (libwebp's `cwebp`/`img2webp` built from the pin for bitstreams, a Python RIFF writer for container cases) and `cases.json` (`[{"id", "frames": n, "loopCount": l|null, "durationsMs": [...], "expect": "decode" | "refuse" | "unsupported", "warnings": [...], "incremental": bool}]`). `--probes` writes the Ruling 17 probes, ids `r17-<row>-<name>` for rows `a`-`p` (Task 2 lists every id in `webp_ruling17.json`). Without `--probes` it adds the matrix groups (prefixes): `lossy-q<0|50|100>-m<0-6>`, `lossy-seg<1-4>`, `lossy-filter-<simple|strong>-s<0-7>`, `lossy-part<1|2|4|8>`, `alpha-c<0|1>-f<none|h|v|grad>`, `alpha-levels`, `lossless-<predictor|crosscolor|subgreen|palette>`, `lossless-cache<0|4|10>`, `lossless-pal<2|4|16|256>`, `size-<w>x<h>` (1-17), `vp8x-`, `anim-blend<0|1>-dispose<0|1>`, `anim-edge-`, `anim-keyframes`, `anim-identical`, `meta-<icc|exif|exif-prefix|xmp|all>`, `warn-truncated-<lossy|lossless|alpha>`.
- `tools/conformance/webp_ruling17.json` (Task 2): an object keyed by row (`a`-`p`, with `n-still`, `n-anim` for row (n)), each `{"expected": str, "libwebp": str, "source": "<libwebp file>:<function>", "probes": [ids], "verdict": "as expected" | "excluded" | "owner"}`; row `l` adds `"lastY": {"<probe id>": int}`; row `p` adds `"maxSide": {"vp8": int, "vp8l": int, "canvas": int}`; key `ruling14` holds `{"gif2webpLines": str, "verdict": "as expected" | "owner"}`.
- `conformance/webp/manifest.json` cases (the existing schema): a multi-frame case carries `frames` (`references/<id>-<k>.pam`), `loopCount` and `delayTicks` (`durationsMs[k] × 10_000`); a still carries one `reference`; a damaged case carries `warnings`; a refused file is `outcome: "refuse"` with `referenceMessage`. Task 3 writes every case with `"pending": "webp-codec#1: the decoder lands in Task 16"`; Task 16 removes every mark.
- `webp_encode_reference <case.json> <out.webp>` (Task 17; libwebp with the pinned optimized-routines, spec Ruling 12's configuration) — exit 0 writing the encode; `--version` prints `libwebp 1.6.0 optimized-routines <tag>`; `--log-maths <file>` appends one line per `exp`/`log`/`pow` call, `<fn> <arg-hex> [<arg2-hex>] <result-hex>` (IEEE 754 bits, 16 hex digits each).
- `conformance/webp-encode/encode.json` case: `{"id", "source": "sources/<name>.pam" | ["sources/<name>-<k>.pam", ...], "durationsMs": [...]|null, "options": {"lossless", "quality", "effort", "exact", "loopCount", "maxKeyframeDistance"}, "metadata": {"icc", "exif", "xmp"}|null, "orientation": int, "sha256", "pending": str|absent}` with `references/<id>.webp` libwebp's output. Case groups (prefixes): `size-<1x1|7x3|33x65>-`, `photo-<lossy|lossless>-q<0|25|50|75|90|100>-m<0-6>`, `pal<2|256>-`, `alpha-`, `exact-<0|1>-`, `anim-<sprite|pan|clear|identical|allsame|cropped-first>-k<0|1|3>`, `meta-`, `rgba-bgra-`. Task 18 writes every case with `"pending": "webp-codec#2: Task <23|25|26|27|28>"`, the task that turns it green.

**Bench (`tests/Darkraise.Benchmarks`):** native `webp` (`tools/benchmarks/webp_bench.c`, the command-line and output protocol of `png_bench.c`, libwebp SIMD on, linked with the pinned optimized-routines); rows `webp.decode.lossy`, `webp.decode.lossless`, `webp.decode.alpha`, `webp.decode.anim`, `webp.encode.lossy`, `webp.encode.lossless` (quality 75, effort 4), corpus `benchmark.webp`, `compare` `exact`, `bar` 2.0, `gated` false.

**Fuzz:** target `webp-decode` (`tests/Darkraise.Imaging.Testing/Fuzzing/WebPDecodeTarget.cs`, asset `fuzz.webp-decode`, store `tests/assets/verification/fuzz/webp-decode/`): a selector byte then the file; `selector % 2 == 0` runs `DecodeFrames` over every frame, odd runs `Decode` of frame `(selector / 2) % FrameCount`; limits start from `gif-decode`'s. Seams as `GifDecodeTarget` has them: `internal static FuzzTarget TargetFor(Func<IImageCodec> createCodec)` and `[ThreadStatic] internal static Action<string, int>? RunHook`.

**NativeAOT checks (`tests/Darkraise.AotTests/Modules/CodecChecks.cs`):** `("Imaging/Codecs/WebP", "WebP lossy, alpha, lossless and animated decode")`, `("Imaging/Codecs/WebP", "WebP encodes give pinned hashes")` (Task 34); decode SIMD kernel checks under `("Imaging/Codecs/WebP", "<kernel> agrees at every width")` (Task 14).

## Assumptions (evidence)

- The riskiest assumption (a C# port of libwebp 1.6.0's encoders is byte-identical on every CI leg) — unverified — Task 19 verifies the maths bit for bit on every call the reference makes over the encode corpus before any encoder is ported, and Tasks 23 and 25 end with byte identity on a lossless and a lossy encode; each stops the run for the owner (`scripts/auto-run stop --reason`) if it cannot be reached.
- libwebp 1.6.0 is the newest tag (`git ls-remote --tags https://github.com/webmproject/libwebp.git`, 2026-12-05). Its run-time dispatch switch (`cwebp -noasm`'s mechanism), gif2webp's loop arithmetic, `WebPAnimEncoder`'s sanitizer, the demuxer's verdicts and the animation encoder's canvases are from memory (Fable, inference) — unverified — Tasks 1, 2 and 17 quote each from the source.
- `BoolDecoder` exposes only `Overrun` and is a `ref struct` over one span (`src/Darkraise/IO/Compression/BoolDecoder.cs:11-25`, read 2026-12-05), so Task 9 adds the bit count and the resumable state.
- `ExportService` builds the carried metadata from EXIF, XMP and IPTC only (`src/Darkraise/Imaging/Formats/Export/ExportService.cs:221-225`, read 2026-12-05); ICC on export is deferred (register row 7).
- `generate.py --materialize` refuses a case with frame references (`tools/conformance/generate.py:329-333`); Task 4 adds per-frame hashes or excludes the suite's animated files.
- A frames manifest row needs `loopCount` and `delayTicks` (`tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs:67-68`).
- `ModuleGuardTests.cs:18` and `aot-matrix.acceptance.cs:1398` allowlist `Imaging/Codecs/WebP` as options-only ("the codec's epic removes the entry"); Task 34 removes both entries.
- `ExportServiceTests.ExportAsync_WebP_ThrowsCodecUnavailable` (`tests/Darkraise.Tests/Imaging/Formats/ExportServiceTests.cs:215`) asserts the unavailable path on the default registry; Task 30 changes it to a registry without WebP.
- The full core suite has no passing row in `.dforge/suites.tsv` for the Integration check's key (last three runs exit 1 in 575-825 s, read 2026-12-05), so the Task check is rule 4.
- No `campaigns.jsonl` line lists `BoolDecoder.cs`, `BoolEncoder.cs`, `HuffmanCodeBuilder.cs`, `HuffmanDecodeTable.cs` or `LsbBitReader.cs` (Fable, 2026-12-05); Tasks 9 and 21 check again before changing them.
- The encoder has no vector path in this epic: the bench rows are not gated (bar 2.0, `gated` false), so R4 does not need one; A26's kernel checks cover the decode kernels of Task 14.
- The Win32UI and editor tests run only on the `windows=true` dispatch of Task 36; Task 30 relies on that dispatch for them.
- Callers of the four old public types in darkfoto and the modder are unverified (no checkout on this host); the owner chose removal now (Decision 25), and `CHANGELOG.md` names the replacement.
- Early CI: the owner chose "No early run" at the spec review (2026-12-05), so the header has no `Early CI:` line.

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
- Create: `tools/conformance/webp_reference.c`, `tests/assets/verification/conformance/webp/source.json`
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
- `...::test_libwebp_build_flags` (unit): the recipe's compile command for a fake source holds `-O2`, `-ffp-contract=off`, `-DWEBP_DISABLE_SIMD` (or the 1.6.0 equivalent Task 1 records) and no `-march`; fails today.
- `...::test_reference_decodes_a_still_and_an_animation` (integration, skipped unless `WEBP_REFERENCE` names a built tool): given a 2×2 lossless still and a 2-frame animation written by the pinned `cwebp`/`img2webp`, asserts exit 0, one and two PAMs with `MAXVAL 65535`, and the JSON line's `frames`, `loopCount` and `durationsMs`; fails today because the tool does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_webp_generate -v`
Expected: FAIL (`KeyError: 'webp'`).

- [ ] **Step 3: Implement**

1. Fetch `libwebp-1.6.0.tar.gz`, record its SHA-256 in `source.json` `sources` (`url`, `sha256`, `licence` `BSD-3-Clause`, `mirror` the git tag) and in Contracts' Global Constraints line by editing nothing else.
2. The `libwebp` recipe compiles `src/{dec,demux,dsp,utils,enc,mux,sharpyuv}` and `imageio`/`examples` objects the tools need with `cc -O2 -ffp-contract=off`, SIMD off; quote in `source.json` `notes` the 1.6.0 mechanism that turns run-time CPU dispatch off (`VP8GetCPUInfo` set to NULL, as `cwebp -noasm` does) and apply it in `webp_reference.c`'s `main` before any decode.
3. `webp_reference.c` implements Contracts' protocol, including `--incremental` (feed `WebPIDecode` the whole cut input, write rows `< last_y`, zero the rest) and the exit-2 message.
4. Build `cwebp`, `img2webp`, `gif2webp` and `dwebp` from the same objects for Tasks 2-4.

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
- Create: `tools/conformance/webp_generate.py` (`--probes`), `tools/conformance/webp_ruling17.json`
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
- Modify: `tools/conformance/webp_generate.py` (matrix groups), `tools/conformance/generate.py` (`webp` decode generation, 4 MiB cap)
- Create: `tests/assets/verification/conformance/webp/` (`manifest.json`, `cases/`, `references/`), `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPManifestGuardTests.cs`
- Modify: `tests/assets/verification/register.json` (asset `conformance.webp`, storage `lfs`, gate `commit`), `tests/assets/verification/tolerances.json` (`conformance/webp` at zero), `tools/gates/conformance_pending.py` (`webp` → `src/Darkraise/Imaging/Codecs/WebP/`)

**Interfaces:**
- Consumes: Contracts › Tools: `webp_ruling17.json`, `webp_reference` (Tasks 1-2).
- Produces: Contracts › Tools: `conformance/webp/manifest.json` with pending marks.

**Items:** 1
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `WebPManifestGuardTests.cs::Every_group_has_a_case` (unit, theory over Contracts' `webp_generate.py` prefixes and every Ruling 17 row whose verdict is `as expected`): asserts at least one manifest case id starts with the prefix or is the row's probe; fails today because the manifest does not exist.
- `...::Damaged_cases_carry_only_decodable_warnings` (unit): every case with `warnings` is a still whose `expect` is `decode`; every `excluded` entry of `source.json` names its reason and a register row; fails today.
- `...::Frames_rows_carry_delay_ticks` (unit): every `frames` case has `loopCount` and `delayTicks` equal to `durationsMs × 10,000`; fails today.
- `tools/tests/test_webp_generate.py::test_corpus_under_cap` (unit): the generated directory is at most 4,194,304 bytes (`source.json` `byteCap`); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPManifestGuard"`
Expected: FAIL (manifest missing).

- [ ] **Step 3: Implement**

1. Add the matrix groups of Contracts to `webp_generate.py` from small synthetic sources (deterministic gradients and noise from a fixed seed).
2. `generate.py webp`: generate, reference each case (`--incremental` where `incremental`), write the manifest with `pending` marks, `delayTicks`, `warnings`, `refuse` outcomes, and fail over `byteCap`.
3. Register the asset, the tolerance row and the pending-gate mapping. Add the `webp` corpus to `.gitattributes` LFS patterns as the GIF corpus is.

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
- Modify: `tests/assets/verification/register.json` (asset `conformance.webp-suite`, storage `generated`, gate `nightly`), `tools/gates/conformance_pending.py` (`webp-suite`)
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
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPChunkWalker.cs`, `WebPFile.cs`, `WebPCheckpoints.cs`, `WebPCodec.cs` (Sniff, Capabilities, Identify; decode members throw `NotSupportedException` until Task 15)
- Create: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPStreamBuilder.cs`, `tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs`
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

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP"`
Expected: FAIL (does not compile until the types exist, then fails per contract).

- [ ] **Step 3: Implement**

1. `WebPStreamBuilder`: a fluent writer of RIFF/WEBP, VP8X with flags, ICCP, ANIM, ANMF with sub-chunks, ALPH, VP8 and VP8L chunks holding supplied bitstreams or minimal valid headers, EXIF, XMP, unknown chunks, odd sizes with or without pads, and truncation at any byte; it records each chunk's offset.
2. `WebPChunkWalker.Walk` by spec §3 Chunk walk over `RiffReader` with Contracts' limits: the recovery contract around `RiffReader.IsTruncated` (read the cut chunk's header itself), Ruling 17's rows as recorded, the bitstream header parse that sizes each frame, `CheckImage` on canvas and frames, the frame list grown as met, the checkpoint cadence of spec §4 (1 MiB, 4,096 chunks).
3. `WebPCodec`: `Sniff`, `Capabilities`, `Identify` from the walk.
4. The acceptance file with all 36 facts skipped.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~webp-codec"`, then `tools/warnings.sh core`
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging/webp-codec.acceptance.cs
git commit -m "feat(webp): walk WebP chunks and identify frames"
```

### Task 6: Metadata in the walk

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPChunkWalker.cs` (ICCP, EXIF, XMP, orientation), `WebPCodec.cs` (`MetadataSupport`, `Identify`'s metadata)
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
- `...::Cut_lossless_still_rows` (unit, theory over the `warn-truncated-lossless` cases and row (l)'s VP8L cut probes): `rowsDecoded` equals the record's `lastY`; fails today.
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
- Test: `tests/Darkraise.Tests/IO/Compression/BoolDecoderStateTests.cs`, `tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs` (one row)

**Interfaces:**
- Consumes: none.
- Produces: Contracts › `BoolDecoder` additions.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `BoolDecoderStateTests.cs::Resumed_decoder_continues_identically` (unit): over 4 KiB of random bytes with random probabilities, decoding 1,000 booleans, `Save()`, constructing a new decoder from the same span and the state, then 2,000 more gives the same 3,000 booleans as one uninterrupted decoder; fails today because `Save` does not exist.
- `...::BitsConsumed_counts_shifted_bits` (unit): after reading known literals from a hand-computed RFC 6386 stream, `BitsConsumed` equals the hand-computed count; fails today.
- `...::Overrun_rule_unchanged` (unit): the existing overrun cases give the same `Overrun` values as before; passes today and must still pass.
- Before editing, run `rg -l 'BoolDecoder.cs' tests/assets/verification/fuzz/*/campaigns.jsonl` and record any target in the ledger.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~BoolDecoder"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. Count bits shifted out in the normalisation loop; `Save` copies position, range, value, bit count and `Overrun`; the resuming constructor restores them over the given span. The JPEG/VP8 callers stay unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~BoolDecoder|FullyQualifiedName~shared-codec-primitives"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO/Compression/BoolDecoder.cs tests/Darkraise.Tests/IO/Compression/BoolDecoderStateTests.cs tests/Darkraise.Tests/Imaging/shared-codec-primitives.acceptance.cs
git commit -m "feat(io): let BoolDecoder save and resume"
```

### Task 10: VP8 header, modes and tokens

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Decoder.cs` (port of `vp8_dec.c`, `tree_dec.c`, `quant_dec.c`: frame header, segment and filter headers, partitions, intra modes, coefficient tokens, dequantisation), `Vp8Tables.cs` (probability and quantiser tables)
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
- `...::Modes_and_tokens_match_libwebp` (unit): for the `lossy-q50-m4` case, the first macroblock row's intra modes and dequantised coefficients equal values dumped once by `webp_reference --dump-mb0` (Task 10 adds that option to the tool, printing JSON) and stored as `tests/Darkraise.Tests/Imaging/Codecs/WebP/vp8-mb0.json`; fails today.
- `...::End_of_data_verdict` (unit, theory over row (m)'s VP8 probes): the decoder's end-of-data verdict derived from `BitsConsumed` matches libwebp's (`MalformedFileException` where libwebp refuses, a decode where it accepts, including the partition needing its final byte); fails today.
- `...::Refusals` (unit): a partition size past the chunk → `MalformedFileException`; a non-key frame and version 4 → `UnsupportedFormatException`; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8DecoderHeader"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port the header, segment, filter, quantiser and probability-update parsing, the token partitions (each a `BoolDecoder` resumed from its saved state per macroblock row), intra-mode and token reading and dequantisation, with origin headers.
2. Increment `WebPCodec.BitstreamDecodersCreated` on construction; charge the row caches and contexts as sized (spec §4).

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
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Dsp.cs` (port of `dsp/dec.c` scalar: inverse DCT and WHT, intra predictors, simple and complex loop filters), `Vp8Frame.cs` (port of `frame_dec.c`: reconstruction and filtering with libwebp's filter delay)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8ReconstructionTests.cs`

**Interfaces:**
- Consumes: Task 10's modes and coefficients.
- Produces: `Vp8Decoder.DecodeRows` filtered YUV 4:2:0 rows, `RowsAvailable`.

**Items:** 1
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `Vp8ReconstructionTests.cs::Yuv_matches_libwebp` (unit, theory over `lossy-q<0|50|100>-m<0-6>` and `lossy-filter-*` cases): the Y, U and V planes equal planes `webp_reference --dump-yuv` writes (Task 11 adds the option; the planes are computed at test time from the corpus file when `WEBP_REFERENCE` is set, and from `vp8-yuv/*.yuv` files committed beside the test for three cases otherwise); fails today.
- `...::Each_predictor_and_filter` (unit, theory): every 16×16, 4×4 and chroma predictor and both filters on hand-built blocks give values from RFC 6386's reference formulas; fails today.
- `...::Macroblock_row_cancellation` (unit): a 64×64 image gives a `Vp8Row` check per macroblock row; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8Reconstruction"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Port the scalar DSP functions and `frame_dec.c`'s row loop: reconstruct, delay, filter, emit rows; a cut partition leaves `RowsAvailable` at the rows libwebp would output.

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
- Produces: `Vp8Upsampler.ToRgba`; lossy stills decode to `Rgba8` with alpha 255.

**Items:** 1
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `Vp8UpsamplerTests.cs::Every_lossy_case_decodes` (unit, theory over every `lossy-` and `size-` case of `conformance/webp` whose image is VP8 without ALPH): RGBA equals the reference PAM; fails today.
- `...::Odd_sizes` (unit, theory over widths and heights 1-17): the edge columns and rows equal the references; fails today.
- `...::Cut_lossy_still_rows` (unit, theory over `warn-truncated-lossy` and row (l)'s VP8 cut probes): the rows output equal the record's `lastY`; fails today.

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
- Create: `src/Darkraise/Imaging/Codecs/WebP/Vp8Dsp.Vector.cs`, `Vp8Upsampler.Vector.cs` (`Vector128`, and `Vector256` where it pays: inverse transforms, loop filters, upsampling)
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (kernel checks), `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` if it lists checks
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8VectorKernelTests.cs`

**Interfaces:**
- Consumes: Task 11's and Task 12's scalar kernels.
- Produces: Contracts › NativeAOT kernel checks.

**Items:** 1
**Depends on:** Task 13
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `Vp8VectorKernelTests.cs::Kernel_agrees_with_scalar` (unit, theory over each kernel × {scalar, 128, 256}): 10,000 random inputs give outputs equal to the scalar twin; fails today because the vector files do not exist.
- `SimdGuardTests` (existing): passes only once each new kernel has its scalar, 128-bit and 256-bit check in `CodecChecks.cs`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Vp8VectorKernel|FullyQualifiedName~SimdGuard"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Vector paths selected by `Vector128.IsHardwareAccelerated`/`Vector256.IsHardwareAccelerated`, each bit-exact with its scalar twin; register the checks.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~SimdGuard|FullyQualifiedName~CheckRegistry"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests tests/Darkraise.AotTests/Modules/CodecChecks.cs
git commit -m "perf(webp): vectorise VP8 decode kernels"
```

### Task 15: Compositing, frame recovery and the decode entry points

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPCompositor.cs`
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs` (`Decode`, `DecodeFrames`, `IFormatChoosingSink`, recovery, `webp.corrupt-frame-data`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPDecodeTests.cs`

**Interfaces:**
- Consumes: Contracts › `WebPChunkWalker`, `Vp8LDecoder`, `Vp8Decoder`, `Vp8Upsampler`, `WebPAlphaDecoder`.
- Produces: Contracts › `WebPCompositor`, `WebPCodec.Decode`/`DecodeFrames`, `BitstreamDecodersCreated`; acceptance facts A4, A5, A6, A7, A11, A35 filled.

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
- `...::Decode_buffers_charged` (unit): a decode whose frame buffers pass `MaxDecompressedBytes` → `ImageLimitExceededException` before allocation; `Decode(Frame = 0)` of a 500-frame file whose frames together pass the limit succeeds; a 100-frame 1920×1080 lossless animation of full-canvas frames decodes under the default limits; fails today.
- `...::Composite_cancellation` (unit): a `Frame` check per frame and a `Composite` check every 256 rows of a blend; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~WebPDecodeTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `WebPCompositor` as `anim_decode.c`: transparent canvas, dispose-to-background of the previous frame's rectangle, `BlendPixelNonPremult` or overwrite.
2. `Decode(Frame = N)` composites 0..N; `DecodeFrames` composites once and delivers from `request.Frame`; spec §3 Errors' recovery: a cut still keeps its rows, a cut frame and later frames are absent, frame 0 cut inside its data is kept partial, a corrupt later frame inside a complete chunk is drawn as nothing with one `webp.corrupt-frame-data` (Decision 24), a corrupt frame 0 is `MalformedFileException`.
3. Fill acceptance facts A4, A5, A6, A7, A11, A35.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 tools/test.sh --project core "FullyQualifiedName~Codecs.WebP|FullyQualifiedName~webp-codec"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): composite frames and recover damage"
```

### Task 16: Decode conformance, limits, concurrency and engine open

**Files:**
- Modify: `tests/assets/verification/conformance/webp/manifest.json` (remove every `pending` mark), `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`CreateDefault` adds `WebPCodec`; `KnownButUnclaimed` drops `webp`), `src/Darkraise/Imaging/Documents/DocumentManager.cs` (one `RecoveredCorruptData` per `webp.*` warning, if not already generic)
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
Expected: PASS (full core suite; tests that asserted WebP is unclaimed fail here and are fixed under Task 30's list only if they are not imaging tests: report any other).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging tests/assets/verification/conformance/webp tests/Darkraise.Tests/Imaging
git commit -m "feat(webp): ship the WebP decoder in the registry"
```

---
