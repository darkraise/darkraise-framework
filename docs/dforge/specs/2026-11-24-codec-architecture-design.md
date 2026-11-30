# Codec architecture: module layout, pixel buffer, codec registry — design

**Written 2026-11-24.** M1 epic #1 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R1 and R13). darkraise-framework at `4f0d9d4a`.

**Execution strategy:** sequential — inline execution; two plans in sequence on `feat/codec-architecture`, merged once (§3.8).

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
8. **Metadata beyond EXIF and XMP** (Fable, spec review). Asked: accept losing IPTC and maker blocks on a WIC-to-WIC
   export, add an IPTC block now, or keep an opaque carrier. Answer: **"Add IPTC block now"** — IPTC-IIM becomes a
   fourth raw block in `ImageInfo`, `ImageMetadata` and `MetadataSupport`, read and written by the WIC codecs.
   Maker-specific blocks outside EXIF remain an accepted loss.
9. **Extension hint** (Fable, spec review). Asked: content-only detection, or an extension hint now. Answer:
   **"Add extension hint now"** — `Detect(source, string? extensionHint)`, consulted only after every `Sniff` misses.
10. **Failure types' home** (Fable, spec review). Answer: **"Stay in Imaging"** — `FileFormatException` and its
   subclasses stay in `Darkraise.Imaging` for 2.0; R2's failure type means that family in every later epic.

Early CI: every task — programme constraint 3 (builds and tests run only on CI on the pushed feature branch, never on
the dev host), so each task's verification is a CI run of `feat/codec-architecture`.

## 1. Goal

One API through which every later epic decodes, identifies and encodes images, independent of the image editor's
document model, with the editor itself as its first consumer. After this epic a new codec is one class registered
in one place, and nothing in the codec path knows about tiles, layers or documents.

## 2. Scope

In: the module layout of the whole programme (§3.1); the pixel types (§3.2); the byte source (§3.3); the codec
contract, sinks, limits and registry (§3.4-§3.6); PNG, BMP, GIF encode and the host WebP encoder moved onto it;
the WIC backend turned into Windows codecs; the editor's flat-image import and export routed through the registry;
the old seam deleted; Epub moved; versions set to 2.x. Delivered as two plans (§3.8).

Out: any new format (JPEG, TIFF, WebP decode and the rest belong to their M2+ epics); SIMD kernels and the general
colour-conversion set (R12, M1 epic #6); metadata parsing (M2); applying ICC profiles (carried, never applied);
embedding a document's ICC profile on export (the colour epic, R32); PSD's flattened composite as a codec (PSD stays
a document format); video frame types beyond the planar descriptor (M11).

## 3. Design

### 3.1 Module layout

All in `src/Darkraise` (R1). This fixes the programme spec's §7 list and adds three namespaces it lacked:

| Namespace | Holds |
|---|---|
| `Darkraise.IO` | `IByteSource` and its adapters — shared by images, PDF and media |
| `Darkraise.Imaging.Pixels` | `PixelFormat`, `ChromaSubsampling`, `PixelBuffer`, `PixelConverter` |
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
(`Darkraise.Imaging.Primitives`) and `FileFormatException` with its subclasses (which stay in `Darkraise.Imaging`
for 2.0 and are the failure type R2 means for every parser of the programme, PDF and media included) — not `TileFormat`, and not
`Darkraise.Imaging.Color`; what a codec needs from there (bit-depth scaling) moves into `Darkraise.Imaging.Pixels`.
`Crc32`, used by PNG and DFP, moves from `Formats.Dfp` to `Darkraise.IO`.

### 3.2 Pixels

**`PixelFormat`** is a readonly record struct describing a layout, not an enum:

- `ColorModel`: `Gray`, `Rgb`, `Cmyk`, `YCbCr`, `Lab`.
- `ChannelOrder`: for `Rgb`, `Rgb` or `Bgr` with alpha first or last; for `Gray`, alpha last. `Cmyk` (C, M, Y, K, with
  an `Inverted` flag for Adobe-style stored values), `YCbCr` (Y, Cb, Cr) and `Lab` (L, a, b) have one fixed order.
- `SampleType`: `UInt8`, `UInt16`, `Float16`, `Float32`.
- `AlphaMode`: `None`, `Straight`, `Premultiplied`.
- `Layout`: `Interleaved` or `Planar`; for planar `YCbCr`, a `ChromaSubsampling` of `Y444`, `Y422` or `Y420`. This is
  the one `ChromaSubsampling` enum: the existing `Darkraise.Imaging.Formats.ChromaSubsampling` moves to
  `Darkraise.Imaging.Pixels` and serves both the planar descriptor and the JPEG options; preset JSON values keep their
  names.

It answers `ChannelCount`, `PlaneCount`, `PlaneSize(plane, width, height)` (chroma planes round up on odd sizes),
`BytesPerPixel(plane)` and `MinStride(plane, width)`. A constructor refuses combinations that mean nothing (a channel
order on gray, subsampling on interleaved), and alpha on planar YCbCr, which is not supported in this epic, with
`ArgumentException`. Well-known static instances: `Gray8/16`, `GrayAlpha8/16`, `Rgb8/16`, `Rgba8/16`, `Bgra8/16`,
`RgbaHalf`, `RgbaFloat`, `Cmyk8/16`, `YCbCr444/422/420Planar8`.

Sample conventions: samples wider than a byte are in host byte order (little-endian on all four platforms; a codec
swaps at its boundary). `UInt16` samples use the full 0-65535 range; a codec scales a 9-15 bit source up as §3.6
scales low-bit gray, and reports the source depth in `ImageInfo.BitsPerSample`. The well-known alpha formats are
`Straight`.

**`PixelBuffer`** (`IDisposable`) owns pooled memory for one frame: `Width`, `Height`, `Format`, one
`Memory<byte>` and stride per plane, `GetRow(plane, y)` as a span, plus the frame's `IccProfile` (bytes, or null) and
`Orientation` (EXIF 1-8, never baked in by a codec). Disposing returns the memory to the pool; use after dispose
throws `ObjectDisposedException`. `PixelBuffer.Wrap(Memory<byte>, …)` makes a non-owning buffer over the caller's
memory, so an encode of a composite the caller already holds copies nothing; disposing it releases nothing.
`BufferSink` and `PixelBuffer` refuse, with `ImageLimitExceededException` before allocating, a plane larger than
`Array.MaxLength` bytes.

**`PixelConverter`** converts rows between formats. This epic implements exactly the conversions its consumers
need, as scalar code: from every 8- and 16-bit `Gray`, `GrayAlpha`, `Rgb`, `Rgba` and `Bgra` format (straight alpha)
into `Bgra8`, `Bgra16`, `Rgba8` and `Rgba16` only. Gray replicates into R, G and B, a missing alpha becomes the
maximum, channels permute, and depth changes by these formulas: 8 to 16 bits multiplies by 257; 16 to 8 bits rounds,
`(v * 255 + 32767) / 65535`. Colour to gray, any premultiplied pair and every other pair throw
`NotSupportedException` naming both formats; R12's epic adds the rest and the SIMD paths behind the same entry point.

### 3.3 Byte sources

`IByteSource` (`IDisposable`): `long Length` and `int ReadAt(long offset, Span<byte> destination)` (returns fewer
bytes only at the end), thread-safe for concurrent reads. Disposing releases what the adapter opened itself (a file
handle, a buffered copy) and never the caller's stream or memory. Adapters on a static `ByteSource` class:

- `FromMemory(ReadOnlyMemory<byte>)`;
- `FromFile(string path)` — `RandomAccess.Read` on a `SafeFileHandle` (disposable, no shared position);
- `FromStream(Stream stream, long maxBufferedBytes)`, with no default (`DecodeLimits.Default.MaxInputBytes` is not a
  compile-time constant, and `Darkraise.IO` must not reference `Darkraise.Imaging.Codecs`) — a seekable stream is read
  at offsets under a lock; a non-seekable stream is copied into one array first and fails with
  `ImageLimitExceededException` past `min(maxBufferedBytes, Array.MaxLength)`. Offset 0 is the stream's position when
  wrapped; the caller must not use the stream until the source is disposed.

The one input cap a decode enforces is `DecodeLimits.MaxInputBytes`: the registry refuses a source whose `Length`
exceeds it before asking any codec. `maxBufferedBytes` only bounds the copy a non-seekable stream needs to have a
`Length` at all.

### 3.4 Codec contract

`IImageCodec`, one instance per format, stateless and safe to call concurrently:

- `ImageFormatInfo Format` — `Id` (lower-case string such as `"png"`, replacing the `FileFormat` enum), display name,
  MIME types, extensions. Format ids compare ordinally, and `CodecRegistryBuilder` rejects one that is not lower case.
- `CodecCapabilities Capabilities` — `Decode`, `Encode`, `NativeRegionDecode`, `MultiFrameDecode`, `MultiFrameEncode`.
  A member outside a codec's capabilities throws `NotSupportedException`, and the registry never calls it.
- `IReadOnlyList<PixelFormat> EncodeFormats` — the formats `Encode` accepts (empty without `Encode`). A frame in
  another format throws `ArgumentException` naming the accepted ones; the registry does not convert.
- `int SniffLength` (at most 4096) and `bool Sniff(ReadOnlySpan<byte> header)` — content only, never the extension;
  a shorter header than it needs returns false; it must not throw. A codec whose format has a weak or no signature
  also overrides `bool SniffWithHint(ReadOnlySpan<byte> header, string extension)` (default false; `extension` lower
  case with its dot), which the registry asks only after every codec's `Sniff` has missed.
- `ImageInfo Identify(IByteSource, DecodeLimits, CancellationToken)` — format id, width, height, native
  `PixelFormat`, `BitsPerSample` (the source depth, for a palette image the index depth), frame count (null when only a full scan could tell),
  orientation, ICC profile, and the raw EXIF, XMP and IPTC blocks; it allocates nothing proportional to the pixel count.
- `ImageInfo Decode(IByteSource, DecodeRequest, IPixelSink, CancellationToken)` — the sink path; it returns the same
  `ImageInfo` `Identify` would (EXIF, XMP, frame count when known), so a caller never parses a file twice.
  `DecodeRequest` holds the frame index, an optional region (`RectI`) and the `DecodeLimits`.
- `PixelBuffer DecodeRegion(IByteSource, int frame, RectI region, DecodeLimits, CancellationToken)` — the buffer
  path, a default interface method that runs `Decode` with the region set and the sink wrapped in `RegionSink`
  (below). With `DecodeRequest.Region` set, a codec with `NativeRegionDecode` reads only what the region needs and sets
  `ImageHeader.Extent` to any rectangle that contains the region (the rows, strips or tiles it must decode); the flag
  lets a caller tell a cheap region decode from a full one. Every other codec ignores the region, sets `Extent` to the
  whole image and may stop after the region's last row. Regions are in stored pixel coordinates, before EXIF
  orientation is applied.
- `void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken)` — for a
  codec with `Encode`; `EncodeFrame` is a `PixelBuffer` plus its delay. The codec pulls one frame at a time and holds
  no earlier frame's pixels unless its format requires them; the caller may reuse a frame's buffer once the
  enumerator advances. `EncoderOptions` (the base record) carries `ImageMetadata? Metadata` — ICC profile, EXIF, XMP
  and IPTC-IIM blocks — and the codec's `MetadataSupport` (which of the four its container can hold) tells a caller what will
  be dropped. More than one frame on a codec without `MultiFrameEncode` throws `ArgumentException`. `EncoderOptions`
  is a base record; each codec defines its own subclass (`PngEncoderOptions`, a WIC `JpegEncoderOptions` with quality
  and subsampling, and so on). An encoder writes each frame's `PixelBuffer.Orientation` as the output's orientation:
  when it writes an EXIF block it sets tag 0x0112 to that value, replacing whatever the block carried.

**Metadata blocks.** The EXIF block is the TIFF-structured payload starting at its byte-order mark (the form PNG's
eXIf chunk holds), without `Exif\0\0` or an APP1 marker; the XMP block is the UTF-8 packet. The WIC codecs convert at
their boundary, and a `.dfp` `exif.bin` written before this change is accepted in either form.

**`IPixelSink`**: `Begin(ImageHeader)` once, then `WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows,
int stride)`. `ImageHeader` holds the size, `PixelFormat`, orientation, ICC profile and `RectI Extent`: the
rectangle, in stored coordinates, that the codec will deliver (the whole image without a region). `ImageHeader` is
final at `Begin`: a codec resolves orientation and ICC before the first row. `WriteRows` delivers rows `Extent.Width`
pixels wide, `y` counted from `Extent.Top`, top-down per plane with no gaps; the planes of a planar format may arrive
interleaved in any order, each top-down. A codec whose bitstream is interlaced or progressive (Adam7, progressive
JPEG) buffers internally and still emits final rows in order. Shared sinks in `Darkraise.Imaging.Codecs`:
`BufferSink` (fills a `PixelBuffer`), `RegionSink` (crops `Extent` to the region; memory is the rectangle plus the
rows of one `WriteRows` call), `ConvertingSink` (converts to a target format through `PixelConverter` before passing
rows on, and passes rows through without a copy when source and target formats are equal). A caller who passes a
region with its own sink receives `Extent`, and uses `DecodeRegion` to get exactly the rectangle.

**Errors (R2).** `DecodeLimits` holds `MaxWidth`, `MaxHeight`, `MaxPixels`, `MaxFrames`, `MaxDecompressedBytes`,
`MaxNestingDepth` and `MaxInputBytes`, with defaults on `DecodeLimits.Default`. A codec checks declared sizes against
them before allocating for them and throws `ImageLimitExceededException`. Malformed input throws
`MalformedFileException`; both derive from the existing `FileFormatException`. A codec checks its token at least once
per row or per block (a compressed block, or a band of at most 256 rows), as R2 says. The registry checks capability
and frame count itself (`ArgumentException`, `CodecUnavailableException`) before calling a codec. From the codec's
`Sniff`, `Identify`, `Decode` or `Encode` it passes through `OperationCanceledException`, `FileFormatException`,
`IOException` (the source or the output stream failed) and `OutOfMemoryException`, and wraps anything else in a new
`CodecFaultException : FileFormatException` carrying the codec's format id, with the original as its inner
exception. Fuzz targets (R3) call codecs directly.

`DecodeLimits.Default`: `MaxWidth` and `MaxHeight` 65,535; `MaxPixels` 268,435,456 (256 megapixels); `MaxFrames`
10,000; `MaxDecompressedBytes` and `MaxInputBytes` 2 GiB; `MaxNestingDepth` 64.

### 3.5 Registry

`CodecRegistryBuilder` collects codecs with `Add(IImageCodec, int priority = 0)` and builds an immutable,
thread-safe `CodecRegistry`. `CodecRegistry.CreateDefault()` holds the built-ins (PNG, BMP, GIF encode), and
`CodecRegistry.ToBuilder()` returns a builder holding its codecs and priorities. For encoding and `Find` the registry
picks, among the codecs with the needed capability, the one with the highest priority, then the earliest added;
detection asks in that order and decoding uses the codec that matched; A10 holds when both codecs recognise the content.
Built-ins register at 0; the Windows codecs at `CodecPriority.SystemFallback` (-100), so a portable codec for the
same id wins once it exists; a host codec defaults to 0 and passes a higher priority to override a built-in.
`CodecRegistry.Codecs` (`IReadOnlyList<IImageCodec>`) lists the codecs in resolution order.

`CodecRegistry` offers `Detect(IByteSource, string? extensionHint = null)` (reads the longest `SniffLength` once and
asks only codecs with `Decode`, in priority order, then — only when every `Sniff` missed and a hint was given —
their `SniffWithHint` in the same order; returns an `ImageFormatInfo?` — a format, not a codec — null when none matches; decoding uses the
codec whose `Sniff` (or `SniffWithHint`) matched), `Find(string formatId, CodecCapabilities needed)`, and the convenience calls `Identify`,
`Decode(source, request, sink)`, `DecodeToBuffer(source, frame, limits, PixelFormat? target, ct)`, `DecodeRegion(...)`
and `Encode(formatId, frames, output, options, ct)`. The registry also holds a table of known-format signatures
independent of the codecs (JPEG, TIFF, GIF, WebP, BMP, PNG, HEIF/AVIF, JPEG XL, PSD), so content no codec claims but
the table names throws `CodecUnavailableException` naming the format; content nothing recognises throws the existing
`UnsupportedFormatException`. The registry treats camera raw as TIFF; the refine is the editor's (§3.6). The calls
are synchronous CPU work with a token, as the codecs are; callers that need async wrap them.

### 3.6 What moves

- **PNG** (`PngDecoder`, `PngEncoder`, filters, chunk reader) becomes `Codecs.Png.PngCodec`, emitting its native
  format: gray at 1, 2 or 4 bits scaled to `Gray8`; gray and RGB at 8 or 16 bits as `Gray*`/`Rgb*`, or as
  `GrayAlpha*`/`Rgba*` at the same depth when a tRNS key is present; gray-alpha and RGBA as stored; palette images
  as `Rgb8`, or `Rgba8` when the palette has transparency. A tRNS-keyed pixel is emitted with alpha 0; for gray at 8
  bits or fewer its gray value is 0, for 16-bit gray and for RGB the colour is kept — today's decoder, which A3 pins.
  `PngCodec` and `BmpCodec` always report orientation 1 in this epic (EXIF parsing is M2), so a PNG's eXIf
  orientation is not applied, as today. `PngCodec` encodes `Rgba8`, `Rgba16`, `Bgra8` and `Bgra16` as colour type 6
  with no ancillary chunks (`MetadataSupport` none, output deterministic as today). `PngImage`'s helper is replaced
  by `CodecRegistry.DecodeToBuffer`. The direct callers of `PngDecoder`/`PngEncoder`/`PngImage` move onto the codec:
  `DfpPreview`, `ClipboardCodec`, and in `Darkraise.Games` the DontStarve `ScmlExport`, `SpineExport`, `ScmlImport`
  and `ScmlUpdate`. `SignaturePad` is not one of them: it calls Win32UI's own public
  `Darkraise.Win32UI.Graphics.PngEncoder`, which this epic does not touch.
- **BMP** becomes `Codecs.Bmp.BmpCodec` (decode).
- **GIF**: the animation writer, quantizer and LZW become `Codecs.Gif.GifCodec` (encode with `MultiFrameEncode`,
  accepting `Bgra8`). `GifAnimationWriter` and `GifLoop` are removed as public types; `GifEncoderOptions` carries the
  loop and dither settings.
- **WebP encode**: `IWebPEncoder` is deleted; a host supplies WebP as an `IImageCodec` with `Encode`.
  `WebPContainer` stays where it is until the WebP epic, and so does `WebPAnimationWriter` (in
  `Darkraise.Imaging.Formats.WebP`), which takes the WebP `IImageCodec` plus its `EncoderOptions` in place of
  `IWebPEncoder`, `lossless` and `quality`.
- **Windows**: `WindowsImageCodecs` in `Darkraise.Win32UI` becomes one `IImageCodec` per WIC format (JPEG, TIFF and
  GIF decode; JPEG and TIFF encode — exactly what `WindowsImageCodecs` does today), added by
  `CodecRegistryBuilder.AddWindowsCodecs()` at the fallback priority; `AddWindowsCodecs()` skips a WIC codec already
  present. No WIC codec is registered for HEIC, AVIF or JPEG XL, and none for camera raw. In this epic they keep
  today's output: WIC's format converter yields `Bgra8` or `Rgba16`, and `Identify` reports that format, so CMYK,
  YCbCr and float sources keep opening as they do now. WIC codecs decode frame 0 only in this epic: any other frame
  index throws `ArgumentOutOfRangeException`, and the frame count is still reported. They may read the whole source
  into memory as they do today. The WIC JPEG encoder accepts `Bgra8` (alpha dropped) and the WIC TIFF encoder `Bgra8`
  and `Bgra16`; both report EXIF, XMP and IPTC as their `MetadataSupport`, and the WIC decoders return the IPTC block in
  `ImageInfo`. Store codec status moves off the core registry to
  `WindowsCodecStore.Query()` in `Darkraise.Win32UI`, returning format ids; for HEIC, AVIF and JPEG XL it keeps
  reporting install status only.
- **Document sniff before the registry.** `Darkraise.Imaging.Formats` keeps an internal `DocumentFormatSniffer`
  holding today's DFP and PSD signatures and the camera-raw refine (up to 64 KiB of IFD0 plus the extension, moved
  from the old `CodecRegistry.ProbeAsync`). `DocumentManager`'s open and place run it first: DFP and PSD take their
  own paths, raw raises `NeedsDevelopException` as now, and only everything else goes to `CodecRegistry.Detect`, with the file's extension as the hint.
  `IRawDecoder.DecodeCameraSpace` takes an `IPixelSink` in place of `IRasterSink`. `Darkraise.Imaging.Formats` gains
  a public `DocumentFormats.All` (id, extensions, can open, can save) for DFP and PSD, the rows the old
  `CodecRegistry.All` lists today.
- **`ConvertingSink`** turns an unsupported format pair into `CodecUnavailableException`, never a
  `NotSupportedException`, so a host's open handler sees only `FileFormatException` subclasses.
- **Editor**: `EngineOptions.Codecs` becomes `CodecRegistry?` (null: `CodecRegistry.CreateDefault()`);
  `SystemCodecs` and `WebPEncoder` are removed; `EngineRuntime.Codecs` and `DocumentManager.Codecs` return that
  instance. `UseWindowsImaging()` sets
  `Codecs = (options.Codecs ?? CreateDefault()).ToBuilder().AddWindowsCodecs().Build()`. `DocumentManager`'s
  flat-image open detects and decodes through the registry into `TileRasterSink`, which now implements `IPixelSink`
  and converts to `Bgra8`/`Bgra16` with `ConvertingSink`. `DocumentManager` decodes with
  `DecodeLimits.Default with { MaxWidth = MaxHeight = DocumentLimits.MaxAxisPixels, MaxPixels =
  DocumentLimits.MaxTotalPixels }`; a declared size over them fails with `ImageLimitExceededException` (today
  `MalformedFileException`). `TileRasterSink` keeps its own `DocumentLimits` check. `ExportService` encodes through
  `CodecRegistry.Encode`, passing buffers with orientation 1, because the tile store's pixels are already upright,
  and passing EXIF, XMP and IPTC in this epic; `ImageMetadata.IccProfile` stays in the contract, and embedding the
  document's profile on export belongs to the colour epic (R32). `ExportSettings.Format` becomes the codec's format id
  (a string), normalised to lower case on construction so equal settings stay equal as cache keys; the preset JSON
  reads an id case-insensitively, so a preset written before this change with `"Jpeg"` reads as `"jpeg"` and saved
  presets survive. `FormatOptions` stays the persisted editor settings and `ExportService` maps each to its codec's
  `EncoderOptions` subclass; `WebPUnavailableNote` stays and shows when no codec encodes `"webp"`. The editor's
  `ExportAsViewModel` and `ExportOptionsViewModels` key on format ids. DFP, layered PSD, PSD flattened open,
  OpenRaster and DCP keep their own paths.
- **Deleted**: `IImageCodecPlugin`, `IImageCodecBackend`, `IRasterSink`, `SystemDecodeResult`, `MetadataCarry`,
  `FileFormat`, `CodecSource`, `ProbeResult`, `CodecDescriptor`, `StoreCodecStatus`, `PngImage`, `Rgba8Image`,
  `GifAnimationWriter`, `GifLoop`, `IWebPEncoder`, `DocumentMetadata.MetadataBlocks`, and the old `CodecRegistry`
  with its `All`. Metadata preservation on export carries the decoded `ImageInfo` blocks (EXIF, XMP, IPTC) as
  `EncoderOptions.Metadata` instead of the WIC backend's opaque carrier, so a WIC-to-WIC export no longer copies
  maker-specific blocks outside EXIF: an accepted loss in the 2.0 break (Decision 8), which the metadata epic (M2)
  restores portably.
- **Epub**: `src/Darkraise/Text/Epub` moves to `src/Darkraise/Documents/Epub`, namespace `Darkraise.Documents.Epub`.
- **Versions**: `VersionPrefix` stays 2.0.0; the programme spec and roadmap say v2.<n>.0 per milestone.
- **Documentation and consumers.** Update `src/Darkraise/Imaging/README.md`, `src/Darkraise.Imaging.Editor/README.md`
  (its plug-in section documents `IImageCodecPlugin`), `CHANGELOG.md` (the 2.0 breaking list) and the framework
  `CLAUDE.md` (1a, `Text/`, `Imaging/`). In the programme spec, correct constraint 4, §7's "moves here or stays",
  R69's "on the existing `Darkraise.Text.Epub`" and the milestone versions. The consumers that must adapt at 2.0:
  darkhold (Epub usings, 6 source files and 1 test file), darkfoto and darkraise-modder (codec plug-ins,
  `IWebPEncoder`, `UseWindowsImaging`, store status).

### 3.7 Testing

Every test runs on CI (constraint 3: never on the dev host): the portable suite on Linux and macOS, the Windows suite
for the WIC codecs and the editor. Fixtures: the existing PNG and BMP test images, plus generated images for each
pixel format.

The regression net for §3.6 keeps every assertion on observable results (pixels, bytes, warnings, exception family),
changing only type names and construction: `OpenAsyncTests`, `PlacedSourceLoaderTests`, `WebPOpenTests`,
`ExportServiceTests`, `ExportServiceGifWebPTests`, `SystemCodecExportTests`, `ExportPresetStoreTests`,
`SystemCodecOpenTests`, `ExportGoldenTests`, `ExportServiceJpegTests`, `MetadataPreserveTests`,
`DfpMetadataRoundTripTests`, `DocumentMetadataTests`, and the editor's `ExportAsViewModelTests`, `ExportPresetTests`,
`ExportPortTests`, `AnimExport`. The tests of the old seam — `CodecPluginRegistryTests`, `PluginProbeTests`,
`CodecRegistrySystemRowsTests`, `EngineRuntimeCodecValidationTests`, `WindowsImageCodecsTests` — are replaced by the
new registry's tests. `RawProbeTests` moves onto `DocumentFormatSniffer`.

### 3.8 Delivery

Two plans in sequence on `feat/codec-architecture`, merged once. Nothing is released between them, so Decision 5
holds.

- **Plan 1**: the riskiest-assumption slice, then the portable module (§3.1-§3.5), `PngCodec`, `BmpCodec` and
  `GifCodec` beside the untouched old seam, then the Epub move — A2-A13 (portable parts), A15-A18, A21.
- **Plan 2**: the WIC codecs, the editor, the direct callers, deletion of the old seam and the test migration — A1,
  A4 and A10 (WIC parts), A13, A14, A19, A20.

## Acceptance

A1. [test, high] `CodecRegistry.Detect` names PNG, BMP and every WIC-routed format (JPEG, TIFF, GIF) from content alone: a PNG renamed `.jpg` is detected as PNG, bytes no codec claims return null, and decoding them throws `CodecUnavailableException` when the signature table names their format (a JPEG on a host with no JPEG codec) and `UnsupportedFormatException` otherwise.
A2. [test, high] `Identify` on a 16000×16000 PNG (256,000,000 pixels, inside `DecodeLimits.Default`; generated as 1-bit gray so the file stays small) whose iCCP, eXIf and XMP chunks total under 64 KiB returns its size, native `PixelFormat`, frame count, orientation and ICC profile, and the calling thread allocates under 1 MiB (`GC.GetAllocatedBytesForCurrentThread`).
A3. [test, high] PNG decode emits the native format §3.6 maps for every colour type and depth, including 1-, 2- and 4-bit gray, tRNS-keyed gray and RGB at 8 and 16 bits, and palettes with and without transparency; converted to `Bgra8`/`Bgra16`, every fixture equals what the current decoder produces.
A4. [test, high] For PNG, BMP and the WIC JPEG, TIFF and GIF decoders, `DecodeRegion` returns exactly the pixels of the same rectangle cut from a full decode, including rectangles touching each edge, a 1×1 rectangle, and a WIC JPEG with EXIF orientation 6 (the region in stored coordinates).
A5. [test, high] A 100×100 `DecodeRegion` from the middle of a non-interlaced 8000×8000 `Rgba8` PNG through the shared `RegionSink` acquires no single buffer over 8,388,608 bytes (one 256-row band after pool rounding) and under 16 MiB in total, counted through the codec's and the sink's buffer hooks (the seam `PngDecoder.BufferAcquiredForTests` is today); the full image is 256,000,000 bytes.
A6. [test, high] Memory, file, seekable-stream and non-seekable-stream byte sources give byte-identical decodes of every fixture; a non-seekable stream longer than its cap fails with `ImageLimitExceededException`.
A7. [test, neg, high] A file whose header declares a width, height or pixel count over the `DecodeLimits` fails with `ImageLimitExceededException` before any allocation sized from those values.
A8. [test, neg, high] Called on `PngCodec` and `BmpCodec` directly (not through the registry, whose wrapper would turn a codec bug into a `FileFormatException`), every truncation of every PNG and BMP fixture of at most 64 KiB, and every single-byte corruption of the first 512 bytes of one small fixture of each, either decodes or throws `MalformedFileException` or `ImageLimitExceededException` — no other exception type, no crash, and no call longer than 10 s.
A9. [test, high] A token cancelled from inside the sink's first `WriteRows` stops the decode with `OperationCanceledException` and the sink receives no further call.
A10. [test, high] Of two codecs for one format id, the higher priority wins detection, decode and encode; the Windows codecs lose to a portable codec registered for the same id at the default priority.
A11. [test, high] `PngCodec.Encode` then decode round-trips `Rgba8`, `Rgba16`, `Bgra8` and `Bgra16` bit-exactly once the decoded `Rgba*` is converted back to the input format; `GifCodec` encodes a three-frame animation whose frame count, delays and loop flag read back through the test suite's GIF reader.
A12. [test, neg, high] No type in `Darkraise.IO`, `Darkraise.Imaging.Pixels` or `Darkraise.Imaging.Codecs*` references a type in the editor's document model, or anything in `Darkraise.Imaging` outside §3.1's allowlist (`SizeI`, `RectI` and the `FileFormatException` family) (signatures and method bodies), checked by an architecture test.
A13. [test, neg, high] `Darkraise.Imaging.Formats.IImageCodecPlugin`, `Darkraise.Imaging.Formats.IImageCodecBackend`, `Darkraise.Imaging.Formats.IRasterSink`, `Darkraise.Imaging.Formats.SystemDecodeResult`, `Darkraise.Imaging.Formats.MetadataCarry`, `Darkraise.Imaging.Formats.FileFormat`, `Darkraise.Imaging.Formats.CodecSource`, `Darkraise.Imaging.Formats.ProbeResult`, `Darkraise.Imaging.Formats.CodecDescriptor`, `Darkraise.Imaging.Formats.StoreCodecStatus`, `Darkraise.Imaging.Formats.PngImage`, `Darkraise.Imaging.Formats.Rgba8Image`, `Darkraise.Imaging.Formats.CodecRegistry`, `Darkraise.Imaging.Formats.Gif.GifAnimationWriter`, `Darkraise.Imaging.Formats.Gif.GifLoop`, `Darkraise.Imaging.Formats.WebP.IWebPEncoder` and `Darkraise.Imaging.Documents.DocumentMetadata.MetadataBlocks` are absent from the public API, and no type remains under `Darkraise.Text.Epub`; the Epub types live under `Darkraise.Documents.Epub` with their tests passing.
A14. [test, high] The editor opens PNG, BMP, WIC JPEG/TIFF/GIF (a CMYK JPEG among them) and a host codec's format through the registry, and exports PNG, GIF, WIC JPEG/TIFF and host WebP through it, a JPEG and a TIFF export keeping EXIF, XMP and IPTC; the regression-net tests §3.7 names pass with their assertions on observable results unchanged, except assertions on the WIC carrier's extra blocks and on the exception type of an over-limit declared size (`OpenAsyncTests`).
A15. [test, high] Each well-known `PixelFormat` reports the right channel count, plane count, plane sizes and minimum stride for odd widths and heights, and meaningless or unsupported combinations throw `ArgumentException`.
A16. [test, high] `PixelConverter` converts every supported pair bit-exactly by §3.2's rules and throws `NotSupportedException` naming both formats for any other pair, colour to gray and premultiplied pairs among them.
A17. [test, high] `CorePortabilityTests` passes and the core project builds with zero warnings, AOT and trimming analyzers included (R1).
A18. [test, high] Every public type and member in `Darkraise.IO`, `Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` has a `<summary>` or `<inheritdoc>` entry in the generated `Darkraise.xml`, checked by a test (the project suppresses CS1591). The Codecs section of `src/Darkraise/Imaging/README.md` holds one sample; a test asserts its fenced block equals, line for line after trimming indentation, the region of a test method marked `// README:codecs`, and that method runs: it decodes a PNG fixture to a `PixelBuffer`, encodes it and asserts the result decodes to the same pixels.
A19. [test, neg, high] A CR2, NEF and DNG file still raise `NeedsDevelopException` on open and place; a TIFF with no Make tag renamed `.nef` is not diverted: it goes to the registry as TIFF, opening as a flat image on the Windows suite and failing with `CodecUnavailableException` naming `tiff` where no TIFF codec is registered.
A20. [test, neg, high] An `export-presets.json` written before this change (enum names such as `"Jpeg"`, `"WebP"`) loads every preset, and saving afterwards writes all of them back.
A21. [test, neg, high] An exception other than `OperationCanceledException`, a `FileFormatException`, an `IOException` or an `OutOfMemoryException` thrown by a registered codec's `Sniff`, `Identify`, `Decode` or `Encode` reaches the caller as a `CodecFaultException` naming the codec's format id, with the original as its inner exception.
A22. [test, high] A host codec whose `Sniff` never matches but whose `SniffWithHint` accepts `.tga` is detected for a `.tga` file only when `Detect` is given that extension hint, and never ahead of a codec whose `Sniff` matched the same bytes.

## Riskiest assumption

That the editor's flat-image import can go through a generic `IPixelSink` plus `ConvertingSink` into the tile store
with output identical to today's direct BGRA path, and without making opens noticeably slower: today the WIC backend
hands `TileRasterSink` BGRA rows directly, and the new path inserts a format descriptor check and a row conversion
(a pass-through for BGRA sources). Evidence: unverified — plan 1 opens with a vertical slice (the PNG formats of
`PixelFormat`, `IPixelSink`, `ConvertingSink`, `PixelConverter`, `PngCodec` decode, `TileRasterSink` as an
`IPixelSink`) beside the old path. It passes when the existing PNG open tests pass unchanged and a 24-megapixel PNG
open, best of 10 runs alternating old and new path in one process of one CI job, is within 10%. A miss goes to the
owner before the rest of plan 1.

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

## Review rulings

Spec review r1 (`.dforge/spec-review-2026-11-24-codec-architecture-design-1-report.md`): 31 rulings, all applied;
3 undecided items go to the owner.

- Fable, spec r1 #1: WIC codecs are JPEG, TIFF and GIF decode plus JPEG and TIFF encode only; no HEIC/AVIF/JPEG XL codec; frame 0 only.
- Fable, spec r1 #2: one region rule — `ImageHeader.Extent` is what the codec delivers; `WriteRows` rows are `Extent.Width` wide from `Extent.Top`; `RegionSink` crops.
- Fable, spec r1 #3: `DocumentManager` decodes with `DocumentLimits` folded into `DecodeLimits`; over-limit opens throw `ImageLimitExceededException`; A14 exempts that assertion.
- Fable, spec r1 #4: A8 calls `PngCodec`/`BmpCodec` directly, bounded fixtures, decode or `MalformedFileException`/`ImageLimitExceededException` only.
- Fable, spec r1 #5: A2 uses a 16000×16000 1-bit PNG inside the limits, under 1 MiB on the calling thread; rated high.
- Fable, spec r1 #6: an encoder writes the frame's orientation into EXIF tag 0x0112; `ExportService` passes orientation 1.
- Fable, spec r1 #7: editor export carries EXIF and XMP only; WIC encoders report EXIF and XMP; ICC embedding is the colour epic's (R32).
- Fable, spec r1 #8: A5 bounds the largest single buffer at 8,388,608 bytes and the total under 16 MiB via the buffer hooks; rated high.
- Fable, spec r1 #9: A18 checks the generated `Darkraise.xml` and executes the README sample through a `// README:codecs` test method; rated high.
- Fable, spec r1 #10: `Detect` returns `ImageFormatInfo?` from decode-capable codecs; out-of-capability members throw `NotSupportedException`; `MultiFrame` split into decode and encode.
- Fable, spec r1 #11: `IImageCodec.EncodeFormats` added, no registry conversion; PNG/GIF/WIC accepted formats stated; A11 reworded.
- Fable, spec r1 #12: host byte order, full-range `UInt16`, `BitsPerSample`, straight alpha; `PixelConverter` scope narrowed to into-`Bgra*`/`Rgba*`.
- Fable, spec r1 #13: `BufferSink` and `PixelBuffer` refuse a plane over `Array.MaxLength` with `ImageLimitExceededException`.
- Fable, spec r1 #14: registry checks capability and frame count itself, passes four exception families through, wraps the rest in `CodecFaultException`; A21 asserts it.
- Fable, spec r1 #15: cancellation checked once per row or per block (at most 256 rows); A9 cancels from the first `WriteRows`.
- Fable, spec r1 #16: `ImageHeader` is final at `Begin`; PNG and BMP report orientation 1; A4's orientation-6 fixture is a WIC JPEG.
- Fable, spec r1 #17: EXIF block is the TIFF-structured payload from its byte-order mark, XMP the UTF-8 packet; old `exif.bin` read in either form.
- Fable, spec r1 #18: `Encode` takes `IEnumerable<EncodeFrame>` and streams frames.
- Fable, spec r1 #19: `GifAnimationWriter`/`GifLoop` removed; `WebPAnimationWriter` stays and takes the WebP codec plus its options.
- Fable, spec r1 #20: `SignaturePad` removed from the direct callers; it uses Win32UI's own `PngEncoder`.
- Fable, spec r1 #21: `EngineOptions.Codecs` is a `CodecRegistry?`; `ToBuilder()`; `UseWindowsImaging()` wiring; `AddWindowsCodecs()` skips duplicates.
- Fable, spec r1 #22: `CodecRegistry.Codecs`, a public `DocumentFormats.All`, a complete deleted list, and A13 naming every deleted type in full.
- Fable, spec r1 #23: one `ChromaSubsampling` enum, moved to `Darkraise.Imaging.Pixels`.
- Fable, spec r1 #24: `ByteSource.FromStream` has no default cap, one-array copy capped at `Array.MaxLength`, offset 0 at the wrap position.
- Fable, spec r1 #25: A19 reworded: a TIFF with no Make tag renamed `.nef` goes to the registry as TIFF.
- Fable, spec r1 #26: tRNS-keyed pixel rule stated (gray at 8 bits or fewer zeroed, 16-bit gray and RGB keep colour).
- Fable, spec r1 #27: riskiest assumption verified by a vertical slice opening plan 1 with an alternating in-process timing; `ConvertingSink` passes equal formats through.
- Fable, spec r1 #28: regression-net tests named in §3.7; old-seam tests replaced; `RawProbeTests` moves to `DocumentFormatSniffer`.
- Fable, spec r1 #29: two plans in sequence on `feat/codec-architecture`, merged once (§3.8).
- Fable, spec r1 #30: documentation, programme-spec corrections and 2.0 consumers listed in §3.6.
- Fable, spec r1 #31: A12 tests the allowlist; `ExportSettings` lower-cases its format; ordinal lower-case ids; planar planes in any order; WIC may buffer the source; raw is TIFF to the registry; A20 says "written before this change".
