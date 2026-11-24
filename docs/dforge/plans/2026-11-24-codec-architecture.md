# Codec Architecture Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One portable API (`Darkraise.IO`, `Darkraise.Imaging.Pixels`, `Darkraise.Imaging.Codecs*`) through which every later epic decodes, identifies and encodes images, with the editor as its first consumer and the old `Formats` codec seam deleted.

**Architecture:** Part 1 builds the portable module beside the untouched old seam, opening with the riskiest-assumption slice (PNG through `IPixelSink` + `ConvertingSink` into the tile store, timed against today's path), then PNG/BMP/GIF codecs, the registry, the boundary and documentation tests, and the Epub move. Part 2 turns the WIC backend into Windows codecs, routes the editor's open, place and export through the registry, moves the direct PNG callers, deletes the old seam and migrates its tests.

**Tech Stack:** C# 14 / .NET 10 (`net10.0`), BCL only in `src/Darkraise`, xUnit v3 on Microsoft Testing Platform, WIC (COM) in `src/Darkraise.Win32UI`.

**Spec:** docs/dforge/specs/2026-11-24-codec-architecture-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (risk-2 shared-path cutovers), which the floor table puts on Opus at high effort.

**Parallelism:** sequential — inline execution

**Task check:** `ALLOW_PUSH=1 git push origin feat/codec-architecture && gh run watch --exit-status "$(gh run list --branch feat/codec-architecture --commit "$(git rev-parse HEAD)" --limit 1 --json databaseId -q '.[0].databaseId')"` — constraint 3: nothing builds or tests on the dev host, so the only fast check is the branch's CI run (spec Decisions, Early CI: every task)

**Integration check:** `ALLOW_PUSH=1 git push origin feat/codec-architecture && gh run watch --exit-status "$(gh run list --branch feat/codec-architecture --commit "$(git rev-parse HEAD)" --limit 1 --json databaseId -q '.[0].databaseId')"`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml` — platforms: Windows, Linux, macOS — local: `tools/test.sh --project core --no-build -c Release --exclude-trait Category=Timing`; `tools/test.sh --project win32ui --no-build -c Release --exclude-trait Category=Timing --exclude-trait Category=SystemFontDependent`; `tools/test.sh --project editor --no-build -c Release --exclude-trait Category=Timing` — uncovered: none

**Worktree setup:** none

**Plan review:** 2026-11-24 — dforge:judge-opus — executability 16 / coherence 14 / coverage 18 / assumptions 15 (round 2)

## Global Constraints

- Constraint 3 (programme): never build or test on the dev host. Every Step 2 and Step 4 check is a CI run of the pushed branch through the Task check command; a red step for a test against a type that does not exist yet is the compile error (CS0246/CS0103) by construction and needs no run.
- `src/Darkraise` references only the BCL, has no native import (`CorePortabilityTests`), is `IsAotCompatible`, `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`: zero warnings, AOT and trimming analyzers included (R1, A17).
- `Darkraise.IO`, `Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` reference nothing in `Darkraise.Imaging` except `Darkraise.Imaging.Primitives.SizeI`, `Darkraise.Imaging.Primitives.RectI` and the `FileFormatException` family; never `TileFormat`, `DocumentLimits`, `Darkraise.Imaging.Color` or `Darkraise.Imaging.Formats.*` (A12). Code under `Formats` may reference the new namespaces, never the reverse.
- Every public type and member in those three namespaces carries a `<summary>` or `<inheritdoc>` (A18; the project suppresses CS1591, so the compiler will not remind you).
- Sample conventions (§3.2): samples wider than a byte are host byte order; `UInt16` is full range 0-65535; the well-known alpha formats are `Straight`; depth 8→16 multiplies by 257; 16→8 is `(v * 255 + 32767) / 65535`.
- Format ids are lower-case strings compared ordinally (`"png"`, `"bmp"`, `"gif"`, `"jpeg"`, `"tiff"`, `"webp"`); extensions are lower case with their dot.
- Regions are in stored pixel coordinates, before EXIF orientation. `ImageHeader` is final at `Begin`.
- A codec checks its token at least once per row or per block (a compressed block, or a band of at most 256 rows).
- Failure types: `MalformedFileException`, `ImageLimitExceededException`, `CodecUnavailableException`, `UnsupportedFormatException`, `CodecFaultException`, all `FileFormatException` subclasses in `Darkraise.Imaging` (Decision 10).
- No compatibility shims and no `[Obsolete]` forwarding: the 2.0 break replaces the old seam outright (Decision 5). A temporary bridge inside this branch is removed by the task that deletes the old seam.
- `docs/dforge/` is gitignored: `git add -f` every plan, spec and register file.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 characters, imperative, no attribution lines.
- C#: file-scoped namespaces, primary constructors where natural, collection expressions, nullable enabled, `ArgumentNullException.ThrowIfNull` on public entry points; `CancellationToken` last.
- Tests never create an HWND; WIC tests use the existing `Darkraise.Win32UI.Tests` patterns only.

## Contracts

**`Darkraise.IO`** (`src/Darkraise/IO/`)
- `public interface IByteSource : IDisposable { long Length { get; } int ReadAt(long offset, Span<byte> destination); }` — `ReadAt` returns fewer bytes only at the end, is thread-safe for concurrent reads; `ArgumentOutOfRangeException` for a negative offset; `ObjectDisposedException` after dispose.
- `public static class ByteSource { IByteSource FromMemory(ReadOnlyMemory<byte> memory); IByteSource FromFile(string path); IByteSource FromStream(Stream stream, long maxBufferedBytes); }` — `FromStream` on a non-seekable stream copies into one array and throws `ImageLimitExceededException` past `min(maxBufferedBytes, Array.MaxLength)`; a seekable stream is read under a lock with offset 0 at the position it had when wrapped. Disposing never disposes the caller's stream.
- `internal static class Crc32` moved from `Darkraise.Imaging.Formats.Dfp` (same members).

**`Darkraise.Imaging.Pixels`** (`src/Darkraise/Imaging/Pixels/`)
- Enums: `ColorModel { Gray, Rgb, Cmyk, YCbCr, Lab }`; `SampleType { UInt8, UInt16, Float16, Float32 }`; `AlphaMode { None, Straight, Premultiplied }`; `ChannelOrder { None, Rgb, Bgr }`; `PixelLayout { Interleaved, Planar }`; `ChromaSubsampling { Y420, Y422, Y444 }` (moved from `Darkraise.Imaging.Formats`, member order and names unchanged).
- `public readonly record struct PixelFormat` with constructor `PixelFormat(ColorModel colorModel, SampleType sampleType, AlphaMode alphaMode = AlphaMode.None, ChannelOrder channelOrder = ChannelOrder.None, bool alphaFirst = false, PixelLayout layout = PixelLayout.Interleaved, ChromaSubsampling? subsampling = null, bool inverted = false)`; properties of the same names (`Subsampling` nullable, `Inverted` meaning Adobe-style stored CMYK); `int ChannelCount`, `int PlaneCount`, `SizeI PlaneSize(int plane, int width, int height)`, `int BytesPerPixel(int plane)`, `int MinStride(int plane, int width)`; `ToString()` returns the well-known name (`"Rgba8"`) for a well-known format. Statics: `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8`, `Bgra16`, `RgbaHalf`, `RgbaFloat`, `Cmyk8`, `Cmyk16`, `YCbCr444Planar8`, `YCbCr422Planar8`, `YCbCr420Planar8`.
- `public static class PixelConverter { bool CanConvert(PixelFormat from, PixelFormat to); void ConvertRows(PixelFormat from, ReadOnlySpan<byte> source, int sourceStride, PixelFormat to, Span<byte> destination, int destinationStride, int width, int rows); }` — unsupported pairs throw `NotSupportedException` whose message contains `from.ToString()` and `to.ToString()`.
- `internal static class SampleDepth { ushort Expand8To16(byte v); byte Reduce16To8(ushort v); byte ScaleToByte(int value, int bits); }` — `ScaleToByte` maps 1/2/4-bit gray by ×255/×85/×17.
- `public sealed class PixelBuffer : IDisposable` — `static PixelBuffer Allocate(int width, int height, PixelFormat format)`; `static PixelBuffer Wrap(Memory<byte> memory, int width, int height, PixelFormat format, int stride)` (interleaved, non-owning); `int Width`, `int Height`, `PixelFormat Format`, `Memory<byte> GetPlane(int plane)`, `int GetStride(int plane)`, `Span<byte> GetRow(int plane, int y)`, `byte[]? IccProfile { get; set; }`, `int Orientation { get; set; }` (1-8, default 1, `ArgumentOutOfRangeException` otherwise). Allocation of a plane over `Array.MaxLength` bytes throws `ImageLimitExceededException` before allocating; members after `Dispose` throw `ObjectDisposedException`.

**`Darkraise.Imaging.Codecs`** (`src/Darkraise/Imaging/Codecs/`)
- `public sealed record ImageFormatInfo(string Id, string DisplayName, IReadOnlyList<string> MimeTypes, IReadOnlyList<string> Extensions)`.
- `[Flags] public enum CodecCapabilities { None = 0, Decode = 1, Encode = 2, NativeRegionDecode = 4, MultiFrameDecode = 8, MultiFrameEncode = 16 }`; `[Flags] public enum MetadataSupport { None = 0, IccProfile = 1, Exif = 2, Xmp = 4, Iptc = 8 }`.
- `public sealed record ImageInfo` with init properties `FormatId`, `Width`, `Height`, `PixelFormat`, `BitsPerSample`, `int? FrameCount`, `Orientation`, `byte[]? IccProfile`, `byte[]? Exif`, `byte[]? Xmp`, `byte[]? Iptc`.
- `public sealed record ImageHeader(SizeI Size, PixelFormat Format, int Orientation, byte[]? IccProfile, RectI Extent)`.
- `public interface IPixelSink { void Begin(ImageHeader header); void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride); }` — rows `Extent.Width` wide, `y` counted from `Extent.Top`, top-down per plane, no gaps.
- `public sealed record DecodeLimits` with init properties `int MaxWidth` 65,535, `int MaxHeight` 65,535, `long MaxPixels` 268,435,456, `int MaxFrames` 10,000, `long MaxDecompressedBytes` 2,147,483,648, `int MaxNestingDepth` 64, `long MaxInputBytes` 2,147,483,648; `static DecodeLimits Default`; `internal void CheckImage(int width, int height)` throwing `ImageLimitExceededException`.
- `public sealed record DecodeRequest { int Frame (0); RectI? Region (null); DecodeLimits Limits (DecodeLimits.Default); }`.
- `public sealed record ImageMetadata(byte[]? IccProfile = null, byte[]? Exif = null, byte[]? Xmp = null, byte[]? Iptc = null)`; `public record EncoderOptions { ImageMetadata? Metadata { get; init; } }`; `public sealed record EncodeFrame(PixelBuffer Buffer, TimeSpan Delay = default)`.
- `public interface IImageCodec` — `ImageFormatInfo Format`, `CodecCapabilities Capabilities`, `IReadOnlyList<PixelFormat> EncodeFormats`, `MetadataSupport MetadataSupport`, `int SniffLength` (≤ 4096), `bool Sniff(ReadOnlySpan<byte> header)`, `bool SniffWithHint(ReadOnlySpan<byte> header, string extension) => false`, `ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)`, `ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)`, `PixelBuffer DecodeRegion(IByteSource source, int frame, RectI region, DecodeLimits limits, CancellationToken cancellationToken)` (default method: `Decode` with `Region` set into a `RegionSink`), `void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken cancellationToken)`. Out-of-capability members throw `NotSupportedException`; a frame outside `EncodeFormats` throws `ArgumentException` naming the accepted formats; more than one frame without `MultiFrameEncode` throws `ArgumentException`. An encoder that writes an EXIF block sets tag 0x0112 to the frame's `Orientation`.
- Sinks: `public sealed class BufferSink : IPixelSink, IDisposable { PixelBuffer TakeBuffer(); }`; `public sealed class RegionSink(RectI region) : IPixelSink, IDisposable { PixelBuffer TakeBuffer(); }`; `public sealed class ConvertingSink : IPixelSink` with constructors `(IPixelSink inner, PixelFormat target)` and `(IPixelSink inner, Func<PixelFormat, PixelFormat> selectTarget)` — equal formats pass the caller's span through untouched; an unsupported pair throws `CodecUnavailableException` from `Begin`.
- `internal static class CodecBuffers { [ThreadStatic] internal static Action<int>? AcquiredForTests; byte[] Rent(int length); void Return(byte[] buffer); byte[] Allocate(int length); }` — every buffer a codec or shared sink rents or allocates goes through it and reports its length.
- `public static class CodecPriority { public const int Default = 0; public const int SystemFallback = -100; }`.
- `public sealed class CodecRegistryBuilder { CodecRegistryBuilder Add(IImageCodec codec, int priority = CodecPriority.Default); CodecRegistry Build(); }` — `Add` throws `ArgumentException` for a format id that is not lower case.
- `public sealed class CodecRegistry` — `static CodecRegistry CreateDefault()` (PNG, BMP, GIF at 0); `CodecRegistryBuilder ToBuilder()`; `IReadOnlyList<IImageCodec> Codecs` (resolution order: priority descending, then add order); `ImageFormatInfo? Detect(IByteSource source, string? extensionHint = null)`; `IImageCodec? Find(string formatId, CodecCapabilities needed)`; `ImageInfo Identify(IByteSource source, DecodeLimits? limits = null, string? extensionHint = null, CancellationToken cancellationToken = default)`; `ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, string? extensionHint = null, CancellationToken cancellationToken = default)`; `PixelBuffer DecodeToBuffer(IByteSource source, int frame = 0, DecodeLimits? limits = null, PixelFormat? target = null, string? extensionHint = null, CancellationToken cancellationToken = default)`; `PixelBuffer DecodeRegion(IByteSource source, int frame, RectI region, DecodeLimits? limits = null, string? extensionHint = null, CancellationToken cancellationToken = default)`; `void Encode(string formatId, IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken cancellationToken = default)`.
- `internal static class KnownSignatures { string? Match(ReadOnlySpan<byte> header); const int Length = 32; }` — names `"jpeg"`, `"tiff"`, `"gif"`, `"webp"`, `"bmp"`, `"png"`, `"heif"`, `"avif"`, `"jxl"`, `"psd"`.
- In `Darkraise.Imaging` (`FileFormatException.cs`): `public sealed class ImageLimitExceededException(string message) : FileFormatException(message)`; `public sealed class CodecFaultException(string formatId, Exception inner) : FileFormatException` with `string FormatId`, message naming the id.

**Codecs** — `Darkraise.Imaging.Codecs.Png.PngCodec` (id `png`, `.png`, `image/png`; Decode, Encode; encodes `Rgba8`, `Rgba16`, `Bgra8`, `Bgra16`; `MetadataSupport.None`; `SniffLength` 8) with `PngEncoderOptions : EncoderOptions`; `Darkraise.Imaging.Codecs.Bmp.BmpCodec` (id `bmp`, `.bmp`, `image/bmp`; Decode; emits `Bgra8`; `SniffLength` 2); `Darkraise.Imaging.Codecs.Gif.GifCodec` (id `gif`, `.gif`, `image/gif`; Encode, MultiFrameEncode; encodes `Bgra8`; `SniffLength` 4) with `GifEncoderOptions : EncoderOptions { bool LoopForever (true); bool Dither (false) }`. Every codec has a public parameterless constructor and is stateless.

**Editor bridge** — `internal sealed class TileRasterSink : IRasterSink, IPixelSink, IDisposable` gains `Begin(ImageHeader)` (only interleaved `Bgra8`/`Bgra16`, plane 0) and `internal IPixelSink AsCodecSink()` returning a `ConvertingSink` whose target is `Bgra16` when the source `SampleType` is `UInt16` and `Bgra8` otherwise.

## Assumptions (evidence)

- No build or test runs on the dev host; CI runs `ci.yml` (windows-latest: core, win32ui, editor; Timing excluded) and `portable-tests.yml` (ubuntu-latest, macos-latest; Timing and Corpus excluded) on push to `feat/**` — `.dforge/handoff/latest.md` and `.github/workflows/*.yml`, read 2026-11-24. `gh run list --commit` may print nothing for a few seconds after the push; rerun it until it prints an id.
- Pushing the branch is consented: spec Decisions, "Early CI: every task" (owner, 2026-11-24). The Task check line is not a fast local check, because none can exist here; plan-lint's rule-4 wording does not fit this host.
- The slice timing test carries no `Category=Timing` trait (`ci.yml` excludes that trait) and asserts only on the Windows job (`Assert.SkipUnless(OperatingSystem.IsWindows(), …)`, the pattern of `SettingsStoreTests.cs:91`): the spec's "one CI job", and the editor's platform. Task 28 deletes it with the old PNG decoder — `.github/workflows/ci.yml` (`runs-on: windows-latest`, `--exclude-trait Category=Timing`), read 2026-11-24.
- That a shared `windows-latest` runner times best-of-10 within the 10% bound's noise is unverified — Task 7 verifies it: a miss is re-run once on the same commit (`gh run rerun --failed`) before it counts as a miss, so one noisy run does not stop Part 1.
- `PngDecoderTests` holds an independent `Expected(...)` oracle of today's decoder output, worked out from the PNG specification — `private static byte[] Expected(` at `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs:29`; Task 28 makes it `internal static` and A3's comparison moves onto it when the old decoder is deleted.
- `PngDecoder.BufferAcquiredForTests` is today's buffer hook — `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs:20`; `CodecBuffers.AcquiredForTests` replaces it for the codec module.
- A8's fixture set is the generated codec fixtures (`PngFixture.EveryTypeDepthAndInterlace()`, `PngFixture.TransparencyVariants()`, the `BmpDecoderTests` builders), not the 53 verification goldens under 64 KiB, whose every-truncation sweep would be about 1.5 million decodes — `find tests/assets/verification` run 2026-11-24. §3.7 names "the existing PNG and BMP test images, plus generated images".
- `ImageLimitExceededException` and `CodecFaultException` do not exist yet; a limit breach is `MalformedFileException` today — `src/Darkraise/Imaging/FileFormatException.cs`, read 2026-11-24.
- `DocumentLimits.MaxAxisPixels` is 32,768 and `MaxTotalPixels` 200,000,000 — `src/Darkraise/Imaging/Documents/DocumentLimits.cs`.
- `EngineOptions.Codecs` is today `IReadOnlyList<IImageCodecPlugin>?`; `SystemCodecs`, `WebPEncoder`, `WebPUnavailableNote` and `RawDecoder` sit beside it — `src/Darkraise/Imaging/EngineOptions.cs:21-27`.
- Where WIC's App1 `SaveEx` output starts (`Exif\0\0` or the byte-order mark) is unverified — Task 19 verifies it and strips the prefix at the boundary.
- `darkfoto` and `darkraise-modder` are not checked out under `/root/repositories` (`ls`, 2026-11-24); only `darkhold` is. Task 30 records the consumer changes for them as release notes rather than editing them.
- No task scores coupling 3: 2.0 is unreleased (Decision 5), so a public signature this branch changes has no consumer outside the branch's own later tasks; consumers adapt at 2.0 (§3.6).

## Task index

1. Pixel format descriptor
2. Pixel converter and sample depth
3. Byte sources
4. Codec contract and the converting sink
5. PNG internals into the codec module
6. PNG codec identify and decode
7. Editor PNG open through the codec, timed
8. Buffer sink
9. Region decode
10. PNG codec encode
11. BMP codec
12. GIF codec encode
13. Codec robustness sweep
14. Registry builder, resolution and detection
15. Registry operations, limits and fault wrapping
16. Module boundary architecture test
17. API documentation and the README sample
18. Epub moves to Documents
19. WIC decode codecs
20. WIC encode codecs and the store query
21. Document sniffing and raw outside the registry
22. Host test codecs
23. Open and place through the registry
24. Export through the registry
25. Export settings carry format ids
26. Editor export dialogs on format ids
27. Direct PNG callers onto the codec
28. Old PNG decoder and encoder removed
29. Old decode seam deleted
30. Old encode seam deleted and its absence pinned
31. Documentation and consumer notes

---

# Part 1 — portable module beside the old seam

### Task 1: Pixel format descriptor

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/PixelFormat.cs` (with the enums of Contracts)
- Move: `ChromaSubsampling` from `src/Darkraise/Imaging/Formats/EncodeOptions.cs` to `src/Darkraise/Imaging/Pixels/ChromaSubsampling.cs` (namespace `Darkraise.Imaging.Pixels`), adding `using Darkraise.Imaging.Pixels;` wherever it is used (`rg -l ChromaSubsampling src tests` — core, Win32UI, editor, benchmarks, tests)
- Test: `tests/Darkraise.Tests/Imaging/Pixels/PixelFormatTests.cs`

**Interfaces:**
- Produces: Contracts › `Darkraise.Imaging.Pixels` enums and `PixelFormat`.

**Items:** 2
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `PixelFormatTests.cs::WellKnownFormats_ReportTheirGeometry` (unit, theory over all 17 statics at width 5, height 3): asserts `ChannelCount`, `PlaneCount`, every `PlaneSize`, `BytesPerPixel` and `MinStride` against a literal table — e.g. `Rgba16` 4 channels, 1 plane, 8 bytes, stride 40; `GrayAlpha8` 2, 1, 2, 10; `RgbaFloat` 4, 1, 16, 80; `Cmyk8` 4, 1, 4, 20; `YCbCr420Planar8` 3 channels, 3 planes, Y 5×3, chroma 3×2, 1 byte each, chroma stride 3; `YCbCr422Planar8` chroma 3×3; `YCbCr444Planar8` chroma 5×3; fails today because `PixelFormat` does not exist.
- `PixelFormatTests.cs::MeaninglessCombinations_Throw` (unit, theory): `ArgumentException` for channel order `Rgb` on `Gray`, `ChannelOrder.None` on `Rgb`, `alphaFirst` without alpha, `alphaFirst` on `Gray`, subsampling on `Interleaved`, `Planar` `YCbCr` without subsampling, subsampling on a non-`YCbCr` model, alpha on planar `YCbCr`, `inverted` on a non-`Cmyk` model; fails today (no type).
- `PixelFormatTests.cs::ToString_NamesAWellKnownFormat` (unit): `PixelFormat.Bgra16.ToString() == "Bgra16"` and `new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Bgr) == PixelFormat.Bgra8`; fails today (no type).
- `PixelFormatTests.cs::ChromaSubsampling_KeepsItsJsonNames` (unit): `Enum.GetNames<ChromaSubsampling>()` equals `["Y420", "Y422", "Y444"]` in that order, so preset JSON keeps its values; fails today because the enum is in `Darkraise.Imaging.Formats`.

- [ ] **Step 2: Run test to verify it fails**

Run: none — a test against a type that does not exist fails to compile (Global Constraints).
Expected: CS0246 `PixelFormat`.

- [ ] **Step 3: Implement**

1. `PixelFormat` as a readonly record struct over the eight constructor parameters; validation in the constructor per Step 1's list. Planar is valid only for `YCbCr` in this epic and requires a subsampling.
2. `ChannelCount` = model channels (Gray 1, Rgb 3, Cmyk 4, YCbCr 3, Lab 3) + 1 when `AlphaMode != None`. `PlaneCount` = 3 for planar YCbCr, else 1. Sample bytes: 1, 2, 2, 4. Plane 0 interleaved `BytesPerPixel` = channels × sample bytes; planar planes = sample bytes. Chroma `PlaneSize`: 422 → `((w + 1) / 2, h)`, 420 → `((w + 1) / 2, (h + 1) / 2)`. `MinStride(plane, width)` = plane width × `BytesPerPixel(plane)`, `checked`. A plane index outside `[0, PlaneCount)` throws `ArgumentOutOfRangeException`.
3. Statics: gray/rgb families `UInt8`/`UInt16`; `Rgba*` = `Rgb` order, `Bgra*` = `Bgr` order, alpha last, `Straight`; `RgbaHalf`/`RgbaFloat` straight; `Cmyk8/16` not inverted.
4. `ToString()` returns the static's name for the 17 well-known values, else a `ColorModel/SampleType/AlphaMode/...` description.
5. Move `ChromaSubsampling` (members in today's order) and fix the usings; no behaviour changes elsewhere.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on all three CI jobs; the whole solution builds (the usings sweep reached Win32UI, editor and benchmarks).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels src/Darkraise/Imaging/Formats/EncodeOptions.cs tests/Darkraise.Tests/Imaging/Pixels
git add -u
git commit -m "feat(pixels): add the pixel format descriptor"
```

### Task 2: Pixel converter and sample depth

**Files:**
- Create: `src/Darkraise/Imaging/Pixels/PixelConverter.cs`, `src/Darkraise/Imaging/Pixels/SampleDepth.cs`
- Modify: `src/Darkraise/Imaging/Color/DepthMath.cs` (`Expand8To16` and `Reduce16To8` delegate to `SampleDepth`)
- Test: `tests/Darkraise.Tests/Imaging/Pixels/PixelConverterTests.cs`

**Interfaces:**
- Consumes: Contracts › `PixelFormat`.
- Produces: Contracts › `PixelConverter`, `SampleDepth`.

**Items:** 2
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `PixelConverterTests.cs::SupportedPairs_ConvertBitExactly` (unit, theory over every source in {`Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8`, `Bgra16`} × target in {`Bgra8`, `Bgra16`, `Rgba8`, `Rgba16`}): a 3×2 source holding the samples 0, 1, 127, 128, 254, 255 (8-bit) or 0, 1, 32767, 32768, 65534, 65535 (16-bit) with source and destination strides 4 bytes wider than `MinStride`, asserts every destination pixel equals the expectation computed in the test by §3.2 (gray replicated to R, G, B; missing alpha = max; ×257; `(v * 255 + 32767) / 65535`) and the stride padding bytes are untouched; fails today because `PixelConverter` does not exist.
- `PixelConverterTests.cs::UnsupportedPairs_ThrowNamingBothFormats` (unit, theory: `Rgba8`→`Gray8`, `Bgra8`→`GrayAlpha8`, a premultiplied `Rgba8`→`Bgra8`, `Bgra8`→ premultiplied `Bgra8`, `Cmyk8`→`Bgra8`, `YCbCr420Planar8`→`Rgba8`, `Rgba8`→`RgbaFloat`): asserts `NotSupportedException` whose message contains both formats' `ToString()`, and `CanConvert` is false; fails today (no type).
- `PixelConverterTests.cs::SampleDepth_ScalesLowBitGray` (unit): `ScaleToByte(1, 1) == 255`, `ScaleToByte(2, 2) == 170`, `ScaleToByte(9, 4) == 153`, `Reduce16To8(32896) == 128`, `Expand8To16(255) == 65535`; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0103/CS0246 `PixelConverter`.

- [ ] **Step 3: Implement**

1. `CanConvert`: true exactly for the 40 pairs above (including identity pairs among them). `ConvertRows` validates `CanConvert` first, then per row reads source samples (host byte order through `BinaryPrimitives`/`MemoryMarshal`), maps channels and depth, writes the target; scalar code only.
2. `SampleDepth` holds the two formulas and the low-bit scale; `DepthMath`'s two methods call it so the editor and the codecs share one definition.
3. No conversion out of `Cmyk`, `YCbCr`, `Lab`, float, premultiplied or into gray.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS; existing `DepthMath` tests stay green.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Pixels src/Darkraise/Imaging/Color/DepthMath.cs tests/Darkraise.Tests/Imaging/Pixels
git commit -m "feat(pixels): add the scalar pixel converter"
```

### Task 3: Byte sources

**Files:**
- Create: `src/Darkraise/IO/IByteSource.cs`, `src/Darkraise/IO/ByteSource.cs` (the three adapters as private nested or internal sealed classes)
- Modify: `src/Darkraise/Imaging/FileFormatException.cs` (add `ImageLimitExceededException`)
- Test: `tests/Darkraise.Tests/IO/ByteSourceTests.cs`

**Interfaces:**
- Produces: Contracts › `Darkraise.IO` `IByteSource`, `ByteSource`; `ImageLimitExceededException`.

**Items:** 2
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ByteSourceTests.cs::EveryAdapter_ReadsTheSameBytes` (unit, theory over memory, file, seekable `MemoryStream`, non-seekable wrapper stream): over a 10,000-byte pseudo-random payload, asserts `Length == 10000`, `ReadAt(0, 10000-byte span)` returns 10000 and equals the payload, `ReadAt(9990, 64-byte span)` returns 10 with the last 10 bytes, `ReadAt(10000, span)` returns 0, and `ReadAt(-1, span)` throws `ArgumentOutOfRangeException`; fails today because `ByteSource` does not exist.
- `ByteSourceTests.cs::SeekableStream_OffsetZeroIsTheWrapPosition` (unit): a `MemoryStream` positioned at 100 gives `Length == payload.Length - 100` and `ReadAt(0)` returns payload byte 100; fails today (no type).
- `ByteSourceTests.cs::NonSeekableStream_PastItsCap_ThrowsImageLimitExceeded` (unit): `FromStream(nonSeekable(10000 bytes), maxBufferedBytes: 9999)` throws `ImageLimitExceededException`, and the same with cap 10000 succeeds; fails today (no type).
- `ByteSourceTests.cs::ConcurrentReads_AreConsistent` (unit, file and seekable stream): 8 tasks × 1,000 random `ReadAt` calls each compare against the payload with no mismatch; fails today (no type).
- `ByteSourceTests.cs::Dispose_ReleasesOnlyWhatTheAdapterOpened` (unit): after disposing a `FromStream` source the caller's stream is still readable (`CanRead`), after disposing `FromFile` the file can be deleted, and `ReadAt` on any disposed source throws `ObjectDisposedException`; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0103 `ByteSource`.

- [ ] **Step 3: Implement**

1. Memory adapter: slices the memory; dispose only flags.
2. File adapter: `File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess)` and `RandomAccess.Read`/`GetLength`; no shared position, so no lock.
3. Stream adapter: `ArgumentNullException`/`ArgumentOutOfRangeException` (cap ≤ 0); seekable → remember `stream.Position` as the base, `Length = stream.Length - base`, `ReadAt` seeks and reads under a private lock; non-seekable → copy into one growing array, throwing `ImageLimitExceededException` as soon as the copy would pass `min(cap, Array.MaxLength)`, then behave as memory.
4. `ImageLimitExceededException(string message) : FileFormatException(message)`, sealed, beside `MalformedFileException`.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on all three jobs.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/IO src/Darkraise/Imaging/FileFormatException.cs tests/Darkraise.Tests/IO
git commit -m "feat(io): add random-access byte sources"
```

### Task 4: Codec contract and the converting sink

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/IImageCodec.cs`, `IPixelSink.cs`, `ImageHeader.cs`, `ImageInfo.cs`, `ImageFormatInfo.cs`, `CodecCapabilities.cs`, `MetadataSupport.cs`, `DecodeLimits.cs`, `DecodeRequest.cs`, `EncodeFrame.cs`, `EncoderOptions.cs`, `ImageMetadata.cs`, `CodecBuffers.cs`, `ConvertingSink.cs` (all under `src/Darkraise/Imaging/Codecs/`)
- Create: `src/Darkraise/Imaging/Pixels/PixelBuffer.cs` (`DecodeRegion` and `EncodeFrame` name it, so it precedes them)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/ConvertingSinkTests.cs`, `tests/Darkraise.Tests/Imaging/Codecs/DecodeLimitsTests.cs`, `tests/Darkraise.Tests/Imaging/Pixels/PixelBufferTests.cs`

**Interfaces:**
- Consumes: Contracts › `PixelFormat`, `PixelConverter`, `IByteSource`, `ImageLimitExceededException`.
- Produces: Contracts › `PixelBuffer`, and every `Darkraise.Imaging.Codecs` declaration except `DecodeRegion`'s default body (it arrives in Task 9; declare it here throwing `NotSupportedException` until then), the sinks other than `ConvertingSink`, the registry and `KnownSignatures`.

**Items:** 2
**Depends on:** Task 2, Task 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ConvertingSinkTests.cs::EqualFormats_PassTheSameSpanThrough` (unit): a `ConvertingSink(recorder, PixelFormat.Bgra8)` given a `Bgra8` header forwards the header unchanged and, for one `WriteRows`, the recorder sees a span whose `MemoryMarshal.GetReference` is the caller's and the same stride; fails today because `ConvertingSink` does not exist.
- `ConvertingSinkTests.cs::DifferentFormats_ConvertRows` (unit): `Gray16` rows into `ConvertingSink(recorder, f => f.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8)` reach the recorder as `Bgra16` with a header whose `Format` is `Bgra16` and the other header fields unchanged, pixels as `PixelConverter` gives; fails today (no type).
- `ConvertingSinkTests.cs::UnsupportedPair_ThrowsCodecUnavailableFromBegin` (unit): `Cmyk8` header into a `Bgra8` target throws `CodecUnavailableException` whose message names `Cmyk8` and `Bgra8`, and the recorder saw no call; fails today (no type).
- `DecodeLimitsTests.cs::Default_HoldsTheSpecValues` (unit): asserts the seven values of Contracts › `DecodeLimits`; fails today (no type).
- `DecodeLimitsTests.cs::CheckImage_RefusesEachLimit` (unit, theory: width 65,536; height 65,536; 16,385 × 16,385 pixels): `ImageLimitExceededException`; 16,384 × 16,384 passes; fails today (no type).
- `PixelBufferTests.cs::Allocate_GivesOneRowSpanPerPlane` (unit): `Allocate(5, 3, YCbCr420Planar8)` has 3 planes, `GetRow(1, 1).Length == 3`, strides ≥ `MinStride`; `Allocate(5, 3, Rgba16).GetRow(0, 2).Length == 40`; fails today because `PixelBuffer` does not exist.
- `PixelBufferTests.cs::Dispose_ThenUse_Throws` (unit): after `Dispose`, `GetRow`, `GetPlane`, `Width` throw `ObjectDisposedException`; fails today (no type).
- `PixelBufferTests.cs::Wrap_SharesAndNeverReleasesTheCallersMemory` (unit): writing through `Wrap(array, 4, 2, Bgra8, 20).GetRow(0, 1)` changes `array[20]`, and after `Dispose` the array is unchanged and still usable; fails today (no type).
- `PixelBufferTests.cs::APlaneOverArrayMaxLength_IsRefusedBeforeAllocating` (unit): `Allocate(65535, 65535, RgbaFloat)` throws `ImageLimitExceededException` and `CodecBuffers.AcquiredForTests` saw nothing; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `ConvertingSink`.

- [ ] **Step 3: Implement**

1. The declarations of Contracts, each with its `<summary>`. `IImageCodec.SniffWithHint` default returns false.
2. `ConvertingSink.Begin` picks the target; equal → pass-through mode; `PixelConverter.CanConvert` false → `CodecUnavailableException($"No conversion from {from} to {to}.")`; else forwards `header with { Format = target }` and converts each `WriteRows` call through a band buffer rented from `CodecBuffers` (sized to the call's rows) before forwarding with the target's `MinStride`. Planar sources are unsupported pairs.
3. `CodecBuffers` wraps `ArrayPool<byte>.Shared` and `GC.AllocateUninitializedArray`, invoking `AcquiredForTests` with each length.
4. `PixelBuffer` owns one `CodecBuffers.Rent` per plane (tight stride = `MinStride`), returns them on `Dispose`; `Wrap` holds the caller's memory and a non-owning flag; size checks (`long` arithmetic) before renting.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Pixels/PixelBuffer.cs tests/Darkraise.Tests/Imaging/Codecs tests/Darkraise.Tests/Imaging/Pixels
git commit -m "feat(codecs): add the codec contract and sink"
```

### Task 5: PNG internals into the codec module

**Files:**
- Move: `src/Darkraise/Imaging/Formats/Png/PngChunkReader.cs` and `PngFilters.cs` to `src/Darkraise/Imaging/Codecs/Png/` (namespace `Darkraise.Imaging.Codecs.Png`, still `internal`); `src/Darkraise/Imaging/Formats/Dfp/Crc32.cs` to `src/Darkraise/IO/Crc32.cs` (namespace `Darkraise.IO`)
- Modify: `src/Darkraise/Imaging/Formats/Png/PngChunkReader.cs` (read an `IByteSource`, before the move), `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`, `PngEncoder.cs`, the Crc32 users (`rg -l "Crc32\." src tests`) and the moved tests' usings
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngChunkReaderTests.cs` (extended)

**Interfaces:**
- Consumes: Contracts › `IByteSource`, `ByteSource.FromMemory`, `DecodeLimits`.
- Produces: `internal static PngFile PngChunkReader.Read(IByteSource source, bool readImageData)`; `PngFile.ImageData` becomes `IReadOnlyList<(long Offset, int Length)>` (IDAT payload ranges in the source), `PngFile.Exif`/`Xmp`/`IccProfile`/`Palette`/`Transparency`/`Header` unchanged; `Crc32` at Contracts › `Darkraise.IO`.

**Items:** 2
**Depends on:** Task 3, Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `PngChunkReaderTests.cs::Read_WithoutImageData_ReadsNoIdatBytes`**

- `PngChunkReaderTests.cs::Read_WithoutImageData_ReadsNoIdatBytes` (unit): a counting `IByteSource` over a PNG with three IDAT chunks of 40,000 bytes each and an iCCP chunk; `Read(source, readImageData: false)` returns the header and ICC profile, and the total bytes requested through `ReadAt` is under 2,000; `Read(source, true)` reports three ranges whose lengths sum to 120,000; fails today because `Read` takes `ReadOnlyMemory<byte>`.

- [ ] **Step 2: Run test to verify it fails**

Run: none — the new signature does not exist (CS1503).
Expected: compile error.

- [ ] **Step 3: Implement**

1. `git mv` the three files; change namespaces; update every `using`.
2. `PngChunkReader.Read(IByteSource, bool readImageData)`: walk chunks by reading each 8-byte header through `ReadAt`; read payloads only for IHDR, PLTE, tRNS, iCCP, eXIf, iTXt/zTXt/tEXt it reads today, and record IDAT payload ranges without reading them; CRCs are checked for the chunks it reads, exactly as today. Chunk-length and truncation errors stay `MalformedFileException` with today's messages.
3. `PngDecoder.Decode(ReadOnlyMemory<byte> file, …)` wraps the memory in `ByteSource.FromMemory` and streams IDAT through a stream over the recorded ranges; its behaviour and public surface are unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, including every existing `PngChunkReaderTests`, `PngDecoderTests`, `PngEncoderTests`, `Crc32Tests` and `Dfp*` test unchanged.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Codecs/Png src/Darkraise/IO src/Darkraise/Imaging/Formats tests/Darkraise.Tests
git commit -m "refactor(png): move png internals to codecs"
```

### Task 6: PNG codec identify and decode

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Png/PngCodec.cs`, `src/Darkraise/Imaging/Codecs/Png/PngNativeRows.cs` (unpacks an unfiltered scanline into the native format)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngCodecDecodeTests.cs`

**Interfaces:**
- Consumes: Contracts › contract types, `PngChunkReader.Read` (Task 5), `SampleDepth`, `ConvertingSink`.
- Produces: Contracts › `PngCodec` (`Format`, `Capabilities`, `Sniff`, `Identify`, `Decode`). `Capabilities = Decode` here, so `Encode` is outside its capabilities and throws `NotSupportedException` until Task 10 adds it.

**Items:** 2
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `PngCodecDecodeTests.cs::Decode_EmitsTheNativeFormat` (unit, theory over `PngFixture.EveryTypeDepthAndInterlace()` and `PngFixture.TransparencyVariants()`): asserts the header format is gray 1/2/4/8 → `Gray8`, gray 16 → `Gray16`, gray + tRNS → `GrayAlpha8`/`GrayAlpha16`, RGB 8/16 → `Rgb8`/`Rgb16`, RGB + tRNS → `Rgba8`/`Rgba16`, gray-alpha → `GrayAlpha*`, RGBA → `Rgba*`, palette → `Rgb8`, palette with transparency → `Rgba8`; `ImageInfo.BitsPerSample` is the IHDR depth; `Orientation` is 1; fails today because `PngCodec` does not exist.
- `PngCodecDecodeTests.cs::Decode_ConvertedToBgra_EqualsTheCurrentDecoder` (unit, same theory, A3): decoding through `ConvertingSink(MemoryPixelSink, f => f.SampleType == SampleType.UInt16 ? Bgra16 : Bgra8)` gives bytes equal to `PngDecoder.Decode` into `MemoryRasterSink`, including tRNS-keyed gray at ≤ 8 bits zeroed and 16-bit gray and RGB keeping their colour with alpha 0; fails today (no type).
- `PngCodecDecodeTests.cs::Identify_A256MegapixelPng_AllocatesUnderOneMebibyte` (unit, A2): a 16000×16000 1-bit gray PNG built with `PngFixture` carrying iCCP, eXIf and an XMP iTXt totalling under 64 KiB, read through `ByteSource.FromMemory`; after one warm-up call, `GC.GetAllocatedBytesForCurrentThread()` grows by less than 1,048,576 across `Identify`, which returns 16000, 16000, `Gray8`, `BitsPerSample` 1, `FrameCount` 1, orientation 1 and the exact ICC, EXIF and XMP bytes; fails today (no type).
- `PngCodecDecodeTests.cs::DeclaredSizeOverTheLimits_FailsBeforeAllocating` (unit, A7 PNG): IHDRs declaring 65,536 × 1, 1 × 65,536 and 20,000 × 20,000 throw `ImageLimitExceededException` from `Identify` and `Decode`, and `CodecBuffers.AcquiredForTests` saw no buffer larger than 64 KiB; fails today (no type).
- `PngCodecDecodeTests.cs::Sniff_IsContentOnly` (unit): true for the 8-byte signature, false for 7 bytes of it and for a JPEG header; fails today (no type).

`MemoryPixelSink` is a new test helper in `tests/Darkraise.Imaging.Testing/MemoryPixelSink.cs`: records the header and gathers plane 0 rows into one tight array.

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `PngCodec`.

- [ ] **Step 3: Implement**

1. `Identify`: `PngChunkReader.Read(source, false)`, `limits.CheckImage` before anything sized from IHDR, map the native format per Step 1, return `ImageInfo` with `FrameCount` 1 and the ancillary blocks; nothing proportional to the pixel count is allocated.
2. `Decode`: `Read(source, true)`, check limits, `sink.Begin` with `Extent` = the whole image, inflate IDAT through a stream that reads the recorded ranges with `ReadAt`, unfilter with `PngFilters`, unpack with `PngNativeRows` into a band of at most 256 rows rented from `CodecBuffers`, `WriteRows(0, …)` per band, `ThrowIfCancellationRequested` per band and per Adam7 pass. Adam7 keeps today's even-row strategy in the native format. `MaxDecompressedBytes` bounds the expected inflated size before inflating. Truncated/corrupt zlib → `MalformedFileException` as today.
3. tRNS rule (§3.6): keyed gray ≤ 8 bits → gray 0, alpha 0; keyed 16-bit gray and RGB keep colour, alpha 0; the key is compared at full depth before any scaling.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on all three jobs.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Png tests/Darkraise.Imaging.Testing/MemoryPixelSink.cs tests/Darkraise.Tests/Imaging/Codecs/Png
git commit -m "feat(png): decode png through the codec contract"
```

### Task 7: Editor PNG open through the codec, timed

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs` (also `IPixelSink`), `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs` (the PNG branch of `DecodeToSurfaceAsync`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/SliceTimingTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/TileRasterSinkTests.cs` (extended)

**Interfaces:**
- Consumes: Contracts › `PngCodec`, `ConvertingSink`, `ByteSource.FromMemory`.
- Produces: Contracts › Editor bridge (`TileRasterSink.Begin(ImageHeader)`, `AsCodecSink()`).

**Items:** 2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `TileRasterSinkTests.cs::CodecSink_GivesTheSameSurfaceAsTheRasterPath` (unit): an `Rgb8` 300×300 image and an orientation-6 `Bgra8` header fed through `AsCodecSink()` complete to a surface whose pixels equal those of the same rows fed as `Bgra8` through `IRasterSink.Begin(size, Bgra8, orientation)`; fails today because `TileRasterSink` does not implement `IPixelSink`.
- `SliceTimingTests.cs::PngOpen_ThroughTheCodec_IsWithinTenPercent` (integration, riskiest assumption): a 6000×4000 `Rgba8` PNG of a deterministic gradient-plus-noise image is decoded into a fresh `TileRasterSink` on a test `TileStore` 10 times by each path, alternating old (`PngDecoder.Decode` into the sink) and new (`PngCodec.Decode` into `sink.AsCodecSink()`), each run including `Complete` and releasing the tiles; on Windows only (skipped elsewhere), asserts `bestNew <= bestOld * 1.10` and writes both best times to the test output; fails today (no `AsCodecSink`).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS1061 `AsCodecSink`.

- [ ] **Step 3: Implement**

1. `TileRasterSink.Begin(ImageHeader)`: refuse anything but interleaved `Bgra8`/`Bgra16` (`ArgumentException`), map to the same state today's `Begin(SizeI, TileFormat, int)` sets (`DocumentLimits.CheckDimensions` kept), orientation from the header. `WriteRows(int plane, …)` requires plane 0 and forwards to today's `WriteRows`. `AsCodecSink()` per Contracts.
2. `DecodeToSurfaceAsync`'s PNG branch: `new PngCodec().Decode(ByteSource.FromMemory(bytes), new DecodeRequest(), sink.AsCodecSink(), ct)`, mapping the returned `ImageInfo.IccProfile`, `Exif`, `Xmp` into the existing `HardenedDecode` (`IccProfile`, `new MetadataBlocks(info.Exif, info.Xmp)`). `PngDecoder` stays for its other callers and the timing test.
3. On a timing miss, re-run the failed Windows job once on the same commit; a second miss is the miss. Do not tune blindly: run `scripts/auto-run decision add --id slice-timing --question "PNG open through IPixelSink + ConvertingSink is <x>% slower than today (best of 10, <job>): accept, or redesign the sink path?"` and stop before Task 8 (spec: a miss goes to the owner before the rest of plan 1).

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, and every existing PNG open test (`BuiltInCodecOpenTests`, `OpenAsyncTests`, `PlacedSourceLoaderTests`, `EmbeddedIccTests`, `OrientationTests`) passes unchanged; record both best times from the Windows job's log in the ledger.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Formats tests/Darkraise.Tests/Imaging
git commit -m "feat(editor): open png through the codec sink"
```

### Task 8: Buffer sink

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/BufferSink.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/BufferSinkTests.cs`

**Interfaces:**
- Consumes: Contracts › `PixelFormat`, `PixelBuffer`, `IPixelSink`, `ImageHeader`, `CodecBuffers`.
- Produces: Contracts › `BufferSink`.

**Items:** 2
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `BufferSinkTests.cs::BufferSink_FillsTheExtent` (unit): a header with `Extent` (2, 3, 4, 5) and four `WriteRows` calls of mixed row counts yield a 4×5 buffer equal to the rows written, carrying the header's orientation and ICC; fails today because `BufferSink` does not exist.
- `BufferSinkTests.cs::APlaneOverArrayMaxLength_IsRefusedBeforeAllocating` (unit): a `BufferSink` given a 65535×65535 `RgbaFloat` header throws `ImageLimitExceededException` from `Begin` and `CodecBuffers.AcquiredForTests` saw nothing; fails today (no type).
- `BufferSinkTests.cs::TakeBuffer_HandsOverOnce` (unit): a second `TakeBuffer` throws `InvalidOperationException`; disposing the sink after `TakeBuffer` leaves the taken buffer usable; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `BufferSink`.

- [ ] **Step 3: Implement**

`BufferSink.Begin` allocates a buffer of the `Extent` size in the header format through `PixelBuffer.Allocate` and copies the header's orientation and ICC onto it; `WriteRows` copies rows by plane; `TakeBuffer` hands over ownership (calling it twice throws `InvalidOperationException`); `Dispose` disposes a buffer not taken.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs tests/Darkraise.Tests/Imaging/Codecs
git commit -m "feat(codecs): add the buffer sink"
```

### Task 9: Region decode

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/RegionSink.cs`
- Modify: `src/Darkraise/Imaging/Codecs/IImageCodec.cs` (`DecodeRegion` default body), `src/Darkraise/Imaging/Codecs/Png/PngCodec.cs` (stop after the region's last row on a non-interlaced image)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/RegionDecodeTests.cs`

**Interfaces:**
- Consumes: Contracts › `PixelBuffer`, `BufferSink`, `PngCodec`.
- Produces: Contracts › `RegionSink`, `IImageCodec.DecodeRegion`.

**Items:** 2
**Depends on:** Task 6, Task 8
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `RegionDecodeTests.cs::PngRegion_EqualsTheSameRectangleOfAFullDecode` (unit, theory over a 37×29 `Rgba8` PNG, a 37×29 16-bit gray interlaced PNG and a palette PNG; rectangles (0,0,1,1), (36,28,1,1), (0,0,37,29), (0,10,37,1), (20,0,1,29), (5,7,13,11)): `DecodeRegion` returns a buffer of the rectangle's size equal byte for byte to the rectangle cut from `DecodeToBuffer`-equivalent full decode through `BufferSink` (A4 PNG); fails today because `DecodeRegion` throws.
- `RegionDecodeTests.cs::RegionOutsideTheImage_Throws` (unit): (30,20,10,10) on a 37×29 image throws `ArgumentOutOfRangeException`; an empty rectangle throws `ArgumentException`; fails today (default body throws `NotSupportedException`).
- `RegionDecodeTests.cs::RegionOfALargePng_StaysInABand` (unit, A5): a non-interlaced 8000×8000 `Rgba8` PNG (filter 0, deterministic content); `DecodeRegion(…, (3950, 3950, 100, 100))` while recording `CodecBuffers.AcquiredForTests` asserts the largest single buffer ≤ 8,388,608 bytes and the sum < 16,777,216, and the result equals the expected pixels computed from the generator; fails today (default body throws).

- [ ] **Step 2: Run test to verify it fails**

Run: Task check on the test-only commit.
Expected: FAIL with `NotSupportedException` from `DecodeRegion`.

- [ ] **Step 3: Implement**

1. `RegionSink(region)`: `Begin` validates the region lies inside `header.Size` and intersects `Extent`, allocates a region-sized buffer through `PixelBuffer.Allocate`; `WriteRows` copies only the overlapping columns of rows inside the region; `TakeBuffer` as `BufferSink`. Planar formats crop each plane by its subsampled rectangle.
2. `IImageCodec.DecodeRegion` default: validate the region against `Identify`-free bounds by letting `RegionSink.Begin` check, run `Decode(source, new DecodeRequest { Frame = frame, Region = region, Limits = limits }, regionSink, ct)`, return `TakeBuffer()`; dispose the sink on failure.
3. `PngCodec.Decode` with a region on a non-interlaced image stops inflating after the band holding the region's last row; interlaced images decode fully. `Extent` stays the whole image (no `NativeRegionDecode`).

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs tests/Darkraise.Tests/Imaging/Codecs
git commit -m "feat(codecs): decode regions through RegionSink"
```

### Task 10: PNG codec encode

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Png/PngEncoderOptions.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngCodec.cs` (Encode)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Png/PngCodecEncodeTests.cs`

**Interfaces:**
- Consumes: Contracts › `PixelBuffer`, `EncodeFrame`, `EncoderOptions`, `PngFilters`, `Crc32`.
- Produces: Contracts › `PngCodec` encode members, `PngEncoderOptions`.

**Items:** 2
**Depends on:** Task 6, Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `PngCodecEncodeTests.cs::Encode_ThenDecode_RoundTripsBitExactly` (unit, theory over `Rgba8`, `Rgba16`, `Bgra8`, `Bgra16`, 31×17 with every alpha value present, A11 PNG): encode, decode with `PngCodec` into `BufferSink`, convert the decoded `Rgba*` back with `PixelConverter` to the input format; bytes equal the input; fails today because `PngCodec` has no `Encode`.
- `PngCodecEncodeTests.cs::Encode_IsDeterministicAndCarriesNoAncillaryChunks` (unit): two encodes of the same `Bgra8` buffer are byte-identical, `PngFixture.ChunkTypes` is `["IHDR", "IDAT", "IEND"]` even with `Metadata` set, and the bytes equal today's `PngEncoder.Encode` of the same pixels; fails today (no encode).
- `PngCodecEncodeTests.cs::Encode_RefusesOtherFormatsAndSecondFrames` (unit): an `Rgb8` frame throws `ArgumentException` naming `Rgba8, Rgba16, Bgra8, Bgra16`; two frames throw `ArgumentException`; fails today (no encode).

- [ ] **Step 2: Run test to verify it fails**

Run: none — the test names `PngEncoderOptions`, which this task creates (compile error by construction).
Expected: CS0246 `PngEncoderOptions`.

- [ ] **Step 3: Implement**

1. `Capabilities = Decode | Encode`; `EncodeFormats` per Contracts; `MetadataSupport.None`.
2. `Encode` pulls exactly one frame, validates its format, writes colour type 6 at 8 or 16 bits with today's `PngEncoder` filter strategy and deflate settings (so output matches it), swapping B/R for `Bgra*` and writing 16-bit samples big-endian, row by row from `GetRow` with one row of scratch from `CodecBuffers`; checks the token per row.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Png tests/Darkraise.Tests/Imaging/Codecs/Png
git commit -m "feat(png): encode png through the codec contract"
```

### Task 11: BMP codec

**Files:**
- Move: `src/Darkraise/Imaging/Formats/Bmp/BmpDecoder.cs` → `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs`; `tests/Darkraise.Tests/Imaging/Formats/Bmp/BmpDecoderTests.cs` → `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpCodecTests.cs`
- Modify: `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs` (BMP branch), `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Bmp/BmpWicParityTests.cs`

**Interfaces:**
- Consumes: Contracts › contract types, `IByteSource`, `TileRasterSink.AsCodecSink()`.
- Produces: Contracts › `BmpCodec`.

**Items:** 2
**Depends on:** Task 7, Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `BmpCodecTests.cs`**

- `BmpCodecTests.cs` (unit, every existing case): each case keeps its asserted pixels and exception type but decodes through `new BmpCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), memoryPixelSink, ct)`; the header format is `Bgra8` and `Identify` returns width, height, `Bgra8`, `BitsPerSample` 8, `FrameCount` 1, orientation 1; fails today because `BmpCodec` does not exist.
- `BmpCodecTests.cs::DeclaredSizeOverTheLimits_FailsBeforeAllocating` (unit, A7 BMP): headers declaring 70,000 × 1, 1 × 70,000 and 17,000 × 17,000 throw `ImageLimitExceededException` from `Identify` and `Decode` with no buffer over 64 KiB acquired; fails today (no type).
- `BmpCodecTests.cs::Region_EqualsTheSameRectangleOfAFullDecode` (unit, A4 BMP): the six rectangles of Task 9 on a 37×29 bottom-up 24-bit BMP and a top-down 32-bit BMP; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `BmpCodec`.

- [ ] **Step 3: Implement**

1. `BmpCodec : IImageCodec`, Decode only, keeping every parsing rule and message of today's decoder; it reads the header through `ReadAt` and the pixel array band by band (≤ 256 rows), checks limits through `DecodeLimits.CheckImage` before allocating, and emits straight `Bgra8` rows top-down (bottom-up files buffer one band at a time from the end, as today). `Sniff` = `"BM"`.
2. The editor's BMP branch decodes through `BmpCodec` into `sink.AsCodecSink()`; `BmpWicParityTests` calls the codec.
3. Delete the old `BmpDecoder` (internal; no other caller).

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, with `BuiltInCodecOpenTests.OpenAsync_ABmp_GivesTheFilesPixels` and `BmpWicParityTests` unchanged in their assertions.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Codecs/Bmp src/Darkraise/Imaging/Formats tests
git commit -m "feat(bmp): decode bmp through the codec contract"
```

### Task 12: GIF codec encode

**Files:**
- Move: `src/Darkraise/Imaging/Formats/Gif/GifLzw.cs`, `GifQuantizer.cs` (with `GifIndexed`) → `src/Darkraise/Imaging/Codecs/Gif/` (namespace `Darkraise.Imaging.Codecs.Gif`; `GifQuantizer`/`GifIndexed` stay public); their tests move to `tests/Darkraise.Tests/Imaging/Codecs/Gif/`
- Create: `src/Darkraise/Imaging/Codecs/Gif/GifCodec.cs`, `GifEncoderOptions.cs`
- Modify: `src/Darkraise/Imaging/Formats/Gif/GifAnimationWriter.cs` (usings only)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Gif/GifCodecTests.cs`

**Interfaces:**
- Consumes: Contracts › `PixelBuffer`, `EncodeFrame`, `EncoderOptions`.
- Produces: Contracts › `GifCodec`, `GifEncoderOptions`.

**Items:** 2
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `GifCodecTests.cs::Encode_ThreeFrames_ReadsBackWithDelaysAndLoop` (unit, A11 GIF): three 9×7 `Bgra8` frames with delays 100 ms, 40 ms, 1,000 ms and `GifEncoderOptions { LoopForever = true }`, read with `GifTestReader.Read`: 3 frames, `DelayCs` 10, 4, 100, `LoopCount` 0, each frame's pixels equal to `GifAnimationWriter`'s output for the same frames (`GifLoop.Forever`, no dither); with `LoopForever = false` the read-back loop matches `GifLoop.Once`'s; fails today because `GifCodec` does not exist.
- `GifCodecTests.cs::Encode_PullsOneFrameAtATime` (unit): an enumerator that disposes each previous frame's buffer when it advances encodes without `ObjectDisposedException`; fails today (no type).
- `GifCodecTests.cs::Encode_RefusesOtherFormats` (unit): an `Rgba8` frame throws `ArgumentException` naming `Bgra8`; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `GifCodec`.

- [ ] **Step 3: Implement**

1. `git mv` the LZW and quantizer files and their tests; fix usings in `GifAnimationWriter`.
2. `GifCodec.Encode` writes the same GIF89a stream `GifAnimationWriter` writes (canvas = first frame's size, every frame full-canvas, own palette, disposal 2, NETSCAPE loop block as `GifLoop.Forever`/`Once` do today), delay = `Delay` in whole centiseconds (`Delay.Ticks / (TimeSpan.TicksPerMillisecond * 10)`), quantising each frame as it is pulled; frames of another size throw `ArgumentException`. `Capabilities = Encode | MultiFrameEncode`, `MetadataSupport.None`, `Sniff` = `"GIF8"` only for the registry's table, `Capabilities` has no `Decode`.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, with `GifAnimationWriterTests`, `GifQuantizerTests`, `GifLzwTests` and `GifWicParityTests` unchanged in their assertions.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Codecs/Gif src/Darkraise/Imaging/Formats/Gif tests
git commit -m "feat(gif): encode gif through the codec contract"
```

### Task 13: Codec robustness sweep

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Codecs/CodecRobustnessTests.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Png/PngCodec.cs`, `src/Darkraise/Imaging/Codecs/Bmp/BmpCodec.cs` (only where the sweep finds a non-conforming exception)

**Interfaces:**
- Consumes: Contracts › `PngCodec`, `BmpCodec`, `ByteSource`.

**Items:** 2
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `CodecRobustnessTests.cs::EveryTruncation_DecodesOrFailsCleanly` (unit, A8): for every fixture of `PngFixture.EveryTypeDepthAndInterlace()`, `PngFixture.TransparencyVariants()` and the `BmpCodecTests` builders (each ≤ 64 KiB), and every prefix length 0..n-1, `PngCodec`/`BmpCodec` `Decode` called directly either returns or throws `MalformedFileException` or `ImageLimitExceededException`; any other exception fails with the fixture name and length; each call runs under a 10 s `HangGuard`; fails today if any path leaks `IndexOutOfRangeException`, `ArgumentException` or `OverflowException` — the first CI run is the evidence either way.
- `CodecRobustnessTests.cs::EverySingleByteCorruption_DecodesOrFailsCleanly` (unit, A8): one 16×16 RGBA PNG and one 16×16 24-bit BMP, every offset in the first 512 bytes XOR 0xFF, same rule.
- `CodecRobustnessTests.cs::CancelledFromTheFirstWriteRows_StopsTheDecode` (unit, A9, PNG and BMP, 64×600 images): a sink that cancels the token inside its first `WriteRows` sees `OperationCanceledException` from `Decode` and no further sink call; fails today if a codec checks the token less often than per band.
- `CodecRobustnessTests.cs::EveryByteSource_GivesIdenticalDecodes` (unit, A6): every fixture through memory, file, seekable and non-seekable stream sources gives byte-identical `MemoryPixelSink` output.

- [ ] **Step 2: Run test to verify it fails**

Run: Task check on the test-only commit.
Expected: either PASS (no defect — record it) or FAIL naming the fixture, length and exception type.

- [ ] **Step 3: Implement**

For each failure the run names, fix the codec at the read that overran, so it throws `MalformedFileException` with a message naming what was truncated; never catch-all.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Codecs src/Darkraise/Imaging/Codecs
git commit -m "test(codecs): sweep truncation, corruption, cancel"
```

### Task 14: Registry builder, resolution and detection

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (construction, `Codecs`, `Find`, `Detect`, `CreateDefault`, `ToBuilder`)
- Create: `src/Darkraise/Imaging/Codecs/CodecRegistryBuilder.cs`
- Create: `src/Darkraise/Imaging/Codecs/CodecPriority.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryResolutionTests.cs`

**Interfaces:**
- Consumes: Contracts › `IImageCodec`, `PngCodec`, `BmpCodec`, `GifCodec`.
- Produces: Contracts › `CodecRegistryBuilder`, `CodecPriority`, `CodecRegistry` construction, `Codecs`, `Find`, `Detect`, `CreateDefault`, `ToBuilder`.

**Items:** 2
**Depends on:** Task 11, Task 12
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `CodecRegistryResolutionTests.cs::HigherPriority_WinsDetectionDecodeAndEncode` (unit, A10 portable): two fake codecs for id `"fake"` (both Decode and Encode, both sniffing the same bytes) added at 0 then 5: `Detect` returns the second's `ImageFormatInfo` instance, `Find("fake", Decode)` and `Find("fake", Encode)` return the second; with equal priorities the earlier added wins; `Codecs` lists them highest priority first; a `SystemFallback` codec for `"png"` added after `CreateDefault().ToBuilder()` never wins `Find("png", Decode)`; fails today because `CodecRegistryBuilder` does not exist.
- `CodecRegistryResolutionTests.cs::Detect_ExtensionHint_OnlyAfterEverySniffMissed` (unit, A22): a host codec whose `Sniff` is always false and whose `SniffWithHint` accepts `".tga"`: `Detect(source)` is null, `Detect(source, ".tga")` names it, `Detect(source, ".png")` is null, and for bytes a PNG sniff matches `Detect(pngSource, ".tga")` names `png`; fails today (no type).
- `CodecRegistryResolutionTests.cs::Detect_IsContentOnlyAndAsksOnlyDecoders` (unit, A1 portable part): a PNG renamed `.jpg` (hint `".jpg"`) is detected as `png`; a BMP as `bmp`; a GIF header is null in `CreateDefault()` (GIF has no decoder there); `Detect` reads the source once, `max(SniffLength)` bytes; fails today (no type).
- `CodecRegistryResolutionTests.cs::Builder_RefusesANonLowerCaseId` (unit): adding a codec with id `"Png"` throws `ArgumentException`; fails today (no type).
- `CodecRegistryResolutionTests.cs::CreateDefault_HoldsTheBuiltIns` (unit): `Codecs` is PNG, BMP, GIF in that order, and `ToBuilder().Build()` gives the same list; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `CodecRegistryBuilder`.

- [ ] **Step 3: Implement**

1. The builder records `(codec, priority, order)`; `Build` sorts stably by priority descending into an immutable array; `ToBuilder` re-adds them with their priorities.
2. `Detect` reads `min(source.Length, max SniffLength)` bytes once, asks `Sniff` of every codec with `Decode` in resolution order, then (hint given) `SniffWithHint` in the same order with the hint lower-cased; returns the first match's `Format`, else null. Exceptions from `Sniff`/`SniffWithHint` are wrapped as Task 15 states (add the wrapper there; here a throwing sniff is not tested).
3. `Find` returns the first codec in resolution order whose id matches ordinally and whose `Capabilities` include every flag of `needed`.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs tests/Darkraise.Tests/Imaging/Codecs
git commit -m "feat(codecs): add the codec registry and detection"
```

### Task 15: Registry operations, limits and fault wrapping

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/KnownSignatures.cs`
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`Identify`, `Decode`, `DecodeToBuffer`, `DecodeRegion`, `Encode`, the wrapper), `src/Darkraise/Imaging/FileFormatException.cs` (`CodecFaultException`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryOperationTests.cs`

**Interfaces:**
- Consumes: Task 14's registry, Contracts › sinks.
- Produces: Contracts › registry operations, `KnownSignatures`, `CodecFaultException`.

**Items:** 2
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `CodecRegistryOperationTests.cs::UnclaimedContent_FailsByWhatTheTableKnows` (unit, A1 portable part): in `CreateDefault()`, a JPEG header (FF D8 FF E0 …) throws `CodecUnavailableException` whose message contains `jpeg` from `Identify`, `Decode` and `DecodeToBuffer`, likewise a TIFF (`tiff`), a GIF (`gif`), a RIFF/WEBP (`webp`), an `ftypheic` box (`heif`), an `ftypavif` box (`avif`), a JPEG XL codestream (`jxl`), a PSD (`psd`); 32 random bytes throw `UnsupportedFormatException`; `Detect` returns null for all of them; fails today because the operations do not exist.
- `CodecRegistryOperationTests.cs::ACodecsOwnException_ReachesTheCallerWrapped` (unit, A21, theory over `Sniff`, `Identify`, `Decode`, `Encode` throwing `InvalidOperationException`, `IndexOutOfRangeException`, `NullReferenceException`): the caller receives `CodecFaultException` with `FormatId == "fake"`, a message naming `fake` and the original as `InnerException`; for `OperationCanceledException`, `MalformedFileException`, `IOException` and `OutOfMemoryException` the original type passes through unwrapped; fails today (no operations).
- `CodecRegistryOperationTests.cs::RegistryChecks_BeforeCallingACodec` (unit): a recording codec's `Decode` and `Encode` are not called (its `Identify` may be, in the region case) when the source `Length` exceeds `MaxInputBytes` (→ `ImageLimitExceededException`), when `Frame` is 1 on a codec without `MultiFrameDecode` (→ `ArgumentException`), when `Frame` is −1 (→ `ArgumentOutOfRangeException`), when `Frame` is at or over `Limits.MaxFrames` (→ `ImageLimitExceededException`), when a `DecodeRegion` rectangle lies outside the size the codec's `Identify` reports (→ `ArgumentOutOfRangeException`, unwrapped, and the codec's `Decode` not called), when no codec encodes the id (→ `CodecUnavailableException` naming the id), and a second frame to a codec without `MultiFrameEncode` throws `ArgumentException` (exactly that type, not `CodecFaultException`) before that frame reaches the codec; fails today (no operations).
- `CodecRegistryOperationTests.cs::DecodeToBuffer_ConvertsToTheTarget` (unit): a 16-bit RGB PNG with `target: Bgra8` yields a `Bgra8` buffer equal to the codec's rows converted by `PixelConverter`; with no target the native `Rgb16`; the buffer carries the ICC profile and orientation; fails today (no operation).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS1061 `Identify`.

- [ ] **Step 3: Implement**

1. One private resolve step for decode-side calls: `MaxInputBytes` check; read `min(source.Length, max(max SniffLength, KnownSignatures.Length))` bytes once and use that one header for both the sniff pass (`Detect`'s logic over a header it is handed) and the table, so a 12-byte `ftyp` brand or JXL box is seen even when no codec sniffs more than 8 bytes; no match → `KnownSignatures.Match(header)` → `CodecUnavailableException($"No codec decodes {id} in this registry.")` or `UnsupportedFormatException`; then `Find(id, Decode)` and the frame checks (`Frame < 0` → `ArgumentOutOfRangeException`; `Frame >= Limits.MaxFrames` → `ImageLimitExceededException`; `Frame > 0` without `MultiFrameDecode` → `ArgumentException`).
2. One private wrapper `Invoke(codec, Func<T>)` used for every codec call (including `Sniff` inside `Detect`): `catch (Exception ex) when (ex is not (OperationCanceledException or FileFormatException or IOException or OutOfMemoryException) && !ReferenceEquals(ex, guard?.Thrown)) => throw new CodecFaultException(codec.Format.Id, ex)`, where `guard` is the encode frame guard of step 3, which records the one `ArgumentException` instance it throws so that the registry's own refusal reaches the caller unwrapped.
3. `DecodeToBuffer`: `BufferSink`, wrapped in `ConvertingSink` when `target` is given; ICC and orientation copied from the header onto the buffer. `DecodeRegion` first runs the codec's `Identify` inside the wrapper and validates the region against its width and height (empty → `ArgumentException`, outside → `ArgumentOutOfRangeException`, both thrown by the registry outside the wrapper), then delegates to the codec's `DecodeRegion` inside it. `Encode`: `Find(id, Encode)`, frame-count guard as a wrapping enumerable, `Invoke`.
4. `KnownSignatures` table per Contracts (HEIF/AVIF by `ftyp` brand at offset 4: `heic`, `heix`, `hevc`, `mif1` → `heif`; `avif`, `avis` → `avif`; JPEG XL `FF 0A` or the 12-byte `JXL ` box).
5. `CodecFaultException(string formatId, Exception inner)` with message `$"The '{formatId}' codec failed."`.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/FileFormatException.cs tests/Darkraise.Tests/Imaging/Codecs
git commit -m "feat(codecs): add registry operations and faults"
```

### Task 16: Module boundary architecture test

**Files:**
- Test: `tests/Darkraise.Tests/Imaging/Architecture/CodecModuleBoundaryTests.cs`, `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs` (IL operand walker)
- Modify: any file under the three namespaces the test convicts

**Interfaces:**
- Consumes: the three namespaces as built by Tasks 1-15.

**Items:** 1, 2
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `CodecModuleBoundaryTests.cs::CodecModule_ReferencesOnlyItsAllowlist` (unit, A12): for every type in the core assembly whose namespace is `Darkraise.IO`, `Darkraise.Imaging.Pixels` or starts with `Darkraise.Imaging.Codecs`, collects every type it references — base type, interfaces, generic arguments and constraints, field types, property, event, method parameter and return types, custom attributes, nested types, and every type and member token in every method body's IL (`IlTypeReferences`) — and asserts none lies in the core assembly outside those namespaces except `SizeI`, `RectI`, `FileFormatException` and its subclasses; the failure lists `Type -> Referenced` pairs; passes or fails on the first run by what Tasks 1-15 built.
- `CodecModuleBoundaryTests.cs::TheCheckCatchesABodyReference` (unit): `IlTypeReferences.Of(typeof(BodyProbe))` (a test-local type whose method body only does `_ = typeof(Darkraise.Imaging.Tiles.TileFormat)` and calls `DocumentLimits.CheckDimensions`) contains `TileFormat` and `DocumentLimits`; fails today because `IlTypeReferences` does not exist.
- `CorePortabilityTests` (existing, A17) keeps passing.

- [ ] **Step 2: Run test to verify it fails**

Run: none — `IlTypeReferences` does not exist (CS0103).
Expected: compile error.

- [ ] **Step 3: Implement**

1. `IlTypeReferences.Of(Type)`: walk `MethodBody.GetILAsByteArray()` with an opcode table built from `System.Reflection.Emit.OpCodes` fields (one- and two-byte opcodes, operand sizes from `OperandType`, `switch` tables), resolving `InlineType`, `InlineTok`, `InlineMethod`, `InlineField` tokens through `Module.ResolveType/ResolveMethod/ResolveField/ResolveMember` with the method's and type's generic arguments; collect declaring types and signature types of resolved members.
2. Fix every conviction in the product code (for example a stray `TileFormat` constant or a `Formats` helper) by moving the needed piece into the module, never by widening the allowlist.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on all three jobs; the build shows zero warnings (A17).

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Architecture src/Darkraise
git commit -m "test(codecs): enforce the codec module boundary"
```

### Task 17: API documentation and the README sample

**Files:**
- Modify: `src/Darkraise/Imaging/README.md` (namespace table rows for `Darkraise.IO`, `.Pixels`, `.Codecs*`; a `## Codecs` section with one fenced C# sample)
- Test: `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs`

**Interfaces:**
- Consumes: the public API of Tasks 1-15.

**Items:** 2
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `CodecDocumentationTests.cs::EveryPublicMember_IsDocumented` (unit, A18): loads `Darkraise.xml` from beside the core assembly and asserts every public type, constructor, method, property, field and event under the three namespaces has a member element with a `<summary>` or `<inheritdoc>`; the failure lists the missing doc ids; passes or fails on the first run by what Tasks 1-15 wrote.
- `CodecDocumentationTests.cs::ReadmeSample_IsTheRunnableMethod` (unit, A18): the README's first fenced block under `## Codecs` equals, line for line after trimming indentation, the lines between `// README:codecs` and `// README:end` in `ReadmeCodecsSample`; fails today because the section does not exist.
- `CodecDocumentationTests.cs::ReadmeCodecsSample` (unit, A18): marked `// README:codecs`; decodes a `PngFixture` PNG with `CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(bytes), target: PixelFormat.Rgba8)` (a format `PngCodec` encodes), encodes it with `registry.Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions())`, decodes the result and asserts equal pixels; fails today (no section to match).

- [ ] **Step 2: Run test to verify it fails**

Run: Task check on the test-only commit.
Expected: FAIL in `ReadmeSample_IsTheRunnableMethod` (no `## Codecs` section).

- [ ] **Step 3: Implement**

1. Add the README rows and section; the sample text is the method body between the markers.
2. Add any `<summary>` the first test names.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/README.md src/Darkraise tests/Darkraise.Tests/Imaging/Architecture
git commit -m "docs(codecs): document the codec api"
```

### Task 18: Epub moves to Documents

**Files:**
- Move: `src/Darkraise/Text/Epub/**` → `src/Darkraise/Documents/Epub/**` (namespace `Darkraise.Text.Epub*` → `Darkraise.Documents.Epub*`); `tests/Darkraise.Tests/Text/Epub/**` → `tests/Darkraise.Tests/Documents/Epub/**`
- Test: `tests/Darkraise.Tests/Documents/Epub/EpubNamespaceTests.cs`

**Interfaces:**
- Produces: the Epub types under `Darkraise.Documents.Epub`.

**Items:** 2
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `EpubNamespaceTests.cs::NoTypeRemainsUnderTextEpub` (unit, A13 Epub part): no type in the core assembly has a namespace equal to or starting with `Darkraise.Text.Epub`, and `typeof(EpubReader).Namespace == "Darkraise.Documents.Epub"`; fails today because the types are under `Darkraise.Text.Epub`.

- [ ] **Step 2: Run test to verify it fails**

Run: none — `Darkraise.Documents.Epub` does not exist (CS0234).
Expected: compile error.

- [ ] **Step 3: Implement**

`git mv` the 37 source files and 7 test files; rewrite `namespace` and `using` lines (`rg -l "Darkraise.Text.Epub" src tests samples`); no other edit.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, every moved Epub test passing.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Text src/Darkraise/Documents tests/Darkraise.Tests/Text tests/Darkraise.Tests/Documents
git commit -m "refactor(epub): move epub to Darkraise.Documents"
```

# Part 2 — Windows codecs, the editor and the old seam's removal

### Task 19: WIC decode codecs

**Files:**
- Create: `src/Darkraise.Win32UI/Imaging/Codecs/WicJpegCodec.cs`
- Create: `src/Darkraise.Win32UI/Imaging/Codecs/WicTiffCodec.cs`
- Create: `src/Darkraise.Win32UI/Imaging/Codecs/WicGifCodec.cs`
- Create: `src/Darkraise.Win32UI/Imaging/Codecs/WicCodec.cs` (shared base), `src/Darkraise.Win32UI/Imaging/WindowsCodecs.cs` (`AddWindowsCodecs`)
- Modify: `src/Darkraise.Win32UI/Imaging/Wic/WicDecoder.cs` (an `IPixelSink` entry), `src/Darkraise.Win32UI/Imaging/Wic/WicMetadataBlocks.cs` (IPTC read; EXIF bytes unchanged here, normalised in the codecs)
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/WicDecodeCodecTests.cs`

**Interfaces:**
- Consumes: Contracts › `IImageCodec`, `CodecRegistryBuilder`, `CodecPriority`, `RegionSink`.
- Produces: `public sealed class WicJpegCodec`, `WicTiffCodec`, `WicGifCodec : IImageCodec` in `Darkraise.Win32UI.Imaging.Codecs` (ids `jpeg` `.jpg .jpeg` `image/jpeg`; `tiff` `.tif .tiff` `image/tiff`; `gif` `.gif` `image/gif`; Decode only here); `public static CodecRegistryBuilder AddWindowsCodecs(this CodecRegistryBuilder builder)` in `Darkraise.Win32UI.Imaging.WindowsCodecs` (skips a WIC codec only when a same-id codec already covers all its capabilities).

**Items:** 2
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `WicDecodeCodecTests.cs::Detect_NamesEveryWicFormatFromContent` (unit, A1 WIC): in `CreateDefault().ToBuilder().AddWindowsCodecs().Build()`, WIC-encoded JPEG, TIFF and GIF fixtures are detected as `jpeg`, `tiff`, `gif` with no hint and with hint `".png"`, and a PNG renamed `.jpg` as `png`; fails today because `AddWindowsCodecs` does not exist.
- `WicDecodeCodecTests.cs::Region_EqualsTheSameRectangleOfAFullDecode` (unit, A4 WIC, theory over JPEG, TIFF 8-bit, TIFF 16-bit, GIF 37×29 and an orientation-6 JPEG encoded with `WicEncoder.EncodeWithOrientation`; the six rectangles of Task 9): `DecodeRegion` equals the rectangle cut from a full `BufferSink` decode, in stored coordinates; the orientation-6 file reports `Orientation` 6 in `ImageInfo` and in the header; fails today (no codecs).
- `WicDecodeCodecTests.cs::Identify_ReportsTheConvertedFormatAndBlocks` (unit): 8-bit sources report `Bgra8`/`BitsPerSample` 8, a 16-bit TIFF `Rgba16`/16, a CMYK JPEG `Bgra8`; a JPEG built in the test with an APP1 EXIF segment, an XMP packet and an APP13 IPTC record (`1C 02 78` caption) returns `Exif` starting with `49 49 2A 00` or `4D 4D 00 2A` (no `Exif\0\0`), the XMP packet bytes and the IIM bytes starting `1C 02 78`; a three-frame GIF reports `FrameCount` 3; fails today (no codecs).
- `WicDecodeCodecTests.cs::OnlyFrameZero_Decodes` (unit): `Decode` with `Frame = 1` on the GIF codec directly throws `ArgumentOutOfRangeException`; through the registry `ArgumentException` (no `MultiFrameDecode`); fails today (no codecs).
- `WicDecodeCodecTests.cs::WindowsCodecs_LoseToAPortableCodec` (unit, A10 Windows): a portable fake `jpeg` codec added at `CodecPriority.Default` wins `Detect` and `Find(…, Decode)` over the WIC one whether added before or after `AddWindowsCodecs()`; `AddWindowsCodecs()` on a builder already holding a Decode-capable fake `gif` codec adds no `WicGifCodec`, while in `CreateDefault().ToBuilder().AddWindowsCodecs().Build()` (whose `gif` codec only encodes) `Find("gif", Decode)` is the `WicGifCodec` and `Find("gif", Encode)` the portable `GifCodec`; fails today (no extension).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS1061 `AddWindowsCodecs`.

- [ ] **Step 3: Implement**

1. `WicDecoder` gains a decode into `IPixelSink` that reads the whole source into one array (allowed, §3.6), decodes frame 0 only, converts with WIC to `32bppBGRA` (`Bgra8`) or `64bppRGBA` (`Rgba16`, no R/B swap), and emits 256-row bands with a token check per band; `COMException` → `MalformedFileException` as today. `Identify` reads frame 0's size, depth, orientation, ICC, frame count and blocks without converting pixels, checking `DecodeLimits` first (size through `CheckImage`, and a frame count over `MaxFrames` → `ImageLimitExceededException`).
2. EXIF at the new codecs' boundary only: the WIC codecs' `Identify`/`Decode` strip a leading `Exif\0\0` from what `WicMetadataBlocks.Read` returns so the block starts at the byte-order mark (record which form WIC produced in the ledger); `WicMetadataBlocks.Read` itself is unchanged, because the old open and export paths keep using its output as stored until Tasks 23-24. IPTC: read the IIM bytes (JPEG `/app13/irb/8bimiptc/iptc`, TIFF `/ifd/iptc`) through the reader's persist stream.
3. `AddWindowsCodecs` adds each of the three at `CodecPriority.SystemFallback` unless the builder already holds a codec with that id whose `Capabilities` include every capability of the WIC codec ("already present", §3.6); a same-id codec covering less, such as the encode-only portable `GifCodec`, does not suppress it, and resolution priority decides between them. The old `WindowsImageCodecs` stays untouched for the editor until Task 29.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on the Windows job, with `MetadataPreserveTests` and `DfpMetadataRoundTripTests` (old seam, still live) unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Imaging tests/Darkraise.Win32UI.Tests/Imaging/Codecs
git commit -m "feat(win32ui): add WIC decode codecs"
```

### Task 20: WIC encode codecs and the store query

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegEncoderOptions.cs`, `src/Darkraise/Imaging/Codecs/Tiff/TiffEncoderOptions.cs`, `src/Darkraise.Win32UI/Imaging/WindowsCodecStore.cs`
- Move: `TiffCompression` from `src/Darkraise/Imaging/Formats/EncodeOptions.cs` to `src/Darkraise/Imaging/Codecs/Tiff/TiffCompression.cs` (members unchanged), fixing usings
- Modify: `src/Darkraise.Win32UI/Imaging/Codecs/WicJpegCodec.cs`, `src/Darkraise.Win32UI/Imaging/Codecs/WicTiffCodec.cs` (Encode), `src/Darkraise.Win32UI/Imaging/Wic/WicEncoder.cs` (encode from blocks incl. IPTC and orientation)
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/WicEncodeCodecTests.cs`

**Interfaces:**
- Consumes: Task 19's codecs, Contracts › `EncodeFrame`, `ImageMetadata`.
- Produces: `public sealed record JpegEncoderOptions : EncoderOptions { int Quality (90, 1-100); ChromaSubsampling Subsampling (Y420) }` in `Darkraise.Imaging.Codecs.Jpeg`; `public sealed record TiffEncoderOptions : EncoderOptions { TiffCompression Compression (Lzw) }` in `Darkraise.Imaging.Codecs.Tiff`; `public static class WindowsCodecStore { IReadOnlyList<WindowsCodecStatus> Query(); }` and `public sealed record WindowsCodecStatus(string FormatId, bool Installed, string StoreProductId, string? Requirement)` in `Darkraise.Win32UI.Imaging`.

**Items:** 2
**Depends on:** Task 19
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `WicEncodeCodecTests.cs::Tiff_RoundTripsBitExactly` (unit, `Bgra8` and `Bgra16`, each compression): decode with `WicTiffCodec` and convert back; bytes equal; fails today because the codec has no `Encode`.
- `WicEncodeCodecTests.cs::Jpeg_EncodesWithQualityAndSubsampling` (unit): quality 95 output is larger than quality 20 output, a `Y444` encode decodes within today's `ExportServiceJpegTests` tolerance of the source, alpha is dropped; an `Rgba8` frame throws `ArgumentException` naming `Bgra8`; fails today (no encode).
- `WicEncodeCodecTests.cs::Metadata_IsWrittenAndOrientationReplaced` (unit, JPEG and TIFF): `Metadata` holding an EXIF block with tag 0x0112 = 6, an XMP packet and an IIM block, with the frame's `Orientation` 1, decodes back through Task 19's `Identify` to the same XMP and IIM bytes and an EXIF block whose 0x0112 is 1; `MetadataSupport` is `Exif | Xmp | Iptc`; fails today (no encode).
- `WicEncodeCodecTests.cs::WindowsEncoders_LoseToAPortableCodec` (unit, A10 Windows encode): a portable fake `jpeg` codec with Encode added at `CodecPriority.Default` wins `Find("jpeg", Encode)` over `WicJpegCodec` whether added before or after `AddWindowsCodecs()`, and with no fake `Find("jpeg", Encode)` is the WIC codec; fails today (WIC codecs do not encode).
- `WicEncodeCodecTests.cs::StoreQuery_ReportsHeifAvifAndJxl` (unit): `WindowsCodecStore.Query()` returns ids `heic`, `avif`, `jxl` with today's product ids `9NMZLZ57R3T7`, `9MVZQVXJBQ9V`, `""` and `jxl` never installed; fails today (no type).

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `JpegEncoderOptions`.

- [ ] **Step 3: Implement**

1. JPEG `EncodeFormats` = `[Bgra8]`, TIFF = `[Bgra8, Bgra16]`; each accepts its options record or a plain `EncoderOptions` (defaults); one frame; `Capabilities` gains `Encode`.
2. `WicEncoder` writes pixels as today and the three blocks from `ImageMetadata` (EXIF given its container framing at the boundary, the inverse of Task 19's normalisation); whenever an EXIF block is written, or the orientation is not 1, tag 0x0112 is the frame's `Orientation`. ICC is not embedded (R32).
3. `WindowsCodecStore.Query` moves today's `QueryStoreCodecs` logic (one HEIF probe answers HEIC and AVIF) onto format ids.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS; `WicEncodeTests` and the export tests unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise src/Darkraise.Win32UI tests
git commit -m "feat(win32ui): add WIC encode codecs"
```

### Task 21: Document sniffing and raw outside the registry

**Files:**
- Create: `src/Darkraise/Imaging/Formats/DocumentFormatSniffer.cs` (internal), `src/Darkraise/Imaging/Formats/DocumentFormats.cs` (public)
- Modify: `src/Darkraise/Imaging/Formats/CodecRegistry.cs` (old `ProbeAsync` refine delegates to the sniffer), `src/Darkraise/Imaging/Formats/Raw/IRawDecoder.cs`, `DocumentManager.Open.cs` (`OpenRawAsync` sink), `tests/Darkraise.Tests/Imaging/Formats/FixtureRawDecoder.cs`
- Move: `tests/Darkraise.Tests/Imaging/Formats/RawProbeTests.cs` → `DocumentFormatSnifferTests.cs`

**Interfaces:**
- Consumes: Contracts › `IByteSource`, `IPixelSink`, `TileRasterSink.Begin(ImageHeader)`.
- Produces: `internal enum DocumentKind { Dfp, Psd, CameraRaw, Other }`; `internal static DocumentKind DocumentFormatSniffer.Sniff(IByteSource source, string extension)` (reads ≤ 64 KiB of IFD0 for the raw refine); `public sealed record DocumentFormatInfo(string Id, IReadOnlyList<string> Extensions, bool CanOpen, bool CanSave)`; `public static class DocumentFormats { IReadOnlyList<DocumentFormatInfo> All; }` = `dfp` (`.dfp`, open, save), `psd` (`.psd`, open, no save); `IRawDecoder.DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct)`.

**Items:** 2
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `DocumentFormatSnifferTests.cs` (unit, the three moved cases unchanged in what they assert, plus): a TIFF with no Make tag named `.nef` is `Other`; a TIFF with a Make tag named `.nef` and any DNG are `CameraRaw`; a ZIP local header is `Dfp`; `8BPS` is `Psd`; a PNG is `Other`; a truncated IFD is `Other`, never a throw; fails today because `DocumentFormatSniffer` does not exist.
- `DocumentFormatSnifferTests.cs::DocumentFormats_ListDfpAndPsd` (unit): `DocumentFormats.All` equals the two rows of Interfaces; fails today (no type).
- `RawDecoderSeamTests` (existing): keeps its assertions with `FixtureRawDecoder` writing through `IPixelSink`.

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0103 `DocumentFormatSniffer`.

- [ ] **Step 3: Implement**

1. Move the signature compare for DFP/PSD and `RefineTiffAsync`/`ReadIfd0Markers`/`RawExtensions` from the old registry into the sniffer over `IByteSource` (synchronous); the old `ProbeAsync` calls it so the logic exists once.
2. `IRawDecoder` takes `IPixelSink`; `OpenRawAsync` passes the `TileRasterSink` itself (raw decoders emit `Bgra16`); `FixtureRawDecoder` writes an `ImageHeader`.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, with `RawOpenTests`, `RawReopenTests` and `RawDecoderSeamTests` unchanged in their assertions.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Formats tests/Darkraise.Tests/Imaging/Formats
git commit -m "feat(formats): sniff documents and raw first"
```

### Task 22: Host test codecs

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/WebP/WebPEncoderOptions.cs`, `tests/Darkraise.Imaging.Testing/FixtureWebPCodec.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/FixtureWebPCodecTests.cs`

**Interfaces:**
- Consumes: Contracts › `IImageCodec`, `FixtureWebP.Encode`.
- Produces: `public sealed record WebPEncoderOptions : EncoderOptions { bool Lossless; int Quality (75) }` in `Darkraise.Imaging.Codecs.WebP`; `public sealed class FixtureWebPCodec : IImageCodec` (id `webp`, `.webp`, `image/webp`; Decode and Encode; encodes `Bgra8`; sniffs the `FixtureWebP` envelope; `List<(bool Lossless, int Quality)> Calls`; `bool EncodeEnabled` (true) — false removes `Encode` from `Capabilities`).

**Items:** 2
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `FixtureWebPCodecTests.cs::RoundTrips_AndRecordsItsOptions` (unit): encoding a 5×4 `Bgra8` buffer with `WebPEncoderOptions { Lossless = true, Quality = 60 }` writes bytes equal to `FixtureWebP.Encode` of the same pixels, records `(true, 60)`, and `CodecRegistry.CreateDefault().ToBuilder().Add(codec).Build().DecodeToBuffer` of them gives the pixels back; fails today because `FixtureWebPCodec` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0246 `FixtureWebPCodec`.

- [ ] **Step 3: Implement**

The fixture mirrors `FixtureCodecPlugin` and `FixtureWebPEncoder` on the new contract; both old fixtures stay until Tasks 29-30.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/WebP tests
git commit -m "test(codecs): add the WebP fixture codec"
```

### Task 23: Open and place through the registry

**Files:**
- Modify: `src/Darkraise/Imaging/EngineOptions.cs` (`Codecs` becomes `CodecRegistry?`), `src/Darkraise/Imaging/EngineRuntime.cs` (`public CodecRegistry Codecs`; `CodecPlugins` and its validation removed), `src/Darkraise.Win32UI/Imaging/WindowsImaging.cs`, `src/Darkraise/Imaging/Documents/DocumentManager.cs`, `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`, `src/Darkraise/Imaging/Formats/PlacedSourceLoader.cs`, `src/Darkraise/Imaging/Documents/DormantSlots.cs` (`DocumentMetadata.IptcBlock`), `src/Darkraise/Imaging/Formats/Dfp/DfpReader.cs` (`ReadMetadataBlocks`: an `exif.bin` starting `Exif\0\0` loses those six bytes, because from this task the open path stores the bare form)
- Modify (tests): `OpenAsyncTests`, `PlacedSourceLoaderTests`, `WebPOpenTests`, `DocumentMetadataTests`, `SystemCodecOpenTests`, `MetadataPreserveTests` (carrier assertions only), `BuiltInCodecOpenTests`, `tests/Darkraise.Imaging.Testing/TestEngines.cs`; delete `PluginProbeTests.cs` and `EngineRuntimeCodecValidationTests.cs` (old-seam tests, replaced by Tasks 14-15 and this task)
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/RegistryOpenTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/RegistryOpenPortableTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/DfpExifFormTests.cs`

**Interfaces:**
- Consumes: Tasks 15, 19, 21, 22; Contracts › Editor bridge.
- Produces: `EngineOptions.Codecs` (`CodecRegistry?`, null → `CodecRegistry.CreateDefault()`); `EngineRuntime.Codecs`; `UseWindowsImaging()` sets `Codecs = (options.Codecs ?? CodecRegistry.CreateDefault()).ToBuilder().AddWindowsCodecs().Build()`; `DocumentMetadata.IptcBlock` (`ReadOnlyMemory<byte>`). `DocumentManager.Codecs` keeps its old type until Task 26, built as `new Formats.CodecRegistry([], runtime.SystemCodecs, runtime.Codecs.Find("webp", CodecCapabilities.Encode) is not null)`.

**Items:** 2
**Depends on:** Task 20, Task 21, Task 22
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `RegistryOpenTests.cs::Open_EveryRegistryFormat` (integration, A14 open part, Windows): `OpenAsync` of PNG, BMP, WIC JPEG, TIFF 8/16-bit, GIF and a CMYK JPEG on an engine built with `UseWindowsImaging()` gives one-raster documents whose pixels equal the same file decoded by the registry and converted to the document's depth, and whose `ExifBlock`, `XmpBlock` and `IptcBlock` equal the codec's `ImageInfo`; a three-frame GIF carries the `FirstFrameOnly` warning; fails today because `IptcBlock` does not exist.
- `RegistryOpenPortableTests.cs::Open_AHostCodecsFormat` (integration, A14 host part): an engine with `Codecs = CreateDefault().ToBuilder().Add(new FixtureWebPCodec()).Build()` opens and places a `FixtureWebP` file with its pixels; fails today (`Codecs` is a plug-in list).
- `RegistryOpenPortableTests.cs::RawAndRenamedTiff_AreRoutedBeforeTheRegistry` (integration, A19): CR2-, NEF- and DNG-shaped fixtures (`RawTestCorpus`/`RawCameraFixture`) throw `NeedsDevelopException` from `OpenAsync` and from `PlacedSourceLoader.LoadAsync`; a TIFF with no Make tag renamed `.nef` throws `CodecUnavailableException` whose message contains `tiff` on an engine with no Windows codecs (and opens flat in `RegistryOpenTests` on Windows); fails today (old probe).
- `DfpExifFormTests.cs::ExifBin_IsReadInEitherForm` (unit, spec §3.4 metadata blocks): two `.dfp` files written by `DfpWriter` with an `ExifBlock` of `45 78 69 66 00 00 49 49 2A 00 …` (prefixed, today's possible form) and of `49 49 2A 00 …` (bare) both reopen with an `ExifBlock` equal to the bare bytes; fails today because `DfpReader` returns `exif.bin` as stored.
- `OpenAsyncTests` (existing, A14): the over-limit declared-size case now expects `ImageLimitExceededException` (the exempt assertion); every other assertion unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS0117 `IptcBlock`.

- [ ] **Step 3: Implement**

1. Engine wiring per Produces; `TestEngines.Create` sets `Codecs` with the Windows codecs where it set `SystemCodecs` (keep `SystemCodecs` set too until Task 29).
2. Open and place: read the header once through `ByteSource.FromFile(path)`; `DocumentFormatSniffer.Sniff` → `Dfp`/`Psd` take their paths, `CameraRaw` throws `NeedsDevelopException`; everything else goes to `runtime.Codecs.Decode(source, new DecodeRequest { Limits = DecodeLimits.Default with { MaxWidth = DocumentLimits.MaxAxisPixels, MaxHeight = DocumentLimits.MaxAxisPixels, MaxPixels = DocumentLimits.MaxTotalPixels } }, tileSink.AsCodecSink(), Path.GetExtension(path).ToLowerInvariant(), ct)`. `ImageInfo` supplies the ICC profile, frame count and the three blocks; `DocumentMetadata.MetadataBlocks` is no longer filled. `ProbeForDecodeAsync`/`ProbeResult` leave the open and place paths; the PSD tier ladder keeps its behaviour.
3. `DfpReader.ReadMetadataBlocks` strips a leading `Exif\0\0` from `exif.bin`, so a `.dfp` saved before this change reopens with the same bare block a fresh open now gives; `DfpWriter` keeps writing the block as given. `DfpMetadataRoundTripTests` compares the opened block with the reopened one, both bare from here on.
4. Update the regression-net tests by type names and construction only; `MetadataPreserveTests`' assertions on the WIC carrier's opaque bytes are the A14-exempt ones — replace them with assertions on `ExifBlock`/`XmpBlock`/`IptcBlock`.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on all three jobs, the regression net (`OpenAsyncTests`, `PlacedSourceLoaderTests`, `WebPOpenTests`, `SystemCodecOpenTests`, `DocumentMetadataTests`, `MetadataPreserveTests`, `DfpMetadataRoundTripTests`) green.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "feat(editor): open and place through the registry"
```

### Task 24: Export through the registry

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportService.cs`, `src/Darkraise/Imaging/EngineOptions.cs` and `EngineRuntime.cs` (`WebPEncoder` removed; `ExportService` built from `Codecs`)
- Modify (tests): `ExportServiceTests`, `ExportServiceGifWebPTests`, `SystemCodecExportTests`, `ExportGoldenTests`, `ExportServiceJpegTests`, `MetadataPreserveTests`, `FlattenToRgba8Tests` and any other `ExportService` construction (`rg -l "ExportService\(|WebPEncoder =" tests`)
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/RegistryExportTests.cs`

**Interfaces:**
- Consumes: Tasks 10, 12, 20, 22, 23.
- Produces: `internal ExportService(CodecRegistry codecs, ColorEngine color, ITextBackend? text, string? webPUnavailableNote = null)`; `ExportService.NoWebPEncoderNote` = `"WebP export needs a codec that encodes webp (EngineOptions.Codecs)."`.

**Items:** 2
**Depends on:** Task 23
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `RegistryExportTests.cs::Export_EveryEncoder` (integration, A14 export part, Windows): a document exported as PNG 8/16, GIF, WIC JPEG, WIC TIFF 8/16 and host WebP (`FixtureWebPCodec`) produces files the registry decodes to the flattened pixels (JPEG within today's tolerance), the WebP codec records the options' lossless and quality; fails today because `ExportService` has no registry constructor.
- `RegistryExportTests.cs::JpegAndTiff_KeepExifXmpAndIptc` (integration, A14 metadata): a JPEG with EXIF (orientation 6), XMP and IPTC opened and exported with `MetadataPolicy.Preserve` as JPEG and as TIFF reads back with the same XMP and IIM bytes and EXIF whose 0x0112 is 1; with `StripAll` none of the three; fails today (no IPTC path).
- `ExportServiceGifWebPTests` (existing): unchanged assertions, with `FixtureWebPCodec` in place of `FixtureWebPEncoder` and the missing-encoder message from `NoWebPEncoderNote`.

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS1503 on the new constructor.

- [ ] **Step 3: Implement**

1. Dispatch stays on the `FormatOptions` type, each case mapping to its codec id and `EncoderOptions`: `JpegOptions` → `JpegEncoderOptions(Quality, Subsampling)`, `PngOptions` → `PngEncoderOptions`, `TiffOptions` → `TiffEncoderOptions(Compression)`, `WebPOptions` → `WebPEncoderOptions(Lossless, Quality)`, `GifOptions` → `GifEncoderOptions { LoopForever = false, Dither }` (today's `GifLoop.Once`). Pixels go in as `PixelBuffer.Wrap` over the flattened composite with `Orientation = 1`, in the codec's accepted format (`Bgra8`, or `Bgra16` for 16-bit PNG/TIFF).
2. `Preserve` passes `ImageMetadata(null, ExifBlock, XmpBlock, IptcBlock)` (empty blocks as null); `export.metadata-not-carried` fires when a present block is missing from the codec's `MetadataSupport`. A missing codec throws `CodecUnavailableException` (WebP: the configured note or `NoWebPEncoderNote`).
3. `EngineOptions.WebPEncoder`/`EngineRuntime.WebPEncoder` removed; `IWebPEncoder` itself goes in Task 30.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS; the export regression net (`ExportServiceTests`, `ExportServiceGifWebPTests`, `SystemCodecExportTests`, `ExportGoldenTests`, `ExportServiceJpegTests`, `MetadataPreserveTests`) green with observable assertions unchanged.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "feat(export): encode through the codec registry"
```

### Task 25: Export settings carry format ids

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportSettings.cs` (`Format` is a `string`, lower-cased on construction), `ExportService.cs` (reads the id), every `ExportSettings` construction site (`rg -l "new ExportSettings\(|FileFormat\." src tests` — editor view model, benchmarks rows, tests)
- Test: `tests/Darkraise.Tests/Imaging/Formats/ExportPresetStoreTests.cs` (extended)

**Interfaces:**
- Produces: `ExportSettings(string Format, FormatOptions Options, ResizeOnExport? Resize, MetadataPolicy Metadata, ExportColorMode ColorMode)` with `Format` = `Format.ToLowerInvariant()`.

**Items:** 2
**Depends on:** Task 24
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `ExportPresetStoreTests.cs::APresetFileWrittenBeforeTheIds_LoadsAndSavesEveryPreset`**

- `ExportPresetStoreTests.cs::APresetFileWrittenBeforeTheIds_LoadsAndSavesEveryPreset` (unit, A20): an `export-presets.json` with five presets whose `format` values are `"Jpeg"`, `"Png"`, `"Tiff"`, `"WebP"`, `"Gif"` (copied from a file today's code writes) loads all five with formats `jpeg`, `png`, `tiff`, `webp`, `gif` and their options intact; `Save` then `Load` returns five equal presets and the file holds the lower-case ids; and `new ExportSettings("JPEG", …) == new ExportSettings("jpeg", …)`; fails today because `Format` is the `FileFormat` enum.

- [ ] **Step 2: Run test to verify it fails**

Run: none — `ExportSettings` takes a `FileFormat` (CS1503).
Expected: compile error.

- [ ] **Step 3: Implement**

1. Positional record parameter `string Format` with the property initialised as `Format.ToLowerInvariant()`; the source-generated JSON reads through the constructor, so old enum names normalise on load.
2. Construction sites pass ids; the editor's `ExportAsViewModel.BuildSettings` passes `Format.ToString()` until Task 26 rekeys it.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, with `ExportPresetTests` and `ExportPortTests` (editor) green.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "feat(export): key export settings on format ids"
```

### Task 26: Editor export dialogs on format ids

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportOptionsViewModels.cs`, `ExportAsViewModel.cs`, `ExportAsDialog.View.cs`, `src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs`, `src/Darkraise/Imaging/Documents/DocumentManager.cs` and `DocumentManager.Open.cs` (`Codecs` becomes the runtime's `CodecRegistry`)
- Create: `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeEncodeCodec.cs`
- Modify (tests): `ExportAsViewModelTests`, `ExportPresetTests`, `ExportPortTests`, `AnimExport.acceptance.cs` (editor), `DevelopOutputTests`

**Interfaces:**
- Consumes: Tasks 24-25.
- Produces: `ExportFormatOption(string FormatId, string Label, string Extension, bool IsSupported, string? UnsupportedNote)`; `ExportFormats.For(CodecRegistry registry, string? webPUnavailableNote = null)` with `IsSupported = registry.Find(id, CodecCapabilities.Encode) is not null`; `ExportAsViewModel.Format` is a `string`; `DocumentManager.Codecs` returns `EngineRuntime.Codecs`; `FakeEncodeCodec(string id)` (public, Encode only).

**Items:** 2
**Depends on:** Task 25
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `ExportAsViewModelTests.cs::Formats_FollowTheRegistry`**

- `ExportAsViewModelTests.cs::Formats_FollowTheRegistry` (unit, editor): a registry of `CreateDefault()` plus `FakeEncodeCodec("jpeg")` lists rows `jpeg`, `png`, `tiff`, `gif`, `webp` with `jpeg`, `png`, `gif` supported, `tiff` unsupported with note `"TIFF export needs a codec that encodes tiff (EngineOptions.Codecs)."` and `webp` unsupported with the WebP note; fails today because `ExportFormatOption` has no `FormatId`.
- The other 38 `ExportAsViewModelTests` and the editor's `AnimExportFormatRowsAcceptanceTests` keep their assertions, with `FakeCodecBackend` replaced by `FakeEncodeCodec` registries and the system-backend note text replaced by the line above.

- [ ] **Step 2: Run test to verify it fails**

Run: none — compile error by construction.
Expected: CS1061 `FormatId`.

- [ ] **Step 3: Implement**

Rekey the rows, the selected format, `CreatePane`, the view's lookups and the adapter on ids; remove the transient `ToString()` of Task 25; `DocumentManager` stops constructing the old registry.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on the editor shards.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "feat(editor): key export dialogs on format ids"
```

### Task 27: Direct PNG callers onto the codec

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Dfp/DfpPreview.cs`, `src/Darkraise/Imaging/Formats/Clipboard/ClipboardCodec.cs`, `src/Darkraise/Games/DontStarve/Anim/Scml/ScmlExport.cs`, `ScmlImport.cs`, `ScmlUpdate.cs`, `src/Darkraise/Games/DontStarve/Anim/Export/SpineExport.cs`
- Delete: `src/Darkraise/Imaging/Formats/PngImage.cs` (`PngImage`, `Rgba8Image`), `tests/Darkraise.Tests/Imaging/Formats/Png/PngImageTests.cs`
- Modify (tests): the games tests reading `PngImage` (`rg -l PngImage tests`)

**Interfaces:**
- Consumes: Contracts › `PngCodec`, `CodecRegistry.DecodeToBuffer`, `PixelBuffer.Wrap`.

**Items:** 2
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Covered by Task 10's test `Encode_IsDeterministicAndCarriesNoAncillaryChunks`**

The fault this task can introduce is a caller whose output bytes or decoded pixels change; Task 10's test pins `PngCodec.Encode` to today's `PngEncoder` bytes, and the callers' own regression tests (`DfpWriterTests`, `ClipboardCodecTests`, `AnimExportTests`, `SpineExportTests`, `ScmlUpdateTests`, the `Scml*` parity and acceptance tests) assert those bytes and pixels unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: none — Covered form; no new red.
Expected: n/a.

- [ ] **Step 3: Implement**

1. Encoders: `new PngCodec().Encode([new EncodeFrame(PixelBuffer.Wrap(pixels, w, h, Bgra8 or Bgra16, stride))], stream, new PngEncoderOptions(), ct)`.
2. `ClipboardCodec` decode: `PngCodec.Decode` into the sink's `AsCodecSink()`.
3. `ScmlImport`/`ScmlUpdate`: `CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(bytes), target: PixelFormat.Rgba8, cancellationToken: ct)`; the decoded-bytes budget reads the buffer's plane length; the catch becomes `FileFormatException or ArgumentException or InvalidDataException` so over-limit and non-PNG bytes stay "unreadable".

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS, the callers' regression tests unchanged.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "refactor(png): move direct png callers to the codec"
```

### Task 28: Old PNG decoder and encoder removed

**Files:**
- Delete: `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`, `PngEncoder.cs`, `PngRowConverter.cs`; `tests/Darkraise.Tests/Imaging/Codecs/SliceTimingTests.cs`; `tests/Darkraise.Tests/Imaging/Formats/Png/PngRowConverterTests.cs`
- Move: `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs`, `PngEncoderTests.cs`, `PngChunkReaderTests.cs`, `PngFiltersTests.cs`, `PngTimingCollection.cs` → `tests/Darkraise.Tests/Imaging/Codecs/Png/`
- Modify (tests): `PngDecoderTests.Expected` from `private static` to `internal static` (the oracle `PngCodecDecodeTests` calls), every remaining `PngDecoder.`/`PngEncoder.` user (`rg -l "PngDecoder\.|Formats\.Png\.PngEncoder|PngEncoder\.Encode" tests` excluding Win32UI's own `Darkraise.Win32UI.Graphics.PngEncoder`), `PngCodecDecodeTests.Decode_ConvertedToBgra_EqualsTheCurrentDecoder` (oracle)

**Interfaces:**
- Consumes: Contracts › `PngCodec`, `CodecBuffers`, `MemoryPixelSink`.

**Items:** 2
**Depends on:** Task 27
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `PngCodecDecodeTests.cs::Decode_ConvertedToBgra_EqualsTheCurrentDecoder`**

- `PngCodecDecodeTests.cs::Decode_ConvertedToBgra_EqualsTheCurrentDecoder` (unit, A3): the comparison oracle becomes `PngDecoderTests.Expected(width, height, depth, colorType, samples, palette, trns)` (today's decoder output, pinned by the old tests) instead of a live `PngDecoder` call; it must fail on a mutated tRNS rule (keyed 16-bit gray zeroed) — check by mutation before relying on it; fails today because the oracle call does not exist in this test.
- `PngDecoderTests` (moved): each case decodes through `PngCodec` into `ConvertingSink(MemoryPixelSink, Bgra8/Bgra16)` with its assertions unchanged; the buffer-bound cases read `CodecBuffers.AcquiredForTests`.

- [ ] **Step 2: Run test to verify it fails**

Run: Task check on the test-only commit.
Expected: FAIL to compile on the oracle's new call shape, or PASS if it already compiles — the mutation in Step 1 is the red that matters.

- [ ] **Step 3: Implement**

Delete the three files and the timing test; port each test's call site; no product code changes.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "refactor(png): remove the old png decoder"
```

### Task 29: Old decode seam deleted

**Files:**
- Delete: `src/Darkraise/Imaging/Formats/IImageCodecPlugin.cs`, `IImageCodecBackend.cs` (`SystemDecodeResult`, `MetadataCarry`), `IRasterSink.cs`, `CodecRegistry.cs`; `FileFormat` and `CodecSource` from `FormatTypes.cs`; `src/Darkraise.Win32UI/Imaging/WindowsImageCodecs.cs`; `DocumentMetadata.MetadataBlocks`; `EngineOptions.SystemCodecs`, `EngineRuntime.SystemCodecs`; `tests/Darkraise.Imaging.Testing/MemoryRasterSink.cs`, `FixtureWebP.cs`'s `FixtureCodecPlugin`; `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeCodecBackend.cs`; `CodecPluginRegistryTests.cs`, `CodecRegistrySystemRowsTests.cs`, `WindowsImageCodecsTests.cs`
- Modify: `src/Darkraise/Imaging/Formats/Ingest/TileRasterSink.cs` (drops `IRasterSink` and its old `Begin`), `WindowsImaging.UseWindowsImaging` (no `SystemCodecs`), `WicDecoder`/`WicEncoder`/`WicMetadata*` (drop the carrier and `MetadataPolicy` paths), `TestEngines` (registry only), every `MemoryRasterSink` user → `MemoryPixelSink`

**Interfaces:**
- Consumes: everything Tasks 19-28 moved onto the registry.

**Items:** 2
**Depends on:** Task 28
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: No new test, because the absence test Task 30 adds next pins the deletions and the regression net already covers behaviour**

Every type deleted here is one of A13's names, which the next task's `OldSeamAbsenceTests` asserts absent; the open, place, export and WIC behaviour they served is pinned by Tasks 19-26's tests, which this task must keep green.

- [ ] **Step 2: Run test to verify it fails**

Run: none.
Expected: n/a.

- [ ] **Step 3: Implement**

Delete, then fix every compile error by moving the caller onto the registry, `IPixelSink` or `MemoryPixelSink`; `Formats.MetadataBlocks` (the struct) stays only if a non-deleted caller still uses it, else it goes too.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS on all three jobs.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "refactor(formats): delete the old decode seam"
```

### Task 30: Old encode seam deleted and its absence pinned

**Files:**
- Delete: `src/Darkraise/Imaging/Formats/Gif/GifAnimationWriter.cs` (`GifAnimationWriter`, `GifLoop`), `src/Darkraise/Imaging/Formats/WebP/IWebPEncoder.cs`, `tests/Darkraise.Imaging.Testing/FixtureWebPEncoder.cs`
- Move: `tests/Darkraise.Tests/Imaging/Formats/Gif/GifAnimationWriterTests.cs` cases into `GifCodecTests`; `GifWicParityTests` onto `GifCodec`
- Modify: `src/Darkraise/Imaging/Formats/WebP/WebPAnimationWriter.cs` (takes the WebP `IImageCodec` and its `EncoderOptions`), `WebPAnimationWriterTests`, `WebPContainerTests`, `ExportPortTests`
- Test: `tests/Darkraise.Tests/Imaging/Architecture/OldSeamAbsenceTests.cs`

**Interfaces:**
- Produces: `WebPAnimationWriter(Stream output, SizeI size, IImageCodec webP, EncoderOptions options, …)` replacing the `IWebPEncoder`, `lossless`, `quality` parameters.

**Items:** 2
**Depends on:** Task 29
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `OldSeamAbsenceTests.cs::TheOldSeam_IsGone` (unit, A13): `typeof(ImagingException).Assembly.GetType(name)` is null for each of the 16 full type names A13 lists (`Darkraise.Imaging.Formats.IImageCodecPlugin` … `Darkraise.Imaging.Formats.WebP.IWebPEncoder`), and `typeof(DocumentMetadata).GetProperty("MetadataBlocks")` is null (the Epub half of A13 is Task 18's `NoTypeRemainsUnderTextEpub`); fails today because `GifAnimationWriter`, `GifLoop` and `IWebPEncoder` still exist.
- `GifCodecTests` (extended): each moved `GifAnimationWriterTests` case asserts the same read-back through `GifCodec`.

- [ ] **Step 2: Run test to verify it fails**

Run: Task check on the test-only commit.
Expected: FAIL listing `GifAnimationWriter`, `GifLoop`, `IWebPEncoder`.

- [ ] **Step 3: Implement**

Delete the three types; `WebPAnimationWriter` encodes each frame by calling `webP.Encode([frame], …, options, ct)` where it called `IWebPEncoder`, its container logic unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: Task check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add -A src tests
git commit -m "refactor(formats): delete the old encode seam"
```

### Task 31: Documentation and consumer notes

**Files:**
- Modify: `src/Darkraise/Imaging/README.md` (backend narrative → codecs), `src/Darkraise.Imaging.Editor/README.md` (plug-in section → registering an `IImageCodec` through `EngineOptions.Codecs`), `CHANGELOG.md` (2.0 breaking list: every deleted type, `EngineOptions.Codecs` retyped, `ExportSettings.Format` ids, Epub namespace, IPTC carried and maker blocks dropped), `CLAUDE.md` (1a's backend sentence, `Text/`, `Imaging/`), `docs/dforge/specs/2026-11-24-portable-media-stack-design.md` (constraint 4, §7 "moves here or stays", R69's `Darkraise.Text.Epub`, milestone versions v2.<n>.0), `docs/dforge/roadmap.md` (versions)

**Interfaces:**
- Consumes: the final API.

**Items:** 2
**Depends on:** Task 30
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: No new test, because the edited prose is read by no script except the README Codecs block, which Task 17's `ReadmeSample_IsTheRunnableMethod` already pins**

- [ ] **Step 2: Run test to verify it fails**

Run: none.
Expected: n/a.

- [ ] **Step 3: Implement**

Edit the six documents. The CHANGELOG's consumer section names what darkhold (Epub usings: 6 source files, 1 test file), darkfoto and darkraise-modder (codec plug-ins, `IWebPEncoder`, `UseWindowsImaging`, store status) must change at 2.0; darkfoto and darkraise-modder are not checked out on this host, so they are not edited here.

- [ ] **Step 4: Run test to verify it passes**

Run: Integration check.
Expected: PASS on all three jobs — the branch's final CI run.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/README.md src/Darkraise.Imaging.Editor/README.md CHANGELOG.md CLAUDE.md
git add -f docs/dforge/specs/2026-11-24-portable-media-stack-design.md docs/dforge/roadmap.md
git commit -m "docs(codecs): document the 2.0 codec break"
```
