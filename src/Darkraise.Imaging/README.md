# Darkraise.Imaging

The tiled, layered image engine darkfoto is built on, moved into the framework
(spec `docs/superpowers/specs/2026-10-05-imaging-engine-design.md`). It references only .NET and
calls only Windows system libraries (WIC, DirectWrite, ole32, shlwapi, kernel32); raw and WebP
decoding reach it through `IRawDecoder` and `IImageCodecPlugin`, supplied by the host.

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
| `Darkraise.Imaging.Formats` | `Darkfoto.Engine.Formats` | `.dfp`, PSD, WIC codecs, DCP, export, `IRawDecoder`, `IImageCodecPlugin` |
| `Darkraise.Imaging.Ops` | `Darkfoto.Engine.Ops` | painting, healing, inpainting |
| `Darkraise.Imaging.Selections` | `Darkfoto.Engine.Selections` | selections and their commands |
| `Darkraise.Imaging.Text` | `Darkfoto.Engine.Text` | text layers (DirectWrite) |
| `Darkraise.Imaging.Vector` | `Darkfoto.Engine.Vector` | shapes and their rasterizer |
| `Darkraise.Imaging.Transforms` | `Darkfoto.Engine.Transforms` | free transform, crop, rotate, resize |
| `Darkraise.Imaging.Viewports` | `Darkfoto.Engine.Viewports` | render director and viewport rendering |
| `Darkraise.Imaging.Recovery` | `Darkfoto.Engine.Recovery` | autosave, crash recovery, storage hygiene |
| `Darkraise.Imaging.Interop` | `Darkfoto.Engine.Interop` | DirectWrite interop |

Strings the engine writes still carry darkfoto's name, so existing users' files and folders are found:
the recovery root (`%LOCALAPPDATA%\darkfoto\recovery`, `DARKFOTO_RECOVERY_ROOT`), the export presets
file (`%APPDATA%\darkfoto\export-presets.json`), scratch files (`darkfoto-scratch-*`), worker thread names,
the `DARKFOTO_*` verification hooks and the `.dfp` mime type.
Making them host-supplied is step 2 of the programme.

darkfoto's design documents remain its design record: `docs/design/` in the darkfoto repository.

## Performance floor

Several kernels have 256-bit and scalar paths only. darkfoto publishes with
`<IlcInstructionSet>x86-64-v3</IlcInstructionSet>`; an AOT consumer without that floor gets the
scalar paths, which are correct but slower.
