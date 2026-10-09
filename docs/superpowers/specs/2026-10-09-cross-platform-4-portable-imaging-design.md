# Cross-platform spec 4 — portable Imaging, merged into core

**Written 2026-10-09**, from a read of darkraise-framework at `2ff000ac` (`master`), darkfoto at `bba09161` (`main`)
and darkraise-modder's `DarkraiseModder.csproj`. Designed in conversation with the owner, who answered every open
question and approved every section before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the three
repositories and the .NET runtime sources (`docs/superpowers/notes/2026-10-09-cross-platform-4-fable-review.md`).
It found three majors, ten minors and four nits; §13 records what changed.

**Why.** The programme overview (`docs/superpowers/notes/2026-10-08-cross-platform-overview.md`) makes the imaging
engine portable. Spec 1 made core portable. This spec moves the portable part of `Darkraise.Imaging` into core,
moves its Windows part (WIC codecs, DirectWrite text) into `Darkraise.Win32UI`, and deletes the `Darkraise.Imaging`
project. Specs 2 and 3 and the Win32UI cleanup spec make core and Win32UI strict and move every test project to
xUnit v3, which plan 4c needs.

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
8. **Order:** plans 4a and 4b touch only the Imaging project and may run before the prerequisite specs; plan 4c
   waits for specs 2 and 3 and the Win32UI cleanup spec (ruling 9).
9. **Win32UI becomes strict too** (ruling after the Fable review): a Win32UI warning cleanup to
   `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`, its own spec, lands before plan 4c, so the WIC and
   DirectWrite code keeps its strict build after the move. Win32UI's warning count is not yet measured.

## 2. What is there

Figures from a read-only audit of `master` on 2026-10-09.

- `src/Darkraise.Imaging`: 336 `.cs` files, about 52,200 lines, `net10.0` with `[assembly:
  SupportedOSPlatform("windows")]`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`,
  `AllowUnsafeBlocks`, no `GenerateDocumentationFile`. `InternalsVisibleTo`: `Darkraise.Imaging.Tests`,
  `Darkraise.Imaging.Testing`. Never tagged (the last tag, `v1.0.1` of 2026-08-15, predates it), but `publish.yml`
  packs it on every `master` push, so preview builds reached GitHub Packages.
- **Native code** sits in three places:
  - `Formats/Wic/` (WIC through `ole32`, `shlwapi` and generated COM interfaces): `WicFactory`, `WicDecoder`,
    `WicEncoder` (public), `WicMetadata`, `WicMetadataBlocks`, `WicColorProfile`, `WicInterop`.
  - `Interop/DWrite.cs`, `Interop/DWriteText.cs`, `Text/GlyphRasterizer.cs`, `Text/TextLayoutBuilder.cs`, and the
    DirectWrite calls inside `Text/TextParametricContent.cs`, `Text/TextEditSession.cs` and `Text/FontCatalog.cs`.
  - `Formats/AtomicFile.cs`: `kernel32` `MoveFileExW` and `GetDiskFreeSpaceExW`.
- **Direct construction that blocks a split:** `new WicFactory()` in `DocumentManager.Save.cs:43`,
  `RecoveryManager.cs:365` and `CodecRegistry.cs:341` (the HEIF install probe; HEIF itself is not decoded today,
  `DocumentManager.Open.cs:612`); `new TextParametricContent(...)` in
  `LayerCompositor.cs:305,536,565` and `TransformGeometry.cs:188`; `new TextEditSession` in `Document.cs:1190`.
  `EngineRuntime.cs:127-177` holds the shared lazy `WicFactory`, `WicDecoder`, `WicEncoder` and `Clipboard`.
- **PNG** goes through WIC everywhere: `.dfp` save (`preview.png`, a required entry, `DfpWriter.cs:33,114`),
  recovery previews (`RecoveryStore.cs:118`), clipboard copy and paste (`ClipboardCodec.cs:93,119`), PNG export,
  and opening or placing a `.png`. Reading a `.dfp` needs no PNG decode.
- **Orientation** is baked during WIC ingest by the internal `SurfaceIngest.WriteBandOriented`
  (`WicDecoder.cs:151-165`). The plug-in path's `TileRasterSink` cannot bake: `IRasterSink` has only
  `Begin(size, format)` and `WriteRows`, and `TileRasterSink.Complete` reports orientation 1 (`TileRasterSink.cs:91`).
  The `DocumentLimits` check on that path is the sink's (`TileRasterSink.cs:33`).
- **Managed pieces already there:** `DibV5` (DIB encode and decode), the PSD reader (`ZLibStream`),
  `DeflateTileCodec`, `Dfp/Crc32.cs`, and a minimal PNG codec in `tests/Darkraise.Imaging.Testing/Png.cs`.
- **PNG export carries no metadata** (owner decision of 2026-08-09, `Formats/Export/ExportService.cs:188`): it warns instead.
- **Plug-in seam:** `IImageCodecPlugin` (decode only, through `IRasterSink`) and `Raw/IRawDecoder`, registered on
  `EngineOptions.Codecs` and `EngineOptions.RawDecoder`. Plug-ins cannot replace a built-in format.
- **Error codes:** `AtomicFile.Translate` (`AtomicFile.cs:97,101`) and `Recovery/SessionLock.cs:110` recognise
  disk-full and sharing violations by Windows error codes in the low 16 bits of `HResult`. `StorageHygiene` already
  reads free space through `DriveInfo` (`StorageHygiene.cs:293-309`).
- **Public API tied to WIC:** `ExportService(WicEncoder, ColorEngine)`; `DecodedImage`, `MetadataBlocks`,
  `ChromaSubsampling`, `TiffCompression` and `PixelDepthOption` live in the `Darkraise.Imaging.Formats.Wic`
  namespace although they are portable.
- **Consumers:**
  - `Darkraise.Imaging.Editor`: `ExportServiceAdapter.cs:22`, `FontCatalogAdapter.cs:31`, and the `Formats.Wic`
    enums in the export dialog.
  - Benchmarks: four rows construct `WicFactory`/`WicEncoder`/`ExportService`.
  - darkfoto: `TabSwitchProbe.cs:141` and `DevelopScrubBench.cs:388` construct `WicEncoder`; one test uses
    `PixelDepthOption`. `ShellComposition.cs:136` creates the app's engine, and about 25 more sites create engines
    in tests, verification, GuiVerify and benchmarks, several through darkfoto's own `EngineOptions.WithNativeCodecs()`
    (`src/Darkfoto.Engine.Native/NativeCodecs.cs:13`).
  - darkraise-modder: `DarkraiseModder.csproj:18` references `Darkraise.Imaging.csproj`.
- **Tests:** `tests/Darkraise.Imaging.Tests`, 322 files, xUnit v3 on Microsoft Testing Platform, run in namespace
  shards by `tools/test-imaging.sh` because the corpus shards need gigabytes each. About 26 files use WIC directly,
  about 47 indirectly (open, save, export, clipboard, recovery), about 21 touch text layers (8 rasterize or edit
  text); about 230 are pure engine. `Darkraise.Imaging.Testing` (`net10.0`) uses no WIC or DirectWrite;
  `Darkraise.Imaging.Benchmarks` (`net10.0`) does, and `Darkraise.Imaging.Tests.csproj:30` references it. CI runs
  the suite without the `SystemFontDependent` trait (`ci.yml:46`, `publish.yml:93`). `.gitattributes:8` pins LFS to
  the corpus folder; the suite has module initialisers (`TestRecoveryRootInitializer`, `ParallelismCap`,
  `TempHygiene`).

## 3. The backend seam (plan 4a)

Three public interfaces in core, in `Darkraise.Imaging.Formats` and `Darkraise.Imaging.Text`.

### 3.1 `IImageCodecBackend`

The system codecs: JPEG, TIFF and GIF on Windows. The backend also answers the HEIF install probe behind
`CodecRegistry.QueryStoreCodecs`; decoding HEIF stays out of scope.

- `Formats` and `Probe(ReadOnlySpan<byte> header, string extension)`.
- `Decode(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken)` returns the EXIF orientation that was
  baked, the ICC profile, `MetadataBlocks`, the frame count, and an opaque metadata carrier (`byte[]?`) that only
  the same backend reads back. The carrier replaces today's `WicEncoder.ExtractMetadataCarrier`.
- `Encode(format, pixels, size, tileFormat, options, metadata)` returns the encoded bytes. `metadata` carries the
  policy, the stored `MetadataBlocks` and the carrier, as `ExportService` passes them today.
- Corrupt input surfaces as `MalformedFileException`, never a `COMException`.
- **Orientation through the sink.** `IRasterSink.Begin` gains an EXIF orientation parameter (default 1). The backend
  passes the source orientation and writes bands in source order; `TileRasterSink` bakes 2 to 8 with
  `SurfaceIngest.WriteBandOriented` per band and reports the baked value in `DecodedImage`. The backend never
  permutes pixels itself. Plug-ins keep passing 1.
- **Size limits are the sink's.** `Begin` performs the `DocumentLimits` check, so the backend calls it before renting
  its band buffer.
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
  `TextParametricContent` constructor gains an `ITextBackend?` parameter (a breaking change, §8; nothing outside the
  engine and its tests constructs it).
- **No backend:** text content reports empty ink bounds and rasterizes fully transparent; opening a text edit
  session returns a failure the host can show. Text layer data loads, saves and round-trips unchanged.

### 3.3 `IFontCatalog`

`Resolve(family, weight, style)` and `GetFamiliesAsync(CancellationToken)`, the members of today's `FontCatalog`.
The editor's `IFontCatalogPort` adapter takes it from the runtime.

### 3.4 Wiring

- `EngineOptions` gains `SystemCodecs` (`IImageCodecBackend?`), `Text` (`ITextBackend?`) and `Fonts`
  (`IFontCatalog?`). The existing `Codecs` keeps meaning plug-ins.
- `EngineRuntime` reports `SupportsText` and the formats it can open and export.
- **Probing is unchanged:** built-in signatures first, plug-ins last (`CodecRegistry.cs:283-298`). **Decoder
  dispatch** keeps today's order in `DecodeToSurfaceAsync` (`Open.cs:230-262`): plug-in, PSD, managed PNG and BMP
  (§4), then the system backend in WIC's place. Neither a plug-in nor the system backend can replace PNG, BMP or PSD.
- Without a system backend, opening or exporting JPEG, TIFF or GIF raises the existing `CodecUnavailableException`
  (`Open.cs:223-224`). The HEIF install probe moves into the backend; without one it reports not installed.
- `ExportService` is obtained from the runtime (`EngineRuntime.Export`); its constructor becomes internal.
- The portable types in `Formats.Wic` (`DecodedImage`, `MetadataBlocks`, `ChromaSubsampling`, `TiffCompression`,
  `PixelDepthOption`) move to `Darkraise.Imaging.Formats`.
- In plan 4a the Windows backends are implemented in place, inside `Darkraise.Imaging`, as
  `WindowsImageCodecs`, `DirectWriteTextBackend` and `WindowsFontCatalog`, with an `EngineOptions.UseWindowsImaging()`
  extension that returns `options with { SystemCodecs = ..., Text = ..., Fonts = ... }`. `WicFactory`, `WicEncoder`
  and `WicDecoder` become internal. Plan 4c moves all of it to Win32UI.
- Callers updated in plan 4a: the editor adapters, the benchmark rows, and darkfoto (§7.1).

## 4. Managed codecs and portable file I/O (plan 4b)

### 4.1 PNG

One managed codec on every OS, built on `ZLibStream` and `Dfp/Crc32.cs`. `Darkraise.Imaging.Testing/Png.cs` is a
starting point, not the codec.

- **Decode:** colour types 0, 2, 3, 4 and 6; bit depths 1, 2, 4, 8 and 16; palettes; `tRNS`; Adam7 interlacing.
  An APNG yields its default image. `iCCP` becomes the ICC profile, as WIC reports it today. `gAMA`, `cHRM` and
  `sRGB` are ignored, as WIC ignores them. Reading `eXIf` and XMP `iTXt` into `MetadataBlocks` (best-effort,
  because metadata never fails an open) is a new capability, not parity.
- **Output depth, pinned to today's WIC result** (`WicMetadata.IsDeep`, `WicMetadata.cs:460-466`): 16-bit colour
  types 2 and 6 decode to `Bgra16`; everything else, 16-bit grey (types 0 and 4) included, decodes to `Bgra8`.
- **Hostile input:** the declared size is checked against `DocumentLimits` before allocation, inflation is capped at
  the expected byte count, chunk CRCs are verified, and every failure is a `MalformedFileException`.
- **Encode:** always RGBA (colour type 6), 8 or 16 bits per channel, as WIC's 32bppBGRA/64bppRGBA output is today
  (`ExportService.cs:292-293`); `PreMoveDfp.AssertSamePackage` compares the preview's channel count. No ancillary
  metadata chunks (§2). Callers: PNG export,
  `.dfp` previews, recovery previews, clipboard copy. Output is deterministic.
- WIC stops handling PNG. PNG export goldens in `ExportGoldens.json` are re-recorded once in plan 4b.
- **Parity run (plan 4b, Windows, one-off):** every PNG fixture in the repository decodes to identical pixels, depth
  and ICC profile through the managed codec and through WIC. `Darkraise.Imaging.Testing/Png.cs` cannot serve as
  the oracle: it rejects interlaced files and colour types 3 and 4.

### 4.2 BMP

`DibV5` gains the 14-byte BMP file header for opening `.bmp` files. Clipboard DIB handling is unchanged.

### 4.3 AtomicFile

- Rename: try `File.Replace(tmp, final, null)`; on `FileNotFoundException` (no destination, or it vanished) fall
  back to `File.Move(tmp, final, overwrite: true)`. No `File.Exists` pre-check.
- Free space for `DiskFullException`: `DriveInfo`, as `StorageHygiene` already does.
- Both `kernel32` imports go.
- **Guarantee:** a reader sees the old file or the new one, never a torn file; rename is atomic on every supported
  OS. **Weakened, accepted:** the no-destination branch on Windows loses `MOVEFILE_WRITE_THROUGH`, and on Unix the
  directory entry is not flushed, so a power cut right after a save can leave the previous version. .NET exposes no
  portable directory flush. The XML doc comment of `AtomicFile` says so.

### 4.4 Error classification

One internal helper classifies an `IOException` as disk-full, sharing or lock violation, or other.

- **Windows:** the low 16 bits of `HResult` against `0x20`, `0x21` and `0x70`, plus `0x27`
  (`ERROR_HANDLE_DISK_FULL`), which is new.
- **Unix:** .NET builds a default `IOException` with the raw errno as its whole `HResult`, not a `0x8007xxxx` value.
  The helper compares the whole `HResult` to `ENOSPC` (28) and `EAGAIN`/`EWOULDBLOCK` (11 on Linux, 35 on macOS);
  .NET implements `FileShare.None` with `flock`, whose conflict surfaces as `EWOULDBLOCK`.
- `AtomicFile.Translate` and `SessionLock` use it. `VerificationHooks` fault injection yields the current OS's
  shape: `0x8007xxxx` on Windows, the raw errno on Unix (`AtomicFile.MakeHResult` stops ORing unconditionally).
- The values are confirmed by a test on the Linux and macOS CI runners in plan 4b, not only by this paragraph.
- **Accepted limit:** `flock` is advisory, and .NET skips it when `DOTNET_SYSTEM_IO_DISABLEFILELOCKING` is set or the
  filesystem does not support it. There `SessionLock` sees a live session as dead. The XML doc comment says so.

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
- **Name resolution:** inside `namespace Darkraise.Win32UI.Imaging`, the relative names the engine uses today
  (`Formats.Wic.WicFactory`, `Darkraise.Imaging.Gpu...`) rebind, and a `using Darkraise.Win32UI.Graphics.Direct2D`
  would make `IDWriteFactory` ambiguous with the moved `Interop/DWrite.cs` declaration. The plan's using cleanup
  leaves zero such errors, as spec 1 §3.2 did.
- **Documentation build first:** core sets `GenerateDocumentationFile` and, after spec 2, treats warnings as errors.
  Plan 4c's first task builds the engine with documentation generation on and fixes its crefs before the move.
- Core's `InternalsVisibleTo` gains `Darkraise.Imaging.Testing`. `ImagingAssemblyTests` (the friend-assembly list
  and the native-library allowlist) is rewritten for core's list or deleted where `CorePortabilityTests` covers it.
- **Project graph:**
  - `Darkraise.Imaging.Editor` references core and Win32UI instead of `Darkraise.Imaging`.
  - `Darkraise.Imaging.Testing` references core only, stays `net10.0` and drops its Windows platform attribute, so
    the portable `Darkraise.Tests` can reference it.
  - `Darkraise.Imaging.Benchmarks` and its runner become `net10.0-windows` and reference core and Win32UI.
  - Tests that reference Benchmarks move to `Darkraise.Win32UI.Tests`.
- `.gitattributes`' LFS line follows the corpus to its new folder.
- `publish.yml` stops packing `Darkraise.Imaging`; the core package description and tags gain imaging.

## 6. Tests

- Portable engine tests move to `tests/Darkraise.Tests/Imaging/`; WIC and DirectWrite tests to
  `tests/Darkraise.Win32UI.Tests/Imaging/`. `tests/Darkraise.Imaging.Tests` is deleted.
- Engine tests that use text only incidentally (transforms, compositing, `.dfp` serialisation) switch to a
  deterministic fake text backend in `Darkraise.Imaging.Testing`, which draws each glyph as a filled box. Real
  DirectWrite goldens stay in the Windows suite.
- Engine tests that use JPEG fixtures only incidentally switch to PNG fixtures.
- `PreMoveDfpTests` stays in the Windows suite: its fixtures hold DirectWrite-rendered text tiles and it carries
  `SystemFontDependent`. The CI exclusion of that trait survives in spec 3's runner.
- The LFS corpus shards carry a trait and run on Windows only.
- The engine suite's module initialisers (`TestRecoveryRootInitializer`, `ParallelismCap`, `TempHygiene`) will run
  for all of `Darkraise.Tests`; plan 4c checks that core's tests are unaffected or scopes them.
- Namespace sharding for the corpus is kept in the runner spec 3 produces.
- **Determinism across CPUs:** macOS arm64 runs the AdvSimd kernels. Every pixel golden must hold on all three
  runners; a golden that diverges by architecture is fixed in the kernel or brought to the owner, case by case.

## 7. Consumers outside this repository

### 7.1 darkfoto

On a darkfoto branch, as in spec 1. Plan 4a:

- adds `UseWindowsImaging()` to darkfoto's `EngineOptions.WithNativeCodecs()` and to the composition root;
- adds it to every other site that creates an engine with `new EngineOptions { ... }` (about 25: App.Tests Shell and
  Diagnostics, `Verification.Tests/SessionPlayerTests`, `Verification.Core/CrashInjectionRunner.cs`,
  `GuiVerify/Checks/RecoveryCrashVictim.cs`, `Darkfoto.Benchmarks`, `Engine.Native.Tests`), unless the site
  deliberately runs without system codecs;
- changes the two `WicEncoder` sites to `IImageCodecBackend.Encode` and the `PixelDepthOption` namespace.

darkfoto `main` stops building against framework `master` from the 4a merge until its branch merges, so the owner
merges both together. The same holds for 4c. Plan 4c changes project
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

- **Plan 4a, seams in place** (§3): may start before the prerequisite specs (ruling 8). Ends with darkfoto green on its branch.
- **Plan 4b, managed codecs** (§4): after 4a, may start before the prerequisite specs.
- **Plan 4c, the move** (§5, §6, §8): after specs 2 and 3 and the Win32UI cleanup spec have merged, and after 4b.

Each plan merges to `master` before the next starts, per the repository's Git Workflow.

## 10. Acceptance

1. Core contains no native import; `CorePortabilityTests` passes with the engine inside core.
2. The full suite is green on Windows, Ubuntu and macOS (a `feat/**` push), corpus shards on Windows.
3. A CI test on Linux saves a `.dfp` with a PNG preview, recovers it, and round-trips it.
4. A document with a text layer loads and saves without a text backend, with its text data unchanged.
5. The `open.jpeg24` and export benchmark rows hold their targets on the reference machine.
6. darkfoto's App suite matches its baseline after plans 4a and 4c.
7. The managed PNG codec matches WIC on every PNG fixture in the one-off parity run (§4.1).
8. An oriented JPEG (EXIF 6) opens with the same pixels and dimensions through the backend as before plan 4a.
9. The modder builds against the merged framework.
10. `Darkraise.Imaging` no longer exists as a project, package or test project.

## 11. Register dispositions

- Row 5 (portable Imaging): assigned to this spec; done when §10 passes.
- New rows: spec 2 (core warning cleanup), spec 3 (xUnit v3 migration), the Win32UI warning cleanup (ruling 9),
  and the modder adoption of plan 4c (§7.2).
- Row 9 (dedupe Win32 declarations) gains the DirectWrite interop duplicated by §5.
- Row 11 (non-Windows text backend) is what §3.2's seam enables; it stays deferred.

## 12. Out of scope

- A non-Windows text backend and managed JPEG/TIFF codecs (rows 10 and 11 of the cross-platform register).
- Metadata in PNG export (owner decision of 2026-08-09).
- Encoding on the plug-in seam (register row 45 of the imaging programme).
- Deduplicating Win32UI's and the engine's DirectWrite interop (row 9).

## 13. Review record

Fable reviewed the first draft on 2026-10-09 (`docs/superpowers/notes/2026-10-09-cross-platform-4-fable-review.md`)
and found no owner ruling unimplementable. Every finding was folded in:

- **M1, orientation through the sink:** §2 states where orientation is baked today; §3.1 adds the orientation
  parameter on `IRasterSink.Begin` and makes the size check the sink's; §10 item 8 tests it.
- **M2, target frameworks:** §5's project graph keeps `Darkraise.Imaging.Testing` portable and makes Benchmarks
  Windows-only; tests that reference Benchmarks move to the Windows suite.
- **M3, darkfoto scope:** §2 counts the engine creation sites; §7.1 lists them and `WithNativeCodecs()` as 4a work
  and adds the merge-together rule.
- **m1** §2 and §4.4 drop `StorageHygiene` from the error-code users. **m2** §4.4 states the Unix `HResult` shape,
  the fault-injection change, `0x27` as new, and the advisory-lock limit. **m3** §4.3 tries `File.Replace` and falls
  back to `File.Move`. **m4** §4.1 pins RGBA encode and decode depth per colour type, marks `eXIf` as new, and adds
  the WIC parity run (§10 item 7). **m5** §3.1 and §3.4 drop HEIF decoding and name `CodecUnavailableException`.
  **m6** §3.4 separates probing from decoder dispatch. **m7** §6 keeps `PreMoveDfpTests` and the
  `SystemFontDependent` exclusion on Windows. **m8** §5 adds the documentation build; the Win32UI half became ruling
  9. **m9** §2 records the GitHub Packages preview builds. **m10** §5 moves the LFS line; §6 covers the module
  initialisers.
- **Nits:** line numbers corrected (n1); text-layer counts restated (n2); `TextParametricContent`'s break noted as
  engine-internal (n3); §5 states the name-resolution cleanup (n4).
