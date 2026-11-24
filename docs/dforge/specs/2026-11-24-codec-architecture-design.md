# Codec architecture: module layout, pixel buffer, codec registry — design

**Written 2026-11-24.** M1 epic #1 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R1 and R13). darkraise-framework at `4f0d9d4a`.

**Execution strategy:** sequential — inline execution

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-24).

1. **Process.** "Full dforge flow".
2. **Pixel model.** Asked: a closed interleaved set, an open descriptor, or RGBA only. Answer: **"Open descriptor"** —
   a format descriptor (colour model including CMYK, YCbCr and Lab; channel order; sample type; alpha mode; planar or
   interleaved) so codecs can hand out native data such as CMYK or YUV.
3. **Decode output.** Asked: sink first with a buffer helper, owned buffer only, or both first-class. Answer:
   **"Both as first-class"** — each codec has a sink path and a region/buffer path (random access to a rectangle).
   Reading applied here: both are members of every codec's contract. A codec whose format allows random access
   implements region decode natively; every other codec inherits one shared implementation that streams rows and
   keeps only the rectangle (§3.4), so no codec is without either path.
4. **Input.** Answer: **"Random-access byte source"** — a small `IByteSource` (length, read at offset) with adapters for
   memory, files and seekable streams; a non-seekable stream is buffered by its adapter up to a cap.
5. **API break and versions.** Answer: **"Break now, ship as 2.x"** — the old seam is replaced outright with no shims;
   M1 releases v2.0.0 and later milestones v2.<n>.0; the programme spec's "v1.<n>.0" is corrected.
6. **Epub.** Answer: **"Move to Documents"** — `Darkraise.Text.Epub` becomes `Darkraise.Documents.Epub` in the same
   2.0 break.
7. **Approach.** Answer: **"New Codecs module, editor adapts"** — new pixel and codec namespaces; PNG, BMP and the WIC
   backend become codecs; the editor's import and export call the registry through a tile-store sink; the old
   `Formats` seam is deleted; layered formats (DFP, layered PSD, OpenRaster) stay with the document model.

## 1. Goal

One API through which every later epic decodes, identifies and encodes images, independent of the image editor's
document model, with the editor itself as its first consumer. After this epic a new codec is one class registered
in one place, and nothing in the codec path knows about tiles, layers or documents.

## 2. Scope

In: the module layout of the whole programme (§3.1); the pixel types (§3.2); the byte source (§3.3); the codec
contract, sinks, limits and registry (§3.4-§3.6); PNG, BMP, GIF encode and the host WebP encoder moved onto it;
the WIC backend turned into Windows codecs; the editor's flat-image import and export routed through the registry;
the old seam deleted; Epub moved; versions set to 2.x.

Out: any new format (JPEG, TIFF, WebP decode and the rest belong to their M2+ epics); SIMD kernels and the general
colour-conversion set (R12, M1 epic #6); metadata parsing (M2); applying ICC profiles (carried, never applied);
PSD's flattened composite as a codec (PSD stays a document format); video frame types beyond the planar descriptor
(M11).

## 3. Design

### 3.1 Module layout

All in `src/Darkraise` (R1). This fixes the programme spec's §7 list and adds three namespaces it lacked:

| Namespace | Holds |
|---|---|
| `Darkraise.IO` | `IByteSource` and its adapters — shared by images, PDF and media |
| `Darkraise.Imaging.Pixels` | `PixelFormat`, `PixelBuffer`, `PixelConverter` |
| `Darkraise.Imaging.Codecs` | `IImageCodec`, `IPixelSink`, `ImageInfo`, `DecodeLimits`, `CodecRegistry`, the shared sinks |
| `Darkraise.Imaging.Codecs.<Format>` | one namespace per format (`.Png`, `.Bmp`, `.Gif` now; `.Jpeg` and the rest later) |
| `Darkraise.Imaging.Formats` | stays: the editor's document formats only (DFP, layered PSD, DCP, export, clipboard, ingest) |
| `Darkraise.Documents.Epub` | the Epub reader and writer, moved from `Darkraise.Text.Epub` |

The remaining §7 names (`Darkraise.Imaging.Metadata`, `.Serving`, `Darkraise.Text`, `Darkraise.Graphics[.Svg]`,
`Darkraise.Pdf`, `Darkraise.Ocr`, `Darkraise.Numerics.Inference`, `Darkraise.Media`, `Darkraise.Html`, `Darkraise.Css`,
`Darkraise.Layout`, `Darkraise.Documents`, `Darkraise.Archives`) are confirmed unchanged. `Darkraise.IO`,
`Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` must not reference the editor's document model
(`Darkraise.Imaging.Documents`, `.Tiles`, `.Compositing`, `.History`, `.Formats` and the engine runtime types); an
architecture test enforces it (A12). From the rest of `Darkraise.Imaging` they may use only `SizeI` and `RectI`
(`Darkraise.Imaging.Primitives`) and `FileFormatException` with its subclasses — not `TileFormat`, and not
`Darkraise.Imaging.Color`; what a codec needs from there (bit-depth scaling) moves into `Darkraise.Imaging.Pixels`.
`Crc32`, used by PNG and DFP, moves from `Formats.Dfp` to `Darkraise.IO`.

### 3.2 Pixels

**`PixelFormat`** is a readonly record struct describing a layout, not an enum:

- `ColorModel`: `Gray`, `Rgb`, `Cmyk`, `YCbCr`, `Lab`.
- `ChannelOrder`: for `Rgb`, `Rgb` or `Bgr` with alpha first or last; for `Gray`, alpha last. `Cmyk` (C, M, Y, K, with
  an `Inverted` flag for Adobe-style stored values), `YCbCr` (Y, Cb, Cr) and `Lab` (L, a, b) have one fixed order.
- `SampleType`: `UInt8`, `UInt16`, `Float16`, `Float32`.
- `AlphaMode`: `None`, `Straight`, `Premultiplied`.
- `Layout`: `Interleaved` or `Planar`; for planar `YCbCr`, a `ChromaSubsampling` of 4:4:4, 4:2:2 or 4:2:0.

It answers `ChannelCount`, `PlaneCount`, `PlaneSize(plane, width, height)` (chroma planes round up on odd sizes),
`BytesPerPixel(plane)` and `MinStride(plane, width)`. A constructor refuses combinations that mean nothing (alpha on
planar YCbCr, a channel order on gray, subsampling on interleaved) with `ArgumentException`. Well-known static
instances: `Gray8/16`, `GrayAlpha8/16`, `Rgb8/16`, `Rgba8/16`, `Bgra8/16`, `RgbaHalf`, `RgbaFloat`, `Cmyk8/16`,
`YCbCr444/422/420Planar8`.

**`PixelBuffer`** (`IDisposable`) owns pooled memory for one frame: `Width`, `Height`, `Format`, one
`Memory<byte>` and stride per plane, `GetRow(plane, y)` as a span, plus the frame's `IccProfile` (bytes, or null) and
`Orientation` (EXIF 1-8, never baked in by a codec). Disposing returns the memory to the pool; use after dispose
throws `ObjectDisposedException`. `PixelBuffer.Wrap(Memory<byte>, …)` makes a non-owning buffer over the caller's
memory, so an encode of a composite the caller already holds copies nothing; disposing it releases nothing.

**`PixelConverter`** converts rows between formats. This epic implements exactly the conversions its consumers
need — every 8- and 16-bit `Gray`, `GrayAlpha`, `Rgb`, `Rgba` and `Bgra` format to and from `Bgra8`, `Bgra16`,
`Rgba8` and `Rgba16`
(8 to 16 bits multiplies by 257; 16 to 8 bits rounds, `(v * 255 + 32767) / 65535`) — as scalar code. Any other pair
throws `NotSupportedException` naming both formats; R12's epic adds the rest and the SIMD paths behind the same
entry point.

### 3.3 Byte sources

`IByteSource` (`IDisposable`): `long Length` and `int ReadAt(long offset, Span<byte> destination)` (returns fewer
bytes only at the end), thread-safe for concurrent reads. Disposing releases what the adapter opened itself (a file
handle, a buffered copy) and never the caller's stream or memory. Adapters on a static `ByteSource` class:

- `FromMemory(ReadOnlyMemory<byte>)`;
- `FromFile(string path)` — `RandomAccess.Read` on a `SafeFileHandle` (disposable, no shared position);
- `FromStream(Stream, long maxBufferedBytes = DecodeLimits.Default.MaxInputBytes)` — a seekable stream is read at
  offsets under a lock; a non-seekable stream is copied into memory first and fails with
  `ImageLimitExceededException` past `maxBufferedBytes`.

The one input cap a decode enforces is `DecodeLimits.MaxInputBytes`: the registry refuses a source whose `Length`
exceeds it before asking any codec. `maxBufferedBytes` only bounds the copy a non-seekable stream needs to have a
`Length` at all.

### 3.4 Codec contract

`IImageCodec`, one instance per format, stateless and safe to call concurrently:

- `ImageFormatInfo Format` — `Id` (lower-case string such as `"png"`, replacing the `FileFormat` enum), display name,
  MIME types, extensions.
- `CodecCapabilities Capabilities` — `Decode`, `Encode`, `NativeRegionDecode`, `MultiFrame`.
- `int SniffLength` (at most 4096) and `bool Sniff(ReadOnlySpan<byte> header)` — content only, never the extension;
  a shorter header than it needs returns false; it must not throw.
- `ImageInfo Identify(IByteSource, DecodeLimits, CancellationToken)` — format id, width, height, native
  `PixelFormat`, frame count (null when only a full scan could tell), orientation, ICC profile, and the raw EXIF and
  XMP blocks; it allocates nothing proportional to the pixel count.
- `ImageInfo Decode(IByteSource, DecodeRequest, IPixelSink, CancellationToken)` — the sink path; it returns the same
  `ImageInfo` `Identify` would (EXIF, XMP, frame count when known), so a caller never parses a file twice. `DecodeRequest` holds the
  frame index, an optional region (`RectI`) and the `DecodeLimits`.
- `PixelBuffer DecodeRegion(IByteSource, int frame, RectI region, DecodeLimits, CancellationToken)` — the buffer
  path, a default interface method that runs `Decode` with the region set and the sink wrapped in `RegionSink`
  (below). A codec whose format allows random access honours `DecodeRequest.Region` in `Decode` by reading and
  emitting only the rows and blocks the region needs, and sets `NativeRegionDecode` so a caller can tell a cheap
  region decode from a full one; any other codec ignores the region and `RegionSink` crops. Regions are in stored
  pixel coordinates, before EXIF orientation is applied.
- `void Encode(IReadOnlyList<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken)` — for a
  codec with `Encode`; `EncodeFrame` is a `PixelBuffer` plus its delay. `EncoderOptions` (the base record) carries
  `ImageMetadata? Metadata` — ICC profile, EXIF and XMP blocks — and the codec's `MetadataSupport` (which of the
  three its container can hold) tells a caller what will be dropped. More than one frame on a codec without
  `MultiFrame` throws `ArgumentException`. `EncoderOptions` is a base record; each codec defines its own subclass
  (`PngEncoderOptions`, a WIC `JpegEncoderOptions` with quality and subsampling, and so on).

**`IPixelSink`**: `Begin(ImageHeader)` (size, `PixelFormat`, orientation, ICC profile) once, then
`WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)` top-down per plane with no gaps.
A codec whose bitstream is interlaced or progressive (Adam7, progressive JPEG) buffers internally and still emits
final rows in order. When a request has a region, the codec emits only rows of the region (it may emit whole rows;
the sink crops columns). Shared sinks in `Darkraise.Imaging.Codecs`: `BufferSink` (fills a `PixelBuffer`),
`RegionSink` (keeps only the rectangle: memory is the rectangle plus the rows of one `WriteRows` call), `ConvertingSink` (converts to a
target format through `PixelConverter` before passing rows on).

**Errors (R2).** `DecodeLimits` holds `MaxWidth`, `MaxHeight`, `MaxPixels`, `MaxFrames`, `MaxDecompressedBytes`,
`MaxNestingDepth` and `MaxInputBytes`, with defaults on `DecodeLimits.Default`. A codec checks declared sizes against
them before allocating for them and throws `ImageLimitExceededException`. Malformed input throws
`MalformedFileException`; both derive from the existing `FileFormatException`. A codec checks its token at
least once per row and per compressed block, as R2 says. The registry wraps any other exception from a codec's
`Sniff`, `Identify`, `Decode` or `Encode` in a `FileFormatException` naming the codec's format id, with the original
as its inner exception; `OperationCanceledException` passes through.

`DecodeLimits.Default`: `MaxWidth` and `MaxHeight` 65,535; `MaxPixels` 268,435,456 (256 megapixels); `MaxFrames`
10,000; `MaxDecompressedBytes` and `MaxInputBytes` 2 GiB; `MaxNestingDepth` 64.

### 3.5 Registry

`CodecRegistryBuilder` collects codecs with `Add(IImageCodec, int priority = 0)` and builds an immutable,
thread-safe `CodecRegistry`. `CodecRegistry.CreateDefault()` holds the built-ins (PNG, BMP, GIF encode). For each
operation the registry picks, among the codecs with the needed capability, the one with the highest priority,
then the earliest added. Built-ins register at 0; the Windows codecs at `CodecPriority.SystemFallback` (-100), so a
portable codec for the same id wins once it exists; a host codec defaults to 0 and passes a higher priority to
override a built-in.

`CodecRegistry` offers `Detect(IByteSource)` (reads the longest `SniffLength` once and asks codecs in priority order;
null when none matches), `Find(string formatId, CodecCapabilities needed)`, and the convenience calls `Identify`,
`Decode(source, request, sink)`, `DecodeToBuffer(source, frame, limits, PixelFormat? target, ct)`, `DecodeRegion(...)` and
`Encode(formatId, frames, output, options, ct)`. The registry also holds a table of known-format signatures independent of the codecs (JPEG, TIFF, GIF, WebP, BMP,
PNG, HEIF/AVIF, JPEG XL, PSD), so content no codec claims but the table names throws `CodecUnavailableException`
naming the format; content nothing recognises throws the existing `UnsupportedFormatException`. The
calls are synchronous CPU work with a token, as the codecs are; callers that need async wrap them.

### 3.6 What moves

- **PNG** (`PngDecoder`, `PngEncoder`, filters, chunk reader) becomes `Codecs.Png.PngCodec`, emitting its native
  format: gray at 1, 2 or 4 bits scaled to `Gray8`; gray and RGB at 8 or 16 bits as `Gray*`/`Rgb*`, or as
  `GrayAlpha*`/`Rgba*` at the same depth when a tRNS key is present; gray-alpha and RGBA as stored; palette images
  as `Rgb8`, or `Rgba8` when the palette has transparency. `PngImage`'s
  helper is replaced by `CodecRegistry.DecodeToBuffer`. The direct callers of `PngDecoder`/`PngEncoder`/`PngImage`
  move onto the codec: `DfpPreview`, `ClipboardCodec`, `SignaturePad`, and in `Darkraise.Games` the DontStarve
  `ScmlExport`, `SpineExport`, `ScmlImport` and `ScmlUpdate`.
- **BMP** becomes `Codecs.Bmp.BmpCodec` (decode).
- **GIF**: the animation writer, quantizer and LZW become `Codecs.Gif.GifCodec` (encode, multi-frame).
- **WebP encode**: `IWebPEncoder` is deleted; a host supplies WebP as an `IImageCodec` with `Encode`.
  `WebPContainer` stays where it is until the WebP epic.
- **Windows**: `WindowsImageCodecs` in `Darkraise.Win32UI` becomes one `IImageCodec` per WIC format (JPEG, TIFF and
  GIF decode, HEIC, AVIF, JPEG XL; JPEG and TIFF encode), added by `CodecRegistryBuilder.AddWindowsCodecs()` at the
  fallback priority. In this epic they keep today's output: WIC's format converter yields `Bgra8` or `Rgba16`, and
  `Identify` reports that format, so CMYK, YCbCr and float sources keep opening as they do now. No WIC codec is
  registered for camera raw. Store codec status moves off the core registry to `WindowsCodecStore.Query()` in
  `Darkraise.Win32UI`, returning format ids.
- **Document sniff before the registry.** `Darkraise.Imaging.Formats` keeps an internal `DocumentFormatSniffer`
  holding today's DFP and PSD signatures and the camera-raw refine (up to 64 KiB of IFD0 plus the extension, moved
  from the old `CodecRegistry.ProbeAsync`). `DocumentManager`'s open and place run it first: DFP and PSD take their
  own paths, raw raises `NeedsDevelopException` as now, and only everything else goes to `CodecRegistry.Detect`.
  `IRawDecoder.DecodeCameraSpace` takes an `IPixelSink` in place of `IRasterSink`.
- **`ConvertingSink`** turns an unsupported format pair into `CodecUnavailableException`, never a
  `NotSupportedException`, so a host's open handler sees only `FileFormatException` subclasses.
- **Editor**: `EngineOptions` takes a `CodecRegistry` (default `CodecRegistry.CreateDefault()`) in place of
  `Codecs`, `SystemCodecs` and `WebPEncoder`. `DocumentManager`'s flat-image open detects and decodes through the
  registry into `TileRasterSink`, which now implements `IPixelSink` and converts to `Bgra8`/`Bgra16` with
  `ConvertingSink`. `ExportService` encodes through `CodecRegistry.Encode`.
  `ExportSettings.Format` becomes the codec's format id (a string); the preset JSON reads an id case-insensitively,
  so a 1.x preset's `"Jpeg"` reads as `"jpeg"` and saved presets survive. `FormatOptions` stays the persisted editor
  settings and `ExportService` maps each to its codec's `EncoderOptions` subclass; `WebPUnavailableNote` stays and
  shows when no codec encodes `"webp"`. The editor's `ExportAsViewModel` and `ExportOptionsViewModels` key on format
  ids. DFP, layered PSD, PSD flattened open,
  OpenRaster and DCP keep their own paths.
- **Deleted**: `IImageCodecPlugin`, `IImageCodecBackend`, `IRasterSink`, `SystemDecodeResult`, `MetadataCarry`'s
  backend carrier, `FileFormat`, `CodecSource`, `ProbeResult` and the old `CodecRegistry`. Metadata preservation on
  export carries the decoded `ImageInfo` blocks (EXIF, XMP, ICC) as `EncoderOptions.Metadata` instead of the WIC
  backend's opaque carrier, so a
  WIC-to-WIC export no longer copies blocks other than those three (IPTC, maker-specific blocks): an accepted loss in
  the 2.0 break, which the metadata epic (M2) restores portably.
- **Epub**: `src/Darkraise/Text/Epub` moves to `src/Darkraise/Documents/Epub`, namespace `Darkraise.Documents.Epub`.
  darkhold (6 files) updates its usings when it adopts 2.0.
- **Versions**: `VersionPrefix` stays 2.0.0; the programme spec and roadmap say v2.<n>.0 per milestone.

### 3.7 Testing

Every test runs on CI (constraint 3: never on the dev host): the portable suite on Linux and macOS, the Windows suite
for the WIC codecs and the editor. Fixtures: the existing PNG and BMP test images, plus generated images for each
pixel format. The existing editor import and export tests are the regression net for §3.6 and stay unchanged in
what they assert.

## Acceptance

A1. [test, high] `CodecRegistry.Detect` names PNG, BMP and every WIC-routed format from content alone: a PNG renamed `.jpg` is detected as PNG, bytes no codec claims return null, and decoding them throws `CodecUnavailableException` when the signature table names their format (a JPEG on a host with no JPEG codec) and `UnsupportedFormatException` otherwise.
A2. [test, medium] `Identify` on a 20000×20000 PNG returns its size, native `PixelFormat`, frame count, orientation and ICC profile while allocating under 1 MiB. Q: is 1 MiB the right bound for "nothing proportional to the pixel count"?
A3. [test, high] PNG decode emits the native format §3.6 maps for every colour type and depth, including 1-, 2- and 4-bit gray, tRNS-keyed gray and RGB at 8 and 16 bits, and palettes with and without transparency; converted to `Bgra8`/`Bgra16`, every fixture equals what the current decoder produces.
A4. [test, high] For PNG, BMP and every WIC decoder, `DecodeRegion` returns exactly the pixels of the same rectangle cut from a full decode, including rectangles touching each edge, a 1×1 rectangle, and a file with EXIF orientation 6 (the region in stored coordinates).
A5. [test, medium] A 100×100 `DecodeRegion` of a non-interlaced 8000×8000 PNG through the shared `RegionSink` allocates under 8 MiB. Q: is 8 MiB (the rectangle plus the rows of one `WriteRows` call) the right bound?
A6. [test, high] Memory, file, seekable-stream and non-seekable-stream byte sources give byte-identical decodes of every fixture; a non-seekable stream longer than its cap fails with `ImageLimitExceededException`.
A7. [test, neg, high] A file whose header declares a width, height or pixel count over the `DecodeLimits` fails with `ImageLimitExceededException` before any allocation sized from those values.
A8. [test, neg, high] Every truncation of every PNG and BMP fixture, and every single-byte corruption of a small fixture's header, fails only with a `FileFormatException` subclass — never `IndexOutOfRangeException`, `OutOfMemoryException`, a crash or a hang over 10 s.
A9. [test, high] A token canceled during a large decode stops it with `OperationCanceledException` before the next row or block is decoded.
A10. [test, high] Of two codecs for one format id, the higher priority wins detection, decode and encode; the Windows codecs lose to a portable codec registered for the same id at the default priority.
A11. [test, high] `PngCodec.Encode` then decode round-trips every 8- and 16-bit interleaved format it supports bit-exactly; `GifCodec` encodes a multi-frame animation that decodes back with its frame count and delays.
A12. [test, neg, high] No type in `Darkraise.IO`, `Darkraise.Imaging.Pixels` or `Darkraise.Imaging.Codecs*` references a type in the editor's document model (signatures and method bodies), checked by an architecture test.
A13. [test, neg, high] `IImageCodecPlugin`, `IImageCodecBackend`, `IRasterSink`, `FileFormat` and the old `CodecRegistry` are absent from the public API, and no type remains under `Darkraise.Text.Epub`; the Epub types live under `Darkraise.Documents.Epub` with their tests passing.
A14. [test, high] The editor opens PNG, BMP, WIC JPEG/TIFF/GIF (a CMYK JPEG among them) and a host codec's format through the registry, and exports PNG, GIF, WIC JPEG/TIFF and host WebP through it, a JPEG and a TIFF export keeping EXIF, XMP and ICC; the existing editor import and export tests pass with their assertions unchanged, except assertions on the WIC carrier's extra blocks, which §3.6 drops.
A15. [test, high] Each well-known `PixelFormat` reports the right channel count, plane count, plane sizes and minimum stride for odd widths and heights, and meaningless combinations throw `ArgumentException`.
A16. [test, high] `PixelConverter` converts every supported pair bit-exactly by §3.2's rules and throws `NotSupportedException` naming both formats for any other pair.
A17. [test, high] `CorePortabilityTests` passes and the core project builds with zero warnings, AOT and trimming analyzers included (R1).
A18. [test, medium] Every public type and member in the namespaces of §3.1's first four rows carries XML documentation, checked by a test over the generated documentation file (the project suppresses CS1591, so the build alone cannot), and the `Darkraise.Imaging.Codecs` README section's sample compiles and runs as a test. Q: should the README sample be executed by a test, or is compiling it enough?

A19. [test, neg, high] A CR2, NEF and DNG file still raise `NeedsDevelopException` on open and place, and a plain TIFF renamed `.nef` opens as a flat image.
A20. [test, neg, high] A 1.x `export-presets.json` (enum names such as `"Jpeg"`, `"WebP"`) loads every preset, and saving afterwards writes all of them back.
A21. [test, neg, high] An exception other than cancellation or a `FileFormatException` thrown by a registered codec's `Sniff`, `Identify`, `Decode` or `Encode` reaches the caller as a `FileFormatException` naming the codec's format id.

## Riskiest assumption

That the editor's flat-image import can go through a generic `IPixelSink` plus `ConvertingSink` into the tile store
with output identical to today's direct BGRA path, and without making opens noticeably slower: today the WIC backend
hands `TileRasterSink` BGRA rows directly, and the new path inserts a format descriptor check and a row conversion
(an identity copy for BGRA sources). Evidence: unverified — the plan's first task verifies it, by routing PNG import
through the new sink, running the editor import tests, and timing the open of a 24-megapixel PNG before and after on
the same CI runner (within 10%).

## Critic findings

Architecture critic (`dforge:judge-opus`, 2026-11-24): 0 Blocker, 4 High, 9 Medium, 6 Nit — all fixed in the spec.

- [High] Editor open dispatch and the camera-raw divert lost their probe — fixed: `DocumentFormatSniffer` runs before
  `Detect` (§3.6), `IRawDecoder` moves to `IPixelSink`, no WIC raw codec; A19.
- [High] WIC "native" output would break CMYK/float opens — fixed: WIC codecs emit `Bgra8`/`Rgba16` in this epic,
  `ConvertingSink` throws `CodecUnavailableException`; CMYK JPEG in A14.
- [High] Deleting `FileFormat` would silently lose saved export presets — fixed: format ids read case-insensitively,
  `FormatOptions` mapped to `EncoderOptions`, editor dialogs listed; A20.
- [High] Encode had no metadata field — fixed: `EncoderOptions.Metadata` and `MetadataSupport`; A14 extended.
- [Medium] Decode could not return EXIF/XMP/frame count — fixed: `Decode` returns `ImageInfo`.
- [Medium] Known format without a codec / duplicate exception — fixed: signature table, `CodecUnavailableException`,
  existing `UnsupportedFormatException` reused; A1.
- [Medium] Host codec exceptions undefined — fixed: registry wraps them; A21.
- [Medium] Cancellation weaker than R2 — fixed: per row and per block; A9.
- [Medium] Pooled-only `PixelBuffer` forces a copy; direct PNG callers unlisted — fixed: `PixelBuffer.Wrap`, callers
  listed.
- [Medium] PNG tRNS and low-bit gray mapping — fixed: full mapping in §3.6; A3.
- [Medium] A12 boundary (Crc32, TileFormat, Color) — fixed: `Crc32` to `Darkraise.IO`, allowance narrowed to
  `SizeI`/`RectI` and the exceptions.
- [Medium] `DecodeLimits` defaults and two input caps — fixed: defaults stated, one enforced input cap.
- [Medium] Region vs EXIF orientation — fixed: stored coordinates; A4.
- [Nit] Two region paths, unread flag — fixed: one path, flag is caller information.
- [Nit] `DecodeToBuffer` target format, `Rgba8` — fixed.
- [Nit] A5 vs interlaced PNG — fixed: non-interlaced.
- [Nit] `ChannelOrder` for CMYK/YCbCr/Lab — fixed.
- [Nit] Store codec status home — fixed: `WindowsCodecStore.Query()`.
- [Nit] `IByteSource` disposal — fixed.
