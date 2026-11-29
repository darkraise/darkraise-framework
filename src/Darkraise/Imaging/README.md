# Darkraise.Imaging

The tiled, layered image engine darkfoto is built on, moved into the framework
(spec `docs/superpowers/specs/2026-10-05-imaging-engine-design.md`). It references only .NET and
has no native import and runs on every OS. Every flat image format is an `IImageCodec` in a `CodecRegistry` (below):
PNG, BMP and GIF are portable codecs; JPEG and TIFF, and GIF decoding, come from the WIC codecs in `Darkraise.Win32UI.Imaging`,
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
| `Darkraise.Imaging.Codecs` (and `.Png`, `.Bmp`, `.Gif`) | new | `IImageCodec`, the pixel sinks, `CodecRegistry`, `DecodeLimits`; the PNG, BMP and GIF codecs |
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
as `CodecFaultException`. `CreateDefault()` holds PNG, BMP and GIF; `ToBuilder()` adds more, with a priority.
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

## Performance floor

Every SIMD kernel of the engine and of the codec primitives (bit coding, DCTs, colour and pixel conversion,
compositing, the develop rows, the spatial, detail, coarse and packing kernels) has scalar, 128-bit and 256-bit paths,
which agree bit for bit, except for the payload of a NaN when the inputs mix NaN patterns or infinities
(2026-11-29). The default path is the widest one `SimdSupport.Detected` reports. A NativeAOT
consumer gets the 128-bit paths by default on x64 and arm64, since NativeAOT compiles for the SDK's default instruction
set; on x64 it reaches the 256-bit paths with `-p:IlcInstructionSet=x86-64-v3`, as darkfoto does. A JIT-compiled app
picks the widest path the CPU supports at run time. `tests/Darkraise.AotTests` checks every path on each platform.
