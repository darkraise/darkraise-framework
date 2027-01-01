# Darkraise.Imaging

The tiled, layered image engine darkfoto is built on, moved into the framework. It references only .NET and
has no native import and runs on every OS. Every flat image format is an `IImageCodec` in a `CodecRegistry` (below):
PNG, BMP, ICO, CUR, GIF, JPEG, JPEG XL, WebP, TGA, PNM, QOI, DDS, AVIF, HEIC, TIFF, JBIG2 and JPEG 2000 are portable codecs,
and text comes from the DirectWrite backend in `Darkraise.Win32UI.Imaging`. The engine opens camera raw files, DNG
and the makers' own formats, with `RawDecoder` (below); a host replaces it through `IRawDecoder`.

## Namespaces

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging` | `Darkfoto.Engine` | `ImagingException` (was `DarkfotoEngineException`) and the other engine exceptions, `FileFormatException` and its subclasses, `ImportWarning` |
| `Darkraise.Imaging.Primitives` | `Darkfoto.Engine.Primitives` | sizes, rectangles, points, matrices, tile formats |
| `Darkraise.Imaging.Memory` | `Darkfoto.Engine.Memory` | the memory budget and the scratch file |
| `Darkraise.Imaging.Diagnostics` | `Darkfoto.Engine.Diagnostics` | engine counters and verification hooks |
| `Darkraise.Imaging.Tiles` | `Darkfoto.Engine.Tiles` | tiles, tile surfaces, the tile store and pool, masks |
| `Darkraise.Imaging.Color` (internals in `.Icc`) | `Darkfoto.Engine.Color` | ICC v2 and v4 profiles, transforms between them at four intents, `ColorConvertingSink`, tone curves, white balance |
| `Darkraise.Imaging.Resampling` | new | `Resampler`, `ResamplingSink`, `ResampleOptions`, `ResampleFilter` |
| `Darkraise.Imaging.Metadata` | new | `MetadataReader`, `MetadataWriter`, `MetadataEdit`, `MetadataFilter`: EXIF, XMP, IPTC-IIM and ICC read and rewritten in place |
| `Darkraise.Imaging.Kernels` | `Darkfoto.Engine.Kernels` | SIMD kernels and their dispatch |
| `Darkraise.Imaging.Scheduling` | `Darkfoto.Engine.Scheduling` | the worker pool and its job lanes |
| `Darkraise.Imaging.Rendering` | `Darkfoto.Engine.Rendering` | parametric content seams |
| `Darkraise.Imaging.Gpu` | `Darkfoto.Engine.Gpu` | the accelerator seam |
| `Darkraise.Imaging` (also) | `Darkfoto.Engine` | `EngineRuntime`, `EngineOptions`, `EngineInfo`, the history log and the recovery manager |
| `Darkraise.Imaging.Documents` | `Darkfoto.Engine.Documents` | documents, revisions, layers, commands, interactive sessions |
| `Darkraise.Imaging.Compositing` | `Darkfoto.Engine.Compositing` | the compositor, blend modes, pyramids |
| `Darkraise.Imaging.Adjustments` | `Darkfoto.Engine.Adjustments` | adjustment layers and their parameters |
| `Darkraise.Imaging.Effects` | `Darkfoto.Engine.Effects` | layer effects |
| `Darkraise.Imaging.Develop` | `Darkfoto.Engine.Develop` | the raw develop pipeline, camera profiles, presets |
| `Darkraise.Imaging.Formats` | `Darkfoto.Engine.Formats` | `.dfp`, PSD, `DocumentFormats`, DCP, export |
| `Darkraise.Imaging.Formats.Raw` | `Darkfoto.Engine.Formats` | `IRawDecoder`, `RawDecoder` (DNG and the makers' raws), `RawCameraColor` |
| `Darkraise.IO` | new | `IByteSource` and `ByteSource`: thread-safe reads at any offset over memory, files and streams |
| `Darkraise.Imaging.Pixels` | new | `PixelFormat`, `PixelBuffer`, `PixelConverter` |
| `Darkraise.Imaging.Codecs` (and `.Png`, `.Bmp`, `.Ico`, `.Gif`, `.Jpeg`, `.JpegXl`, `.WebP`, `.Tga`, `.Pnm`, `.Qoi`, `.Dds`, `.Avif`, `.Heic`, `.Tiff`, `.Jbig2`, `.Jpeg2000`, `.Dct`) | new | `IImageCodec`, the pixel sinks, `CodecRegistry`, `DecodeLimits`, `PaletteQuantizer`, `PaletteDither`; the PNG, BMP, ICO, CUR, GIF, JPEG, JPEG XL, WebP, TGA, PNM, QOI, DDS, AVIF, HEIC, TIFF, JBIG2 and JPEG 2000 codecs and the JPEG DCTs |
| `Darkraise.Imaging.Ops` | `Darkfoto.Engine.Ops` | painting, healing, inpainting |
| `Darkraise.Imaging.Selections` | `Darkfoto.Engine.Selections` | selections and their commands |
| `Darkraise.Imaging.Text` | `Darkfoto.Engine.Text` | text layers and the text backend seam |
| `Darkraise.Imaging.Vector` | `Darkfoto.Engine.Vector` | shapes and their rasterizer |
| `Darkraise.Imaging.Svg` | new | `SvgDocument` (intrinsic size and element names) and the `ISvgRasterizer` seam |
| `Darkraise.Imaging.Transforms` | `Darkfoto.Engine.Transforms` | free transform, crop, rotate, resize |
| `Darkraise.Imaging.Viewports` | `Darkfoto.Engine.Viewports` | render director and viewport rendering |
| `Darkraise.Imaging.Recovery` | `Darkfoto.Engine.Recovery` | autosave, crash recovery, storage hygiene |
| `Darkraise.Win32UI.Imaging` | `Darkfoto.Engine.Interop` and the Windows backends | the WIC JPEG, TIFF and GIF codecs (`AddWindowsCodecs` adds none of them to the default registry, whose JPEG, GIF and TIFF codecs decode and encode), DirectWrite text and interop (in `Darkraise.Win32UI`) |

Every string the engine writes that names an application derives from one application name (editor spec
D-ED6, D-ED10): the recovery root (`%LOCALAPPDATA%\<name>\recovery`, overridable by `<NAME>_RECOVERY_ROOT`),
the export presets file (`%APPDATA%\<name>\export-presets.json`), scratch files (`<name>-scratch-*`), worker
thread names, and the `<NAME>_MARKS`, `<NAME>_CRASHPOINT` and `<NAME>_FAULT` verification variables. A host
calls `ImagingProcess.Configure(name)` once at start-up, before anything can mark or build an engine;
`EngineOptions.ApplicationName` overrides it for one engine's recovery root, scratch files and worker thread names (the export presets file and the verification variables follow the process name); with neither, the name is `darkraise-imaging`.
darkfoto configures `darkfoto`, so its users' files stay where they were. The `.dfp` mime type,
`application/x-darkfoto`, is format and does not change.

**Autosave and closing.** `DocumentManager.CloseAsync` gives up the document's unsaved work, so it deletes the
document's autosaved recovery data. A document still open when the engine is disposed, or when the process dies,
keeps it, and the next start's `RecoveryManager.ScanAsync` offers it. A document opened by
`RecoveryManager.RecoverAsync` takes over the data it came from: closing or saving the document deletes that data, and
so does the document's own first autosave, which replaces it. A host calls `DiscardAsync` only for a candidate that it
does not recover.

darkfoto's design documents remain its design record: `docs/design/` in the darkfoto repository.

**The raw file of a developed document.** A `.dfp` that was developed from a camera raw file has the capture's pixels in it, and
of the raw file only the path and the SHA-256. Opening the document looks for that file and warns when it is missing
(`ImportWarningKind.DevelopSourceMissing`) or another one (`DevelopSourceChanged`). Whoever made the document chose the path,
and on Windows the mere question whether `\\server\share\x.nef` exists signs in to that server with the user's credentials.
So a network path is left alone, the warning is `DevelopSourceNotChecked`, and the document keeps its settings, the path and
the hash, also when it is saved. `EngineOptions.CheckNetworkDevelopSources` turns the check on.

- The text of the path decides, alike on every system: UNC with either slash (`\\host@SSL\...`, WebDAV, too), `file:` addresses, and
  the device forms `\\?\`, `\\.\` and `\??\` of anything but a file on a drive letter, so also a volume by its GUID.
- Local, and so checked: a drive letter, also one that is mapped to a share, because the user mapped it; a path that is not fully
  qualified; and a path that leads through a symbolic link, a junction or a mounted folder of this computer to another one, also
  one that Linux or macOS mounts when it is first used (`/net/host`).
- `DocumentManager.OpenRawAsync` and `OpenAsync` open the path that the application gives them, wherever it is.

## Codecs

`Darkraise.IO`, `Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` form a portable module that depends on
nothing else in the engine. A `CodecRegistry` finds the codec for some bytes by their content (an extension is only
a hint, asked after every signature missed), enforces `DecodeLimits`, and wraps any unexpected failure inside a codec
as `CodecFaultException`. `CreateDefault()` holds seventeen codecs, in this order: PNG, BMP, GIF, JPEG, JPEG XL, WebP, ICO, CUR, TGA, PNM,
QOI, DDS, AVIF, HEIC, TIFF, JBIG2 and JPEG 2000 (TGA has no signature and is found only with its extension as the hint); `ToBuilder()` adds more, with a priority.
Codecs of equal priority resolve in the order they were added, so a host codec for a built-in format (a host WebP
codec, say) is added above `CodecPriority.Default`, or the built-in codec keeps the format.
Export writes JPEG, PNG, TIFF, GIF, WebP, AVIF, HEIC, JPEG XL, JPEG 2000, BMP, TGA, ICO, PNM and QOI, one options record each
(`Darkraise.Imaging.Formats.Export`): a deep AVIF or HEIC has 10 bits a channel, an opaque JPEG XL or JPEG 2000 no alpha channel,
and an icon the chosen sizes up to the picture's longer side, each centred in a transparent square.
The engine decodes, places and exports through `EngineOptions.Codecs` (null: `CreateDefault()`), and
`UseWindowsImaging()` adds the WIC codecs to it at `CodecPriority.SystemFallback`, so a portable codec for the same
format wins: a WIC codec is skipped when a codec of its format already does everything it does, so JPEG, GIF and TIFF
decode and encode portably on Windows too. A host that wants WIC for one of them adds `WicJpegCodec`, `WicGifCodec` or
`WicTiffCodec` itself above `CodecPriority.Default`; WIC then reads every file of that format it can, not only those the
portable codec refuses. Text layers need `EngineOptions.Text`: `UsePortableText()` sets text on any system with the
framework's own shaper and canvas and the fonts of a `FontCollection`, and `UseWindowsImaging()` uses DirectWrite.
Layered formats (`.dfp`, layered PSD) are not codecs: they stay with the document model,
listed by `DocumentFormats.All`. A new codec implements `IImageCodec`; [Adding a format](../../../docs/assets/adding-a-format.md)
lists what it needs to be catalogued, previewed and verified.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(bytes), target: PixelFormat.Rgba8);

using var stream = new MemoryStream();
registry.Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());

using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(stream.ToArray()), target: PixelFormat.Rgba8);
```

A decode can also stream rows into an `IPixelSink` (`registry.Decode`), or decode one rectangle (`DecodeRegion`). A request
names a `Region` or a `TargetSize`, never both. `DecodeFrames` crops each frame to the region; `Decode` may deliver more of
the frame, and `ImageHeader.Extent` says how much. `DecodeLimits.MaxInputBytes` is the registry's check of the source's
length: whoever calls a codec directly compares `IByteSource.Length` with it first.

`PixelBuffer.Orientation` is written by PNG, JPEG, JPEG XL, WebP, AVIF, HEIC, TIFF and JP2. GIF, BMP, ICO, CUR, TGA, PNM, QOI
and DDS have no place for it and store the pixels as they are held, so turn the picture before you encode it to one of them,
or it comes back on its side. A bare JPEG 2000 codestream is refused rather than lose it.

## JPEG

`JpegCodec` (`Darkraise.Imaging.Codecs.Jpeg`) is a managed port of libjpeg-turbo 3.1.4.1's decoder and compressor.
Its output equals libjpeg-turbo's byte for byte on the conformance corpora: the decoder matches `djpeg`'s defaults
(the accurate integer IDCT, fancy upsampling, block smoothing of progressive files), and the encoder matches
libjpeg-turbo's compressor at the same quality, subsampling and Huffman mode.

- **Decode:** baseline, extended (8- and 12-bit), progressive and arithmetic-coded files in grayscale, YCbCr, RGB,
  CMYK and YCCK, and lossless files in grayscale, RGB and CMYK. A file decodes to `Gray8`, `Rgb8` or `Cmyk8`, or their 16-bit forms above 8 bits of
  precision; CMYK from an Adobe file is reported inverted, as Adobe writes it. EXIF, XMP, ICC (assembled from its
  segments) and IPTC reach `ImageInfo` with the EXIF orientation.
- **Scaled decode:** `DecodeRequest.TargetSize` decodes at 1/2, 1/4 or 1/8 through the reduced IDCTs, at the
  smallest of those scales that still covers the target; the header then describes the scaled image and `ImageInfo`
  the stored one. Lossless files ignore it, and a request cannot carry both `TargetSize` and `Region`.
- **Damaged files:** truncated or corrupt entropy data decodes as far as it goes, with the rest filled as libjpeg-turbo
  fills it, and adds `jpeg.truncated` or `jpeg.corrupt-data` to `ImageInfo.Warnings` (each at most once per decode,
  never from `Identify`). The engine's import reports them as `ImportWarningKind.RecoveredCorruptData`;
  `DecodeToBuffer` drops them, so read them through `Decode`.
- **Refusals and limits:** malformed headers fail with `MalformedFileException` and unsupported ones with
  `UnsupportedFormatException`, each naming the marker and its byte offset. Beyond the usual size limits,
  `DecodeLimits.MaxMetadataBytes` (16 MiB) caps the metadata a file keeps and `DecodeLimits.MaxScans` (1,000) its
  scan headers, and a file whose scans visit each block more than 64 times on average is refused although
  libjpeg-turbo decodes it; going over any of these fails with `LimitExceededException`. Hierarchical frames,
  arithmetic-coded lossless frames and lossless frames that need a YCbCr or YCCK conversion are refused, as
  libjpeg-turbo refuses them. A progressive or multi-scan file holds its coefficients for the whole image, two bytes
  per sample, charged to `DecodeLimits.MaxDecompressedBytes` from its frame header alone: lower that limit when
  decoding untrusted files.
- **Encode:** `Gray8`, `Rgb8`, `Rgba8` and `Bgra8` (alpha is dropped), at most 65,500 pixels a side (libjpeg's `JPEG_MAX_DIMENSION`).
  `JpegEncoderOptions` sets `Quality` (1-100, 90 by default), `Subsampling` (4:2:0 by default), `OptimizeHuffman`
  and `Progressive`; EXIF, XMP, ICC and IPTC are written, with the buffer's orientation stamped into the EXIF. A
  block larger than one JPEG can carry is refused with `ArgumentException`, and the export service leaves it out
  with an `export.metadata-not-carried` warning instead.
- **Windows:** on a registry from `CreateDefault()`, `AddWindowsCodecs()` skips the WIC JPEG codec, so JPEG always
  goes through `JpegCodec`. A host that wants WIC for JPEG adds `new WicJpegCodec()` above `CodecPriority.Default`.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var sink = new BufferSink();
var request = new DecodeRequest { TargetSize = new SizeI(40, 30) };
ImageInfo info = registry.Decode(ByteSource.FromMemory(jpeg), request, sink);
using PixelBuffer preview = sink.TakeBuffer();
string[] notes = [.. info.Warnings.Select(warning => $"{warning.Code}: {warning.Message}")];

using var stream = new MemoryStream();
var options = new JpegEncoderOptions { Quality = 85, Progressive = true };
registry.Encode("jpeg", [new EncodeFrame(preview)], stream, options);
```

## JPEG XL

`JpegXlCodec` (`Darkraise.Imaging.Codecs.JpegXl`, in the default registry after `JpegCodec`) is a port of libjxl
0.11.2's decoder and encoder. It reads bare codestreams and the box container (`jxlc` or `jxlp` parts, `Exif`, `xml `
and `brob` metadata boxes) and delivers what libjxl's decoder delivers by default, within the per-frame peak and RMSE
limits of the libjxl conformance suite on `conformance/jpeg-xl` and, in the nightly corpus, `conformance/jpeg-xl-full`.
It writes stills and animations, lossy or lossless, with the choices cjxl makes at the same effort
(`conformance/jpeg-xl-encode`), and stores a JPEG in a smaller file from which it comes back byte for byte.

- **What it decodes:** VarDCT frames (XYB, YCbCr or no colour transform; Gaborish, the edge-preserving filter, any
  number of passes, LF frames) and modular frames (every transform, the weighted predictor, palettes and squeeze),
  with patches, splines, noise and upsampling. Animation and layers are coalesced as libjxl coalesces them by default:
  cropped and blended frames, zero-duration frames and the reference slots compose into the displayed frames, which
  `Decode` (one frame) and `DecodeFrames` (all of them) deliver, with `ImageInfo.Animation`'s delays and loop count.
  A modular YCbCr frame, and an XYB image in an encoding the codec cannot output, are `UnsupportedFormatException`.
- **Pixels:** the native format is `Rgb`/`Rgba`/`Gray`/`GrayAlpha` at 8 or 16 bits by the file's depth, or `Float32`
  for float samples, PQ, HLG and other HDR images; an `IFormatChoosingSink` may take 8-bit, 16-bit, `Float16` or
  `Float32` rows. Alpha is straight or premultiplied as the file signals. An image with a black channel arrives as
  inverted CMYK (JPEG XL stores 1 - ink). `ImageInfo.IccProfile` is the embedded profile or the one libjxl synthesises
  for an enumerated encoding (P3, Rec. 2020, DCI, custom primaries, 709, gamma, linear, sRGB, PQ, HLG); an XYB image
  with an embedded profile arrives in sRGB, or linear sRGB to a float choice, and the header's profile describes the
  rows. Orientation is reported, never applied; `DecodeRequest.TargetSize` is ignored.
- **More than pixels:** `ReadInfo` gives the JPEG XL description (`JpegXlInfo`: colour encoding, tone mapping, extra
  channels, preview size, frame names, whether a `jbrd` box is present); `DecodeExtraChannels` delivers one frame's
  extra channels (alpha, depth, thermal, black, spot colours and the rest) as `Float32` gray buffers;
  `DecodePreview` decodes the preview frame. `TryReconstructJpeg` rebuilds a recompressed JPEG byte for byte from its
  `jbrd` box: it returns false when the file has none, and a damaged box throws `MalformedFileException`, in both
  cases before writing anything.
- **Untrusted input:** every image, frame, crop, upsampled and preview size is checked against `DecodeLimits` before
  its planes are requested; planes, reference slots, trees, histograms, the patch dictionary, splines and the Brotli
  output of `jbrd` and `brob` boxes are charged to `MaxDecompressedBytes` first, and charged only while they are held;
  a second total, never given back and checked against `MaxDecompressedBytes` on its own, counts the decode's work.
  Each frame decoded (layers, LF frames and reference-only frames included) adds the larger of its planes in whole
  bytes per sample of the file's bit depth and two bytes for every sample it works on, a byte more for each pass past
  the third, at its upsampled size, or the image's when it is blended and that is larger. Patches, splines, deep trees
  and repeated transforms add what they cost beyond that. At the defaults a file may hold 358 megapixels of RGB in all
  its frames together, so a long animation, or a still composed of many layers, can be refused although each frame
  fits. `Decode` charges every frame up to the one it returns before it decodes any;
  `MaxFrames` counts every frame, shown or not;
  `MaxMetadataBytes` caps ICC, EXIF and XMP together, and the ICC profile's encoded size and entropy-code tables: the
  tables of a profile of a few kilobytes take up to about five times its size, so a cap of a few kilobytes can refuse
  a smaller profile (the metadata module's `MaxBlockBytes` does the same). Failures are `MalformedFileException`,
  `UnsupportedFormatException` and `LimitExceededException`.
- **Cancellation:** the token is checked per frame, pass, LF group and AC or modular group, per 65,536 symbols of a
  global stream, per 256 patches or splines, per band of 256 rows and, in the JPEG rebuild, per MCU row and per
  64 KiB written.
- **Encoding:** `JpegXlEncoderOptions` has `Distance` (0.1 to below 20, default 1, hard to see beside the original),
  `Lossless`, `Effort` (3 to 7, default 7, as cjxl counts them) and `LoopCount`. It takes `Gray`, `GrayAlpha`, `Rgb`,
  `Rgba` and `Bgra` at 8 or 16 bits, up to 262,144 pixels on a side and 268,435,456 in all. More than one frame makes
  an animation in whole milliseconds. ICC, EXIF and XMP are written from `EncoderOptions.Metadata`, never from the
  buffer: a picture that is not sRGB needs its profile there, or the file calls it sRGB. The first frame's orientation is
  stored. Without Exif, XMP or more than 12 bits a sample that must be exact, the file is a bare codestream. There is no
  lossy alpha, no progressive output, no float input and no thread but the caller's.
- **Lossless or lossy:** `Lossless` gives every sample back, the colour of transparent pixels included, and embeds the
  profile byte for byte. A lossy file keeps alpha exactly but not the colour of fully transparent pixels, which becomes
  one near its surroundings. A lossy encode takes a gray profile with a curve or an RGB profile with a matrix and
  curves, and states its colour space in the file where JPEG XL can. A profile with a lookup table (`A2B0` or `A2B1`),
  also beside a matrix, or of PQ or HLG, by `cicp` or by its curves, is refused with an `ArgumentException`: convert the
  picture with a `ColorConvertingSink` first, or encode it losslessly.
- **Recompressing a JPEG:** `TryRecompressJpeg` stores the JPEG's own coefficients, its profile, Exif and XMP, and what
  `TryReconstructJpeg` needs to give the same bytes back; every JPEG XL decoder shows the picture. It rebuilds the JPEG
  from what it read before it writes, and returns false with nothing written for one that JPEG XL cannot carry:
  arithmetic or lossless coding, 12-bit samples, 2 or 4 components, a sampling factor above 2, a damaged ICC profile, or
  data its decoder would not write back alike. The JPEG is untrusted input, held to the `DecodeLimits` given and, as in
  `JpegCodec`, to scans that visit its blocks 64 times each. Another version of .NET may write another file for the same
  JPEG; the JPEG that comes back is the same.
- **Memory of an encode:** measured on photographs, 25 to 37 bytes a pixel for a lossy picture at effort 3 and about 50
  at effort 7. A lossless one takes 25 to 47, or 2 to 6 when a side is above 2048 pixels, where each group of 256 by 256
  has a tree of its own; a recompressed JPEG 16 (a 4:2:0 photograph) to 45. Small and thin pictures take more a pixel:
  up to 75 at 256 by 256 or with 16 rows, up to 190 at 64 by 64. The finished frames are held until the last one, so an
  animation adds its compressed size.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using IByteSource source = ByteSource.FromMemory(jxl);
using var sink = new BufferSink();
ImageInfo info = registry.Decode(source, new DecodeRequest(), sink);
using PixelBuffer image = sink.TakeBuffer();

var codec = new JpegXlCodec();
JpegXlInfo details = codec.ReadInfo(source, DecodeLimits.Default, CancellationToken.None);
using var jpeg = new MemoryStream();
bool rebuilt =
    details.HasJpegReconstruction && codec.TryReconstructJpeg(source, jpeg, DecodeLimits.Default, CancellationToken.None);

using var lossless = new MemoryStream();
var options = new JpegXlEncoderOptions
{
    Lossless = true,
    Effort = 3,
    Metadata = new ImageMetadata(info.IccProfile, info.Exif, info.Xmp),
};
registry.Encode("jxl", [new EncodeFrame(image)], lossless, options);

using var smaller = new MemoryStream();
using IByteSource original = ByteSource.FromMemory(jpeg.ToArray());
bool recompressed =
    rebuilt && codec.TryRecompressJpeg(original, smaller, null, DecodeLimits.Default, CancellationToken.None);
```

## PNG

`PngCodec` (`Darkraise.Imaging.Codecs.Png`) decodes every PNG and APNG and encodes every PNG bit depth, colour type
and interlace, and APNG. Its decoded frames equal libpng 1.6.48 with the APNG patch on the `png-apng` corpus, and its
encodes are pinned by SHA-256 on the `png-encode` corpus, each checked against that libpng.

- **Frames:** `ImageInfo.FrameCount` is the APNG's frame count (1 for a still PNG) and `ImageInfo.Animation` its
  `AnimationInfo` (`LoopCount`, 0 for forever, and `FrameDelays`; `null` for a still PNG). `Decode` with
  `DecodeRequest.Frame` set returns one composited frame; `DecodeFrames` (on `IImageCodec` and `CodecRegistry`) hands
  every frame, composited on the full canvas and cropped to `DecodeRequest.Region`, to an `IFrameSink`, whose
  `BeginFrame(index, delay)` returns the `IPixelSink` for that frame or `null` to stop the decode. A frame index at or past `FrameCount` throws
  `ArgumentOutOfRangeException`. A codec without `MultiFrameDecode` delivers its one image as frame 0.
- **Broken animations:** an APNG whose animation chunks are damaged (misplaced, wrong length or CRC, a field out of
  range, a broken sequence, too few or too many frames, missing frame data) opens as its still image with one
  `png.animation-ignored` warning naming the defect and its byte offset or sequence number; the engine's import
  reports it as `ImportWarningKind.RecoveredCorruptData`. An `acTL` frame count over `DecodeLimits.MaxFrames` is
  refused with `LimitExceededException`, never a fallback.
- **Limits:** `DecodeLimits.MaxMetadataBytes` caps the chunks the codec keeps, the first `iCCP`, `eXIf` and XMP
  `iTXt` together. Each is charged its stored length before its body is allocated, and an `iCCP` or compressed XMP is
  charged again for what its inflated size adds, so a chunk costs the larger of the two; every other ancillary chunk
  is skipped unread. The charge comes before the chunk's CRC is read, so a kept chunk over the limit refuses the file
  even when its CRC is corrupt, where a corrupt one under the limit is skipped. `MaxDecompressedBytes` covers the image data one call inflates and the canvas (doubled for a
  frame that disposes to the previous canvas). The decode checks its cancellation token as it inflates and
  composites. Each frame is delivered as a whole canvas (or region), so `DecodeFrames` writes up to `MaxFrames` times
  the canvas to its sink even when every frame changes one pixel: a sink that cannot afford that returns `null` from
  `BeginFrame` to stop. EXIF orientation reaches `ImageInfo`, with the ICC profile and XMP.
- **Encode:** `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8` and
  `Bgra16`. With default options the encoder writes the smallest lossless form that holds every pixel of every frame:
  gray, palette, RGB, gray-alpha or RGBA at the fewest bits, with a `tRNS` colour key or palette alpha where that is
  exact. `PngEncoderOptions.ColorType` and `BitDepth` force a form (a form that would lose a pixel, or a depth above
  the input's, is refused with `ArgumentException` before any byte is written), `Interlace` writes Adam7 and
  `LoopCount` the APNG's plays. Two or more frames write an APNG with each `EncodeFrame.Delay`; every frame has the
  first frame's size and format.
- **Buffering:** a sequence that reports a count of one (an array or list of one frame) encodes in place with no copy.
  Every other encode copies each frame into pooled memory as it is pulled and checks every frame and option before
  the first byte is written, so a multi-frame encode costs the sum of its frames' sizes, uncapped.
- **Metadata:** an ICC profile (`iCCP`), EXIF (`eXIf`, with frame 0's orientation stamped in) and XMP (an
  uncompressed `iTXt`) are written after `IHDR` and before the image data.

`FrameBuffers` below is not an engine type: it is the caller's own `IFrameSink`, whose `BeginFrame` returns a new
`BufferSink` for each frame and keeps it, whose indexer takes that frame's buffer, and whose `Dispose` disposes every
frame's buffer.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var frames = new FrameBuffers();
ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(apng), new DecodeRequest(), frames);
IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

using var stream = new MemoryStream();
var options = new PngEncoderOptions { LoopCount = info.Animation?.LoopCount ?? 0 };
EncodeFrame[] firstTwo = [new(frames[0], delays[0]), new(frames[1], delays[1])];
registry.Encode("png", firstTwo, stream, options);
```

## GIF

`GifCodec` (`Darkraise.Imaging.Codecs.Gif`) decodes every frame of a GIF87a or GIF89a file, composited with its
disposal and transparency, and encodes stills and animations with a choice of quantizer, dither, colour count, loop
count and palette mode. Its decoded frames equal libnsgif 1.0.0 on the `gif` corpus at zero tolerance, except the
cases `conformance/gif/source.json` lists as `excluded`; its encodes are pinned by SHA-256 on the `gif-encode` corpus.

- **Frames:** as for PNG, `ImageInfo.FrameCount` and `ImageInfo.Animation` describe the file, `Decode` with
  `DecodeRequest.Frame` returns one composited frame and `DecodeFrames` hands every frame to an `IFrameSink`. Every
  frame is `Rgba8` (or `Bgra8` through `IFormatChoosingSink`) at the canvas size, and the canvas starts transparent.
  Disposal 2 clears the frame's region to transparent (0, 0, 0, 0), as browsers do; disposal 3 restores the region as
  it was before the frame. A file of one frame is a still: `FrameCount` 1, `Animation` null.
- **Loop and delays:** `AnimationInfo.LoopCount` counts plays, 0 for forever: no NETSCAPE2.0 or ANIMEXTS1.0 block is
  1 play, a stored count of 0 is forever, a stored `n` of 1 or more is `n + 1` plays. A delay is the stored
  centiseconds times 10 ms, with no floor (a player may raise a short delay; the decoder does not), and zero for a frame
  without a graphic control extension.
- **Recovery:** damaged input decodes as a browser shows it, with one `DecodeWarning` per defect:
  `gif.truncated` (`the input ends at byte <offset> inside <what>`) and `gif.unknown-block` (`unknown block introducer
  0x<hh> at byte <offset>`) are found by the walk over the blocks, so `Identify` and every decode report them;
  `gif.corrupt-frame-data` (`frame <i>, image descriptor at byte <offset>: <detail>`) comes from a decode, which leaves
  the rest of that frame's region as it was. The engine's import reports each as `ImportWarningKind.RecoveredCorruptData`.
  Malformed input that cannot be recovered fails with `MalformedFileException`, limits with
  `LimitExceededException`.
- **Limits:** the logical screen and each frame's size are checked against `MaxWidth`, `MaxHeight` and `MaxPixels`
  before anything is allocated, and the walk refuses a file when it meets frame `MaxFrames + 1`. Each decode call
  charges `MaxDecompressedBytes` the canvas plus one copy of the largest disposal-3 region it needs, before the canvas
  is allocated, then each frame's area as that frame is decoded. The XMP and ICC blocks are charged together against
  `MaxMetadataBytes`, sub-block by sub-block, before their buffer grows. As with PNG, `DecodeFrames` writes up to
  `MaxFrames` canvases to its sink.
- **Encode:** `Bgra8` and `Rgba8`; alpha below 128 is transparent. `GifEncoderOptions` sets `Quantizer` (`MedianCut`,
  the default, or `Wu`, which keeps colour error lower), `Dither` (`None`, `FloydSteinberg` or `Ordered`, an 8x8 Bayer
  matrix), `MaxColors` (2-256, counting the transparent entry), `LoopCount` (plays, 0 forever, as decoded) and `Palette`.
  A frame whose colours fit `MaxColors` is written exactly, without quantizing or dithering. Each animation frame
  after the first is written as the region that changed, with the disposal that keeps it exact.
- **Buffering:** `Local` (the default) writes one colour table per frame and streams: it keeps owned pooled copies of
  the previous, current and next frame (three canvases of 4 bytes a pixel), never a caller's buffer. `Global` writes
  one table for every frame, which the header needs before any frame, so it copies every frame into pooled memory
  before writing the first byte (the sum of the frames' sizes, uncapped).
- **Errors:** options are checked when they are set. An invalid frame throws `ArgumentException` when it is pulled;
  in `Local` mode each frame is written once the next is pulled, so the frames before the one preceding it are
  already written (a refused frame 1 leaves only the header, which decodes to `MalformedFileException`) and the stream
  decodes as a shorter animation with no warning: discard the output after any exception. `Global` mode writes nothing on a frame error.
- **Metadata:** decode reports the first `XMP DataXMP` block (its magic trailer removed) and the first `ICCRGBG1012`
  profile; encode writes both. XMP is stored raw, so a packet holding a 0x00 byte is refused with `ArgumentException` before
  anything is written; the editor's export drops such XMP with `export.metadata-not-carried` instead.

`FrameBuffers` is the caller's frame sink of the PNG section.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var frames = new FrameBuffers();
ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(gif), new DecodeRequest(), frames);
IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

using var stream = new MemoryStream();
var options = new GifEncoderOptions
{
    Quantizer = PaletteQuantizer.Wu,
    Dither = PaletteDither.Ordered,
    LoopCount = info.Animation?.LoopCount ?? 1,
};
EncodeFrame[] firstTwo = [new(frames[0], delays[0]), new(frames[1], delays[1])];
registry.Encode("gif", firstTwo, stream, options);
```

## DDS

`DdsCodec` (`Darkraise.Imaging.Codecs.Dds`) decodes and encodes DirectDraw Surface textures, with or without a DX10
header. It reads the block formats BC1 to BC7 (DXT1 to DXT5 and the ATI and BC4/BC5 FourCCs included), the common uncompressed
DXGI formats (8-bit, packed 16-bit and 10-bit, 16-bit, half and float) and legacy bit-mask layouts (RGB, luminance,
alpha); anything else, palettes, YUV and shared-exponent formats among them, fails with `UnsupportedFormatException`
naming the format. It equals Pillow 12.1.1 on the `dds` corpus at zero tolerance and within two
8-bit steps on `dds-rounding` (`tests/assets/verification/conformance/README.md` § DDS).

- **Sub-images are frames:** every mip level, cube face, array item and volume slice is a frame, in the file's order
  (item, then face, then mip level, then slice), each at its own size, so `ImageInfo.FrameCount` counts them and
  `ImageInfo.Width` and `Height` are mip 0's. `Decode` with `DecodeRequest.Frame` returns one; `DecodeFrames` hands
  them all to an `IFrameSink` with zero delays and `Animation` stays null: a viewer that plays frames must branch on
  the format. `DdsCodec.Describe` returns a `DdsTextureInfo` (format name, block-compressed, sRGB, DX10 header,
  dimension, counts and every `DdsSubImage`) without decoding, and `Find(item, face, mip, slice)` gives a sub-image's
  frame.
- **Output formats:** BC1, BC2, BC3, BC7 and 8-bit colour as `Rgba8` (B8G8R8A8 as `Bgra8`; DXT2 and DXT4 as `Rgba8`
  premultiplied), one-channel formats and BC4 as grey, two-channel formats and BC5 as RGB with blue 0, 16-bit formats as
  16-bit, half, float and BC6H as `RgbaHalf` or `RgbaFloat`. Signed BC4 and BC5 values are shifted by 128 into 0-255
  (BC5's blue is then 128); signed BC6H keeps its sign. sRGB formats are reported (`IsSrgb`), not converted. A reserved
  BC7 mode decodes as transparent black, a reserved BC6H mode as opaque black.
- **TargetSize:** picks the smallest mip level of the requested frame's item and face that still covers the target,
  except in a volume, where the frame is decoded as asked.
- **Limits:** mip 0's size is checked against `MaxWidth`, `MaxHeight` and `MaxPixels`, the sub-image count (and a
  volume's depth or an array's size) against `MaxFrames`, and the file against `MaxInputBytes`, before any pixel is
  read; a file whose sub-images need more bytes than it holds, or that declares more mip levels than its size allows,
  is `MalformedFileException`. A decoded sub-image is charged to `MaxDecompressedBytes` before its sink begins. A file
  of more than `MaxFrames` sub-images is refused whole.
- **Encoding:** `DdsEncoderOptions` picks the stored format (`Rgba8`, `Bgra8`, `Bc1`, `Bc3`, `Bc4`, `Bc5`, `Bc7`), the
  sRGB flag, the mip levels (`DdsMipmaps.None`, `Full` or `Count`: a box filter, in linear light for sRGB), the block encoders'
  effort (`DdsQuality.Fast`, `Normal`, `Slow`), the alpha handling (`Straight`, `Opaque`, `Premultiplied`, `Cutout`,
  which BC1 stores as its one-bit alpha) and the header (DX10, or legacy FourCC and masks for everything but BC7).
  Frames are `Rgba8`, `Bgra8`, `Rgb8` or `Gray8`. One frame is a 2D texture; several are a texture array, a cube map's
  faces or a supplied mip chain, as `DdsEncoderOptions.Layout` says. Options of another type encode BC7 with the
  defaults. `DdsEncoder.Encode` is the same encoder without a registry and converts any interleaved gray or RGB
  format; `DdsEncoder.EncodeSurface` returns one surface's blocks with no header. Block rows encode in parallel to the
  bytes a serial encode gives. BC7 writes mode 6, plus two-subset modes 1 and 3 for opaque blocks and mode 5 for
  blocks with alpha above `Fast`; BC1 and BC3 fit endpoints along the principal axis and refine them by least squares;
  every candidate is scored with the decoder's own arithmetic. BC2, BC6H, volumes and 16-bit or float formats are not
  written.

```csharp
using IByteSource source = ByteSource.FromMemory(dds);
DdsTextureInfo texture = DdsCodec.Describe(source, DecodeLimits.Default, CancellationToken.None);
int frame = texture.Find(item: 0, face: 2, mip: 1, slice: 0)?.Frame ?? 0;
using PixelBuffer face = CodecRegistry.CreateDefault().DecodeToBuffer(source, frame);
```

## SVG

The engine reads SVG documents but does not draw them: drawing is a host's `ISvgRasterizer`
(`Darkraise.Imaging.Svg`). `SvgDocument.Read` returns an `SvgDocumentInfo`: the intrinsic size in CSS pixels (the
root's width and height in px, pt, pc, mm, cm or in, else its viewBox, else 300 x 150, each held to 1 to 16,384) and
the names of the SVG-namespace elements in document order; `UnsupportedBy(rasterizer)` lists those the rasteriser does
not draw, so a host can mark a document as possibly incomplete. Reading is safe on untrusted input: at most
`SvgDocument.MaxBytes` (32 MB), a document type declaration is skipped and its entities are never expanded (a
reference to one fails), and malformed XML or a root that is not `svg` is `MalformedFileException`.

`ISvgRasterizer.Rasterize` draws an `SvgRasterRequest`, a region of the document in its intrinsic pixels into a pixel
size, as premultiplied BGRA8 (`SvgDocument.PixelFormat`); drawing a region at the scale shown is how a viewer keeps a
zoomed document sharp. `Darkraise.Win32UI.Imaging.Direct2DSvgRasterizer` implements it with Direct2D's SVG renderer
(Windows 10 version 1703 and later; `TryCreate` returns null before), in software and without a window. Direct2D
draws a subset of SVG: no text, filters, masks, patterns, markers or `style` elements, and remote images are ignored.
`Darkraise.Assets.SvgPreviewProvider` previews SVG files through a rasteriser, or fails with "No SVG renderer is
installed." without one.

```csharp
using Direct2DSvgRasterizer? rasterizer = Direct2DSvgRasterizer.TryCreate();
byte[] svg = File.ReadAllBytes("icon.svg");
SvgDocumentInfo info = SvgDocument.Read(svg);
IReadOnlyList<string> missing = rasterizer is null ? [] : info.UnsupportedBy(rasterizer);
using PixelBuffer? pixels = rasterizer?.Rasterize(svg, info, SvgRasterRequest.Whole(info, 512));
```

## WebP

`WebPCodec` (`Darkraise.Imaging.Codecs.WebP`) decodes lossy (VP8, with ALPH alpha), lossless (VP8L) and animated WebP
files, and encodes stills and animations. Its decoded frames equal libwebp 1.6.0's RGBA on the `webp` and `webp-suite`
corpora at zero tolerance, except the damaged animations `conformance/webp/source.json` lists as `excluded`; its
encodes are the bytes libwebp 1.6.0 writes for the same pixels and settings, pinned by SHA-256 on the `webp-encode`
corpus. It is ported file by file from libwebp (and its encoder's maths from Arm's optimized-routines), with no native
code.

- **Frames:** as for PNG, `ImageInfo.FrameCount` and `ImageInfo.Animation` describe the file, `Decode` with
  `DecodeRequest.Frame` returns one composited frame and `DecodeFrames` hands every frame to an `IFrameSink`. Every
  frame is `Rgba8` (or `Bgra8` through `IFormatChoosingSink`), straight alpha, at the canvas size; the canvas starts
  transparent black, and the ANIM background colour never reaches a pixel. A file without the VP8X animation flag is a
  still (`FrameCount` 1, `Animation` null); a file with it reports `Animation` whatever its frame count.
- **Loop and delays:** `AnimationInfo.LoopCount` is the ANIM loop count as stored, both ways: plays, 0 for forever. A
  delay is the ANMF milliseconds as stored, 0 included, with no floor. The encoder writes `EncodeFrame.Delay` truncated
  to whole milliseconds, 0 to 16,777,215, and `WebPEncoderOptions.LoopCount` (0-65,535) only for two or more frames;
  a GIF read as 65,536 plays has no WebP equivalent, so pass 65,535.
- **Recovery:** damaged input decodes as a browser shows it. `webp.truncated` (the input ends before the RIFF size or
  inside a chunk: a still keeps the rows decoded, an animation its complete frames; the message names the byte offset
  of the cut chunk) is found by the walk over the chunks, so `Identify` and every decode report it;
  `webp.corrupt-frame-data` (an animation frame's bitstream is invalid inside a complete chunk; the frame is delivered as
  the canvas after the previous frame's disposal, and the message names the frame index and its ANMF chunk's offset)
  comes from a decode of that frame. Every other recovery (bytes past the RIFF size, skipped chunks, a dropped
  duplicate) is silent. The engine's import reports each warning as `ImportWarningKind.RecoveredCorruptData`.
  Malformed input fails with `MalformedFileException`, an unsupported bitstream with `UnsupportedFormatException`,
  limits with `LimitExceededException`.
- **Limits:** the canvas and each frame are checked against `MaxWidth`, `MaxHeight` and `MaxPixels` before anything is
  allocated, and the walk refuses a file when it meets frame `MaxFrames + 1`. Each decode call charges
  `MaxDecompressedBytes` the canvas, then each frame's rectangle cumulatively, before they are allocated, and a frame's
  working buffers on top while that frame decodes. ICCP, EXIF and XMP are charged together against
  `MaxMetadataBytes` by their chunk sizes before they are read.
- **Encode:** `Bgra8` and `Rgba8`. `WebPEncoderOptions` sets `Lossless` (default false), `Quality` (0-100, 75),
  `Effort` (libwebp's `method`, 0-6, 4), `Exact`, `LoopCount` and `MaxKeyframeDistance` (0 keeps libwebp's default, 1
  makes every frame a keyframe, `n` keeps keyframes at most `n` frames apart). With `Exact` false, libwebp's default,
  the colour of fully transparent pixels may change in a lossless encode and is cleared in a lossy one; with `Exact`
  true it is kept. A frame whose alpha is 255 everywhere writes no ALPH. Two or more frames go through libwebp's
  animation encoder: consecutive identical frames are merged into one whose delay is the sum of theirs, so an animation
  whose frames are all identical may be written as a still and lose its loop count and delay.
- **Buffering:** each frame's pixels are copied when the frame is pulled, never kept. A still is encoded from that
  copy. An animation is assembled at the end, as libwebp assembles it: every frame's encoded candidate and the
  animation encoder's canvases (the current frame's copy, the previous frame and the previous frame disposed) are held
  until the sequence ends, and nothing is written until every frame is encoded.
- **Errors:** options are checked when they are set (`ArgumentOutOfRangeException`). `Encode` refuses with
  `ArgumentException`, writing nothing: an empty sequence, a frame whose size or format differs from the first, a
  format outside `EncodeFormats`, a side above 16,383, or a delay that is negative or over 16,777,215 ms.
- **Metadata:** decode reports the first ICCP, EXIF and XMP chunks; encode writes `EncoderOptions.Metadata`'s ICC, EXIF
  (tag 0x0112 set to frame 0's orientation) and XMP into those chunks, with the VP8X flags, as libwebpmux writes
  them. IPTC has no WebP chunk: the editor's export warns `export.metadata-not-carried` for it.
- **Host codecs:** a host that keeps its own WebP codec adds it above `CodecPriority.Default`; added at
  `CodecPriority.Default` after `CreateDefault()`, it loses to `WebPCodec`.

`FrameBuffers` is the caller's frame sink of the PNG section.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var frames = new FrameBuffers();
ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(webp), new DecodeRequest(), frames);
IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

using var still = new MemoryStream();
registry.Encode("webp", [new EncodeFrame(frames[0])], still, new WebPEncoderOptions { Lossless = true });

using var animation = new MemoryStream();
var options = new WebPEncoderOptions { Quality = 80, LoopCount = info.Animation?.LoopCount ?? 0 };
EncodeFrame[] all = [.. delays.Select((delay, i) => new EncodeFrame(frames[i], delay))];
registry.Encode("webp", all, animation, options);
```

## BMP

`BmpCodec` (`Darkraise.Imaging.Codecs.Bmp`) decodes Windows and OS/2 bitmaps as straight `Bgra8` and encodes one
`Bgra8` or `Rgba8` frame. Its decoded pixels equal libnsbmp 0.1.7 on the `bmp` and `bmp-suite` corpora at zero
tolerance, except the cases `source.json` lists as `excluded`; its encodes are pinned by SHA-256 on `bmp-encode`.

- **Reads:** header sizes 12, 16 to 64 (OS/2 2.x), 40, 52, 56, 108 and 124; 1, 2, 4, 8, 16, 24 and 32 bits; `BI_RGB`,
  RLE4, RLE8, OS/2 RLE24, `BI_BITFIELDS` and `BI_ALPHABITFIELDS` with any contiguous masks; top-down and bottom-up
  rows; a whole PNG or JPEG file as the pixel data (`BI_PNG`, `BI_JPEG`), decoded by `PngCodec` or `JpegCodec`.
- **Channels:** a channel narrower than 8 bits widens by bit replication. 32-bit `BI_RGB` ignores its fourth byte;
  alpha counts for `BI_ALPHABITFIELDS` and for `BI_BITFIELDS` with an alpha mask in a 56, 108 or 124-byte header. A
  pixel no run-length command paints is transparent, and an index past the palette is opaque black.
- **Recovery:** a file that ends inside its pixel data keeps the pixels it holds whole, every later pixel is
  transparent black, and the decode succeeds with `bmp.truncated`; `bmp.corrupt-rle` is a run or a jump met after the
  cursor has left the image, where painting stops. Each message names the byte offset. `Identify` reports
  `bmp.truncated` of an uncompressed file too. A cut header, mask or palette is `MalformedFileException`.
- **Metadata:** `ImageInfo.IccProfile` is the profile a 124-byte header embeds (a linked profile is ignored), charged
  against `MaxMetadataBytes`; `EncoderOptions.Metadata.IccProfile` writes one, under a 124-byte header.
- **Encode:** `BmpEncoderOptions.Depth` is `Auto` (the default: `Rgb24` when every pixel is opaque, `Argb32`
  otherwise), `Indexed1`, `Indexed4`, `Indexed8`, `Rgb555`, `Rgb565`, `Rgb24` or `Argb32`; every depth but `Argb32`
  drops alpha. An indexed depth keeps the image's colours exactly when they fit, in order of first appearance, and
  otherwise reduces them with `Quantizer` (`MedianCut`, the default, or `Wu`) and `Dither` (`None`, the default,
  `FloydSteinberg` or `Ordered`). `Rle` (default false) is valid with `Indexed4` and `Indexed8` only. A refused
  encode (`ArgumentException`: another format, a second frame, `Rle` at another depth) writes nothing.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var sink = new BufferSink();
ImageInfo info = registry.Decode(ByteSource.FromMemory(bmp), new DecodeRequest(), sink);
using PixelBuffer image = sink.TakeBuffer();
string[] notes = [.. info.Warnings.Select(warning => $"{warning.Code}: {warning.Message}")];

using var stream = new MemoryStream();
var options = new BmpEncoderOptions
{
    Depth = BmpDepth.Indexed8,
    Rle = true,
    Metadata = new ImageMetadata(IccProfile: info.IccProfile),
};
registry.Encode("bmp", [new EncodeFrame(image)], stream, options);
```

## ICO and CUR

`IcoCodec` and `CurCodec` (`Darkraise.Imaging.Codecs.Ico`) decode and encode Windows icon and cursor files. Every
image of a file is a frame, delivered as straight `Bgra8` at its own size with a zero delay. Decoded frames equal
libnsbmp 0.1.7 (bitmap entries) and libpng (PNG entries) on the `ico` corpus at zero tolerance, except the cases
`source.json` lists as `excluded`; encodes are pinned by SHA-256 on `ico-encode`.

- **Reads:** bitmap entries of 1 to 32 bits with their AND mask, and PNG entries, which `PngCodec` decodes. Below
  32 bits a set mask bit makes the pixel transparent; at 32 bits the stored alpha is delivered, unless every alpha
  byte of the entry is 0, when the mask decides.
- **Frame order:** a decode orders the frames best first: the most pixels, then the higher bit depth, then directory
  order. `ImageInfo.Width` and `Height` are frame 0's. An encode writes one entry per frame in the order given.
  `IconDirectory.Read` lists the entries in file order (`Width`, `Height`, `BitsPerPixel`, `IsPng`, a cursor's
  `Hotspot`), and `IconEntry.Frame` is the frame an entry decodes as, or -1 for an entry the walk dropped.
- **Regions:** `DecodeRequest.Region` is in the coordinates of the frame decoded. `CodecRegistry.DecodeRegion`
  checks a region against frame 0's size, so a region of a later frame goes through `IconDirectory` (for that
  frame's size) and the codec's own `DecodeRegion`.
- **Recovery:** an entry is dropped with `ico.truncated` when its range ends before its bitmap header and palette
  do, or when it is a PNG whose declared bytes are not all in the file, and with `ico.corrupt-entry` when it holds
  neither a PNG with a usable header nor a usable bitmap header. A bitmap entry whose range ends inside its rows or
  its mask is kept with `ico.truncated`, its missing pixels zero. Each message names the entry's index, and
  `Identify` reports both codes. A file with no entry left, or a cut directory, is `MalformedFileException`.
- **Encode:** `Bgra8` and `Rgba8` frames of at most 256 pixels a side. `IcoEncoderOptions.PngThreshold` (1 to 256,
  default 256; null writes no PNG entry) makes a frame with a side of at least that many pixels a PNG entry; every
  other frame is a bitmap entry at `Depth` (`Argb32`, the default, `Rgb24`, `Indexed8`, `Indexed4` or `Indexed1`)
  with its AND mask, reduced with `Quantizer` and `Dither` as BMP is. `CurEncoderOptions` adds `Hotspots`, one per
  frame in the order given (empty: (0, 0) for each); a hotspot outside its frame is refused.

`FrameBuffers` is the caller's frame sink of the PNG section.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using IByteSource source = ByteSource.FromMemory(cursor);
IconDirectory directory = IconDirectory.Read(source, DecodeLimits.Default, CancellationToken.None);
using var frames = new FrameBuffers();
ImageInfo info = registry.DecodeFrames(source, new DecodeRequest(), frames);

// The directory is in file order and the frames are best first: Frame maps an entry to its frame.
var hotspots = new PointI[directory.Entries.Count(entry => entry.Frame >= 0)];
foreach (IconEntry entry in directory.Entries.Where(entry => entry.Frame >= 0))
    hotspots[entry.Frame] = entry.Hotspot;

using var stream = new MemoryStream();
EncodeFrame[] all = [.. hotspots.Select((_, frame) => new EncodeFrame(frames[frame]))];
registry.Encode("cur", all, stream, new CurEncoderOptions { Hotspots = hotspots });
```

## TGA

`TgaCodec` (`Darkraise.Imaging.Codecs.Tga`) decodes and encodes Truevision TGA files. TGA has no signature, so a TGA
is never detected by its content: it is detected only with one of its extensions (`.tga`, `.icb`, `.vda`, `.vst`) as
the hint, and a file whose first bytes also pass the cursor test is read as a cursor. Decoded pixels equal stb_image
on the `tga` corpus at zero tolerance, except the cases `source.json` lists as `excluded`; encodes are pinned by
SHA-256 on `tga-encode`.

- **Reads:** types 1, 2, 3, 9, 10 and 11 at 8 to 32 bits, colour maps of 15 to 32 bits and the four origins.
  True-colour and colour-mapped images are delivered as straight `Bgra8`, 8-bit gray as `Gray8` and 16-bit gray with
  alpha as `GrayAlpha8`, the top row first.
- **Recovery:** `tga.truncated` is a file that ends inside its pixel data, and `tga.corrupt-rle` a packet holding
  more pixels than the image has left (the pixels that fit are kept); the pixels after the damage are zero. Each
  message names the byte offset, and `Identify` reports `tga.truncated` of an uncompressed file. A missing footer is
  not damage.
- **Encode:** `Bgra8`, `Rgba8`, `Gray8` and `GrayAlpha8`. `TgaEncoderOptions.Kind` is `Auto` (the default:
  `TrueColor24` without alpha, `TrueColor32` with it, `Gray8` or `GrayAlpha16` for gray input), `TrueColor16`,
  `TrueColor24`, `TrueColor32`, `Gray8`, `GrayAlpha16` or `ColorMapped8`; a gray kind takes only gray input and a
  colour kind only colour input. `Rle` (default false) writes packets that never cross a row, `BottomUp` (default
  false) stores the bottom row first, and `Quantizer` and `Dither` reduce a `ColorMapped8` image whose colours do
  not fit 256 entries. A TGA 2.0 footer is always written.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using PixelBuffer image = registry.DecodeToBuffer(ByteSource.FromMemory(tga), extensionHint: ".tga");

using var stream = new MemoryStream();
var options = new TgaEncoderOptions { Kind = TgaKind.TrueColor32, Rle = true };
registry.Encode("tga", [new EncodeFrame(image)], stream, options);
```

## PNM

`PnmCodec` (`Darkraise.Imaging.Codecs.Pnm`) decodes and encodes the Netpbm family: PBM, PGM and PPM in their plain
and raw forms (`P1` to `P6`), PAM (`P7`) and PFM (`PF`, `Pf`). Decoded pixels equal Netpbm 10.86 on the `pnm` corpus
at zero tolerance; encodes are pinned by SHA-256 on `pnm-encode`.

- **Reads:** maxval 1 to 65,535, each sample scaled to the full range of the delivered depth, and only the first
  image of a file. The decode delivers what the file stores: `Gray8` (PBM, and PGM up to maxval 255), `Gray16`,
  `Rgb8`, `Rgb16`, for PAM also `GrayAlpha8`, `GrayAlpha16`, `Rgba8` and `Rgba16`, and for PFM 32-bit float gray or
  RGB (`new PixelFormat(ColorModel.Gray, SampleType.Float32)` and its `ColorModel.Rgb` twin), the top row first.
- **Recovery:** `pnm.truncated` is a file that ends inside its raster (the samples after it are zero), and
  `pnm.corrupt-sample`, added once, a plain-format token that is not a number (read as zero) or a sample above
  maxval (clamped). Each message names the byte offset, and `Identify` reports `pnm.truncated` of a raw file. A
  header that is cut or holds a value outside its range is `MalformedFileException`.
- **Encode:** `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8` and the two
  float formats. `PnmEncoderOptions.Format` is `Auto` (the default: PGM for gray, PPM for RGB, PAM when the frame has
  alpha, PFM for float), `Pbm` (a `Gray8` frame of 0 and 255 only), `Pgm`, `Ppm`, `Pam` or `Pfm`; a format the frame
  cannot fill without a conversion is refused. `Plain` (default false) writes the ASCII form of PBM, PGM or PPM in
  lines of at most 70 characters. A PFM is written little-endian with scale -1.0.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using PixelBuffer gray = registry.DecodeToBuffer(ByteSource.FromMemory(pgm));
using PixelBuffer linear = registry.DecodeToBuffer(ByteSource.FromMemory(pfm));
float topRed = MemoryMarshal.Read<float>(linear.GetRow(0, 0));

using PixelBuffer colour = registry.DecodeToBuffer(ByteSource.FromMemory(pgm), target: PixelFormat.Rgb8);
using var stream = new MemoryStream();
var options = new PnmEncoderOptions { Format = PnmFormat.Ppm, Plain = true };
registry.Encode("pnm", [new EncodeFrame(colour)], stream, options);
```

## QOI

`QoiCodec` (`Darkraise.Imaging.Codecs.Qoi`) is a managed port of `qoi.h`: it decodes a QOI file as `Rgb8` (3
channels) or `Rgba8` (4 channels) and encodes `Rgb8`, `Rgba8` and `Bgra8` frames to the bytes the reference encoder
writes for the same pixels, which the `qoi-encode` corpus checks. Decoded pixels equal `qoi.h` on the `qoi` and
`qoi-suite` corpora at zero tolerance.

- **Recovery:** `qoi.truncated` is a file whose chunks end before the last pixel: the pixels decoded are kept, the
  rest are zero and the message names the byte offset. A missing end marker after the last pixel is not damage. A
  wrong magic or a cut header is `MalformedFileException`.
- **Encode:** `QoiEncoderOptions.LinearColorspace` (default false) sets the header's colourspace byte to 1; it does
  not change a pixel. An `Rgb8` frame is written with 3 channels, an `Rgba8` or `Bgra8` frame with 4.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using PixelBuffer image = registry.DecodeToBuffer(ByteSource.FromMemory(qoi));

using var stream = new MemoryStream();
registry.Encode("qoi", [new EncodeFrame(image)], stream, new QoiEncoderOptions { LinearColorspace = true });
```

## Textures

`Darkraise.Imaging.Textures` holds game-texture tools over `PixelBuffer`. Each takes any interleaved gray or RGB
format, works in straight-alpha float RGBA, and returns a new buffer in the source's format that the caller disposes
(painting is the exception: it works in place on 8-bit formats).

- **`MipChain.Generate`** returns the image and every level below it, each max(1, size / 2) of the one before.
  `MipOptions` picks the filter (`Box`, `Triangle`, `Kaiser`), linear-light averaging (`SrgbCorrect`), alpha-test
  coverage that stays constant down the chain (`PreserveAlphaCoverage`, `AlphaCutoff`), renormalised normal-map levels
  (`NormalMap`), wrapping edges (`Wrap`) and `MaxLevels`.
- **`NormalMaps`**: `FromHeight` (Sobel, OpenGL or DirectX green), `Renormalize`, `FlipGreen`, `ReconstructZ` for a
  two-channel BC5 map, and `Blend`, reoriented normal mapping of a detail map over a base.
- **`ChannelPacking`**: `Pack` builds an `Rgba8` texture from up to four images with a channel selector, default and
  inversion per slot; `Unpack` takes one channel out as `Gray8`; `PackOcclusionRoughnessMetallic` is glTF's ORM
  (R occlusion, G roughness, B metallic), `PackUnityMetallicSmoothness` and `PackUnityMaskMap` are Unity's, with
  smoothness = 1 − roughness in alpha.
- **`Tiling`**: `Offset` shifts with wrap-around; `MakeSeamless` cross-fades each edge with the mirrored opposite edge.
- **`Recolor`**: `Tint` (a multiply in linear light), `HueShift`, `ReplaceHue` and `ColorizeByMask`; alpha is kept.
- **`TextureAtlas.Pack`** shelf-packs images into one `Rgba8` atlas, with padding filled by each image's edge pixels
  and optional power-of-two sides, and returns each image's rectangle.
- **`UvPainting`**: `Dab` and `Stroke` paint a round brush at UV coordinates in place and return the changed
  rectangle; `DilateEdges` bleeds covered pixels outwards over a coverage mask for UV seams.
- **`TextureEncoding.EncodeDds`** writes a DDS texture whose mip levels come from `MipChain` and not from the DDS
  encoder's own box filter, which keeps the codec module free of the rest of the engine.

## Resampling

`Darkraise.Imaging.Resampling` resizes pixels: `Resampler.Resize` a `PixelBuffer`, and `ResamplingSink` the rows a
decode streams into it, with the same bytes either way. It sits above the codec module, which references neither it
nor colour management.

- **Filters** (`ResampleOptions.Filter`, default `Lanczos3`): `Nearest`, `Box`, `Bilinear`, `Bicubic` (Catmull-Rom),
  `Mitchell` (B = C = 1/3) and `Lanczos3`. Each axis is filtered on its own with pixel centres aligned; on
  minification the kernel is stretched by the ratio, and taps past an edge read the edge pixel. At equal size the
  pixels are copied unchanged.
- **Pixels:** every interleaved gray, RGB, CMYK and Lab format at 8 or 16 bits or in float, with or without alpha;
  a planar format is refused (`Resampler.Supports`). The output keeps the source's format, ICC profile and
  orientation. Straight alpha is premultiplied for the filter and divided out afterwards; integer results are
  clamped and rounded half to even, floats keep their overshoot.
- **Linear light** (`ResampleOptions.LinearLight`, default false) filters colour through the inverse sRGB curve,
  whatever profile the pixels carry; it is refused for CMYK and Lab. Convert other pixels to sRGB first.
- **Region:** `ResampleOptions.SourceRegion` resizes one rectangle of the source.
- **Memory:** the sink holds one source row, at most eight filtered rows and two weight tables, whatever the image's
  height or the ratio, so a thumbnail of a very large image costs a few rows of the source's width. The horizontal
  and vertical passes have scalar, 128-bit and 256-bit paths that give the same bytes.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var buffer = new BufferSink();
var options = new ResampleOptions { Filter = ResampleFilter.Lanczos3, LinearLight = true };
using var sink = new ResamplingSink(buffer, new SizeI(64, 48), options);
registry.Decode(ByteSource.FromMemory(png), new DecodeRequest(), sink);
using PixelBuffer thumbnail = buffer.TakeBuffer();
```

Not in this module: resize modes (fit, cover, pad), EXIF orientation as a pixel operation, and planar YCbCr.

## Colour management

`Darkraise.Imaging.Color` reads ICC v2 and v4 profiles and converts pixels between any two. Nothing converts unless
asked: a decode delivers the file's pixels with the file's profile in `ImageInfo.IccProfile`.

- **Profiles:** `ColorProfile.Read` reads input, display, output and colour-space profiles of gray, RGB, CMYK, Lab
  and XYZ data, matrix/tone-curve and lookup-table (`lut8`, `lut16`, `lutAToB`, `lutBToA`) alike, under
  `ColorProfileLimits` (size and tag count). A malformed profile throws `MalformedFileException`, an unsupported
  one (a device link, an abstract or named-colour profile, version 5) `UnsupportedFormatException`. The built-ins
  are `SRgb`, `AdobeRgbCompatible`, `DisplayP3` and `LabD50`; `ToIcc()` writes a built-in as a version 4 profile, and
  `Read` of those bytes returns the built-in itself.
- **Transforms:** `ColorTransform.Create(source, sourceFormat, target, targetFormat, options)` links two profiles at
  the intent of `ColorConversionOptions` (default relative colorimetric with black point compensation), as Little
  CMS 2.19.1 does: tables interpolated tetrahedrally, absolute colorimetric scaled by the media white points, black
  points detected as Little CMS detects them. `CanBeSource` and `CanBeTarget` say whether a profile has a path for a
  side. Two matrix RGB profiles at 8 or 16 bits take the matrix path; any other 8-bit pair a precomputed table;
  everything else is evaluated per pixel in float, unclamped for float formats. 8-bit matrix conversions, and those from
  an RGB `lut8`/`lut16` profile with an XYZ connection space to a matrix profile at integer depths, run from tables
  that `Create` builds (about half a millisecond) and the profile's curves keep. A format's colour model must match
  its profile's colour space; alpha is carried.
- **Applying it:** `ColorConvertingSink` converts what a decode streams, `registry.DecodeToProfile` decodes through
  it into a buffer, and `ColorConverter.Convert` converts a buffer by its `IccProfile`. A converted buffer carries the
  target's bytes, or none when the target is the built-in sRGB.
- **Untagged pixels:** without a usable profile, RGB and gray pixels are taken as sRGB, Lab pixels as D50 Lab, and
  CMYK pixels are converted with `PixelConverter`'s ink formula as sRGB, unless
  `ColorConversionOptions.DefaultCmykProfile` names a CMYK profile. A malformed or over-limit profile, one of an
  unsupported kind, or one whose colour space is not the pixels' is set aside (`IgnoredProfileReason`), unless
  `StrictProfiles` asks for the exception.
- **Outcome** (`ColorConvertingSink.Outcome`, or the `out` argument of `DecodeToProfile` and `Convert`): `Converted`,
  `AlreadyInTarget` (equal profile ids: the colours are unchanged), `AssumedDefault` (no profile), `ProfileIgnored`
  (an unusable profile) and `FormulaCmyk` (CMYK through the ink formula).
- **The editor's engine:** `ColorEngine` works in matrix RGB profiles only. Opening a file whose profile cannot be a
  working profile (a table-based RGB, gray or CMYK profile) converts it to sRGB and reports the `ProfileConverted`
  warning; an export embeds the document's profile where the codec can carry it.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
var options = new ColorConversionOptions { Intent = RenderingIntent.Perceptual };
using PixelBuffer srgb = registry.DecodeToProfile(
    ByteSource.FromMemory(jpeg),
    ColorProfile.SRgb,
    out ColorConversionOutcome outcome,
    options: options
);
```

Not in this module: device-link, abstract and named-colour profiles, `multiProcessElementsType` pipelines, ICC v5,
gamut checks and proofing, and profiles synthesised from PNG `gAMA`, `cHRM`, `sRGB` and `cICP` chunks or from EXIF.

## Metadata

`Darkraise.Imaging.Metadata` reads and rewrites EXIF, XMP, IPTC-IIM and ICC in place, without decoding pixels, in
JPEG, PNG and APNG, WebP, GIF, TIFF, BigTIFF, DNG and the TIFF-based raws, HEIF, HEIC and AVIF, and JPEG XL (in a
container or as a bare codestream); Canon CR3 and Fujifilm RAF are read only. It sits beside Resampling and colour
management above the codec module, which references none of them.

- **Reading:** `MetadataReader.Read` sniffs the container and returns a `MetadataSet`: the parsed blocks (`Exif`,
  `Xmp`, `Iptc`, `Icc`), the embedded `Thumbnails`, and `Properties`, the common properties (description, title,
  creators, copyright, keywords, dates, location, GPS, orientation, rating, camera facts) reconciled by the MWG
  guidelines. `MetadataReader.Parse` does the same for the blocks of an `ImageMetadata`, and `ToBlocks` returns a
  set's blocks for an encoder.
- **Lenient reading:** a block that does not parse or passes its own cap (`MetadataLimits`) becomes one
  `MetadataWarning` (kind, offset, exception type, message) and is absent from the set, so a damaged file still gives
  what it holds. The structural caps, a broken locating structure (a signature, a TIFF-family IFD0, the HEIF `meta`
  model) and cancellation throw in both modes; `MetadataReadOptions.Strict` throws for every failure.
- **Bounded work:** a read touches only metadata and structure bytes: no byte from a JPEG's first SOS on, no strip or
  tile of a TIFF, no `IDAT`, no image item of a HEIF or AVIF, no byte from a JPEG XL's first frame on. A rewrite
  rents the read's structure plus twice the metadata it writes plus 1 MiB, whatever the size of the image data.
- **Rewriting:** `MetadataWriter.Rewrite` copies the source to a stream with a `MetadataEdit` applied: raw edits
  (`SetExifEntry`, `SetXmpProperty`, `SetIptc`, `SetIccProfile`, `Remove`, thumbnails) and typed ones (`SetDescription`,
  `SetKeywords`, `SetGps`, `SetRating`, …) written to every block that holds the property. The whole edit and the
  source's structure are checked before the first byte; untouched blocks and image data are copied, never decoded;
  nothing stamps the current time or a tool name. `MetadataWriteResult` says which blocks were written and which
  properties had no place in the container.
- **Unreadable blocks:** an edit that touches a kind whose block did not parse, or is incomplete (an extended XMP
  whose digest fails, an EXIF with a looping pointer), throws `MalformedFileException` naming the block and its offset
  before any byte is written. `Remove` of that kind is allowed, and `MetadataWriteOptions.ReplaceUnreadableBlocks`
  replaces the block instead, recorded in `MetadataWriteResult.ReplacedBlocks`.
- **Growth:** TIFF and HEIF rewrites append. A TIFF rewrite writes its changed IFDs and values after the source's end
  and zeroes the ranges it no longer references; a HEIF or AVIF rewrite rebuilds `meta` and puts the new items in an
  `mdat` at the end, zeroing the old extents. Zeroed ranges are not reused, so each rewrite grows the file by what it
  writes.
- **Damaged TIFF files:** a rewrite does not mend. When a pointer, value, strip, tile or preview that the output keeps
  runs past the end of the file, so that it would come to name the appended bytes, when a pointer names a directory
  that could not be read, when a directory to rewrite holds a tag twice, when a tag that describes the image data has
  another type than an unsigned integer one, or when a range the edit writes lies in the image data or in another
  structure, the edit is refused with `MalformedFileException` before a byte is written, `ReplaceUnreadableBlocks` or
  not. An edit that changes no directory, such as a removal of EXIF the file does not hold, appends nothing and copies
  the file even where image data or a value runs past its end. `Remove(MetadataKinds.Exif)` is refused there too when a
  directory that could hold another Exif or GPS pointer cannot be read.
- **Wrong sizes that cameras write:** these give a warning instead of a refusal. Lossless JPEG raw data that states its
  uncompressed size (Hasselblad 3FR); an uncompressed preview strip (reduced resolution, or in a CR2) whose stored size
  is inside the file but smaller than its picture; an RW2 whose raw data, named by its raw data offset (tag 0x0118),
  states two bytes for each photosite of the sensor (Panasonic FX150, FZ28 and LX3, Leica D-LUX 4); a subsampled YCbCr
  strip that ends the file and states its size without subsampling (the DNGs of Samsung's Galaxy S9 and S10); and the
  value of a private tag that nothing in the engine reads (0xC519 in a Hasselblad .fff), which is copied as it stands. In
  the last three cases the rewrite does not work out where the data really ends: it counts everything from the data's
  start to the end of the file as that data and refuses an edit that would change bytes there. What an earlier edit
  appended is part of that, and the YCbCr strip no longer ends the file, so an edited file of these three refuses most
  later edits: make all changes in one `MetadataEdit` of the original file. The Panasonic L10 states the same size but
  names its raw data with `StripOffsets` alone. Decoders then choose the packing by the length of the file, and appended
  metadata can make them decode noise, so an edit that would append to it is refused.
- **Pointers of 0:** an EXIF, GPS, Interop or SubIFDs pointer of 0, as the FIMI X8SE writes, names nothing. It marks
  the EXIF block as incomplete, so an edit of EXIF needs `ReplaceUnreadableBlocks`; other edits go on. An edit that
  removes the Exif or the GPS directory such a pointer should name, or an entry of that directory, is always refused.
- **Removals from TIFF files:** a removal zeroes what it removes or is refused. It is refused where a value cannot be
  located (an entry of an unknown type, a value that runs past the end, or a GPS coordinate, altitude or time stated
  smaller than EXIF defines it) and where a removed directory has no entries or names a next one. Another tag's count or
  type that is wrong but valid cannot be told from a right one: only the bytes it states are zeroed. The EXIF model holds
  IFD0's Exif and GPS directories only. `Remove(MetadataKinds.Exif)` is refused where a later page or a SubIFD has either,
  and `RemoveGps` where one has a GPS directory or an XMP packet with a position.
- **Several pictures in one file:** `RemoveGps`, and `Remove` of EXIF, XMP or IPTC, reach every picture of a JPEG that
  holds several (those its MPF index names, and JPEGs that start where the picture before them ends) and every EXIF and
  XMP item of a HEIF or AVIF file. A later JPEG that cannot be searched refuses the rewrite. Every other edit changes the
  first or primary picture alone. A video behind a picture and the metadata inside a preview JPEG are copied as they are.
- **Orientation:** `Properties.Orientation` is the transform from the stored image to the displayed one, as the EXIF
  values 1 to 8. In HEIF and AVIF it comes from the primary item's `irot` and `imir`, which decoders apply themselves,
  and in JPEG XL from the codestream header; an EXIF `Orientation` that disagrees there is a warning, and
  `SetOrientation` is refused.
- **Raws:** rewrites of the TIFF-based raws are judged by ExifTool only, not by the vendors' software. A maker note
  keeps its offset where it can; `MetadataWriteResult.MakerNote` says whether it was kept, moved, shifted or left out.
- **Replacing a file:** `Rewrite` never writes to its source, and after a failure or cancellation the output is
  incomplete. To replace a file, rewrite into a temporary file beside it and rename that over the original.
- **Export:** `MetadataFilter.Apply` keeps a scope of the blocks (`All`, `NoLocation`, `RightsOnly`, `None`); the
  engine's export maps `MetadataPolicy` `Preserve`, `StripLocation`, `CopyrightOnly` and `StripAll` to those scopes.

```csharp
using IByteSource source = ByteSource.FromMemory(jpeg);
MetadataSet set = MetadataReader.Read(source);
string? title = set.Properties.Title;
GpsPosition? gps = set.Properties.Gps;
string[] notes = [.. set.Warnings.Select(warning => $"{warning.Kind} at {warning.Offset}: {warning.Message}")];

var edit = new MetadataEdit().SetDescription("Harbour at dawn").SetKeywords(["harbour", "dawn"]).RemoveGps();
using var output = new MemoryStream();
MetadataWriteResult result = MetadataWriter.Rewrite(source, output, edit);

ImageMetadata shared = MetadataFilter.Apply(set.ToBlocks(), MetadataScope.NoLocation);
```

Not in this module: per-vendor maker-note tag decoding, XMP sidecar files, rewriting CR3 or RAF, and writing the JPEG
XL header's orientation.

## Serving

`Darkraise.Imaging.Serving` turns one source into up to 16 resized, upright, colour-converted, re-encoded outputs
with one decode: `ImageServer.Serve(source, request, codecs, cancellationToken)`. The decoded rows fan out to one
chain per output (resize, colour, orientation) into a buffer of the output's size, so no full-size image is held, and
a JPEG decodes at the smallest 1/2, 1/4 or 1/8 scale that still holds every output. It sits above the codec,
resampling, colour and metadata modules and uses no document model; nothing else in the engine references it.

- **Outputs** (`ServeOutput`): a destination, a format the registry encodes, a size and a mode: `Fit` inside the box,
  `Cover` (a centred crop of the box's aspect ratio, then the box) or `Exact`; `Fit` and `Cover` do not upscale unless
  `AllowUpscale`, and `Exact` always reaches its size.
  `Filter` (default `Lanczos3`) and `LinearLight` go to the resampler. `Profile` converts to that RGB profile and
  embeds it; null converts to sRGB and embeds none. `Metadata` (default `MetadataScope.None`) keeps source blocks
  through `MetadataFilter`, with orientation 1 written into the blocks that carry it. `Encoder` and `LoopCount` go to
  the encoder; `Animate` keeps a multi-frame source's frames, up to `ServeRequest.MaxOutputFrames` (300).
- **Writing:** every output is encoded into memory first; the destinations are written in order only after all of them
  have encoded, so a failure or a cancellation leaves every destination unwritten. `ServeResult` gives each output's
  size, frame count, bytes and colour outcome.
- **Budget:** `ServeRequest.MemoryBudget` (256 MiB by default) bounds the bytes a serve holds live, the codec's copy
  of the source included. Before decoding, Serving reserves its own buffers exactly from the target sizes, the
  encoders' working and encoded bytes from a table measured per format and options, and gives the decoder the rest as
  `MaxDecompressedBytes`. JPEG, AVIF and HEIC code whole blocks, so the table counts a target's sides rounded up to 8
  samples, or to 16 for a JPEG with subsampled chroma. A request that cannot fit is refused with `LimitExceededException` before any pixel is
  read. The caller's `IByteSource`, arrays idle in the shared `ArrayPool`s after their return and the native zlib
  state of the PNG encoder and of TIFF's Deflate are outside the budget and outside its measure. The decoder shares, the encoder table and the
  sinks' bounds are measured on linux-x64 in Release; other platforms are not measured yet.
- **JBIG2** counts its work and not its bytes, so its share is passed on as eight units a byte, the least it charges what
  it holds: an A4 page of 1,200 dpi takes 296 million units and 35 MB, and fits the default budget. A refusal names both
  numbers. A host's own JBIG2 codec is given its share in bytes, as any other codec.
- **JPEG floor:** the JPEG decoder checks its full stored decoded size against its share even when it decodes scaled,
  so a JPEG served at 1/8 still needs that size to fit.
- **Guesses:** an encoder the table does not know (a host codec) is reserved 16 bytes per pixel working and 16
  encoded; a decoder it does not know gets the largest measured allowance.
- **No JPEG XL output:** a serve reads JPEG XL but refuses an output `JpegXlCodec` would write with an
  `ArgumentException`: no row of the table measures its encoder, whose need can pass the guess above. A host serves `jxl`
  through an encoder of its own, added above `CodecPriority.Default`.
- **Linear light** applies to gray and RGB sources and uses the sRGB curve whatever the RGB profile says.
- **EXIF:** a kept EXIF block keeps its stored dimension tags (`PixelXDimension`, `PixelYDimension`), which then name
  the source's size, not the output's.
- **Animation:** the largest animated case the default budget admits is an 87-frame 1024x576 GIF served to one
  animated WebP output in a 1024 box (`tests/assets/verification/serving-memory.json`).

```csharp
using IByteSource source = ByteSource.FromMemory(jpeg);
using var large = new MemoryStream();
using var medium = new MemoryStream();
using var square = new MemoryStream();
var request = new ServeRequest
{
    Outputs =
    [
        new ServeOutput
        {
            Destination = large,
            FormatId = "webp",
            Size = new SizeI(1024, 1024),
        },
        new ServeOutput
        {
            Destination = medium,
            FormatId = "webp",
            Size = new SizeI(512, 512),
        },
        new ServeOutput
        {
            Destination = square,
            FormatId = "jpeg",
            Size = new SizeI(128, 128),
            Mode = ResizeMode.Cover,
        },
    ],
};
ServeResult result = ImageServer.Serve(source, request);
```

## AVIF

`AvifCodec` (in the default registry) decodes and encodes AVIF. It encodes stills and sequences of 8- and 16-bit gray,
RGB and RGBA frames, alpha as an auxiliary image, with EXIF, XMP and ICC items; decoding is described under
[AVIF decoding](#avif-decoding). Its AV1 encoder is an intra-only port
of libaom 3.14.1's all-intra mode at `cpu-used` 6 and 9 with `tune=psnr`: CDEF on, loop restoration, delta-q,
palette, intra block copy and screen-content tools off, on the calling thread, in the fewest tiles AV1 allows (one up
to 4,096 pixels wide and 4,096x2,304 pixels in area). A sequence is a run of key frames, each at most 65,535 pixels a
side; its delays are whole milliseconds, and one whose delays are all 0 is written with 1 ms for each.

- **Options** (`AvifEncoderOptions`): `Quality` 0-100 (60; mapped to the quantiser as libavif maps it), `AlphaQuality`,
  `Lossless` (quantiser 0, 4:4:4 and, for RGB, the identity matrix), `Speed` 6 (default) or 9, `BitDepth` 8, 10 or
  12 (8-bit input codes 8 bits), `Subsampling` (4:2:0 by default; gray codes 4:0:0), `Matrix` (`AvifMatrix.Bt601` by
  default, `Bt709`, `Bt2020Ncl`, `Identity`), `FullRange` (true) and `LoopCount`.
- **Determinism:** the bytes depend only on the pixels and the options. The encoder uses no transcendental function
  and no fused multiply-add, so it writes the same file under the JIT and NativeAOT and at the scalar, 128-bit and
  256-bit widths. It is not byte-identical to libaom: dav1d and libaom's decoder both decode its files to its own
  reconstruction, and its BD-rate against avifenc is held within +5% on average (`conformance/avif-encode`).
- **Cancellation:** the token is checked once per 64x64 superblock and inside every filter search loop.

```csharp
using var avif = new MemoryStream();
var options = new AvifEncoderOptions { Quality = 70, Speed = 9 };
CodecRegistry.CreateDefault().Encode("avif", [new EncodeFrame(image)], avif, options);
```

### AVIF decoding

The decoder is a port of libaom 3.14.1's AV1 decoder, with motion after dav1d 1.5.1, in libavif 1.4.2's container
semantics, and its planes are bit-exact with dav1d's on the conformance corpora (`conformance/avif-decode`,
`conformance/av1-streams`).

- **What it decodes:** profiles 0-2 at 8, 10 and 12 bits in 4:0:0, 4:2:0, 4:2:2 and 4:4:4, with every intra tool
  (palette, intra block copy, filter intra, chroma from luma, segmentation, quantizer matrices, lossless) and every
  inter tool, tiles, deblocking, CDEF, loop restoration, superres and film grain; hidden frames and `show_existing_frame`.
  Alpha auxiliary images, grids (`grid`), `iden` items, the clean aperture (`clap`, applied) and sequences (`avis`
  tracks, chosen as libavif chooses between track and primary item). Of an image in several spatial layers the highest
  is given, or the one `lsel` selects; OBUs outside the operating point (`a1op`, else 0) are dropped. Large-scale tiles
  are `UnsupportedFormatException`.
- **Pixels:** 8-bit images arrive as `Rgb8`, `Rgba8`, `Gray8` or `GrayAlpha8`; 10- and 12-bit images as the 16-bit
  formats scaled to the full range, with `ImageInfo.BitsPerSample` 10 or 12. Alpha is straight. RGB stays in the file's
  colour space, reported by `ImageInfo.Cicp` and `ImageInfo.IccProfile`; `irot`/`imir` are reported as
  `ImageInfo.Orientation` and never applied, and EXIF orientation is ignored.
- **Film grain** is added by default; `DecodeRequest.ApplyFilmGrain = false` gives the image without it.
- **Sequences:** a track is an animation, delivered through `DecodeFrames` with the delays of `stts` and the loop count
  of `edts`/`elst`. A decode that starts behind the first frame decodes from the sync sample before it.
  `DecodeRequest.TargetSize` is ignored.
- **Untrusted input:** every cap of `DecodeLimits` is checked before the allocation it sizes (image and superres
  sizes, grid output, items, auxiliary items, item and input bytes, frames, nesting), every plane, reference slot and
  working buffer is charged to `MaxDecompressedBytes` first, and an item or sample may hold at most eight frame
  headers. Failures are `MalformedFileException`, `UnsupportedFormatException` and `LimitExceededException`.
- **Cancellation:** the token is checked per superblock row of each tile and of the deblocking and CDEF passes, per
  restoration stripe, per superres row band, per 32-row film-grain band, per converted band, per grid tile and per
  frame.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var sink = new BufferSink();
ImageInfo info = registry.Decode(ByteSource.FromMemory(avif), new DecodeRequest { ApplyFilmGrain = false }, sink);
using PixelBuffer image = sink.TakeBuffer();
```

## HEIC

`HeicCodec` (in the default registry) decodes and encodes HEIC: HEIF images whose items are HEVC intra pictures. It
encodes one still, as [HEIC encoding](#heic-encoding) says; this section is about decoding. Its HEVC decoder
is a port of the reference software HM-18.0 for the Main, Main 10 and Main Still Picture profiles, with 4:0:0 for alpha
and depth items, and its planes are bit-exact with HM's and libde265's on the conformance corpora (`conformance/hevc`,
`conformance/heic`, and the JCT-VC streams of `conformance/hevc-jctvc` in the nightly corpus). The container is the
shared HEIF layer AVIF uses.

- **What it decodes:** one intra picture per item in 4:2:0 or 4:0:0 at 8 to 10 bits, with every Main tool (tiles,
  wavefront entry points, slices and dependent slice segments, PCM, transform skip, scaling lists, sign hiding,
  deblocking and SAO); grids (`grid`, partial last tiles included), `iden` items, coded alpha (a grid's too), the clean
  aperture (`clap`, applied) and `irot`/`imir` (reported as `ImageInfo.Orientation`, never applied). Range extensions
  (4:2:2, 4:4:4, depths above 10 bits), multilayer streams and essential properties it does not know are
  `UnsupportedFormatException`; a P or B slice is `MalformedFileException`.
- **Pixels:** 8-bit images arrive as `Rgb8`, `Rgba8`, `Gray8` or `GrayAlpha8`; 10-bit images as the 16-bit formats
  scaled to the full range, with `ImageInfo.BitsPerSample` 10. Alpha is straight (a `prem` reference is undone). RGB
  stays in the file's colour space, reported by `ImageInfo.Cicp` (from `colr`, else the stream's VUI, else BT.601 with
  warning `heif.colour-unspecified`) and `ImageInfo.IccProfile`. A HEIC file is one frame; `DecodeRequest.TargetSize`
  is ignored, and a region over a grid decodes only the tiles it touches.
- **Auxiliary images:** `GetAuxiliaryImages` lists the primary image's alpha, depth maps and every other `auxC` image
  (an Apple gain map, say, as `HeicAuxiliaryKind.Other` with its URN unchanged), each with its own size, bit depth,
  clean aperture, orientation and, for a depth map, the `DepthRepresentation` of its SEI. `DecodeAuxiliary` delivers
  one at its own size cropped by its own clean aperture, its orientation reported and not applied, as `Gray8` or
  `Gray16` holding the coded values, unscaled, so the depth representation applies to the samples directly.
- **Untrusted input:** every picture size of an SPS is checked against `DecodeLimits` before its planes are allocated,
  every picture, coding map and canvas is charged to `MaxDecompressedBytes` first, and the counts and value ranges of
  the parameter sets and slice headers are checked where they are parsed, before they size or index anything; the
  container's caps are the layer's (items, auxiliary items, item and input bytes, grid output, nesting). Failures are
  `MalformedFileException`, `UnsupportedFormatException` and `LimitExceededException`.
- **Cancellation:** the token is checked per NAL unit, per CTU row of each tile, per CTU row of the deblocking and SAO
  passes, per grid tile and per converted band.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using IByteSource source = ByteSource.FromMemory(heic);
using var sink = new BufferSink();
ImageInfo info = registry.Decode(source, new DecodeRequest(), sink);
using PixelBuffer image = sink.TakeBuffer();

var codec = new HeicCodec();
var auxiliary = codec.GetAuxiliaryImages(source, DecodeLimits.Default, CancellationToken.None);
HeicAuxiliaryImage depth = auxiliary.First(a => a.Kind == HeicAuxiliaryKind.Depth);
using var depthSink = new BufferSink();
codec.DecodeAuxiliary(source, depth.Index, new DecodeRequest(), depthSink, CancellationToken.None);
using PixelBuffer depthMap = depthSink.TakeBuffer();
```

### HEIC encoding

`HeicCodec` encodes one frame of 8- or 16-bit gray, RGB or RGBA pixels. Its HEVC encoder is a port of Kvazaar 2.3.1's
intra encoder with everything that needs another picture or a second pass left out, and it writes Kvazaar's slices
byte for byte (`conformance/heic-encode`); the file around them follows libavif's writer.

- **Options** (`HeicEncoderOptions`): `Quality` 0-100 (50; every two steps are one step of HEVC's quantiser),
  `AlphaQuality` (`Quality` by default), `Fast` (false; less search, so a shorter encode and a somewhat larger file)
  and `BitDepth` 8 or 10 (8 for 8-bit input and 10 for 16-bit input by default). Any other options encode with these
  defaults and their own metadata.
- **Pixels:** RGB is converted to BT.601 full-range Y'CbCr and coded 4:2:0, gray is coded 4:0:0. Alpha is straight, an
  auxiliary 4:0:0 image, and left out when every sample is opaque. The stream is Main, Main 10 or, for gray, the
  4:0:0 profiles of the range extensions.
- **Colour:** without an ICC profile the file names BT.709's primaries and the sRGB transfer (`nclx` 1/13/6, full
  range). With one, the profile says what the colours are and `nclx` leaves the primaries and the transfer unspecified
  (2/2/6): it states only how the planes were made. Pixels are not converted.
- **Sizes:** an odd side is coded one sample longer, and a clean aperture gives the picture its own size. A picture of
  more than 35,651,584 samples, or with a side longer than 16,888, is coded as a grid of equal tiles of at most 4,096
  samples a side; more than 256 tiles along a side is an `ArgumentException`, before anything is coded.
- **Level:** the level in the file covers the picture's size only. A very noisy picture at a high quality can hold more
  bits than that level's coded picture buffer, as in files libheif writes with x265. A picture whose slice would pass
  H.265's limit on bins per byte ends in zero words, which decoders skip.
- **Metadata:** the ICC profile, EXIF and XMP of `EncoderOptions.Metadata` are written, and the frame's orientation as
  `irot` and `imir` and in the EXIF block. An EXIF block without a TIFF header is an `ArgumentException`. IPTC is not
  written.
- **Not written:** image sequences (a second frame is an `ArgumentException`), thumbnails, depth and gain maps, 4:2:2
  and 4:4:4, 12-bit samples and lossless files (quality 100 still quantises).
- **Determinism:** the bytes depend only on the pixels, the orientation, the metadata and the options, at every vector
  width, under the JIT and NativeAOT.
- **Cancellation and failure:** the token is checked per 64x64 coding tree unit and per converted band. The file is
  written only once every picture is coded, so a cancelled or failed encode writes nothing.
- **Through a `CodecRegistry`,** as in the sample, only the refusal of a second frame stays an `ArgumentException`: every
  other `ArgumentException` above arrives as a `CodecFaultException` with it as the `InnerException`.

```csharp
using var heic = new MemoryStream();
var options = new HeicEncoderOptions
{
    Quality = 60,
    Metadata = new ImageMetadata { Exif = exif },
};
CodecRegistry.CreateDefault().Encode("heic", [new EncodeFrame(image)], heic, options);
```

## TIFF

`TiffCodec` (in the default registry) decodes and encodes TIFF and BigTIFF in either byte order. It reads strips and
tiles, chunky and planar, FillOrder 1 and 2; the compressions None, PackBits, LZW (both variants), Deflate (codes 8 and
32946), CCITT Modified Huffman, Group 3 one- and two-dimensional and Group 4 (a port of libtiff 4.7.1's decoder), and
JPEG (compression 7, through the managed JPEG decoder); the predictors 2 and 3; and gray, palette, RGB, CMYK, YCbCr,
CIELab and ICCLab pages of 1 to 32 bits, unsigned, signed or float. Its pixels equal libtiff's on the conformance
corpora (`conformance/tiff`, and `conformance/tiff-full` in the nightly corpus).

- **Pages:** each directory of the main chain is a page (SubIFDs are not). `Identify` counts them and describes page
  0; `Decode` delivers `DecodeRequest.Frame` and `DecodeFrames` every page in order, each with its own size, format,
  orientation and ICC profile in its `ImageHeader`. `Animation` stays null, so Serving and the editor treat a
  multi-page file as a still. A later directory that cannot be read ends the chain with the warning
  `tiff.directory-damaged`; a file whose page 0 is refused opens at no page.
- **Pixels:** integers of 1 to 8 bits arrive as 8-bit formats and of 9 to 16 bits as 16-bit ones, scaled to the full
  range; 17 to 32 bits as `Float32` in 0 to 1; floats of 16 bits as `Float16`, of 24 and 32 as `Float32`. Palettes
  arrive as `Rgb8`, CMYK as stored, CIELab and ICCLab in the Lab encodings `ColorTransform` reads, with RGB of the same
  depth offered beside them, converted from D50 Lab to sRGB, so `DecodeToBuffer` and the thumbnails take Lab too.
  ExtraSamples 1 is premultiplied alpha and 2 straight; any other extra sample, and any on CMYK or Lab, is dropped
  without a warning.
- **Damage:** a fax or JPEG segment recovers as libtiff's does, with the warning `tiff.fax-damaged` or
  `tiff.jpeg-damaged`; a None, PackBits, LZW or Deflate segment that ends early or does not decompress fails the decode
  with `MalformedFileException`, the rows before it delivered.
- **Refused** with `UnsupportedFormatException`, which names the tag and value: old-style JPEG (compression 6), CCITT
  RLE with word alignment (32771), ThunderScan, NeXT, PixarLog, SGILog, JBIG, JPEG 2000, LZMA, Zstandard, WebP, LERC and
  JPEG XL compression; the transparency mask (4), LogL, LogLuv, ITULab, CFA and LinearRaw photometrics; samples of more
  than 32 bits, complex samples, floats of other than 16, 24 or 32 bits and a BitsPerSample that differs per channel;
  CMYK of floats or above 16 bits and ink sets other than CMYK; palette indices above 16 bits or not unsigned; Lab of
  other than 8 or 16 bits; YCbCr of other than 8 bits (or 12 in chunky JPEG), and planar and subsampled; and a predictor
  that does not fit its samples (2 on other than 8, 16 or 32 bits, 3 on integers). Camera raw files belong to raw
  decoding (`RawDecoder`): through the registry a CR2, ARW or PEF is refused and a NEF or DNG gives its first directory's
  small picture.
- **Metadata:** ICC, XMP and IPTC, and an EXIF block built from IFD0 and its Exif, GPS and Interop directories, without
  the maker note; `MetadataReader` reads the full set.
- **Encoding:** classic little-endian TIFF, one page in strips of about 256 KiB, from `Gray8`, `Gray16`, `GrayAlpha8`,
  `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8` and `Bgra16` (alpha written straight, BGR as RGB).
  `TiffEncoderOptions.Compression` is LZW by default, or Deflate, PackBits or none; LZW and Deflate take predictor 2.
  ICC, XMP, IPTC and EXIF are written, orientation goes to its own tag, and the resolution comes from the EXIF block,
  else 96 dpi, so a decode and encode of a file with no metadata but its resolution loses it. A file past 4 GiB is
  refused with `ArgumentException` before anything is written.
- **Untrusted input:** the directories (at most `MaxFrames`, 4,096 entries each, `MaxMetadataBytes` of parsed entries
  in all), each page's size, its segment table and the bytes it decompresses (a running total of the call, against
  `MaxDecompressedBytes`, which a JPEG segment's coefficient store and a JPEG tile's decoded samples share while they
  are held) and the bytes read (against `MaxInputBytes`) are checked before they allocate or run, and a JPEG strip or
  tile holds at most the larger of `MaxPixels` and 1,048,576 pixels. Failures are `MalformedFileException`,
  `UnsupportedFormatException` and `LimitExceededException`.
- **Cancellation:** the token is checked per directory, per band of rows, per tile and per fax line.
- **On Windows** the portable codec decodes and encodes TIFF too; a host that wants WIC adds `WicTiffCodec` above
  `CodecPriority.Default`, which then reads every TIFF WIC reads.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using IByteSource source = ByteSource.FromMemory(tiff);
ImageInfo info = registry.Identify(source);
using var sink = new BufferSink();
registry.Decode(source, new DecodeRequest { Frame = (info.FrameCount ?? 1) - 1 }, sink);
using PixelBuffer lastPage = sink.TakeBuffer();

using var output = new MemoryStream();
var deflate = new TiffEncoderOptions { Compression = TiffCompression.Zip };
registry.Encode("tiff", [new EncodeFrame(lastPage)], output, deflate);
```

## JBIG2

`Jbig2Codec` (in the default registry) decodes the bilevel images of ITU-T T.88 from `.jb2` files, sequential and random
access. It reads generic regions with every template, typical prediction and MMR; refinements; symbol dictionaries and
text regions; pattern dictionaries and halftones; in arithmetic and in Huffman coding, with the standard and with custom
tables; and striped pages, pages of unknown height and every combination operator. Its pixels equal the files' source
bitmaps and PDFium's on the conformance corpora (`conformance/jbig2`, and `conformance/jbig2-full` in the nightly
corpus), but for refined symbol instances in Huffman-coded text regions: PDFium misplaces some of them, and T.88,
poppler and the source bitmaps are followed. It does not encode.

- **Pages:** each page is a frame with its own size. `Identify` counts them and describes page 0; `Decode` delivers
  `DecodeRequest.Frame` and `DecodeFrames` every page in order.
- **Pixels:** `Gray8`, 0 for black and 255 for white, with `BitsPerSample` 1. The resolution a page states is not
  reported.
- **Damage:** a page is decoded whole before its header reaches the sink, so a damaged one fails with
  `MalformedFileException` and delivers nothing. A file whose segments do not fit it opens at no page. What encoders are
  known to write wrongly is read: a missing end of page or end of file, a page count of 0, wrong retention flags, and a
  few bytes after the last segment.
- **A region's operator** is the one its own header names, also where the page says that every region uses the page's
  (T.88 8.2).
- **Refused** with `UnsupportedFormatException`: the colour extension and the twelve-pixel template of T.88's amendments,
  reserved segment types, and an unknown extension marked necessary.
- **Untrusted input:** the whole file is read into memory on every call, `Identify` included, and one longer than
  `MaxInputBytes` is refused: lower that limit for a source you do not trust, and read several pages with one
  `DecodeFrames`. The page, every region, symbol, pattern and gray plane is checked against the image limits before it is
  allocated.
- **`MaxDecompressedBytes`** counts work here: opening the file and decoding a page may cost as many units as it has
  bytes. A pixel decoded costs one, up to four where its coding is slow, a row of a symbol, pattern or region drawn
  sixteen and the bytes it covers, and what is kept in memory at least eight a byte, so a page holds no more than an
  eighth of the limit, and data that declares work without end stops there. The pages of one `DecodeFrames` may cost
  eight times the limit together, which at the default is some 230 A4 pages of 600 dpi, each coded as one region. A file
  of a few kilobytes can cost all of it, which takes one core more than a minute: lower the limit, or cancel, for a
  source you do not trust. Dictionaries that several pages share are decoded once: they count to each page that uses
  them and once to the call.
- **Cancellation:** the token is checked per segment, row, height class, symbol, instance and band delivered.
- **PDF:** the streams of the `JBIG2Decode` filter have no file header, so the registry does not know them; the engine
  reads them through an internal entry until its PDF module needs a public one. Every segment of an image's stream
  counts to its one page, whatever page it names, as in PDFium, jbig2dec and poppler.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using IByteSource source = ByteSource.FromMemory(jbig2);
int pages = registry.Identify(source).FrameCount ?? 1;
using PixelBuffer lastPage = registry.DecodeToBuffer(source, pages - 1);
```

## Camera raw

`RawDecoder` (`Darkraise.Imaging.Formats.Raw`) decodes DNG 1.0 to 1.7.1.0 and the camera makers' own formats (next
section) without a native library. It is the engine's raw decoder unless a host sets `EngineOptions.RawDecoder` to its own `IRawDecoder`, and it is not an `IImageCodec`: a raw file is
no picture until the develop pipeline (`Darkraise.Imaging.Develop`) has made one. The stored samples, the linear samples
and the interpolated pictures equal those of Adobe's `dng_validate` 1.7.1 and LibRaw 0.22.1 on the conformance corpora
within their tolerances (`conformance/raw-dng`, and the camera files of `conformance/raw-dng-full` in the nightly corpus).

- **Reads, of DNG:** strips and tiles, interleaved or not, of Bayer, X-Trans and other red, green and blue patterns up to 8x8, and
  LinearRaw of one or three channels; integers of 8 to 32 bits and floats of 16, 24 and 32; the compressions None, lossless
  JPEG, Deflate with its predictors, lossy JPEG (34892, and 8 or 12 bits under compression 7) and JPEG XL.
- **Gives:** `Bgra16` rows in the camera's own colours, black at 0 and white at 65535, cropped to the part to show, with the
  orientation in the `ImageHeader`; and `RawCameraColor`, the matrix and gains in LibRaw's convention, which the develop
  pipeline applies. Deep integers are held as 32-bit floats, 24 bits of each, until the levels are applied; what an HDR DNG
  holds above its white level is lost, because the pipeline takes 16 bits.
- **Corrections:** the linearisation table, black and white levels and the opcodes 1 to 14 of all three lists. An unknown
  opcode is skipped when the file calls it optional and refuses the file otherwise. The opcodes 4 and 5 look for bad pixels'
  green neighbours in the file's own colour pattern, not in the Bayer phase they state.
- **Interpolation:** Bayer by AHD, X-Trans in three passes, both ported from dcraw 9.28; other patterns are bilinear.
- **Not applied:** BaselineExposure, ForwardMatrix, the hue and saturation maps, ProfileGainTableMap, and interpolation between
  the two calibrated illuminants (the one nearest D65 is used). DefaultScale and MaskedAreas are ignored.
- **Refused** with `RawDecodeException`: sensors of four colours or of others than red, green and blue, LinearRaw of another
  number of channels, planar samples, CFALayout other than 1, an OpcodeList1 on floats or on integers over 16 bits, a
  DNGBackwardVersion above 1.7.1, and the makers' forms named below. A damaged file fails with the same exception, whose
  inner one is the `MalformedFileException` or `UnsupportedFormatException`. What the caller's sink throws arrives as it is.
  `OpenRawAsync` refuses a camera's own TIFF of a maker without a reader (Mamiya's MEF) from its header, with
  `CodecUnavailableException`.
- **Previews:** `DecodePreview` draws a stored preview (JPEG, JPEG XL or 8-bit RGB), unscaled: the smallest that fills the
  size asked for in one direction, else the largest; one that is damaged or passes a limit gives way to the next, up to four
  decodes that fail. It returns false when the file has none. The raw file's orientation counts, not one in the preview's own
  EXIF. One that PreviewColorSpace puts in Adobe RGB or ProPhoto RGB has that profile in its `ImageHeader`, unless its stream
  holds its own; without a profile a colour preview is to be taken as sRGB and a grey one as gamma 2.2.
- **Untrusted input:** the size, the segments, the opcodes (1,024 a list) and the directories (64, of 4,096 entries) are
  checked before they allocate. Everything held at a time counts against `MaxDecompressedBytes`: the stored samples, for a
  picture with an OpcodeList3 the interpolated one too (a second copy for its warps), and at least one thread's working
  memory; the decode takes fewer threads before it refuses. A list of corrections may touch 16 times `MaxPixels` samples, the
  tiles together hold at most four times the picture's pixels or 1,048,576, and a stream may hold twice its tile's samples.
  `MaxInputBytes` counts the bytes of the segments a call reads, or of the previews it decodes, a byte again each time it is
  read, so a longer file may still decode; a server that bounds uploads checks the length itself. `MaxWidth`, `MaxHeight` and
  `MaxPixels` hold for the stored picture with its hidden borders, which may be larger than the size the header reports.
- **Threads and time:** at most eight, with the same pixels whatever their number, and calls to the sink in order and one at
  a time. The token is checked per row, segment, tile and directory. A 24-megapixel Bayer file of at most 16-bit integers
  asks for at most 90 MB, one of floats or of deeper integers for 130 MB, and an X-Trans one for 200 MB; the benchmark row is
  `raw.dng-ahd`.

```csharp
var decoder = new RawDecoder();
using IByteSource source = ByteSource.FromMemory(dng);
using var pixels = new BufferSink();
RawCameraColor color = decoder.DecodeCameraSpace(source, DecodeLimits.Default, pixels);
using PixelBuffer linear = pixels.TakeBuffer();

using var stored = new BufferSink();
bool hasPreview = decoder.DecodePreview(source, DecodeLimits.Default, new SizeI(512, 512), stored);
```

### The makers' formats

A file is known by its content, so a wrong extension does not matter to `RawDecoder` and `OpenRawAsync`. `OpenAsync` and the
asset catalogue take a file for a raw by its signature, or, in a TIFF, by the samples of a colour filter array in its first
directory or one directly under it; a TIFF-based raw without either (Samsung's, Leaf's, the DSLR-A100's, some of Kodak's, a
PEF of a monochrome sensor) needs a raw file's extension there. The stored samples equal LibRaw 0.22.1's bit for bit
(those of a GPR, GoPro's own decoder's) on every file in the table and on the cuts of `conformance/raw-vendor-<part>`, which
hold one more form or another; black, white, gains and matrix equal LibRaw's too, but where the file itself states a better
number (`tests/assets/verification/conformance/README.md` lists those).

| Format | Read | Tested on files of |
|---|---|---|
| Canon CR2, EOS-1D `.TIF` | lossless JPEG with slices, sRAW and mRAW | EOS-1D, 5D Mark II, 5DS, 7D, 40D |
| Canon CR3 | CRX lossless and C-RAW | EOS R6, 250D, R5, R5 Mark II, PowerShot SX70 HS |
| Canon CRW | CIFF | EOS D30, 10D |
| Nikon NEF, NRW | lossless, lossy types 1 and 2 (both markers), 12 and 14 bits packed or in words, small NEF | D1H, D1X, D100, D3, D4S, D6, D780, Z 6, 1 V1, 1 J5, Coolpix P1000, P330, P7700, A1000 |
| Sony ARW, SR2 (Hasselblad's Lunar, HV, Lusso and Stellars too) | ARW 1 and 2, words, lossless tiles of the full size, the encrypted directory of SR2 | DSLR-A100, A200, A700, ILCE-7S, 7SM3, 1M2, DSC-R1 |
| Fujifilm RAF | packed and in words, compressed lossless and lossy, Bayer, X-Trans and SuperCCD | FinePix S5000, S2Pro, S3Pro, S7000, SL1000, X-Pro1, X-T10, X-T3, X-T50, X-S20, GFX 50S, 50S II, 100 II |
| Olympus, OM System ORF | packed, in words, compressed at 12 and 14 bits | E-10, C5060WZ, E-PM2, OM-1, OM-3 |
| Panasonic RW2 and RAW, Leica RWL | packed, encodings 2 to 8 | DMC-FZ8, GF1, LX7, DC-GH5S, S5, S5M2, GH6, V-Lux 4 |
| Pentax PEF | words, packed, Huffman, a monochrome sensor | *ist D, K10D, K-1 Mark II, K-3 Mark III Monochrome |
| Samsung SRW | packed, compressions 32770, 32772 and 32773 | NX10, NX300, NX mini, NX500 |
| GoPro GPR | VC-5 of 12 and 14 bits | HERO7 Black, HERO11 Black |
| Phase One IIQ and `.TIF` | plain words, IIQ L, S, Sv2 and 16 bits, with the sensor's corrections | P65+, IQ180, IQ3 100MP, H 25, P25 |
| Hasselblad 3FR, FFF | lossless and in words | H3D, X1D, H4D-40 |
| Minolta MRW, Epson ERF | packed and in words | DYNAX 5D, DiMAGE 5; R-D1 |
| Kodak KDC, DCR, DCS `.TIF` | compression 65000 of a mosaic, DC120, packed, lossless JPEG | DCS760C, DC120, P880, Z981, DCS520C |
| Leaf MOS | lossless JPEG and words | Aptus 22 |
| Sigma X3F | Huffman, TRUE, Merrill and Quattro | SD14, DP1, DP2 Merrill, sd Quattro |

- **Refused** with a message that names the form: Nikon's High Efficiency (HE and HE*), Sony's lossless sizes M and S
  (YCbCr), its lossy compression of 2025 and the DSC-V3's files, sensors of four colours (PowerShot 600, A5, A50, Pro70,
  Pro90 IS and G1, DSC-F828) or of cyan, magenta and yellow (Kodak DCS620X and DCS720X), Fujifilm DBP, Kodak's
  compression 262 and its 65000 of RGB or YCbCr samples, a DC120 file in JPEG, several shots in one Hasselblad or Leaf
  file, Leaf's multi-shot backs CatchLight, DCB2 and Cantare, and a finished TIFF that only keeps a camera's name.
  Scanners' TIFFs, telephones' raws and cinema raws are not recognised.
- **One picture a file:** the first frame of a dual pixel, multi-shot or S3 Pro file. The second, less sensitive frame of a
  SuperCCD SR is ignored.
- **No preview:** `DecodePreview` returns false for a GPR, a Kodak DCS760C and Panasonic's old `.RAW` files. A Minolta's
  preview, whose first byte the camera overwrites, is read.
- **Pixels are given as they are stored:** those of the D1X and the DC120 are not square, so their pictures look stretched
  until a host scales them. A SuperCCD, whose pixels lie at 45 degrees, is interpolated in a turned picture of about twice its
  samples and then turned upright, which takes that much more memory and gives more pixels than the sensor has.
- **Exposure:** a Sigma file above the base speed is as dark as the sensor recorded it, because the exposure its settings
  state is not applied.
- **Matrices** come from the tables of dcraw 9.28 and LibRaw 0.22.1, else from the file where it has one, as Hasselblad's,
  Sigma's and GoPro's do. A camera with neither gets a unit matrix, so its colours are the sensor's own. A sensor without
  filters has a unit matrix and no gains. The matrix of some bodies (Phase One's IQ150, IQ250, IQ3 50MP and 100MP, Leaf's
  Credo 50, Kodak's AZ901, and the backs that no table lists) counts from balanced samples; the as-shot gains stand there for the daylight ones, so that the as-shot reading is near
  6500 K whatever the light was.
- **Names:** a maker has one short name in `RawCameraColor.Make` (Nikon, not NIKON CORPORATION); OM Digital Solutions
  keeps its own.
- **Licence:** the files in `Formats/Raw/LibRaw` are ported from LibRaw under CDDL-1.0 (`THIRD-PARTY-NOTICES.md`). Without that
  folder the build works and refuses CR3, compressed RAF, Panasonic encodings 5 to 8, 14-bit ORF, small NEF and IIQ Sv2.
- **Memory** with eight threads: a 24-megapixel file of a Bayer sensor asks for at most 100 MB, a compressed RAF or CR3
  of one for at most 40 MB more. An X-Trans file of 24 to 26 megapixels, compressed or not, asks for up to 200 MB and
  one of 40 for 250 MB, because each of four threads holds 30 to 41 MB for its interpolation. A SuperCCD asks for about
  95 MB for 3 megapixels and 175 MB for 6. The benchmark rows are `raw.cr3`, `raw.raf` and `raw.nef`.

## JPEG 2000

`Jpeg2000Codec` (in the default registry) decodes and encodes JPEG 2000 Part 1, as a JP2 file or a bare codestream, and
decodes high throughput JPEG 2000 (HTJ2K, Part 15). It is a port of OpenJPEG 2.5.4: its samples equal OpenJPEG's on the
conformance corpora (`conformance/jpeg2000`, and the ITU-T T.803 codestreams of `conformance/jpeg2000-t803` in the
nightly corpus), and with the same parameters its codestreams are `opj_compress`'s byte for byte
(`conformance/jpeg2000-encode`). Where OpenJPEG departs from the standard, the codec follows the standard.

- **Pixels:** samples of 1 to 8 bits arrive as 8-bit formats and of 9 to 31 bits as 16-bit ones, scaled to the full
  range. A picture is gray, RGB, CMYK or CIELab. Gray and RGB have straight or premultiplied alpha as the file says; that
  of a CMYK or Lab picture is dropped. YCbCr becomes RGB, a palette is applied, coarser components are repeated.
  A Lab picture is `new PixelFormat(ColorModel.Lab, SampleType.UInt16)`, in the encoding `ColorTransform` reads, and is
  offered to an `IFormatChoosingSink` as `Rgb16` and `Rgb8` in sRGB too, which `DecodeToBuffer`, the previews and the
  engine take.
  Colours come from the JP2 boxes; in a bare codestream one or two components are gray, three RGB, or YCbCr when the
  second is coarser than the first. A profile is reported and not applied.
- **Sizes:** `DecodeRequest.TargetSize` gives the smallest of the halved pictures the file stores that still reaches the
  size, and leaves the finer resolutions undecoded. A `Region` decodes only the tiles and code-blocks it needs.
- **Damage:** a cut or damaged file gives what could be decoded, with a warning: `jpeg2000.truncated` (the file ends
  before its last packet), `jpeg2000.damaged` (a part contradicts itself and is left out), `jpeg2000.precision-reduced`
  (a code-block has more bit-planes than the 30 a decoder takes) or `jpeg2000.profile-ignored` (the ICC profile does not
  describe the picture's colours). Samples nothing is known of are zero. A file whose main header or JP2 structure
  cannot be read, or without one tile-part, is refused with `MalformedFileException`.
- **Refused** with `UnsupportedFormatException`: the transforms of Part 2, pictures that mix both kinds of code-block,
  samples of more than 31 bits, YCbCr components of unequal depth or of more than 16 bits, and the other kinds of file of
  the family (Motion JPEG 2000, JPM, a JPX without a plain picture).
- **Metadata:** ICC, EXIF and XMP of a JP2 file, the latter two in the `uuid` boxes other software writes; the orientation
  comes from EXIF. A bare codestream has none.
- **Encoding:** one frame of `Gray8`, `Gray16`, `GrayAlpha8`, `GrayAlpha16`, `Rgb8`, `Rgb16`, `Rgba8`, `Rgba16`, `Bgra8`
  or `Bgra16`. `Jpeg2000EncoderOptions` writes a lossless JP2 of one tile by default; `CompressionRatios` or
  `PeakSignalToNoise` give one lossy quality layer each, and `Container`, `TileSize`, `Levels`, `Progression` and
  `Reversible` the rest. A ratio is the picture's: the profile, EXIF and XMP are written on top of it. HTJ2K is not written. A JP2 carries ICC, EXIF, XMP and the orientation, IPTC is left out; a
  profile that does not describe the frame's colours is refused, and a bare codestream refuses alpha, metadata and an
  orientation rather than lose them (`ArgumentException`). A JP2 is held in memory until it is complete, because its box states
  its length first; a bare codestream is written tile by tile.
- **Untrusted input:** the size, the tiles, the metadata, the boxes and everything a decode holds are checked against
  `DecodeLimits` before they allocate. Beyond those, a file is refused with `LimitExceededException` when all its
  tiles, components and resolutions together pass a sixteenth of `MaxPixels` (at least 65,536), or its components
  together 32 times `MaxPixels` samples. A file within all of them can still be slow: one of some 50 KB takes about
  14 seconds under `DecodeLimits.Default`, and `MaxPixels` scales that. Give an untrusted decode a cancellation token with
  a deadline.
- **Memory:** an untiled picture holds each component whole as 32-bit samples, a tiled one a row of tiles; a serving
  host sees that in the decoder's share of its budget.
- **Cancellation:** the token is checked per marker, tile, code-block and 256 packets, and within the wavelet and the
  bands of rows.
- **Serving:** alpha is flattened over `ServeOutput.Background` when the output's options ask for a bare codestream, and a
  `Profile` or `Metadata` there is refused before the source is read.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using var output = new MemoryStream();
var tenToOne = new Jpeg2000EncoderOptions { CompressionRatios = [40, 10] };
registry.Encode("jpeg2000", [new EncodeFrame(picture)], output, tenToOne);

using IByteSource source = ByteSource.FromMemory(output.ToArray());
using var sink = new BufferSink();
registry.Decode(source, new DecodeRequest { TargetSize = new SizeI(100, 75) }, sink);
using PixelBuffer thumbnail = sink.TakeBuffer();
```

## Performance floor

Every SIMD kernel of the engine and of the codec primitives (bit coding, DCTs, colour and pixel conversion,
compositing, the develop rows, the spatial, detail, coarse and packing kernels) has scalar, 128-bit and 256-bit paths,
which agree bit for bit, except for the payload of a NaN when the inputs mix NaN patterns or infinities
(2026-11-29). The default path is the widest one `SimdSupport.Detected` reports. A NativeAOT
consumer gets the 128-bit paths by default on x64 and arm64, since NativeAOT compiles for the SDK's default instruction
set; on x64 it reaches the 256-bit paths with `-p:IlcInstructionSet=x86-64-v3`, as darkfoto does. A JIT-compiled app
picks the widest path the CPU supports at run time. `tests/Darkraise.AotTests` checks every path on each platform.
