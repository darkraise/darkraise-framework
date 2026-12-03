# Darkraise.Imaging

The tiled, layered image engine darkfoto is built on, moved into the framework
(spec `docs/superpowers/specs/2026-10-05-imaging-engine-design.md`). It references only .NET and
has no native import and runs on every OS. Every flat image format is an `IImageCodec` in a `CodecRegistry` (below):
PNG, BMP, GIF and JPEG are portable codecs; TIFF comes from the WIC codecs in `Darkraise.Win32UI.Imaging`,
and text from its DirectWrite backend. Raw decoding reaches the engine through `IRawDecoder` and WebP through a codec,
both supplied by the host.

## Namespaces

| Namespace | Was | Holds |
|---|---|---|
| `Darkraise.Imaging` | `Darkfoto.Engine` | `ImagingException` (was `DarkfotoEngineException`) and the other engine exceptions, `FileFormatException` and its subclasses, `ImportWarning` |
| `Darkraise.Imaging.Primitives` | `Darkfoto.Engine.Primitives` | sizes, rectangles, points, matrices, tile formats |
| `Darkraise.Imaging.Memory` | `Darkfoto.Engine.Memory` | the memory budget and the scratch file |
| `Darkraise.Imaging.Diagnostics` | `Darkfoto.Engine.Diagnostics` | engine counters and verification hooks |
| `Darkraise.Imaging.Tiles` | `Darkfoto.Engine.Tiles` | tiles, tile surfaces, the tile store and pool, masks |
| `Darkraise.Imaging.Color` | `Darkfoto.Engine.Color` | profiles, the managed ICC reader, transforms, tone curves, white balance |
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
| `Darkraise.Imaging.Formats` | `Darkfoto.Engine.Formats` | `.dfp`, PSD, `DocumentFormats`, DCP, export, `IRawDecoder` |
| `Darkraise.IO` | new | `IByteSource` and `ByteSource`: thread-safe reads at any offset over memory, files and streams |
| `Darkraise.Imaging.Pixels` | new | `PixelFormat`, `PixelBuffer`, `PixelConverter` |
| `Darkraise.Imaging.Codecs` (and `.Png`, `.Bmp`, `.Gif`, `.Jpeg`, `.Dct`) | new | `IImageCodec`, the pixel sinks, `CodecRegistry`, `DecodeLimits`; the PNG, BMP, GIF and JPEG codecs and the JPEG DCTs |
| `Darkraise.Imaging.Ops` | `Darkfoto.Engine.Ops` | painting, healing, inpainting |
| `Darkraise.Imaging.Selections` | `Darkfoto.Engine.Selections` | selections and their commands |
| `Darkraise.Imaging.Text` | `Darkfoto.Engine.Text` | text layers and the text backend seam |
| `Darkraise.Imaging.Vector` | `Darkfoto.Engine.Vector` | shapes and their rasterizer |
| `Darkraise.Imaging.Transforms` | `Darkfoto.Engine.Transforms` | free transform, crop, rotate, resize |
| `Darkraise.Imaging.Viewports` | `Darkfoto.Engine.Viewports` | render director and viewport rendering |
| `Darkraise.Imaging.Recovery` | `Darkfoto.Engine.Recovery` | autosave, crash recovery, storage hygiene |
| `Darkraise.Win32UI.Imaging` | `Darkfoto.Engine.Interop` and the Windows backends | the WIC JPEG, TIFF and GIF codecs (`AddWindowsCodecs`), DirectWrite text and interop (in `Darkraise.Win32UI`) |

Every string the engine writes that names an application derives from one application name (editor spec
D-ED6, D-ED10): the recovery root (`%LOCALAPPDATA%\<name>\recovery`, overridable by `<NAME>_RECOVERY_ROOT`),
the export presets file (`%APPDATA%\<name>\export-presets.json`), scratch files (`<name>-scratch-*`), worker
thread names, and the `<NAME>_MARKS`, `<NAME>_CRASHPOINT` and `<NAME>_FAULT` verification variables. A host
calls `ImagingProcess.Configure(name)` once at start-up, before anything can mark or build an engine;
`EngineOptions.ApplicationName` overrides it for one engine's recovery root, scratch files and worker thread names (the export presets file and the verification variables follow the process name); with neither, the name is `darkraise-imaging`.
darkfoto configures `darkfoto`, so its users' files stay where they were. The `.dfp` mime type,
`application/x-darkfoto`, is format and does not change.

darkfoto's design documents remain its design record: `docs/design/` in the darkfoto repository.

## Codecs

`Darkraise.IO`, `Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` form a portable module that depends on
nothing else in the engine. A `CodecRegistry` finds the codec for some bytes by their content (an extension is only
a hint, asked after every signature missed), enforces `DecodeLimits`, and wraps any unexpected failure inside a codec
as `CodecFaultException`. `CreateDefault()` holds PNG, BMP, GIF and JPEG; `ToBuilder()` adds more, with a priority.
The engine decodes, places and exports through `EngineOptions.Codecs` (null: `CreateDefault()`), and
`UseWindowsImaging()` adds the WIC codecs to it at `CodecPriority.SystemFallback`, so a portable codec for the same
format wins. Layered formats (`.dfp`, layered PSD) are not codecs: they stay with the document model,
listed by `DocumentFormats.All`.

```csharp
CodecRegistry registry = CodecRegistry.CreateDefault();
using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(bytes), target: PixelFormat.Rgba8);

using var stream = new MemoryStream();
registry.Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());

using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(stream.ToArray()), target: PixelFormat.Rgba8);
```

A decode can also stream rows into an `IPixelSink` (`registry.Decode`), or decode one rectangle (`DecodeRegion`).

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
  libjpeg-turbo decodes it; going over any of these fails with `ImageLimitExceededException`. Hierarchical frames,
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
  refused with `ImageLimitExceededException`, never a fallback.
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

## Performance floor

Every SIMD kernel of the engine and of the codec primitives (bit coding, DCTs, colour and pixel conversion,
compositing, the develop rows, the spatial, detail, coarse and packing kernels) has scalar, 128-bit and 256-bit paths,
which agree bit for bit, except for the payload of a NaN when the inputs mix NaN patterns or infinities
(2026-11-29). The default path is the widest one `SimdSupport.Detected` reports. A NativeAOT
consumer gets the 128-bit paths by default on x64 and arm64, since NativeAOT compiles for the SDK's default instruction
set; on x64 it reaches the 256-bit paths with `-p:IlcInstructionSet=x86-64-v3`, as darkfoto does. A JIT-compiled app
picks the widest path the CPU supports at run time. `tests/Darkraise.AotTests` checks every path on each platform.
