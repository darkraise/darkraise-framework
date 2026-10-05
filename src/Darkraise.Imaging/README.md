# Darkraise.Imaging

The tiled, layered image engine that darkfoto was built on, moving into the framework in phases
(spec `docs/superpowers/specs/2026-10-05-imaging-engine-design.md`). It references only .NET and
calls only Windows system libraries (WIC, DirectWrite, ole32, shlwapi, kernel32); raw and WebP
decoding reach it through `IRawDecoder` and `IImageCodecPlugin`, supplied by the host.

## Namespaces so far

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

darkfoto's design documents remain its design record: `docs/design/` in the darkfoto repository.

## Performance floor

Several kernels have 256-bit and scalar paths only. darkfoto publishes with
`<IlcInstructionSet>x86-64-v3</IlcInstructionSet>`; an AOT consumer without that floor gets the
scalar paths, which are correct but slower.
