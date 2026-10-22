# Cross-platform spec 4, plan 4a — the backend seams Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Route every use of WIC (JPEG, TIFF, GIF), DirectWrite text and the font catalog inside `Darkraise.Imaging` through three public backend interfaces that a host opts into with `EngineOptions.UseWindowsImaging()`, without moving any file out of the project.

**Architecture:** Core-side interfaces (`IImageCodecBackend`, `ITextBackend`/`ITextLayout`, `IFontCatalog`) live in `Darkraise.Imaging.Formats` and `Darkraise.Imaging.Text`. Their Windows implementations live in a new `Darkraise.Imaging.Windows` namespace inside the same project, wrapping the existing WIC and DirectWrite code; plan 4c later moves that namespace to `Darkraise.Win32UI`. PNG and BMP stay on the engine's own internal WIC path in this plan, because plan 4b replaces them with managed codecs. The text backend reaches the compositor through a short staged migration: optional parameters with a temporary Windows fallback first, routed owners second, required parameters last.

**Tech Stack:** .NET 10 (`net10.0`, `net10.0-windows`), C# latest, xUnit v3 on Microsoft Testing Platform (`tools/test-imaging.sh`), WIC and DirectWrite through source-generated COM, Git Bash.

**Spec:** docs/superpowers/specs/2026-10-09-cross-platform-4-portable-imaging-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the project's standing rule (CLAUDE.md: plans are executed subagent-driven via `/next-phase`); 5 of 21 tasks are heavy (Tasks 3, 7, 8, 14 and 15).

**Plan review:** 2026-10-09 — dr-superpowers:judge-opus — executability 15 / coherence 16 / coverage 17 / assumptions 16 (round 2)

## Global Constraints

- Repositories: framework `FW` = `C:/Repositories/Personal/darkraise-framework`; darkfoto `DF` = `C:/Repositories/Personal/darkfoto`. darkraise-modder is never edited by this plan (spec §7.2 is plan 4c's).
- Scratch directory `T` = `C:/Users/Darkraise/AppData/Local/Temp/cross-platform-4a`; ledger directory `L` = `FW/.superpowers/sdd/2026-10-09-cross-platform-4a-seams` (git-ignored). Shell state does not persist between Bash calls: start every Bash call that uses them with
  `T=C:/Users/Darkraise/AppData/Local/Temp/cross-platform-4a; L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-09-cross-platform-4a-seams; mkdir -p "$T" "$L"`.
- No behaviour change on Windows with `UseWindowsImaging()`: decoded pixels, encoded bytes, text rasters and caret geometry stay byte-identical. The only new behaviours are the no-backend ones the spec names (§3.2, §3.4): `CodecUnavailableException` for JPEG/TIFF/GIF, transparent text, a refused text edit session, no fonts.
- The Windows implementations go in `src/Darkraise.Imaging/Windows/` under `namespace Darkraise.Imaging.Windows`. After Task 18, WIC and DirectWrite types appear outside `Windows/`, `Formats/Wic/`, `Interop/`, `Text/GlyphRasterizer.cs` and `Text/TextLayoutBuilder.cs` only on the PNG and BMP paths plan 4b replaces (the list in Task 21 Step 1). Never remove or reroute a PNG or BMP path in this plan.
- `Darkraise.Imaging` builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: an unread parameter (CS9113) or an unread private field is a build error, so never add a parameter before the task that reads it.
- Build with `bash tools/build.sh <project>` (it deduplicates diagnostics and never filters). Run the engine suite with `bash tools/test-imaging.sh <namespace>...` (one namespace shard per process, Release) and the editor suite with `bash tools/test-imaging.sh --project editor`. Trust the test run over the build summary.
- Long runs (more than four namespaces, the whole suite, the darkfoto App sequence, benchmarks) start as background Bash tasks with an explicit `timeout`, watched with the Monitor tool; never a `sleep` loop, never a watch mode.
- After every `dotnet build` or `dotnet test` outside the scripts: `dotnet build-server shutdown` in that repository. Before reporting a task done: `pwsh -NoProfile -File C:/Repositories/Personal/darkraise-framework/tools/orphans.ps1` lists no process you started. Kill only PIDs you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`.
- Tests never create a real window handle (CLAUDE.md).
- Line endings: `.cs` files are LF (`.gitattributes`), `.csproj` files are CRLF; a file that starts with a UTF-8 BOM keeps it. Edit with the Edit tool, or with a Python script that reads and writes with `newline=''`; never `sed -i` on a CRLF file.
- Formatting: `csharpier format <files>` (the standalone CLI, never `dotnet csharpier`), width 130, on every `.cs` file the task changed, before its commit; the commit hook refuses unformatted files. Reformatting of lines outside the task's edit in a file that was already unformatted is accepted; list such files in the task report.
- Comments: none unless the WHY is non-obvious; never name a task, a register row or this plan in a comment. Public types and members get a one-line `/// <summary>` like their neighbours.
- Commits are local, conventional (`<type>(<scope>): <subject>`, 50 characters max). Never push; never merge.

## Contracts

- **C1 — Baseline file** `L/baseline.md` (Task 1; read by Tasks 20 and 21): sections `## Imaging suite` (the per-shard `<namespace> total N  failed M` lines `tools/test-imaging.sh` prints, `tools/test-imaging.sh:71`), `## Editor suite`, `## Benchmarks` (the `open.jpeg24` and `export.estimate` rows' measured values and targets, verbatim from `artifacts/imaging-bench-report.json`), `## darkfoto App suite` (per-namespace `total:`/`failed:` lines), each with the commit it ran on.
- **C2 — Portable types** (Task 2), all in `namespace Darkraise.Imaging.Formats`:
  - `src/Darkraise.Imaging/Formats/DecodedImage.cs`: `public readonly record struct DecodedImage(TileSurface Surface, TileFormat Format, int ExifOrientation, byte[]? IccProfile = null);`
  - `src/Darkraise.Imaging/Formats/MetadataBlocks.cs`: `public readonly record struct MetadataBlocks(byte[]? Exif, byte[]? Xmp)` with `public bool IsEmpty => Exif is null && Xmp is null;`
  - `src/Darkraise.Imaging/Formats/EncodeOptions.cs`: `public enum ChromaSubsampling { Y420, Y422, Y444 }`, `public enum TiffCompression { None, Lzw, Zip }`, `public enum PixelDepthOption { Bpc8, Bpc16 }`.
- **C3 — Orientation through the sink** (Task 3): `IRasterSink.Begin(SizeI size, TileFormat format, int exifOrientation = 1)`; `internal static (bool Transpose, bool FlipX, bool FlipY) SurfaceIngest.OrientationTransform(int exif)` (moved from `WicMetadata`); `TileRasterSink.Complete` reports the orientation `Begin` received.
- **C4 — WIC to a sink** (Task 4): `internal int WicDecoder.DecodeToSink(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct, out byte[]? iccProfile)` returns the frame count; `WicDecoder.Decode(bytes, store, out frameCount, out delta)` keeps its signature and is implemented over it.
- **C5 — Codec backend** (Task 5), `src/Darkraise.Imaging/Formats/IImageCodecBackend.cs`, `namespace Darkraise.Imaging.Formats`:
  ```csharp
  public interface IImageCodecBackend
  {
      IReadOnlySet<FileFormat> DecodeFormats { get; }
      IReadOnlySet<FileFormat> EncodeFormats { get; }
      SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct);
      byte[] EncodeJpeg(ReadOnlySpan<byte> pixels, SizeI size, int quality, ChromaSubsampling subsampling, MetadataCarry metadata);
      byte[] EncodeTiff(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format, TiffCompression compression, MetadataCarry metadata);
      bool IsHeifDecoderInstalled();
  }
  public readonly record struct SystemDecodeResult(int FrameCount, byte[]? IccProfile, MetadataBlocks Blocks, ReadOnlyMemory<byte> MetadataCarrier);
  public readonly record struct MetadataCarry(ReadOnlyMemory<byte> Carrier, MetadataPolicy Policy, MetadataBlocks Stored)
  {
      public static MetadataCarry None => new(default, MetadataPolicy.StripAll, default);
  }
  ```
  Implementation: `public sealed class Darkraise.Imaging.Windows.WindowsImageCodecs : IImageCodecBackend, IDisposable` (`src/Darkraise.Imaging/Windows/WindowsImageCodecs.cs`).
- **C6 — Wiring** (Task 6, extended by Tasks 11 and 18):
  - `EngineOptions` gains `public Formats.IImageCodecBackend? SystemCodecs { get; init; }` (Task 6), `public Text.ITextBackend? Text { get; init; }` (Task 11), `public Text.IFontCatalog? Fonts { get; init; }` (Task 18).
  - `EngineRuntime` gains public get-only `SystemCodecs` (Task 6), `Text` and `bool SupportsText => Text is not null` (Task 11), `Fonts` (Task 18), each copied from the options in the constructor before `Documents` is created.
  - `src/Darkraise.Imaging/Windows/WindowsImaging.cs`: `public static class WindowsImaging` with process-lifetime lazy singletons `Codecs` (Task 6), `Text` (Task 11), `Fonts` (Task 18), and `public static EngineOptions UseWindowsImaging(this EngineOptions options)`, which returns `options with { ... }` filling only the properties that are null.
  - `tests/Darkraise.Imaging.Testing/TestEngines.cs`: `public static class Darkraise.Imaging.Testing.TestEngines` with `Create(EngineOptions options) => EngineRuntime.Create(options.UseWindowsImaging())` and `Codecs => WindowsImaging.Codecs` (Task 6), `Text => WindowsImaging.Text` (Task 11).
- **C7 — Registry** (Task 7): `public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins, IImageCodecBackend? systemCodecs)`; the existing constructors chain to it with `null`; `QueryStoreCodecs` asks the backend for HEIF.
- **C8 — Export** (Task 8): `ExportService` has one constructor, `internal ExportService(IImageCodecBackend? systemCodecs, WicEncoder png, ColorEngine color)` (Task 14 appends `ITextBackend? text`); `public ExportService EngineRuntime.Export`, lazily created once per runtime.
- **C9 — Text backend** (Task 10), `src/Darkraise.Imaging/Text/ITextBackend.cs`, `namespace Darkraise.Imaging.Text`:
  ```csharp
  public interface ITextBackend
  {
      ITextLayout CreateLayout(TextContent content, double ppi);
  }
  public interface ITextLayout : IDisposable
  {
      RectD Metrics { get; }
      ImmutableArray<int> ClusterBoundaries();
      int HitTestPoint(float x, float y);
      TextCaretMetrics HitTestTextPosition(int position);
      ImmutableArray<RectD> HitTestTextRange(int start, int length);
      void Rasterize(in ContentRasterRequest request);
      void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct);
  }
  public readonly record struct TextCaretMetrics(float X, float Y, float Height);
  ```
  `Metrics`, hit-test points and rectangles are in layout space (origin at the content's draw origin, before `Anchor` and `Transform`). Implementation: `public sealed class Darkraise.Imaging.Windows.DirectWriteTextBackend : ITextBackend` and `internal sealed class DirectWriteTextLayout : ITextLayout` (`src/Darkraise.Imaging/Windows/DirectWriteTextBackend.cs`).
- **C10 — Text through the compositor.** Final signatures (Task 15); Tasks 12 and 13 introduce them with `= null` defaults where the position allows:
  - `public TextParametricContent(TextContent content, double ppi, ITextBackend? text)`
  - `public LayerCompositor(TileFormat docFormat, ITextBackend? text)`
  - `public LayerTreeCompositeProvider(ITextBackend? text)`
  - `internal CompositeSampler(Compositor compositor, ITextBackend? text)`
  - `public static RectD TransformGeometry.GetContentBounds(DocumentRevision revision, ImmutableArray<LayerId> targets, ITextBackend? text)`
  - `internal static RectD? TransformGeometry.ParametricInkBounds(LayerNode node, double ppi, ITextBackend? text)`
  - `public static LayerId? LayerHitTest.TopmostAt(DocumentRevision revision, PointD documentPoint, ITextBackend? text, byte alphaThreshold = 1)`
  - `internal CommandContext(DocumentRevision rev, RevisionChain chain, TileStore store, EngineDiagnostics diag, ColorEngine color, ITextBackend? text, IProgress<OperationProgress>? progress, CancellationToken ct, bool isPreview = false)` with `internal ITextBackend? Text { get; }` — introduced in this final form by Task 13 (no interim default)
  - `public static TransformHandler TransformHandler.Create(DocumentRevision baseline, TransformDescriptor desc, TileStore store, ITextBackend? text)` (Task 14)
  - `public DocumentTransformPort(Document document, ITextBackend? text)` (editor)
  A null backend means: text content has empty bounds and rasterizes fully transparent (Task 15).
- **C11 — Fonts** (Task 18): `public interface Darkraise.Imaging.Text.IFontCatalog { FontResolution Resolve(string family, FontWeight weight, FontStyle style); Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken); }`; `FontCatalog` is renamed `Darkraise.Imaging.Windows.WindowsFontCatalog : IFontCatalog, IDisposable`; editor `public EngineFontCatalogPort(IFontCatalog? catalog)` (Task 19).
- **C12 — Text edit refusal** (Tasks 16 and 17): `Document.BeginTextEdit` throws `NotSupportedException` with the message `"Text editing needs a text backend; set EngineOptions.Text."` when the runtime has no text backend. The editor recognises it by `ex.Message.Contains("EngineOptions.Text", StringComparison.Ordinal)` and reports it; `FakeDocumentTextPort.RefuseNewWith` (`string?`, Task 17) makes the fake throw it.
- **C13 — Branches:** framework work happens on the implementation branch the controller is on; darkfoto work happens on a new in-place branch `feat/cross-platform-4a` in `DF` (Task 20).

## Assumptions (evidence)

- Every `.cs` under `src/Darkraise.Imaging` is LF and the project file is CRLF (`git ls-files --eol`, 2026-10-09: 336 `w/lf`, 2 `w/crlf`); `Text/TextEditSession.cs` and `Compositing/LayerCompositor.cs` start with a BOM (`file`, 2026-10-09).
- 264 `EngineRuntime.Create(` sites in 150 files under `tests/` (2026-10-09 `rg -c`); none in `src` besides `EngineRuntime.cs`. Routing them through `TestEngines.Create` keeps every existing test's backends exactly what they have today.
- `IRasterSink` has three implementers: `Formats/Ingest/TileRasterSink.cs`, `tests/Darkraise.Imaging.Tests/Formats/MemoryRasterSink.cs` and darkfoto's `tests/Darkfoto.Engine.Native.Tests/MemoryRasterSink.cs:17` (plan review, 2026-10-09); darkfoto's plug-ins only call it. Task 3 updates the first two and Task 20 the third.
- `CodecRegistry`'s built-in signatures already recognise JPEG, TIFF and GIF (`Formats/CodecRegistry.cs:37-47`), so the backend needs no `Probe` member; spec §3.1's `Probe` is dropped as unneeded (spec m6: probing is unchanged).
- Spec §3.1 names one `Encode(format, ...)`; this plan splits it into `EncodeJpeg` and `EncodeTiff` because their options differ and today's `WicEncoder` already has exactly those two public methods (`Formats/Wic/WicEncoder.cs:44-108`). The public seam covers only JPEG and TIFF encode and JPEG/TIFF/GIF decode: PNG and BMP stay on the engine's internal WIC path until plan 4b replaces them (spec §4.1-4.2), so the interface never carries a member plan 4b would delete.
- Spec §3.4's "EngineRuntime reports ... the formats it can open and export" is met by the public `EngineRuntime.SystemCodecs` (its `DecodeFormats`/`EncodeFormats`) plus the built-in PNG/BMP/PSD/.dfp support; no separate capability method is added (YAGNI). `CodecRegistry.All` descriptors are unchanged.
- The Windows backends are process-lifetime singletons in `WindowsImaging`; the runtime never disposes a backend it was given. `RecoveryManager.RenderPreview` and `DocumentManager.Save` keep creating their own short-lived `WicFactory` for PNG (`Recovery/RecoveryManager.cs:365`, `Formats/DocumentManager.Save.cs:43`), unchanged, because they may run during `EngineRuntime.DisposeAsync`, which disposes the runtime's shared factory; plan 4b removes those PNG uses.
- `DirectWriteTextLayout` creates its own `IDWriteFactory` per layout. Today one `TextParametricContent` creates one factory (`Text/TextParametricContent.cs:35,149`) shared by its bounds and raster calls, so after Task 12 a content that is both measured and rasterized creates two instead of one. `DWriteCreateFactory(Shared)` hands out the process-wide shared factory, so the cost is a wrapper, not a new font cache; the per-layout factory keeps the threading model unchanged (no factory object is used from two threads).
- `PinnedPreviewSession.OnDisposed` is `protected virtual` with an empty body (`Documents/PinnedPreviewSession.cs:90`), so `TextEditSession` can drop its override.
- The engine test project builds with `TreatWarningsAsErrors` and `NoWarn CA1707;CA1861` (`tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj:8,15`); async tests take `TestContext.Current.CancellationToken` through a `Ct` property (`Formats/OpenAsyncTests.cs:15`).
- `ExportServiceAdapter` must keep its private `_disposed` field: darkfoto's `DocumentSurfacePortsTests.IsDisposed` reads it by reflection (`DF/tests/Darkfoto.App.Tests/Ports/DocumentSurfacePortsTests.cs:796-804`).
- darkfoto creates engines in 26 places (`rg -n "new EngineOptions" DF/src DF/tests`, 2026-10-09); `EngineOptionsFactoryTests.cs:111,129` construct options only to read defaults and stay as they are.
- darkraise-modder creates its engine once, at `src/DarkraiseModder/Services/ImageEdit/ImagingHost.cs:44` in its repository (`rg`, 2026-10-09), and names no other API this plan changes. It keeps compiling after this plan, but without `.UseWindowsImaging()` that engine loses JPEG/TIFF/GIF and text: register row 28 holds the one-line modder change, made in a modder-repo session and merged together with this plan's framework branch.
- `TestEngines` lives in `Darkraise.Imaging.Testing` and calls `WindowsImaging`, which spec §5 moves to Win32UI in plan 4c while `Darkraise.Imaging.Testing` must reference core only. Plan 4c moves `TestEngines` (or splits it into a portable half with the fake text backend and a Windows half); register row 29 records it so plan 4c inherits it.
- Through `TileRasterSink`, a WIC decode copies only a final partial band (fewer than 256 rows) into the sink's band buffer; whole bands go straight to the tiles (`Formats/Ingest/TileRasterSink.cs:57-73`). That one partial-band copy is the only extra copy spec §3.1 allows for; Task 21 Step 3's `open.jpeg24` row confirms it costs nothing measurable.
- Register row 5 (portable Imaging) spans plans 4a, 4b and 4c and stays assigned to the spec until plan 4c finishes, so no task here carries an Items line.
- `plan-lint` warns that the Execution line is `subagent` with 5 of 21 tasks heavy: the project's standing rule (CLAUDE.md) decides it, as in spec 1's plan.
- The Codex executor lane is off (`codex-gate usable=false reason=plugin-not-enabled lane=false`, 2026-10-09), so no task carries an Executor line.

## Task index

1. Record the baseline
2. Portable types leave the Wic namespace
3. The sink bakes EXIF orientation
4. WIC decodes through a sink
5. The system codec backend
6. Engine options carry the codec backend
7. Open and probe through the system backend
8. Export through the system backend
9. Hosts stop constructing WIC
10. The text backend
11. Engine options carry the text backend
12. Text content draws through the backend
13. Compositing carries the text backend
14. Owners pass the runtime's text backend
15. Text without a backend
16. Text editing through the layout seam
17. The editor reports a refused text edit
18. The font catalog seam
19. The editor's font port uses the engine's catalog
20. darkfoto adopts the seams
21. Acceptance run

---

### Task 1: Record the baseline

**Files:**
- Create: `L/baseline.md` (git-ignored ledger, not committed)

**Interfaces:**
- Consumes: none.
- Produces: C1.

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Check both repositories are clean**

Run: `git -C C:/Repositories/Personal/darkraise-framework status --short; git -C C:/Repositories/Personal/darkfoto status --short; git -C C:/Repositories/Personal/darkfoto branch --show-current`
Expected: no paths listed for either repository (the plan, spec and register were committed at handoff), and darkfoto on `main`. If not, stop and report the branch and the dirty paths.

- [ ] **Step 2: Run the engine and editor suites**

Run as one background task watched with Monitor, from `FW`:
`timeout 10800 bash tools/test-imaging.sh > "$T/baseline-imaging.txt" 2>&1; timeout 3600 bash tools/test-imaging.sh --project editor > "$T/baseline-editor.txt" 2>&1`
Expected: both files end with the script's per-shard summary; note any failing test by name.

- [ ] **Step 3: Run the two benchmark rows**

Run as a background task: `timeout 3600 bash tools/bench-imaging.sh open.jpeg24 export.estimate > "$T/baseline-bench.txt" 2>&1`
Expected: the run ends with both rows reported; `artifacts/imaging-bench-report.json` holds them.

- [ ] **Step 4: Run the darkfoto App suite**

Save this script as `$T/app-sequence.sh`:

```bash
#!/usr/bin/env bash
# The darkfoto App suite one namespace per process, free memory checked first.
cd C:/Repositories/Personal/darkfoto
EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
  free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
  if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
  echo "== $ns (free $free GB)"
  timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
done
```

From `DF`: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'` — expected: prints nothing. Then run `timeout 7200 bash "$T/app-sequence.sh" > "$T/baseline-darkfoto.txt" 2>&1` as a background task watched with Monitor, then `dotnet build-server shutdown` in `DF`.
Expected: one `== <namespace>` block per namespace. Known flakes: `Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load; rerun either alone with `timeout 1800 C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>` and keep the alone-run's lines.

- [ ] **Step 5: Write the baseline file**

Write `L/baseline.md` with the four sections of C1, copying lines verbatim from the four scratch files and naming the framework and darkfoto commits (`git rev-parse --short HEAD` in each). Then `pwsh -NoProfile -File tools/orphans.ps1`: no process you started.

---

### Task 2: Portable types leave the Wic namespace

**Files:**
- Create: `src/Darkraise.Imaging/Formats/DecodedImage.cs`, `src/Darkraise.Imaging/Formats/MetadataBlocks.cs`, `src/Darkraise.Imaging/Formats/EncodeOptions.cs`
- Modify: `src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs:12-17`, `src/Darkraise.Imaging/Formats/Wic/WicMetadataBlocks.cs:10-19`, `src/Darkraise.Imaging/Formats/Wic/WicEncoder.cs:8-28`, and every file the build then names (usings only)
- Test: the existing suites

**Interfaces:**
- Consumes: none.
- Produces: C2.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Create the three files**

`src/Darkraise.Imaging/Formats/DecodedImage.cs`:

```csharp
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats;

public readonly record struct DecodedImage(
    TileSurface Surface,
    TileFormat Format,
    int ExifOrientation,
    byte[]? IccProfile = null
);
```

`src/Darkraise.Imaging/Formats/MetadataBlocks.cs` — move the record and its `<summary>`/`<remarks>` doc comment verbatim from `Formats/Wic/WicMetadataBlocks.cs` (the comment block above `public readonly record struct MetadataBlocks` through its closing brace), under `namespace Darkraise.Imaging.Formats;`.

`src/Darkraise.Imaging/Formats/EncodeOptions.cs` — move the three enums and the `PixelDepthOption` comment verbatim from `Formats/Wic/WicEncoder.cs:8-28`, under `namespace Darkraise.Imaging.Formats;`.

Copy the `using` lines `DecodedImage` needs from `WicDecoder.cs` if the build reports a missing type (for example if `TileFormat` lives in another namespace).

- [ ] **Step 2: Delete the originals**

Delete `DecodedImage` from `WicDecoder.cs`, `MetadataBlocks` from `WicMetadataBlocks.cs` and the three enums from `WicEncoder.cs`. Add `using Darkraise.Imaging.Formats;` to those three files if the build asks for it.

- [ ] **Step 3: Fix every reference**

Run: `bash tools/build.sh "Darkraise Framework.slnx"`
For each CS0246/CS0234 error naming one of the five types, add `using Darkraise.Imaging.Formats;` to that file, or change a qualified `Formats.Wic.DecodedImage`/`Formats.Wic.MetadataBlocks` to `Formats.DecodedImage`/`Formats.MetadataBlocks`. Repeat until the build reports errors 0. Then remove `using Darkraise.Imaging.Formats.Wic;` from any file that no longer uses a type from that namespace (the build stays at errors 0).
Expected: `errors 0`.

- [ ] **Step 4: Run the Formats and editor shards**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats Darkraise.Imaging.Tests.Documents` and `bash tools/test-imaging.sh --project editor`
Expected: `failed 0` in every shard, or only the failures `L/baseline.md` already lists.

- [ ] **Step 5: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs') src/Darkraise.Imaging/Formats/DecodedImage.cs src/Darkraise.Imaging/Formats/MetadataBlocks.cs src/Darkraise.Imaging/Formats/EncodeOptions.cs
git add -A src tests
git commit -m "refactor(imaging): move portable types out of Wic"
```

---

### Task 3: The sink bakes EXIF orientation

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/IRasterSink.cs`, `src/Darkraise.Imaging/Formats/Ingest/TileRasterSink.cs`, `src/Darkraise.Imaging/Formats/Ingest/SurfaceIngest.cs`, `src/Darkraise.Imaging/Formats/Wic/WicMetadata.cs:13-32`, `src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs:85`, `tests/Darkraise.Imaging.Tests/Formats/MemoryRasterSink.cs`, `tests/Darkraise.Imaging.Tests/Formats/OrientationTests.cs:19,29`
- Test: `tests/Darkraise.Imaging.Tests/Formats/TileRasterSinkOrientationTests.cs`

**Interfaces:**
- Consumes: C2.
- Produces: C3.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Imaging.Tests/Formats/TileRasterSinkOrientationTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class TileRasterSinkOrientationTests
{
    // 300 x 520 crosses a tile column and two tile rows, so both the whole-band fast path and the
    // partial last band are exercised.
    private const int Width = 300;
    private const int Height = 520;

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    public async Task Sink_BakesOrientation_LikeWriteBandOriented(int orientation)
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        byte[] source = Pattern();
        int stride = Width * 4;

        DecodedImage viaSink;
        TileDeltaSet sinkDelta;
        using (var sink = new TileRasterSink(engine.Store))
        {
            sink.Begin(new SizeI(Width, Height), TileFormat.Bgra8, orientation);
            // Uneven chunks: the sink must regroup them into 256-row bands before baking.
            int y = 0;
            foreach (int rows in new[] { 100, 300, 120 })
            {
                sink.WriteRows(y, rows, source.AsSpan(y * stride, rows * stride), stride);
                y += rows;
            }
            viaSink = sink.Complete(out sinkDelta);
        }

        var (transpose, flipX, flipY) = SurfaceIngest.OrientationTransform(orientation);
        var destSize = transpose ? new SizeI(Height, Width) : new SizeI(Width, Height);
        var expected = TileSurface.CreateUniform(destSize, TileFormat.Bgra8, 0ul, engine.Store);
        using var writer = new SurfaceWriter(expected, engine.Store);
        for (int band = 0; band < Height; band += TileFormat.TileSize)
        {
            int rows = Math.Min(TileFormat.TileSize, Height - band);
            SurfaceIngest.WriteBandOriented(
                writer,
                source.AsSpan(band * stride, rows * stride),
                band,
                rows,
                stride,
                TileFormat.Bgra8,
                destSize,
                transpose,
                flipX,
                flipY
            );
        }
        var reference = writer.Complete(out var referenceDelta);

        try
        {
            Assert.Equal(orientation, viaSink.ExifOrientation);
            Assert.Equal(destSize, viaSink.Surface.Size);
            for (int ty = 0; ty < reference.TilesY; ty++)
            for (int tx = 0; tx < reference.TilesX; tx++)
            {
                using var a = viaSink.Surface.ReadTile(new TileIndex(tx, ty));
                using var b = reference.ReadTile(new TileIndex(tx, ty));
                Assert.True(a.Pixels.SequenceEqual(b.Pixels), $"tile ({tx},{ty}) differs for orientation {orientation}");
            }
        }
        finally
        {
            sinkDelta.ReleaseAfters();
            sinkDelta.Dispose();
            referenceDelta.ReleaseAfters();
            referenceDelta.Dispose();
        }
    }

    private static byte[] Pattern()
    {
        var bytes = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int o = ((y * Width) + x) * 4;
            bytes[o] = (byte)x;
            bytes[o + 1] = (byte)y;
            bytes[o + 2] = (byte)(x ^ y);
            bytes[o + 3] = 255;
        }
        return bytes;
    }
}
```

If `TileSurface.ReadTile`, `TileSurface.TilesX/TilesY`, `TileDeltaSet.ReleaseAfters` or the lease's `Pixels` differ from what is written here, match the shapes `tests/Darkraise.Imaging.Tests/Color/ProfileCommandTests.cs:38-42` and `Formats/DocumentManager.Open.cs:78-95` use; keep the assertions.

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `Begin` takes no third argument and `SurfaceIngest.OrientationTransform` does not exist.

- [ ] **Step 3: Move `OrientationTransform` into `SurfaceIngest`**

Cut `OrientationTransform` and its comment block from `WicMetadata.cs` (lines 13-32) and paste them into `SurfaceIngest` as `internal static (bool Transpose, bool FlipX, bool FlipY) OrientationTransform(int exif)`, keeping the comment. In `SurfaceIngest.cs:35` the comment that names `WicMetadata.OrientationTransform` now names `OrientationTransform`. In `WicDecoder.cs:85` and `OrientationTests.cs:19,29` change `WicMetadata.OrientationTransform` to `SurfaceIngest.OrientationTransform` (add `using Darkraise.Imaging.Formats.Ingest;` where needed).

- [ ] **Step 4: Give `Begin` the orientation**

In `IRasterSink.cs` replace the `Begin` declaration with:

```csharp
    /// <summary>Declares the image. <paramref name="format"/> is <c>Bgra8</c> or <c>Bgra16</c>. Rows arrive in
    /// source order; <paramref name="exifOrientation"/> (1-8) says how the engine must turn them upright.</summary>
    void Begin(SizeI size, TileFormat format, int exifOrientation = 1);
```

In `MemoryRasterSink.cs` change the signature to `public void Begin(SizeI size, TileFormat format, int exifOrientation = 1)` and add `public int ExifOrientation { get; private set; } = 1;` set from the parameter.

- [ ] **Step 5: Bake in `TileRasterSink`**

In `TileRasterSink.cs` add the fields

```csharp
    private int _orientation = 1;
    private bool _transpose;
    private bool _flipX;
    private bool _flipY;
    private SizeI _destSize;
```

Replace `Begin` with:

```csharp
    public void Begin(SizeI size, TileFormat format, int exifOrientation = 1)
    {
        if (_writer is not null)
            throw new InvalidOperationException("Begin was already called on this sink.");
        if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
            throw new ArgumentException($"A decoder must write Bgra8 or Bgra16, not {format}.", nameof(format));
        DocumentLimits.CheckDimensions(size.Width, size.Height);

        _size = size;
        _format = format;
        _stride = size.Width * format.BytesPerPixel;
        _orientation = exifOrientation;
        (_transpose, _flipX, _flipY) = SurfaceIngest.OrientationTransform(exifOrientation);
        _destSize = _transpose ? new SizeI(size.Height, size.Width) : size;
        var surface = TileSurface.CreateUniform(_destSize, format, 0ul, store);
        _writer = new SurfaceWriter(surface, store);
        _band = ArrayPool<byte>.Shared.Rent(_stride * BandRows);
    }
```

Add the band writer and route both existing `SurfaceIngest.WriteBands` calls (the fast path in `WriteRows` and the one in `Flush`) through it, passing the same arguments:

```csharp
    private void WriteBand(ReadOnlySpan<byte> band, int bandY, int rows)
    {
        if (_transpose || _flipX || _flipY)
            SurfaceIngest.WriteBandOriented(_writer!, band, bandY, rows, _stride, _format, _destSize, _transpose, _flipX, _flipY);
        else
            SurfaceIngest.WriteBands(_writer!, band, bandY, rows, _stride, _format);
    }
```

In `Complete`, return `new DecodedImage(_writer.Complete(out delta), _format, ExifOrientation: _orientation);`.

- [ ] **Step 6: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats`
Expected: `failed 0` (or only baseline failures); the four `Sink_BakesOrientation_LikeWriteBandOriented` cases pass.

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/IRasterSink.cs src/Darkraise.Imaging/Formats/Ingest/TileRasterSink.cs src/Darkraise.Imaging/Formats/Ingest/SurfaceIngest.cs src/Darkraise.Imaging/Formats/Wic/WicMetadata.cs src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs tests/Darkraise.Imaging.Tests/Formats/MemoryRasterSink.cs tests/Darkraise.Imaging.Tests/Formats/OrientationTests.cs tests/Darkraise.Imaging.Tests/Formats/TileRasterSinkOrientationTests.cs
git add src/Darkraise.Imaging/Formats tests/Darkraise.Imaging.Tests/Formats
git commit -m "feat(imaging): bake EXIF orientation in the sink"
```

---

### Task 4: WIC decodes through a sink

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs:58-189`
- Test: `tests/Darkraise.Imaging.Tests/Formats/WicDecodeToSinkTests.cs`

**Interfaces:**
- Consumes: C3.
- Produces: C4.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Imaging.Tests/Formats/WicDecodeToSinkTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class WicDecodeToSinkTests
{
    [Fact]
    public void DecodeToSink_PassesSourceOrderRows_AndTheOrientation()
    {
        using var factory = new WicFactory();
        var size = new SizeI(40, 24);
        byte[] pixels = SyntheticImage.Bgra8(40, 24, seed: 7);
        byte[] jpeg = new WicEncoder(factory).EncodeWithOrientation(pixels, size, TileFormat.Bgra8, Wic.ContainerFormatJpeg, 6);

        var sink = new MemoryRasterSink();
        int frames = new WicDecoder(factory).DecodeToSink(jpeg, sink, CancellationToken.None, out _);

        Assert.Equal(1, frames);
        Assert.Equal(6, sink.ExifOrientation);
        Assert.Equal(size, sink.Size); // source order: the sink, not the decoder, transposes
        Assert.Equal(24, sink.RowsWritten);
    }
}
```

`SyntheticImage` is the helper `OpenAsyncTests` already uses; if its namespace needs a using, add the one `OpenAsyncTests.cs` has.

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `DecodeToSink` does not exist.

- [ ] **Step 3: Implement `DecodeToSink` and rebuild `Decode` on it**

In `WicDecoder.cs`, replace `Decode` and `Ingest` (lines 58-170) with:

```csharp
    internal DecodedImage Decode(ReadOnlySpan<byte> bytes, TileStore store, out int frameCount, out TileDeltaSet delta)
    {
        using var sink = new TileRasterSink(store);
        frameCount = DecodeToSink(bytes, sink, CancellationToken.None, out byte[]? icc);
        var image = sink.Complete(out delta);
        return image with { IccProfile = icc };
    }

    // Frame 0 into the sink in source order: the sink checks DocumentLimits in Begin, before any band is
    // rented, and bakes the EXIF orientation it is handed. Returns the container's frame count (FR-FILE-14).
    internal int DecodeToSink(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct, out byte[]? iccProfile)
    {
        nint streamPtr = CreateStream(bytes);
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        IWICFormatConverter? converter = null;
        try
        {
            ThrowIfFailed(
                factory.Factory.CreateDecoderFromStream(streamPtr, 0, Wic.WicDecodeMetadataCacheOnDemand, out decoder),
                "create decoder"
            );
            ThrowIfFailed(decoder.GetFrameCount(out uint frames), "get frame count");
            ThrowIfFailed(decoder.GetFrame(0, out frame), "get frame");
            ThrowIfFailed(frame.GetSize(out uint width, out uint height), "get size");
            if (width > int.MaxValue || height > int.MaxValue)
            {
                throw new MalformedFileException($"Declared dimensions {width}x{height} out of range.");
            }

            int orientation = WicMetadata.ReadOrientation(frame);
            iccProfile = WicColorProfile.TryRead(frame, factory);

            ThrowIfFailed(frame.GetPixelFormat(out Guid sourceFormat), "get pixel format");
            bool deep = WicMetadata.IsDeep(sourceFormat);
            TileFormat fmt = deep ? TileFormat.Bgra16 : TileFormat.Bgra8;
            Guid dstFormat = deep ? Wic.PixelFormat64bppRGBA : Wic.PixelFormat32bppBGRA;

            ThrowIfFailed(factory.Factory.CreateFormatConverter(out converter), "create converter");
            ThrowIfFailed(converter.Initialize(frame, dstFormat, 0, 0, 0.0, 0), "initialize converter");

            sink.Begin(new SizeI((int)width, (int)height), fmt, orientation);
            WriteBands((int)width, (int)height, fmt, deep, converter, sink, ct);
            return (int)frames;
        }
        catch (COMException ex)
        {
            throw new MalformedFileException($"WIC decode failed (HRESULT 0x{ex.HResult:X8}).", ex);
        }
        finally
        {
            if (converter is not null)
            {
                Release(converter);
            }
            if (frame is not null)
            {
                Release(frame);
            }
            if (decoder is not null)
            {
                Release(decoder);
            }
            Marshal.Release(streamPtr); // held alive for the whole decode; decoder kept its own reference
        }
    }

    private static void WriteBands(
        int width,
        int height,
        TileFormat fmt,
        bool deep,
        IWICFormatConverter converter,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int stride = width * fmt.BytesPerPixel;
        const int bandRows = TileFormat.TileSize; // 256; bands align with tile rows
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * bandRows);
        try
        {
            for (int y = 0; y < height; y += bandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(bandRows, height - y);
                int bandBytes = rows * stride;
                CopyBand(converter, y, width, rows, stride, band, bandBytes);
                if (deep)
                {
                    WicMetadata.SwapRedBlue16(band.AsSpan(0, bandBytes));
                }
                sink.WriteRows(y, rows, band.AsSpan(0, bandBytes), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }
```

Remove the now-unused `DocumentLimits` and `SurfaceWriter` references and any using that only they needed; add `using Darkraise.Imaging.Formats.Ingest;` for `TileRasterSink`. The class comment above `WicDecoder` describes the old ingest; change its pipeline sentence to say the bands go through an `IRasterSink`, which checks limits and bakes orientation.

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats Darkraise.Imaging.Tests.Documents`
Expected: `failed 0` (or baseline failures only); `WicDecodeTests`, `OrientationTests` and the new test pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs tests/Darkraise.Imaging.Tests/Formats/WicDecodeToSinkTests.cs
git add src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs tests/Darkraise.Imaging.Tests/Formats/WicDecodeToSinkTests.cs
git commit -m "refactor(imaging): decode WIC frames through a sink"
```

---

### Task 5: The system codec backend

**Files:**
- Create: `src/Darkraise.Imaging/Formats/IImageCodecBackend.cs`, `src/Darkraise.Imaging/Windows/WindowsImageCodecs.cs`
- Test: `tests/Darkraise.Imaging.Tests/Windows/WindowsImageCodecsTests.cs`

**Interfaces:**
- Consumes: C2, C4.
- Produces: C5.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Imaging.Tests/Windows/WindowsImageCodecsTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Windows;
using Xunit;

namespace Darkraise.Imaging.Tests.Windows;

public sealed class WindowsImageCodecsTests
{
    private static readonly SizeI Size = new(40, 24);

    [Fact]
    public void Formats_AreJpegTiffGif_ForDecode_AndJpegTiff_ForEncode()
    {
        using var codecs = new WindowsImageCodecs();
        Assert.True(codecs.DecodeFormats.SetEquals([FileFormat.Jpeg, FileFormat.Tiff, FileFormat.Gif]));
        Assert.True(codecs.EncodeFormats.SetEquals([FileFormat.Jpeg, FileFormat.Tiff]));
    }

    [Fact]
    public void EncodeJpeg_IsByteIdentical_ToWicEncoder()
    {
        using var codecs = new WindowsImageCodecs();
        using var factory = new WicFactory();
        byte[] pixels = SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 11);

        byte[] viaBackend = codecs.EncodeJpeg(pixels, Size, 85, ChromaSubsampling.Y420, MetadataCarry.None);
        byte[] direct = new WicEncoder(factory).EncodeJpeg(pixels, Size, 85, ChromaSubsampling.Y420);

        Assert.Equal(direct, viaBackend);
    }

    [Fact]
    public void Decode_Jpeg_ReportsOneFrame_AndWritesEveryRow()
    {
        using var codecs = new WindowsImageCodecs();
        byte[] jpeg = codecs.EncodeJpeg(SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3), Size, 90, ChromaSubsampling.Y444, MetadataCarry.None);
        var sink = new MemoryRasterSink();

        var result = codecs.Decode(jpeg, FileFormat.Jpeg, sink, CancellationToken.None);

        Assert.Equal(1, result.FrameCount);
        Assert.Equal(Size, sink.Size);
        Assert.Equal(Size.Height, sink.RowsWritten);
        Assert.True(result.MetadataCarrier.IsEmpty); // no EXIF or XMP in a freshly encoded JPEG
    }

    [Fact]
    public void Decode_Png_IsRefused()
    {
        using var codecs = new WindowsImageCodecs();
        Assert.Throws<CodecUnavailableException>(() => codecs.Decode([], FileFormat.Png, new MemoryRasterSink(), CancellationToken.None));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `WindowsImageCodecs`, `MetadataCarry` and `IImageCodecBackend` do not exist. (`SyntheticImage` and `MemoryRasterSink` are the Formats tests' helpers; add the usings `OpenAsyncTests.cs` uses if `using Darkraise.Imaging.Tests.Formats;` is not enough.)

- [ ] **Step 3: Write the interface**

`src/Darkraise.Imaging/Formats/IImageCodecBackend.cs`:

```csharp
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// The operating system's codecs for the formats the engine does not decode itself (JPEG, TIFF, GIF), set on
/// <see cref="EngineOptions.SystemCodecs"/>. Every member must be safe to call from any thread.
/// </summary>
public interface IImageCodecBackend
{
    IReadOnlySet<FileFormat> DecodeFormats { get; }

    IReadOnlySet<FileFormat> EncodeFormats { get; }

    /// <summary>Decodes frame 0 into <paramref name="sink"/> in source row order, passing the file's EXIF
    /// orientation to <see cref="IRasterSink.Begin"/>. Corrupt input throws <see cref="MalformedFileException"/>.</summary>
    SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct);

    byte[] EncodeJpeg(ReadOnlySpan<byte> pixels, SizeI size, int quality, ChromaSubsampling subsampling, MetadataCarry metadata);

    byte[] EncodeTiff(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format, TiffCompression compression, MetadataCarry metadata);

    bool IsHeifDecoderInstalled();
}

/// <summary>What a backend decode yields besides pixels. <see cref="MetadataCarrier"/> is opaque and only
/// meaningful to the backend that produced it.</summary>
public readonly record struct SystemDecodeResult(
    int FrameCount,
    byte[]? IccProfile,
    MetadataBlocks Blocks,
    ReadOnlyMemory<byte> MetadataCarrier
);

/// <summary>The metadata an encode carries: the source's opaque carrier, the export policy and the stored blocks.</summary>
public readonly record struct MetadataCarry(ReadOnlyMemory<byte> Carrier, MetadataPolicy Policy, MetadataBlocks Stored)
{
    public static MetadataCarry None => new(default, MetadataPolicy.StripAll, default);
}
```

Add `using` lines for `TileFormat` or `MetadataPolicy` only if the build asks.

- [ ] **Step 4: Write the Windows implementation**

`src/Darkraise.Imaging/Windows/WindowsImageCodecs.cs`. The HEIF probe moves here verbatim from `CodecRegistry.cs:336-377` (`HeifDecoderInstalled` and `TryCreateDecoder`), adapted to the instance factory; `CodecRegistry` keeps its copy until Task 7.

```csharp
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using WicNative = Darkraise.Imaging.Formats.Wic.Wic;

namespace Darkraise.Imaging.Windows;

/// <summary>JPEG, TIFF and GIF through Windows Imaging Component.</summary>
public sealed class WindowsImageCodecs : IImageCodecBackend, IDisposable
{
    private static readonly HashSet<FileFormat> Decodes = [FileFormat.Jpeg, FileFormat.Tiff, FileFormat.Gif];
    private static readonly HashSet<FileFormat> Encodes = [FileFormat.Jpeg, FileFormat.Tiff];

    private readonly Lazy<WicFactory> _factory = new(() => new WicFactory(), LazyThreadSafetyMode.ExecutionAndPublication);

    public IReadOnlySet<FileFormat> DecodeFormats => Decodes;

    public IReadOnlySet<FileFormat> EncodeFormats => Encodes;

    public SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (!Decodes.Contains(format))
            throw new CodecUnavailableException($"Windows Imaging Component is not used to decode {format}.");
        var decoder = new WicDecoder(_factory.Value);
        int frames = decoder.DecodeToSink(file, sink, ct, out byte[]? icc);
        return new SystemDecodeResult(frames, icc, ReadBlocks(decoder, file, format), ExtractCarrier(decoder, file, format));
    }

    public byte[] EncodeJpeg(ReadOnlySpan<byte> pixels, SizeI size, int quality, ChromaSubsampling subsampling, MetadataCarry metadata) =>
        new WicEncoder(_factory.Value).EncodeJpeg(
            pixels,
            size,
            quality,
            subsampling,
            metadata.Carrier.Span,
            metadata.Policy,
            metadata.Stored
        );

    public byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat format,
        TiffCompression compression,
        MetadataCarry metadata
    ) => new WicEncoder(_factory.Value).EncodeTiff(pixels, size, format, compression, metadata.Carrier.Span, metadata.Policy, metadata.Stored);

    // HEIC and AVIF share the HEIF container; WIC exposes no distinct AVIF GUID, so one HEIF-decoder probe
    // answers for both.
    public bool IsHeifDecoderInstalled()
    {
        try
        {
            return TryCreateDecoder(_factory.Value, WicNative.ContainerFormatHeif);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_factory.IsValueCreated)
            _factory.Value.Dispose();
    }

    // The source's EXIF and XMP as raw blocks, for the .dfp metadata entries. Best-effort: metadata must
    // never fail an open.
    private static MetadataBlocks ReadBlocks(WicDecoder decoder, ReadOnlySpan<byte> file, FileFormat format)
    {
        if (format is not (FileFormat.Jpeg or FileFormat.Tiff))
            return default;
        try
        {
            return decoder.ReadFrameMetadata(file, WicMetadataBlocks.Read);
        }
        catch (FileFormatException)
        {
            return default;
        }
    }

    // A 1x1 image in the source's own container whose only content is its metadata (FR-FILE-12). Only JPEG
    // and TIFF have a block grammar to lift from. The source is asked first because the carrier is never
    // byte-empty, so its size cannot say whether there was anything to carry.
    private ReadOnlyMemory<byte> ExtractCarrier(WicDecoder decoder, ReadOnlySpan<byte> file, FileFormat format)
    {
        Guid container = format switch
        {
            FileFormat.Jpeg => WicNative.ContainerFormatJpeg,
            FileFormat.Tiff => WicNative.ContainerFormatTiff,
            _ => Guid.Empty,
        };
        if (container == Guid.Empty)
            return default;
        try
        {
            if (!decoder.ReadFrameMetadata<bool>(file, WicMetadata.HasAnyBlocks))
                return default;
            return new WicEncoder(_factory.Value).ExtractMetadataCarrier(file, container);
        }
        catch (FileFormatException)
        {
            return default;
        }
    }

    private static bool TryCreateDecoder(WicFactory factory, Guid container)
    {
        IWICBitmapDecoder? decoder = null;
        try
        {
            int hr = factory.Factory.CreateDecoder(container, 0, out decoder);
            return hr >= 0 && decoder is not null;
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (decoder is not null)
                ((ComObject)(object)decoder).FinalRelease();
        }
    }
}
```

- [ ] **Step 5: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Windows`
Expected: `failed 0`; four tests pass.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/IImageCodecBackend.cs src/Darkraise.Imaging/Windows/WindowsImageCodecs.cs tests/Darkraise.Imaging.Tests/Windows/WindowsImageCodecsTests.cs
git add src/Darkraise.Imaging/Formats/IImageCodecBackend.cs src/Darkraise.Imaging/Windows tests/Darkraise.Imaging.Tests/Windows
git commit -m "feat(imaging): add the system codec backend seam"
```

---

### Task 6: Engine options carry the codec backend

**Files:**
- Create: `src/Darkraise.Imaging/Windows/WindowsImaging.cs`, `tests/Darkraise.Imaging.Testing/TestEngines.cs`
- Modify: `src/Darkraise.Imaging/EngineOptions.cs`, `src/Darkraise.Imaging/EngineRuntime.cs:42-57`, and every `EngineRuntime.Create(` call under `tests/Darkraise.Imaging.Tests`, `tests/Darkraise.Imaging.Editor.Tests`, `tests/Darkraise.Imaging.Editor.Testing` and `tests/Darkraise.Imaging.Benchmarks`
- Test: `tests/Darkraise.Imaging.Tests/Windows/WindowsImagingTests.cs`

**Interfaces:**
- Consumes: C5.
- Produces: C6 (codec part).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Imaging.Tests/Windows/WindowsImagingTests.cs`:

```csharp
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Windows;
using Xunit;

namespace Darkraise.Imaging.Tests.Windows;

public sealed class WindowsImagingTests
{
    [Fact]
    public void UseWindowsImaging_FillsTheCodecs_AndKeepsAHostChoice()
    {
        var filled = new EngineOptions().UseWindowsImaging();
        Assert.Same(WindowsImaging.Codecs, filled.SystemCodecs);

        using var own = new WindowsImageCodecs();
        var kept = new EngineOptions { SystemCodecs = own }.UseWindowsImaging();
        Assert.Same(own, kept.SystemCodecs);
    }

    [Fact]
    public async Task Runtime_ExposesTheOptionsCodecs()
    {
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Null(bare.SystemCodecs);

        await using var windows = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.UseWindowsImaging());
        Assert.Same(WindowsImaging.Codecs, windows.SystemCodecs);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `SystemCodecs`, `WindowsImaging` do not exist.

- [ ] **Step 3: Add the option, the runtime getter and `WindowsImaging`**

In `EngineOptions.cs` add after `Codecs`:

```csharp
    public Formats.IImageCodecBackend? SystemCodecs { get; init; } // JPEG/TIFF/GIF; null: those formats are unavailable
```

In `EngineRuntime.cs` add the property after `CodecPlugins`:

```csharp
    /// <summary>The system codecs the host supplied (JPEG, TIFF, GIF), or null when it supplied none.</summary>
    public Formats.IImageCodecBackend? SystemCodecs { get; }
```

and in the constructor, directly after `CodecPlugins = options.Codecs ?? [];`, add `SystemCodecs = options.SystemCodecs;`.

`src/Darkraise.Imaging/Windows/WindowsImaging.cs`:

```csharp
namespace Darkraise.Imaging.Windows;

/// <summary>The Windows backends, one per process, and the option that selects them.</summary>
public static class WindowsImaging
{
    private static readonly Lazy<WindowsImageCodecs> LazyCodecs = new(() => new WindowsImageCodecs());

    public static Formats.IImageCodecBackend Codecs => LazyCodecs.Value;

    /// <summary>Fills every backend the host left null with the Windows one.</summary>
    public static EngineOptions UseWindowsImaging(this EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with { SystemCodecs = options.SystemCodecs ?? Codecs };
    }
}
```

- [ ] **Step 4: Add `TestEngines`**

`tests/Darkraise.Imaging.Testing/TestEngines.cs`:

```csharp
using Darkraise.Imaging.Windows;

namespace Darkraise.Imaging.Testing;

/// <summary>Engines for tests: every backend the test did not set is the Windows one.</summary>
public static class TestEngines
{
    public static Formats.IImageCodecBackend Codecs => WindowsImaging.Codecs;

    public static EngineRuntime Create(EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EngineRuntime.Create(options.UseWindowsImaging());
    }
}
```

- [ ] **Step 5: Route every test engine through `TestEngines`**

Save as `$T/route-engines.py` and run `python "$T/route-engines.py"` from `FW`:

```python
import pathlib

ROOTS = [
    "tests/Darkraise.Imaging.Tests",
    "tests/Darkraise.Imaging.Editor.Tests",
    "tests/Darkraise.Imaging.Editor.Testing",
    "tests/Darkraise.Imaging.Benchmarks",
]
SKIP = {"WindowsImagingTests.cs"}
OLD = "EngineRuntime.Create("
NEW = "global::Darkraise.Imaging.Testing.TestEngines.Create("
changed = 0
for root in ROOTS:
    for path in pathlib.Path(root).rglob("*.cs"):
        if path.name in SKIP or "obj" in path.parts or "bin" in path.parts:
            continue
        raw = path.read_bytes()
        text = raw.decode("utf-8-sig")
        if OLD not in text:
            continue
        bom = raw.startswith(b"\xef\xbb\xbf")
        text = text.replace(OLD, NEW)
        path.write_bytes((b"\xef\xbb\xbf" if bom else b"") + text.encode("utf-8"))
        changed += 1
print(f"{changed} files changed")
```

Expected: about 150 files changed. Then `rg -n "EngineRuntime\.Create\(" tests -g '*.cs'` lists only `TestEngines.cs`, `WindowsImagingTests.cs` and lines that already read `TestEngines.Create(`.

- [ ] **Step 6: Build and run**

Run: `bash tools/build.sh "Darkraise Framework.slnx"` — expected `errors 0`. Then `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Windows Darkraise.Imaging.Tests.Runtime Darkraise.Imaging.Tests.Formats` and `bash tools/test-imaging.sh --project editor`.
Expected: `failed 0` (or baseline failures only).

- [ ] **Step 7: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs') src/Darkraise.Imaging/Windows/WindowsImaging.cs tests/Darkraise.Imaging.Testing/TestEngines.cs tests/Darkraise.Imaging.Tests/Windows/WindowsImagingTests.cs
git add -A src tests
git commit -m "feat(imaging): select system codecs on EngineOptions"
```

---

### Task 7: Open and probe through the system backend

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs:206-262,506-556,610-613`, `src/Darkraise.Imaging/Formats/CodecRegistry.cs:1-60,262-277,336-377`, `src/Darkraise.Imaging/Documents/DocumentManager.cs:29`
- Test: `tests/Darkraise.Imaging.Tests/Formats/SystemCodecOpenTests.cs`

**Interfaces:**
- Consumes: C3, C5, C6.
- Produces: C7.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/SystemCodecOpenTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class SystemCodecOpenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<string> WriteJpegAsync(int width, int height)
    {
        byte[] jpeg = TestEngines.Codecs.EncodeJpeg(
            SyntheticImage.Bgra8(width, height, seed: 5),
            new SizeI(width, height),
            90,
            ChromaSubsampling.Y444,
            MetadataCarry.None
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(path, jpeg, Ct);
        return path;
    }

    [Fact]
    public async Task OpenAsync_Jpeg_WithoutSystemCodecs_IsCodecUnavailable()
    {
        string path = await WriteJpegAsync(32, 16);
        try
        {
            await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
            await Assert.ThrowsAsync<CodecUnavailableException>(() => engine.Documents.OpenAsync(path, ct: Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_Jpeg_WithSystemCodecs_OpensThroughTheBackend()
    {
        string path = await WriteJpegAsync(32, 16);
        try
        {
            var counting = new CountingCodecs(TestEngines.Codecs);
            await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off, SystemCodecs = counting });
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            Assert.Equal(new SizeI(32, 16), result.Document.CurrentRevision.CanvasSize);
            Assert.Equal(1, counting.Decodes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_OrientedJpeg_BakesThroughTheSink()
    {
        const int w = 40;
        const int h = 24;
        byte[] jpeg;
        using (var factory = new Darkraise.Imaging.Formats.Wic.WicFactory())
            jpeg = new Darkraise.Imaging.Formats.Wic.WicEncoder(factory).EncodeWithOrientation(
                SyntheticImage.Bgra8(w, h, seed: 9),
                new SizeI(w, h),
                TileFormat.Bgra8,
                Darkraise.Imaging.Formats.Wic.Wic.ContainerFormatJpeg,
                6
            );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(path, jpeg, Ct);
        try
        {
            await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            var raster = Assert.IsType<RasterLayer>(result.Document.CurrentRevision.Root.Children[0]);
            Assert.Equal(new SizeI(h, w), raster.Surface.Size); // EXIF 6 is a quarter turn: dimensions swap

            // The same bytes decoded in source order, then turned by hand with EXIF 6's gather rule
            // (SurfaceIngest.OrientationTransform: transpose + flip-X): dest(dx, dy) = src(dy, destW-1-dx).
            var sink = new MemoryRasterSink();
            TestEngines.Codecs.Decode(jpeg, FileFormat.Jpeg, sink, Ct);
            Assert.Equal(6, sink.ExifOrientation);
            using var lease = raster.Surface.ReadTile(new TileIndex(0, 0));
            int destW = h;
            for (int dy = 0; dy < w; dy++)
            for (int dx = 0; dx < destW; dx++)
                Assert.Equal(sink.Pixel8At(dy, destW - 1 - dx), lease.Pixels.Slice(((dy * 256) + dx) * 4, 4).ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void QueryStoreCodecs_WithoutABackend_ReportsHeifNotInstalled()
    {
        var statuses = new CodecRegistry().QueryStoreCodecs();
        Assert.All(statuses, s => Assert.False(s.Installed));
    }

    [Fact]
    public void QueryStoreCodecs_AsksTheBackendAboutHeif()
    {
        bool expected = TestEngines.Codecs.IsHeifDecoderInstalled();
        var statuses = new CodecRegistry([], TestEngines.Codecs).QueryStoreCodecs();
        Assert.Equal(expected, statuses.Single(s => s.Format == FileFormat.Heic).Installed);
    }

    private sealed class CountingCodecs(IImageCodecBackend inner) : IImageCodecBackend
    {
        public int Decodes;

        public IReadOnlySet<FileFormat> DecodeFormats => inner.DecodeFormats;

        public IReadOnlySet<FileFormat> EncodeFormats => inner.EncodeFormats;

        public SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct)
        {
            Interlocked.Increment(ref Decodes);
            return inner.Decode(file, format, sink, ct);
        }

        public byte[] EncodeJpeg(ReadOnlySpan<byte> pixels, SizeI size, int quality, ChromaSubsampling subsampling, MetadataCarry metadata) =>
            inner.EncodeJpeg(pixels, size, quality, subsampling, metadata);

        public byte[] EncodeTiff(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format, TiffCompression compression, MetadataCarry metadata) =>
            inner.EncodeTiff(pixels, size, format, compression, metadata);

        public bool IsHeifDecoderInstalled() => inner.IsHeifDecoderInstalled();
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `CodecRegistry` has no `(plugins, systemCodecs)` constructor. (`RasterLayer` and `TileIndex` need the usings `ProfileCommandTests.cs` has for them.)

- [ ] **Step 3: Route `QueryStoreCodecs` through the backend**

In `CodecRegistry.cs`:
- add the field `private readonly IImageCodecBackend? _systemCodecs;`;
- change `public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)` into `public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins, IImageCodecBackend? systemCodecs)` (same body, plus `_systemCodecs = systemCodecs;`), and add `public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins) : this(plugins, null) { }`; `public CodecRegistry() : this([]) { }` stays;
- in `QueryStoreCodecs`, replace `bool heif = HeifDecoderInstalled();` with `bool heif = _systemCodecs?.IsHeifDecoderInstalled() ?? false;`, keep the comment above it, and delete the `[SuppressMessage("Performance", "CA1822" ...)]` attribute (the method now reads an instance field);
- delete `HeifDecoderInstalled` and `TryCreateDecoder` (now in `WindowsImageCodecs`), then remove each `using` and the `WicNative` alias the build reports as unused or that nothing references (`rg -n "WicNative|COMException|ComObject|SuppressMessage" src/Darkraise.Imaging/Formats/CodecRegistry.cs` must print nothing).

In `Documents/DocumentManager.cs:29` construct `Codecs = new Formats.CodecRegistry(runtime.CodecPlugins, runtime.SystemCodecs);`.

- [ ] **Step 4: Route JPEG, TIFF and GIF decode through the backend**

In `DocumentManager.Open.cs`:

Replace the availability check at the top of `DecodeToSurfaceAsync` with:

```csharp
            var plugin = Codecs.PluginFor(probe.Format, probe.PluginId);
            var system = _runtime.SystemCodecs;
            // PNG and BMP stay the engine's own even if a backend lists them (spec §3.4).
            bool systemDecodes = !IsWicDecodable(probe.Format) && system is not null && system.DecodeFormats.Contains(probe.Format);
            if (plugin is null && probe.Format != FileFormat.Psd && !IsWicDecodable(probe.Format) && !systemDecodes)
                throw new CodecUnavailableException($"No decoder is available for {probe.Format} in this build.");
```

Replace the final WIC block (`var decoded = _runtime.WicDecoder.Decode(...)` through its `return`) with:

```csharp
            if (systemDecodes)
            {
                Formats.DecodedImage image;
                TileDeltaSet systemDelta;
                SystemDecodeResult result;
                using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
                {
                    result = system!.Decode(bytes, probe.Format, sink, ct);
                    image = sink.Complete(out systemDelta);
                }
                return new HardenedDecode(
                    image with { IccProfile = result.IccProfile },
                    systemDelta,
                    result.FrameCount,
                    result.MetadataCarrier,
                    result.Blocks
                );
            }

            var decoded = _runtime.WicDecoder.Decode(bytes, _runtime.Store, out int frameCount, out var delta);
            return new HardenedDecode(decoded, delta, frameCount, default, ExtractBlocks(bytes, probe.Format));
```

Update the comment above `DecodeToSurfaceAsync` so its first sentence reads: WebP decodes through a registered codec plug-in, PSD through this build's own reader, JPEG/TIFF/GIF through the host's system codecs and PNG/BMP through the engine's WIC path.

Delete the method `ExtractMetadata` and the comment block directly above it (about lines 506-537; the backend owns the carrier now) — delete by method, not by line range, because `ExtractBlocks` follows immediately. In `ExtractBlocks`, change the guard to `if (format != FileFormat.Png) return default;` (JPEG and TIFF blocks come from the backend). Change `IsWicDecodable` to

```csharp
        // PNG and BMP stay on the engine's own WIC path; JPEG/TIFF/GIF go to EngineOptions.SystemCodecs.
        private static bool IsWicDecodable(FileFormat format) => format is FileFormat.Png or FileFormat.Bmp;
```

replacing its old comment.

- [ ] **Step 5: Fix registry tests that relied on the built-in HEIF probe**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats`
For each failing test that calls `QueryStoreCodecs()` on `new CodecRegistry()` or `new CodecRegistry(plugins)` and expects WIC's real HEIF answer, construct the registry as `new CodecRegistry(<same plugins or []>, TestEngines.Codecs)`. Change nothing else.
Expected after the fix: `failed 0` (or baseline failures only); the five new tests pass.

- [ ] **Step 6: Run the open-path shards and the oriented-JPEG check**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Documents Darkraise.Imaging.Tests.Recovery Darkraise.Imaging.Tests.Develop`
Expected: `failed 0` (or baseline failures only). Spec §10 item 8 (an EXIF-6 JPEG opens with the same pixels and swapped dimensions) is `OpenAsync_OrientedJpeg_BakesThroughTheSink`, run in Step 5.

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/DocumentManager.Open.cs src/Darkraise.Imaging/Formats/CodecRegistry.cs src/Darkraise.Imaging/Documents/DocumentManager.cs tests/Darkraise.Imaging.Tests/Formats/SystemCodecOpenTests.cs $(git diff --name-only -- 'tests/*.cs')
git add -A src/Darkraise.Imaging tests/Darkraise.Imaging.Tests
git commit -m "feat(imaging): open JPEG, TIFF, GIF via system codecs"
```

---

### Task 8: Export through the system backend

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Export/ExportService.cs:14-30,165-250`, `src/Darkraise.Imaging/EngineRuntime.cs:127-177`, `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs:53`, `tests/Darkraise.Imaging.Benchmarks/Rows/ExportEstimateBenchRow.cs:42-43`, `tests/Darkraise.Imaging.Tests/Formats/ExportServiceTests.cs` and the other test files that construct `ExportService`
- Test: `tests/Darkraise.Imaging.Tests/Formats/SystemCodecExportTests.cs`

**Interfaces:**
- Consumes: C5, C6.
- Produces: C8.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/SystemCodecExportTests.cs`:

```csharp
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class SystemCodecExportTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<Document> NewDocAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(32, 16), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Color(0xFF336699), Ct);

    [Fact]
    public async Task Export_Jpeg_WithoutSystemCodecs_IsCodecUnavailable()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await NewDocAsync(engine);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        try
        {
            await Assert.ThrowsAsync<CodecUnavailableException>(() =>
                engine.Export.ExportAsync(doc.CurrentRevision, path, new ExportSettings { Format = FileFormat.Jpeg, Options = new JpegOptions() }, null, Ct)
            );
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Export_Png_WithoutSystemCodecs_StillWorks()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await NewDocAsync(engine);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            await engine.Export.ExportAsync(doc.CurrentRevision, path, new ExportSettings { Format = FileFormat.Png, Options = new PngOptions() }, null, Ct);
            Assert.True(new FileInfo(path).Length > 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Runtime_Export_IsOneInstance()
    {
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Same(engine.Export, engine.Export);
    }
}
```

`ExportSettings`, `JpegOptions` and `PngOptions` construction: copy the exact form `ExportServiceTests.cs` uses (positional or `init`), keeping the format and option types written here.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `EngineRuntime.Export` does not exist.

- [ ] **Step 3: Give `ExportService` the backend**

In `ExportService.cs`, replace the primary constructor `public sealed class ExportService(WicEncoder encoder, ColorEngine color)` with an explicit one:

```csharp
public sealed class ExportService
{
    private readonly IImageCodecBackend? _systemCodecs;
    private readonly WicEncoder _png;
    private readonly ColorEngine _color;

    internal ExportService(IImageCodecBackend? systemCodecs, WicEncoder png, ColorEngine color)
    {
        ArgumentNullException.ThrowIfNull(png);
        ArgumentNullException.ThrowIfNull(color);
        _systemCodecs = systemCodecs;
        _png = png;
        _color = color;
    }
```

keeping `_estimateCache` and the rest of the body. Then:
- every `color.` becomes `_color.`;
- `encoder.EncodePng(` becomes `_png.EncodePng(`;
- in `EncodeJpeg`, replace the `return encoder.EncodeJpeg(...)` line with
  `return RequireSystem(FileFormat.Jpeg).EncodeJpeg(eightBit, size, j.Quality, j.Subsampling, new MetadataCarry(metadata, policy, stored));`
- in `EncodeTiff`, replace the `return encoder.EncodeTiff(...)` call with
  `return RequireSystem(FileFormat.Tiff).EncodeTiff(converted, size, dstWide ? TileFormat.Bgra16 : TileFormat.Bgra8, t.Compression, new MetadataCarry(metadata, policy, stored));`
- add

```csharp
    private IImageCodecBackend RequireSystem(FileFormat format) =>
        _systemCodecs is { } codecs && codecs.EncodeFormats.Contains(format)
            ? codecs
            : throw new CodecUnavailableException($"{format} export needs a system codec backend (EngineOptions.SystemCodecs).");
```

The JPEG/TIFF encode must still happen before any file is written, so a refused export leaves no file; check `ExportAsync` writes through `AtomicFile` only after the encode returns (it does today: `ExportService.cs:54`).

- [ ] **Step 4: Add `EngineRuntime.Export`**

In `EngineRuntime.cs`, next to `_clipboard`, add `private Formats.Export.ExportService? _export;` and the property:

```csharp
    /// <summary>The runtime's export pipeline: PNG through the engine, JPEG and TIFF through <see cref="SystemCodecs"/>.</summary>
    public Formats.Export.ExportService Export
    {
        get
        {
            if (_export is not null)
                return _export;
            lock (_wicGate)
                return _export ??= new Formats.Export.ExportService(SystemCodecs, new Formats.Wic.WicEncoder(FactoryLocked()), Color);
        }
    }
```

- [ ] **Step 5: Construct the save path's service with the backend**

In `DocumentManager.Save.cs:53` change `new ExportService(encoder, _runtime.Color)` to `new ExportService(_runtime.SystemCodecs, encoder, _runtime.Color)`.

- [ ] **Step 6: Fix the test constructions**

`Darkraise.Imaging.Benchmarks` is not a friend assembly, so it can no longer call the constructor: in `ExportEstimateBenchRow.cs:42-43` replace the `WicFactory`/`new ExportService(new WicEncoder(factory), engine.Color)` pair with `engine.Export` and delete the factory line (and `using Darkraise.Imaging.Formats.Wic;` if nothing else in the file uses it).

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
For each error at a `new ExportService(<encoder>, <color>)` in a test, change it to `new ExportService(TestEngines.Codecs, <encoder>, <color>)` (add `using Darkraise.Imaging.Testing;` if missing). Repeat until `errors 0`.

- [ ] **Step 7: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats Darkraise.Imaging.Tests.Recovery`
Expected: `failed 0` (or baseline failures only); `ExportGoldenTests` still match, the three new tests pass.

- [ ] **Step 8: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Export/ExportService.cs src/Darkraise.Imaging/EngineRuntime.cs src/Darkraise.Imaging/Formats/DocumentManager.Save.cs tests/Darkraise.Imaging.Tests/Formats/SystemCodecExportTests.cs $(git diff --name-only -- 'tests/*.cs')
git add -A src/Darkraise.Imaging tests/Darkraise.Imaging.Tests
git commit -m "feat(imaging): export JPEG and TIFF via system codecs"
```

---

### Task 9: Hosts stop constructing WIC

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs`, `tests/Darkraise.Imaging.Benchmarks/Rows/InpaintFillBenchRow.cs:104`, `tests/Darkraise.Imaging.Benchmarks/Rows/TransformPreviewBenchRow.cs:247`, `tests/Darkraise.Imaging.Benchmarks/Rows/OpenJpeg24BenchRow.cs:42`, `src/Darkraise.Imaging/Formats/Wic/WicFactory.cs:10`, `src/Darkraise.Imaging/Formats/Wic/WicEncoder.cs:37`, `src/Darkraise.Imaging/Formats/Wic/WicDecoder.cs:29`
- Test: the editor suite and a benchmark build

**Interfaces:**
- Consumes: C5, C6, C8.
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: The editor adapter uses the runtime's export**

In `ExportServiceAdapter.cs`: delete the `_factory` field, `using Darkraise.Imaging.Formats.Wic;`, and the `_factory` disposal in `Dispose`; set `_service = engine.Export;` in the constructor. Keep the `_disposed` field, its assignment in `Dispose`, and every check that reads it (darkfoto reads `_disposed` by reflection). If `Dispose` is then left with only `_disposed = true;`, keep it that way.

- [ ] **Step 2: Benchmarks encode JPEG through the backend**

In each benchmark row named under Files:
- a `new ExportService(new WicEncoder(...), engine.Color)` becomes `engine.Export`;
- a `new WicEncoder(factory).EncodeJpeg(pixels, size, quality, subsampling)` (or the same through a local `encoder`) becomes `WindowsImaging.Codecs.EncodeJpeg(pixels, size, quality, subsampling, MetadataCarry.None)`;
- the `using var factory = new WicFactory();` lines that then serve nothing are deleted, with `using Darkraise.Imaging.Formats.Wic;`; add `using Darkraise.Imaging.Formats;` and `using Darkraise.Imaging.Windows;` as needed.
Then `rg -n "WicFactory|WicEncoder|WicDecoder|Formats\.Wic" tests/Darkraise.Imaging.Benchmarks src/Darkraise.Imaging.Editor` prints nothing.

- [ ] **Step 3: Make the WIC classes internal**

Change `public sealed class WicFactory`, `public sealed class WicEncoder` and `public sealed class WicDecoder` to `internal sealed class`. `Darkraise.Imaging.Tests` and `Darkraise.Imaging.Testing` keep access through `InternalsVisibleTo`.

- [ ] **Step 4: Build everything and run the editor suite**

Run: `bash tools/build.sh "Darkraise Framework.slnx"` — expected `errors 0` (CS0051/CS0053 inconsistent-accessibility errors mean a public member still exposes a WIC type: report it, do not make the class public again). Then `bash tools/test-imaging.sh --project editor` — expected `failed 0` (or baseline failures only). Then `timeout 1200 dotnet build tests/Darkraise.Imaging.Benchmarks.Runner/Darkraise.Imaging.Benchmarks.Runner.csproj -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'` — expected: prints nothing; then `dotnet build-server shutdown`.

- [ ] **Step 5: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs')
git add -A src tests/Darkraise.Imaging.Benchmarks
git commit -m "refactor(imaging): hide WIC behind the codec seam"
```

---

### Task 10: The text backend

**Files:**
- Create: `src/Darkraise.Imaging/Text/ITextBackend.cs`, `src/Darkraise.Imaging/Windows/DirectWriteTextBackend.cs`
- Test: `tests/Darkraise.Imaging.Tests/Windows/DirectWriteTextBackendTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: C9.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Imaging.Tests/Windows/DirectWriteTextBackendTests.cs` — the parity oracle is today's `TextParametricContent`, which Task 12 rewrites on top of this backend:

```csharp
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tests.Text;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Windows;
using Xunit;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Windows;

[SystemFontDependent]
public sealed class DirectWriteTextBackendTests
{
    private static TextContent Point() =>
        new()
        {
            Kind = TextKind.Point,
            Text = "Hǵ Å",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                Style = FontStyle.Normal,
                SizePt = 48,
                Color = new ColorRgba(220, 40, 40, 255),
                Alignment = TextAlignment.Left,
            },
            Anchor = new PointD(8, 8),
        };

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    public void RasterizeToBuffer_MatchesTextParametricContent(double scale)
    {
        var region = new RectI(0, 0, 256, 128);
        var expected = new byte[region.Width * region.Height * 4];
        var actual = new byte[expected.Length];

        using (var content = new TextParametricContent(Point()))
            ((IBufferParametricContent)content).RasterizeToBuffer(region, scale, expected, TileFormat.Bgra8, CancellationToken.None);
        using (var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi))
            layout.RasterizeToBuffer(region, scale, actual, TileFormat.Bgra8, CancellationToken.None);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Metrics_PlusAnchor_IsTheContentBounds()
    {
        using var content = new TextParametricContent(Point());
        using var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi);
        var m = layout.Metrics;
        Assert.Equal(content.ContentBoundsDoc, new RectD(8 + m.X, 8 + m.Y, m.Width, m.Height));
    }

    [Fact]
    public void HitTesting_RoundTripsACaret()
    {
        using var layout = new DirectWriteTextBackend().CreateLayout(Point(), TextParametricContent.DefaultPpi);
        var bounds = layout.ClusterBoundaries();
        Assert.Equal(0, bounds[0]);
        Assert.Equal(Point().Text.Length, bounds[^1]);

        var caret = layout.HitTestTextPosition(1);
        Assert.True(caret.Height > 0);
        Assert.Equal(1, layout.HitTestPoint(caret.X + 0.01f, caret.Y + (caret.Height / 2)));
        Assert.NotEmpty(layout.HitTestTextRange(0, 2));
    }
}
```

If `RectI`, `RectD` or `PointD` construction differs (for example `RectD` has no four-double constructor), use the forms `TextParametricContent.cs` uses.

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `DirectWriteTextBackend` does not exist.

- [ ] **Step 3: Write the interfaces**

`src/Darkraise.Imaging/Text/ITextBackend.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Text;

/// <summary>Lays text out for the engine, set on <see cref="EngineOptions.Text"/>. Must be safe to call from
/// any thread; each layout it returns is used from one thread at a time.</summary>
public interface ITextBackend
{
    ITextLayout CreateLayout(TextContent content, double ppi);
}

/// <summary>One laid-out <see cref="TextContent"/>. Metrics and hit-testing are in layout space: the origin is
/// the content's draw origin, before its <c>Anchor</c> and <c>Transform</c>.</summary>
public interface ITextLayout : IDisposable
{
    RectD Metrics { get; }

    /// <summary>Every grapheme-cluster boundary as a UTF-16 offset, from 0 to the text's length.</summary>
    ImmutableArray<int> ClusterBoundaries();

    /// <summary>The caret index nearest the layout-space point.</summary>
    int HitTestPoint(float x, float y);

    TextCaretMetrics HitTestTextPosition(int position);

    ImmutableArray<RectD> HitTestTextRange(int start, int length);

    /// <summary>Same contract as <see cref="IParametricContent.Rasterize"/>, in document space.</summary>
    void Rasterize(in ContentRasterRequest request);

    /// <summary>Same contract as <see cref="IBufferParametricContent.RasterizeToBuffer"/>.</summary>
    void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct);
}

public readonly record struct TextCaretMetrics(float X, float Y, float Height);
```

Add a using for `TileFormat` if the build asks.

- [ ] **Step 4: Write the DirectWrite implementation**

`src/Darkraise.Imaging/Windows/DirectWriteTextBackend.cs`. The rasterizing and transform code is copied from `Text/TextParametricContent.cs` (`Rasterize`, `RasterizeToBuffer`, `BuildRenderer`, `ResolveTransform`, `CreateFactory`) and the hit-testing from `Text/TextEditSession.cs` (`ClusterBoundaries`, the `HitTestPoint`/`HitTestTextPosition` idioms, `SelectionRects`), with layout-space results:

```csharp
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Interop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Windows;

/// <summary>Text layout and glyph rasterizing through DirectWrite.</summary>
public sealed class DirectWriteTextBackend : ITextBackend
{
    public ITextLayout CreateLayout(TextContent content, double ppi)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new DirectWriteTextLayout(content, ppi);
    }
}

// Owns a private engine IDWriteFactory per layout (NFR-18: never shares darkraise's), as TextParametricContent
// did per instance, so a composite builds exactly as many factories as before.
internal sealed class DirectWriteTextLayout : ITextLayout
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private readonly TextContent _content;
    private readonly IDWriteFactory _factory;
    private readonly IDWriteTextLayout _layout;
    private bool _disposed;

    internal DirectWriteTextLayout(TextContent content, double ppi)
    {
        _content = content;
        _factory = CreateFactory();
        try
        {
            _layout = new TextLayoutBuilder(_factory).Build(content, ppi);
        }
        catch
        {
            ((ComObject)(object)_factory).FinalRelease();
            throw;
        }
    }

    public RectD Metrics
    {
        get
        {
            Marshal.ThrowExceptionForHR(_layout.GetMetrics(out var m));
            return new RectD(m.Left, m.Top, m.Width, m.Height);
        }
    }

    public unsafe ImmutableArray<int> ClusterBoundaries()
    {
        _layout.GetClusterMetrics(null, 0, out uint count); // probe: sets count, returns insufficient-buffer
        if (count == 0)
            return [0];
        var metrics = new DWriteClusterMetrics[count];
        fixed (DWriteClusterMetrics* p = metrics)
            Marshal.ThrowExceptionForHR(_layout.GetClusterMetrics(p, count, out count));
        var bounds = new int[count + 1];
        int pos = 0;
        for (int i = 0; i < count; i++)
        {
            bounds[i] = pos;
            pos += metrics[i].Length;
        }
        bounds[count] = pos;
        return ImmutableArray.Create(bounds);
    }

    public int HitTestPoint(float x, float y)
    {
        Marshal.ThrowExceptionForHR(_layout.HitTestPoint(x, y, out int trailing, out _, out var hit));
        return (int)hit.TextPosition + (trailing != 0 ? (int)hit.Length : 0);
    }

    public TextCaretMetrics HitTestTextPosition(int position)
    {
        Marshal.ThrowExceptionForHR(_layout.HitTestTextPosition((uint)position, 0, out float x, out float y, out var m));
        return new TextCaretMetrics(x, y, m.Height);
    }

    // Two-call DirectWrite idiom: probe with a null buffer for the visual-range count, then re-query into a
    // right-sized buffer.
    public unsafe ImmutableArray<RectD> HitTestTextRange(int start, int length)
    {
        _layout.HitTestTextRange((uint)start, (uint)length, 0f, 0f, null, 0, out uint actual);
        if (actual == 0)
            return ImmutableArray<RectD>.Empty;
        var buffer = new DWriteHitTestMetrics[actual];
        fixed (DWriteHitTestMetrics* p = buffer)
            Marshal.ThrowExceptionForHR(_layout.HitTestTextRange((uint)start, (uint)length, 0f, 0f, p, actual, out actual));
        var rects = ImmutableArray.CreateBuilder<RectD>((int)actual);
        for (int i = 0; i < actual; i++)
        {
            var h = buffer[i];
            rects.Add(new RectD(h.Left, h.Top, h.Width, h.Height));
        }
        return rects.ToImmutable();
    }

    public void Rasterize(in ContentRasterRequest request)
    {
        request.Ct.ThrowIfCancellationRequested();
        Draw().RenderInto(_factory, _content.Style.Color, ResolveTransform(request.Scale), request);
    }

    public void RasterizeToBuffer(RectI region, double scale, Span<byte> dest, TileFormat format, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;
        Draw().RenderIntoBuffer(_factory, _content.Style.Color, ResolveTransform(scale), region, dest, format);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ((ComObject)(object)_layout).FinalRelease();
        ((ComObject)(object)_factory).FinalRelease();
    }

    private GlyphRasterizer Draw()
    {
        var renderer = new GlyphRasterizer();
        Marshal.ThrowExceptionForHR(_layout.Draw(0, renderer, (float)_content.Anchor.X, (float)_content.Anchor.Y));
        return renderer;
    }

    // Null for the canonical scale-1.0 / identity path (baseline origins are already document pixels);
    // otherwise content-transform composed with the requested scale (transposed to DWRITE_MATRIX's row
    // convention).
    private DWriteMatrix? ResolveTransform(double scale)
    {
        var t = _content.Transform;
        if (scale == 1.0 && t == Matrix3x2D.Identity)
            return null;
        var m = Matrix3x2D.Scale(scale, scale) * t;
        return new DWriteMatrix
        {
            M11 = (float)m.M11,
            M12 = (float)m.M21,
            M21 = (float)m.M12,
            M22 = (float)m.M22,
            Dx = (float)m.Tx,
            Dy = (float)m.Ty,
        };
    }

    private static IDWriteFactory CreateFactory()
    {
        int hr = DWrite.DWriteCreateFactory(DWrite.FactoryType.Shared, typeof(IDWriteFactory).GUID, out nint factoryPtr);
        Marshal.ThrowExceptionForHR(hr);
        var factory = (IDWriteFactory)ComWrappers.GetOrCreateObjectForComInstance(factoryPtr, CreateObjectFlags.UniqueInstance);
        Marshal.Release(factoryPtr);
        return factory;
    }
}
```

If `RenderInto`/`RenderIntoBuffer` take their arguments in a different order than `TextParametricContent.cs:57,82` passes them, copy those two call lines exactly.

- [ ] **Step 5: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Windows Darkraise.Imaging.Tests.Text`
Expected: `failed 0`; the four new tests pass (`RasterizeToBuffer_MatchesTextParametricContent` byte-for-byte).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Text/ITextBackend.cs src/Darkraise.Imaging/Windows/DirectWriteTextBackend.cs tests/Darkraise.Imaging.Tests/Windows/DirectWriteTextBackendTests.cs
git add src/Darkraise.Imaging/Text/ITextBackend.cs src/Darkraise.Imaging/Windows/DirectWriteTextBackend.cs tests/Darkraise.Imaging.Tests/Windows/DirectWriteTextBackendTests.cs
git commit -m "feat(imaging): add the text backend seam"
```

---

### Task 11: Engine options carry the text backend

**Files:**
- Modify: `src/Darkraise.Imaging/EngineOptions.cs`, `src/Darkraise.Imaging/EngineRuntime.cs`, `src/Darkraise.Imaging/Windows/WindowsImaging.cs`, `tests/Darkraise.Imaging.Testing/TestEngines.cs`
- Test: `tests/Darkraise.Imaging.Tests/Windows/WindowsImagingTests.cs`

**Interfaces:**
- Consumes: C6, C9.
- Produces: C6 (text part).

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the failing test**

Append to `WindowsImagingTests`:

```csharp
    [Fact]
    public async Task UseWindowsImaging_FillsText_AndTheRuntimeReportsIt()
    {
        Assert.Same(WindowsImaging.Text, new EngineOptions().UseWindowsImaging().Text);

        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Null(bare.Text);
        Assert.False(bare.SupportsText);

        await using var windows = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.UseWindowsImaging());
        Assert.Same(WindowsImaging.Text, windows.Text);
        Assert.True(windows.SupportsText);
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `EngineOptions.Text` does not exist.

- [ ] **Step 3: Implement**

`EngineOptions.cs`, after `SystemCodecs`: `public Text.ITextBackend? Text { get; init; } // null: text layers draw nothing and cannot be edited`.

`EngineRuntime.cs`, after `SystemCodecs`:

```csharp
    /// <summary>The text backend the host supplied, or null when it supplied none.</summary>
    public Text.ITextBackend? Text { get; }

    /// <summary>Whether text layers render and can be edited in this runtime.</summary>
    public bool SupportsText => Text is not null;
```

and in the constructor after `SystemCodecs = options.SystemCodecs;`: `Text = options.Text;`.

`WindowsImaging.cs`: add `private static readonly Lazy<DirectWriteTextBackend> LazyText = new(() => new DirectWriteTextBackend());`, `public static Text.ITextBackend Text => LazyText.Value;`, and change the `with` to `options with { SystemCodecs = options.SystemCodecs ?? Codecs, Text = options.Text ?? Text }`.

`TestEngines.cs`: add `public static Text.ITextBackend Text => WindowsImaging.Text;`.

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Windows`
Expected: `failed 0`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/EngineOptions.cs src/Darkraise.Imaging/EngineRuntime.cs src/Darkraise.Imaging/Windows/WindowsImaging.cs tests/Darkraise.Imaging.Testing/TestEngines.cs tests/Darkraise.Imaging.Tests/Windows/WindowsImagingTests.cs
git add src/Darkraise.Imaging tests/Darkraise.Imaging.Testing tests/Darkraise.Imaging.Tests/Windows
git commit -m "feat(imaging): select the text backend on options"
```

---

### Task 12: Text content draws through the backend

**Files:**
- Modify: `src/Darkraise.Imaging/Text/TextParametricContent.cs`
- Test: `tests/Darkraise.Imaging.Tests/Text/TextRenderTests.cs` (unchanged; its goldens are the check)

**Interfaces:**
- Consumes: C6, C9.
- Produces: C10 (`TextParametricContent` with its interim default).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 2 = 3

- [ ] **Step 1: Rewrite `TextParametricContent` over a backend**

Replace the whole file with the version below. Until Task 15 a null backend falls back to the Windows one, so no caller changes and every raster stays identical:

```csharp
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Text;

// Adapts a TextContent to the IParametricContent seam (doc 07) through the runtime's text backend.
// ContentBoundsDoc comes from the layout metrics in document pixels; each Rasterize lays the text out afresh
// and writes straight RGBA into request.Target — the caller owns the writer's delta/publication. No raster
// caching lives here: doc 01's compositor owns the per-(ContentVersion, scale) cache; ContentVersion is
// exposed for that key.
public sealed class TextParametricContent : IParametricContent, IBufferParametricContent, IDisposable
{
    public const double DefaultPpi = 96.0;

    private readonly TextContent _content;
    private readonly double _ppi;
    private readonly ITextBackend _text;
    private readonly int _contentVersion;
    private readonly Lock _boundsGate = new();
    private RectD? _bounds;

    public TextParametricContent(TextContent content, double ppi = DefaultPpi, ITextBackend? text = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        _ppi = ppi;
        _text = text ?? Windows.WindowsImaging.Text;
        _contentVersion = content.GetHashCode();
    }

    // A cache token for doc 01's per-(ContentVersion, scale) raster cache; changes when the content does.
    public int ContentVersion => _contentVersion;

    public RectD ContentBoundsDoc
    {
        get
        {
            lock (_boundsGate)
            {
                _bounds ??= ComputeBounds();
                return _bounds.Value;
            }
        }
    }

    public void Rasterize(in ContentRasterRequest request)
    {
        request.Ct.ThrowIfCancellationRequested();
        using var layout = _text.CreateLayout(_content, _ppi);
        layout.Rasterize(request);
    }

    // Read-only compositor sink (doc 07 buffer seam): rasterize straight BGRA into a caller-owned dense
    // region-local buffer, no SurfaceWriter. Same layout/draw path as Rasterize, so it is byte-identical.
    void IBufferParametricContent.RasterizeToBuffer(
        RectI region,
        double scale,
        Span<byte> dest,
        TileFormat format,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;
        using var layout = _text.CreateLayout(_content, _ppi);
        layout.RasterizeToBuffer(region, scale, dest, format, ct);
    }

    private RectD ComputeBounds()
    {
        using var layout = _text.CreateLayout(_content, _ppi);
        var m = layout.Metrics;
        return new RectD(_content.Anchor.X + m.X, _content.Anchor.Y + m.Y, m.Width, m.Height);
    }

    public void Dispose() { }
}
```

Keep `IDisposable` (callers `using` it). If `RectD`'s members are named `Left`/`Top` rather than `X`/`Y`, use those. If the analyzers reject the empty `Dispose`, add `GC.SuppressFinalize(this);` inside it.

- [ ] **Step 2: Run the text and compositing goldens**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Text Darkraise.Imaging.Tests.Compositing Darkraise.Imaging.Tests.Transforms Darkraise.Imaging.Tests.Windows`
Expected: `failed 0` (or baseline failures only). `DirectWriteTextBackendTests.RasterizeToBuffer_MatchesTextParametricContent` now compares the backend with itself and still passes; `TextRenderTests` goldens are the real check.

- [ ] **Step 3: Commit**

```bash
csharpier format src/Darkraise.Imaging/Text/TextParametricContent.cs
git add src/Darkraise.Imaging/Text/TextParametricContent.cs
git commit -m "refactor(imaging): draw text content via the backend"
```

---

### Task 13: Compositing carries the text backend

**Files:**
- Modify: `src/Darkraise.Imaging/Compositing/LayerCompositor.cs:18,305,536,565`, `src/Darkraise.Imaging/Compositing/LayerTreeCompositeProvider.cs:7-11`, `src/Darkraise.Imaging/Compositing/CompositeSampler.cs:47,77`, `src/Darkraise.Imaging/Compositing/SubtreeRasterizer.cs:30`, `src/Darkraise.Imaging/Documents/CommandContext.cs:36-72`, `src/Darkraise.Imaging/Documents/Document.cs:515,786`, `src/Darkraise.Imaging/Transforms/TransformGeometry.cs:133-190`, `src/Darkraise.Imaging/Transforms/LayerHitTest.cs:14-70`
- Test: `tests/Darkraise.Imaging.Tests/Compositing/TextBackendThreadingTests.cs`

**Interfaces:**
- Consumes: C10 (Task 12's content).
- Produces: C10 (signatures with `= null` defaults, except `CommandContext`, which takes its final form here).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

`tests/Darkraise.Imaging.Tests/Compositing/TextBackendThreadingTests.cs` — a recording backend proves the compositor hands text to the backend it was given:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class TextBackendThreadingTests
{
    [Fact]
    public void LayerCompositor_LaysTextOutWithItsBackend()
    {
        var recording = new RecordingText(TestEngines.Text);
        var size = new SizeI(64, 32);
        var layer = new TextLayer(
            new LayerCommon(new LayerId(2), "t", true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0),
            new TextContent
            {
                Kind = TextKind.Point,
                Text = "A",
                Style = new TextStyle { FontFamily = "Segoe UI", SizePt = 12, Color = new ColorRgba(0, 0, 0, 255) },
                Anchor = new PointD(4, 20),
            }
        );
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(-1),
            size,
            72,
            DepthMath.FromTileFormat(TileFormat.Bgra8),
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size).WithChildren([layer])
        );

        new LayerCompositor(TileFormat.Bgra8, recording).CompositeRootTile(
            revision,
            new TileIndex(0, 0),
            new byte[TileFormat.TileSize * TileFormat.TileSize * 4]
        );

        Assert.True(recording.Layouts > 0);
    }

    [Fact]
    public void TopmostAt_And_GetContentBounds_AcceptABackend()
    {
        var bounds = typeof(Darkraise.Imaging.Transforms.TransformGeometry).GetMethod("GetContentBounds")!;
        Assert.Contains(bounds.GetParameters(), p => p.ParameterType == typeof(ITextBackend));
        var hit = typeof(Darkraise.Imaging.Transforms.LayerHitTest).GetMethod("TopmostAt")!;
        Assert.Contains(hit.GetParameters(), p => p.ParameterType == typeof(ITextBackend));
    }

    internal sealed class RecordingText(ITextBackend inner) : ITextBackend
    {
        public int Layouts;

        public ITextLayout CreateLayout(TextContent content, double ppi)
        {
            Interlocked.Increment(ref Layouts);
            return inner.CreateLayout(content, ppi);
        }
    }
}
```

Add the usings `TextLayer`, `LayerCommon`, `BlendMode`, `LayerLocks`, `LayerEffectStack`, `DocumentRevision`, `RevisionId`, `GroupLayer`, `DepthMath`, `ColorRgba`, `ColorProfileId` and `TileIndex` need, copying them from `src/Darkraise.Imaging/Compositing/SubtreeRasterizer.cs` and `tests/Darkraise.Imaging.Tests/Color/ProfileCommandTests.cs`; the revision is built exactly as `SubtreeRasterizer.cs:20-27` builds its scratch revision.

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `LayerCompositor` takes one argument.

- [ ] **Step 3: Thread the backend through the compositor**

- `LayerCompositor.cs:18`: `public sealed class LayerCompositor(TileFormat docFormat, ITextBackend? text = null)`; at lines 305, 536 and 565 change `new TextParametricContent(Content(t, t.Content, w), w.Ppi)` to `new TextParametricContent(Content(t, t.Content, w), w.Ppi, text)`. Add `using Darkraise.Imaging.Text;` if needed.
- `LayerTreeCompositeProvider.cs`: add `public LayerTreeCompositeProvider(ITextBackend? text = null) => _text = text;`, the field `private readonly ITextBackend? _text;`, and `For` builds `new LayerCompositor(f, _text)`.
- `CompositeSampler.cs:47`: `internal CompositeSampler(Compositor compositor, ITextBackend? text = null)` storing `_text`; line 77 builds `new LayerCompositor(f, _text)`.
- `CommandContext.cs`: add `internal ITextBackend? Text { get; }` and the constructor parameter `ITextBackend? text` directly after `color` (before `progress`; `isPreview` stays last with its default), assigned to it — the final C10 signature, with no interim default. In `Document.cs:515` and `Document.cs:786` pass `_runtime.Text` in that position; any test that constructs a `CommandContext` passes `TestEngines.Text` there.
- `SubtreeRasterizer.cs:30`: `new LayerCompositor(template.Format, ctx.Text)`.
- `TransformGeometry.cs`: `GetContentBounds(DocumentRevision revision, ImmutableArray<LayerId> targets, ITextBackend? text = null)`; pass `text` into `AccumulateContentBounds` (new parameter after `ppi`) and on into `ParametricInkBounds(node, ppi, text)`; `ParametricInkBounds(LayerNode node, double ppi, ITextBackend? text)` builds `new TextParametricContent(text.Content, ppi, text)` — rename the pattern variable `text` in `case TextLayer text` to `textLayer` to avoid the clash.
- `LayerHitTest.cs`: `TopmostAt(DocumentRevision revision, PointD documentPoint, ITextBackend? text = null, byte alphaThreshold = 1)`; pass `text` through `HitChildren` and `HitNode` (new parameter after `ppi`) to `TransformGeometry.ParametricInkBounds(node, ppi, text)`.

- [ ] **Step 4: Fix callers that passed a threshold positionally**

Run: `bash tools/build.sh "Darkraise Framework.slnx"`
For each error at a `TopmostAt(rev, point, <threshold>)` call, write the threshold as a named argument: `TopmostAt(rev, point, alphaThreshold: <threshold>)`. Repeat until `errors 0`.

- [ ] **Step 5: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Compositing Darkraise.Imaging.Tests.Transforms Darkraise.Imaging.Tests.Documents` and `bash tools/test-imaging.sh --project editor`
Expected: `failed 0` (or baseline failures only).

- [ ] **Step 6: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs') tests/Darkraise.Imaging.Tests/Compositing/TextBackendThreadingTests.cs
git add -A src tests
git commit -m "refactor(imaging): thread the text backend to compositing"
```

---

### Task 14: Owners pass the runtime's text backend

**Files:**
- Modify: `src/Darkraise.Imaging/Documents/Document.cs:139,162,278-279`, `src/Darkraise.Imaging/Documents/DocumentTransform.cs:20`, `src/Darkraise.Imaging/Recovery/RecoveryManager.cs:367-368`, `src/Darkraise.Imaging/Selections/RegionGrow.cs:55-62`, `src/Darkraise.Imaging/Selections/Commands/WandSelectCommand.cs:53`, `src/Darkraise.Imaging/Ops/Paint/Commands/FillCommands.cs:83`, `src/Darkraise.Imaging/Formats/Export/ExportService.cs` (constructor, `:338-339`), `src/Darkraise.Imaging/Formats/Clipboard/ClipboardCodec.cs:63-72,157-158`, `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs:44-56,101-103`, `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs:53-56`, `src/Darkraise.Imaging/EngineRuntime.cs` (`Clipboard`, `Export`), `src/Darkraise.Imaging/Transforms/TransformSession.cs:132,165`, `src/Darkraise.Imaging/Transforms/PerTypeTransform.cs:247`, `src/Darkraise.Imaging.Editor/Ports/DocumentTransformAdapters.cs:13,69,76`, `src/Darkraise.Imaging.Editor/Ports/EngineAdapters.cs:132`
- Test: `tests/Darkraise.Imaging.Tests/Compositing/TextBackendThreadingTests.cs`

**Interfaces:**
- Consumes: C6, C8, C10.
- Produces: C8 (text parameter), C10 (`DocumentTransformPort`).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Append to `TextBackendThreadingTests`:

```csharp
    [Fact]
    public async Task Document_Composite_UsesTheRuntimesBackend()
    {
        var recording = new RecordingText(TestEngines.Text);
        await using var engine = TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off, Text = recording }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 32),
            72,
            Darkraise.Imaging.Documents.ColorDepth.Bpc8,
            Darkraise.Imaging.Color.ColorProfileId.SRgb,
            Darkraise.Imaging.Documents.BackgroundFill.Color(0xFFFFFFFF),
            TestContext.Current.CancellationToken
        );
        var text = new TextContent
        {
            Kind = TextKind.Point,
            Text = "A",
            Style = new TextStyle { FontFamily = "Segoe UI", SizePt = 12, Color = new ColorRgba(0, 0, 0, 255) },
            Anchor = new PointD(4, 20),
        };
        await doc.ExecuteAsync(
            new Darkraise.Imaging.Documents.AddLayerCommand(
                new Darkraise.Imaging.Documents.TextLayer(
                    new Darkraise.Imaging.Documents.LayerCommon(
                        new Darkraise.Imaging.Documents.LayerId(99), "t", true, 1f, 1f,
                        Darkraise.Imaging.Documents.BlendMode.Normal, Darkraise.Imaging.Documents.LayerLocks.None,
                        false, null, Darkraise.Imaging.Documents.LayerEffectStack.Empty, 0),
                    text),
                Darkraise.Imaging.Documents.LayerInsertion.AboveTop),
            null,
            TestContext.Current.CancellationToken
        );
        int before = recording.Layouts;

        _ = engine.Export.FlattenToRgba8(doc.CurrentRevision, TestContext.Current.CancellationToken);

        Assert.True(recording.Layouts > before);
    }
```

`GpuMode` is in `Darkraise.Imaging` and `ColorRgba` in `Darkraise.Imaging.Primitives`. Fix the namespaces of `AddLayerCommand` and `LayerInsertion` (`Darkraise.Imaging.Documents.Commands`), `BlendMode`, `ColorDepth` and `BackgroundFill` to the ones `tests/Darkraise.Imaging.Tests/Color/ProfileCommandTests.cs` imports, and prefer `using` lines over the qualified names written here.

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Compositing`
Expected: `Document_Composite_UsesTheRuntimesBackend` FAILS — the export composite still uses the fallback, so `recording.Layouts` does not grow.

- [ ] **Step 3: Pass the runtime's backend at every owner**

- `Document.cs:139`: the field `_layerTree` becomes `private readonly Compositing.LayerTreeCompositeProvider _layerTree;`, assigned `new(_runtime.Text)` in the constructor after `_runtime` is set. `Document.cs:162`: `new Compositing.CompositeSampler(Compositor, _runtime.Text)`. `Document.cs:278-279`: `new Compositing.LayerTreeCompositeProvider(_runtime.Text)` and `new Compositing.CompositeSampler(cloneCompositor, _runtime.Text)`.
- `RecoveryManager.cs:367-368`: `new LayerTreeCompositeProvider(_runtime.Text)` and `new CompositeSampler(compositor, _runtime.Text)`.
- `RegionGrow.cs`: `CompositeWandSource(DocumentRevision revision, TileStore store, ITextBackend? text, CancellationToken ct)` builds `new LayerTreeCompositeProvider(text)` and `new CompositeSampler(_compositor, text)`; `WandSelectCommand.cs:53` and `FillCommands.cs:83` pass `ctx.Text` before `ctx.Cancellation`.
- `ExportService`: append `ITextBackend? text` to the internal constructor, store `_text`, make `FlattenComposite` (`ExportService.cs:323`, today `private static`) an instance method so it can read `_text`, and at `:338-339` build `new LayerTreeCompositeProvider(_text)` and `new CompositeSampler(compositor, _text)`. `EngineRuntime.Export` passes `Text`; `DocumentManager.Save.cs:53` passes `_runtime.Text`; test constructions from Task 8 pass `TestEngines.Text` (build errors list them).
- `ClipboardCodec`: append `ITextBackend? text` to the internal constructor, store `_text`, and at `:157-158` build `new LayerTreeCompositeProvider(_text)` and `new CompositeSampler(compositor, _text)`. `EngineRuntime.Clipboard` passes `Text`; test constructions pass `TestEngines.Text`.
- `DfpWriter`: append `ITextBackend? text` to the constructor, store `_text`, and at `:101-103` build `new LayerTreeCompositeProvider(_text)` and `new CompositeSampler(compositor, _text)`. `DocumentManager.Save.cs:56` passes `_runtime.Text`; test constructions pass `TestEngines.Text`.
- `TransformSession.cs:132`: `TransformHandler.Create(DocumentRevision baseline, TransformDescriptor desc, TileStore store, ITextBackend? text)`; line 165 calls `TransformGeometry.GetContentBounds(baseline, lt.Ids, text)`; its one caller, `Documents/DocumentTransform.cs:20`, passes `_runtime.Text` as the new last argument. `PerTypeTransform.cs:247`: `GetContentBounds(ctx.Revision, targets, ctx.Text)`.
- Editor: `DocumentTransformPort(Document document, ITextBackend? text)`; line 69 passes `text` to `GetContentBounds`, line 76 to `TopmostAt(_document.CurrentRevision, documentPoint, text)`. `EngineAdapters.cs:132`: `new DocumentTransformPort(document, engine.Text)`; editor tests constructing `DocumentTransformPort` pass `TestEngines.Text`.

Then `rg -n "LayerTreeCompositeProvider\(\)|CompositeSampler\([A-Za-z_]+\)|TransformHandler\.Create\([^)]*Store\)" src` prints nothing.

- [ ] **Step 4: Build and run**

Run: `bash tools/build.sh "Darkraise Framework.slnx"` — `errors 0`. Then `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Compositing Darkraise.Imaging.Tests.Formats Darkraise.Imaging.Tests.Selections Darkraise.Imaging.Tests.Paint Darkraise.Imaging.Tests.Transforms Darkraise.Imaging.Tests.Recovery` as a background task watched with Monitor, and `bash tools/test-imaging.sh --project editor`.
Expected: `failed 0` (or baseline failures only); the new test passes.

- [ ] **Step 5: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs')
git add -A src tests
git commit -m "refactor(imaging): pass the runtime's text backend"
```

---

### Task 15: Text without a backend

**Files:**
- Modify: `src/Darkraise.Imaging/Text/TextParametricContent.cs`, `src/Darkraise.Imaging/Compositing/LayerCompositor.cs:18`, `src/Darkraise.Imaging/Compositing/LayerTreeCompositeProvider.cs`, `src/Darkraise.Imaging/Compositing/CompositeSampler.cs:47`, `src/Darkraise.Imaging/Transforms/TransformGeometry.cs`, `src/Darkraise.Imaging/Transforms/LayerHitTest.cs`, and every test file the build then names
- Test: `tests/Darkraise.Imaging.Tests/Text/NoTextBackendTests.cs`

**Interfaces:**
- Consumes: C10.
- Produces: C10 (final, required signatures).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Text/NoTextBackendTests.cs`:

```csharp
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Xunit;
using TextContent = Darkraise.Imaging.Text.TextContent;

namespace Darkraise.Imaging.Tests.Text;

public sealed class NoTextBackendTests
{
    private const uint OpaqueRedBgra = 0xFFFF0000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TextContent Ink() =>
        new()
        {
            Kind = TextKind.Point,
            Text = "Hello",
            Style = new TextStyle { FontFamily = "Segoe UI", SizePt = 24, Color = new ColorRgba(255, 255, 255, 255) },
            Anchor = new PointD(4, 28),
        };

    [Fact]
    public void Content_WithoutABackend_HasNoBounds_AndDrawsNothing()
    {
        using var content = new TextParametricContent(Ink(), TextParametricContent.DefaultPpi, null);
        Assert.Equal(0, content.ContentBoundsDoc.Width);
        var buffer = new byte[64 * 32 * 4];
        Array.Fill(buffer, (byte)7);
        ((Darkraise.Imaging.Rendering.IBufferParametricContent)content).RasterizeToBuffer(
            new RectI(0, 0, 64, 32), 1.0, buffer, TileFormat.Bgra8, Ct);
        Assert.All(buffer, b => Assert.Equal(0, b)); // the whole region is outside coverage, so transparent
    }

    [Fact]
    public async Task TextLayer_WithoutABackend_RendersTransparent_AndSurvivesSaveAndReopen()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var windows = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }))
            {
                var doc = await windows.Documents.CreateAsync(new SizeI(64, 32), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Color(OpaqueRedBgra), Ct);
                await doc.ExecuteAsync(new AddLayerCommand(new TextLayer(Common(), Ink()), LayerInsertion.AboveTop), null, Ct);
                await windows.Documents.SaveAsync(doc, path, ct: Ct);
            }

            string resaved = Path.ChangeExtension(path, ".again.dfp");
            await using (var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }))
            {
                var opened = await bare.Documents.OpenAsync(path, ct: Ct);
                var flat = bare.Export.FlattenToRgba8(opened.Document.CurrentRevision, Ct);
                for (int i = 0; i < flat.Rgba.Length; i += 4)
                    Assert.Equal(new byte[] { 255, 0, 0, 255 }, flat.Rgba[i..(i + 4)]); // only the red background
                await bare.Documents.SaveAsync(opened.Document, resaved, ct: Ct);
            }

            await using var check = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
            var reopened = await check.Documents.OpenAsync(resaved, ct: Ct);
            var layer = Assert.IsType<TextLayer>(reopened.Document.CurrentRevision.Root.Children[^1]);
            Assert.Equal(Ink(), layer.Content);
            File.Delete(resaved);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static LayerCommon Common() =>
        new(new LayerId(99), "t", true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0);
}
```

If `TextContent` record equality does not hold across a save (an `ImmutableArray` member compares by reference), compare `Text`, `Style`, `Anchor`, `Kind` and `Runs.SequenceEqual` instead. If `FlattenToRgba8` returns RGBA with a different channel order, assert the red pixel in that order (`FlattenedImage` is RGBA: `255, 0, 0, 255`).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Text`
Expected: both FAIL — a null backend still falls back to DirectWrite, so bounds are non-empty and the bare engine draws the text.

- [ ] **Step 3: Remove the fallback and handle null**

In `TextParametricContent.cs`:
- the constructor becomes `public TextParametricContent(TextContent content, double ppi, ITextBackend? text)` and the field `private readonly ITextBackend? _text;` (assigned `text`, no fallback);
- when `_text is null` (after the cancellation check): `RasterizeToBuffer` calls `dest.Clear()` and returns — the buffer contract (`Rendering/IBufferParametricContent.cs:9`) is transparent outside coverage and the whole region is outside it; `Rasterize` returns without writing (no `src` caller uses the writer path today: `rg -n "\.Rasterize\(" src/Darkraise.Imaging` lists only the text and shape adapters themselves);
- `ComputeBounds` returns `default` (an empty `RectD`) when `_text is null`.

Remove the `= null` default from `LayerCompositor`'s `text`, `LayerTreeCompositeProvider`'s constructor, `CompositeSampler`'s constructor and `TransformGeometry.GetContentBounds`'s `text` (`CommandContext` already has its final form from Task 13). In `LayerHitTest.TopmostAt` change the parameter list to `(DocumentRevision revision, PointD documentPoint, ITextBackend? text, byte alphaThreshold = 1)`.

- [ ] **Step 4: Update every caller**

Run: `bash tools/build.sh "Darkraise Framework.slnx"`
For each CS7036 (missing argument) error:
- in a test or benchmark, pass `TestEngines.Text` (`global::Darkraise.Imaging.Testing.TestEngines.Text` where no using exists) as the text argument; `new TextParametricContent(x)` becomes `new TextParametricContent(x, TextParametricContent.DefaultPpi, TestEngines.Text)`, and `new TextParametricContent(x, ppi)` becomes `new TextParametricContent(x, ppi, TestEngines.Text)`;
- in `src`, the owner already has the runtime's backend from Task 14; pass it (an error in `src` here means Task 14 missed a site: fix it and name it in the report).
Repeat until `errors 0`. Then `rg -n "WindowsImaging" src/Darkraise.Imaging -g '!**/Windows/**'` prints nothing.

- [ ] **Step 5: Run the tests**

Run as a background task watched with Monitor: `timeout 7200 bash tools/test-imaging.sh > "$T/t15-imaging.txt" 2>&1; timeout 3600 bash tools/test-imaging.sh --project editor > "$T/t15-editor.txt" 2>&1`
Expected: `failed 0` in every shard (or baseline failures only); the two new tests pass.

- [ ] **Step 6: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs') tests/Darkraise.Imaging.Tests/Text/NoTextBackendTests.cs
git add -A src tests
git commit -m "feat(imaging): draw no text without a text backend"
```

---

### Task 16: Text editing through the layout seam

**Files:**
- Modify: `src/Darkraise.Imaging/Text/TextEditSession.cs:140-190,300-325,550-600,710-890`, `src/Darkraise.Imaging/Documents/Document.cs:1186-1191`
- Test: `tests/Darkraise.Imaging.Tests/Text/NoTextBackendTests.cs`

**Interfaces:**
- Consumes: C6, C9.
- Produces: C12.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing test**

Append to `NoTextBackendTests`:

```csharp
    [Fact]
    public async Task BeginTextEdit_WithoutABackend_IsRefused()
    {
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await bare.Documents.CreateAsync(new SizeI(64, 32), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Color(OpaqueRedBgra), Ct);
        var ex = Assert.Throws<NotSupportedException>(() => doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(4, 20), Ink().Style)));
        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", ex.Message);
    }
```


- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Text`
Expected: `BeginTextEdit_WithoutABackend_IsRefused` FAILS (no exception, the session uses its own DirectWrite factory).

- [ ] **Step 3: Refuse at `BeginTextEdit`**

In `Document.cs`, `BeginTextEdit` becomes:

```csharp
    public Text.ITextEditSession BeginTextEdit(Text.TextEditDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var text = _runtime.Text ?? throw new NotSupportedException("Text editing needs a text backend; set EngineOptions.Text.");
        return new Text.TextEditSession(this, descriptor, text);
    }
```

- [ ] **Step 4: Move the session onto `ITextLayout`**

In `TextEditSession.cs`:
- constructor `internal TextEditSession(Document doc, TextEditDescriptor descriptor, ITextBackend text)` storing `private readonly ITextBackend _text;`; delete `ComWrappers`, `_factory`, `CreateFactory`, `Release`, and the factory release in the constructor's `catch` (keep `AbortConstruction(); throw;`); delete the `OnDisposed` override (its only work was the factory);
- `private ITextLayout BuildLayout(TextContent content) => _text.CreateLayout(content, _ppi);`;
- every `var layout = BuildLayout(...); try { ... } finally { Release(layout); }` becomes `using var layout = BuildLayout(...);` around the same body;
- `Refresh(Action<IDWriteTextLayout>? caretFromLayout)` becomes `Refresh(Action<ITextLayout>? caretFromLayout)`;
- replace the layout helpers with:

```csharp
    private static int NextBoundary(ImmutableArray<int> bounds, int caret)
    {
        foreach (int b in bounds)
            if (b > caret)
                return b;
        return caret;
    }

    private static int PrevBoundary(ImmutableArray<int> bounds, int caret)
    {
        for (int i = bounds.Length - 1; i >= 0; i--)
            if (bounds[i] < caret)
                return bounds[i];
        return caret;
    }

    private static int LineEdge(ITextLayout layout, int caret, bool toStart)
    {
        var c = layout.HitTestTextPosition(caret);
        float midY = c.Y + c.Height * 0.5f;
        float px = toStart ? 0f : 1_000_000f;
        return layout.HitTestPoint(px, midY);
    }

    private static int VerticalMove(ITextLayout layout, int caret, int direction)
    {
        var c = layout.HitTestTextPosition(caret);
        float targetY = direction < 0 ? c.Y - c.Height * 0.5f : c.Y + c.Height * 1.5f;
        return layout.HitTestPoint(c.X, targetY);
    }

    private int HitTestDoc(ITextLayout layout, PointD docPoint)
    {
        var local = _transform.Invert().Transform(new PointD(docPoint.X - _contentAnchor.X, docPoint.Y - _contentAnchor.Y));
        return layout.HitTestPoint((float)local.X, (float)local.Y);
    }

    private TextEditGeometry ComputeGeometry(ITextLayout layout)
    {
        var m = layout.Metrics;
        var layoutBounds = LayoutToDoc(m);
        bool overflow = _kind == TextKind.Paragraph && _box.Height > 0 && m.Height > _box.Height + 0.5;

        var c = layout.HitTestTextPosition(_caret);
        var caretRect = LayoutToDoc(new RectD(c.X, c.Y, 1.0, c.Height));

        var (start, len) = SelectionRange();
        var selection = len > 0 ? SelectionRects(layout, start, len) : ImmutableArray<RectD>.Empty;
        return new TextEditGeometry(caretRect, selection, layoutBounds, overflow);
    }

    private ImmutableArray<RectD> SelectionRects(ITextLayout layout, int start, int len) =>
        [.. layout.HitTestTextRange(start, len).Select(LayoutToDoc)];
```

- `PrevClusterBoundaryLive`/`NextClusterBoundaryLive` call `PrevBoundary(layout.ClusterBoundaries(), caret)` / `NextBoundary(layout.ClusterBoundaries(), caret)`; delete the static `ClusterBoundaries(IDWriteTextLayout)`.
- `LayoutBoundsOf(TextContent content)`: `using var layout = BuildLayout(content); return LayoutToDoc(layout.Metrics);`.
- Remove the usings the build reports as unused (`System.Runtime.InteropServices`, `...Marshalling`, `Darkraise.Imaging.Interop`), and change the class comment's "go through IDWriteTextLayout's hit-test surface" to "go through the text backend's hit-test surface".

Then `rg -n "IDWrite|DWrite|ComObject|Marshal\." src/Darkraise.Imaging/Text/TextEditSession.cs` prints nothing.

- [ ] **Step 5: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Text Darkraise.Imaging.Tests.Effects` and `bash tools/test-imaging.sh --project editor`
Expected: `failed 0` (or baseline failures only); `TextEditSessionTests` (caret, selection, Up/Down, Home/End geometry) all pass unchanged.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Text/TextEditSession.cs src/Darkraise.Imaging/Documents/Document.cs tests/Darkraise.Imaging.Tests/Text/NoTextBackendTests.cs
git add src/Darkraise.Imaging/Text/TextEditSession.cs src/Darkraise.Imaging/Documents/Document.cs tests/Darkraise.Imaging.Tests/Text/NoTextBackendTests.cs
git commit -m "refactor(imaging): edit text via the layout seam"
```

---

### Task 17: The editor reports a refused text edit

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs:46-66`, `src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs:240-246`, `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs:25-40`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs`, `tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentTextPortTests.cs`

**Interfaces:**
- Consumes: C12.
- Produces: C12 (editor side): `FakeDocumentTextPort.RefuseNewWith` (`string?`), which makes `BeginPointText`/`BeginParagraphText` throw `NotSupportedException` with that message.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `FakeDocumentTextPort.cs`, next to `RefuseReEntryWith`, add

```csharp
    /// <summary>When set, <see cref="BeginPointText"/> and <see cref="BeginParagraphText"/> throw
    /// <see cref="NotSupportedException"/> with this message, as an engine without a text backend does.</summary>
    public string? RefuseNewWith { get; set; }
```

and make the first line of both `BeginPointText` and `BeginParagraphText`
`if (RefuseNewWith is { } refusal) throw new NotSupportedException(refusal);`.

Append to `TypeToolControllerTests` (the harness `New()`, `At(...)`, `h.Port`, `h.Reports` and `h.Tool.LiveSession` are the ones `ADoubleClickOnARasterLayer...` uses at lines 600-612):

```csharp
    [Fact]
    public void AClickWithoutATextBackend_ReportsAndStartsNothing()
    {
        var h = New();
        h.Port.RefuseNewWith = "Text editing needs a text backend; set EngineOptions.Text.";

        h.Tool.PointerDown(At(80, 90));
        h.Tool.PointerUp(At(80, 90));

        Assert.Null(h.Tool.LiveSession);
        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", Assert.Single(h.Reports));
    }
```

Append to `DocumentTextPortTests`:

```csharp
    [Fact]
    public async Task ReEntry_WithoutATextBackend_IsRefused_NotThrown()
    {
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await bare.Documents.CreateAsync(
            new SizeI(64, 32), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Color(0xFFFFFFFF), TestContext.Current.CancellationToken);
        var port = new DocumentTextPort(doc, post: a => a());

        var start = port.BeginExistingLayer(doc.CurrentRevision.Root.Children[0].Id);

        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", start.RefusalReason);
    }
```

Copy the usings for `ColorDepth`, `ColorProfileId` and `BackgroundFill` from `tests/Darkraise.Imaging.Tests/Color/ProfileCommandTests.cs`, and the `DocumentTextPort` construction from the existing tests in the same file if `post:` is spelled differently there.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test-imaging.sh --project editor`
Expected: the two new tests FAIL — the controller lets `NotSupportedException` escape `PointerUp`, and `BeginExistingLayer` lets it escape too.

- [ ] **Step 3: Turn the refusal into a report**

In `DocumentTextAdapters.cs` `BeginExistingLayer`, add after the two existing `catch` blocks:

```csharp
        // An engine with no text backend refuses every session (EngineOptions.Text is null); any other
        // NotSupportedException is an engine fault and still propagates.
        catch (NotSupportedException ex) when (ex.Message.Contains("EngineOptions.Text", StringComparison.Ordinal))
        {
            return TextEditStart.Refused(ex.Message);
        }
```

In `TypeToolController.PointerUp`, replace

```csharp
        var opened = dragged
            ? text.BeginParagraphText(Normalise(from, e.Document), _options.ToStyle())
            : text.BeginPointText(from, _options.ToStyle());
        Adopt(opened, newLayer: true);
```

with

```csharp
        ITextEditHandle opened;
        try
        {
            opened = dragged
                ? text.BeginParagraphText(Normalise(from, e.Document), _options.ToStyle())
                : text.BeginPointText(from, _options.ToStyle());
        }
        // An engine with no text backend refuses every new text layer; say so instead of crashing the tool.
        catch (NotSupportedException ex) when (ex.Message.Contains("EngineOptions.Text", StringComparison.Ordinal))
        {
            _report?.Invoke(ex.Message);
            return;
        }
        Adopt(opened, newLayer: true);
```

- [ ] **Step 4: Run the editor suite**

Run: `bash tools/test-imaging.sh --project editor`
Expected: `failed 0` (or baseline failures only); both new tests pass.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs src/Darkraise.Imaging.Editor/Tools/TypeToolController.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentTextPort.cs tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentTextPortTests.cs
git add src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests
git commit -m "feat(editor): report a refused text edit"
```

---

### Task 18: The font catalog seam

**Files:**
- Create: `src/Darkraise.Imaging/Text/IFontCatalog.cs`
- Move: `src/Darkraise.Imaging/Text/FontCatalog.cs` → `src/Darkraise.Imaging/Windows/WindowsFontCatalog.cs`
- Modify: `src/Darkraise.Imaging/EngineOptions.cs`, `src/Darkraise.Imaging/EngineRuntime.cs`, `src/Darkraise.Imaging/Windows/WindowsImaging.cs`, `tests/Darkraise.Imaging.Tests/Text/TextModelTests.cs` (its five `new FontCatalog()` constructions)
- Test: `tests/Darkraise.Imaging.Tests/Windows/WindowsImagingTests.cs`

**Interfaces:**
- Consumes: C6.
- Produces: C11 (engine side), C6 (font part).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Append to `WindowsImagingTests`:

```csharp
    [Fact]
    public async Task UseWindowsImaging_FillsFonts_AndTheRuntimeExposesThem()
    {
        Assert.Same(WindowsImaging.Fonts, new EngineOptions().UseWindowsImaging().Fonts);
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Null(bare.Fonts);
        await using var windows = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.UseWindowsImaging());
        Assert.Same(WindowsImaging.Fonts, windows.Fonts);
        Assert.NotEmpty(await windows.Fonts!.GetFamiliesAsync(TestContext.Current.CancellationToken));
    }
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL to compile — `EngineOptions.Fonts` does not exist.

- [ ] **Step 3: Write the interface and rename the catalog**

`src/Darkraise.Imaging/Text/IFontCatalog.cs` — the two records move here verbatim from `FontCatalog.cs:8-10`:

```csharp
using System.Collections.Immutable;

namespace Darkraise.Imaging.Text;

public readonly record struct FontFamilyInfo(string Name);

public readonly record struct FontResolution(string ResolvedFamily, bool IsSubstitute);

/// <summary>The fonts text can be set in, set on <see cref="EngineOptions.Fonts"/>.</summary>
public interface IFontCatalog
{
    FontResolution Resolve(string family, FontWeight weight, FontStyle style);

    Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken);
}
```

`git mv src/Darkraise.Imaging/Text/FontCatalog.cs src/Darkraise.Imaging/Windows/WindowsFontCatalog.cs`; in it: namespace `Darkraise.Imaging.Windows`, add `using Darkraise.Imaging.Text;`, delete the two records, rename the class and its constructor to `WindowsFontCatalog`, and declare `public sealed class WindowsFontCatalog : IFontCatalog, IDisposable`. In `TextModelTests.cs`, each of the five `new FontCatalog()` becomes `new WindowsFontCatalog()`, with `using Darkraise.Imaging.Windows;`.

- [ ] **Step 4: Wire it**

`EngineOptions.cs`, after `Text`: `public Text.IFontCatalog? Fonts { get; init; } // null: no font list to offer`.
`EngineRuntime.cs`, after `SupportsText`: `/// <summary>The font catalog the host supplied, or null when it supplied none.</summary> public Text.IFontCatalog? Fonts { get; }` (summary on its own line), assigned `Fonts = options.Fonts;` after `Text = options.Text;`.
`WindowsImaging.cs`: `private static readonly Lazy<WindowsFontCatalog> LazyFonts = new(() => new WindowsFontCatalog());`, `public static Text.IFontCatalog Fonts => LazyFonts.Value;`, and the `with` gains `Fonts = options.Fonts ?? Fonts`.

- [ ] **Step 5: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Windows Darkraise.Imaging.Tests.Text`
Expected: `failed 0` (or baseline failures only). The editor does not build yet if it names `FontCatalog`: that is Task 19; check with `bash tools/build.sh src/Darkraise.Imaging/Darkraise.Imaging.csproj` (errors 0) and `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj` (errors 0).

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Text/IFontCatalog.cs src/Darkraise.Imaging/Windows/WindowsFontCatalog.cs src/Darkraise.Imaging/EngineOptions.cs src/Darkraise.Imaging/EngineRuntime.cs src/Darkraise.Imaging/Windows/WindowsImaging.cs $(git diff --name-only -- 'tests/*.cs')
git add -A src/Darkraise.Imaging tests/Darkraise.Imaging.Tests
git commit -m "feat(imaging): add the font catalog seam"
```

---

### Task 19: The editor's font port uses the engine's catalog

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Ports/FontCatalogAdapter.cs`, `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs:1003`, `tests/Darkraise.Imaging.Editor.Tests/Ports/FontCatalogPortTests.cs:24,35,46`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Ports/FontCatalogPortTests.cs`

**Interfaces:**
- Consumes: C11 (engine side).
- Produces: C11 (editor side).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

Append to `FontCatalogPortTests`:

```csharp
    [Fact]
    public void Port_WithoutACatalog_OffersNoFamilies()
    {
        var port = new EngineFontCatalogPort(null);
        Assert.Empty(port.Families);
    }
```

and change the three existing `new EngineFontCatalogPort()` to `new EngineFontCatalogPort(Darkraise.Imaging.Windows.WindowsImaging.Fonts)`.

- [ ] **Step 2: Run the test to verify it fails**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj`
Expected: FAIL to compile — `EngineFontCatalogPort` takes no argument.

- [ ] **Step 3: Implement**

In `FontCatalogAdapter.cs`: the class becomes `public sealed class EngineFontCatalogPort(IFontCatalog? catalog) : IFontCatalogPort`; `_families` is initialised as `new(() => Enumerate(catalog), LazyThreadSafetyMode.ExecutionAndPublication)` in the primary-constructor class (move the initialiser so it can read `catalog`); `Enumerate(IFontCatalog? catalog)` returns `[]` when `catalog` is null and otherwise calls `catalog.GetFamiliesAsync(CancellationToken.None).GetAwaiter().GetResult()` with the existing filtering and ordering — the `using var catalog = new FontCatalog();` line and the comment justifying it are deleted, and the class `<summary>` says the port reads the engine's `IFontCatalog` (the runtime's `Fonts`), so the picker lists the same names the text backend resolves. `ImageEditorWorkspace.cs:1003`: `new EngineFontCatalogPort(session.Engine.Fonts)`.

- [ ] **Step 4: Run the editor suite**

Run: `bash tools/build.sh "Darkraise Framework.slnx"` (errors 0), then `bash tools/test-imaging.sh --project editor`
Expected: `failed 0` (or baseline failures only).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Ports/FontCatalogAdapter.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Ports/FontCatalogPortTests.cs
git add src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Editor.Tests
git commit -m "refactor(editor): read fonts from the engine catalog"
```

---

### Task 20: darkfoto adopts the seams

**Files:**
- Modify (in `DF`): `src/Darkfoto.Engine.Native/NativeCodecs.cs`, `tests/Darkfoto.Engine.Native.Tests/MemoryRasterSink.cs:17`, `src/Darkfoto.App/Diagnostics/TabSwitchProbe.cs:8,141-147`, `tests/Darkfoto.Benchmarks/DevelopScrubBench.cs:11,388-394`, `tests/Darkfoto.App.Tests/Ports/DocumentSurfacePortsTests.cs:18,163-166`, and each `new EngineOptions` site listed in Step 3
- Test: the darkfoto App suite

**Interfaces:**
- Consumes: C1, C3, C5, C6, C11, C13.
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Branch**

In `DF`: `git switch -c feat/cross-platform-4a` (from `main`, clean).

- [ ] **Step 2: Native codecs bring the Windows backends**

In `NativeCodecs.cs`: add `using Darkraise.Imaging.Windows;`; `Registry()` becomes `public static CodecRegistry Registry() => new(Plugins(), WindowsImaging.Codecs);`; and `WithNativeCodecs` returns `(options with { ... }).UseWindowsImaging()` — the existing `with` expression unchanged, wrapped.

- [ ] **Step 3: Every other engine gets the backends**

Append `.UseWindowsImaging()` to the `new EngineOptions { ... }` expression (or wrap it: `(new EngineOptions { ... }).UseWindowsImaging()` where an initializer spans lines) and add `using Darkraise.Imaging.Windows;` at:
`tests/Darkfoto.Verification.Tests/SessionPlayerTests.cs:24,73,113`, `tests/Darkfoto.Verification.Core/CrashInjectionRunner.cs:295`, `tests/Darkfoto.Engine.Native.Tests/RawProbeTests.cs:16`, `tests/Darkfoto.GuiVerify/Checks/RecoveryCrashVictim.cs:60`, `tests/Darkfoto.App.Tests/Diagnostics/TestRecoveryRootRedirectTests.cs:25`, `tests/Darkfoto.App.Tests/Diagnostics/ApplicationNameTests.cs:51`, `tests/Darkfoto.App.Tests/Shell/DocumentCommandTests.cs:74`, `tests/Darkfoto.App.Tests/Shell/GhostDocumentTests.cs:149,178`, `tests/Darkfoto.App.Tests/Shell/PlaceFileCommandTests.cs:499`, `tests/Darkfoto.App.Tests/Shell/NewFromClipboardTests.cs:323`, `tests/Darkfoto.App.Tests/Shell/PasteFilesCommandTests.cs:251`.
Sites already ending in `.WithNativeCodecs()` need nothing. `tests/Darkfoto.App.Tests/Services/EngineOptionsFactoryTests.cs:111,129` read defaults and stay as they are. `tests/Darkfoto.App.Tests/Shell/DropControllerTests.cs:48` constructs `new CodecRegistry()`: change it to `NativeCodecs.Registry()` only if a drop test then fails for JPEG.

- [ ] **Step 4: The two JPEG fixtures encode through the backend, and the test sink takes the orientation**

In `tests/Darkfoto.Engine.Native.Tests/MemoryRasterSink.cs:17` change `Begin(SizeI size, TileFormat format)` to `Begin(SizeI size, TileFormat format, int exifOrientation = 1)` and store it in a new `public int ExifOrientation { get; private set; } = 1;`, as the framework's `MemoryRasterSink` does.


In `TabSwitchProbe.cs` and `DevelopScrubBench.cs`: replace the `using var factory = new WicFactory();` / `new WicEncoder(factory)` lines with `WindowsImaging.Codecs.EncodeJpeg(pixels, size, quality: 85, ChromaSubsampling.Y420, MetadataCarry.None)` (keeping each site's own quality and size arguments), change `using Darkraise.Imaging.Formats.Wic;` to `using Darkraise.Imaging.Formats;` plus `using Darkraise.Imaging.Windows;`. In `DocumentSurfacePortsTests.cs`, change `using Darkraise.Imaging.Formats.Wic;` to `using Darkraise.Imaging.Formats;` (for `PixelDepthOption`) and the comment at `:163-166` that says the adapter owns a `WicFactory`: it now says the adapter holds the engine's export service and still records its own disposal.

- [ ] **Step 5: Build darkfoto**

From `DF`: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'`
Expected: prints nothing. Fix any remaining `Formats.Wic`, `FontCatalog`, `ExportService` or `LayerCompositor` reference the build names with the same rules as Tasks 2, 9, 15 and 18. Then `dotnet build-server shutdown`.

- [ ] **Step 6: Run the App suite and compare**

Run `timeout 7200 bash "$T/app-sequence.sh" > "$T/t19-darkfoto.txt" 2>&1` as a background task watched with Monitor (the script is Task 1 Step 4's; recreate it from there if `$T` was cleaned), then `dotnet build-server shutdown` in `DF` and `pwsh -NoProfile -File C:/Repositories/Personal/darkraise-framework/tools/orphans.ps1`.
Expected: every namespace's `total:` and `failed:` equal `L/baseline.md`'s (rerun a known flake alone as Task 1 Step 4 says; only a failure that repeats alone and is not in the baseline is a finding).

- [ ] **Step 7: Commit in darkfoto**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format $(git diff --name-only -- '*.cs')
git add -A src tests
git commit -m "refactor(engine): select the Windows imaging backends"
```

---

### Task 21: Acceptance run

**Files:**
- Test: whole engine and editor suites, two benchmark rows, a grep guard

**Interfaces:**
- Consumes: C1.
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: The seam guard**

Run from `FW`: `rg -n "IDWrite|DWrite\.|WicFactory|WicEncoder|WicDecoder|FontCatalog\b" src/Darkraise.Imaging -g '*.cs' -g '!**/Windows/**' -g '!**/Formats/Wic/**' -g '!**/Interop/**' -g '!**/GlyphRasterizer.cs' -g '!**/TextLayoutBuilder.cs' | rg -v "IFontCatalog|WindowsFontCatalog"`
Expected: lines only in `EngineRuntime.cs` (the runtime's own PNG `WicFactory`/`WicEncoder`/`WicDecoder` and the clipboard codec), `Formats/DocumentManager.Open.cs` (PNG/BMP decode), `Formats/DocumentManager.Save.cs`, `Recovery/RecoveryManager.cs`, `Formats/Dfp/*`, `Formats/Export/ExportService.cs` and `Formats/Clipboard/*` — every one a PNG or BMP use that plan 4b replaces — plus comment-only lines anywhere (for example `Formats/Psd/PsdCodec.cs:13`), which are listed but are not findings. Any other code line is a finding: report it.

- [ ] **Step 2: Whole suites**

Run as a background task watched with Monitor: `timeout 10800 bash tools/test-imaging.sh > "$T/t21-imaging.txt" 2>&1; timeout 3600 bash tools/test-imaging.sh --project editor > "$T/t21-editor.txt" 2>&1`
Expected: every shard's `failed M` equals the baseline's; every `total N` is at least the baseline's (the new `Darkraise.Imaging.Tests.Windows` shard has no baseline line), and every test this plan added passes, by name, in the scratch logs — the tests this plan added (Tasks 3, 4, 5, 6, 7, 8, 10, 11, 13, 14, 15, 16, 17, 18, 19).

- [ ] **Step 3: Benchmarks**

Run as a background task: `timeout 3600 bash tools/bench-imaging.sh open.jpeg24 export.estimate > "$T/t21-bench.txt" 2>&1`
Expected: both rows meet their targets on the reference machine (spec §10 item 5); off the reference machine, each measured value is within 10% of `L/baseline.md`'s. A row outside that is a finding with both numbers.

- [ ] **Step 4: Report**

Write `L/acceptance.md` with the guard output, the per-shard totals beside the baseline's, and the two benchmark rows beside the baseline's. Then `pwsh -NoProfile -File tools/orphans.ps1`: no process you started. Nothing to commit.
