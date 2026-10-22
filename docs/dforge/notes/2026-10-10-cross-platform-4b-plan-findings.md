# Plan 4b (managed codecs) — findings for the plan writer

Written 2026-10-10 while preparing `docs/superpowers/plans/2026-10-10-cross-platform-4b-managed-codecs.md`
(not yet written) from spec `docs/superpowers/specs/2026-10-09-cross-platform-4-portable-imaging-design.md` §4.
Plan 4a is merged (framework master 65d688b1, darkfoto main 5eebc81b). Plan 4c waits for specs 2, 3 and the
Win32UI cleanup, so 4b is the plan to write now. Execution line: `subagent` (CLAUDE.md standing rule), same
header conventions as the 4a plan (Global Constraints, `T`/`L` scratch and ledger dirs, Contracts C1…).

## Owner rulings (2026-10-10, this session)

1. **Every 16-bit PNG opens as Bgra16**, including plain 16-bit grey (colour type 0, no tRNS). This deviates
   from WIC only for that case; the parity test asserts the rule there instead of WIC.
2. **BMP gets a broad managed reader** (not the spec's "DibV5 + file header"): headers 12, 40, 52, 56, 108,
   124; 1/4/8/16/24/32-bit; BI_RGB, BI_BITFIELDS, RLE8, RLE4. Clipboard `DibV5` stays unchanged.

## Spec errata found (record in the plan's Assumptions)

- §4.1 says 16-bit grey types 0 and 4 decode to Bgra8. Measured: WIC reports 16-bit grey+alpha (type 4) and
  16-bit grey+tRNS as `Rgba64` → deep → Bgra16. Only plain Gray16 is reduced to 8 bits, along an irregular
  curve (half-float-like; plain rounding matches 62,867 of 65,536 values). Superseded by ruling 1.
- §4.1 says reading XMP iTXt is new. Measured: WIC already reads the PNG XMP iTXt today (re-serialized
  packet, 286 bytes from a 260-byte input) through `DocumentManager.ExtractBlocks`. `eXIf` is NOT read by WIC
  (null) — that part is new. Managed decoder stores the raw packet bytes.
- §4.2 superseded by ruling 2.

## WIC behaviour measured (scratch probes via WPF PngBitmapDecoder/BmpBitmapDecoder = WIC)

PNG: grey 1/2/4-bit scale exactly (×255, ×85, ×17); grey8+tRNS key → alpha 0 (WIC reports Indexed8);
rgb8+tRNS key → alpha 0; rgb16+tRNS → Rgba64 deep, key alpha 0; palette+tRNS → per-entry alpha, entries past
tRNS opaque; gAMA/cHRM/sRGB ignored. ICC from iCCP = decompressed profile.

BMP: 16-bit channels expand by **bit replication** (555: `(v<<3)|(v>>2)`, 565 green `(v<<2)|(v>>4)`);
32-bit BI_RGB (headers 40, 108, 124) **alpha ignored → 255**; alpha honoured **only** for BI_BITFIELDS with a
108/124-byte header and a non-zero alpha mask (56-byte header with alpha mask: ignored; 124 BI_RGB with alpha
mask: ignored); palette index out of range → opaque black (0,0,0,255); palette reserved byte ignored;
RLE skipped/undefined pixels (delta, early EOL/EOB) → opaque black; core (12-byte) header with 3-byte palette
entries works when the full 2^bpp palette is present; WIC rejects the 52-byte header and a palette that runs
past the pixel offset (managed reader may be lenient there). Top-down 24-bit fine.

## Code facts (verified 2026-10-10, master 454e357e)

- WIC PNG/BMP users to replace: `EngineRuntime.cs:141-200` (`_wicGate`, `_wicFactory`, `_wicDecoder`,
  `FactoryLocked`, `WicDecoder`, `Clipboard`, `Export`, `DisposeAsync` `_wicFactory?.Dispose()`);
  `DocumentManager.Open.cs` `DecodeToSurfaceAsync` (WIC branch at :287, `ExtractBlocks` :534-549,
  `IsWicDecodable` :638); `DocumentManager.Save.cs:43-61` (own `WicFactory`, `ExportService`, `DfpWriter`);
  `RecoveryManager.cs:363-370` `RenderPreview`; `Dfp/DfpPreview.cs` `RenderPng(revision, maxEdge, wic, sampler, ct)`;
  `Dfp/DfpWriter.cs:47-59` ctor `(WicEncoder, TileStore, ColorEngine, ITextBackend?)` (class internal);
  `Export/ExportService.cs:25-37,238-245` ctor `internal (IImageCodecBackend?, WicEncoder png, ColorEngine, ITextBackend?)`;
  `Clipboard/ClipboardCodec.cs:64-75,94-99,122` ctor `internal (WicFactory, TileStore, ITextBackend?)`.
  `WicEncoder.EncodePng`/`EncodeBmp` (only tests use EncodeBmp). Removing EngineRuntime's factory also
  closes register row 33's "DisposeAsync disposes _wicFactory without _wicGate" item.
- `CodecRegistry.cs:35,38,335,337` mark PNG/BMP `CodecSource.WicInbox` → change to `BuiltIn`;
  `OpenAsyncTests.cs:259` asserts WicInbox. darkfoto does not use `CodecSource`.
- Composite pixels handed to the PNG encoder are straight BGRA (WIC 32bppBGRA / 64bppRGBA); encode always
  RGBA colour type 6, 8 or 16 bpc (`PreMoveDfp.AssertSamePackage` decodes previews with `Testing/Png.cs`,
  which needs colour type 6 → 4 channels).
- `Dfp/Crc32.Compute(ReadOnlySpan<byte>)` suffices: a chunk's type+data are contiguous.
- `IRasterSink.Begin(SizeI, TileFormat, int exifOrientation = 1)`; `TileRasterSink` checks
  `DocumentLimits.CheckDimensions` in Begin (max 32,768/axis, 200 MP) and is IDisposable.
- `SafeBinaryReader` (ref struct): ReadU8/U16LE/U32LE/I32LE, ReadBytes, Skip, Position.
- `MalformedFileException(string, Exception?)` and `FileFormatException` live in namespace `Darkraise.Imaging`.
  `DocumentManager` is in namespace `Darkraise.Imaging.Formats` (block-scoped), so `Png.PngDecoder` /
  `Bmp.BmpDecoder` resolve to new namespaces `Darkraise.Imaging.Formats.Png` / `.Bmp`.
- AtomicFile: `Formats/AtomicFile.cs` (Rename with `File.Exists` + `MoveFileExW`, `GetDiskFreeSpaceExW`,
  `Translate` on `HResult & 0xFFFF`, `MakeHResult` ORs 0x80070000). SessionLock `IsSharingViolation`
  (`Recovery/SessionLock.cs:109`). Fault tests arm `save.temp-write@<scope>=112:1` (Win32 disk full).
- Tests to update mechanically: `new ClipboardCodec(new WicFactory(), ` (ClipboardCodecTests ×21,
  ClipboardSelectAllFastPathTests ×2, ClipboardCodecAccessTests ×1); `new ExportService(..., new WicEncoder(...), ...)`
  (ExportServiceTests, MetadataPreserveTests ×7, FaultInjectionTests, ExportGoldenTests, DfpMetadataRoundTripTests,
  CompositeSamplerParallelTests, FlattenToRgba8Tests); `new DfpWriter(new WicEncoder(factory), ...)`
  (DocumentRegistrationGuardTests, DfpSharedSurfaceTests, DfpRoundTripTests, PlacedSourceLoaderTests, DfpWriterTests);
  fixtures built with `WicEncoder.EncodePng` (MetadataPreserveTests:126, RawProbeTests:58, WicEncodeTests:32,61).
- ExportGoldens: re-record with `DARKRAISE_IMAGING_EXPORT_GOLDENS=record` running the test exe with
  `--filter-class Darkraise.Imaging.Tests.Formats.ExportGoldenTests`; only `png*` hashes may change.
- Benchmarks: no PNG throughput row; `export.estimate` reads 0 by construction (row 36). Plan should record a
  one-off managed-vs-WIC PNG encode/decode timing on a ~24 MP image in the ledger.
- No local Linux (no WSL, no Docker). Every test project is `net10.0`, so `Darkraise.Imaging.Tests` builds on
  Linux; module initialiser and TempHygiene use no native calls.

## Design decided (write into the plan's tasks with full code)

- **IoErrors** (`Formats/IoErrors.cs`): `IoFailure {Other, DiskFull, InUse}`, `IoPlatform {Windows, Linux, Bsd}`,
  `Classify(IOException)`, pure `Classify(int hResult, IoPlatform)` (Windows low 16 bits 0x70/0x27 disk full,
  0x20/0x21 in use; Unix whole HResult 28 disk full, EAGAIN 11 Linux / 35 BSD in use), `ToHResult(nativeError)`
  (OS shape for fault injection), `DiskFullError`. Tests: table rows + real two-FileShare.None-opens test +
  `/dev/full` write (skip where absent).
- **AtomicFile**: `File.Replace(tmp, final, null)`, on `FileNotFoundException` → `File.Move(tmp, final, true)`;
  free space via `DriveInfo` in try/catch; both imports gone; XML doc states the weakened durability. The
  "destination held exclusively → FileInUseException" test is Windows-only (Unix rename ignores flock).
- **PNG**: `PngChunkReader` (signature, IHDR first, valid depth/type combos, critical-chunk CRC failure →
  Malformed, ancillary bad CRC → skip, unknown critical → Malformed, PLTE/tRNS/iCCP/eXIf/iTXt XMP with 16 MiB
  inflate cap and failures → no metadata, IDAT segment list, EOF after IDAT accepted without IEND, APNG chunks
  skipped); `SegmentStream` over IDAT segments into `ZLibStream`; `PngFilters` (unfilter + encoder residuals,
  per-filter loops, min-sum-abs heuristic, ties keep lower type); row converter to Bgra8/Bgra16 per colour type
  with tRNS; sequential rows streamed in 256-row bands, Adam7 into a full buffer; `ReadExactly` truncation and
  `InvalidDataException` → Malformed; `PngDecoder.Decode(ReadOnlyMemory<byte>, IRasterSink, ct)` returns
  `PngDecodeResult(byte[]? IccProfile, MetadataBlocks Blocks)`; frame count 1; orientation 1 (eXIf not baked).
  `PngEncoder.Encode(ReadOnlySpan<byte>, SizeI, TileFormat)`: RGBA 8/16, `CompressionLevel.Optimal`, IDAT
  split at 1 MiB, deterministic.
- **BMP**: `BmpDecoder.Decode(ReadOnlySpan<byte>, IRasterSink, ct)` per ruling 2 and the WIC table above; RLE
  decodes into a full top-down buffer pre-filled opaque black; generic masks via bit-replication LUTs.
- **Parity test** (Windows suite, permanent rather than one-off): generated PNG matrix (every type/depth,
  interlace, filters 0-4, tRNS, palettes, iCCP) and every tracked repo PNG decode identically through managed
  and `WicDecoder.DecodeToSink`, except Gray16 (ruling 1); managed-encoded PNGs decode identically through WIC;
  generated BMP variants WIC accepts match WIC.
- **Portable CI**: `[Trait("Category", "Portable")]` on the new codec/IoErrors/AtomicFile tests, the four
  SessionLock facts in `Recovery/RelaunchTests.cs:133-235`, and a new engine round trip without Windows
  backends (save .dfp + decode preview.png + reopen; SnapshotNowAsync → ScanAsync → preview + RecoverAsync;
  clipboard PNG round trip; open PNG and BMP). `portable-tests.yml` gains an `imaging` job (ubuntu, macos):
  `dotnet build tests/Darkraise.Imaging.Tests/...csproj -c Release` then
  `dotnet tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.dll --filter-trait "Category=Portable" --no-ansi`.
  Unverifiable locally: a register row stays `verify` until the owner pushes a `feat/**` branch.

## Task outline drafted

1 baseline (imaging + editor suites, open.jpeg24/export.estimate, darkfoto App suite, WIC PNG timing) ·
2 IoErrors + SessionLock/Translate · 3 portable AtomicFile · 4 PNG chunk reader · 5 PNG pixel decode ·
6 PNG encoder · 7 PNG parity with WIC · 8 BMP reader (+ WIC parity) · 9 open/place through managed codecs
(+ CodecSource BuiltIn, ExtractBlocks gone, no-backend open tests) · 10 clipboard encode/decode ·
11 .dfp and recovery previews · 12 PNG export + goldens re-record · 13 remove WIC PNG/BMP (EncodePng/EncodeBmp,
EngineRuntime factory) + CHANGELOG · 14 Portable traits, round-trip test, CI job · 15 acceptance (seam guard
rg as in 4a Task 21 but expecting zero engine hits, suites vs baseline, benchmarks, darkfoto suites, register).

## Register rows to add when the plan is written

- 4b portable imaging subset on ubuntu/macos: `verify` until a `feat/**` push.
- Suspected adjacent bug: `WicEncoder.EncodeJpeg` stamps orientation 1 only when a carrier exists
  (`metadataSource.IsEmpty ? 0 : 1`), while `EncodeTiff` also checks stored blocks; after a .dfp reopen (carrier
  empty, ExifBlock stored) a JPEG export with Preserve may keep the source orientation over upright pixels.
  Unverified.
- `CodecRegistry` lists BMP as encodable (`CodecRegistry.cs:337`) but `ExportService` has no BMP options.
