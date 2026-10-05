# Darkraise.Imaging — moving darkfoto's engine into the framework

**Written 2026-10-05**, from a read of darkfoto at `efe773ef` (its `main`, branched as `build/imaging-engine`),
darkraise-framework at `c982c891` (its `master`, branched as `feat/imaging-engine`) and darkraise-modder at
`59695eac`. Designed in conversation with the owner, who approved every section before this draft was written.

**Revised the same day, after an adversarial review** (Fable) that checked every claim against the three
repositories. It found seven majors, thirteen minors and five nits. Two needed the owner: the PSD corpus moves
under Git LFS (D-IM8), and phase 1c compiles through a temporary `InternalsVisibleTo` (D-IM11). The rest are
folded in below, and §8 records them.

**Why.** The owner's request: "bring as much as possible features to framework, only features that do not
depend on external library and we can implement it ourself, fully nativeAOT support", so that other apps on the
framework, starting with darkraise-modder, get "a real image editor" instead of exporting to Photoshop and
importing back. The modder's own editor (its spec E6, `docs/superpowers/specs/2026-09-25-image-editor-design.md`)
is single-layer and rules out layers, text, shapes, selection moves, the clipboard and adjustments, which is most
of what darkfoto has.

**Standing constraints.** Everything that moves builds under Native AOT with zero warnings. darktable is GPL-3.0
and is not read. The framework's core rule holds: `Darkraise` itself stays BCL-only; imaging is a separate
project. Windows system DLLs are allowed (owner's ruling); third-party native libraries are not.

## 0. The programme

Three steps, each its own spec, plan and release, in this order (register:
`docs/superpowers/registers/2026-10-05-imaging-programme.md`):

1. **The engine moves** (this spec). darkfoto's UI-free engine becomes `Darkraise.Imaging`, and darkfoto consumes
   it.
2. **The embeddable editor.** darkfoto's Win32UI app layer (canvas, tool rail, tools, options bar, layers,
   history and properties panels, adjustment dialogs) becomes `Darkraise.Imaging.Editor`, hosted in a tab through
   host interfaces for files, preferences, shortcuts and faults. darkfoto's shell is its first host.
3. **The modder adopts it.** The E6 canvas is replaced by the embedded editor; TEX, GI, PNG and DDS register as
   codec plug-ins (§3.1); save flattens and re-encodes under E6's existing encoder rules.

The order is forced: the editor cannot move before the engine it calls, and the modder cannot host an editor
that does not exist. darkfoto consumes steps 1 and 2 as they land, which satisfies the framework's rule that a
capability needs a concrete consumer.

## 1. What is there

### 1.1 darkfoto's engine and its tests

- `src/Darkfoto.Engine` is about 57,000 lines in 39 namespaces under `Darkfoto.Engine.*`, `net10.0`, marked
  `[assembly: SupportedOSPlatform("windows")]` (`EngineInfo.cs:3`), with zero darkraise references, enforced by
  `build/verify-deps.ps1` and `tests/Darkfoto.Engine.Tests/SeparationGuardTests.cs` (NFR-18). Its only
  `InternalsVisibleTo` is `Darkfoto.Engine.Tests`, so `Darkfoto.App`, the benchmarks and the GUI checks use its
  public surface only. `src/Darkfoto.Engine.Gpu` is a placeholder project referencing it (`darkfoto.sln:10`).
- **Internal types are shared across the engine.** The base's `TileStore` (`Tiles/TileStore.cs:6`, internal) is
  used at about 60 sites in 32 core files; `WorkerPool`, `ScratchFile`, `TileBufferPool`, `TileBuffer`, `Matrix3`,
  the `ToneCurve` types and `EngineJob` are internal too. About 17 internal types live in the base folders.
- `tests/Darkfoto.Engine.Tests` holds 2,726 tests in 26 namespace shards (`docs/v0.36-deferred-findings.md`),
  on xUnit v3 1.0.0 under the Microsoft Testing Platform runner (`Darkfoto.Engine.Tests.csproj:6`), about 3 MB
  tracked. The `Formats` shard holds about 3.4 GB and must run alone on this 8 GB machine.
- `tests/Darkfoto.Verification.Core` (38 files, root namespace `Darkfoto.Verification`) mixes test support with
  darkfoto's harness, and the engine tests lean on both halves:
  - test support: `ImageCompare`, `ToleranceTable`, `ToleranceLoosening`, `GoldenInputs`, `PixelBuffer`, `Png`,
    `ReferenceDocumentFactory`, `RenderProbe`, `VerificationAssets`, `AssetRegister`, `TempHygiene`;
  - harness: `BenchmarkHarness`, `BenchmarkTargets`, `Rows`, `SessionPlayer`, `CrashInjectionRunner` (which
    spawns darkfoto's `dfverify crashhost`), `HardwareFingerprint`, `JobObject`, `SimdSpike`,
    `AssemblyRefInspector`;
  - one source-generated `VerificationJsonContext` (`VerificationJsonContext.cs:42-61`) spans both.
  The engine tests' module initializer calls `TempHygiene` (`TestRecoveryRootInitializer.cs:23`);
  `Recovery/CrashRecoveryTests.cs:33` uses `CrashInjectionRunner`; the `Verification` shard (68 tests) tests the
  harness itself.
- **Assets.** `VerificationAssets.Locate()` requires `register.json` and `tolerances.json` in one
  `assets/verification` root, and `Resolve(assetId)` goes through the register (`VerificationAssets.cs:16-47`).
  The PSD and DCP corpus tests walk up to a directory named `assets` (`PsdCorpusTests.cs:14-19`,
  `DcpTestCorpus.cs:18-19`). The tree holds goldens and fixtures (about 3 MB in `golden`, `develop`, `effects`,
  `paint`, `shapes`, `sessions`), `targets`, `tolerances.json`, and a corpus of 70 MB (`psd` 45 MB, `raw` 24 MB,
  `dcp` 240 KB, `format-roundtrip`, `malformed`). `corpus/**` is in Git LFS except `malformed`,
  `preset-mapping` and `luts` (`.gitattributes:12-15`).
- `verify-tolerances.ps1` enforces D23 (a loosened tolerance row needs a new `decisionRef`) by diffing against
  `git show origin/main:assets/verification/tolerances.json` (`:7-10`).
- Build settings (`darkfoto/Directory.Build.props`): `Nullable`, `ImplicitUsings`, `LangVersion latest`,
  `AllowUnsafeBlocks`, `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`, `IsAotCompatible`, and an AOT
  instruction-set floor of `x86-64-v3` for exes (D31). csharpier at `printWidth` 100.
- darkfoto has no licence file. The framework is MIT.

### 1.2 What the engine calls outside .NET

| Library | Kind | Where it is used |
|---|---|---|
| LittleCMS 2.19.1 (`lcms2.dll`) | third-party | In the engine, `Color/ColorEngine.cs:94-252` only, and only to **read** ICC profiles: tone-curve tags, the three colourant tags, the description and the colour-space class. Every colour transform is managed. In the tests, it is also the ICC **writer**: `Color/IccTestProfiles.cs` builds profiles with `cmsCreate_sRGBProfile`, `cmsCreateRGBProfile`, `cmsBuildGamma` and `cmsSaveProfileToMem` (bound at `LibLcms2Native.cs:47-108`) for seven test classes. |
| LibRaw (`libraw.dll`) | third-party | `Formats/Raw/*`. Two call sites: `DocumentManager.Open.cs:152`, which opens a raw file, and `DfpDocumentSerializer.cs:1207`, the v0.20–v0.22 fallback `ReadRawCameraFromRawFile` (`:1164-1215`) for a `.dfp` with no persisted camera. Develop never calls it: a v0.23+ `.dfp` reopens from its embedded source and persisted camera. |
| libwebp (`libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll`) | third-party | `Formats/WebP/*`, from `DocumentManager.Open.cs:249`. Decode only: the registry advertises write (`CodecRegistry.cs:320`) but `ExportService.cs:176` throws. |
| WIC, ole32, shlwapi | Windows | `Formats/Wic/*` (`WicInterop.cs:76-92`): PNG, JPEG, TIFF and the other WIC codecs, and the clipboard |
| DirectWrite | Windows | `Interop/DWrite*.cs`: the text tool, font catalogue and glyph rasteriser |
| kernel32 | Windows | `Formats/AtomicFile.cs:141,150` |

Both third-party decoders write straight into engine internals: `RawDecoder.DecodeCameraSpace(ReadOnlySpan<byte>,
TileStore, out TileDeltaSet, CancellationToken)` returns an internal `DecodedRaw` and fills tiles through
`TileSurface.CreateUniform(…, store)` and the internal `SurfaceIngest` (`RawDecoder.cs:14,178-198`,
`Ingest/SurfaceIngest.cs:6`); `WebPCodec` does the same (`WebPCodec.cs:66-119`). `RawCameraColor`, the DCP parser,
the PSD reader and writer and the `.dfp` format are managed.

### 1.3 The engine is not layered

A type-use census of the engine's top-level folders shows one strongly connected core: `Documents` uses `Develop`,
`Ops`, `Selections`, `Text`, `Transforms`, `Vector`, `Compositing` and `Formats`, and each of those uses
`Documents`. Below it sits a nearly clean base. The review checked the base folders again and found no edges
beyond these:

| From | To | Types |
|---|---|---|
| `Color/ColorEngine.cs`, `ColorProfile.cs`, `ColorTransform.cs`, `ColorPolicies.cs` | `Documents`, `Formats` | `ColorProfileId`; `MalformedFileException`, `UnsupportedFormatException` (under `FileFormatException`); `ExportColorMode`, `ImportWarning`, `ImportWarningKind` |
| `Color/DepthMath.cs`, `Kernels/DepthConvertKernel.cs` | `Documents` | `ColorDepth` |
| `Kernels/ColorConvertKernel.cs`, `Kernels/DepthConvertKernel.cs` | `Documents` | `CommandContext` |
| `Rendering/ITransformableContent.cs` | `Transforms` | `TransformModel` |
| `EngineOptions.cs`, `EngineRuntime.cs` (root) | `Recovery`, `Formats` | `RecoveryOptions`; `RecoveryManager`, `StorageHygiene`, WIC types, `ClipboardCodec`, `ICameraProfileResolver` |

Folders and namespaces do not coincide: `History/*.cs` and `Recovery/RecoveryManager.cs` declare the root
namespace `Darkfoto.Engine` (`HistoryLog.cs:8`, `RecoveryManager.cs:8`), beside `EngineRuntime`, `EngineOptions`,
`DarkfotoEngineException` and `ScratchStorageException` (the last two used by `Tiles/TileBufferPool.cs:217`), and
`DocumentManager.Open.cs` declares two namespaces (`:9,26`).

### 1.4 The framework and the modder

- The framework is a `.slnx` of BCL-only `Darkraise`, `Darkraise.Win32UI` and provider projects, one test project
  (`tests/Darkraise.Tests`, about 9,000 facts, xUnit 2.9.3 under VSTest), csharpier at `printWidth` 130, and the
  rules in its `CLAUDE.md`: in-place cross-repo branches, local commits only, `docs/superpowers/` git-ignored (new
  files need `git add -f`), plans executed subagent-driven. Its `Directory.Build.props` sets no `Nullable`,
  `ImplicitUsings` or `LangVersion`; each project sets its own. Libraries pack (`Darkraise.Win32UI.csproj:9`).
  `tools/test.sh` runs `Darkraise.Tests` with a VSTest `--filter FullyQualifiedName~` and reaps `testhost`
  (`:28,43`). It uses no Git LFS.
- `Darkraise` already holds game formats the modder uses: KTEX with BC1/BC3 (`Games/DontStarve/Formats`) and GI
  (`Games/SpaceRanger/Res/Formats/Gi`).
- darkfoto builds against the framework through `DarkraisePath` (default `../../Personal/darkraise-framework`). The
  modder references it by fixed relative path (`DarkraiseModder.csproj:16-17`) and references nothing this spec
  adds.

## 2. Decisions taken

- **D-IM1 — Three steps, engine first (owner's choice).** §0.
- **D-IM2 — Windows system DLLs may be used; third-party native libraries may not (owner's ruling).** WIC,
  ole32, shlwapi, DirectWrite and kernel32 move with the engine, and `Darkraise.Imaging` carries
  `[assembly: SupportedOSPlatform("windows")]` as the engine does.
- **D-IM3 — Move, and darkfoto consumes (owner's choice).** There is one copy. darkfoto keeps only what needs
  LibRaw or libwebp, behind seams. NFR-18 is narrowed at 1c and retired at 1d, replaced by D-IM7.
- **D-IM4 — Four phases: seams, untangle the base, move the base, move the core (owner-approved).** Each leaves
  darkfoto, the framework and the modder building and every suite green. Bottom-up layering of the core was the
  owner's first choice; §1.3 showed there are only two layers, so the core moves as one unit. Rejected: refactoring
  `Documents` so the core splits further. It would redesign the hub of the engine before anything moves, for no
  gain to the modder.
- **D-IM5 — A managed ICC reader replaces LittleCMS (owner's choice).** It reads exactly what `ColorEngine` reads
  today and is proven against LittleCMS 2.19.1 before `lcms2.dll` is deleted. The profiles LittleCMS writes for
  the tests are generated once and committed as fixture bytes (§3.1).
- **D-IM6 — Names (owner's choice).** Namespaces map `Darkfoto.Engine.X` → `Darkraise.Imaging.X`, and
  `Darkfoto.Verification` → `Darkraise.Imaging.Testing` for the test-support half. Types with a Darkfoto name get
  a neutral one (`DarkfotoEngineException` → `ImagingException`; the full list is in the plan). The `.dfp` format,
  its `Dfp*` types, its member names and its schema numbers stay unchanged, so every darkfoto file opens unchanged.
- **D-IM7 — `Darkraise.Imaging` references only .NET.** Not `Darkraise`, not `Darkraise.Win32UI`. A framework
  test reads the built assembly's references and fails on anything outside `System.*`, `Microsoft.Win32.*` and
  `netstandard`.
- **D-IM8 — Tests and the fixtures they read move together, the PSD corpus included, under Git LFS (owner's
  choices).** The framework adopts darkfoto's LFS rule for the imaging corpus only. The raw corpus (24 MB) stays
  in darkfoto with LibRaw.
- **D-IM9 — darkfoto's quality bar moves with the code.** `Darkraise.Imaging`, `Darkraise.Imaging.Testing` and
  `Darkraise.Imaging.Tests` set `Nullable`, `ImplicitUsings`, `LangVersion latest`, `AllowUnsafeBlocks`,
  `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` in their own project files. `Darkraise.Imaging` is
  packable like `Darkraise.Win32UI`; the testing library and the tests are not. The imaging tests stay on xUnit v3
  under Microsoft Testing Platform in their own project rather than be ported to the framework's v2.
- **D-IM10 — Moved code takes the framework's formatting,** csharpier at 130, in a commit of its own straight
  after each move, so a move commit is renames and namespace edits only.
- **D-IM11 — Phase 1c compiles through a temporary `InternalsVisibleTo` (owner's choice).** While the base is in
  the framework and the core is still in darkfoto, `Darkraise.Imaging` grants `InternalsVisibleTo` to
  `Darkfoto.Engine` and `Darkfoto.Engine.Tests`. Phase 1d removes both grants, and a framework test fails if
  `Darkraise.Imaging` grants internals to any assembly but `Darkraise.Imaging.Tests` and
  `Darkraise.Imaging.Testing`. Rejected: widening the internal types to public, which would make engine internals
  framework API, and folding 1c into 1d, which loses the base's checkpoint.
- **D-IM12 — The decoder seams stream rows into an engine-owned sink.** A decoder never sees a `TileStore` or a
  surface. It receives a public `RasterSink`, which the engine creates over its own store and which writes through
  today's `SurfaceIngest`, so a decoded surface is byte-identical to today's. Rejected: decoders returning a whole
  flat buffer, which would add a second full copy of a 24 MP 16-bit picture (about 190 MB) at peak.

## 3. Design

### 3.1 Phase 1a — seams (in darkfoto)

**The ICC reader.** `Color/IccProfileReader.cs` parses:

- the header: size, the colour-space signature (RGB, gray and CMYK mapped to `ColorSpaceClass` as today), the
  device class and the version;
- the tag table. Entries may share data, as ICC permits and as LittleCMS's own sRGB does with its three TRC tags.
  The reader rejects only a truncated header or table, an entry past the end of the profile, a zero-length tag
  the engine reads, and a count that overflows its tag;
- `rXYZ`, `gXYZ` and `bXYZ` (`XYZType`, s15Fixed16);
- `rTRC`, `gTRC` and `bTRC`: `curveType` with zero entries (identity), one (gamma, u8Fixed8) or a table (u16,
  linearly interpolated), and `parametricCurveType` functions 0 to 4;
- `desc`: `textDescriptionType` (v2, ASCII part) or `multiLocalizedUnicodeType` (v4), choosing the record as
  LittleCMS's `cmsGetProfileInfoASCII` with `"en"`, `"US"` does: an exact language and country match, then a
  language match, then the first record.

A malformed profile throws `MalformedFileException`, and an unsupported one `UnsupportedFormatException`, at the
points `ColorEngine` throws them today. `ColorEngine.LoadProfile` calls the reader; the rest of `ColorEngine` is
unchanged.

**The fixtures.** Built-in profiles carry no ICC bytes (`ColorProfile.cs:34`) and no corpus file embeds a profile,
so the oracle's inputs are generated. A one-off generator, run while LittleCMS is still present, writes
`assets/verification/icc/*.icc`: every profile `IccTestProfiles` builds today, plus v2 and v4 profiles covering
each curve type, both description types, shared tag data, and the malformed set below. The generator and its
LittleCMS version are recorded in `assets/verification/icc/README.md`. `IccTestProfiles` then reads the committed
bytes instead of calling LittleCMS, and the seven test classes that use it are unchanged otherwise.

**The oracle.** Before `LibLcms2Native` is removed, a test reads every fixture with both readers and compares the
resulting `ColorProfile`s: colourants equal, descriptions and classes equal, and tone curves at `ColorEngine`'s
sample points within 1e-6 for gamma and parametric curves and within 2/65535 for tabulated curves (LittleCMS
evaluates a tabulated curve through 16 bits). The malformed set (a truncated header, a tag past the end, a
zero-length TRC, a curve count larger than its tag) must fail in both. The oracle test and `LibLcms2Native` are
deleted in one commit, after the oracle's last green run is recorded in the plan's ledger.

**The raw seam.** Public types in the engine (signatures illustrative; the plan fixes them from today's call
sites without changing what the engine receives):

```csharp
public sealed class RasterSink          // created by the engine over its own store
{
    public void Begin(SizeI size, PixelDepth depth);
    public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> bgra, int stride); // straight alpha
}

public interface IRawDecoder
{
    bool CanDecode(ReadOnlySpan<byte> header, string? extension);
    RawDecodeResult DecodeCameraSpace(ReadOnlySpan<byte> file, RasterSink sink, CancellationToken ct);
    RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file);
}
```

`RawDecodeResult` is a public record holding what the internal `DecodedRaw` carries today besides the pixels. The
engine turns the sink's output into the surface and `TileDeltaSet` that `DocumentManager.Open` uses now.
`EngineOptions` gains `IRawDecoder? RawDecoder`. With none:

- probing a raw file reports it unsupported, and opening one throws `UnsupportedFormatException` naming the
  missing decoder;
- a v0.23+ `.dfp` with a raw develop section opens exactly as today, since it never reaches LibRaw;
- a v0.20–v0.22 `.dfp` with no persisted camera, the only file shape that reaches LibRaw at open, takes today's
  existing exit for an unusable camera, `DevelopDropped("…no usable camera colour")` (`DfpDocumentSerializer.cs:
  988-990`).

**The codec seam.** `Formats/IImageCodecPlugin.cs` (public): the `FileFormat` it serves, file extensions, a
signature probe, a decode into a `RasterSink`, an optional encode, and the descriptor flags `CodecRegistry`
already reports. `FileFormat` (`FormatTypes.cs:6-28`) is persisted in export presets (`ExportSettings.cs:49`), so
it is not replaced: a plug-in serves an existing member (WebP serves `FileFormat.WebP`), and a format with no
member serves `FileFormat.Plugin` plus a string `FormatId`, which step 3 uses. `CodecRegistry` gains
`Register(IImageCodecPlugin)` and consults plug-ins after its built-in codecs, and `DocumentManager.Open` and export
dispatch through it, replacing the hard-coded `WebP or Psd` branch (`DocumentManager.Open.cs:236`).
`EngineOptions` gains `IReadOnlyList<IImageCodecPlugin> Codecs`. The WebP plug-in reproduces today exactly,
including the registry's write flag and the export refusal; that inconsistency is recorded as a finding, not
fixed here (§4).

**`Darkfoto.Engine.Native`** is a new darkfoto project holding `LibRawNative`, `LibRawDecoder : IRawDecoder`
(today's `RawDecoder`), `RawDecodeCounters` (internal, with `InternalsVisibleTo` its own tests),
`LibWebPNative` and the WebP plug-in, with the `native/win-x64` DLLs as its `Content`. `Darkfoto.App` and
`dfverify` (`tests/Darkfoto.Benchmarks`, which publishes through `verify-aot.ps1:32` and benches the raw corpus)
reference it and fill `EngineOptions` at start-up. `CLAUDE.md`'s LibRaw binding rule names the new path.
`verify-licenses.ps1`'s list loses `lcms2.dll`. The raw and WebP tests move to
`tests/Darkfoto.Engine.Native.Tests`.

**Seam tests.** A raw open with and without a decoder; the legacy no-camera `.dfp` without a decoder takes the
`DevelopDropped` exit; a v0.23+ raw-linked `.dfp` without a decoder opens and develops as with one; a decoded raw
and WebP surface through the sink is byte-identical to today's on the corpus; a plug-in is found by signature and
by extension; a built-in codec wins over a plug-in claiming the same signature.

### 3.2 Phase 1b — untangle the base (in darkfoto)

The upward references of §1.3 are cut so the base compiles with no reference to the core:

- `ColorProfileId`, `ColorDepth` and `ExportColorMode` move to `Color`.
- `FileFormatException`, the base of `MalformedFileException` and `UnsupportedFormatException`
  (`FileFormatException.cs:3`), moves with them to the root, beside `DarkfotoEngineException`; their sibling
  exceptions under `FileFormatException` move too, so the hierarchy stays in one place.
- `ImportWarning` and `ImportWarningKind` stay in `Formats`: most kinds are about import as a whole
  (`ImportWarning.cs:3-18`). `ColorPolicies` returns its own `ColorPolicyOutcome` instead, and its callers in
  `Formats` map that to the `ImportWarning` they raise today.
- `ColorConvertKernel` and `DepthConvertKernel` take the values they read off `CommandContext` as parameters; their
  callers in the core pass them.
- `ITransformableContent` takes the part of `TransformModel` it needs through an interface declared in `Rendering`,
  or moves to `Transforms` if no base caller uses it; the plan picks by the call sites.
- `EngineRuntime`, `EngineOptions`, `HistoryLog` and the rest of `History`, and `RecoveryManager` are core.
- **The accessibility inventory.** The plan lists every internal base type the core or the core's tests use, which
  is what D-IM11's grant has to cover and what 1d's removal must leave compiling.

**The proof** is an architecture test over the engine assembly's metadata (`System.Reflection.Metadata`). The base
is the namespaces `Primitives`, `Memory`, `Diagnostics`, `Tiles`, `Color`, `Kernels`, `Scheduling`, `Rendering` and
`Gpu`, plus a named allowlist of root types: `DarkfotoEngineException`, `ScratchStorageException`,
`FileFormatException` and its subclasses. No type in the base references a type outside it. The test works on
namespaces and the allowlist, not folders, because the two do not coincide (§1.3).

### 3.3 Phase 1c — move the base (into the framework)

- **`src/Darkraise.Imaging/Darkraise.Imaging.csproj`**: `net10.0`, `IsAotCompatible`, the D-IM9 settings,
  packable, `[assembly: SupportedOSPlatform("windows")]`, `InternalsVisibleTo` `Darkraise.Imaging.Tests` and
  `Darkraise.Imaging.Testing`, and D-IM11's two temporary grants. Added to `Darkraise Framework.slnx`.
- **`tests/Darkraise.Imaging.Testing`**: the test-support half of `Verification.Core` (§1.1), `TempHygiene`
  included, moved and renamed to `Darkraise.Imaging.Testing`. `VerificationJsonContext` is split into one context
  per half.
- **`tests/Darkraise.Imaging.Tests`**: xUnit v3 under Microsoft Testing Platform, D-IM7's reference guard, D-IM11's
  grant guard, and the base tests. A base test is one that compiles against the base alone; the plan sorts every
  test by what it references, and expects few at 1c, since tests such as the Color shard's create an
  `EngineRuntime` (`TransferCurveTests.cs:21`). The rest wait for 1d.
- **`tests/Darkfoto.Verification.Tests`**, a new darkfoto project, takes the tests of darkfoto's harness: the
  `Verification` shard, `Recovery/CrashRecoveryTests` (it spawns `dfverify crashhost`) and `SessionPlayerTests`.
  `Darkfoto.Verification.Core` keeps the harness half and references `Darkraise.Imaging.Testing`.
- The base namespaces move, renamed `Darkfoto.Engine.X` → `Darkraise.Imaging.X`. `Darkfoto.Engine` references
  `Darkraise.Imaging` through `DarkraisePath`, as `Darkfoto.App` references `Darkraise.Win32UI`.
- **NFR-18 narrows.** `verify-deps.ps1` and `SeparationGuardTests` change, in the same commit as the new reference,
  to forbid `Darkraise` and `Darkraise.Win32UI` and allow `Darkraise.Imaging`.
- Shard counts are recorded before and after across both repositories, and the sum is unchanged apart from the
  tests the phase adds.

### 3.4 Phase 1d — move the core (into the framework)

- Everything left in `src/Darkfoto.Engine` moves into `Darkraise.Imaging`, renamed per D-IM6, in one pass. The
  `Darkfoto.Engine` project is deleted and D-IM11's grants are removed. darkfoto's projects reference
  `Darkraise.Imaging` and `Darkfoto.Engine.Native`. `src/Darkfoto.Engine.Gpu` is re-pointed at `Darkraise.Imaging`.
  `EngineBuildGuard`'s messages (`EngineBuildGuard.cs:29,37`) name the new assembly.
- **The `.dfp` surface is unchanged.** A test reads `.dfp` files written by darkfoto's last pre-move build (a raster
  document, a layered PSD import, a text and shape document, and a developed raw-linked document) and writes each
  back. It compares the packages entry by entry: the same entry names, and byte-identical manifest, tiles, profiles
  and metadata. Entry timestamps are ignored, since `DfpWriter` stamps the current time (`DfpWriter.cs:79-95`), and
  `preview.png` is compared after decoding, as pixels. The raw-linked file runs in `Darkfoto.Engine.Native.Tests`
  with `LibRawDecoder` registered.
- The rest of `tests/Darkfoto.Engine.Tests` moves to `tests/Darkraise.Imaging.Tests`. Tests that need
  `Darkfoto.Engine.Native` are already in `Darkfoto.Engine.Native.Tests` from 1a, and the harness tests in
  `Darkfoto.Verification.Tests` from 1c.
- **Assets split, each repository owning a complete root.** The framework gets
  `tests/Darkraise.Imaging.Tests/assets/verification/`, keeping the `assets/verification` names the corpus tests
  walk to. It holds the goldens and fixtures the moved tests read, `icc`, `dcp`, `psd`, `format-roundtrip`,
  `malformed`, its own `register.json` with the entries for those assets, and its own `tolerances.json` with the
  rows its tests use. darkfoto keeps `raw`, `presets`, `targets`, `sessions`, and a `register.json` and
  `tolerances.json` holding its remaining entries and rows. `VerificationAssets` locates its own repository's root
  in each. The framework's `.gitattributes` adopts darkfoto's LFS rule for
  `tests/Darkraise.Imaging.Tests/assets/verification/corpus/**`, with the same text exemptions.
- **D23 in both repositories.** `verify-tolerances.ps1` diffs against `origin/main`, which the framework does not
  have. The framework's rule becomes a test comparing `tolerances.json` with a committed
  `tolerances.baseline.json`: any loosened row must carry a `decisionRef` absent from the baseline, and the
  baseline is updated in the same commit that adds one. darkfoto's gate keeps working on its remaining rows.
- `verify-deps.ps1` and `SeparationGuardTests` are deleted (D-IM7 replaces them). `verify-register.ps1` checks
  darkfoto's remaining register. `verify-aot.ps1`, `verify-format.ps1`, `verify-licenses.ps1` and
  `verify-startup-path.ps1` are unchanged in purpose.

### 3.5 What darkfoto looks like afterwards

`src/Darkfoto.App`, `src/Darkfoto.Engine.Native`, `src/Darkfoto.Engine.Gpu`, `tests/Darkfoto.App.Tests`,
`tests/Darkfoto.Engine.Native.Tests`, `tests/Darkfoto.Verification.Core` (harness half),
`tests/Darkfoto.Verification.Tests`, `tests/Darkfoto.Benchmarks` and `tests/Darkfoto.GuiVerify`. darkfoto's design
documents stay in darkfoto as its design record; `src/Darkraise.Imaging/README.md` maps the namespaces and points at
them. This step ships as darkfoto `v0.37`; the deferred texture spec becomes `v0.38` when it resumes.

### 3.6 AOT

- `Darkraise.Imaging` sets `IsAotCompatible`, so the trim and AOT analysers run on every build and, under D-IM9,
  fail it.
- darkfoto's `verify-aot.ps1` publishes and runs the app and `dfverify`, which now include `Darkraise.Imaging` and
  `Darkfoto.Engine.Native`; it is the end-to-end proof and must pass after every phase.
- The x86-64-v3 floor is per exe. `KernelDispatch` (`Kernels/KernelDispatch.cs:16-45`) has 256-bit, 128-bit and
  scalar paths; other kernels (`CompositeKernels.cs:47-70`, `PyramidMath.cs:22`, `SpatialKernels.cs:44,154`) have
  256-bit and scalar only. A consumer without the floor is therefore slower, not wrong. `src/Darkraise.Imaging/
  README.md` says so and names the property.

### 3.7 Plan shape

One plan with four phases. Each phase ends at a checkpoint where every check of §5.1 is green and the owner can
merge: 1a and 1b touch darkfoto only; 1c and 1d touch both repositories and merge framework first.

## 4. Out of scope, deliberately

- **Steps 2 and 3** (§0): their own specs.
- **A managed WebP or raw decoder.** WebP's lossy and lossless codecs and a raw decoder are each a project of their
  own; they stay behind seams.
- **New engine behaviour.** Nothing renders, saves or opens differently. The only new paths are a missing decoder's
  (§3.1). No public API is redesigned beyond D-IM6's renames, the seams and 1b's type moves.
- **Fixing WebP's write flag.** The registry advertises WebP write while export refuses it (§1.2). It is recorded as
  a finding and left as it is.
- **Splitting the core into finer layers** (D-IM4).
- **The v0.37 texture work**, deferred by the owner. Its spec is on darkfoto's `build/v0.37` branch
  (`docs/superpowers/specs/2026-10-05-v0.37-develop-texture-design.md`), not on `main`.
- **Cross-platform support.** WIC and DirectWrite tie the assembly to Windows, as Win32UI is.

## 5. Verification

### 5.1 Equivalence, every phase

- The engine tests run in namespace shards, one at a time, with free memory checked between them: darkfoto's
  engine suite before 1c, and from 1c the union of the framework's imaging suite and darkfoto's native and
  verification suites. Every test passes, and the total equals the pre-phase total plus the tests the phase adds,
  shard by shard.
- darkfoto's app suite passes in full.
- The framework's existing suite passes through `tools/test.sh`. The imaging suite runs through its own shard
  script, which invokes the Microsoft Testing Platform executable with its own filter syntax and reaps
  `Darkraise.Imaging.Tests.exe` itself, since `tools/test.sh` reaps only `testhost`.
- The modder builds (`dotnet build src/DarkraiseModder/DarkraiseModder.csproj`) and its headless regression
  (`scripts/run-regression.ps1`) passes.
- `verify-aot.ps1` passes, smokes included, and these GUI checks pass standalone: `develop-crop`, `develop-detail`,
  `develop-mode`, `develop-preset`, `raw-reopen`, `crop-and-rotate` and `layer-mask`.
- `develop.scrub` and `develop.scrub.detail` are measured against the pre-move build in three alternating pairs and
  must be within 5% of it (a move must not cost time).

### 5.2 New tests

- §3.1's ICC oracle and malformed set, the seam tests, and the sink's byte-identity on the corpus.
- §3.2's architecture test.
- D-IM7's reference guard and D-IM11's grant guard.
- §3.4's `.dfp` round trip on files written before the move.
- The D23 tolerance test that replaces `verify-tolerances.ps1` in the framework.

### 5.3 What is not re-proven

A move cannot be mutation-swept meaningfully; the guard is that every test moves and passes, counted. The plan
records the before and after counts per shard in its ledger.

## 6. Risks

- **The core move is one large pass**, about 52,000 lines and roughly 2,500 tests. The mitigations are that 1a and
  1b leave nothing but a mechanical move, that the move commit holds only renames and namespace edits (D-IM10), and
  that the counted equivalence of §5.1 is run before the commit.
- **Memory.** The `Formats` shard needs about 3.4 GB on an 8 GB machine. The imaging suite stays out of the
  framework's default run and is run by shard (§5.1).
- **The 1c window.** Between 1c and 1d, darkfoto's core compiles against framework internals through D-IM11's
  grants. A darkfoto change on `main` in that window could need a framework change; the window is kept to one plan
  and no darkfoto feature work runs in it.
- **Git LFS in the framework** is new there. Cloning the framework to run the PSD corpus tests needs `git lfs`;
  without it the corpus tests fail on pointer files, as they do in darkfoto today.
- **Licensing.** Moving darkfoto's code into the framework licenses it MIT. That is the owner's code and the owner's
  choice, recorded here so it is not a surprise; no third-party code moves.
- **The ICC reader may differ from LittleCMS on a profile nobody has.** The oracle covers every profile the tests
  use and a generated set; a profile outside both is the residual risk, and the reader rejects what it cannot read
  rather than guessing.
- **Two test runners in one solution.** VSTest for `Darkraise.Tests`, Microsoft Testing Platform for the imaging
  tests; each has its own command (§5.1).

## 7. Definition of done

- Phases 1a to 1d are merged in both repositories (framework first, then darkfoto), by the owner.
- Every check of §5.1 is green after 1d, and the counts are recorded.
- `Darkfoto.Engine` no longer exists; `lcms2.dll` is gone from darkfoto; `Darkraise.Imaging` references only .NET
  and grants internals only to its own test projects.
- darkfoto's `CHANGELOG.md` and release train record the step; the framework's `CHANGELOG.md` records the new
  assembly.
- The programme register's row for step 1 is `done`, and steps 2 and 3 are `open`.

## 8. What the review corrected, and why it is recorded

1. **Major: 1c could not compile.** The core uses about 17 internal base types, and the draft granted internals to
   the tests only. D-IM11 (owner's choice) adds a temporary grant; 1b adds the inventory it needs.
2. **Major: the decoder seams could not carry what crosses today.** Both decoders write into the engine's internal
   tile store. D-IM12 streams rows into an engine-owned public sink.
3. **Major: the raw-linked `.dfp` rule would have regressed files that work today.** A v0.23+ file never reaches
   LibRaw. Only the v0.20–v0.22 fallback degrades, through its existing exit.
4. **Major: the ICC oracle had no inputs.** LittleCMS is also the tests' ICC writer, built-ins have no ICC bytes and
   the corpus embeds none. Generated fixtures are committed; shared tag data is legal; tabulated-curve tolerance
   matches LittleCMS's 16-bit evaluation.
5. **Major: the asset split broke `VerificationAssets`.** Each repository now owns a complete root with its own
   register and tolerances, at the path the corpus tests walk to, and the corpus is under LFS (D-IM8).
6. **Major: the test-support split ignored what the tests use.** `TempHygiene` moves to the testing library, the
   JSON context splits, and darkfoto gains `Darkfoto.Verification.Tests` for its harness's tests.
7. **Major: 1c left darkfoto red.** `verify-deps.ps1` and `SeparationGuardTests` forbid any darkraise reference;
   they narrow at 1c and go at 1d.
8. Minors: the architecture test works on namespaces with a root allowlist; `ImportWarning` stays in `Formats`
   behind a colour-policy outcome; the codec seam keeps the persisted `FileFormat` enum and reproduces WebP's
   decode-only behaviour; the `Gpu` placeholder project; the `.dfp` comparison by entry; the D23 baseline; the
   modder's path reference; `dfverify` needs the native project; the test runners; the kernel paths; the full list
   of Windows DLLs; how base tests are chosen; the testing library's settings and packing.
9. Nits: file counts, the texture spec's branch, the description-record fallback, the testing namespace, the build
   guard's messages.

It is recorded because findings 1, 2 and 7 would each have stopped the first task of their phase, and findings 3
and 4 would have shipped a regression and a test that could not run.
