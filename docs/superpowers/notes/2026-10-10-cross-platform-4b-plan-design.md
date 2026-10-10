# Plan 4b — design worked out for the plan writer (addendum to the findings note)

Written 2026-10-10 by the session that read the code for plan 4b; the findings note
(`2026-10-10-cross-platform-4b-plan-findings.md`) stays the authority for rulings and WIC measurements. This file
records the decomposition, scores and code decisions so the plan can be written without re-reading the code.
Plan header conventions: copy the 4a plan (`docs/superpowers/plans/2026-10-09-cross-platform-4a-seams.md`):
Global Constraints, `T` = `C:/Users/Darkraise/AppData/Local/Temp/cross-platform-4b`,
`L` = `FW/.superpowers/sdd/2026-10-10-cross-platform-4b-managed-codecs`, Contracts C1…, Assumptions, Task index.
Execution `subagent — claude --model sonnet --effort high` (CLAUDE.md standing rule; 4 of 19 heavy, plan-lint warns).
Codex lane off (`codex-gate usable=false reason=plugin-not-enabled lane=false`, 2026-10-10): no Executor lines.
Framework work on an in-place branch `feat/cross-platform-4b` (darkfoto builds against the FW path; a feat/** push
runs the portable CI). darkfoto and the modder are never edited.

## Tasks (Rule S applied) with scores

| # | Task | files-spec-coupling-risk = total | Implementer |
|---|---|---|---|
| 1 | Record the baseline (imaging + editor suites, open.jpeg24 / export.estimate, darkfoto App + Engine.Native + Verification, PNG timing harness on WIC) | 1-0-0-0=1 | sonnet-low |
| 2 | IoErrors classifies I/O failures per OS (+ PortableAttribute + IoErrorsTests) | 1-0-2-0=3 | sonnet-medium |
| 3 | SessionLock and AtomicFile classify through IoErrors (+ [Portable] on the 4 SessionLock facts, RelaunchTests.cs:133-235) | 1-0-1-2=4 | sonnet-medium |
| 4 | AtomicFile renames and measures portably (+ AtomicFileTests; dropping "kernel32" from ImagingAssemblyTests.AllowedNativeLibraries is the red test) | 1-0-1-3=5 | sonnet-high |
| 5 | PNG chunk reader (+ PngFixture basics + tests) | 1-0-2-1=4 | sonnet-medium |
| 6 | PNG scanline filters (Unfilter, Filter, FilterBest, Paeth) | 1-0-2-0=3 | sonnet-medium |
| 7 | PNG row conversion (PngRowConverter) | 1-0-2-1=4 | sonnet-medium |
| 8 | PNG decoder (PngDecoder + nested IDAT segment stream; PngFixture.Encode generator) | 1-0-2-1=4 | sonnet-medium |
| 9 | PNG encoder | 1-0-2-1=4 | sonnet-medium |
| 10 | BMP reader (BmpDecoder + BmpFixture + tests) | 1-0-2-1=4 | sonnet-medium |
| 11 | Parity with WIC, PNG and BMP (Windows-only tests) | 1-0-1-0=2 | sonnet-low |
| 12 | Open and place through the managed codecs (DocumentManager.Open.cs + BuiltInCodecOpenTests) | 1-0-2-2=5 | sonnet-high |
| 13 | Clipboard through the managed PNG codec (ctor drops WicFactory; EngineRuntime.Clipboard; 24 test sites; new [Portable] facts inside ClipboardCodecTests.cs) | 1-0-2-1=4 | sonnet-medium |
| 14 | .dfp and recovery previews through the managed encoder (DfpPreview, DfpWriter ctor, Save.cs writer line, RecoveryManager.RenderPreview, 5 test files) | 1-0-2-2=5 | sonnet-high |
| 15 | PNG export through the managed encoder + ExportGoldens re-record (only png* hashes change; new [Portable] fact in ExportServiceTests) | 1-0-2-2=5 | sonnet-high |
| 16 | PNG/BMP report CodecSource.BuiltIn (CodecRegistry.cs:35,38,335,337; OpenAsyncTests.cs:259 + a BMP assertion) + CHANGELOG Changed entry | 1-0-2-1=4 | sonnet-medium |
| 17 | Remove WIC PNG/BMP: WicEncoder.EncodePng/EncodeBmp; EngineRuntime _wicFactory/_wicDecoder/FactoryLocked/WicDecoder (rename _wicGate to _gate, drop the DisposeAsync line: closes row 33's item); fixtures to PngEncoder (MetadataPreserveTests:126, RawProbeTests:58, WicEncodeTests png/bmp rows; delete Encode_16BitPng test); stale comments (StructuralCommands.cs:195, DibV5.cs:14, PsdCodec.cs:12) | 2-0-1-1=4 | sonnet-medium |
| 18 | Portable CI: PortableEngineRoundTripTests (no backends: save .dfp, decode preview.png, OpenDfpAsync; SnapshotNowAsync, second engine ScanAsync, PreviewPng decodes, RecoverAsync) + `imaging` job in portable-tests.yml; cross-build check `dotnet build tests/Darkraise.Imaging.Tests -c Release -r linux-x64`; YAML via `npx --yes js-yaml@4.1.0` | 1-0-1-1=3 | sonnet-medium |
| 19 | Acceptance: seam guard `rg -n "WicFactory|WicEncoder|WicDecoder" src/Darkraise.Imaging -g '*.cs' -g '!**/Windows/**' -g '!**/Formats/Wic/**'` expects zero lines; suites vs baseline; benches; PNG timing rerun; darkfoto suites; register | 0-0-1-0=1 | sonnet-low |

Heavy: 4, 12, 14, 15. Ordering constraints: Tasks 13 and 15 change the EngineRuntime getters before 17 removes the
factory; Save.cs keeps its `using var wic` block for the ExportService line until Task 15 removes it.

## Contracts

- PortableAttribute (Task 2): `tests/Darkraise.Imaging.Tests/PortableAttribute.cs`, `namespace Darkraise.Imaging.Tests`,
  `public sealed class PortableAttribute : Attribute, ITraitAttribute` returning `[new("Category", "Portable")]`,
  modelled on `Text/SystemFontDependentAttribute.cs`. Portable tests never call TestEngines.Create or a
  Wic*/DirectWrite type; they use `EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off })`.
- IoErrors (Task 2), `src/Darkraise.Imaging/Formats/IoErrors.cs`, namespace `Darkraise.Imaging.Formats`:
  `internal enum IoFailure { Other, DiskFull, InUse }`, `internal enum IoPlatform { Windows, Linux, Bsd }`,
  `internal static class IoErrors` with `IoPlatform Current { get; }`, `int DiskFullError`,
  `IoFailure Classify(IOException)`, `IoFailure Classify(int hResult, IoPlatform)`, `int ToHResult(int nativeError)`,
  `int ToHResult(int nativeError, IoPlatform)`. Windows: low 16 bits 0x70/0x27 DiskFull, 0x20/0x21 InUse;
  ToHResult = 0x80070000 | (err & 0xFFFF). Unix: whole HResult 28 DiskFull; 11 (Linux/Android) or 35 (otherwise)
  InUse; ToHResult = err. Current: IsWindows to Windows, IsLinux or IsAndroid to Linux, else Bsd. DiskFullError =
  0x70 on Windows, 28 elsewhere. Tests: theory over string arguments (internal enums cannot appear in a public test
  signature), ToHResult round trip, a real double FileShare.None open classifies InUse, a `/dev/full` write
  classifies DiskFull under `Assert.SkipUnless(File.Exists("/dev/full"), ...)`.
- AtomicFile (Tasks 3-4): signature unchanged. Task 3: Translate uses `IoErrors.Classify(io)`; fault injection
  throws `new IOException(..., IoErrors.ToHResult(err))`; MakeHResult and the three error constants go. Task 4:
  Rename = `try { File.Replace(tmp, final, null); } catch (FileNotFoundException) { File.Move(tmp, final, overwrite: true); }`;
  FreeBytes via `new DriveInfo(Path.GetPathRoot(finalPath)!).AvailableFreeSpace` in try/catch (ArgumentException,
  IOException, UnauthorizedAccessException give 0); the class stops being `partial`, both LibraryImports and the
  InteropServices using go; a `/// <summary>` plus `<remarks>` states the weakened durability (spec §4.3).
  SessionLock: `IsSharingViolation => IoErrors.Classify(ex) == IoFailure.InUse`, its two constants go, remarks state
  the advisory-flock limit (spec §4.4). AtomicFileTests [Portable] and [Collection("VerificationHooks")]: create,
  overwrite, injected `save.temp-write@{scope}={IoErrors.DiskFullError}:1` gives DiskFullException with the old file
  intact and no temp left; the destination-held-exclusively fact giving FileInUseException is Windows-only
  (`Assert.SkipUnless(OperatingSystem.IsWindows(), ...)`, no Portable trait).
- PNG (Tasks 5-9), `src/Darkraise.Imaging/Formats/Png/`, namespace `Darkraise.Imaging.Formats.Png`, all internal:
  - `PngChunkReader.cs`: `enum PngColorType : byte { Gray = 0, Rgb = 2, Palette = 3, GrayAlpha = 4, Rgba = 6 }`;
    `readonly record struct PngHeader(int Width, int Height, int BitDepth, PngColorType ColorType, bool Interlaced)`
    with `Channels`, `FilterUnit => Math.Max(1, Channels * BitDepth / 8)`, `int RowBytes(int width)` (checked, via long);
    `sealed class PngFile` with `required PngHeader Header`, `required IReadOnlyList<ReadOnlyMemory<byte>> ImageData`,
    and `byte[]?` Palette, Transparency, IccProfile, Exif, Xmp; `static class PngChunkReader` with
    `ReadOnlySpan<byte> Signature`, `const int MaxMetadataBytes = 16 * 1024 * 1024`, `PngFile Read(ReadOnlyMemory<byte> file)`.
    Rules: signature; IHDR first, 13 bytes, width and height 1..int.MaxValue, valid depth per colour type
    (0: 1,2,4,8,16; 2: 8,16; 3: 1,2,4,8; 4 and 6: 8,16), compression and filter method 0, interlace 0 or 1; chunk type
    bytes ASCII letters (char.IsAsciiLetter); CRC (`Dfp.Crc32.Compute` over type plus data) failure is Malformed for a
    critical chunk and skips an ancillary one; a chunk past EOF or fewer than 12 bytes left breaks the loop if any IDAT
    was seen, else Malformed; IEND stops; PLTE kept if first and before IDAT (length divisible by 3, 1..256 entries,
    else Malformed); a second IHDR is Malformed; an unknown critical chunk is Malformed; tRNS and eXIf kept raw;
    iCCP = name (1-79 bytes), NUL, method 0, zlib; iTXt with keyword `XML:com.adobe.xmp`, flag and method, language
    NUL, translated keyword NUL, text (inflated when the flag is 1); inflation through ZLibStream capped at
    MaxMetadataBytes, and InvalidDataException, over-cap or empty gives null; after the loop, no IHDR, no IDAT, or a
    palette image without PLTE is Malformed. APNG chunks are ancillary and skipped.
  - `PngFilters.cs`: `Unfilter(byte type, Span<byte> row, ReadOnlySpan<byte> previous, int unit)` (unknown type is
    Malformed); `Filter(byte type, ReadOnlySpan<byte> row, ReadOnlySpan<byte> previous, int unit, Span<byte> residual)`;
    `FilterBest(row, previous, unit, Span<byte> output, Span<byte> scratch)` (output is 1 + row length) by minimum sum
    of |(sbyte)residual|, ties keep the lower type; `Paeth(byte a, byte b, byte c)`; `const int Count = 5`.
  - `PngRowConverter.cs`: `PngRowConverter(PngHeader, byte[]? palette, byte[]? transparency)`, `TileFormat OutputFormat`
    (BitDepth 16 gives Bgra16 for every colour type, ruling 1; otherwise Bgra8),
    `Convert(ReadOnlySpan<byte> row, int width, Span<byte> destination)`. Grey 1/2/4 scale by 255/85/17; the tRNS key
    is compared at its full 16-bit value, and a match clears alpha and keeps the colour; the palette is a 256-entry
    uint table (B | G<<8 | R<<16 | A<<24, written little-endian) pre-filled 0xFF000000, so an out-of-range index is
    opaque black, tRNS supplies per-entry alpha and entries past it are 255; 16-bit samples arrive big-endian and
    leave little-endian.
  - `PngDecoder.cs`: `readonly record struct PngDecodeResult(byte[]? IccProfile, MetadataBlocks Blocks)`;
    `PngDecoder.Decode(ReadOnlyMemory<byte> file, IRasterSink sink, CancellationToken ct)`: Read, converter,
    `sink.Begin(size, OutputFormat)` (orientation 1, eXIf never baked; the sink checks DocumentLimits before any
    allocation), ZLibStream over a nested private read-only Stream across the IDAT segments (override only the sync
    Read(Span) and Read(byte[]) members, no ReadAsync, to stay clear of CA1844). Sequential: per row ReadExactly the
    filter byte and the row, Unfilter, Convert into a 256-row band (ArrayPool), WriteRows per band, a ct check per band.
    Adam7 passes (0,0,8,8) (4,0,8,8) (0,4,4,8) (2,0,4,4) (0,2,2,4) (1,0,2,2) (0,1,1,2) decode into a full
    uninitialized buffer, then one WriteRows. InvalidDataException and EndOfStreamException become
    MalformedFileException. It reads exactly the expected byte count, which is the inflation cap.
  - `PngEncoder.cs`: `Encode(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format)`: Bgra8 or Bgra16 only (else
    ArgumentException); size 0 or less, or a short buffer, is a FileFormatException with WicEncoder's messages;
    packed stride w * bpp; rows to RGBA (16-bit little-endian to big-endian), FilterBest with unit = bpp, ZLibStream at
    CompressionLevel.Optimal into a MemoryStream, then IHDR (colour type 6, depth 8 or 16), IDAT split at 1 MiB, IEND;
    CRC with Dfp.Crc32.
- BMP (Task 10), `src/Darkraise.Imaging/Formats/Bmp/BmpDecoder.cs`, `internal static class BmpDecoder` with
  `void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)`, always Bgra8, orientation 1.
  Header 12 (u16 width and height, bpp 1/4/8/24, 3-byte palette entries) and 40/52/56/108/124 (i32, negative height
  is top-down, int.MinValue is Malformed); compression BI_RGB (1/4/8/16/24/32), RLE8 (8, bottom-up only), RLE4 (4,
  bottom-up only), BI_BITFIELDS (16/32), anything else Malformed. Masks come from the header for 52 and up, or from
  the 12 bytes after a 40-byte header; the alpha mask sits at header offset 52 for 56 and up; alpha counts only for
  BI_BITFIELDS with a 108 or 124-byte header and a non-zero mask; BI_RGB 16 is 555, BI_RGB 32 is 0xFF0000/0xFF00/0xFF
  with alpha 255. MaskChannel: shift = TrailingZeroCount, bits = 32 - LeadingZeroCount(mask >> shift); under 8 bits
  widen through a bit-replication LUT, 8 or more shift down. Palette count = clrUsed, or 2^bpp when clrUsed is 0 or
  larger, capped to what fits before min(pixelOffset, file length) (lenient where WIC rejects); entries are B, G, R,
  the reserved byte ignored, missing entries black. Rows: stride ((w * bpp + 31) / 32) * 4, needing
  stride * (h - 1) + ceil(w * bpp / 8) bytes or Malformed; bottom-up rows mapped top-down; 256-row bands via ArrayPool.
  RLE: a full byte buffer with every alpha byte preset to 255 (opaque black), runs, end of line, end of bitmap,
  delta, absolute runs (RLE8 padded to an even byte count; RLE4 (n+1)/2 bytes padded to even), out-of-image writes
  dropped, a truncated stream stops; then one WriteRows.
- Test fixtures: `tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.cs` (Task 5: Ihdr, Chunk, ChunkWithBadCrc,
  File, Zlib, Iccp, ItxtXmp, Iend, ChunkTypes; Task 8 adds `Encode(width, height, depth, colorType, interlaced,
  int[] samples, int? filter = null, byte[]? palette = null, byte[]? transparency = null,
  IEnumerable<byte[]>? extra = null, int idatChunks = 1)` with an independent reference filter and Adam7 packing,
  plus `Samples` and `Palette`); `tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpFixture.cs` (Task 10:
  `Build(headerSize, width, height, bitCount, compression, pixels, palette, masks, colorsUsed)` writing masks at
  byte 14 + 40, and a `Rows(...)` packer). Decoder tests use the existing `Formats/MemoryRasterSink.cs` and
  `SyntheticImage` (in WicTestImages.cs, pure managed).
- Constructor changes: `internal ClipboardCodec(TileStore store, ITextBackend? text)` (Task 13);
  `DfpWriter(TileStore store, ColorEngine color, ITextBackend? text)` and
  `DfpPreview.RenderPng(DocumentRevision revision, int maxEdge, CompositeSampler sampler, CancellationToken ct)` (Task 14);
  `internal ExportService(IImageCodecBackend? systemCodecs, ColorEngine color, ITextBackend? text)` (Task 15).
  Mechanical test edits by a Python script with `newline=''` (regexes `new WicEncoder\((new WicFactory\(\)|factory)\),\s*`
  and `new ClipboardCodec\(new WicFactory\(\),\s*`), then remove each now-unused `using var factory = new WicFactory();`.
- Open (Task 12): in `DecodeToSurfaceAsync`, `IsWicDecodable` becomes `IsBuiltIn(format) => format is Png or Bmp`; the
  built-in branch decodes through `new Formats.Ingest.TileRasterSink(_runtime.Store)` with `Formats.Png.PngDecoder`
  or `Formats.Bmp.BmpDecoder` and returns `new HardenedDecode(image with { IccProfile = png.IccProfile }, delta,
  FrameCount: 1, MetadataBlocks: default, png.Blocks)`; `ExtractBlocks` is deleted; comments naming the WIC path are
  updated. Dispatch order is unchanged (plug-in, PSD, built-in, system backend). Place shares this function.
  BuiltInCodecOpenTests [Portable]: a 300x270 PNG opens with equal pixels (a surface read helper copying lease rows),
  a 16-bit grey PNG opens as Bpc16, iCCP (`IccTestProfiles.SRgbPrimariesWithGamma(2.2)`) plus eXIf plus iTXt land in
  Profile, ExifBlock and XmpBlock with ExifOrientation 1, a 24-bit BMP opens.
- Timing harness (Task 1, rerun in Task 19): scratch console project `T/pngtiming` referencing
  `src/Darkraise.Imaging/Darkraise.Imaging.csproj`, public API only. It writes a synthetic 6000x4000 RGBA8 PNG itself
  (gradient plus deterministic noise, filter 0), creates an engine from `new EngineOptions { Gpu = GpuMode.Off,
  Recovery = new RecoveryOptions { Enabled = false } }.UseWindowsImaging()` (namespaces Darkraise.Imaging,
  Darkraise.Imaging.Windows, .Formats, .Formats.Export, .Color), runs `Documents.OpenAsync` and
  `Export.ExportAsync(revision, path, new ExportSettings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
  null, MetadataPolicy.StripAll, ExportColorMode.KeepWorkingProfile), null, ct)` three times, closes each document,
  and prints `decode-ms <min>` and `encode-ms <min>`.
- Parity (Task 11, `Formats/Png/PngWicParityTests.cs` and `Formats/Bmp/BmpWicParityTests.cs`, not Portable): managed
  against `new WicDecoder(factory).DecodeToSink(bytes, sink, ct, out icc)` into two MemoryRasterSinks; the matrix is
  every type and depth, times interlace, times tRNS (none or key; palette none, partial or full), at 23x19 with
  filters cycling; Gray16 without tRNS asserts the rule (managed Bgra16 with exact samples, WIC Bgra8); iCCP with the
  sRGB fixture; every `*.png` under the repository root (walk up from AppContext.BaseDirectory to
  `Darkraise Framework.slnx`; skip bin, obj, .git, node_modules, artifacts, TestResults, .vs, .superpowers);
  managed-encoded Bgra8 and Bgra16 decode identically through WIC; BMP variants WIC accepts (all but the 52-byte
  header and the palette past the pixel offset). Any other divergence stops the task BLOCKED with the variant and the
  first differing byte, for the owner to rule on.

## Verified code facts not in the findings note

- `MalformedFileException`, `DiskFullException(free, needed)`, `FileInUseException` and `CodecUnavailableException`
  are FileFormatExceptions (`src/Darkraise.Imaging/FileFormatException.cs`); `DocumentLimits.CheckDimensions`
  throws MalformedFileException (`Documents/DocumentLimits.Format.cs:8`).
- The fault variable in tests is `DARKRAISE_IMAGING_FAULT` = `point@scope=error:nth`, set through
  `VerificationHooks.ResetForTests`.
- `TileFormat.Bgra16` is B, G, R, A as little-endian u16; WicDecoder swaps 64bppRGBA into it.
- `TileReadLease.Pixels` is `ReadOnlySpan<byte>` with tile stride 256 * bpp; `TileSurface` has `TilesX` and `TilesY`.
- `DocumentRevision` has `Profile`, `Depth` (ColorDepth), `Format`, and `Metadata.ExifBlock` / `XmpBlock` (ReadOnlyMemory).
- `RecoveryCandidate.PreviewPng`; RecoveryManager `PreviewMaxEdge = 512`; `DfpSaveOptions(int PreviewMaxEdge = 2048)`.
- xUnit v3 `Assert.SkipUnless` and `SkipWhen` are already used in this suite (TempHygieneTests, ExportGoldenTests).
- `ImagingAssemblyTests.AllowedNativeLibraries` = dwrite, kernel32, ole32, shlwapi; kernel32 comes only from AtomicFile.
- No test asserts PNG XMP or eXIf today; golden PNGs are read by `Darkraise.Imaging.Testing/Png.cs`, not WIC.
- No YAML validator is installed but node is: `npx --yes js-yaml@4.1.0 <file>` (spec 1 plan precedent).
- Benchmark rows include no save row; keep open.jpeg24 and export.estimate.
- CHANGELOG has `## [Unreleased]` with Added, Changed, Removed and Fixed; plan 4a added no entry.

## Register rows to add when the plan is saved

Use `scripts/register add docs/superpowers/registers/2026-10-09-cross-platform.md "ITEM" --assigned ... --acceptance ... --state ...`.

- Plan 4b's portable imaging subset passes on ubuntu and macos: assigned to the plan, acceptance "portable-tests.yml
  imaging job green on ubuntu-latest and macos-latest on a feat/** push", state planned; Items line on Task 18.
- WicEncoder.EncodeJpeg stamps orientation only when a carrier exists (suspected, unverified): open.
- CodecRegistry lists BMP as encodable but nothing encodes BMP after plan 4b: open.
- Row 33: Task 19 notes that plan 4b Task 17 removed `_wicFactory` (the DisposeAsync race item).
