# Serving Pipeline and AVIF Encode Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add `Darkraise.Imaging.Serving`, which decodes a source once and writes up to 16 resized, upright, colour-converted, re-encoded outputs (first frame or animated) under a memory budget and a cancellation token, and an encode-only `AvifCodec` whose AV1 intra encoder is ported from libaom at speeds 6 and 9.

**Architecture:** Task 1 is the spec's riskiest-assumption check: the A8 measure (a child process, pool events, sampled live bytes, a calibration test) and the per-codec peaks under a computed share, which fill the decoder table and stop for the owner if a divisor cannot hold a codec. The pipeline is then built on the existing encoders: the shared orientation transform and `OrientingSink`, the request and plan step, the budget, the fan-out decode with one chain per output, the still encode and write steps, the push encoders of WebP, GIF and PNG and the animated path, then the encoder table, the corpus and the `serving` fuzz target. The AVIF half starts from pinned references (libavif 1.4.2 with the libaom and dav1d releases its `ext/` scripts name) and a vector harness built from libaom's own sources, builds the container and a minimal key frame that dav1d decodes to the encoder's reconstruction (the walking skeleton), then ports the tools layer by layer, each checked by bit-exact kernel vectors from libaom and the dav1d round trip, and ends with sequences, SIMD, the corpus, BD-rate, fuzzing, benchmarks, NativeAOT, documentation and CI evidence.

**Tech Stack:** C# 13 / .NET 10, core BCL only; xUnit v3 in `Darkraise.Tests`; Python 3 generators and `tools/tests` unittest; C reference programs built against pinned libavif, libaom and dav1d at generation only.

**Spec:** docs/dforge/specs/2026-12-11-serving-pipeline-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest total is 8, and Tasks 4 and 13 have risk 3

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted Linux (ubuntu-24.04), Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-11 — dforge:judge-opus — executability 11 / coherence 12 / coverage 14 / assumptions 11 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); no project is added under `src/` (gate 2). New test-side projects live under `tests/` or `tools/`.
- Layering (spec §2, A31): `Darkraise.Imaging.Serving` references the codec module, `Pixels`, `Primitives`, `Resampling`, `Color` and `Metadata`; nothing in the engine outside `Imaging/Serving` references it, and it does not use the document model. `Codecs/Avif` references nothing in the engine beyond `Darkraise.IO`, the codec module root (`Darkraise.Imaging.Codecs`), `Pixels`, `Primitives` and `Darkraise.Imaging`'s exception types; its container writer is self-contained (no `HeifMetaWriter`, nothing moved into `Darkraise.IO.Containers`).
- Decision 3: no decoder changes and no `DecodeLimits.cs` change; Serving bounds a decoder only by lowering `MaxDecompressedBytes` in the request's limits. Decision 14: the push encode paths in the WebP, PNG and GIF encoders are permitted. Decision 15: `Codecs/CodecBuffers.cs` and `IO/AllocationHook.cs` do not change.
- Public API (spec §2) names, defaults and comments are binding: `ImageServer.Serve`, `ServeRequest` (`MemoryBudget` 268,435,456, `MaxOutputFrames` 300), `ServeOutput`, `ResizeMode { Fit, Cover, Exact }`, `ServeResult`, `ServedImage`, `AvifCodec`, `AvifEncoderOptions` (`Quality` 60, `Speed` 6, `Subsampling` Y420, `Matrix` Bt601, `FullRange` true), `AvifMatrix`. Every public type is XML-documented; `Imaging/Serving/.editorconfig` and `Imaging/Codecs/Avif/.editorconfig` make CS1591 an error.
- Errors (spec §3): `Serve` lets out only `ImageLimitExceededException`, `UnsupportedFormatException`, `CodecUnavailableException`, `CodecFaultException`, other `FileFormatException` subclasses, `OperationCanceledException`, `ArgumentException` (the request) and `IOException` from the source or a destination. Serving's own sink faults are rethrown unwrapped; a push encoder's fault is wrapped as `CodecFaultException` with its format id.
- Determinism (spec §6.4): AVIF output bytes depend only on the input pixels and options; no `Math.Log`, `Math.Exp`, `Math.Pow`, `MathF` transcendental or `FusedMultiplyAdd` call under `Codecs/Avif` (Task 21's guard); the encoder runs on the calling thread and checks its token once per superblock and inside every filter search loop.
- Ported files (R6): every file ported from libaom or libavif opens with the repository's three-line origin header naming the project, the pinned release and the source file(s); `PortedFileHeaderTests` passes.
- Tests: Serving tests in `tests/Darkraise.Tests/Imaging/Serving`, AVIF tests in `tests/Darkraise.Tests/Imaging/Codecs/Avif` (xUnit; never `using Darkraise.Testing;`); conformance theories in `tests/Darkraise.Tests/Imaging/Conformance` with `Category=Conformance`; assets only through `VerificationAssets.Path`; foreign tests (Data, Testing, DontStarve, Git, Metadata's own) are never edited, except the id lists the fuzz tests pin.
- References at generation only (spec §8): libavif 1.4.2 (the version `metadata_tools.json` already pins), and the libaom and dav1d releases its `ext/aom.cmd` and `ext/dav1d.cmd` name at that tag, each pinned by URL and SHA-256 in `tools/conformance/avif_tools.json`; built from source into the tool cache; no test of the core suite needs them (their tests skip without them, and CI's `references=avif-encode` dispatch builds them).
- Dev host commands: `CAP='systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --'` wraps every raw `dotnet` build, publish or test executable, with `-m:2`, a `timeout` and `--disable-build-servers`; this checkout is a linked worktree, so `dotnet build-server shutdown` is never run; `tools/build.sh` and `tools/test.sh` apply the cap themselves. A core run uses a filter text while iterating (`tools/test.sh --project core "FullyQualifiedName~Serving"`). Big publishes and Python comparisons set `TMPDIR=/var/tmp`.
- Commits: local, `<type>(<scope>): <subject>`, subject at most 50 characters, no attribution; files under `docs/dforge` need `git add -f`; `.superpowers/` is never staged. Nothing is pushed except the run's branch (`ALLOW_PUSH=1 git push origin HEAD:feat/serving-pipeline`), in Task 41; `master` and tags never.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Memory probe (Task 1):** console project `tests/Darkraise.Imaging.MemoryProbe` (`net10.0`, executable `darkraise-memory-probe`, `ReferenceOutputAssembly="false"` from `Darkraise.Tests` and copied beside its binary as `Darkraise.Core.Tests` copies `Darkraise.Tests.AskpassHost`). `darkraise-memory-probe calibrate` and `darkraise-memory-probe decode --source FILE --share BYTES [--frames] [--stop-after N]` (with `--frames`, `detail` is `{"framesDecoded": int, "charged": long}`) and `darkraise-memory-probe serve --source FILE --request JSON` each print one JSON line `{"peak": long, "budget": long?, "samples": int, "outcome": "ok"|"<exception type>", "detail": string?}` and exit 0 (an `outcome` other than `ok` is data, not an exit code). `tests/Darkraise.Imaging.Testing/Memory/MemoryProbeRunner.Run(string verb, params string[] args)` → `MemoryProbeResult(long Peak, long? Budget, int Samples, string Outcome, string? Detail)` starts it and parses the line. The measure is spec §4's, implemented in `tests/Darkraise.Imaging.Testing/Memory/LiveBytesMeter.cs` (usable in-process by `Darkraise.Tests` and used by the probe). Task 1's measurements are committed in `tests/assets/verification/serving-memory.json`: `{"decoders": {"<format id>": {"fixedBytes": long, "rowMultiple": int, "divisor": int, "stopsAtNullFrame": bool}}, "largestAnimated": {"format": string, "width": int, "height": int, "frames": int, "tier": int}}`; Task 4 copies the decoder rows into `ServingDecoderTable` (a test compares the two), and Tasks 9 and 12 read `largestAnimated` from it.
- **Orientation (Task 2):** internal `ExifOrientationTransform.For(int exif)` → `(bool Transpose, bool FlipX, bool FlipY)` in `src/Darkraise/Imaging/Codecs/ExifOrientationTransform.cs` (moved from `SurfaceIngest.OrientationTransform`, which is deleted, its callers repointed); internal `OrientingSink(PixelBuffer target, int orientation) : IPixelSink` in `src/Darkraise/Imaging/Codecs/OrientingSink.cs`, whose target is allocated at the oriented size by the caller, and whose `Begin` refuses a header whose oriented size differs from the target's with `ArgumentException`.
- **Plan (Task 3):** internal `ServePlanner.Plan(ImageInfo info, ServeRequest request, CodecRegistry codecs)` → `ServePlan { SizeI OrientedSize; int Orientation; IReadOnlyList<OutputPlan> Outputs; SizeI? TargetSize }`; `OutputPlan { int Index; SizeI TargetSize; SizeI PreOrientationSize; RectI? StoredRegion (null until decoded; Cover only); IImageCodec Encoder; bool Animated; PixelFormat? EncodeFormat (null until the working format is known) }`; internal `ServePlanner.CoverRegion(SizeI decoded, SizeI preOrientationTarget)` → `RectI` (spec §3 step 6 formula, each side at least 1); internal `ServingFormatLimits.MaxSide(string formatId)` → `int?` (`webp` 16,383, `gif` 65,535, `avif` 65,536, `jpeg` 65,535, `png` 2,147,483,647, others null) and `ServingFormatLimits.CarriesAlpha(string formatId, PixelFormat format)` → `bool` (false for `jpeg`, 24-bit `bmp`, `pnm` P5/P6).
- **Validation (Task 3):** internal `ServeValidation.Validate(ServeRequest request, CodecRegistry codecs)` throws `ArgumentException` whose `ParamName` is `request` and whose message names the failing output index for each case of spec §2.
- **Budget (Task 4):** internal `ServeBudget.Reserve(ServePlan plan, ImageInfo info, long sourceLength, ServeRequest request)` → `BudgetReservation { long Total; long DecoderShare; IReadOnlyList<long> PerOutput; long EncodedCap(int output) }`, throwing `ImageLimitExceededException` with message `Serving needs {Total} bytes before decoding, above the memory budget of {MemoryBudget} bytes.` when `Total > MemoryBudget`; internal `ServingDecoderTable.For(string formatId)` → `DecoderAllowance(long FixedBytes, int RowMultiple, int Divisor)`; internal `ServingEncoderTable.For(string formatId, EncoderOptions options)` → `EncoderCost(double WorkingBytesPerPixel, double EncodedBytesPerPixel)` (unknown codec: 16 and 16); `const long ServingFixedBytes` in `ServeBudget`. The decoder's limits are `request.Limits with { MaxDecompressedBytes = DecoderShare / Divisor }`. A codec refusal against that lowered limit is rethrown as `ImageLimitExceededException` with message `The decoder needs more than its share of {share} bytes: the memory budget is {budget} bytes and Serving reserved {reservation}.`
- **Capped stream (Task 4):** internal `CappedBufferStream(long cap, string outputName) : Stream` (seekable, writable, readable; grows in chunks of 65,536 bytes through `AllocationHook.Allocate<byte>`; a write past `cap` throws `ImageLimitExceededException` naming the output and the cap; `Charge(long retained)` adds encoder-held bytes against the same cap, `Release(long bytes)` removes them; `CopyTo(Stream destination, CancellationToken)`; `Dispose` returns nothing to any pool).
- **Fan-out (Task 5):** internal `FanOutSink(IReadOnlyList<OutputChain> chains) : IPixelSink` builds each chain in `Begin` from the decoded header; internal `OutputChain` holds `ResamplingSink → ColorConvertingSink? → OrientingSink` into its own `PixelBuffer` and exposes `PixelBuffer TakeFrame()`, `bool LinearLightApplied`, `ColorConversionOutcome Outcome`, `string? IgnoredProfileReason`, `Begin(ImageHeader)` for each new frame.
- **Push encoders (Tasks 7-8):** internal interface `IPushEncodingCodec` in `src/Darkraise/Imaging/Codecs/IPushEncodingCodec.cs`: `IPushEncodeSession BeginPush(Stream output, EncoderOptions options, CancellationToken cancellationToken)`; internal `IPushEncodeSession : IDisposable` with `long Add(EncodeFrame frame)` (returns the encoded bytes the session now retains in memory beyond what it has written to `output`) and `void Finish()` (writes everything retained, releasing each held frame as it is written). `WebPCodec`, `GifCodec`, `PngCodec` (Tasks 7-8) and `AvifCodec` (Task 34) implement it. PNG's session requires a seekable output.
- **AVIF public API (spec §2):** `AvifCodec : IImageCodec` (`Format.Id` `avif`, `Capabilities` `Encode | MultiFrameEncode`, `EncodeFormats` `Gray8, Gray16, Rgb24, Rgba32, Rgb48, Rgba64` in the codec module's `PixelFormat` names as Task 18 confirms them, `Sniff` true for `ftyp` major or compatible brand `avif`/`avis` within `SniffLength` 32); `AvifEncoderOptions` and `AvifMatrix { Bt601, Bt709, Bt2020Ncl, Identity }` as spec §2.
- **AV1 internals (Tasks 16-34), namespace `Darkraise.Imaging.Codecs.Avif.Av1`:** `Av1Plane(int Width, int Height, int BitDepth)` with `ushort[] Samples` (row-major, stride `Width`) for every depth; `Av1Picture(Av1Plane Y, Av1Plane? U, Av1Plane? V, Av1ChromaLayout Layout)` with `Av1ChromaLayout { Mono, Y420, Y422, Y444 }`; `Av1EncodeSettings { int BaseQIndex; int Speed; int BitDepth; Av1ChromaLayout Layout; bool Lossless; bool StillPicture; int MatrixCoefficients; int ColourPrimaries; int TransferCharacteristics; bool FullRange }`; `Av1FrameEncoder.Encode(Av1Picture source, Av1EncodeSettings settings, CancellationToken)` → `Av1EncodedFrame(byte[] SequenceHeaderObu, byte[] FrameObus, Av1Picture Reconstruction)`; `Av1SequenceHeader.Write(Av1EncodeSettings, SizeI)` → `byte[]` and `Av1SequenceHeader.ConfigRecord(...)` → the 4-byte `av1C` prefix plus config OBUs. Internal seam for tests: `AvifCodec.EncodeForTest(IEnumerable<EncodeFrame>, AvifEncoderOptions, CancellationToken)` → `AvifEncodeResult(byte[] File, IReadOnlyList<Av1Picture> Colour, IReadOnlyList<Av1Picture>? Alpha)`.
- **AV1 vectors (Task 15):** `tools/conformance/av1_vectors.c` links the pinned libaom sources and prints JSON for a named kernel; `python3 tools/conformance/av1_vectors.py <kernel>... [--out tests/assets/verification/av1-vectors]` writes `<kernel>.json` (`{"kernel", "libaom", "cases": [{"in": ..., "out": ...}]}`, seeded, at most 2 MiB each, plain files, not LFS); registered as asset `verification.av1-vectors` (gate `commit`). C# tests read them through `Av1Vectors.Load(string kernel)` in `tests/Darkraise.Tests/Imaging/Codecs/Avif/Av1Vectors.cs`. Kernel names used: `entenc`, `obu-header`, `txb`, `rgb2yuv`, `rd-math`, `fwd-txfm`, `inv-txfm`, `quant`, `optimize-b`, `intra-pred`, `intra-edge`, `cfl`, `costs`, `dist`, `intra-search`, `speed-features`, `partition`, `loopfilter`, `lpf-search`, `cdef`, `cdef-search`, `wiener`, `wiener-coding`, `sgrproj`, `lr-search`, `quality-map`.
- **Round trip (Tasks 14-15, extended by Tasks 19-34):** `tools/conformance/avif-encode-host` (dotnet console, built like `webp-encode-host`): `avif-encode-host --cases CASES.json --out DIR` writes `<id>.avif`, `<id>.y4m` (the colour reconstruction, frames in order) and `<id>.alpha.y4m` when alpha; `tools/conformance/avif_reference.c` built by `python3 tools/conformance/avif_build.py` into the tool cache: `avif_reference decode FILE --decoder dav1d|aom --out OUT.y4m [--alpha OUT.alpha.y4m]` and `avif_reference avifenc SOURCE.(png|y4m) --speed S --quality Q --depth D --yuv L --matrix M --range full|limited [--lossless] --out FILE.avif --psnr` (prints `{"bytes": n, "psnr_y": .., "psnr_cb": .., "psnr_cr": ..}`). `tools/tests/test_avif_roundtrip.py::test_roundtrip` (subTest per case of `tools/tests/avif_roundtrip_cases.json`, skipped when `avif_build.py --check` exits nonzero) asserts both decoders' y4m equal the host's reconstruction byte for byte. Each AV1 task appends its cases to `avif_roundtrip_cases.json`.
- **Corpora:** `tests/assets/verification/conformance/serving` (`cases.json`, `sources/`, `references/<case>-<output>.<ext>`; asset `conformance.serving`, gate `commit`, LFS) and `conformance/avif-encode` (`encode.json`, `sources/`, `references/<id>.json` with our file's SHA-256, both decodes' SHA-256, avifenc's bytes and PSNRs; asset `conformance.avif-encode`, gate `commit`, LFS); `generate.py serving` and `generate.py avif-encode` write them; `ci.yml` `references=avif-encode[:verify]` runs the second (and a seeded batch of 32 random cases, `--random 32 --seed <fixed>`).
- **Fuzz targets:** `serving` and `avif-encode` in `tests/Darkraise.Imaging.Testing/Fuzzing`, with `tests/assets/verification/fuzz/<id>/` stores and register assets, as `MetadataReadTarget` does.
- **Benchmark rows:** `serve.jpeg.tiers` (native `serve`, a C composition in `tools/benchmarks/serve_bench.c`), `avif.encode.s6` and `avif.encode.s9` (native `avif`, `tools/benchmarks/avif_bench.c`), `gated: false`, `bar` 2.0.

## Assumptions (evidence)

- The decode seams are `IPixelSink.Begin(ImageHeader)` / `WriteRows(plane, y, rowCount, rows, stride)` and `IFrameSink.BeginFrame(int index, TimeSpan delay)` returning null to stop — `src/Darkraise/Imaging/Codecs/IPixelSink.cs`, `IFrameSink.cs`, checked 2026-12-11. Whether every multi-frame decoder stops decoding (and charging) when `BeginFrame` returns null is unverified — Task 1 verifies it per decoder.
- `CodecRegistry.Identify(source, limits, extensionHint, ct)`, `Decode(source, DecodeRequest, IPixelSink, hint, ct)`, `DecodeFrames(...)` and `Encode(formatId, frames, output, options, ct)` wrap codec faults as `CodecFaultException` — `src/Darkraise/Imaging/Codecs/CodecRegistry.cs:94-300`, checked 2026-12-11. `DecodeRequest.TargetSize` and `Region` cannot both be set (`RefuseRegionWithTargetSize`), so Cover's crop is applied in `ResamplingSink` (`ResampleOptions.SourceRegion`), never in the decode request — `src/Darkraise/Imaging/Resampling/ResampleOptions.cs`, checked 2026-12-11.
- `ResamplingSink(IPixelSink inner, SizeI size, ResampleOptions? options, CancellationToken)` and `ColorConvertingSink(IPixelSink inner, ColorProfile target, ColorConversionOptions? options)` exist; the latter has an internal overload taking a token — `src/Darkraise/Imaging/Resampling/ResamplingSink.cs:78`, `Color/ColorConvertingSink.cs:51-60`, checked 2026-12-11.
- `SurfaceIngest.OrientationTransform(int exif)` is internal and used by `SurfaceIngest` and `TileRasterSink` — `src/Darkraise/Imaging/Formats/Ingest/SurfaceIngest.cs:40`, checked 2026-12-11.
- `MetadataFilter.Apply(ImageMetadata, MetadataScope)` and `ExifOrientation.Stamp(byte[]? exif, int orientation)` exist — `src/Darkraise/Imaging/Metadata/MetadataFilter.cs:58`, `Codecs/ExifOrientation.cs:62`, checked 2026-12-11.
- `WebPAnimEncoder` is driven frame by frame (`Add`, `AddEnd`, `Assemble`), GIF `Local` mode streams with one frame of lookahead, and `PngImageWriter.OwnForm(PixelFormat)` gives a frame's own form — Fable round 2 report, `Codecs/WebP/WebPAnimEncoder.cs`, `Codecs/Gif/GifEncoder.cs:26-62`, `Codecs/Png/PngImageWriter.cs:89`, checked 2026-12-11.
- `AllocationHook.Requested` (`Action<long>`) is the one hook a test sets; `AllocationHook.Allocate<T>(long count)` reports before allocating — `src/Darkraise/IO/AllocationHook.cs:10-21`, checked 2026-12-11.
- The runtime's `ArrayPoolEventSource` (`System.Buffers.ArrayPoolEventSource`) raises `BufferRented`, `BufferAllocated`, `BufferReturned` and `BufferTrimmed` with a buffer id, a length in elements and a pool id, readable by an in-process `EventListener` — unverified (from memory) — Task 1 verifies it with its calibration test, and falls back as spec §4 says.
- libavif 1.4.2 is already the pinned `avifenc` of `conformance/metadata` — `tests/assets/verification/register.json:582`, checked 2026-12-11; the libaom and dav1d versions it names are read from its `ext/aom.cmd` and `ext/dav1d.cmd` by Task 14.
- `Codecs/Avif` does not exist and no codec of the default registry encodes `avif` — unverified — Task 18 verifies it (`rg -n '"avif"' src/Darkraise/Imaging/Codecs`).
- libaom's search entry points the vector harness calls (`av1_rd_pick_intra_sby_mode`, `av1_rd_pick_partition`, `av1_set_speed_features_*`, `av1_pick_filter_level`, `av1_cdef_search`, `av1_pick_filter_restoration`) can be reached from a C program linked against the pinned static libaom with an encoder context initialised through `aom_codec_enc_init` — unverified — Task 15 verifies it with its `speed-features` spike; where a function is file-static or needs state the harness cannot build, the fallback is a patch file `tools/conformance/av1_dump_hooks.patch` applied by `avif_build.py` that makes libaom print the decision at the call site during a normal `aomenc --allintra` run.
- The `webp-encode-host` pattern (a .NET host built by the generator, references from a C program) is the model for the AVIF corpus — `tests/assets/verification/conformance/README.md:64-95`, `.github/workflows/ci.yml:274-276`, checked 2026-12-11.
- Plan review round 1 scored borderline (11-14) with no Critical finding and no score of 8 or below, so no round 2 runs: all 12 Important findings were fixed in place (measurements moved to `serving-memory.json`, the meter moved to `Darkraise.Imaging.Testing`, Cover's no-upscale rule made literal, pinned pre-change hashes for the push paths, tolerances for searches through `Av1Math`, the harness spike, AOT hash checks for A24), decided 2026-12-11.

## Task index

1. Riskiest assumption: the A8 measure and the per-codec peaks
2. Shared orientation transform and OrientingSink
3. Serving request, validation and plan
4. Budget, decoder share and capped stream
5. Fan-out decode and output chains
6. Still encode and write steps
7. WebP and GIF push encoders
8. PNG push encoder
9. Animated serving
10. Cancellation, errors and large sources
11. Encoder table measurement
12. Serving corpus and composition reference
13. The serving fuzz target
14. AVIF references
15. AV1 vector harness and encode host
16. Range encoder and default CDFs
17. Bit writer, OBUs and the sequence header
18. AvifCodec, options and the still container
19. Walking skeleton: a minimal key frame
20. Colour input, layouts and depths
21. Deterministic RD math
22. Forward and inverse transforms
23. Quantisation, trellis and the lossless path
24. Intra predictors and edge filtering
25. Chroma-from-luma and mode-info coding
26. RD cost model and intra mode search
27. Partition search and speed features 6 and 9
28. Deblocking filter and level search
29. CDEF and strength search
30. Loop restoration: Wiener
31. Loop restoration: self-guided and the restoration search
32. Quality mapping, lossless and high bit depth
33. Alpha, metadata and colour items
34. Sequences and the AVIF push encoder
35. SIMD: transforms, predictors and distortion
36. SIMD: CDEF and loop filters
37. AVIF corpus and conformance
38. The avif-encode fuzz target
39. Benchmark rows
40. NativeAOT checks, documentation and notices
41. CI evidence, campaigns and gates

---

### Task 1: Riskiest assumption: the A8 measure and the per-codec peaks

**Files:**
- Create: `tests/Darkraise.Imaging.MemoryProbe/Darkraise.Imaging.MemoryProbe.csproj`
- Create: `tests/Darkraise.Imaging.MemoryProbe/Program.cs`
- Create: `tests/Darkraise.Imaging.Testing/Memory/LiveBytesMeter.cs`
- Create: `tests/Darkraise.Imaging.Testing/Memory/MemoryProbeRunner.cs`
- Create: `tests/assets/verification/serving-memory.json`
- Modify: `src/Darkraise/Darkraise.csproj` (`InternalsVisibleTo` `darkraise-memory-probe`)
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (reference and copy the probe)
- Modify: `Darkraise Framework.slnx`
- Test: `tests/Darkraise.Tests/Imaging/Serving/MemoryProbeTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the Memory probe entry of Contracts, including `serving-memory.json` (decoder allowances, divisors, stop behaviour, the largest full-canvas animated case), also summarised in spec §4.

**Items:** 1, 3

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `MemoryProbeTests::Calibration_counts_rentals_once_and_sees_plain_arrays` (integration): `MemoryProbeRunner.Run("calibrate")` runs three scripted phases in the child and reports each in `detail` as JSON; asserts (a) a held 1,000,000-byte `ArrayPool<byte>.Shared` rental raises the peak by 1,048,576 ± 65,536 bytes once and the measure after its return is within 65,536 of the baseline, (b) a held 250,000-element `ArrayPool<uint>` rental raises it by 1,048,576 ± 65,536 bytes, (c) a plain `new byte[8 MiB]` held while 1/32 of a 64 MiB budget of further garbage is allocated with no pool or hook call, then dropped, is in the reported peak (peak ≥ 8,388,608); fails today because the probe does not exist.
- `MemoryProbeTests::Decode_peaks_fit_the_share` (integration, theory over a progressive 6000×4000 JPEG, an interlaced PNG, a lossless WebP, an animated GIF and one file of every other decodable format, built in the test's temp directory from the existing generators or `PixelBuffer` encodes): `decode --source F --share S`, with S the decoded size × bytes per pixel ÷ 4 + 4 MiB, streams the decode into a `ResamplingSink` to a 512-pixel box; the allowance is fitted on three sizes (step 3.4) and this test runs a fourth, held-out size per format: asserts `outcome` is `ok` (every row must decode within its share) and `peak ≤ S + allowance(format)` from `serving-memory.json`; fails today because the probe does not exist.
- `MemoryProbeTests::Decoders_stop_at_a_null_frame` (integration, theory over animated GIF, APNG, animated WebP of 20 frames of 64×64): `decode --frames --stop-after 2` reports `detail.framesDecoded` and `detail.charged`; asserts, per decoder, the outcome recorded in `serving-memory.json`'s `stopsAtNullFrame`: when true, `framesDecoded` is 2 and `charged` is at most 3 frames' worth; when false, `framesDecoded` is 20; and asserts the JSON's value was set by this task's measurement (the file carries the probe's own output line beside it); fails today because the probe does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving.MemoryProbeTests"`
Expected: FAIL (`MemoryProbeRunner` not found)

- [ ] **Step 3: Implement**

1. The probe project (`net10.0`, `OutputType` Exe, `AssemblyName` `darkraise-memory-probe`, `InternalsVisibleTo` granted by `Darkraise` the way `Darkraise.Tests` is granted, so it can set `AllocationHook.Requested`), wired into `Darkraise.Tests.csproj` exactly as `Darkraise.Core.Tests.csproj` wires `Darkraise.Tests.AskpassHost` (`ReferenceOutputAssembly="false"`, the `GetTargetPath` copy).
2. `LiveBytesMeter` (in `Darkraise.Imaging.Testing`, so both the probe and in-process tests use it) implements spec §4's measure: an `EventListener` on `System.Buffers.ArrayPoolEventSource` keeps rented-not-returned bytes per buffer id (pool id → element size map: `ArrayPool<byte>.Shared`, `<uint>`, `<bool>`, `<int>`, `<ushort>`, learned by renting one array of each type at start-up and reading its pool id; an unknown id sets `outcome` to `UnknownPool`) and the pool-owned array set (allocated, not trimmed or dropped); a sample (`GC.Collect(2, Forced, blocking: true, compacting: false)`, `GC.GetTotalMemory(false)`) at every pool event that raises the running peak, at every `AllocationHook.Requested` call and every 1/32 of the budget allocated. The 1/32 trigger is a GC allocation-tick listener; if calibration (c) fails with it, replace it with a sampler thread polling `GC.GetTotalAllocatedBytes(false)` every 1 ms and re-run (spec §4).
3. `decode` streams `CodecRegistry.CreateDefault()` decodes with `MaxDecompressedBytes = share`; `serve` is a placeholder verb that prints `{"outcome":"NotBuilt"}` until Task 4 fills it (Task 4's tests exercise it).
4. Measure, for each format in the theory, the peak minus the codec's charged bytes as `FixedBytes + RowMultiple × (stored width × bytes per pixel)` (fit the two numbers over three sizes, round up to the next 4 KiB and next integer), and each codec's divisor k (the most separately checked whole-image buffers held at once: JPEG 1 per the spec; confirm). Write the table and the largest full-canvas animated case the default budget admits (source format, canvas, frame count, 1024-pixel tier) into `serving-memory.json` (Contracts), and summarise both in spec §4 as one sentence per codec.
5. Stop for the owner (spec §4) when a divisor cannot hold a codec within its share, or a divisor above 1 would refuse A1's three-WebP JPEG case or A9's 8000×6000 baseline JPEG under 256 MiB.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving.MemoryProbeTests"`
Expected: PASS (calibration green; every decode theory row `ok` within its share plus allowance)

- [ ] **Step 5: Commit**

`git add src/Darkraise/Darkraise.csproj tests/Darkraise.Imaging.MemoryProbe tests/Darkraise.Imaging.Testing/Memory tests/assets/verification/serving-memory.json tests/Darkraise.Tests "Darkraise Framework.slnx" && git add -f docs/dforge/plans/2026-12-11-serving-pipeline.md docs/dforge/specs/2026-12-11-serving-pipeline-design.md && git commit -m "test(serving): measure live bytes and codec peaks"`

### Task 2: Shared orientation transform and OrientingSink

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/ExifOrientationTransform.cs`
- Create: `src/Darkraise/Imaging/Codecs/OrientingSink.cs`
- Modify: `src/Darkraise/Imaging/Formats/Ingest/SurfaceIngest.cs` (delete `OrientationTransform`, call the shared one)
- Modify: `src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/OrientingSinkTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the Orientation entry of Contracts.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `OrientingSinkTests::Writes_rows_upright` (unit, theory over EXIF 1-8 and formats `Rgba32`, `Gray8`, `Rgb48`): a 3×2 stored image whose pixel (x, y) carries the value `10y + x` in every channel, written through `OrientingSink` in two `WriteRows` calls of one row each; asserts the target buffer (3×2 for 1-4, 2×3 for 5-8) equals the buffer `SurfaceIngest`'s existing orientation path produces for the same stored image (the oracle is today's `SurfaceIngest` result, captured in the test before the move as a literal table of 8 expected 6-value arrays), and `target.Orientation` is 1; fails today because `OrientingSink` does not exist.
- `OrientingSinkTests::Values_outside_one_to_eight_are_identity` (unit, theory 0, 9, -1): asserts the target equals the stored image.
- `OrientingSinkTests::Refuses_a_mismatched_header` (unit): a 3×2 header with orientation 6 into a 3×2 target throws `ArgumentException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~OrientingSinkTests"`
Expected: FAIL (type not found)

- [ ] **Step 3: Implement**

1. Move `OrientationTransform` verbatim into `ExifOrientationTransform.For` (codec module root, internal); `SurfaceIngest` and `TileRasterSink` call it; no behaviour change (the existing ingest and tile tests stay green).
2. `OrientingSink` scatters each incoming row with the exact integer permutation (transpose, then flip X, then flip Y, the order `SurfaceIngest` applies), for every plane-interleaved `PixelFormat` the codec module delivers (bytes per pixel from the format), honouring `stride`; `Begin` checks the oriented header size against the target.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~OrientingSinkTests|FullyQualifiedName~Ingest"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Formats/Ingest tests/Darkraise.Tests/Imaging/Codecs/OrientingSinkTests.cs && git commit -m "feat(codecs): share the orientation transform"`

### Task 3: Serving request, validation and plan

**Files:**
- Create: `src/Darkraise/Imaging/Serving/ImageServer.cs` (entry point; validation and planning only in this task, then `throw new NotImplementedException()` replaced by Task 5)
- Create: `src/Darkraise/Imaging/Serving/ServeRequest.cs`
- Create: `src/Darkraise/Imaging/Serving/ServeOutput.cs`
- Create: `src/Darkraise/Imaging/Serving/ResizeMode.cs`
- Create: `src/Darkraise/Imaging/Serving/ServeResult.cs`
- Create: `src/Darkraise/Imaging/Serving/ServedImage.cs` (one public type each)
- Create: `src/Darkraise/Imaging/Serving/ServeValidation.cs`
- Create: `src/Darkraise/Imaging/Serving/ServePlanner.cs`
- Create: `src/Darkraise/Imaging/Serving/ServingFormatLimits.cs`
- Create: `src/Darkraise/Imaging/Serving/.editorconfig` (CS1591 error)
- Test: `tests/Darkraise.Tests/Imaging/Serving/ServePlannerTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Serving/ServeValidationTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the public API of spec §2 and the Plan and Validation entries of Contracts.

**Items:** 1

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ServeValidationTests::Refuses_invalid_requests` (unit, theory, A17): each of no output, 17 outputs, `Size` 0×10, `MemoryBudget` 1,048,575, `Animate` to `jpeg`, `Animate` to `ico`, `Animate` to `png` with `PngEncoderOptions { ColorType = … }`, format id `nope`, a `JpegEncoderOptions` on a `webp` output, an `Encoder` with `Metadata` set, a `Profile` of class CMYK, throws `ArgumentException` with `ParamName` `request`, and the source (`IByteSource` that throws on any read) is never read; fails today because `ImageServer` does not exist.
- `ServePlannerTests::Fit_cover_exact_sizes` (unit, theory, A4): (source 4000×3000, box 1024×1024) → Fit 1024×768, Cover 1024×1024 region 3000×3000 at (500, 0); (400×300, 1024×1024, no upscale) → Fit 400×300, Cover 400×300 with no crop (spec §3: each side where the source is smaller than the box keeps the source's extent; the region is then the centred crop of the source with the output's aspect ratio); (2000×300, 1024×1024, no upscale) → Cover 1024×300 from the centred 1024×300 region; with `AllowUpscale` Fit 1024×768; Exact 50×70 → 50×70; (1000×10, Cover 1×1000, `AllowUpscale`) → 1×1000 with region width ≥ 1; orientation 6 swaps the oriented size before planning.
- `ServePlannerTests::Target_size_covers_every_output` (unit): a 8000×6000 JPEG `ImageInfo` and outputs Fit 256, 512, 1024 → `TargetSize` 1024×768 (spec §3 step 5 formula); with a Cover 1024×1024 output → `TargetSize` 1366×1024.
- `ServePlannerTests::Refuses_a_side_above_the_format_maximum` (unit, A36): a 20000×100 source, Fit `webp` 20000×20000 with `AllowUpscale` throws `ImageLimitExceededException` whose message names `webp` and 16,383.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving.Serve"`
Expected: FAIL (types not found)

- [ ] **Step 3: Implement**

1. The public records exactly as spec §2, documented; `ServeRequest.Outputs` checked by validation, not by the record.
2. `ServeValidation` covers every case of spec §2's validation sentence; `Profile` accepted when its colour space is RGB or gray and its class is display or input; `CodecRegistry.Find(formatId, Encode)` decides "no encoding codec".
3. `ServePlanner` implements spec §3 steps 3 and 5 (Fit rounding to nearest with each side ≥ 1; Cover's no-upscale rule; `TargetSize` per axis `ceil(target × stored / region)`), and `CoverRegion` the step 6 formula; `ServingFormatLimits` as Contracts.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving.Serve"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): add the request and the plan step"`

### Task 4: Budget, decoder share and capped stream

**Files:**
- Create: `src/Darkraise/Imaging/Serving/ServeBudget.cs`
- Create: `src/Darkraise/Imaging/Serving/ServingDecoderTable.cs`
- Create: `src/Darkraise/Imaging/Serving/ServingEncoderTable.cs`
- Create: `src/Darkraise/Imaging/Serving/CappedBufferStream.cs`
- Modify: `src/Darkraise/Imaging/Serving/ImageServer.cs` (Identify with lowered `MaxMetadataBytes`, the reservation before any decode)
- Modify: `tests/Darkraise.Imaging.MemoryProbe/Program.cs` (the `serve` verb)
- Test: `tests/Darkraise.Tests/Imaging/Serving/ServeBudgetTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Serving/CappedBufferStreamTests.cs`

**Interfaces:**
- Consumes: Plan (Task 3); the measured decoder table (Task 1).
- Produces: the Budget and Capped stream entries of Contracts.

**Items:** 1, 3

**Depends on:** Task 1, Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `ServeBudgetTests::Reservation_counts_every_term` (unit): for a 4000×3000 JPEG `ImageInfo`, source length 3,000,000 and outputs WebP 256 and WebP 1024 Fit, `Reserve` returns `Total` equal to the sum the test computes from spec §4's bullets (target buffers at their allocated lengths, conversion copies, `ResamplingSink.MemoryBound`, the colour bands, the encoder rows from `ServingEncoderTable`, metadata blocks counted per holder, the source length once, `ServingFixedBytes`, JPEG's allowance) and `DecoderShare = MemoryBudget − Total`.
- `ServeBudgetTests::Refuses_before_decoding` (unit, A7): with `MemoryBudget` 1,048,576 and a 4096-pixel WebP output, `ImageServer.Serve` over a source whose `IByteSource` counts reads throws `ImageLimitExceededException` whose message contains `memory budget of 1048576 bytes` and the reservation, and the counting codec's `Decode` was never called (a test codec registered at `CodecPriority.Default + 1` records calls).
- `ServeBudgetTests::Decoder_refusal_names_the_share` (unit, A33): a test codec whose `Decode` throws `ImageLimitExceededException` when `request.Limits.MaxDecompressedBytes` is below its need; `Serve` rethrows `ImageLimitExceededException` whose message contains `share`, the budget and the reservation, and the decode saw `MaxDecompressedBytes == DecoderShare / Divisor`.
- `ServeBudgetTests::Identify_runs_under_the_lowered_metadata_limit` (unit): the test codec's `Identify` records `limits.MaxMetadataBytes == min(Limits.MaxMetadataBytes, MemoryBudget)`.
- `CappedBufferStreamTests::Write_past_cap_throws` (unit): cap 100,000; writing 100,000 bytes succeeds, one more byte throws `ImageLimitExceededException` naming the output; `Charge(50,000)` after 60,000 written throws at the charge; `Release` lowers it; growth reports `AllocationHook.Requested` in 65,536-byte chunks only.
- `CappedBufferStreamTests::Seek_and_patch` (unit): write 10 bytes, seek to 4, overwrite 2, `CopyTo` a `MemoryStream` gives the patched bytes.
- `ServeBudgetTests::Decoder_table_matches_measurements` (unit): for every format id of `serving-memory.json`'s `decoders`, `ServingDecoderTable.For(id)` equals the JSON row (fixed bytes, row multiple, divisor), and the table has no row the JSON lacks.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ServeBudgetTests|FullyQualifiedName~CappedBufferStreamTests"`
Expected: FAIL (types not found)

- [ ] **Step 3: Implement**

1. `ServeBudget.Reserve` sums spec §4's bullets (counts at allocated length: pooled buffers at the next power of two; exact buffers through `PixelBuffer.Wrap` over `CodecBuffers.Allocate`); add an internal static `ResamplingSink.MemoryBound(SizeI source, SizeI target, PixelFormat, ResampleOptions)` and an internal `ColorConvertingSink.MemoryBound(PixelFormat, int width)` computed from their own allocations (each pinned by a test that compares it with `AllocationHook` reports of one run).
2. `ServingDecoderTable` holds the rows of `serving-memory.json` (format id → allowance and divisor), and `ServeBudgetTests::Decoder_table_matches_measurements` asserts every row equals the JSON's; `ServingEncoderTable` starts with conservative rows per format and option class (WebP lossless 4.5 encoded, lossy by quality band, JPEG by quality band and subsampling, PNG 4.5, GIF 1.5, AVIF placeholder 4.0 working 40.0 until Task 32 measures it; Task 11 pins every row by measurement and may only lower or confirm them).
3. `ImageServer` after planning: `Identify` with `MaxMetadataBytes` lowered, `Reserve`, refuse, then the decoder's limits `with { MaxDecompressedBytes = share / divisor }`; a codec's `ImageLimitExceededException` raised while the lowered limit applied is rethrown with the share message (the caller's own header caps keep their original message: compare against `request.Limits` first).
4. `CappedBufferStream` per Contracts; the probe's `serve` verb runs `ImageServer.Serve` from a JSON request (`{outputs: [{format, size, mode, animate}], budget}`) into `Stream.Null` destinations.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ServeBudgetTests|FullyQualifiedName~CappedBufferStreamTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging tests/Darkraise.Tests/Imaging/Serving tests/Darkraise.Imaging.MemoryProbe && git commit -m "feat(serving): reserve the budget before decoding"`

### Task 5: Fan-out decode and output chains

**Files:**
- Create: `src/Darkraise/Imaging/Serving/FanOutSink.cs`
- Create: `src/Darkraise/Imaging/Serving/OutputChain.cs`
- Modify: `src/Darkraise/Imaging/Serving/ImageServer.cs` (decode once through the fan-out; still outputs return their target buffers)
- Test: `tests/Darkraise.Tests/Imaging/Serving/FanOutTests.cs`

**Interfaces:**
- Consumes: Orientation (Task 2), Plan (Task 3), Budget (Task 4).
- Produces: the Fan-out entry of Contracts.

**Items:** 1

**Depends on:** Task 2, Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `FanOutTests::One_decode_feeds_every_output` (unit, A1): a counting wrapper codec around `JpegCodec`; three Fit outputs 256, 512, 1024 of a 2048×1536 JPEG; asserts `Decode` was called once and each chain's buffer is 256×192, 512×384, 1024×768.
- `FanOutTests::Chain_equals_the_composition` (unit, theory: Fit, Cover with `AllowUpscale`, Exact; orientations 1, 6, 8; `LinearLight` false and true): the chain's buffer equals, byte for byte, `Resampler.Resize` of the whole decoded buffer (Cover's region by `ServePlanner.CoverRegion`) then `ColorTransform` to sRGB then the orientation applied with `ExifOrientationTransform`, each on whole buffers.
- `FanOutTests::Scaled_decode_is_used` (unit, A5): a 4096×4096 JPEG to a 400×400 Fit; the header the fan-out receives is 512×512 and `ServeResult.DecodedSize` is 512×512.
- `FanOutTests::Gray_stays_gray` (unit, A16 part): a gray JPEG with no ICC, default `Profile`; the chain's buffer format is `Gray8` and no colour sink is built; a gray JPEG with an RGB `Profile` set follows the RGB path (buffer `Rgb24`).
- `FanOutTests::Cmyk_reports_linear_light_off` (unit, A34 part): a CMYK JPEG with `LinearLight` → `OutputChain.LinearLightApplied` false.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~FanOutTests"`
Expected: FAIL (types not found)

- [ ] **Step 3: Implement**

1. `FanOutSink.Begin` reads the decoded size, computes each output's stored region (Cover) and builds its chain; `WriteRows` forwards the same span to every chain in order. Target buffers come from `PixelBuffer.Wrap` over `CodecBuffers.Allocate` at the oriented target size.
2. `OutputChain`: `ResamplingSink(inner, preOrientationTarget, new ResampleOptions { Filter, LinearLight (gray and RGB only), SourceRegion })` → `ColorConvertingSink(inner, Profile ?? ColorProfile.SRgb, …, token)` (skipped for the gray-no-profile case) → `OrientingSink`; the source profile parsed once per serve from the header's ICC (a failed parse recorded as `IgnoredProfileReason`, sRGB assumed).
3. `ImageServer` builds the `DecodeRequest { TargetSize, Limits }` from the plan and budget and calls `codecs.Decode` once.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~FanOutTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): decode once into one chain per output"`

### Task 6: Still encode and write steps

**Files:**
- Create: `src/Darkraise/Imaging/Serving/OutputEncoder.cs` (encode format choice, flattening, metadata, encoder options)
- Modify: `src/Darkraise/Imaging/Serving/ImageServer.cs` (encode each still output into its `CappedBufferStream`, then the write step; build `ServeResult`)
- Test: `tests/Darkraise.Tests/Imaging/Serving/StillServeTests.cs`

**Interfaces:**
- Consumes: Fan-out (Task 5), Capped stream (Task 4).
- Produces: `OutputEncoder.ChooseFormat(IImageCodec codec, PixelFormat working, string formatId)` → `PixelFormat`, `OutputEncoder.Metadata(ImageMetadata source, MetadataScope scope, string formatId)` → `(ImageMetadata Kept, IReadOnlyList<MetadataWarning> Warnings)`, `OutputEncoder.Options(ServeOutput output, ImageMetadata kept, int? loopCount)` → `EncoderOptions`, used by Task 9.

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `StillServeTests::Three_tiers_from_one_jpeg` (integration, A1): `Serve` of a 2048×1536 JPEG to WebP 256, 512, 1024 Fit writes three streams that `WebPCodec` identifies as 256×192, 512×384, 1024×768, and `ServedImage.BytesWritten` equals each stream's length.
- `StillServeTests::Alpha_flattened_for_jpeg_kept_for_webp_png` (integration, A16): an RGBA PNG with a half-transparent red pixel and `Background` (0, 0, 255, 255): the JPEG output decodes to a purple-ish pixel equal to `ChooseFormat` + flatten composition applied by hand then `JpegCodec` encode/decode; WebP lossless and PNG outputs keep alpha 128.
- `StillServeTests::Metadata_stripped_by_default` (integration, A15): a JPEG with EXIF (GPS, orientation 6) and XMP; default `Metadata` → `MetadataReader.Read` of the output finds no EXIF, XMP or IPTC; `MetadataScope.All` → EXIF orientation 1 and `tiff:Orientation` 1; a source whose EXIF block `ExifOrientation.Stamp` cannot rewrite (truncated IFD0) → no EXIF and one metadata warning; IPTC kept to WebP → dropped with a warning.
- `StillServeTests::Profile_handling` (integration, A14): a Display P3 JPEG, default `Profile` → pixels equal `ColorTransform` P3→sRGB and no ICC in the output; `Profile = ColorProfile.DisplayP3` → the output's ICC bytes equal the profile's.
- `StillServeTests::Nothing_written_on_failure` (integration, A11 part): the second of two outputs targets a test codec whose encode throws; neither destination stream has a byte, and the exception is `CodecFaultException` naming that codec's format id.
- `StillServeTests::Result_reports` (integration, A34): `ServedImage` carries size, format id, frame count 1, `ColorOutcome`, `IgnoredProfileReason` (a JPEG with a corrupt ICC gives a non-null reason), `LinearLightApplied`, metadata warnings; `ServeResult.Source.Warnings` are the decode's.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~StillServeTests"`
Expected: FAIL (`Serve` not implemented)

- [ ] **Step 3: Implement**

1. `ChooseFormat`: the first of `codec.EncodeFormats` with the working format's colour model and sample type, else the first with its colour model, else the first listed (spec §3 step 7); alpha flattened over `Background` (its own alpha ignored) before conversion when `ServingFormatLimits.CarriesAlpha` is false; the conversion through `PixelConverter`.
2. `Metadata`: `MetadataFilter.Apply(source, scope)`, then `ExifOrientation.Stamp(exif, 1)` (null result → drop with warning) and XMP `tiff:Orientation` set to 1 through `XmpPacket` (unparseable → drop with warning), then drop blocks the format's `MetadataSupport` cannot hold with a warning; ICC from `Profile` only.
3. `Options`: the caller's `Encoder` (or the format's default options record) `with { Metadata = kept }`.
4. Encode each still output through `codecs.Encode` into its `CappedBufferStream`; after all outputs, copy each to its destination in order (step 8); dispose every buffer in `finally`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): encode stills and write outputs"`

### Task 7: WebP and GIF push encoders

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/IPushEncodingCodec.cs`
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPPushSession.cs`
- Create: `src/Darkraise/Imaging/Codecs/Gif/GifPushSession.cs`
- Modify: `src/Darkraise/Imaging/Codecs/WebP/WebPCodec.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Gif/GifCodec.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Gif/GifEncoder.cs` (the pull paths call the push sessions in a loop, so both share one code path)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/PushEncodeTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: the Push encoders entry of Contracts for WebP and GIF.

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `PushEncodeTests::Push_equals_pull_bytes` (unit, theory over WebP lossy, WebP lossless, GIF `Local`; sequences of 2, 3 and 7 seeded frames of 64×48 with differing delays and loop count 3, A35): the SHA-256 of `BeginPush` + `Add` per frame + `Finish` equals a literal hash per row captured from `codecs.Encode` before this task changes the encoders (step 3.0), and `codecs.Encode` after the change gives the same hash; fails today because `IPushEncodingCodec` does not exist.
- `PushEncodeTests::Webp_reports_retained_bytes` (unit): after each `Add` the returned value is the sum of the encoded frame sizes held (strictly increasing, nothing written to the output until `Finish`); GIF returns at most one frame's encoded bytes (its lookahead) and has written the earlier frames.
- `PushEncodeTests::Gif_global_is_not_pushable` (unit): `BeginPush` with `GifPaletteMode.Global` throws `NotSupportedException`.
- The existing conformance theories of `webp-encode` and `gif-encode` stay green (they now run through the shared path).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PushEncodeTests"`
Expected: FAIL (types not found)

- [ ] **Step 3: Implement**

0. Before touching the encoders, run the theory's frame sequences through today's `codecs.Encode` and write each SHA-256 into the test as a literal.
1. `IPushEncodingCodec` and `IPushEncodeSession` per Contracts.
2. WebP: the session wraps `WebPAnimEncoder` (`Add` per frame, `AddEnd` + `Assemble` + `WebPMuxWriter.WriteAnimation` at `Finish`); `Add` returns the encoder's held bytes; `Finish` writes and drops each frame's bytes as it goes. The pull `Encode` of an animation becomes a loop over the session.
3. GIF `Local`: the session holds one frame of lookahead as `GifEncoder` does now and writes each completed frame; the pull path loops over it; `Global` keeps its pull path and is refused by `BeginPush`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~PushEncodeTests|FullyQualifiedName~WebP|FullyQualifiedName~Gif"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs tests/Darkraise.Tests/Imaging/Codecs/PushEncodeTests.cs && git commit -m "feat(codecs): push frames into WebP and GIF"`

### Task 8: PNG push encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Png/PngPushSession.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngCodec.cs` (implements `IPushEncodingCodec`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/PushEncodeTests.cs` (extend)

**Interfaces:**
- Consumes: Push encoders (Task 7).
- Produces: the PNG push session.

**Items:** 1

**Depends on:** Task 7

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `PushEncodeTests::Png_push_decodes_to_the_same_frames` (unit, theory over 2, 3 and 7 frames of `Rgba32`, `Rgb24` and `Gray8`, A35): the pushed file decodes (through `PngCodec.DecodeFrames`) to the same frames, delays (as the encoder writes them) and loop count as `codecs.Encode`'s file; the `acTL` frame count is the number added; each later frame's `fcTL` region equals `PngFrameBuffer.Changed(previous, current)`; fails today because `PngCodec` has no push session.
- `PushEncodeTests::Png_push_needs_a_seekable_output` (unit): a non-seekable stream throws `ArgumentException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PushEncodeTests"`
Expected: FAIL (the PNG rows)

- [ ] **Step 3: Implement**

The session writes `PngImageWriter.OwnForm` of the first frame's format (no reduction across frames), an `acTL` with frame count 0 whose position it records, keeps a copy of the previous frame (Serving reserves it, Task 9) to crop each later frame to its changed region exactly as `PngCodec.Encode` does, writes frames as they arrive (returns 0 retained), and patches the `acTL` count and its CRC at `Finish`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~PushEncodeTests|FullyQualifiedName~Png"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Png tests/Darkraise.Tests/Imaging/Codecs/PushEncodeTests.cs && git commit -m "feat(png): push frames into APNG"`

### Task 9: Animated serving

**Files:**
- Create: `src/Darkraise/Imaging/Serving/FanOutFrameSink.cs`
- Create: `src/Darkraise/Imaging/Serving/AnimatedOutput.cs`
- Modify: `src/Darkraise/Imaging/Serving/ImageServer.cs`
- Modify: `src/Darkraise/Imaging/Serving/ServeBudget.cs` (frame buffers: one per push output, two for PNG, `min(FrameCount ?? MaxOutputFrames, MaxOutputFrames)` for buffered outputs)
- Test: `tests/Darkraise.Tests/Imaging/Serving/AnimatedServeTests.cs`

**Interfaces:**
- Consumes: Fan-out (Task 5), `OutputEncoder` (Task 6), Push encoders (Tasks 7-8).
- Produces: `AnimatedOutput` (push or buffered), used by Task 34's AVIF session through the same interface.

**Items:** 1

**Depends on:** Task 6, Task 8

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `AnimatedServeTests::Keeps_delays_and_loops` (integration, theory: source animated GIF, APNG, animated WebP × output WebP, PNG, GIF; A12): `Animate` outputs decode to the source's frame count, delays to the output format's precision (WebP ms, GIF cs, PNG as its encoder writes) and the source's loop count; with `Encoder` a non-null options record the loop count is still the source's; `LoopCount = 5` overrides it; a still output of the same call equals frame 0's still serve.
- `AnimatedServeTests::Max_output_frames` (integration): `MaxOutputFrames` 2 on a 10-frame GIF writes 2 frames and `DroppedFrames` 8; a source whose `FrameCount` is null gives `DroppedFrames` null.
- `AnimatedServeTests::One_kept_frame_is_a_still` (integration): a one-frame APNG and `MaxOutputFrames` 1 on a GIF each give an output byte-equal to `codecs.Encode` of that single frame.
- `AnimatedServeTests::Clamps_out_of_range_values` (integration, A36): an APNG with loop count 70,000 to WebP → 65,535; a frame delay of 700 s to GIF → 65,535 cs.
- `AnimatedServeTests::Retained_bytes_hit_the_cap` (integration, A13 part): an animated WebP output whose encoder table row is lowered through an internal test seam to 0.01 bytes per pixel throws `ImageLimitExceededException` naming the output after the frame that passes the cap, before `Finish`.
- `AnimatedServeTests::Largest_case_fits_and_the_big_one_is_refused` (integration, A12): the largest full-canvas case of `serving-memory.json` (`largestAnimated`) passes under the default budget (through the probe's `serve` verb: `outcome` ok and `peak ≤ budget`); a 300-frame animated WebP of full 1024×576 frames throws `ImageLimitExceededException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AnimatedServeTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `FanOutFrameSink.BeginFrame(index, delay)` returns null after `MaxOutputFrames`; otherwise begins each chain again (weight tables and colour transform reused) and returns a `FanOutSink` for the frame.
2. `AnimatedOutput`: at frame 1's begin, `BeginPush` (if the codec is `IPushEncodingCodec` and, for GIF, `Local`) and add frame 0 from the target buffer before frame 1 is written into it; after each `Add`, `CappedBufferStream.Charge` the retained delta; at the end, `Finish` (release as written) or, with one kept frame, `codecs.Encode` the still. A non-push codec or GIF `Global` buffers frames (reserved) and encodes after the decode.
3. Options `with` loop count (`ServeOutput.LoopCount ?? source's`, clamped) and per-frame delays clamped to the format's range (WebP 16,777,215 ms, GIF 65,535 cs); push faults wrapped as `CodecFaultException` with the format id.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Imaging.Tests.Serving"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): serve animations frame by frame"`

### Task 10: Cancellation, errors and large sources

**Files:**
- Modify: `src/Darkraise/Imaging/Serving/ImageServer.cs`
- Modify: `src/Darkraise/Imaging/Serving/FanOutSink.cs`
- Modify: `src/Darkraise/Imaging/Serving/AnimatedOutput.cs` (token checks between steps and per call; exception flow)
- Test: `tests/Darkraise.Tests/Imaging/Serving/ServeRobustnessTests.cs`

**Interfaces:**
- Consumes: everything Serving so far.
- Produces: nothing new.

**Items:** 1, 3

**Depends on:** Task 9

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

- `ServeRobustnessTests::Cancel_within_one_row` (unit, theory: cancel at decode row 100, at resize output row 50, at encode row 30 for JPEG, WebP lossy, PNG outputs, A10 CI part): a token cancelled by a wrapping sink or test encoder hook at that row; `Serve` throws `OperationCanceledException` after at most one further row of that step (rows counted by the hooks), every buffer from `CodecBuffers.Allocate` is disposed (a tracking `AllocationHook.Requested` paired with `PixelBuffer` disposals) and no destination has a byte.
- `ServeRobustnessTests::Cancel_within_100ms` (`Category=Timing`, A10 timing part): 2048-pixel outputs in JPEG, WebP, PNG, GIF; cancel after 200 ms; the throw arrives within 100 ms.
- `ServeRobustnessTests::Malformed_sources_throw_file_format_exceptions` (unit, theory over a truncated JPEG, a PNG with a bad CRC, a WebP with a bad chunk size, A11): only a `FileFormatException` subclass escapes, and no destination has a byte.
- `ServeRobustnessTests::Own_sink_faults_are_not_wrapped` (unit, A33): an `OutputChain` forced to throw `InvalidOperationException("x")` during `WriteRows` (internal test seam) surfaces as that exception, not `CodecFaultException`.
- `ServeRobustnessTests::Unsupported_sources` (unit, A18): an AVIF file and a TIFF file on `CodecRegistry.CreateDefault()` throw `CodecUnavailableException`; 64 random bytes throw `UnsupportedFormatException`.
- `ServeRobustnessTests::Bombs_refused_by_header` (unit, A6): the 54-byte BMP declaring 60000×40000, and PNG, GIF and WebP headers declaring the same, throw `ImageLimitExceededException` within 1 s and `AllocationHook.Requested` sees no request above 1 MiB.
- `ServeRobustnessTests::Large_jpeg_has_no_huge_allocation` (unit, A9): three outputs (256, 1024, 2048 Fit WebP) of an 8000×6000 baseline JPEG under the default budget succeed, and no `AllocationHook` request, pool rental (`LiveBytesMeter` in-process) or allocation tick is 48,000,000 bytes or more.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ServeRobustnessTests"`
Expected: FAIL (the cancellation and fault-flow rows)

- [ ] **Step 3: Implement**

1. Token checks: between steps, at every `FanOutSink.WriteRows` call, at each frame, and passed to `ResamplingSink`, the internal `ColorConvertingSink` overload, `codecs.Encode` and each push session.
2. Serving's sinks record their own exception in a field and return; after the codec returns or throws, a recorded Serving exception is rethrown with `ExceptionDispatchInfo` in place of the codec's wrapper.
3. `finally` disposes every target buffer, frame buffer and capped stream on every path.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ServeRobustnessTests"` and `tools/test.sh --project core "FullyQualifiedName~ServeRobustnessTests.Cancel_within_100ms"` (the Timing row, on the dev host)
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): cancel promptly and keep errors typed"`

### Task 11: Encoder table measurement

**Files:**
- Modify: `src/Darkraise/Imaging/Serving/ServingEncoderTable.cs` (measured rows)
- Test: `tests/Darkraise.Tests/Imaging/Serving/EncoderTableTests.cs`

**Interfaces:**
- Consumes: Budget (Task 4), Push encoders (Tasks 7-8).
- Produces: the measured encoder rows; Task 32 adds AVIF's.

**Items:** 1, 3

**Depends on:** Task 9

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `EncoderTableTests::Rows_cover_their_measurements` (integration, theory over every row of `ServingEncoderTable` except AVIF: WebP lossless, WebP lossy quality bands 0-49, 50-89, 90-100, JPEG quality bands × subsampling 4:2:0/4:4:4, PNG, GIF; A13): for each row, at that row's options, on a 512×512 photograph, a 512×512 uniform-noise image and, for WebP, PNG and GIF, a 10-frame 256×256 noise animation, the working bytes (peak of `AllocationHook` and pool rentals during the encode, `LiveBytesMeter` in-process) ÷ target pixels and the encoded bytes ÷ (target pixels × frames) are at most the row's entries; fails today because the conservative rows of Task 4 are above or below the measures (the test also fails when a row is more than 2× its noise measure, so the table stays tight).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests"`
Expected: FAIL (rows not measured)

- [ ] **Step 3: Implement**

Run the measurements once with a scratch print of each value, set each row to the measured noise value rounded up to the next 0.25 byte per pixel, and record the measurement command and date in a comment above the table (the why: the rows are pinned by `EncoderTableTests`).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~EncoderTableTests|FullyQualifiedName~ServeBudgetTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Serving tests/Darkraise.Tests/Imaging/Serving && git commit -m "feat(serving): pin the encoder table by measurement"`

### Task 12: Serving corpus and composition reference

**Files:**
- Create: `tools/conformance/serving_generate.py` (sources and `cases.json`; `generate.py serving` dispatches to it)
- Create: `tests/assets/verification/conformance/serving/cases.json` (with `source.json`, `sources/` and `references/` beside it)
- Modify: `tools/conformance/generate.py`
- Modify: `tests/assets/verification/register.json` (asset `conformance.serving`)
- Modify: `tests/assets/verification/conformance/README.md`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/ServingConformanceTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Serving/ServingMemoryTests.cs`

**Interfaces:**
- Consumes: the whole Serving pipeline (Tasks 3-11); Memory probe (Task 1).
- Produces: the `conformance.serving` asset; its sources seed the `serving` fuzz target (Task 13) and the benchmark row (Task 39).

**Items:** 4

**Depends on:** Task 11

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ServingConformanceTests::Serve_equals_composition` (`Category=Conformance`, theory over every case of `cases.json`, A2, A3, A5): each output's bytes equal the committed `references/<case>-<output>.<ext>`, and the reference equals the composition computed in the test (spec §8's order: decode at the same scale, `Resampler.Resize` in stored orientation with Cover's region, `ColorTransform`, the orientation by `ExifOrientationTransform`, the same encoder and options; animated cases: the push path fed whole composed frames).
- `ServingConformanceTests::Upright_corners` (theory over the eight orientation cases of JPEG, PNG with eXIf and WebP with EXIF, A3): the output's four corner pixels equal the upright source's within the encoder's tolerance from `cases.json` and its aspect ratio is the oriented one.
- `ServingMemoryTests::Peak_within_budget` (integration, theory over every case, A8): the smallest budget that does not refuse the case (found by halving from 256 MiB, then refining to 1 MiB) through the probe's `serve` verb gives `outcome` ok and `peak ≤ budget`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ServingConformanceTests|FullyQualifiedName~ServingMemoryTests"`
Expected: FAIL (corpus missing)

- [ ] **Step 3: Implement**

1. `serving_generate.py` writes sources (spec §8's list: JPEG baseline, progressive, CMYK with and without ICC, gray JPEG and PNG, PNG and APNG, animated GIF, WebP lossy, lossless and animated, BMP, TGA, PNM, QOI, ICO, all eight orientations, a Display P3 photo, the `largestAnimated` case of `serving-memory.json`) from existing corpora sources and fixed seeds, and `cases.json` naming outputs (formats, sizes, modes, `Animate`, `Metadata`, `Profile`) with per-case corner tolerances; references are written by `ServingConformanceTests` itself when the environment variable `DARKRAISE_WRITE_SERVING_REFERENCES=1` is set (run once with `DARKRAISE_WRITE_SERVING_REFERENCES=1 tools/test.sh --project core "FullyQualifiedName~ServingConformanceTests"`; the Serving and composition bytes must agree before a reference is written), at most 48 MiB total, LFS, gate `commit`.
2. Register the asset; document the corpus in the conformance README (how to regenerate).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ServingConformanceTests|FullyQualifiedName~ServingMemoryTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add tools/conformance tests/assets/verification tests/Darkraise.Tests/Imaging && git commit -m "test(serving): add the serving conformance corpus"`

### Task 13: The serving fuzz target

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/ServingTarget.cs`
- Create: `tests/assets/verification/fuzz/serving/serving.dict`
- Create: `tests/assets/verification/fuzz/serving/campaigns.jsonl` (empty; seeds under `seeds/`)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs` (its `AllIds` list)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/ServingTargetTests.cs`

**Interfaces:**
- Consumes: Serving (Tasks 3-12).
- Produces: fuzz target `serving` (Contracts).

**Items:** 3

**Depends on:** Task 12

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `ServingTargetTests::Registered_with_its_store` (unit): `FuzzTargets.Find("serving")` is not null, its `SourcePaths` contain `src/Darkraise/Imaging/Serving`, and the id list pinned by `PngDecodeTargetTests.Registry_lists_every_target` and `fuzz-harness.acceptance.cs` gains `serving` in order; fails today because the target does not exist.
- `ServingTargetTests::Oracle_passes_seeds_and_flags_faults` (unit): every seed runs to a pass verdict; a stub whose `Serve` throws `IndexOutOfRangeException` gives a failure verdict; a stub run reporting an allocation request of 17 MiB gives a failure verdict; a stub run of 11 s gives a timeout verdict.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ServingTargetTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

`ServingTarget` (as `MetadataReadTarget` is shaped): input bytes → `Serve` with three outputs (WebP 64 Fit, JPEG 32 Cover, GIF 48 Fit animated), `MemoryBudget` 16 MiB, `DecodeLimits` with 4096-pixel sides and 64 frames; oracle (spec §7): fail on any exception outside spec §3's list, a run over 10 s, or an `AllocationHook.Requested` value above 16 MiB. Seeds: one small file per decodable format from the serving corpus sources (at most 64 KiB each).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ServingTargetTests|FullyQualifiedName~Fuzz"` then a 2-minute local smoke: `TMPDIR=/var/tmp python3 tools/fuzz/run.py --target serving --minutes 2 --out /var/tmp/fuzz-serving-smoke`; no finding.
Expected: PASS

- [ ] **Step 5: Commit**

`git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification tests/Darkraise.Tests/Imaging/Fuzzing && git commit -m "test(fuzz): add the serving target"`

### Task 14: AVIF references

**Files:**
- Create: `tools/conformance/avif_tools.json` (libavif 1.4.2, and the libaom and dav1d releases its `ext/aom.cmd` and `ext/dav1d.cmd` name, each URL and SHA-256)
- Create: `tools/conformance/avif_build.py` (fetch, verify, build into the tool cache; `--check` exits 0 when built)
- Create: `tools/conformance/avif_reference.c`
- Test: `tools/tests/test_avif_tools.py`

**Interfaces:**
- Consumes: nothing.
- Produces: the `avif_reference` and `avif_build.py` half of the Round trip entry of Contracts; the built libaom sources Task 15's vector harness links.

**Items:** 2, 4

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_avif_tools.py::test_tools_pinned` (unit): `avif_tools.json` has entries `libavif` (version `1.4.2`), `libaom`, `dav1d`, each with an `https` URL and a 64-hex `sha256`, and `libaom`'s and `dav1d`'s versions equal the tags in libavif 1.4.2's `ext/aom.cmd` and `ext/dav1d.cmd` (read from the fetched tarball when present; skipped otherwise); fails today because the file does not exist.
- `…::test_reference_roundtrip_of_avifenc` (integration, skipped when `avif_build.py --check` exits nonzero): `avif_reference avifenc` on a 64×48 PNG at speed 9 quality 60 writes a file whose `avif_reference decode --decoder dav1d` and `--decoder aom` outputs are equal y4m files and whose `--psnr` JSON has the four keys.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 3600 python3 -m unittest tools.tests.test_avif_tools -v`
Expected: FAIL (`avif_tools.json` missing)

- [ ] **Step 3: Implement**

1. Pin the three releases (read libavif 1.4.2's `ext/*.cmd` for the libaom and dav1d tags); a release that cannot be pinned stops for the owner.
2. `avif_build.py` builds libaom (`-DCONFIG_AV1_DECODER=1 -DENABLE_TESTS=0`, static), dav1d (meson, static) and libavif (`AVIF_CODEC_AOM=SYSTEM`, `AVIF_CODEC_DAV1D=SYSTEM`) into `${XDG_CACHE_HOME:-~/.cache}/darkraise-tools/avif/<versions>`, then `avif_reference` against them; on a second call with the same versions it does nothing; later tasks' C harnesses are built by the same script.
3. `avif_reference.c`: `decode` (libavif with the chosen decoder, output y4m with the stream's depth, layout and range; alpha separately) and `avifenc` (libavif's API with libaom: one thread, `cpu-used` S, `tune=psnr`, palette, intra block copy and screen-content detection off, quality via libavif's quality fields; prints bytes and PSNR of Y, Cb and Cr against the y4m conversion of the source with the same matrix and range).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3600 python3 tools/conformance/avif_build.py && timeout 3600 python3 -m unittest tools.tests.test_avif_tools -v`
Expected: PASS (2 tests, no skip on the dev host)

- [ ] **Step 5: Commit**

`git add tools/conformance tools/tests && git commit -m "test(avif): pin and build the AV1 references"`

### Task 15: AV1 vector harness and encode host

**Files:**
- Create: `tools/conformance/av1_vectors.c`
- Create: `tools/conformance/av1_vectors.py`
- Create: `tools/conformance/avif-encode-host/avif-encode-host.csproj`
- Create: `tools/conformance/avif-encode-host/Program.cs` (prints `NotBuilt` per case until Task 19)
- Create: `tools/tests/test_avif_roundtrip.py`
- Create: `tools/tests/avif_roundtrip_cases.json` (empty list)
- Modify: `tools/conformance/avif_build.py` (builds `av1_vectors`)
- Test: `tools/tests/test_avif_tools.py` (extend)

**Interfaces:**
- Consumes: the built references (Task 14).
- Produces: the AV1 vectors entry and the host and round-trip half of the Round trip entry of Contracts.

**Items:** 2, 4

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `…::test_vectors_entenc` (integration, skipped when `avif_build.py --check` exits nonzero): `av1_vectors.py entenc --out <tmp>` writes `entenc.json` with `"kernel": "entenc"`, the pinned libaom version and at least 64 cases whose `out` is a hex string; `av1_vectors.py obu-header` likewise with at least 24 cases; fails today because `av1_vectors.py` does not exist.
- `…::test_vectors_speed_features` (integration, skipped likewise): `av1_vectors.py speed-features` writes a JSON whose cases for speeds 6 and 9 differ in at least one field.
- `…::test_roundtrip_runner_with_no_cases` (unit): `python3 -m unittest tools.tests.test_avif_roundtrip` with an empty case list exits 0, and the host project builds (`$CAP timeout 900 dotnet build tools/conformance/avif-encode-host -c Release -m:2 --disable-build-servers` exits 0).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 3600 python3 -m unittest tools.tests.test_avif_tools -v`
Expected: FAIL (the two new tests)

- [ ] **Step 3: Implement**

1. `av1_vectors.c`: one function per kernel name of Contracts, each calling libaom's own function on seeded inputs and printing `{"in", "out"}` JSON; this task implements `entenc` (symbol sequences with CDFs, adaptation on and off), `obu-header` (sequence header OBUs for the settings grid of Task 17) and, as the spike for the search kernels, `speed-features` (the all-intra speed-feature fields at speeds 6 and 9 read through an encoder initialised with `aom_codec_enc_init`); if `speed-features` cannot be built that way, add `av1_dump_hooks.patch` (header Assumptions) and build it through the patched library; later tasks add their kernels as new cases of the C dispatch and of `av1_vectors.py`.
2. The host (`net10.0`, references `Darkraise`, `InternalsVisibleTo` as `webp-encode-host` has it) and `test_avif_roundtrip.py` per Contracts.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3600 python3 tools/conformance/avif_build.py && timeout 3600 python3 -m unittest tools.tests.test_avif_tools tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add tools/conformance tools/tests && git commit -m "test(avif): add the AV1 vector harness"`

### Task 16: Range encoder and default CDFs

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Entropy/RangeEncoder.cs` (port of `aom_dsp/entenc.c`, `bitwriter.h`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Entropy/Cdf.cs` (symbol writing with adaptation, `aom_dsp/prob.h`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Entropy/DefaultCdfs.cs` (generated from `av1/common/entropymode.c`, `token_cdfs.h`, `entropymv.c` intra parts)
- Create: `tools/conformance/av1_cdf_tables.py` (the generator)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/Av1Vectors.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/RangeEncoderTests.cs`
- Create: `tests/assets/verification/av1-vectors/entenc.json`; Modify: `tests/assets/verification/register.json` (asset `verification.av1-vectors`)

**Interfaces:**
- Consumes: AV1 vectors (Task 15).
- Produces: `RangeEncoder` (`WriteSymbol(int symbol, ushort[] cdf, int count)`, `WriteBool(bool, int probability)`, `WriteLiteral(uint value, int bits)`, `byte[] Finish()`), `DefaultCdfs` (a `FrameContext` with every default table as a fresh copy per frame), used by every later AV1 task.

**Items:** 2

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `RangeEncoderTests::Matches_libaom_symbol_streams` (unit, theory over every case of `entenc.json`): writing the case's symbol list (symbol, CDF, count, adaptation flag) gives the case's output bytes exactly and the CDFs after adaptation equal the case's; fails today because `RangeEncoder` does not exist.
- `RangeEncoderTests::Default_cdfs_match_libaom` (unit): the SHA-256 of `DefaultCdfs` serialised in declaration order equals the value `av1_cdf_tables.py --digest` prints from the pinned libaom source (recorded in the test as a literal at generation).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~RangeEncoderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Port `od_ec_enc` (precarry buffer, `od_ec_encode_q15`, `od_ec_enc_done`) and `update_cdf` exactly, with the origin header; `Codecs/Avif/.editorconfig` (CS1591 error) and the folder created here.
2. `av1_cdf_tables.py` parses the pinned libaom headers' `AOM_CDF*` initialisers into a C# file of `static ReadOnlySpan<ushort>` tables plus a `FrameContext` class that copies them; record the digest.
3. `Av1Vectors.Load(kernel)` reads `verification/av1-vectors/<kernel>.json` through `VerificationAssets.Path`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~RangeEncoderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools/conformance tests/assets/verification tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "feat(avif): port the AV1 range encoder and CDFs"`

### Task 17: Bit writer, OBUs and the sequence header

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/BitWriter.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/ObuWriter.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/Av1SequenceHeader.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/Av1Levels.cs`
- Create: `tests/assets/verification/av1-vectors/obu-header.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/SequenceHeaderTests.cs`

**Interfaces:**
- Consumes: AV1 vectors (Task 15).
- Produces: `Av1SequenceHeader.Write`, `Av1SequenceHeader.ConfigRecord`, `Av1Levels.Select(SizeI, int frames, double frameRate)` → `seq_level_idx` (31 when none fits), `Av1Profiles.For(int bitDepth, Av1ChromaLayout)` → 0, 1 or 2 (spec §6.2); `ObuWriter.Write(int obuType, ReadOnlySpan<byte> payload)` with `obu_has_size_field` 1 and LEB128 sizes.

**Items:** 2

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `SequenceHeaderTests::Matches_libaom_headers` (unit, theory over every case of `obu-header.json`: still and sequence, 8/10/12 bit, each layout, full and limited range, three sizes including one above level 5.1): our sequence header OBU bytes equal libaom's (`av1_write_sequence_header_obu` with the same settings, reduced still header for stills).
- `SequenceHeaderTests::Profiles_and_levels` (unit, theory): (8, Y420) → 0, (10, Y444) → 1, (12, Y420) → 2, (8, Y422) → 2, (8, Mono) → 0; 1920×1080 still → level 8 (4.0); 8193×8193 → 31 when no level fits.
- `SequenceHeaderTests::Config_record` (unit): the `av1C` record's first four bytes encode marker 1, version 1, profile, level, tier 0, high_bitdepth, twelve_bit, monochrome, chroma subsampling x/y and sample position as AV1-ISOBMFF §2.3 lays them out, for the same theory.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~SequenceHeaderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port `write_sequence_header_obu`, `av1_write_obu_header`, `write_uleb_obu_size` and libaom's level table (`av1_level_defs`) with origin headers; the colour config writes `color_description_present_flag` 1 with the settings' primaries, transfer and matrix, `color_range`, and `chroma_sample_position` 0 (unknown) as libavif leaves it; add `av1_vectors.c` kernel `obu-header`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~SequenceHeaderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tests/assets/verification/av1-vectors tools/conformance tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "feat(avif): write AV1 sequence headers"`

### Task 18: AvifCodec, options and the still container

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/AvifCodec.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/AvifEncoderOptions.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/AvifMatrix.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Container/AvifBoxWriter.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Container/AvifStillWriter.cs`
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`CreateDefault` adds `AvifCodec`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifContainerTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifCodecTests.cs`

**Interfaces:**
- Consumes: `Av1SequenceHeader.ConfigRecord` (Task 17).
- Produces: the AVIF public API entry of Contracts; `AvifStillWriter.Write(Stream, AvifItem colour, AvifItem? alpha, byte[]? exif, byte[]? xmp, byte[]? icc, AvifColourBox nclx)` with `AvifItem(byte[] Av1Data, byte[] Av1C, SizeI Size, int Depth, int Channels)`; `AvifCodec.EncodeForTest` (returns a stub frame until Task 19).

**Items:** 2

**Depends on:** Task 17

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `AvifCodecTests::Registered_encode_only` (unit, A32): `CodecRegistry.CreateDefault().Find("avif", Encode)` is an `AvifCodec` whose capabilities are `Encode | MultiFrameEncode`; `Detect` of an avifenc-written file names no decoding codec and `Decode` throws `CodecUnavailableException`; `Sniff` is true for `ftyp` major `avif`, for major `mif1` with compatible `avif`, and for `avis`, false for `heic`.
- `AvifCodecTests::Option_validation` (unit): `Speed` 7, `Quality` 101, `BitDepth` 9, `AlphaQuality` −1 each throw `ArgumentException` (A28 range clause of spec §2).
- `AvifContainerTests::Still_box_layout` (unit): a still written from a stub `AvifItem` (8 bytes of payload, 64×48, depth 8, 3 channels) with alpha, EXIF, XMP and an ICC profile has, in order, `ftyp` (major `avif`, compatible `mif1`, `miaf` and `MA1B` for a profile 0 level ≤ 5.1 stream), `meta` with `hdlr` `pict`, `pitm` 1, `iloc` (version and field sizes as libavif 1.4.2 writes them), `iinf` with items `av01` colour, `av01` alpha, `Exif`, `mime` (`application/rdf+xml`), `iref` `auxl` and `cdsc`, `iprp` with `ispe`, `pixi`, `av1C`, `colr` `nclx` and `colr` `prof`, `auxC` `urn:mpeg:mpegB:cicp:systems:auxiliary:alpha`, `ipma`, then `mdat`; every `iloc` extent points at its payload; the box tree read back by `IsoBmffReader` and `HeifMeta` (test-side readers) matches.
- `AvifContainerTests::Matches_libavif_layout` (integration, skipped without the built references): for a file avifenc writes from a 64×48 PNG, the box types, order and the `iinf`/`iprp`/`ipma` structures of our still writer, fed avifenc's own av1C and payload bytes, equal avifenc's file byte for byte.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifCodecTests|FullyQualifiedName~AvifContainerTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The public types of spec §2 with XML docs; `EncodeFormats` from the codec module's gray, RGB and RGBA formats at 8 and 16 bits (confirm the names with `rg -n 'enum PixelFormat' -A40 src/Darkraise/Imaging/Pixels/PixelFormat.cs`); `Identify`/`Decode` throw `NotSupportedException` as other encode-only paths do; `SniffLength` 32.
2. `AvifBoxWriter` (size-prefixed boxes, full boxes, back-patched sizes) and `AvifStillWriter` following libavif 1.4.2's `avifEncoderFinish` order (origin header), item ids 1 colour, 2 alpha, then metadata; `colr` boxes per spec §6.3's fixed settings.
3. Confirm `rg -n '"avif"' src/Darkraise/Imaging/Codecs` found no other encoder (Assumptions).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifCodecTests|FullyQualifiedName~AvifContainerTests|FullyQualifiedName~CodecRegistry"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "feat(avif): add the codec and still container"`

### Task 19: Walking skeleton: a minimal key frame

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1Picture.cs` (`Av1Plane`, `Av1Picture`, `Av1ChromaLayout`, `Av1EncodeSettings`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/FrameHeaderWriter.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Coefficients/CoefficientWriter.cs` (port of `av1_write_coeffs_txb` and its context derivation, `encodetxb.c`, `txb_common.h`)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/AvifCodec.cs`
- Modify: `tools/conformance/avif-encode-host/Program.cs`
- Modify: `tools/tests/avif_roundtrip_cases.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/SkeletonFrameTests.cs`

**Interfaces:**
- Consumes: Range encoder (Task 16), sequence header (Task 17), still container (Task 18).
- Produces: the AV1 internals entry of Contracts (`Av1FrameEncoder.Encode`, `Av1EncodedFrame`, the types above); `CoefficientWriter.Write(RangeEncoder, FrameContext, TxSize, TxType, ReadOnlySpan<int> qcoeffs, int eob, ref EntropyContexts)`.

**Items:** 2

**Depends on:** Task 18

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_avif_roundtrip.py::test_roundtrip` gains cases `skeleton-gray-64x64`, `skeleton-420-64x48`, `skeleton-444-1x1`, `skeleton-420-65x33` (8-bit, `qindex` 128 fixed through an internal settings seam): both decoders' output equals the reconstruction; fails today because the host prints `NotBuilt`.
- `SkeletonFrameTests::Reconstruction_is_deterministic` (unit): two encodes of the same 64×48 picture give the same bytes and reconstruction; the reconstruction of a flat 128 picture is flat 128.
- `SkeletonFrameTests::Coefficient_writer_matches_libaom` (unit, theory over a new `av1_vectors` kernel `txb` with 64 seeded blocks of TX_8X8 DCT_DCT and their contexts): the written symbols' bytes equal libaom's.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v` and `tools/test.sh --project core "FullyQualifiedName~SkeletonFrameTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. A key frame with every 64×64 superblock coded as one `PARTITION_NONE` chain down to 8×8 blocks, `DC_PRED` luma and chroma, `TX_8X8` (4×4 for chroma of an 8×8 4:2:0 block) `DCT_DCT` through a straightforward port of libaom's 8-point and 4-point forward and inverse DCT (Task 22 replaces them with the full set), flat quantiser at the fixed `qindex` (`dc_qlookup`/`ac_qlookup` rows), no filters (`loop_filter_level` 0, CDEF off, restoration off), uncompressed frame header per spec §6.2 for stills (reduced still header) and sequences.
2. Reconstruction: dequantise, inverse transform, add prediction, clamp, as a decoder does; kept in `Av1EncodedFrame.Reconstruction`.
3. `AvifCodec.EncodeForTest` and the host write the file and the y4m reconstruction.
4. Every frame-sized buffer of the encoder (source planes, reconstruction, per-superblock-row coefficient and context buffers) is allocated through `CodecBuffers` or `AllocationHook.Allocate<T>` (spec §4), so Serving's measure and A9's checks see it; `SkeletonFrameTests::Reconstruction_is_deterministic` also asserts that a 256×256 encode reports at least 256×256×2×3 bytes to `AllocationHook.Requested`.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v` and `tools/test.sh --project core "FullyQualifiedName~SkeletonFrameTests"`
Expected: PASS (dav1d and libaom both decode each case to the reconstruction)

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests/Darkraise.Tests/Imaging/Codecs/Avif tests/assets/verification/av1-vectors && git commit -m "feat(avif): encode a minimal AV1 key frame"`

### Task 20: Colour input, layouts and depths

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/AvifColourInput.cs` (RGB → Y'CbCr per matrix and range, chroma downsampling by averaging at libavif's sample position, gray, 8/10/12-bit, alpha plane extraction)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/AvifCodec.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs` (layouts and high bit depth through the skeleton)
- Modify: `tools/tests/avif_roundtrip_cases.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/ColourInputTests.cs`

**Interfaces:**
- Consumes: the skeleton (Task 19).
- Produces: `AvifColourInput.ToPicture(PixelBuffer source, AvifEncoderOptions options)` → `(Av1Picture Colour, Av1Plane? Alpha, Av1EncodeSettings Settings)`.

**Items:** 2

**Depends on:** Task 19

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `ColourInputTests::Matches_libavif_rgb_to_yuv` (unit, theory over matrices BT.601, BT.709, BT.2020 NCL, identity × full and limited range × depths 8, 10, 12 × layouts 4:2:0, 4:2:2, 4:4:4, using a new `av1_vectors` kernel `rgb2yuv` that calls libavif's `avifImageRGBToYUV` on seeded 17×9 images): our planes equal libavif's exactly; fails today because `AvifColourInput` does not exist.
- `ColourInputTests::Gray_is_monochrome` (unit): a `Gray8` buffer gives `Layout` Mono whatever `Subsampling` says; `Lossless` with RGB gives identity matrix and Y444.
- `ColourInputTests::Depth_selection` (unit): 8-bit buffers → 8 bits; 16-bit → 10 unless `BitDepth` 12 or 8.
- Round-trip cases `layout-<422|444|mono>-<8|10|12>` added: both decoders equal the reconstruction (A20 depth and layout part).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ColourInputTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port libavif's `avifImageRGBToYUV` reference path (`reformat.c`, origin header) for the four matrices and both ranges, with its rounding and its chroma averaging; extend the skeleton to every layout and depth (high-bitdepth sample ranges, profile from `Av1Profiles.For`).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ColourInputTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests/Darkraise.Tests/Imaging/Codecs/Avif tests/assets/verification/av1-vectors && git commit -m "feat(avif): convert colour input for AV1"`

### Task 21: Deterministic RD math

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Rd/Av1Math.cs` (deterministic `Log2`, `Exp`, `Pow` replacements by table or fixed point, and libaom's rate-model tables: `av1_rd` lambda from `qindex`, `av1_dc_quant_QTX`-based model, `interp_rgrid` tables of `rd.c`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/Av1MathTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifDeterminismGuardTests.cs`

**Interfaces:**
- Consumes: AV1 vectors (Task 15).
- Produces: `Av1Math` (every RD-side call site of `log`, `exp`, `pow`, `sqrt` in the ported code goes through it), used by Tasks 23-31.

**Items:** 2

**Depends on:** Task 14

**Evaluation:** files 0 - spec 2 - coupling 2 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `Av1MathTests::Matches_libaom_within_tolerance` (unit, theory over a new `rd-math` kernel: libaom's values of `av1_compute_rd_mult`, the RD lambda per `qindex` 0-255 at 8/10/12 bits, and every `log`/`exp`/`pow` use site the speed-6 and speed-9 paths reach, each with its argument range sampled 256 times): our value equals libaom's within the per-site tolerance recorded in the kernel's JSON (exact for integer results; for doubles, the tolerance the search's comparison tolerates, stated per site with the reasoning in the generator).
- `AvifDeterminismGuardTests::No_transcendental_calls` (unit): an IL scan of every method under `Darkraise.Imaging.Codecs.Avif` (`IlTypeReferences`) finds no call to `Math.Log`, `Math.Log2`, `Math.Exp`, `Math.Pow`, `Math.Sqrt` outside `Av1Math`, no `MathF` transcendental and no `Math.FusedMultiplyAdd`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Av1MathTests|FullyQualifiedName~AvifDeterminismGuardTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

List every transcendental use in the pinned libaom files the port covers (`rd.c`, `rdopt.c`, `intra_mode_search.c`, `tx_search.c`, `pickcdef.c`, `pickrst.c`, `picklpf.c`, `ratectrl.c` intra parts, `model_rd` code) in the generator's site table; implement each as a fixed table indexed by the quantised argument or a fixed-point series with an exact integer core; `Math.Sqrt` is IEEE-exact and allowed only inside `Av1Math` (documented there).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Av1MathTests|FullyQualifiedName~AvifDeterminismGuardTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools/conformance tests/assets/verification/av1-vectors tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "feat(avif): make the RD math deterministic"`

### Task 22: Forward and inverse transforms

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Transform/ForwardTransform.cs` (`av1_fwd_txfm2d.c`, `av1_fwd_txfm1d.c`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Transform/InverseTransform.cs` (`av1_inv_txfm2d.c`, `av1_inv_txfm1d.c`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Transform/TxSizes.cs` (sizes, types, intra transform sets, scan orders from `scan.c`)
- Create: `tests/assets/verification/av1-vectors/fwd-txfm.json`
- Create: `tests/assets/verification/av1-vectors/inv-txfm.json`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs` (skeleton uses the ported transforms)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/TransformTests.cs`

**Interfaces:**
- Consumes: AV1 vectors (Task 15), skeleton (Task 19).
- Produces: `ForwardTransform.Apply(ReadOnlySpan<short> residual, int stride, Span<int> coeffs, TxSize, TxType, int bitDepth)`, `InverseTransform.AddTo(ReadOnlySpan<int> dqcoeffs, Span<ushort> dest, int stride, TxSize, TxType, int bitDepth, int eob)`, the scan tables.

**Items:** 2

**Depends on:** Task 19

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `TransformTests::Forward_matches_libaom` (unit, theory over every case of `fwd-txfm.json`: all 19 transform sizes × every type allowed for intra at that size × bit depths 8, 10, 12, 8 seeded residual blocks each including extremes): coefficients equal libaom's `av1_fwd_txfm2d_*_c` output exactly.
- `TransformTests::Inverse_matches_libaom` (unit, theory over `inv-txfm.json`, same grid plus random eob): reconstruction equals libaom's `av1_inv_txfm2d_add_*_c`.
- Round-trip cases `tx-<size>-<type>` (through an internal forced-transform seam; one case per size and type) added: both decoders equal the reconstruction.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TransformTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the 1-D kernels (DCT 4-64, ADST 4/8/16, identity 4-32, flip variants by data order, WHT 4) and the 2-D drivers with their stage ranges, shifts and rectangular scaling (`NewSqrt2`), from the pinned release, scalar only (SIMD comes in Task 35), with origin headers; add kernels `fwd-txfm` and `inv-txfm` to `av1_vectors.c`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~TransformTests|FullyQualifiedName~SkeletonFrameTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port the AV1 transforms"`

### Task 23: Quantisation, trellis and the lossless path

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Quant/Quantizer.cs` (`av1_quantize_b`/`_fp` paths the speeds use, `quant_common.c` lookup tables)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Quant/Trellis.cs` (`av1_optimize_b`, `encodetxb.c`'s `av1_optimize_txb`)
- Create: `tests/assets/verification/av1-vectors/quant.json`
- Create: `tests/assets/verification/av1-vectors/optimize-b.json`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs` (quantiser from `base_q_idx`; `qindex` 0 → WHT 4×4 lossless)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/QuantizerTests.cs`

**Interfaces:**
- Consumes: transforms (Task 22), coefficient writer (Task 19), `Av1Math` (Task 21).
- Produces: `Quantizer.Quantize(...)` → `(qcoeffs, dqcoeffs, eob)`, `Trellis.Optimize(...)` (the rate needs `CoefficientCosts` of Task 26; until then it takes an injected cost table, and Task 26 wires the real one).

**Items:** 2

**Depends on:** Task 21, Task 22

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `QuantizerTests::Quantize_matches_libaom` (unit, theory over `quant.json`: every size, `qindex` 0, 1, 60, 128, 255, depths 8/10/12): qcoeffs, dqcoeffs and eob equal libaom's.
- `QuantizerTests::Trellis_matches_libaom` (unit, theory over `optimize-b.json`, whose cases carry libaom's cost tables): optimised qcoeffs and eob equal libaom's `av1_optimize_txb` output.
- `QuantizerTests::Lossless_round_trips` (unit, A20 part): an 8-bit RGB 33×17 source with `Lossless` gives a reconstruction equal to the YCbCr identity planes; round-trip case `lossless-rgb-33x17` added and both decoders equal it.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~QuantizerTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the quantiser variants and the trellis with origin headers; the dequantisation used for reconstruction matches the decoder's (`dqcoeff` clamping per depth); add kernels `quant` and `optimize-b`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~QuantizerTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port quantisation and the trellis"`

### Task 24: Intra predictors and edge filtering

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Intra/IntraPredictor.cs` (DC, V, H, directional with angle deltas, SMOOTH, SMOOTH_V, SMOOTH_H, PAETH; `reconintra.c`, `intrapred.c`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Intra/IntraEdge.cs` (edge availability, filter and upsampling)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Intra/FilterIntra.cs`
- Create: `tests/assets/verification/av1-vectors/intra-pred.json`
- Create: `tests/assets/verification/av1-vectors/intra-edge.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/IntraPredictorTests.cs`

**Interfaces:**
- Consumes: AV1 vectors (Task 15), `TxSizes` (Task 22).
- Produces: `IntraPredictor.Predict(PredictionMode, int angleDelta, FilterIntraMode?, TxSize, edges, Span<ushort> dest, int stride, int bitDepth)` and the edge preparation, used by Tasks 25-27.

**Items:** 2

**Depends on:** Task 22

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `IntraPredictorTests::Predictors_match_libaom` (unit, theory over `intra-pred.json`: every mode × every angle delta −3..3 for directional modes × every transform size × depths 8, 10, 12 × edge availability patterns): predictions equal libaom's `av1_predict_intra_block` output.
- `IntraPredictorTests::Edges_match_libaom` (unit, theory over `intra-edge.json`): filtered and upsampled edges equal libaom's `av1_filter_intra_edge`/`av1_upsample_intra_edge` outputs, and the filter strength choice equals `intra_edge_filter_strength`.
- Round-trip cases `mode-<mode>` (an internal forced-mode seam) added: both decoders equal the reconstruction.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~IntraPredictorTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the predictors, edge logic and filter intra with origin headers; the frame encoder writes the luma mode, angle delta and filter intra syntax for the forced-mode seam (mode-info writing of Task 25 generalises it).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~IntraPredictorTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port AV1 intra prediction"`

### Task 25: Chroma-from-luma and mode-info coding

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Intra/ChromaFromLuma.cs` (`cfl.c`, the alpha search of `intra_mode_search.c` lives in Task 26)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/ModeInfoWriter.cs` (partition, skip, CDEF index, y mode, uv mode, angle deltas, CfL alphas, filter intra, tx size and tx type syntax, from `bitstream.c`)
- Create: `tests/assets/verification/av1-vectors/cfl.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/ModeInfoTests.cs`

**Interfaces:**
- Consumes: predictors (Task 24), range encoder (Task 16).
- Produces: `ModeInfoWriter.WriteBlock(...)` for every intra syntax element, used by Task 27.

**Items:** 2

**Depends on:** Task 24

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ModeInfoTests::Cfl_matches_libaom` (unit, theory over `cfl.json`: every chroma transform size, layouts 4:2:0, 4:2:2, 4:4:4, depths 8-12, alpha values −16..16): subsampled luma averages and the CfL predictions equal libaom's.
- `ModeInfoTests::Syntax_round_trips` (integration): round-trip cases `mi-<element>` drive each syntax element through every value it can take (every uv mode including `UV_CFL_PRED` with every alpha sign pair, every tx size depth allowed, every intra tx type of each set, skip 0/1) through the forced seams; both decoders equal the reconstruction.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ModeInfoTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port CfL prediction and the mode-info writer with their context derivations (above/left mode contexts, `get_tx_size_context`, `av1_get_ext_tx_set`) with origin headers; add kernel `cfl`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ModeInfoTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): write AV1 intra mode info"`

### Task 26: RD cost model and intra mode search

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Rd/CostTables.cs` (`av1_fill_mode_rates`, `av1_fill_coeff_costs` from the frame's CDFs)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Rd/Distortion.cs` (SSE, SATD/Hadamard as the speeds use)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Rd/IntraModeSearch.cs` (`av1_rd_pick_intra_sby_mode`, `av1_rd_pick_intra_sbuv_mode`, angle-delta and filter-intra search, CfL alpha search, per speed features)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Quant/Trellis.cs` (real coefficient costs)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/IntraSearchTests.cs`

**Interfaces:**
- Consumes: `Av1Math` (Task 21), quantiser and trellis (Task 23), predictors and mode info (Tasks 24-25).
- Produces: `IntraModeSearch.PickLuma(...)`/`PickChroma(...)` → the chosen modes and their RD costs, and `CostTables`, used by Task 27; `SpeedFeatures` fields it reads are declared here with libaom's default (speed-0) values and set per speed in Task 27.

**Items:** 2

**Depends on:** Task 23, Task 25

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `IntraSearchTests::Costs_match_libaom` (unit, a new kernel `costs`: the default CDFs → mode and coefficient cost tables for 4 `qindex` values): every table entry equals libaom's.
- `IntraSearchTests::Distortion_matches_libaom` (unit, kernel `dist`: SSE, variance and Hadamard SATD on seeded blocks of every size and depth): equal.
- `IntraSearchTests::Search_picks_libaom_modes` (unit, kernel `intra-search`: 32 seeded 16×16 and 32×32 blocks at speed 6 and 9 with libaom's speed features for those blocks, the chosen luma mode, angle delta, filter intra, uv mode and CfL alphas): our choices equal libaom's for at least 31 of 32 blocks at each speed (a mismatch is analysed and reported in the task note; ties broken by libaom's order).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~IntraSearchTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the cost-table fills, distortion functions and the intra luma/chroma searches (model-based early exits included as the speeds enable them) with origin headers; RD cost as `RDCOST(rdmult, rate, dist)` in 64-bit integers as libaom computes it, `rdmult` from `Av1Math`; add kernels `costs`, `dist` and `intra-search` (the last calls libaom's search functions on a minimal encoder context the C harness sets up).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~IntraSearchTests|FullyQualifiedName~QuantizerTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port the intra RD search"`

### Task 27: Partition search and speed features 6 and 9

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Search/PartitionSearch.cs` (`av1_rd_pick_partition` for intra: square, rectangular, 4-way and AB shapes as the speeds allow, with their pruning)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Search/TxSearch.cs` (tx size and tx type search, `tx_search.c` intra parts)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Search/SpeedFeatures.cs` (`av1_set_speed_features_framesize_independent`/`_dependent` all-intra branches for speeds 6 and 9)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs` (superblock loop over the search; token check per superblock)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/PartitionSearchTests.cs`

**Interfaces:**
- Consumes: intra search (Task 26).
- Produces: the complete frame coding without in-loop filters, used by Tasks 28-32.

**Items:** 2

**Depends on:** Task 26

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `PartitionSearchTests::Speed_features_match_libaom` (unit, kernel `speed-features`: the all-intra speed feature struct at speeds 6 and 9 for 3 frame sizes, dumped field by field for the fields the port reads): every read field equals libaom's.
- `PartitionSearchTests::Partitions_close_to_libaom` (unit, kernel `partition`: libaom's partition and mode decisions for 8 seeded 128×128 frames at speed 6 and 9, filters off, fixed `qindex`): our coded frame size is within 1% of libaom's for each frame and the SSE of our reconstruction within 1% of libaom's; at least 90% of 8×8 positions share libaom's block size and luma mode.
- `PartitionSearchTests::Cancels_per_superblock` (unit, A10 AVIF part): a token cancelled from a test hook after superblock 3 of a 512×512 encode throws `OperationCanceledException` before superblock 5 begins.
- Round-trip cases `search-s6-<photo|graphic>`, `search-s9-<photo|graphic>` at 3 sizes added: both decoders equal the reconstruction.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PartitionSearchTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the partition search and transform search for intra frames, the speed-feature setup for speeds 6 and 9 (any other speed is refused in `AvifEncoderOptions` validation), 64×64 superblocks as libaom picks them for all-intra; the per-superblock token check; add kernels `speed-features` and `partition`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~PartitionSearchTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port partition search at speeds 6 and 9"`

### Task 28: Deblocking filter and level search

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/Deblock.cs` (`av1_loopfilter.c`, `loopfilter.c` filters)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/DeblockSearch.cs` (`picklpf.c` as the speeds run it)
- Create: `tests/assets/verification/av1-vectors/loopfilter.json`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/FrameHeaderWriter.cs` (loop filter params)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/DeblockTests.cs`

**Interfaces:**
- Consumes: frame coding (Task 27).
- Produces: the deblocked reconstruction, input to CDEF (Task 29).

**Items:** 2

**Depends on:** Task 27

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `DeblockTests::Filters_match_libaom` (unit, theory over `loopfilter.json`: 4/6/8/14-tap luma and chroma filters, every level and sharpness, depths 8-12): outputs equal libaom's.
- `DeblockTests::Level_search_matches_libaom` (unit, kernel `lpf-search` on 4 frames per speed): chosen filter levels equal libaom's for the same reconstruction, except where a choice depends on an `Av1Math` site (Task 21's site table marks them): there the chosen level is within 1 of libaom's and the frame's SSE within 0.5% of libaom's.
- `DeblockTests::Search_checks_the_token` (unit): a token cancelled from a hook inside the level loop throws before the next level is tried.
- Round-trip cases `deblock-s6`, `deblock-s9` added.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~DeblockTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the filters, edge/level derivation and the level search; token check inside the search loop; add kernels.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~DeblockTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port deblocking and its search"`

### Task 29: CDEF and strength search

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/Cdef.cs` (`cdef.c`, `cdef_block.c`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/CdefSearch.cs` (`pickcdef.c` as the speeds run it)
- Create: `tests/assets/verification/av1-vectors/cdef.json`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/FrameHeaderWriter.cs` (CDEF params)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/ModeInfoWriter.cs` (cdef_idx)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/CdefTests.cs`

**Interfaces:**
- Consumes: deblocking (Task 28).
- Produces: the CDEF-filtered reconstruction, input to restoration (Task 30).

**Items:** 2

**Depends on:** Task 28

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `CdefTests::Filter_matches_libaom` (unit, theory over `cdef.json`: direction finding, every primary/secondary strength, 8×8 and 4×8/8×4 chroma blocks, depths 8-12, frame edges): outputs equal libaom's.
- `CdefTests::Strength_search_matches_libaom` (unit, kernel `cdef-search`, 4 frames per speed): chosen strengths and per-64×64 indices equal libaom's, except where a choice depends on an `Av1Math` site: there at least 90% of indices agree and the frame's SSE is within 0.5% of libaom's.
- `CdefTests::Search_checks_the_token` (unit): cancellation inside the strength loop throws before the next strength.
- Round-trip cases `cdef-s6`, `cdef-s9` added.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~CdefTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port CDEF and its search; token check in the search loop; add kernels.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~CdefTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port CDEF and its search"`

### Task 30: Loop restoration: Wiener

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/Restoration.cs` (unit layout, stripe boundaries, `restoration.c` common parts)
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/WienerFilter.cs`
- Create: `tests/assets/verification/av1-vectors/wiener.json`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/WienerTests.cs`

**Interfaces:**
- Consumes: CDEF output (Task 29).
- Produces: `Restoration` (units, stripes, boundary saving) and the Wiener filter, used by Task 31's search.

**Items:** 2

**Depends on:** Task 29

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `WienerTests::Filter_matches_libaom` (unit, theory over `wiener.json`: coefficient sets, unit sizes 64/128/256, stripe boundaries, depths 8-12): outputs equal libaom's `av1_wiener_convolve_add_src` path and boundary handling.
- `WienerTests::Coefficients_coding` (unit, kernel `wiener-coding`): written coefficient deltas against the reference filter equal libaom's bits.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~WienerTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the restoration unit framework and the Wiener filter and its coefficient coding; add kernels.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~WienerTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port the Wiener restoration filter"`

### Task 31: Loop restoration: self-guided and the restoration search

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/SelfGuidedFilter.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Filters/RestorationSearch.cs` (`pickrst.c` as the speeds run it)
- Create: `tests/assets/verification/av1-vectors/sgrproj.json`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/FrameHeaderWriter.cs` (lr params)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Bitstream/ModeInfoWriter.cs` (unit coefficients)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Av1/Av1FrameEncoder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/SelfGuidedTests.cs`

**Interfaces:**
- Consumes: Wiener and restoration units (Task 30).
- Produces: the complete in-loop filter chain: the final reconstruction.

**Items:** 2

**Depends on:** Task 30

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `SelfGuidedTests::Filter_matches_libaom` (unit, theory over `sgrproj.json`: every parameter set, radius 1 and 2 passes, depths 8-12): equal to libaom's.
- `SelfGuidedTests::Restoration_search_matches_libaom` (unit, kernel `lr-search`, 4 frames per speed): per-unit types agree for at least 90% of units and the frame's SSE after restoration is within 0.5% of libaom's (`pickrst.c` is double-based and goes through `Av1Math`); speed 9 disables restoration if libaom's speed features do, and then the test asserts it is off.
- `SelfGuidedTests::Search_checks_the_token` (unit): cancellation inside the unit loop throws before the next unit.
- Round-trip cases `lr-s6-<photo|graphic>` added; both decoders equal the reconstruction.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~SelfGuidedTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the self-guided filter, the restoration search and its coding; token check in the unit loop; add kernels.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~SelfGuidedTests|FullyQualifiedName~WienerTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tools tests && git commit -m "feat(avif): port self-guided restoration"`

### Task 32: Quality mapping, lossless and high bit depth

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Avif/AvifCodec.cs` (quality → `base_q_idx` as libavif 1.4.2 maps it; `Lossless`; options to settings)
- Modify: `src/Darkraise/Imaging/Serving/ServingEncoderTable.cs` (AVIF rows measured)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifQualityTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Serving/EncoderTableTests.cs` (extend)

**Interfaces:**
- Consumes: the complete frame encoder (Task 31).
- Produces: `AvifCodec.Encode` for still colour images at every option of spec §2 except alpha and metadata.

**Items:** 2, 1

**Depends on:** Task 31

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `AvifQualityTests::Quality_maps_like_libavif` (unit, kernel `quality-map` from libavif 1.4.2's quality-to-quantizer function and libaom's `qindex` mapping, quality 0-100): `base_q_idx` equals the reference for every quality; the origin header names the function and file.
- `AvifQualityTests::Lossless_rgb_and_rgba_exact` (integration, A20): 8-bit RGB 64×48 photo: dav1d's decode converted back with the identity matrix equals the source exactly (through `avif_reference decode` and the y4m→RGB conversion in the test helper; skipped without references; the core-suite half compares the reconstruction with the source).
- `AvifQualityTests::High_bit_depth` (integration): 16-bit RGB 64×48 at `BitDepth` 10 and 12, every layout: round-trip cases `hbd-<10|12>-<layout>` added; both decoders equal the reconstruction.
- `EncoderTableTests::Rows_cover_their_measurements` gains AVIF rows (lossless, lossy quality bands, speeds 6 and 9).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifQualityTests|FullyQualifiedName~EncoderTableTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Port the quality mapping with its origin header citing the file and function; wire every option; measure the AVIF rows as Task 11 did and set them.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifQualityTests|FullyQualifiedName~EncoderTableTests"` and `timeout 3600 python3 -m unittest tools.tests.test_avif_roundtrip -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging tools tests && git commit -m "feat(avif): map quality and complete lossless"`

### Task 33: Alpha, metadata and colour items

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Avif/AvifCodec.cs` (alpha as a 4:0:0 full-range stream at `AlphaQuality`; `qindex` 0 at 100)
- Modify: `src/Darkraise/Imaging/Codecs/Avif/Container/AvifStillWriter.cs` (alpha item, `Exif` and `mime` items with `cdsc`, `colr` `prof` beside `nclx` 2/2, `nclx` 1/13 otherwise)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifItemsTests.cs`

**Interfaces:**
- Consumes: Task 32.
- Produces: complete still encoding.

**Items:** 2

**Depends on:** Task 32

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `AvifItemsTests::Alpha_item_is_exact_at_100` (integration, A21): an RGBA 64×48 source with varied alpha at `AlphaQuality` 100: the alpha item is `auxl` 4:0:0 with the alpha `auxC`; libavif with dav1d decodes alpha equal to the source alpha (skipped without references); the alpha reconstruction equals the source alpha in the core suite.
- `AvifItemsTests::Lossless_rgba_exact` (integration, A20): an 8-bit RGBA 64×48 source with `Lossless`: colour and alpha reconstructions equal the source exactly, and dav1d's decode converted back with the identity matrix equals it (skipped without references).
- `AvifItemsTests::Metadata_items_read_back` (unit, A25): EXIF and XMP in `EncoderOptions.Metadata` are `Exif` (with the 4-byte offset prefix) and `mime` items linked by `cdsc`; `MetadataReader.Read` of the file returns the same blocks; an ICC profile gives `colr` `prof` with the profile's bytes and `nclx` 2/2/matrix.
- `AvifItemsTests::Untagged_srgb_by_default` (unit): no ICC gives one `colr` `nclx` with primaries 1, transfer 13 and the chosen matrix.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifItemsTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Encode alpha as its own AV1 stream (Mono, full range, its own sequence header and `av1C`); write the items and properties as spec §6.1 lists.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifItemsTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "feat(avif): write alpha and metadata items"`

### Task 34: Sequences and the AVIF push encoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Container/AvifSequenceWriter.cs` (`ftyp` `avis`, frame 0's `meta`, `moov` with `mvhd`, `trak`/`tkhd`/`edts`/`elst` loop count, `mdia`, `minf`, `stbl` with `stsd` `av01` + `av1C` + `ccst`, `stts` at timescale 1000, `stsc`, `stsz`, `stco` or `co64`; alpha `trak` with `auxv` and `tref` `auxl`)
- Create: `src/Darkraise/Imaging/Codecs/Avif/AvifPushSession.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Avif/AvifCodec.cs` (implements `IPushEncodingCodec`; the pull path loops over the session)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifSequenceTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/PushEncodeTests.cs` (extend)
- Test: `tests/Darkraise.Tests/Imaging/Serving/AnimatedServeTests.cs` (extend)

**Interfaces:**
- Consumes: Push encoders (Task 7), still encoding (Task 33), `AnimatedOutput` (Task 9).
- Produces: AVIF sequences and the AVIF push session.

**Items:** 2, 1

**Depends on:** Task 33, Task 9

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `AvifSequenceTests::Sequence_reads_back` (integration, A22, skipped without references for the libavif half): a 3-frame 64×48 sequence with delays 40, 100, 33 ms and loop count 2: every sample is a key frame (no `stss`), `stts` durations 40, 100, 33 at timescale 1000, libavif reads loop count 2 (through `avif_reference`), and both decoders' frames equal the reconstructions; with alpha frames there is an `auxv` track.
- `PushEncodeTests::Push_equals_pull_bytes` gains AVIF rows (A35): the push session's bytes equal `codecs.Encode`'s for 2 and 3 frames.
- `AnimatedServeTests::Keeps_delays_and_loops` gains the AVIF output column (A12); `Retained_bytes_hit_the_cap` gains an AVIF row (A13).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifSequenceTests|FullyQualifiedName~PushEncodeTests|FullyQualifiedName~AnimatedServeTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

The session encodes each frame (full sequence header, `KEY_FRAME` shown, no temporal delimiter in a sample), holds the encoded samples and returns their total from `Add`, and at `Finish` writes `ftyp`, `meta`, `moov` and `mdat`, releasing each sample as it is written; one-frame input writes a still.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifSequenceTests|FullyQualifiedName~PushEncodeTests|FullyQualifiedName~Darkraise.Imaging.Tests.Serving"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tests/Darkraise.Tests/Imaging && git commit -m "feat(avif): write image sequences"`

### Task 35: SIMD: transforms, predictors and distortion

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Simd/TransformSimd.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Simd/IntraSimd.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Simd/DistortionSimd.cs` (128-bit and 256-bit paths through `Vector128`/`Vector256`, x86 and AdvSimd; scalar stays the reference)
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Avif.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifSimdTests.cs`

**Interfaces:**
- Consumes: transforms (Task 22), predictors (Task 24), distortion (Task 26).
- Produces: SIMD kernels with AOT checks.

**Items:** 2, 4

**Depends on:** Task 34

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `AvifSimdTests::Widths_agree` (unit, theory per kernel: forward and inverse transforms of every size, the predictors, SSE/SAD/variance/Hadamard; seeded inputs at depths 8-12): scalar, 128-bit and 256-bit results are identical (through the repository's existing width-forcing seam that `SimdChecks.WebP` uses); fails today because the kernels do not exist.
- `SimdGuardTests` (existing) fails until each new kernel has its check in `SimdChecks.Avif.cs`; the new checks run the same comparisons in `darkraise-aot`.
- `AvifSimdTests::Encodes_identical_at_every_width` (unit, A24 width part): a 256×192 encode at speeds 6 and 9 gives the same bytes with SIMD forced to scalar, 128 and 256 bits.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifSimdTests|FullyQualifiedName~SimdGuardTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Vectorise the kernels with the patterns of the WebP SIMD files (`SimdSupport` dispatch), keeping every intermediate in the same integer width as the scalar path so results are identical.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Avif|FullyQualifiedName~SimdGuardTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tests/Darkraise.AotTests tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "perf(avif): vectorise transforms and predictors"`

### Task 36: SIMD: CDEF and loop filters

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Simd/CdefSimd.cs`
- Create: `src/Darkraise/Imaging/Codecs/Avif/Av1/Simd/LoopFilterSimd.cs` (deblocking, Wiener, self-guided)
- Modify: `tests/Darkraise.AotTests/Modules/SimdChecks.Avif.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Avif/AvifSimdTests.cs` (extend)

**Interfaces:**
- Consumes: filters (Tasks 28-31), Task 35's checks file.
- Produces: SIMD filter kernels with AOT checks.

**Items:** 2, 4

**Depends on:** Task 35

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `AvifSimdTests::Widths_agree`**

- Rows for CDEF (direction and filter), the 4/6/8/14-tap deblocking filters, Wiener and self-guided: scalar, 128-bit and 256-bit results identical; `SimdGuardTests` fails until each has its check; fails today because the kernels do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifSimdTests|FullyQualifiedName~SimdGuardTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

As Task 35, for the filters.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Avif|FullyQualifiedName~SimdGuardTests"`, then the NativeAOT check app: `export AOT_OUT=$(mktemp -d -p /var/tmp); $CAP bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 --disable-build-servers' && "$AOT_OUT/darkraise-aot" --expect v128 --module Simd`
Expected: PASS (every Avif SIMD check green)

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Codecs/Avif tests/Darkraise.AotTests tests/Darkraise.Tests/Imaging/Codecs/Avif && git commit -m "perf(avif): vectorise CDEF and loop filters"`

### Task 37: AVIF corpus and conformance

**Files:**
- Create: `tools/conformance/avif_generate.py` (`generate.py avif-encode` dispatches to it; `--random N --seed S` adds seeded random cases checked but not committed)
- Create: `tests/assets/verification/conformance/avif-encode/encode.json` (with `source.json`, `sources/` and `references/` beside it)
- Modify: `tools/conformance/generate.py`
- Modify: `tools/conformance/avif-encode-host/Program.cs`
- Modify: `.github/workflows/ci.yml` (`references=avif-encode` builds the host and the references; `:verify` and the random batch)
- Modify: `tests/assets/verification/register.json`
- Modify: `tests/assets/verification/conformance/README.md`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/AvifEncodeConformanceTests.cs`

**Interfaces:**
- Consumes: the complete encoder (Tasks 19-36); Round trip (Task 15).
- Produces: the `conformance.avif-encode` asset; its sources seed the `avif-encode` fuzz target (Task 38) and the benchmark rows (Task 39).

**Items:** 2, 4

**Depends on:** Task 36

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `AvifEncodeConformanceTests::File_and_reconstruction_hashes` (`Category=Conformance`, theory over every case of `encode.json`, A19, A24): our file's SHA-256 equals `references/<id>.json`'s `file_sha256`, and the reconstruction's SHA-256 equals both recorded decode hashes (dav1d and libaom); fails today because the corpus does not exist.
- `AvifEncodeConformanceTests::Quality_floor` (`Category=Conformance`, A23): over the lossy still cases at speeds 6 and 9 and qualities 30, 50, 70, 90, the BD-rate of our sizes and PSNRs (6:1:1 weighted, computed in the test from our reconstruction and the source) against the recorded avifenc numbers is at most +5% as the mean over sources and at most +10% per source; a failing measure stops for the owner with the numbers (not a plan change).
- `tools/tests/test_avif_generate.py::test_corpus_shape` (unit): `encode.json` covers sizes 1×1, one row, sides not multiples of 8 or 64, one above a level boundary, gray, alpha, 16-bit, a 3-frame animation, quality, speeds 6 and 9, depths, layouts, matrices, ranges and lossless (spec §8).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifEncodeConformanceTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The generator builds the host and the references (`avif_build.py`), writes sources from fixed seeds and the existing photo corpus, encodes each case with the host, decodes with dav1d and libaom, runs avifenc with the case's settings, and writes `references/<id>.json`; any decode not equal to the reconstruction fails generation.
2. `ci.yml`: the `references` job's `avif-encode` branch builds the host as `webp-encode` does and runs `avif_generate.py` (plus `--random 32 --seed 20261211` checked and discarded); `:verify` compares byte for byte.
3. Register the asset (LFS, gate `commit`, at most 32 MiB); document the corpus.

- [ ] **Step 4: Run test to verify it passes**

Run: `TMPDIR=/var/tmp timeout 7200 python3 tools/conformance/generate.py avif-encode` then `tools/test.sh --project core "FullyQualifiedName~AvifEncodeConformanceTests"` and `timeout 600 python3 -m unittest tools.tests.test_avif_generate -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add tools/conformance tools/tests .github/workflows/ci.yml tests/assets/verification tests/Darkraise.Tests/Imaging/Conformance && git commit -m "test(avif): add the avif-encode conformance corpus"`

### Task 38: The avif-encode fuzz target

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/AvifEncodeTarget.cs`
- Create: `tests/assets/verification/fuzz/avif-encode/campaigns.jsonl` (empty; seeds under `seeds/`)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs` (`AllIds`)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/AvifEncodeTargetTests.cs`

**Interfaces:**
- Consumes: `AvifCodec` (Tasks 18-34), the encoder table's AVIF rows (Task 32).
- Produces: fuzz target `avif-encode`.

**Items:** 3

**Depends on:** Task 37

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `AvifEncodeTargetTests::Registered_with_its_store` (unit): `FuzzTargets.Find("avif-encode")` exists, its `SourcePaths` contain `src/Darkraise/Imaging/Codecs/Avif`, and the pinned id lists gain `avif-encode` after `serving`.
- `AvifEncodeTargetTests::Oracle` (unit): every seed passes; an option outside its range gives `ArgumentException` and a pass verdict; a stub throwing `IndexOutOfRangeException` fails; an allocation report above the AVIF row's bytes per pixel × pixels + 4 MiB fails; a run over 10 s times out.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifEncodeTargetTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

Input bytes decide width and height (1-256), depth, layout, matrix, range, quality, speed (6 or 9), lossless, alpha, frame count (1-3) and the pixels; the oracle is spec §7's.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~AvifEncodeTargetTests|FullyQualifiedName~Fuzz"` and `TMPDIR=/var/tmp python3 tools/fuzz/run.py --target avif-encode --minutes 2 --out /var/tmp/fuzz-avif-smoke`
Expected: PASS, no finding

- [ ] **Step 5: Commit**

`git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification tests/Darkraise.Tests/Imaging/Fuzzing && git commit -m "test(fuzz): add the avif-encode target"`

### Task 39: Benchmark rows

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/ServeRows.cs`
- Create: `tests/Darkraise.Benchmarks/Rows/AvifRows.cs`
- Create: `tools/benchmarks/serve_bench.c` (libjpeg-turbo scaled decode → stb-resize → lcms2 → libwebp, three tiers)
- Create: `tools/benchmarks/avif_bench.c` (libavif + libaom, one thread, speeds 6 and 9)
- Modify: `tests/Darkraise.Benchmarks/rows.json`
- Modify: `tools/benchmarks/run.py` (natives `serve` and `avif`)
- Modify: `tests/Darkraise.Benchmarks/README.md`
- Test: `tools/tests/test_bench_rows.py` (extend the existing rows test, or create it if none pins `rows.json`)

**Interfaces:**
- Consumes: Serving, `AvifCodec`, the corpora's sources (Tasks 12, 37).
- Produces: rows `serve.jpeg.tiers`, `avif.encode.s6`, `avif.encode.s9`.

**Items:** 5

**Depends on:** Task 37

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bench_rows.py::test_new_rows_declared` (unit): `rows.json` has the three ids with `gated` false, `bar` 2.0, natives `serve` and `avif`, and `run.py --list` prints them; fails today because the rows do not exist.
- `…::test_rows_run_locally` (integration, skipped without the native references): `run.py --rows serve.jpeg.tiers,avif.encode.s9 --runs 1` prints a ratio for each and exits 0.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 3600 python3 -m unittest tools.tests.test_bench_rows -v`
Expected: FAIL

- [ ] **Step 3: Implement**

Rows as the WebP rows are shaped (a 24-megapixel JPEG from `benchmark.*` corpora or the serving sources for `serve.jpeg.tiers`; the AVIF corpus photos for `avif.encode.*`); the C programs time the native composition and avifenc; `ci.yml`'s bench job builds them (as it builds libwebp's bench).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 3600 python3 -m unittest tools.tests.test_bench_rows -v`
Expected: PASS

- [ ] **Step 5: Commit**

`git add tests/Darkraise.Benchmarks tools/benchmarks tools/tests .github/workflows/ci.yml && git commit -m "test(bench): add serving and AVIF rows"`

### Task 40: NativeAOT checks, documentation and notices

**Files:**
- Create: `tests/Darkraise.AotTests/Modules/ServingChecks.cs`
- Create: `tests/Darkraise.AotTests/Modules/AvifChecks.cs`
- Modify: `src/Darkraise/Imaging/README.md` (Serving and AVIF sections)
- Modify: `THIRD-PARTY-NOTICES.md` (libaom BSD-2-Clause and AOMedia Patent License 1.0; libavif BSD-2-Clause)
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs` (rules for `Serving` and `Codecs/Avif`)
- Test: `tests/Darkraise.Tests/Imaging/Architecture/ServingDocumentationTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Architecture/ServingLayeringTests.cs`

**Interfaces:**
- Consumes: everything.
- Produces: the documentation, AOT and layering evidence.

**Items:** 4

**Depends on:** Task 39

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `ServingDocumentationTests::Readme_samples_compile_and_run` (unit, A30): the bodies between `// README:serving` / `// README:avif` and `// README:end` in the test equal the README's code blocks and run (a three-tier serve of a test JPEG; an AVIF encode of a 64×48 buffer); fails today because the sections do not exist.
- `ServingLayeringTests::Layering` (unit, A31): through `IlTypeReferences`, no type outside `Darkraise.Imaging.Serving` references it; `Codecs.Avif` types reference only `Darkraise.IO`, `Darkraise.Imaging.Codecs` (root), `Pixels`, `Primitives` and `Darkraise.Imaging`'s exception types; `Serving` references nothing in `Documents`, `Formats` or the editor.
- `ModuleGuardTests` (existing) fails until `ServingChecks` and `AvifChecks` exist (A27).
- `PortedFileHeaderTests` (existing) passes over the new ported files (A29), and a new row checks `THIRD-PARTY-NOTICES.md` names libaom and libavif with their licences.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ServingDocumentationTests|FullyQualifiedName~ServingLayeringTests|FullyQualifiedName~ModuleGuardTests|FullyQualifiedName~PortedFileHeaderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

README sections (the budget and its measure, idle pool arrays and native zlib state outside it, the JPEG decoded-size floor, the 16-bytes-per-pixel guess for unknown encoders, `LinearLight`'s sRGB curve, stale EXIF dimension tags, the largest admitted animated case, AVIF options and determinism); the AOT checks run a small serve, and `AvifChecks` encodes four `avif-encode` corpus cases (an 8-bit 4:2:0 still at speed 6 and 9, a 10-bit 4:4:4 still, a lossless RGBA still) at the scalar, 128-bit and 256-bit widths and compares each SHA-256 with the case's `file_sha256` (A24 on every `aot=true` leg); the notices entries; the layering rules.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/build.sh core` (zero warnings) and the NativeAOT publish and run of Task 36's Step 4 with `--expect v128` (all modules)
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/README.md THIRD-PARTY-NOTICES.md tests/Darkraise.AotTests tests/Darkraise.Tests/Imaging/Architecture && git commit -m "docs(imaging): document serving and AVIF"`

### Task 41: CI evidence, campaigns and gates

**Files:**
- Modify: `tests/assets/verification/fuzz/serving/campaigns.jsonl`
- Modify: `tests/assets/verification/fuzz/avif-encode/campaigns.jsonl` (and the campaign ledger of every target `fuzz_floor.py` reports below its floor: the WebP, PNG and GIF decode targets whose source paths the push sessions changed)
- Modify: `docs/dforge/registers/2026-12-11-serving-pipeline.md` (the evidence of rows 1-5)

**Interfaces:**
- Consumes: everything.

**Items:** 3, 4

**Depends on:** Task 40

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because this task runs the existing gates and CI legs; its faults are caught by `fuzz_floor.py`, the conformance verify dispatches and the CI suites**

- [ ] **Step 2: Push and dispatch**

1. `git merge master` (resolve, re-run the integration check), `ALLOW_PUSH=1 git push origin HEAD:feat/serving-pipeline`.
2. `tools/ci-dispatch.sh references=avif-encode:verify`, `corpus=true` (`--expect-step "Corpus tests"`), `aot=true` (A24, A27: win-x64 both instruction sets, linux-arm64, osx-arm64), `windows=true`, `macos=true`, `bench=true bench_rows=serve.*,avif.*` (A28), each until green.

- [ ] **Step 3: Run the campaigns and gates**

For each id `fuzz_floor.py` names (at least `serving` and `avif-encode`): `tools/ci-dispatch.sh --expect-step Campaign fuzz=<id> fuzz_minutes=61`, `gh run download <run id> -D /var/tmp/fuzz-<id>`, `python3 tools/fuzz/run.py take /var/tmp/fuzz-<id>/<artifact dir>` (with `--repros` when the report lists a finding); a finding is a defect fixed by dforge:systematic-debugging with a test, then that target's campaign again. Then `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met` (A26) and the integration check passes.

- [ ] **Step 4: Verify**

Run: `tools/ci-wait.sh` per dispatch; every named step succeeded. `git diff --stat master -- src/Darkraise/Imaging/Codecs/CodecBuffers.cs src/Darkraise/IO/AllocationHook.cs src/Darkraise/Imaging/Codecs/DecodeLimits.cs` prints nothing (Decisions 3 and 15).

- [ ] **Step 5: Commit**

`git add tests/assets/verification/fuzz && git add -f docs/dforge/registers/2026-12-11-serving-pipeline.md && git commit -m "test(serving): record campaigns and CI evidence"`
