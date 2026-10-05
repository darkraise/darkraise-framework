# Darkraise.Imaging — moving darkfoto's engine into the framework

**Written 2026-10-05**, from a read of darkfoto at `efe773ef` (its `main`, branched as `build/imaging-engine`),
darkraise-framework at `c982c891` (its `master`, branched as `feat/imaging-engine`) and darkraise-modder at
`59695eac`. Designed in conversation with the owner, who approved every section before this draft was written.

**Why.** The owner's request: "bring as much as possible features to framework, only features that do not
depend on external library and we can implement it ourself, fully nativeAOT support", so that other apps on the
framework, starting with darkraise-modder, get "a real image editor" instead of exporting to Photoshop and
importing back. The modder's own editor (its spec E6, `docs/superpowers/specs/2026-09-25-image-editor-design.md`)
is single-layer and rules out layers, text, shapes, selection moves, the clipboard and adjustments, which is most
of what darkfoto has.

**Standing constraints.** Everything that moves builds under Native AOT with zero warnings. darktable is GPL-3.0
and is not read. The framework's core rule holds: `Darkraise` itself stays BCL-only; imaging is a separate
project. Windows' own components (WIC, DirectWrite, kernel32) are allowed (owner's ruling); third-party native
libraries are not.

## 0. The programme

Three steps, each its own spec, plan and release, in this order (register:
`docs/superpowers/registers/2026-10-05-imaging-programme.md`):

1. **The engine moves** (this spec). darkfoto's UI-free engine becomes `Darkraise.Imaging`, and darkfoto consumes
   it.
2. **The embeddable editor.** darkfoto's Win32UI app layer (canvas, tool rail, tools, options bar, layers,
   history and properties panels, adjustment dialogs) becomes `Darkraise.Imaging.Editor`, hosted in a tab through
   host interfaces for files, preferences, shortcuts and faults. darkfoto's shell is its first host.
3. **The modder adopts it.** The E6 canvas is replaced by the embedded editor; TEX, GI, PNG and DDS register as
   codec plug-ins (§3.3); save flattens and re-encodes under E6's existing encoder rules.

The order is forced: the editor cannot move before the engine it calls, and the modder cannot host an editor
that does not exist. darkfoto consumes steps 1 and 2 as they land, which satisfies the framework's rule that a
capability needs a concrete consumer.

## 1. What is there

### 1.1 darkfoto's engine

- `src/Darkfoto.Engine` is about 57,000 lines in 39 namespaces under `Darkfoto.Engine.*`, `net10.0`, with zero
  darkraise references, enforced by `build/verify-deps.ps1` (NFR-18). Its only `InternalsVisibleTo` is
  `Darkfoto.Engine.Tests`, so `Darkfoto.App`, the benchmarks and the GUI checks use its public surface only.
- `tests/Darkfoto.Engine.Tests` holds 2,726 tests in 26 namespace shards (`docs/v0.36-deferred-findings.md`),
  on xUnit v3, about 3 MB tracked. The `Formats` shard holds about 3.4 GB and must run alone on this 8 GB machine.
- The engine tests use `tests/Darkfoto.Verification.Core` (37 files) and read `assets/verification`: goldens and
  fixtures (about 3 MB in `golden`, `develop`, `effects`, `paint`, `shapes`, `sessions`), `tolerances.json`, and
  a corpus of 70 MB (`psd` 45 MB, `raw` 24 MB, `dcp` 240 KB, `format-roundtrip`, `malformed`).
  `Verification.Core` mixes test support (`ImageCompare`, `ToleranceTable`, `ToleranceLoosening`, `GoldenInputs`,
  `PixelBuffer`, `Png`, `ReferenceDocumentFactory`, `RenderProbe`, `VerificationAssets`, `AssetRegister`) with
  darkfoto's harness (`BenchmarkHarness`, `BenchmarkTargets`, `Rows`, `SessionPlayer`, `CrashInjectionRunner`,
  `HardwareFingerprint`, `JobObject`, `SimdSpike`, `AssemblyRefInspector`, `TempHygiene`).
- Build settings (`darkfoto/Directory.Build.props`): `Nullable`, `ImplicitUsings`, `AllowUnsafeBlocks`,
  `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`, `IsAotCompatible`, and an AOT instruction-set
  floor of `x86-64-v3` for exes (D31). csharpier at `printWidth` 100.
- darkfoto has no licence file. The framework is MIT.

### 1.2 What the engine calls outside .NET

| Library | Kind | Where it is used |
|---|---|---|
| LittleCMS (`lcms2.dll`) | third-party | `Color/ColorEngine.cs:94-252` only, and only to **read** ICC profiles: the tone-curve tags, the three colourant tags, the description and the colour-space class. Every colour transform is already managed code. |
| LibRaw (`libraw.dll`) | third-party | `Formats/Raw/*`, called directly from `Formats/DocumentManager.Open.cs:152` and `Formats/Dfp/DfpDocumentSerializer.cs:1207` |
| libwebp (`libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll`) | third-party | `Formats/WebP/*`, called directly from `DocumentManager.Open.cs:249` |
| WIC | Windows | `Formats/Wic/*`: PNG, JPEG, TIFF and the other WIC codecs, and the clipboard |
| DirectWrite | Windows | `Interop/DWrite*.cs`: the text tool, font catalogue and glyph rasteriser |
| kernel32 | Windows | `Formats/AtomicFile.cs` |

`RawCameraColor`, the DCP parser (`Formats/Dcp`), the PSD reader and writer, and the `.dfp` format are managed.

### 1.3 The engine is not layered

A type-use census of the engine's top-level folders (each folder's references to types declared uniquely in
another) shows one strongly connected core. `Documents` uses `Develop`, `Ops`, `Selections`, `Text`,
`Transforms`, `Vector`, `Compositing` and `Formats`, and each of those uses `Documents`. Below it sits a base that
is nearly clean. Its only references upward are these:

| From | To | Types |
|---|---|---|
| `Color/ColorEngine.cs`, `ColorProfile.cs`, `ColorTransform.cs`, `ColorPolicies.cs` | `Documents`, `Formats` | `ColorProfileId`; `MalformedFileException`, `UnsupportedFormatException`; `ExportColorMode`, `ImportWarning`, `ImportWarningKind` |
| `Color/DepthMath.cs`, `Kernels/DepthConvertKernel.cs` | `Documents` | `ColorDepth` |
| `Kernels/ColorConvertKernel.cs`, `Kernels/DepthConvertKernel.cs` | `Documents` | `CommandContext` |
| `Rendering/ITransformableContent.cs` | `Transforms` | `TransformModel` |
| `EngineOptions.cs`, `EngineRuntime.cs` (root) | `Recovery`, `Formats` | `RecoveryOptions`; `RecoveryManager`, `StorageHygiene`, WIC types, `ClipboardCodec`, `ICameraProfileResolver` |

(The census also matched `Equals`, `Scope` and `FromSurface` as type names; those are false positives.)

### 1.4 The framework and the modder

- The framework is a `.slnx` of BCL-only `Darkraise`, `Darkraise.Win32UI` and provider projects, one test project
  (`tests/Darkraise.Tests`, about 9,000 facts, xUnit 2.9.3), csharpier at `printWidth` 130, and the rules in its
  `CLAUDE.md`: in-place cross-repo branches, local commits only, `docs/superpowers/` git-ignored (new files need
  `git add -f`), plans executed subagent-driven.
- `Darkraise` already holds game formats the modder uses: KTEX with BC1/BC3 (`Games/DontStarve/Formats`) and
  GI (`Games/SpaceRanger/Res/Formats/Gi`).
- darkfoto builds against the framework by path (`DarkraisePath`, default `../../Personal/darkraise-framework`).
  The modder does too, and does not reference anything this spec adds.

## 2. Decisions taken

- **D-IM1 — Three steps, engine first (owner's choice).** §0.
- **D-IM2 — Windows components may be used; third-party native libraries may not (owner's ruling).** WIC,
  DirectWrite and kernel32 move with the engine.
- **D-IM3 — Move, and darkfoto consumes (owner's choice).** There is one copy. darkfoto keeps only what needs
  LibRaw or libwebp, behind seams. NFR-18 is retired in darkfoto and replaced by D-IM7's guard in the framework.
- **D-IM4 — Four phases: seams, untangle the base, move the base, move the core (owner-approved).** Each leaves
  darkfoto, the framework and the modder building and every suite green. Bottom-up layering of the core was the
  owner's first choice; §1.3 showed there are only two layers, so the core moves as one unit. Rejected: refactoring
  `Documents` so the core splits further. It would redesign the hub of the engine before anything moves, for no
  gain to the modder.
- **D-IM5 — A managed ICC reader replaces LittleCMS (owner's choice).** It reads exactly what `ColorEngine`
  reads today, and is proven against LittleCMS before `lcms2.dll` is deleted (§3.1).
- **D-IM6 — Names (owner's choice).** Namespaces map `Darkfoto.Engine.X` → `Darkraise.Imaging.X`. Types with a
  Darkfoto name get a neutral one (`DarkfotoEngineException` → `ImagingException`; the full list is in the plan).
  The `.dfp` format, its `Dfp*` types, its member names and its schema numbers stay byte-for-byte, so every
  darkfoto file opens unchanged.
- **D-IM7 — `Darkraise.Imaging` references only .NET.** Not `Darkraise`, not `Darkraise.Win32UI`. A framework
  test reads the built assembly's references and fails on anything outside `System.*`, `Microsoft.Win32.*` and
  `netstandard`, replacing `verify-deps.ps1`.
- **D-IM8 — Tests and the fixtures they read move together, the PSD corpus included (owner's choice).** The raw
  corpus (24 MB) stays in darkfoto with LibRaw.
- **D-IM9 — darkfoto's quality bar moves with the code.** `Darkraise.Imaging` and its tests set
  `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended` in their own project files rather than inherit
  the framework's looser defaults. The imaging tests stay on xUnit v3 in their own project rather than be ported
  to the framework's v2.
- **D-IM10 — Moved code takes the framework's formatting,** csharpier at 130, in a commit of its own straight
  after each move, so a move commit is renames and namespace edits only.

## 3. Design

### 3.1 Phase 1a — seams (in darkfoto)

**The ICC reader.** `Color/IccProfileReader.cs` parses:

- the header: size, the colour-space signature (RGB, gray, CMYK mapped to `ColorSpaceClass` as today), the
  device class and the version;
- the tag table, rejecting overlapping or out-of-bounds tags;
- `rXYZ`, `gXYZ` and `bXYZ` (`XYZType`, s15Fixed16);
- `rTRC`, `gTRC` and `bTRC`: `curveType` with zero entries (identity), one (gamma, u8Fixed8) or a table
  (u16, linearly interpolated), and `parametricCurveType` functions 0 to 4;
- `desc`: `textDescriptionType` (v2, ASCII part) or `multiLocalizedUnicodeType` (v4, the en-US record or else the
  first).

A malformed profile throws `MalformedFileException`, and an unsupported one `UnsupportedFormatException`, at the
points `ColorEngine` throws them today. `ColorEngine.LoadProfile` calls the reader; the rest of `ColorEngine` is
unchanged.

**Its oracle.** Before `LibLcms2Native` is removed, a test reads every ICC profile available to darkfoto with
both readers and compares the resulting `ColorProfile`s. Those profiles are the built-in profiles' own ICC bytes,
every profile embedded in the corpus, and a generated set covering each curve type, both description types, and
v2 and v4 headers. Colourants must be equal, tone curves within 1e-5 at the sample points `ColorEngine` uses, and
descriptions and classes equal. A malformed set (truncated header, tag past the end, overlapping tags, a curve
with a huge count) must fail in both. The oracle test is deleted with `lcms2.dll`, in the same commit, and its
last green run is recorded in the plan's ledger.

**The raw seam.** `Formats/IRawDecoder.cs` (public):

```csharp
public interface IRawDecoder
{
    bool CanDecode(ReadOnlySpan<byte> header, string? extension);
    RawCameraSpaceImage DecodeCameraSpace(Stream source, CancellationToken ct); // today's RawDecoder.DecodeCameraSpace result
    RawCameraColor ReadCameraColor(ReadOnlyMemory<byte> raw);
}
```

The signatures above are illustrative (`RawCameraSpaceImage` stands for whatever `RawDecoder.DecodeCameraSpace` returns today); the plan fixes them from today's call sites, without changing what crosses the seam. `EngineOptions` gains
`IRawDecoder? RawDecoder`. With none:

- probing a raw file reports it unsupported, and opening it throws `UnsupportedFormatException` naming the
  missing decoder;
- a `.dfp` whose develop section links a raw file opens: the base layer as saved, the develop section kept
  unchanged for write-back as an unknown section is today, and an `ImportWarning` saying the raw link needs a
  raw decoder. Entering Develop on it is refused with the same reason.

**The codec seam.** `Formats/IImageCodecPlugin.cs` (public): a format id, file extensions, a signature probe, a
decode to a tile surface, an optional encode, and the flags `CodecRegistry` already reports. `CodecRegistry`
gains `Register(IImageCodecPlugin)` and consults plug-ins after its built-in codecs; `DocumentManager.Open` and
export dispatch through it. `EngineOptions` gains `IReadOnlyList<IImageCodecPlugin> Codecs`. WebP becomes a plug-in.

**`Darkfoto.Engine.Native`** is a new darkfoto project holding `LibRawNative`, `RawDecoder` (now
`LibRawDecoder : IRawDecoder`), `RawDecodeCounters`, `LibWebPNative` and `WebPCodec` (now a plug-in), with the
`native/win-x64` DLLs as its `Content`. `Darkfoto.App` references it and fills `EngineOptions` at start-up.
`CLAUDE.md`'s LibRaw binding rule names the new path. `verify-licenses.ps1`'s list loses `lcms2.dll`. The raw
and WebP tests move to `tests/Darkfoto.Engine.Native.Tests`.

**Seam tests.** Each seam is tested registered and unregistered: a raw open with and without a decoder, a raw-
linked `.dfp` without one (opens, warns, refuses Develop, saves the develop section back byte-identical), a
plug-in found by signature and by extension, and a built-in codec winning over a plug-in that claims the same
signature.

### 3.2 Phase 1b — untangle the base (in darkfoto)

The upward references of §1.3 are cut so the base compiles with no reference to the core:

- `ColorProfileId` and `ColorDepth` move to `Color`; `MalformedFileException`, `UnsupportedFormatException` and
  their base move to the engine root; `ExportColorMode`, `ImportWarning` and `ImportWarningKind` move to `Color`
  (they are colour-policy outcomes). Namespaces follow the files. Each move is a type move with no behaviour
  change.
- `ColorConvertKernel` and `DepthConvertKernel` take the values they read off `CommandContext` as parameters;
  their callers in the core pass them.
- `ITransformableContent` takes the part of `TransformModel` it needs through an interface declared in
  `Rendering`, or moves to `Transforms` if no caller in the base uses it; the plan picks by the call sites.
- `EngineRuntime` and `EngineOptions` are classed as core, not base.

**The proof** is an architecture test in the engine tests: the base folders (`Primitives`, `Memory`,
`Diagnostics`, `Tiles`, `Color`, `Kernels`, `Scheduling`, `Rendering`, `Gpu`) reference no type declared in any
other folder. It runs on the engine assembly's metadata (`System.Reflection.Metadata`), not on text, and it is
what makes 1c a pure move.

### 3.3 Phase 1c — move the base (into the framework)

- **`src/Darkraise.Imaging/Darkraise.Imaging.csproj`**: `net10.0`, `IsAotCompatible`, `AllowUnsafeBlocks`,
  `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended` (D-IM9),
  `InternalsVisibleTo` `Darkraise.Imaging.Tests`. Added to `Darkraise Framework.slnx`.
- **`tests/Darkraise.Imaging.Tests`**: xUnit v3, the moved base tests, and D-IM7's reference guard.
- **`tests/Darkraise.Imaging.Testing`**: a test-support library holding the half of `Verification.Core` that
  the moved tests use (§1.1), moved, not copied. darkfoto's `Verification.Core` keeps the harness half and
  references this library. Each type is assigned in the plan by which tests use it.
- The base folders move with `Darkfoto.Engine.X` → `Darkraise.Imaging.X`. `Darkfoto.Engine` references
  `Darkraise.Imaging` by path through `DarkraisePath`, as `Darkfoto.App` references `Darkraise.Win32UI`.
- The base tests move with their fixtures. Shard counts are recorded before and after; every moved test passes in
  its new home, and the sum over both repositories equals the count before the move.

### 3.4 Phase 1d — move the core (into the framework)

- Everything left in `src/Darkfoto.Engine` moves into `Darkraise.Imaging`, renamed per D-IM6, in one pass. The
  `Darkfoto.Engine` project is deleted; darkfoto's projects reference `Darkraise.Imaging` and
  `Darkfoto.Engine.Native`.
- Darkfoto-named types are renamed (D-IM6). The `.dfp` surface is not touched: a test reads a `.dfp` written by
  darkfoto's last pre-move build and writes it back byte-identical, for a raster document, a layered PSD import, a
  text and shape document, and a developed raw-linked document (the last with `LibRawDecoder` registered from the
  Native tests).
- The rest of `tests/Darkfoto.Engine.Tests` moves to `tests/Darkraise.Imaging.Tests`, except tests that need
  `Darkfoto.Engine.Native` (raw decode, the raw corpus, WebP), which are already in
  `Darkfoto.Engine.Native.Tests` from 1a. `assets/verification`'s goldens, `tolerances.json`, `dcp`, `psd`,
  `format-roundtrip` and `malformed` move to the framework's `tests/Darkraise.Imaging.Tests/Assets`;
  `VerificationAssets` resolves them from there. darkfoto keeps `raw`, `presets`, `targets`, `sessions` and
  `register.json`, which its harness, benchmarks and GUI checks read.
- `verify-tolerances.ps1`'s rule (D23: a loosened tolerance row needs a new `decisionRef`) becomes a framework test
  over the moved `tolerances.json`; darkfoto's gate is deleted. `verify-register.ps1` checks only the assets darkfoto
  kept. `verify-deps.ps1` is deleted (D-IM7 replaces it). `verify-aot.ps1`, `verify-format.ps1`,
  `verify-licenses.ps1` and `verify-startup-path.ps1` are unchanged in purpose.

### 3.5 What darkfoto looks like afterwards

`src/Darkfoto.App`, `src/Darkfoto.Engine.Native`, `tests/Darkfoto.App.Tests`, `tests/Darkfoto.Engine.Native.Tests`,
`tests/Darkfoto.Verification.Core` (harness half), `tests/Darkfoto.Benchmarks` and `tests/Darkfoto.GuiVerify`.
darkfoto's design documents stay in darkfoto as its design record; `src/Darkraise.Imaging/README.md` maps the
namespaces and points at them. This step ships as darkfoto `v0.37`; the deferred texture spec becomes `v0.38` when it resumes.

### 3.6 AOT

- `Darkraise.Imaging` sets `IsAotCompatible`, so the trim and AOT analysers run on every build and, under D-IM9,
  fail it.
- darkfoto's `verify-aot.ps1` publishes and runs the app and `dfverify`, which now include `Darkraise.Imaging`;
  it is the end-to-end proof and must pass after every phase.
- The x86-64-v3 floor is per exe. The kernels keep their scalar and 128-bit paths, so a consumer without the floor
  is slower, not wrong; `src/Darkraise.Imaging/README.md` says so and names the property.

### 3.7 Plan shape

One plan with four phases. Each phase ends at a checkpoint where every check of §5.1 is green and the owner can
merge: 1a and 1b touch darkfoto only; 1c and 1d touch both repositories and merge framework first.

## 4. Out of scope, deliberately

- **Steps 2 and 3** (§0): their own specs.
- **A managed WebP or raw decoder.** WebP's lossy and lossless codecs and a raw decoder are each a project of
  their own; they stay behind seams.
- **New engine behaviour.** Nothing renders, saves or opens differently, apart from the seams' unregistered
  paths (§3.1). No public API is redesigned beyond the renames of D-IM6 and the seams.
- **Splitting the core into finer layers** (D-IM4).
- **The v0.37 texture work**, deferred by the owner (darkfoto
  `docs/superpowers/specs/2026-10-05-v0.37-develop-texture-design.md`).
- **Cross-platform support.** WIC and DirectWrite tie the assembly to Windows, as Win32UI is.

## 5. Verification

### 5.1 Equivalence, every phase

- darkfoto's engine suite (or, from 1c, the union of the framework's imaging suite and darkfoto's native suite)
  runs in namespace shards, one at a time, with free memory checked between them. Every test passes and the total
  equals the pre-phase total plus the tests the phase adds, shard by shard.
- darkfoto's app suite passes in full.
- The framework's existing suite passes, and the modder builds (`dotnet build
  src/DarkraiseModder/DarkraiseModder.csproj`) and its headless regression (`scripts/run-regression.ps1`) passes.
- `verify-aot.ps1` passes, smokes included, and the GUI checks darkfoto ran at v0.36 pass standalone
  (`develop-crop`, `develop-detail`, `develop-mode`, `develop-preset`, `raw-reopen`) plus `crop-and-rotate` and
  `layer-mask`, which exercise engine paths outside Develop.
- `develop.scrub` and `develop.scrub.detail` are measured against the pre-move build in three alternating pairs
  and must be within 5% of it (a move must not cost time).

### 5.2 New tests

- §3.1's ICC oracle and malformed set, the seam tests, and the raw-linked `.dfp` without a decoder.
- §3.2's architecture test.
- D-IM7's reference guard.
- §3.4's `.dfp` byte-identity on files written before the move.
- The tolerance-rule test that replaces `verify-tolerances.ps1`.

### 5.3 What is not re-proven

A move cannot be mutation-swept meaningfully; the guard is that every test moves and passes, counted. The plan
records the before and after counts per shard in its ledger.

## 6. Risks

- **The core move is one large pass**, about 52,000 lines and roughly 2,500 tests. The mitigations are that 1a and
  1b leave nothing but a mechanical move, that the move commit holds only renames and namespace edits (D-IM10),
  and that the counted equivalence of §5.1 is run before the commit.
- **Memory.** The imaging suite's `Formats` shard needs about 3.4 GB, the framework's `tools/test.sh` runs the
  whole framework suite by default, and the machine has 8 GB. The imaging tests stay out of the framework's default
  run and are run by namespace shard, which the plan scripts.
- **Two copies of shared types during 1c.** Between 1c and 1d, darkfoto's core references base types from the
  framework. A darkfoto change on `main` in that window would need a framework change; the window is kept to one
  plan and no darkfoto feature work runs in it.
- **Licensing.** Moving darkfoto's code into the framework licenses it MIT. That is the owner's code and the owner's
  choice, recorded here so it is not a surprise; no third-party code moves.
- **The ICC reader may differ from LittleCMS on a profile nobody has.** The oracle covers every profile darkfoto
  holds and a generated set; a profile outside both is the residual risk, and the reader rejects what it cannot
  read rather than guessing.
- **xUnit v3 beside v2** in one solution: two test projects with different runners. Each is run by its own
  command, and `tools/test.sh` keeps targeting `Darkraise.Tests`.

## 7. Definition of done

- Phases 1a to 1d are merged in both repositories (framework first, then darkfoto), by the owner.
- Every check of §5.1 is green after 1d, and the counts are recorded.
- `Darkfoto.Engine` no longer exists; `lcms2.dll` is gone from darkfoto; `Darkraise.Imaging` references only .NET.
- darkfoto's `CHANGELOG.md` and release train record the step; the framework's `CHANGELOG.md` records the new
  assembly.
- The programme register's row for step 1 is `done`, and steps 2 and 3 are `open`.
