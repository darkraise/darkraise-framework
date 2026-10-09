# Cross-platform spec 4 — portable Imaging, merged into core

**Written 2026-10-09**, from a read of darkraise-framework at `2ff000ac` (`master`), darkfoto at `bba09161` (`main`)
and darkraise-modder's `DarkraiseModder.csproj`. Designed in conversation with the owner, who answered every open
question and approved every section before this draft was written.

**Why.** The programme overview (`docs/superpowers/notes/2026-10-08-cross-platform-overview.md`) makes the imaging
engine portable. Spec 1 made core portable. This spec moves the portable part of `Darkraise.Imaging` into core,
moves its Windows part (WIC codecs, DirectWrite text) into `Darkraise.Win32UI`, and deletes the `Darkraise.Imaging`
project. Between them, specs 2 and 3 make core strict and move every test project to xUnit v3, which plan 4c needs.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`: this spec covers row 5 (§11).

**Words.** *The engine* is everything under `src/Darkraise.Imaging` today. *The Windows half* is the engine's WIC
codecs, its DirectWrite text and `FontCatalog`. *The portable half* is everything else. *A backend* is an
implementation of one of the three interfaces in §3. *Plans 4a, 4b, 4c* are this spec's three plans (§9).

## 1. Owner rulings this spec rests on

All from the design conversation of 2026-10-09.

1. **The engine merges into core.** The overview recommended keeping it a separate package; the owner chose the
   merge. Namespaces stay `Darkraise.Imaging.*`.
2. **The Windows half goes into `Darkraise.Win32UI`**, mirroring spec 1, not into a new `Darkraise.Imaging.Windows`.
3. **Core is cleaned to warnings-as-errors and the recommended analyzers first**, as its own spec (spec 2), so the
   engine keeps its strict build after the merge. Measured 2026-10-09: core raises about 680 warnings at
   `AnalysisLevel=latest-recommended` (about 300 nullable, the rest code analysis).
4. **One test stack.** The engine tests merge into `Darkraise.Tests`, and `Darkraise.Tests` and
   `Darkraise.Win32UI.Tests` migrate to xUnit v3 on Microsoft Testing Platform, as its own spec (spec 3).
5. **PNG is managed on every OS**, Windows included; WIC no longer handles PNG. BMP follows the same rule.
6. **Without a text backend, text layers load and save unchanged but draw transparent.** No raster fallback is
   stored, and documents with text are never refused.
7. **The seam is public and the opt-in explicit:** three public backend interfaces in core, implemented in Win32UI,
   selected with `EngineOptions.UseWindowsImaging()`.
8. **Order:** plans 4a and 4b touch only the Imaging project and may run before specs 2 and 3; plan 4c waits for both.

## 2. What is there

Figures from a read-only audit of `master` on 2026-10-09.

- `src/Darkraise.Imaging`: 336 `.cs` files, about 52,200 lines, `net10.0` with `[assembly:
  SupportedOSPlatform("windows")]`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`,
  `AllowUnsafeBlocks`. `InternalsVisibleTo`: `Darkraise.Imaging.Tests`, `Darkraise.Imaging.Testing`. Never released
  as a package (the last tag, `v1.0.1` of 2026-08-15, predates it).
- **Native code** sits in three places:
  - `Formats/Wic/` (WIC through `ole32`, `shlwapi` and generated COM interfaces): `WicFactory`, `WicDecoder`,
    `WicEncoder` (public), `WicMetadata`, `WicMetadataBlocks`, `WicColorProfile`, `WicInterop`.
  - `Interop/DWrite.cs`, `Interop/DWriteText.cs`, `Text/GlyphRasterizer.cs`, `Text/TextLayoutBuilder.cs`, and the
    DirectWrite calls inside `Text/TextParametricContent.cs`, `Text/TextEditSession.cs` and `Text/FontCatalog.cs`.
  - `Formats/AtomicFile.cs`: `kernel32` `MoveFileExW` and `GetDiskFreeSpaceExW`.
- **Direct construction that blocks a split:** `new WicFactory()` in `DocumentManager.Save.cs:43`,
  `RecoveryManager.cs:363` and `CodecRegistry.cs:341` (the HEIF probe); `new TextParametricContent(...)` in
  `LayerCompositor.cs:305,536,565` and `TransformGeometry.cs:188`; `new TextEditSession` in `Document.cs:1190`.
  `EngineRuntime.cs:128-177` holds the shared lazy `WicFactory`, `WicDecoder`, `WicEncoder` and `Clipboard`.
- **PNG** goes through WIC everywhere: `.dfp` save (`preview.png`, a required entry, `DfpWriter.cs:33,114`),
  recovery previews (`RecoveryStore.cs:118`), clipboard copy and paste (`ClipboardCodec.cs:93,119`), PNG export,
  and opening or placing a `.png`. Reading a `.dfp` needs no PNG decode.
- **Managed pieces already there:** `DibV5` (DIB encode and decode), the PSD reader (`ZLibStream`),
  `DeflateTileCodec`, `Dfp/Crc32.cs`, and a minimal PNG codec in `tests/Darkraise.Imaging.Testing/Png.cs`.
- **PNG export carries no metadata** (owner decision of 2026-08-09, `ExportService.cs:186`): it warns instead.
- **Plug-in seam:** `IImageCodecPlugin` (decode only, through `IRasterSink`) and `Raw/IRawDecoder`, registered on
  `EngineOptions.Codecs` and `EngineOptions.RawDecoder`. Plug-ins cannot replace a built-in format.
- **Error codes:** `AtomicFile.Translate`, `Recovery/SessionLock.cs` and `StorageHygiene` recognise disk-full and
  sharing violations by Windows error codes in the low 16 bits of `HResult`.
- **Public API tied to WIC:** `ExportService(WicEncoder, ColorEngine)`; `DecodedImage`, `MetadataBlocks`,
  `ChromaSubsampling`, `TiffCompression` and `PixelDepthOption` live in the `Darkraise.Imaging.Formats.Wic`
  namespace although they are portable.
- **Consumers:**
  - `Darkraise.Imaging.Editor`: `ExportServiceAdapter.cs:22`, `FontCatalogAdapter.cs:31`, and the `Formats.Wic`
    enums in the export dialog.
  - Benchmarks: four rows construct `WicFactory`/`WicEncoder`/`ExportService`.
  - darkfoto: `TabSwitchProbe.cs:141` and `DevelopScrubBench.cs:388` construct `WicEncoder`; one test uses
    `PixelDepthOption`; `ShellComposition.cs:136` creates the engine.
  - darkraise-modder: `DarkraiseModder.csproj:18` references `Darkraise.Imaging.csproj`.
- **Tests:** `tests/Darkraise.Imaging.Tests`, 322 files, xUnit v3 on Microsoft Testing Platform, run in namespace
  shards by `tools/test-imaging.sh` because the corpus shards need gigabytes each. About 26 files use WIC directly,
  about 47 indirectly (open, save, export, clipboard, recovery), about 21 use DirectWrite; about 230 are pure engine.

## 3. The backend seam (plan 4a)

Three public interfaces in core, in `Darkraise.Imaging.Formats` and `Darkraise.Imaging.Text`.

### 3.1 `IImageCodecBackend`

The system codecs: JPEG, TIFF, GIF and HEIF on Windows.

- `Formats` and `Probe(ReadOnlySpan<byte> header, string extension)`.
- `Decode(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken)` returns the EXIF orientation that was
  baked, the ICC profile, `MetadataBlocks`, the frame count, and an opaque metadata carrier (`byte[]?`) that only
  the same backend reads back. The carrier replaces today's `WicEncoder.ExtractMetadataCarrier`.
- `Encode(format, pixels, size, tileFormat, options, metadata)` returns the encoded bytes. `metadata` carries the
  policy, the stored `MetadataBlocks` and the carrier, as `ExportService` passes them today.
- Corrupt input surfaces as `MalformedFileException`, never a `COMException`. The declared size is checked against
  `DocumentLimits` before any pixel allocation, as `WicDecoder` does today.
- Every member is safe to call from any thread.
- Decode through `IRasterSink` must not add a band copy over today's direct `WicDecoder` path (register row 10
  measured one on the plug-in path). The `open.jpeg24` benchmark row holds its target.

### 3.2 `ITextBackend` and `ITextLayout`

- `ITextBackend.CreateLayout(TextContent content, double ppi)` returns an `ITextLayout`.
- `ITextLayout` (disposable) exposes ink bounds, `Rasterize(in ContentRasterRequest)` and
  `RasterizeToBuffer(...)` with today's `IParametricContent` and `IBufferParametricContent` semantics (straight
  RGBA, deterministic, byte-identical between the two), and the caret and selection hit-testing that
  `TextEditSession` performs today.
- `TextParametricContent` and `TextEditSession` stay in core and delegate to the layout. They receive the backend
  from the document's runtime; the direct constructions listed in §2 pass it through. The public
  `TextParametricContent` constructor gains an `ITextBackend?` parameter (a breaking change, §8).
- **No backend:** text content reports empty ink bounds and rasterizes fully transparent; opening a text edit
  session returns a failure the host can show. Text layer data loads, saves and round-trips unchanged.

### 3.3 `IFontCatalog`

`Resolve(family, weight, style)` and `GetFamiliesAsync(CancellationToken)`, the members of today's `FontCatalog`.
The editor's `IFontCatalogPort` adapter takes it from the runtime.

### 3.4 Wiring

- `EngineOptions` gains `SystemCodecs` (`IImageCodecBackend?`), `Text` (`ITextBackend?`) and `Fonts`
  (`IFontCatalog?`). The existing `Codecs` keeps meaning plug-ins.
- `EngineRuntime` reports `SupportsText` and the formats it can open and export.
- Open order: plug-ins, PSD, managed PNG and BMP (§4), then the system backend. Neither a plug-in nor the system
  backend can replace PNG, BMP or PSD.
- Without a system backend, opening or exporting JPEG, TIFF, GIF or HEIF returns the existing unsupported-format
  failure. The HEIF probe in `CodecRegistry` moves into the backend.
- `ExportService` is obtained from the runtime (`EngineRuntime.Export`); its constructor becomes internal.
- The portable types in `Formats.Wic` (`DecodedImage`, `MetadataBlocks`, `ChromaSubsampling`, `TiffCompression`,
  `PixelDepthOption`) move to `Darkraise.Imaging.Formats`.
- In plan 4a the Windows backends are implemented in place, inside `Darkraise.Imaging`, as
  `WindowsImageCodecs`, `DirectWriteTextBackend` and `WindowsFontCatalog`, with an `EngineOptions.UseWindowsImaging()`
  extension that returns `options with { SystemCodecs = ..., Text = ..., Fonts = ... }`. `WicFactory`, `WicEncoder`
  and `WicDecoder` become internal. Plan 4c moves all of it to Win32UI.
- Callers updated in plan 4a: the editor adapters, the benchmark rows, and darkfoto's two `WicEncoder` sites
  (through `IImageCodecBackend.Encode`) and its composition root (`UseWindowsImaging()`).

## 4. Managed codecs and portable file I/O (plan 4b)

### 4.1 PNG

One managed codec on every OS, built on `ZLibStream` and `Dfp/Crc32.cs`. `Darkraise.Imaging.Testing/Png.cs` is a
starting point, not the codec.

- **Decode:** colour types 0, 2, 3, 4 and 6; bit depths 1, 2, 4, 8 and 16; palettes; `tRNS`; Adam7 interlacing.
  An APNG yields its default image. `iCCP` becomes the ICC profile; `eXIf` and XMP `iTXt` go into `MetadataBlocks`
  best-effort, because metadata never fails an open. Output is BGRA8 or BGRA16 to match today's WIC path.
- **Hostile input:** the declared size is checked against `DocumentLimits` before allocation, inflation is capped at
  the expected byte count, chunk CRCs are verified, and every failure is a `MalformedFileException`.
- **Encode:** 8 and 16 bits per channel, RGB or RGBA, no ancillary metadata chunks (§2). Callers: PNG export,
  `.dfp` previews, recovery previews, clipboard copy. Output is deterministic.
- WIC stops handling PNG. PNG export goldens in `ExportGoldens.json` are re-recorded once in plan 4b.

### 4.2 BMP

`DibV5` gains the 14-byte BMP file header for opening `.bmp` files. Clipboard DIB handling is unchanged.

### 4.3 AtomicFile

- Rename: `File.Replace` when the destination exists, otherwise `File.Move(tmp, final, overwrite: true)`.
- Free space for `DiskFullException`: `DriveInfo`.
- Both `kernel32` imports go.
- **Guarantee:** a reader sees the old file or the new one, never a torn file; rename is atomic on every supported
  OS. **Weakened, accepted:** the no-destination branch on Windows loses `MOVEFILE_WRITE_THROUGH`, and on Unix the
  directory entry is not flushed, so a power cut right after a save can leave the previous version. .NET exposes no
  portable directory flush. The XML doc comment of `AtomicFile` says so.

### 4.4 Error classification

One internal helper classifies an `IOException` as disk-full, sharing or lock violation, or other, using the
Windows codes (`0x20`, `0x21`, `0x27`, `0x70`) on Windows and `ENOSPC`, `EWOULDBLOCK`/`EAGAIN` on Unix (.NET
implements `FileShare.None` with `flock` there). `AtomicFile.Translate`, `SessionLock` and `StorageHygiene` use it.
`VerificationHooks` fault injection fabricates the current OS's code instead of a Windows `HResult`. The exact Unix
`HResult` values are confirmed by a test on the Linux and macOS CI runners in plan 4b, not assumed.

`SessionLock` decides whether another live session holds a recovery root; its live-versus-dead tests run on the
Linux and macOS runners, not only as a cross-build.

### 4.5 Left as is

`Dcp/CameraProfileStore.cs` keeps its `%ProgramData%\Adobe\CameraRaw` lookup, which finds nothing off Windows.

## 5. The move (plan 4c)

- `src/Darkraise.Imaging/**` moves to `src/Darkraise/Imaging/**`, namespaces unchanged, except the Windows half.
- The Windows half (`Formats/Wic/`, the DirectWrite interop, `GlyphRasterizer`, `TextLayoutBuilder`, the three
  backends and `UseWindowsImaging()`) moves to `src/Darkraise.Win32UI/Imaging/`, namespace
  `Darkraise.Win32UI.Imaging`. It is not merged with Win32UI's own DirectWrite interop; that belongs to register
  row 9.
- `src/Darkraise.Imaging/` and its project are deleted from the solution.
- Core's `InternalsVisibleTo` gains `Darkraise.Imaging.Testing`. `ImagingAssemblyTests` (the friend-assembly list
  and the native-library allowlist) is rewritten for core's list or deleted where `CorePortabilityTests` covers it.
- `Darkraise.Imaging.Editor`, `Darkraise.Imaging.Testing`, `Darkraise.Imaging.Benchmarks` and its runner reference
  core and Win32UI instead of `Darkraise.Imaging`. `Darkraise.Imaging.Testing` drops its Windows platform attribute.
- `publish.yml` stops packing `Darkraise.Imaging`; the core package description and tags gain imaging.

## 6. Tests

- Portable engine tests move to `tests/Darkraise.Tests/Imaging/`; WIC and DirectWrite tests to
  `tests/Darkraise.Win32UI.Tests/Imaging/`. `tests/Darkraise.Imaging.Tests` is deleted.
- Engine tests that use text only incidentally (transforms, compositing, `.dfp` serialisation) switch to a
  deterministic fake text backend in `Darkraise.Imaging.Testing`, which draws each glyph as a filled box. Real
  DirectWrite goldens stay in the Windows suite.
- Engine tests that use JPEG fixtures only incidentally switch to PNG fixtures.
- The LFS corpus shards carry a trait and run on Windows only.
- Namespace sharding for the corpus is kept in the runner spec 3 produces.
- **Determinism across CPUs:** macOS arm64 runs the AdvSimd kernels. Every pixel golden must hold on all three
  runners; a golden that diverges by architecture is fixed in the kernel or brought to the owner, case by case.

## 7. Consumers outside this repository

### 7.1 darkfoto

On a darkfoto branch, as in spec 1: plan 4a changes the composition root to `UseWindowsImaging()`, the two
`WicEncoder` sites to `IImageCodecBackend.Encode`, and the `PixelDepthOption` namespace. Plan 4c changes project
references from `Darkraise.Imaging` to `Darkraise` and fixes the `Darkraise.Win32UI.Imaging` usings. The App suite
matches its baseline after each plan.

### 7.2 darkraise-modder

Its `DarkraiseModder.csproj` drops the `Darkraise.Imaging` reference, and wherever it creates an engine it adds
`UseWindowsImaging()`. This is a modder-repo session, merged together with the framework branch of plan 4c, and is
a register row.

## 8. Version, changelog and docs

Still 2.0.0, unreleased. The CHANGELOG's 2.0.0 entry gains a Breaking item: `Darkraise.Imaging` is part of
`Darkraise`; the Windows codecs and text are in `Darkraise.Win32UI` and are enabled with `UseWindowsImaging()`;
`ExportService` comes from `EngineRuntime.Export`; `TextParametricContent`'s constructor takes the text backend;
five types changed namespace. CLAUDE.md principle 1a, the
architecture section and the test commands are rewritten for the merged layout.

## 9. Order of work

- **Plan 4a, seams in place** (§3): may start before specs 2 and 3. Ends with darkfoto green on its branch.
- **Plan 4b, managed codecs** (§4): after 4a, may start before specs 2 and 3.
- **Plan 4c, the move** (§5, §6, §8): after specs 2 and 3 have merged, and after 4b.

Each plan merges to `master` before the next starts, per the repository's Git Workflow.

## 10. Acceptance

1. Core contains no native import; `CorePortabilityTests` passes with the engine inside core.
2. The full suite is green on Windows, Ubuntu and macOS (a `feat/**` push), corpus shards on Windows.
3. A CI test on Linux saves a `.dfp` with a PNG preview, recovers it, and round-trips it.
4. A document with a text layer loads and saves without a text backend, with its text data unchanged.
5. The `open.jpeg24` and export benchmark rows hold their targets on the reference machine.
6. darkfoto's App suite matches its baseline after plans 4a and 4c.
7. The modder builds against the merged framework.
8. `Darkraise.Imaging` no longer exists as a project, package or test project.

## 11. Register dispositions

- Row 5 (portable Imaging): assigned to this spec; done when §10 passes.
- New rows: spec 2 (core warning cleanup), spec 3 (xUnit v3 migration), and the modder adoption of plan 4c (§7.2).
- Row 9 (dedupe Win32 declarations) gains the DirectWrite interop duplicated by §5.
- Row 11 (non-Windows text backend) is what §3.2's seam enables; it stays deferred.

## 12. Out of scope

- A non-Windows text backend and managed JPEG/TIFF codecs (rows 10 and 11 of the cross-platform register).
- Metadata in PNG export (owner decision of 2026-08-09).
- Encoding on the plug-in seam (register row 45 of the imaging programme).
- Deduplicating Win32UI's and the engine's DirectWrite interop (row 9).
