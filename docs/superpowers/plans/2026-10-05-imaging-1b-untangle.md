# Imaging Phase 1b — Untangle the Base Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Inside darkfoto, cut every reference from the engine's base namespaces to its core, prove it with an architecture test, and record what the pre-move engine writes so phases 1c and 1d can prove they change nothing.

**Architecture:** Phase 1b of the imaging engine move (spec §3.2, amended by its §10). Three colour types move into `Color`, the file-format exceptions and import warnings move to the engine's root namespace, `ITransformableContent` moves to `Transforms`, and the two colour kernels take their store, delta sink and cancellation as parameters instead of a `CommandContext`. `BaseLayerTests` scans the engine assembly's metadata and IL, and the base's source `using` lines, against a list of known upward references that each task shrinks until it is empty. A one-off generator then records five `.dfp` files and what this build writes when it re-saves them; `PreMoveDfpTests` holds every later build to those bytes. The phase also discharges two 1a follow-ups (register rows 4 and 5).

**Tech Stack:** C# 13 / .NET 10, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1, NativeAOT, csharpier 1.2.6 (width 100 in darkfoto), PowerShell 7.

**Spec:** `docs/superpowers/specs/2026-10-05-imaging-engine-design.md` (decisions D-IM1 to D-IM14, planning amendments in §9 and §10). Read §1.3, §3.2, §9 and §10 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — no task is heavy (the highest total is 4); every task is self-implemented.

**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 16 / coherence 18 / coverage 16 / assumptions 12 (round 1)

## Global Constraints

- **Every code change is in darkfoto:** `C:/Repositories/Personal/darkfoto`, on a new branch `build/imaging-1b` cut from `main` (`3a709ee8` or later). This plan, its spec and the programme register live in the framework repository (`C:/Repositories/Personal/darkraise-framework`, branch `feat/imaging-engine`) and are only read there, except in Task 8. Run every darkfoto command from the darkfoto root; commit with `git -C C:/Repositories/Personal/darkfoto`.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the files a task names, and commit with `git commit -m "…" -- <paths>` whenever `git status` shows anything else staged.
- **Behaviour is unchanged** (spec §4). Every change is a type move, a parameter change, a comment, or a test; the single exception is Task 2, which makes a rejected plug-in list fail before the runtime allocates instead of after.
- The engine keeps zero darkraise references (NFR-18) throughout this phase.
- Native AOT stays warning-free: `pwsh build/verify-aot.ps1` must pass at the checkpoint (NFR-12).
- darktable is GPL-3.0 and is not read.
- `Directory.Build.props:19` sets `TreatWarningsAsErrors` and `:21` `AnalysisLevel latest-recommended`, for tests too; new code builds with zero warnings in darkfoto's projects. The framework projects darkfoto builds against emit hundreds of their own warnings; ignore lines whose path is under `darkraise-framework`.
- Formatting: `csharpier format <paths>` (the standalone CLI, not `dotnet csharpier`; darkfoto's `.csharpierrc` sets width 100). `pwsh build/verify-format.ps1` must pass after every task.
- Test commands (Release, in-process runner; this machine has 8 GB, so one suite at a time):
  - Build: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s)
  - Engine class: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class <Namespace.Class>`
  - Engine namespace shard: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-namespace <Namespace>` (exact match; sub-namespaces are separate shards)
  - Native suite: `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`
  - App suite: `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe`
  - Several `--filter-class` switches OR together. **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**, so run each kind in its own call and read the `total:` line.
  - After any build or test session: `dotnet build-server shutdown`, and confirm no `testhost`, `Darkfoto.*.Tests` or `Darkfoto.GuiVerify` process you started is still running.
- Run every build and test command with an explicit timeout. Never use a watch mode.
- Comments: none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-IM12`) and spec sections may appear.
- Commit after every task with a conventional message, subject ≤ 50 characters, imperative, no period. Nothing is pushed; the owner pushes and merges.

## Contracts

Paths are under `C:/Repositories/Personal/darkfoto` unless written in full.

- **The base** (spec §3.2): the namespaces `Darkfoto.Engine.{Primitives, Memory, Diagnostics, Tiles, Color, Kernels, Scheduling, Rendering, Gpu}` and their sub-namespaces, plus these root-namespace (`Darkfoto.Engine`) types: `DarkfotoEngineException`, `ScratchStorageException`, `GpuUnavailableException`, `ColorManagementException`, `FileFormatException`, `MalformedFileException`, `UnsupportedFormatVersionException`, `DiskFullException`, `ReadOnlyDestinationException`, `FileInUseException`, `CodecUnavailableException`, `RawDecodeException`, `UnsupportedFormatException`, `UnsupportedPlaceSourceException`, `NeedsDevelopException`, `ImportWarning`, `ImportWarningKind`. Everything else in the engine is **the core**.
- **`BaseLayerTests`** (`tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs`, namespace `Darkfoto.Engine.Tests.Architecture`): facts `BaseTypes_ReferenceOnlyTheBase` and `BaseSources_ImportOnlyBaseNamespaces`; two arrays, `KnownUpwardReferences` (entries `"<from type full name> -> <to type full name>"`) and `KnownCoreUsings` (entries `"<path relative to src/Darkfoto.Engine, forward slashes>: <namespace>"`). Task 3 creates it with 18 and 12 entries; Tasks 4, 5 and 6 delete the entries their moves remove; both arrays are empty after Task 6.
- **`Add-NamespaceUsing.ps1`** (`build/migration/Add-NamespaceUsing.ps1`): `-Namespace <ns> -Types <comma-separated names> -Roots <comma-separated dirs>`. For every `*.cs` under the roots, outside `bin` and `obj`, that mentions one of the names as a whole, case-sensitive word, declares a namespace other than `<ns>` or a child of it, and lacks `using <ns>;`, it inserts `using <ns>;` among the file's usings, keeping `System` usings first and a UTF-8 BOM if the file had one. Prints each file it changed and a count. Task 4 creates it; Tasks 4 and 5 use it, and phases 1c and 1d use it again.
- **Moved types** (Tasks 4 and 5): `Darkfoto.Engine.Color.ColorDepth` (`src/Darkfoto.Engine/Color/ColorDepth.cs`), `Darkfoto.Engine.Color.ColorProfileId` (`Color/ColorProfileId.cs`), `Darkfoto.Engine.Color.ExportColorMode` (`Color/ExportColorMode.cs`); `src/Darkfoto.Engine/FileFormatException.cs` and `src/Darkfoto.Engine/ImportWarning.cs` in namespace `Darkfoto.Engine`; `Darkfoto.Engine.Transforms.ITransformableContent` (`src/Darkfoto.Engine/Transforms/ITransformableContent.cs`). Members and bodies unchanged.
- **Kernel signatures** (Task 6): `ColorConvert.Convert(TileSurface src, ColorTransform transform, TileStore store, Action<TileDeltaSet> recordDelta, CancellationToken ct)` and `DepthConvert.Convert(TileSurface src, ColorDepth target, TileStore store, Action<TileDeltaSet> recordDelta)`; callers pass `ctx.Store`, `ctx.RecordDelta` and (for `ColorConvert`) `ctx.Cancellation`.
- **`CodecRegistry.Validate`** (Task 2): `internal static void Validate(IReadOnlyList<IImageCodecPlugin> plugins)`, throwing the same `ArgumentException`s the constructor throws today; `EngineRuntime`'s constructor calls it before anything else is allocated.
- **Pre-move `.dfp` fixtures** (Task 7): `assets/verification/corpus/dfp-premove/<name>.dfp` and `<name>.rewrite.dfp` for `<name>` in `raster`, `kitchen-sink-8`, `kitchen-sink-16`, `psd-layered`, `raw-linked`, in Git LFS, with `README.md` beside them in plain git. **`PreMoveDfp`** (`tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs`, `internal static`): `EngineNames`, `Directory()`, `Original(name)`, `Rewrite(name)`, `RewriteAsync(EngineRuntime, string source, string destination, CancellationToken)`, `AssertSamePackage(string expectedPath, string actualPath)`. **`PreMoveDfpTests`** (same folder): theory `SavingAPreMoveFile_WritesWhatThePreMoveBuildWrote(string name)`. Register entry `corpus.dfp-premove`.

## Assumptions (evidence)

- The upward references are exactly the 18 `KnownUpwardReferences` and 12 `KnownCoreUsings` entries Task 3 lists: `BaseLayerTests`, run on darkfoto `3a709ee8` on 2026-10-05, produced those two lists; a dry run of Tasks 3 to 6 on a throwaway worktree the same day ended with both empty and the solution building.
- The scripted moves of Tasks 4 and 5 compile: the same dry run applied them and `dotnet build darkfoto.sln -c Release` succeeded (2026-10-05). `Add-NamespaceUsing.ps1` changed 118 files for the colour types, 0 for `ITransformableContent` (its implementers already import `Transforms`) and 18 for the root types.
- Only two places name a moved type through a namespace qualifier: `tests/Darkfoto.Engine.Tests/Vector/ShapeRasterTests.cs:11` (`using ColorDepth = Darkfoto.Engine.Documents.ColorDepth;`) and `tests/Darkfoto.Engine.Tests/Formats/DfpMetadataRoundTripTests.cs:77` (`Darkfoto.Engine.Formats.Export.ExportColorMode.KeepWorkingProfile`) (`rg`, 2026-10-05).
- No moved type's name clashes with a type in darkfoto or the framework, and nothing persists a namespace-qualified type name: the only `GetType()` uses read `.Name` (`Document.cs:657`, `DfpNodeDtoConverter.cs:86`, others), so `.dfp` files and recovery stores are unaffected (`rg`, 2026-10-05).
- `ITransformableContent` has no caller in the base (`rg ITransformableContent src`, 2026-10-05), so spec §3.2's choice resolves to moving it to `Transforms`.
- `ColorConvert.Convert` and `DepthConvert.Convert` read only `ctx.Store`, `ctx.Cancellation` (`ColorConvert` only) and `ctx.RecordDelta`, and are called only at `StructuralCommands.cs:217`, `ConvertDepthCommand.cs:23` and `ProfileCommands.cs:171,187` (read 2026-10-05).
- Saving a `.dfp` is deterministic: the dry run's generator saved each of the five documents twice and the packages matched entry for entry, and `PreMoveDfpTests` passed against the generated fixtures (2026-10-05). The fixtures total about 5.5 MB; a raw-linked file built from the real Sony frame develops to 137 MB, which is why `raw-linked` uses D-IM13's stand-in decoder.
- `ScratchFile`'s constructor creates the scratch directory and file (`src/Darkfoto.Engine/Memory/ScratchFile.cs:24-38`) and `EngineRuntime` builds it before `DocumentManager` validates plug-ins (`EngineRuntime.cs:58-69`), so a rejected plug-in list leaves the directory behind today; Task 2's test observes that.
- **Unverified beyond this machine; the owner's first CI run verifies it:** that a `.dfp` re-save is byte-identical on another .NET 10 patch or CPU. Tile chunks are compressed by `DeflateStream` (`DeflateTileCodec.cs:16`), whose bytes come from the runtime's zlib, and the manifest records their offsets, lengths and CRCs. Every phase of this programme runs on this machine (.NET 10.0.12), where the generator showed two re-saves identical; the fixtures' README records the runtime so a CI difference is diagnosable.
- The kitchen-sink fixtures render a DirectWrite text layer with Windows-shipped fonts (`DocumentSerializerTests.cs:1217-1250`), so their cases carry `[SystemFontDependent]` (`tests/Darkfoto.Engine.Tests/Text/SystemFontDependentAttribute.cs`), which darkfoto's CI excludes (`build-test.yml:69`). The PSD fixture's text layers come in as stored pixels, not re-rendered text (FR-FILE-06).
- `BaseLayerTests`' root allowlist also names `GpuUnavailableException` and `ColorManagementException`, which spec §3.2 does not list: they share `DarkfotoEngineException.cs` with it, move with it at 1c, and no base type uses them.
- **Baseline counts** (`Darkfoto.Engine.Tests.exe --list-tests` on `main` `3a709ee8`, 2026-10-05; discovery counts, so compare discovery with discovery): 2,752 in total. Adjustments 31, Color 151, Compositing 139, Develop 672, Diagnostics 30, Documents 175, Effects 17, Formats 632, Goldens 40, History 49, Kernels 15, Memory 15, Paint 144, Paint.Inpainting 56, Primitives 3, Recovery 53, Runtime 4, Scheduling 3, Selections 98, Text 44, Tiles 32, Transforms 201, Vector 42, Verification 68, Viewports 34, and 4 in the root namespace.
- `.gitattributes:15-16` puts `assets/verification/corpus/**` in Git LFS; a README beside the fixtures needs its own exemption to stay readable.
- The framework repository's modder regression baseline: on 2026-10-05, `scripts/run-regression.ps1` in darkraise-modder (`59695eac`) against framework source identical to `master` `c982c891` reported 282 PASS and exactly five FAIL suites (`MODDER_CONTENTSEARCHTEST`, `MODDER_MODINFOCORPUSTEST`, `MODDER_PALETTEKEYTEST`, `MODDER_SAVEKEYTEST`, `MODDER_SCRIPTEDITTEST`). Spec §10 amends §5.1 to "no failure outside that set".

- **Borderline review score, decided:** assumptions scored 12 in review round 1 for cross-runtime `.dfp` determinism; it is recorded above as unverified beyond this machine rather than designed around, because every phase runs here and the owner's CI run will show it.

## Task index

1. Correct the stale comments from phase 1a
2. Validate codec plug-ins before the runtime allocates
3. Add the base-layer architecture test
4. Move the colour types into Color
5. Move the file-format exceptions, import warnings and ITransformableContent
6. Pass the kernels their store, delta sink and cancellation
7. Record what the pre-move engine writes
8. Phase 1b checkpoint

---

### Task 1: Correct the stale comments from phase 1a

**Files:**
- Modify: `src/Darkfoto.Engine/Color/IccProfileReader.cs:8-13`
- Modify: `src/Darkfoto.Engine/Color/ColorProfile.cs:42-43`
- Modify: `src/Darkfoto.Engine/Color/ColorTransform.cs:10,46`
- Modify: `src/Darkfoto.App/Dialogs/NewDocumentViewModel.cs:54-60`, `src/Darkfoto.App/Dialogs/NewDocumentDialog.View.cs:110-111`
- Modify: `src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs:19-20`
- Modify: `.github/workflows/build-test.yml:57`

**Interfaces:**
- Consumes: none.
- Produces: none.

**Items:** 4

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Cut the branch**

```bash
git -C C:/Repositories/Personal/darkfoto switch -c build/imaging-1b main
```

Expected: `Switched to a new branch 'build/imaging-1b'`.

- [ ] **Step 2: Replace each stale comment**

In `src/Darkfoto.Engine/Color/IccProfileReader.cs`, replace

```csharp
/// description, the three colourants and the three tone curves (D-IM5). It reproduces LittleCMS
/// 2.19.1's answers, which the oracle in the engine tests pins: a header it cannot read is
/// malformed, a tag-table entry it cannot use is skipped, a missing colourant is unsupported, and
/// a missing or unreadable curve falls back to sRGB's.
```

with

```csharp
/// description, the three colourants and the three tone curves (D-IM5). It reproduces LittleCMS
/// 2.19.1's answers, which an oracle confirmed before LittleCMS was removed: a header it cannot
/// read is malformed, a tag-table entry it cannot use is skipped, a missing colourant is
/// unsupported, and a missing or unreadable curve falls back to sRGB's.
```

In `src/Darkfoto.Engine/Color/ColorProfile.cs`, replace

```csharp
    // Canonical built-ins (canon #1): stable ids so cross-stage references and .dfp resolve. Stage 7 replaces
    // the synthetic matrices / empty ICC bytes with parsed ICC data; the ids stay byte-stable (doc 03).
```

with

```csharp
    // Canonical built-ins (canon #1): stable ids so cross-stage references and .dfp resolve. They carry
    // synthetic matrices and no ICC bytes; the ids stay byte-stable (doc 03).
```

In `src/Darkfoto.Engine/Color/ColorTransform.cs`, replace `} // Stage 7 broadens to doc 03's full set` with `}`, and replace the line `    // (Stage 7 still owes rendering intent.)` with `    // Rendering intents are not implemented; every conversion takes this one path.`

In `src/Darkfoto.App/Dialogs/NewDocumentViewModel.cs`, replace

```csharp
    // ColorProfile.IccBytes is empty for the built-ins and ColorEngine is a lcms2-pending stub, so the
    // "Load .icc..." affordance stays off until Stage 7 (doc 03).
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Bindable view-model surface the dialog reads off the instance alongside "
            + "Profiles; it becomes real instance state once Stage 7 lands ICC loading."
    )]
```

with

```csharp
    // The dialog lists only the built-in profiles: ColorEngine can read an .icc file, but no UI offers
    // one here yet (doc 03).
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Bindable view-model surface the dialog reads off the instance alongside "
            + "Profiles; it becomes real instance state once the dialog offers loading an .icc file."
    )]
```

In `src/Darkfoto.App/Dialogs/NewDocumentDialog.View.cs`, replace

```csharp
        // CanLoadIccProfile is permanently false this version (ColorEngine's ICC loader is Stage 7 work,
        // per NewDocumentViewModel's own remarks) — set once rather than re-read every SyncFields, since
```

with

```csharp
        // CanLoadIccProfile is permanently false this version (the dialog offers no .icc file, per
        // NewDocumentViewModel's own remarks) — set once rather than re-read every SyncFields, since
```

In `src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs`, replace

```csharp
    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read.</summary>
```

with

```csharp
    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read. Any other exception is not
    /// handled as a bad file and fails the open.</summary>
```

In `.github/workflows/build-test.yml`, replace

```yaml
        # Two categories are excluded here; neither is a skip, so the 0-skipped invariant holds.
```

with

```yaml
        # Two categories are excluded here; neither is a skip, so this step reports 0 skipped.
```

- [ ] **Step 3: Confirm nothing stale is left and the solution builds**

Run: `rg -n "Stage 7|lcms2|oracle in the engine tests" src/Darkfoto.Engine/Color src/Darkfoto.App/Dialogs/NewDocumentViewModel.cs src/Darkfoto.App/Dialogs/NewDocumentDialog.View.cs`
Expected: no output.

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then `csharpier format src/Darkfoto.Engine/Color src/Darkfoto.App/Dialogs/NewDocumentViewModel.cs src/Darkfoto.App/Dialogs/NewDocumentDialog.View.cs src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs` and `pwsh build/verify-format.ps1` (timeout 300 s).
Expected: `Build succeeded`, no darkfoto warning; `formatting gate PASSED`.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkfoto
git add src/Darkfoto.Engine/Color/IccProfileReader.cs src/Darkfoto.Engine/Color/ColorProfile.cs src/Darkfoto.Engine/Color/ColorTransform.cs src/Darkfoto.App/Dialogs/NewDocumentViewModel.cs src/Darkfoto.App/Dialogs/NewDocumentDialog.View.cs src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs .github/workflows/build-test.yml
git commit -m "docs: correct comments left stale by phase 1a" -- src/Darkfoto.Engine/Color/IccProfileReader.cs src/Darkfoto.Engine/Color/ColorProfile.cs src/Darkfoto.Engine/Color/ColorTransform.cs src/Darkfoto.App/Dialogs/NewDocumentViewModel.cs src/Darkfoto.App/Dialogs/NewDocumentDialog.View.cs src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs .github/workflows/build-test.yml
```

---

### Task 2: Validate codec plug-ins before the runtime allocates

**Files:**
- Modify: `src/Darkfoto.Engine/Formats/CodecRegistry.cs:55-75`
- Modify: `src/Darkfoto.Engine/EngineRuntime.cs:49`
- Test: `tests/Darkfoto.Engine.Tests/Runtime/EngineRuntimeCodecValidationTests.cs` (create)

**Interfaces:**
- Consumes: `FixtureCodecPlugin` (`tests/Darkfoto.Engine.Tests/Formats/FixtureWebP.cs`, existing; format `WebP`).
- Produces: `CodecRegistry.Validate` (Contracts).

**Items:** 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Write the failing test**

Create `tests/Darkfoto.Engine.Tests/Runtime/EngineRuntimeCodecValidationTests.cs`:

```csharp
using System.Collections.Immutable;
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Gpu;
using Darkfoto.Engine.Tests.Formats;
using Xunit;

namespace Darkfoto.Engine.Tests.Runtime;

public sealed class EngineRuntimeCodecValidationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_WithABadPluginList_ThrowsBeforeCreatingScratch(bool claimsABuiltInFormat)
    {
        IImageCodecPlugin[] plugins = claimsABuiltInFormat
            ? [new PngClaimingPlugin()]
            : [new FixtureCodecPlugin(), new FixtureCodecPlugin()];
        string dir = Path.Combine(Path.GetTempPath(), $"darkfoto-rt-{Guid.NewGuid():N}");
        try
        {
            Assert.Throws<ArgumentException>(() =>
                EngineRuntime.Create(
                    new EngineOptions
                    {
                        ScratchDirectory = dir,
                        Codecs = plugins,
                        WorkerThreads = 1,
                        Gpu = GpuMode.Off,
                    }
                )
            );
            Assert.False(
                Directory.Exists(dir),
                "the runtime set up its scratch storage before rejecting the plug-in list"
            );
        }
        finally
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { }
        }
    }

    private sealed class PngClaimingPlugin : IImageCodecPlugin
    {
        public FileFormat Format => FileFormat.Png;

        public ImmutableArray<string> Extensions { get; } = [".png"];

        public bool AdvertisesEncode => false;

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Runtime.EngineRuntimeCodecValidationTests` (timeout 300 s).
Expected: `total: 2, failed: 2`, each with the message "the runtime set up its scratch storage before rejecting the plug-in list" (the scratch file is still open, so the directory survives; the `finally` swallows the delete failure).

- [ ] **Step 3: Write the implementation**

In `src/Darkfoto.Engine/Formats/CodecRegistry.cs`, replace the body of `public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)` and add the two `Validate` methods after it:

```csharp
    public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        var list = plugins.ToImmutableArray();
        var builtIn = BuildDescriptors();
        Validate(list, builtIn);
        _plugins = list;
        All = Compose(builtIn, list);
    }

    // EngineRuntime runs this before it allocates anything, so a rejected list leaves nothing behind.
    internal static void Validate(IReadOnlyList<IImageCodecPlugin> plugins) =>
        Validate(plugins, BuildDescriptors());

    private static void Validate(
        IReadOnlyList<IImageCodecPlugin> plugins,
        ImmutableArray<CodecDescriptor> builtIn
    )
    {
        foreach (var plugin in plugins)
        {
            if (builtIn.Any(d => d.Format == plugin.Format))
                throw new ArgumentException(
                    $"{plugin.Format} is decoded by a built-in codec; a plug-in cannot replace it.",
                    nameof(plugins)
                );
            if (plugins.Count(p => p.Format == plugin.Format) > 1)
                throw new ArgumentException(
                    $"Two plug-ins claim {plugin.Format}.",
                    nameof(plugins)
                );
        }
    }
```

In `src/Darkfoto.Engine/EngineRuntime.cs`, directly after the line `        CodecPlugins = options.Codecs ?? [];` add:

```csharp
        Formats.CodecRegistry.Validate(CodecPlugins);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run the build and the class as in Step 2, then `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Formats.CodecPluginRegistryTests --filter-class Darkfoto.Engine.Tests.Runtime.EngineRuntimeTests` (timeout 300 s).
Expected: `total: 2, failed: 0`; then `failed: 0` for the existing registry and runtime classes.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.Engine/Formats/CodecRegistry.cs src/Darkfoto.Engine/EngineRuntime.cs tests/Darkfoto.Engine.Tests/Runtime/EngineRuntimeCodecValidationTests.cs
pwsh build/verify-format.ps1
git add src/Darkfoto.Engine/Formats/CodecRegistry.cs src/Darkfoto.Engine/EngineRuntime.cs tests/Darkfoto.Engine.Tests/Runtime/EngineRuntimeCodecValidationTests.cs
git commit -m "fix(engine): reject bad codec plug-ins up front" -- src/Darkfoto.Engine/Formats/CodecRegistry.cs src/Darkfoto.Engine/EngineRuntime.cs tests/Darkfoto.Engine.Tests/Runtime/EngineRuntimeCodecValidationTests.cs
```

---

### Task 3: Add the base-layer architecture test

**Files:**
- Test: `tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs` (create)

**Interfaces:**
- Consumes: none.
- Produces: `BaseLayerTests` and its two known lists (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 0 - coupling 2 - risk 0 = 2

- [ ] **Step 1: Write the test**

Create `tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs`:

```csharp
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using Xunit;

namespace Darkfoto.Engine.Tests.Architecture;

// Spec §3.2's proof that the base compiles without the core: no type in a base namespace references an
// engine type outside the base, in its signatures or its IL, and no base source file imports a core
// namespace. The compiler inlines constants, which the IL scan cannot see, so the source scan backs it
// up. Both known lists must be empty when phase 1b ends.
public sealed partial class BaseLayerTests
{
    private const string Root = "Darkfoto.Engine";

    private static readonly string[] BaseNamespaces =
    [
        "Primitives",
        "Memory",
        "Diagnostics",
        "Tiles",
        "Color",
        "Kernels",
        "Scheduling",
        "Rendering",
        "Gpu",
    ];

    private static readonly HashSet<string> RootAllowlist =
    [
        "DarkfotoEngineException",
        "ScratchStorageException",
        "GpuUnavailableException",
        "ColorManagementException",
        "FileFormatException",
        "MalformedFileException",
        "UnsupportedFormatVersionException",
        "DiskFullException",
        "ReadOnlyDestinationException",
        "FileInUseException",
        "CodecUnavailableException",
        "RawDecodeException",
        "UnsupportedFormatException",
        "UnsupportedPlaceSourceException",
        "NeedsDevelopException",
        "ImportWarning",
        "ImportWarningKind",
    ];

    private static readonly string[] RootAllowlistFiles =
    [
        "DarkfotoEngineException.cs",
        "FileFormatException.cs",
        "ImportWarning.cs",
    ];

    private static readonly string[] KnownUpwardReferences =
    [
        "Darkfoto.Engine.Color.ColorEngine -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.ColorPolicies -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.ColorPolicies -> Darkfoto.Engine.Formats.Export.ExportColorMode",
        "Darkfoto.Engine.Color.ColorPolicies -> Darkfoto.Engine.Formats.ImportWarning",
        "Darkfoto.Engine.Color.ColorPolicies -> Darkfoto.Engine.Formats.ImportWarningKind",
        "Darkfoto.Engine.Color.ColorProfile -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.ColorTransformKey -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.DepthMath -> Darkfoto.Engine.Documents.ColorDepth",
        "Darkfoto.Engine.Color.ExportColorDecision -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.IccProfileReader -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.IccProfileReader -> Darkfoto.Engine.Formats.MalformedFileException",
        "Darkfoto.Engine.Color.IccProfileReader -> Darkfoto.Engine.Formats.UnsupportedFormatException",
        "Darkfoto.Engine.Color.ImportColorDecision -> Darkfoto.Engine.Documents.ColorProfileId",
        "Darkfoto.Engine.Color.ImportColorDecision -> Darkfoto.Engine.Formats.ImportWarning",
        "Darkfoto.Engine.Kernels.ColorConvert -> Darkfoto.Engine.Documents.CommandContext",
        "Darkfoto.Engine.Kernels.DepthConvert -> Darkfoto.Engine.Documents.ColorDepth",
        "Darkfoto.Engine.Kernels.DepthConvert -> Darkfoto.Engine.Documents.CommandContext",
        "Darkfoto.Engine.Rendering.ITransformableContent -> Darkfoto.Engine.Transforms.TransformModel",
    ];

    private static readonly string[] KnownCoreUsings =
    [
        "Color/ColorEngine.cs: Darkfoto.Engine.Documents",
        "Color/ColorPolicies.cs: Darkfoto.Engine.Documents",
        "Color/ColorPolicies.cs: Darkfoto.Engine.Formats",
        "Color/ColorPolicies.cs: Darkfoto.Engine.Formats.Export",
        "Color/ColorProfile.cs: Darkfoto.Engine.Documents",
        "Color/ColorTransform.cs: Darkfoto.Engine.Documents",
        "Color/DepthMath.cs: Darkfoto.Engine.Documents",
        "Color/IccProfileReader.cs: Darkfoto.Engine.Documents",
        "Color/IccProfileReader.cs: Darkfoto.Engine.Formats",
        "Kernels/ColorConvertKernel.cs: Darkfoto.Engine.Documents",
        "Kernels/DepthConvertKernel.cs: Darkfoto.Engine.Documents",
        "Rendering/ITransformableContent.cs: Darkfoto.Engine.Transforms",
    ];

    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    [Fact]
    public void BaseTypes_ReferenceOnlyTheBase()
    {
        var engine = typeof(EngineInfo).Assembly;
        var edges = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in engine.GetTypes().Where(IsBase))
        {
            foreach (var target in ReferencedTypes(type))
            {
                if (target.Assembly == engine && target.Namespace is not null && !IsBase(target))
                    edges.Add($"{Outermost(type).FullName} -> {Outermost(target).FullName}");
            }
        }

        Assert.Equal(KnownUpwardReferences.Order(StringComparer.Ordinal), edges);
    }

    [Fact]
    public void BaseSources_ImportOnlyBaseNamespaces()
    {
        string engineDir = EngineSourceDirectory();
        var files = BaseNamespaces
            .Select(ns => Path.Combine(engineDir, ns))
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Concat(RootAllowlistFiles.Select(f => Path.Combine(engineDir, f)).Where(File.Exists));
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in files)
        {
            foreach (string line in File.ReadLines(file))
            {
                var match = EngineUsing().Match(line);
                if (match.Success && !IsBaseNamespace(match.Groups[1].Value))
                {
                    string relative = Path.GetRelativePath(engineDir, file).Replace('\\', '/');
                    found.Add($"{relative}: {match.Groups[1].Value}");
                }
            }
        }

        Assert.Equal(KnownCoreUsings.Order(StringComparer.Ordinal), found);
    }

    private static bool IsBase(Type type)
    {
        var outer = Outermost(type);
        return outer.Namespace == Root
            ? RootAllowlist.Contains(outer.Name)
            : IsBaseNamespace(outer.Namespace ?? "");
    }

    private static bool IsBaseNamespace(string ns) =>
        BaseNamespaces.Any(b =>
            ns == $"{Root}.{b}" || ns.StartsWith($"{Root}.{b}.", StringComparison.Ordinal)
        );

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } declaring)
            type = declaring;
        return type;
    }

    private static string EngineSourceDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "darkfoto.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "Darkfoto.Engine");
    }

    private static List<Type> ReferencedTypes(Type type)
    {
        var found = new List<Type>();
        void Add(Type? t)
        {
            if (t is null || t.IsGenericParameter)
                return;
            if (t.HasElementType)
            {
                Add(t.GetElementType());
                return;
            }
            if (t.IsGenericType && !t.IsGenericTypeDefinition)
            {
                Add(t.GetGenericTypeDefinition());
                foreach (var argument in t.GetGenericArguments())
                    Add(argument);
                return;
            }
            found.Add(t);
        }

        Add(type.BaseType);
        foreach (var implemented in type.GetInterfaces())
            Add(implemented);
        foreach (var attribute in type.GetCustomAttributesData())
            Add(attribute.AttributeType);
        foreach (var field in type.GetFields(Declared))
            Add(field.FieldType);
        foreach (var property in type.GetProperties(Declared))
            Add(property.PropertyType);
        foreach (var handler in type.GetEvents(Declared))
            Add(handler.EventHandlerType);
        var methods = type.GetMethods(Declared)
            .Cast<MethodBase>()
            .Concat(type.GetConstructors(Declared));
        foreach (var method in methods)
        {
            if (method is MethodInfo info)
                Add(info.ReturnType);
            foreach (var parameter in method.GetParameters())
                Add(parameter.ParameterType);
            var body = method.GetMethodBody();
            if (body is null)
                continue;
            foreach (var local in body.LocalVariables)
                Add(local.LocalType);
            foreach (var clause in body.ExceptionHandlingClauses)
            {
                if (clause.Flags == ExceptionHandlingClauseOptions.Clause)
                    Add(clause.CatchType);
            }
            foreach (var member in IlMembers(type, method, body.GetILAsByteArray() ?? []))
            {
                switch (member)
                {
                    case Type t:
                        Add(t);
                        break;
                    case MethodBase m:
                        Add(m.DeclaringType);
                        if (m is MethodInfo mi)
                            Add(mi.ReturnType);
                        foreach (var p in m.GetParameters())
                            Add(p.ParameterType);
                        break;
                    case FieldInfo f:
                        Add(f.DeclaringType);
                        Add(f.FieldType);
                        break;
                }
            }
        }
        return found;
    }

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    private static List<MemberInfo> IlMembers(Type type, MethodBase method, byte[] il)
    {
        var members = new List<MemberInfo>();
        Type[]? typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
                value = (short)(0xFE00 | il[position++]);
            var opCode = OpCodesByValue[value];
            int size = opCode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget
                or OperandType.ShortInlineI
                or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };
            if (
                opCode.OperandType
                is OperandType.InlineType
                    or OperandType.InlineMethod
                    or OperandType.InlineField
                    or OperandType.InlineTok
            )
            {
                int token = BitConverter.ToInt32(il, position);
                if (type.Module.ResolveMember(token, typeArguments, methodArguments) is { } member)
                    members.Add(member);
            }
            position += size;
        }
        return members;
    }

    [GeneratedRegex(@"^\s*using\s+(Darkfoto\.Engine\.[\w.]+)\s*;")]
    private static partial Regex EngineUsing();
}
```

- [ ] **Step 2: Run it to verify it passes against today's code**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests` (timeout 300 s).
Expected: `total: 2, failed: 0`. The known lists describe the code as it stands; a failure here means the code differs from the plan's reading, so stop and report the actual sets the assertion prints.

- [ ] **Step 3: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs
pwsh build/verify-format.ps1
git add tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs
git commit -m "test(engine): pin the base's upward references" -- tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs
```

---

### Task 4: Move the colour types into Color

**Files:**
- Create: `build/migration/Add-NamespaceUsing.ps1`
- Create: `src/Darkfoto.Engine/Color/ColorDepth.cs`, `src/Darkfoto.Engine/Color/ColorProfileId.cs`, `src/Darkfoto.Engine/Color/ExportColorMode.cs`
- Modify: `src/Darkfoto.Engine/Documents/ColorTypes.cs:5-15`, `src/Darkfoto.Engine/Formats/Export/ExportSettings.cs:17-25`
- Modify: the `using` lines of `src/Darkfoto.Engine/Color/{ColorEngine,ColorPolicies,ColorProfile,ColorTransform,DepthMath,IccProfileReader}.cs`
- Modify: about 118 files under `src/` and `tests/` that gain `using Darkfoto.Engine.Color;` (written by the script)
- Modify: `tests/Darkfoto.Engine.Tests/Vector/ShapeRasterTests.cs:11`, `tests/Darkfoto.Engine.Tests/Formats/DfpMetadataRoundTripTests.cs:77`
- Test: `tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs`

**Interfaces:**
- Consumes: `BaseLayerTests` (Contracts).
- Produces: `Add-NamespaceUsing.ps1` and the moved colour types (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Shrink the known lists (the failing test)**

In `BaseLayerTests.cs`, delete these entries from `KnownUpwardReferences`: every entry ending in `-> Darkfoto.Engine.Documents.ColorProfileId` (7 entries), every entry ending in `-> Darkfoto.Engine.Documents.ColorDepth` (2 entries), and `"Darkfoto.Engine.Color.ColorPolicies -> Darkfoto.Engine.Formats.Export.ExportColorMode"`. Eight entries remain. Delete these from `KnownCoreUsings`: `"Color/ColorEngine.cs: Darkfoto.Engine.Documents"`, `"Color/ColorPolicies.cs: Darkfoto.Engine.Documents"`, `"Color/ColorPolicies.cs: Darkfoto.Engine.Formats.Export"`, `"Color/ColorProfile.cs: Darkfoto.Engine.Documents"`, `"Color/ColorTransform.cs: Darkfoto.Engine.Documents"`, `"Color/DepthMath.cs: Darkfoto.Engine.Documents"`, `"Color/IccProfileReader.cs: Darkfoto.Engine.Documents"`. Five entries remain.

- [ ] **Step 2: Run it to verify it fails**

Run the build and `--filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests` as in Task 3 Step 2.
Expected: `total: 2, failed: 2`, each listing the entries just deleted as unexpected.

- [ ] **Step 3: Add the using-fixer script**

Create `build/migration/Add-NamespaceUsing.ps1`:

```powershell
# One-off migration helper for the imaging engine move: adds `using <Namespace>;` to every C# file under
# the roots that names one of the types and cannot already see that namespace.
param(
    [Parameter(Mandatory)][string]$Namespace,
    [Parameter(Mandatory)][string[]]$Types,
    [Parameter(Mandatory)][string[]]$Roots
)
$ErrorActionPreference = "Stop"
# `pwsh -File` passes a comma list as one string; accept both forms.
$Types = @($Types | ForEach-Object { $_ -split "," } | Where-Object { $_ })
$Roots = @($Roots | ForEach-Object { $_ -split "," } | Where-Object { $_ })
$typePattern = '\b(' + (($Types | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b'
$usingLine = "using $Namespace;"
$utf8Bom = [byte[]](0xEF, 0xBB, 0xBF)
$changed = 0
foreach ($root in $Roots) {
    Get-ChildItem -Path $root -Filter *.cs -Recurse -File |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        ForEach-Object {
            $bytes = [IO.File]::ReadAllBytes($_.FullName)
            $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
            $offset = $hasBom ? 3 : 0
            $text = [Text.UTF8Encoding]::new($false).GetString($bytes, $offset, $bytes.Length - $offset)
            if ($text -cnotmatch $typePattern) { return }
            $ns = [regex]::Match($text, '(?m)^\s*namespace\s+([\w.]+)')
            if ($ns.Success) {
                $declared = $ns.Groups[1].Value
                if ($declared -eq $Namespace -or $declared.StartsWith("$Namespace.")) { return }
            }
            if ($text -match "(?m)^\s*$([regex]::Escape($usingLine))\s*$") { return }
            $nl = $text.Contains("`r`n") ? "`r`n" : "`n"
            $lines = [System.Collections.Generic.List[string]]::new([string[]]($text -split '\r?\n'))
            $usingIdx = @()
            for ($i = 0; $i -lt $lines.Count; $i++) {
                if ($lines[$i] -match '^using [\w.]+;\s*$') { $usingIdx += $i }
                elseif ($lines[$i] -match '^\s*(namespace|public|internal|sealed|static|\[)') { break }
            }
            if ($usingIdx.Count -eq 0) {
                $lines.Insert(0, $usingLine)
                if ($lines[1] -ne '') { $lines.Insert(1, '') }
            }
            else {
                $at = $usingIdx[-1] + 1
                foreach ($i in $usingIdx) {
                    $isSystem = $lines[$i] -match '^using System[.;]'
                    if (-not $isSystem -and [string]::CompareOrdinal($lines[$i], $usingLine) -gt 0) { $at = $i; break }
                }
                $lines.Insert($at, $usingLine)
            }
            $out = [Text.UTF8Encoding]::new($false).GetBytes(($lines -join $nl))
            if ($hasBom) { $out = $utf8Bom + $out }
            [IO.File]::WriteAllBytes($_.FullName, $out)
            $changed++
            Write-Output $_.FullName
        }
}
Write-Output "added '$usingLine' to $changed files"
```

- [ ] **Step 4: Move the three types**

Create `src/Darkfoto.Engine/Color/ColorDepth.cs`:

```csharp
namespace Darkfoto.Engine.Color;

public enum ColorDepth
{
    Bpc8,
    Bpc16,
}
```

Create `src/Darkfoto.Engine/Color/ColorProfileId.cs`:

```csharp
namespace Darkfoto.Engine.Color;

public readonly record struct ColorProfileId(string Name)
{
    public static ColorProfileId SRgb => new("sRGB");
}
```

Create `src/Darkfoto.Engine/Color/ExportColorMode.cs`:

```csharp
namespace Darkfoto.Engine.Color;

public enum ExportColorMode
{
    ConvertToSRgb,
    KeepWorkingProfile,
}
```

In `src/Darkfoto.Engine/Documents/ColorTypes.cs`, delete these lines (the comment, `ColorDepth` and `ColorProfileId`, and the blank line after them), leaving `BackgroundFillKind`, `BackgroundFill` and `ColorMapping`:

```csharp
// Engine-core machinery; doc 02 owns depth-conversion math and doc 03 owns profile semantics (Stage 3).
public enum ColorDepth
{
    Bpc8,
    Bpc16,
}

public readonly record struct ColorProfileId(string Name)
{
    public static ColorProfileId SRgb => new("sRGB");
}

```

In `src/Darkfoto.Engine/Formats/Export/ExportSettings.cs`, delete these lines and the blank line after them:

```csharp
// doc 03: the export-time color decision. ColorPolicies.PlanExport (Stage 7) supersedes this minimal
// two-way switch once profile-aware rendering intents land; today ConvertToSRgb drives the inline
// ColorEngine.GetTransform seam (canon #1) and KeepWorkingProfile leaves the composite untouched.
public enum ExportColorMode
{
    ConvertToSRgb,
    KeepWorkingProfile,
}
```

- [ ] **Step 5: Remove the usings the move made stale, fix the two qualified references, and add the new using everywhere it is needed**

From the darkfoto root, in Git Bash:

```bash
sed -i -E '/^using Darkfoto\.Engine\.Documents;/d' src/Darkfoto.Engine/Color/ColorEngine.cs src/Darkfoto.Engine/Color/ColorPolicies.cs src/Darkfoto.Engine/Color/ColorProfile.cs src/Darkfoto.Engine/Color/ColorTransform.cs src/Darkfoto.Engine/Color/DepthMath.cs src/Darkfoto.Engine/Color/IccProfileReader.cs
sed -i -E '/^using Darkfoto\.Engine\.Formats\.Export;/d' src/Darkfoto.Engine/Color/ColorPolicies.cs
sed -i 's/using ColorDepth = Darkfoto.Engine.Documents.ColorDepth;/using ColorDepth = Darkfoto.Engine.Color.ColorDepth;/' tests/Darkfoto.Engine.Tests/Vector/ShapeRasterTests.cs
sed -i 's/Darkfoto\.Engine\.Formats\.Export\.ExportColorMode\.KeepWorkingProfile/Darkfoto.Engine.Color.ExportColorMode.KeepWorkingProfile/' tests/Darkfoto.Engine.Tests/Formats/DfpMetadataRoundTripTests.cs
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkfoto.Engine.Color -Types ColorDepth,ColorProfileId,ExportColorMode -Roots src,tests
```

Expected: the last line prints `added 'using Darkfoto.Engine.Color;' to 118 files` (a count within a few of 118 is fine; the build decides).

- [ ] **Step 6: Build and run the tests to verify they pass**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s).
Expected: `Build succeeded`, no darkfoto error or warning. A `CS0246` naming one of the three types means a file the script missed; add `using Darkfoto.Engine.Color;` to it and rebuild.

Run: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests` (timeout 300 s), then the shards `--filter-namespace Darkfoto.Engine.Tests.Color`, `--filter-namespace Darkfoto.Engine.Tests.Documents` and `--filter-namespace Darkfoto.Engine.Tests.Kernels`, one call each (timeout 900 s each).
Expected: `failed: 0` in every call.

- [ ] **Step 7: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add build/migration/Add-NamespaceUsing.ps1 src tests
git status --short
git commit -m "refactor(engine): move colour types into Color" -- build/migration src tests
```

Expected: `git status --short` shows only this task's changes besides the pre-existing `.claude/agents` deletions, which the path-limited commit leaves out.

---

### Task 5: Move the file-format exceptions, import warnings and ITransformableContent

**Files:**
- Move: `src/Darkfoto.Engine/Formats/FileFormatException.cs` → `src/Darkfoto.Engine/FileFormatException.cs`
- Move: `src/Darkfoto.Engine/Formats/ImportWarning.cs` → `src/Darkfoto.Engine/ImportWarning.cs`
- Move: `src/Darkfoto.Engine/Rendering/ITransformableContent.cs` → `src/Darkfoto.Engine/Transforms/ITransformableContent.cs`
- Modify: the `using` lines of `src/Darkfoto.Engine/Color/ColorPolicies.cs` and `src/Darkfoto.Engine/Color/IccProfileReader.cs`
- Modify: about 18 files under `src/` and `tests/` that gain `using Darkfoto.Engine;` (written by the script)
- Test: `tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs`

**Interfaces:**
- Consumes: `BaseLayerTests`, `Add-NamespaceUsing.ps1` (Contracts).
- Produces: the moved root types and `ITransformableContent` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Shrink the known lists (the failing test)**

In `BaseLayerTests.cs`, leave exactly these entries in `KnownUpwardReferences`:

```csharp
        "Darkfoto.Engine.Kernels.ColorConvert -> Darkfoto.Engine.Documents.CommandContext",
        "Darkfoto.Engine.Kernels.DepthConvert -> Darkfoto.Engine.Documents.CommandContext",
```

and exactly these in `KnownCoreUsings`:

```csharp
        "Kernels/ColorConvertKernel.cs: Darkfoto.Engine.Documents",
        "Kernels/DepthConvertKernel.cs: Darkfoto.Engine.Documents",
```

- [ ] **Step 2: Run it to verify it fails**

Run the build and `--filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests` as in Task 3 Step 2.
Expected: `total: 2, failed: 2`.

- [ ] **Step 3: Move the files and fix their namespaces**

From the darkfoto root, in Git Bash:

```bash
git mv src/Darkfoto.Engine/Formats/FileFormatException.cs src/Darkfoto.Engine/FileFormatException.cs
git mv src/Darkfoto.Engine/Formats/ImportWarning.cs src/Darkfoto.Engine/ImportWarning.cs
git mv src/Darkfoto.Engine/Rendering/ITransformableContent.cs src/Darkfoto.Engine/Transforms/ITransformableContent.cs
sed -i 's/^namespace Darkfoto\.Engine\.Formats;/namespace Darkfoto.Engine;/' src/Darkfoto.Engine/FileFormatException.cs src/Darkfoto.Engine/ImportWarning.cs
sed -i 's/^namespace Darkfoto\.Engine\.Rendering;/namespace Darkfoto.Engine.Transforms;/; /^using Darkfoto\.Engine\.Transforms;$/d' src/Darkfoto.Engine/Transforms/ITransformableContent.cs
sed -i -E '/^using Darkfoto\.Engine\.Formats;/d' src/Darkfoto.Engine/Color/ColorPolicies.cs src/Darkfoto.Engine/Color/IccProfileReader.cs
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkfoto.Engine.Transforms -Types ITransformableContent -Roots src,tests
pwsh -NoProfile -File build/migration/Add-NamespaceUsing.ps1 -Namespace Darkfoto.Engine -Types FileFormatException,MalformedFileException,UnsupportedFormatVersionException,DiskFullException,ReadOnlyDestinationException,FileInUseException,CodecUnavailableException,RawDecodeException,UnsupportedFormatException,UnsupportedPlaceSourceException,NeedsDevelopException,ImportWarning,ImportWarningKind -Roots src,tests
```

Expected: the two script runs print counts of about 0 and 18. Code in a `Darkfoto.Engine.*` namespace sees root types without a `using`, so only files outside the engine's namespaces (the app, `dfverify`, the verification harness) gain one.

- [ ] **Step 4: Build and run the tests to verify they pass**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s).
Expected: `Build succeeded`, no darkfoto error or warning. A `CS0246` naming a moved type means a missed file; add `using Darkfoto.Engine;` (or `using Darkfoto.Engine.Transforms;`) to it and rebuild.

Run: `--filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests`, then the shards `--filter-namespace Darkfoto.Engine.Tests.Formats` (it needs about 3.4 GB; run it alone, timeout 1800 s), `--filter-namespace Darkfoto.Engine.Tests.Transforms` and `--filter-namespace Darkfoto.Engine.Tests.Color`, one call each.
Expected: `failed: 0` in every call.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src tests
pwsh build/verify-format.ps1
git add src tests
git commit -m "refactor(engine): lift exceptions out of Formats" -- src tests
```

---

### Task 6: Pass the kernels their store, delta sink and cancellation

**Files:**
- Modify: `src/Darkfoto.Engine/Kernels/ColorConvertKernel.cs`
- Modify: `src/Darkfoto.Engine/Kernels/DepthConvertKernel.cs`
- Modify: `src/Darkfoto.Engine/Documents/Commands/StructuralCommands.cs:217`, `src/Darkfoto.Engine/Documents/Commands/ConvertDepthCommand.cs:23`, `src/Darkfoto.Engine/Documents/Commands/ProfileCommands.cs:171,187`
- Test: `tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs`

**Interfaces:**
- Consumes: `BaseLayerTests` (Contracts).
- Produces: the kernel signatures (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Empty the known lists (the failing test)**

In `BaseLayerTests.cs`, make both lists empty:

```csharp
    private static readonly string[] KnownUpwardReferences = [];

    private static readonly string[] KnownCoreUsings = [];
```

- [ ] **Step 2: Run it to verify it fails**

Run the build and `--filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests` as in Task 3 Step 2.
Expected: `total: 2, failed: 2`, naming the two kernel classes.

- [ ] **Step 3: Write the implementation**

Replace the whole of `src/Darkfoto.Engine/Kernels/ColorConvertKernel.cs` with:

```csharp
using Darkfoto.Engine.Color;
using Darkfoto.Engine.Primitives;
using Darkfoto.Engine.Tiles;

namespace Darkfoto.Engine.Kernels;

/// <summary>
/// Rewrites a surface's pixels through a <see cref="ColorTransform"/> (FR-COLR-02, doc 03 §Assign and
/// Convert). Mirrors <see cref="DepthConvert"/> tile for tile, including its deferred ownership
/// handoff: the converted surface is adopted by a revision created later in the same command, so the
/// delta goes to <c>recordDelta</c> rather than being settled here.
/// </summary>
internal static class ColorConvert
{
    public static TileSurface Convert(
        TileSurface src,
        ColorTransform transform,
        TileStore store,
        Action<TileDeltaSet> recordDelta,
        CancellationToken ct
    )
    {
        var dst = TileSurface.CreateUniform(src.Size, src.Format, 0ul, store);
        using var writer = new SurfaceWriter(dst, store);
        int pixelsPerTile = TileFormat.TileSize * TileFormat.TileSize;
        for (int ty = 0; ty < src.TilesY; ty++)
        for (int tx = 0; tx < src.TilesX; tx++)
        {
            ct.ThrowIfCancellationRequested();
            var index = new TileIndex(tx, ty);
            using var lease = src.ReadTile(index);
            transform.Transform(lease.Pixels, writer.GetTileSpan(index), pixelsPerTile);
        }

        var result = writer.Complete(out var delta);
        recordDelta(delta);
        return result;
    }
}
```

Replace the whole of `src/Darkfoto.Engine/Kernels/DepthConvertKernel.cs` with:

```csharp
using System.Runtime.InteropServices;
using Darkfoto.Engine.Color;
using Darkfoto.Engine.Primitives;
using Darkfoto.Engine.Tiles;

namespace Darkfoto.Engine.Kernels;

// Hands its delta to recordDelta for the calling command's deferred ownership handoff.
internal static class DepthConvert
{
    public static TileSurface Convert(
        TileSurface src,
        ColorDepth target,
        TileStore store,
        Action<TileDeltaSet> recordDelta
    )
    {
        var fmt = DepthMath.ToTileFormat(target, TileChannels.Bgra);
        var dst = TileSurface.CreateUniform(src.Size, fmt, 0ul, store);
        using var writer = new SurfaceWriter(dst, store);
        for (int ty = 0; ty < src.TilesY; ty++)
        for (int tx = 0; tx < src.TilesX; tx++)
        {
            var idx = new TileIndex(tx, ty);
            using var lease = src.ReadTile(idx);
            var d = writer.GetTileSpan(idx);
            var s = lease.Pixels;
            if (target == ColorDepth.Bpc16) // 8 → 16 : v*257
            {
                var d16 = MemoryMarshal.Cast<byte, ushort>(d);
                for (int i = 0; i < s.Length; i++)
                    d16[i] = DepthMath.Expand8To16(s[i]);
            }
            else // 16 → 8 : round-nearest
            {
                var s16 = MemoryMarshal.Cast<byte, ushort>(s);
                for (int i = 0; i < s16.Length; i++)
                    d[i] = DepthMath.Reduce16To8(s16[i]);
            }
        }
        var result = writer.Complete(out var delta);
        // The converted surface is adopted by a revision created later in this same command, so its
        // newly-written After tiles ride that command's deferred ownership handoff. Record the delta
        // so Document.FinalizeDeltas releases the writer refs after the publish decision; the
        // fresh-surface Before pre-images are all uniform.
        recordDelta(delta);
        return result;
    }
}
```

Update the four call sites:
- `src/Darkfoto.Engine/Documents/Commands/StructuralCommands.cs`: `Kernels.DepthConvert.Convert(source, ctx.Revision.Depth, ctx)` → `Kernels.DepthConvert.Convert(source, ctx.Revision.Depth, ctx.Store, ctx.RecordDelta)`
- `src/Darkfoto.Engine/Documents/Commands/ConvertDepthCommand.cs`: `DepthConvert.Convert(r.Surface, target, ctx)` → `DepthConvert.Convert(r.Surface, target, ctx.Store, ctx.RecordDelta)`
- `src/Darkfoto.Engine/Documents/Commands/ProfileCommands.cs`: `ColorConvert.Convert(raster.Surface, pixels, ctx)` → `ColorConvert.Convert(raster.Surface, pixels, ctx.Store, ctx.RecordDelta, ctx.Cancellation)`, and `ColorConvert.Convert(source, transformFor(source.Format), ctx)` → `ColorConvert.Convert(source, transformFor(source.Format), ctx.Store, ctx.RecordDelta, ctx.Cancellation)`

- [ ] **Step 4: Build and run the tests to verify they pass**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then `--filter-class Darkfoto.Engine.Tests.Architecture.BaseLayerTests`, then the shards `--filter-namespace Darkfoto.Engine.Tests.Documents`, `--filter-namespace Darkfoto.Engine.Tests.Color` and `--filter-namespace Darkfoto.Engine.Tests.Kernels`, one call each (timeout 900 s each).
Expected: `Build succeeded`; `failed: 0` everywhere. These shards hold the depth- and profile-conversion command tests, which exercise the delta handoff.

- [ ] **Step 5: Format and commit**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format src/Darkfoto.Engine/Kernels src/Darkfoto.Engine/Documents/Commands tests/Darkfoto.Engine.Tests/Architecture
pwsh build/verify-format.ps1
git add src/Darkfoto.Engine/Kernels src/Darkfoto.Engine/Documents/Commands tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs
git commit -m "refactor(engine): free the kernels from commands" -- src/Darkfoto.Engine/Kernels src/Darkfoto.Engine/Documents/Commands tests/Darkfoto.Engine.Tests/Architecture/BaseLayerTests.cs
```

---

### Task 7: Record what the pre-move engine writes

**Files:**
- Create: `tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs`
- Create: `tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpTests.cs`
- Create, run once, then delete: `tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs`
- Create: `assets/verification/corpus/dfp-premove/*.dfp` (ten generated files) and `assets/verification/corpus/dfp-premove/README.md`
- Modify: `.gitattributes`, `assets/verification/register.json`

**Interfaces:**
- Consumes: `TestDocs.TwoLayerRgb8`, `TestDocs.KitchenSink` (`tests/Darkfoto.Engine.Tests/Formats/DocumentSerializerTests.cs:1043-1153`), `FixtureRawDecoder`, `RawTestCorpus.SonyArwPath()` (existing).
- Produces: the pre-move fixtures, `PreMoveDfp` and `PreMoveDfpTests` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Add the helper and the guard test**

Create `tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs`:

```csharp
using System.IO.Compression;
using Darkfoto.Verification;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

/// <summary>
/// The .dfp files darkfoto's engine wrote before it moved into the framework (spec §3.4), under
/// <c>assets/verification/corpus/dfp-premove</c>: each <c>&lt;name&gt;.dfp</c> and the
/// <c>&lt;name&gt;.rewrite.dfp</c> the same build wrote after opening it. A build that opens the
/// original and saves it must write the rewrite again.
/// </summary>
internal static class PreMoveDfp
{
    internal static IReadOnlyList<string> EngineNames { get; } =
        ["raster", "kitchen-sink-8", "kitchen-sink-16", "psd-layered", "raw-linked"];

    internal static string Directory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "assets/verification/corpus/dfp-premove");
    }

    internal static string Original(string name) => Path.Combine(Directory(), $"{name}.dfp");

    internal static string Rewrite(string name) => Path.Combine(Directory(), $"{name}.rewrite.dfp");

    internal static async Task RewriteAsync(
        EngineRuntime engine,
        string source,
        string destination,
        CancellationToken ct
    )
    {
        var opened = await engine.Documents.OpenAsync(source, ct: ct);
        try
        {
            await engine.Documents.SaveAsync(opened.Document, destination, ct: ct);
        }
        finally
        {
            await engine.Documents.CloseAsync(opened.Document.Id);
        }
    }

    // Every entry byte for byte, except the preview, which is compared as decoded pixels. Zip entry
    // timestamps are not entry content, so the save time never takes part.
    internal static void AssertSamePackage(string expectedPath, string actualPath)
    {
        using var expected = ZipFile.OpenRead(expectedPath);
        using var actual = ZipFile.OpenRead(actualPath);
        Assert.Equal(
            expected.Entries.Select(e => e.FullName),
            actual.Entries.Select(e => e.FullName)
        );
        foreach (var entry in expected.Entries)
        {
            byte[] want = ReadAll(entry);
            byte[] got = ReadAll(actual.GetEntry(entry.FullName)!);
            if (entry.FullName == "preview.png")
            {
                var a = Png.Decode(want);
                var b = Png.Decode(got);
                Assert.Equal(
                    (a.Width, a.Height, a.Channels, a.Depth),
                    (b.Width, b.Height, b.Channels, b.Depth)
                );
                Assert.True(a.Data.AsSpan().SequenceEqual(b.Data), "preview.png pixels differ");
            }
            else
            {
                Assert.True(want.AsSpan().SequenceEqual(got), $"{entry.FullName} differs");
            }
        }
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
```

Create `tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpTests.cs`:

```csharp
using Darkfoto.Engine.Gpu;
using Darkfoto.Engine.Tests.Text;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

// Spec §3.4: moving the engine must not change a byte darkfoto writes. Each case opens a file the
// pre-move build wrote and saves it; the result must equal what the pre-move build saved from it.
public sealed class PreMoveDfpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("raster")]
    [InlineData("psd-layered")]
    [InlineData("raw-linked")]
    public Task SavingAPreMoveFile_WritesWhatThePreMoveBuildWrote(string name) =>
        AssertResaveAsync(name);

    // The kitchen sink holds a text layer drawn through DirectWrite with Windows-shipped fonts, so its
    // preview is pinned to the machine the fixtures were written on.
    [Theory]
    [SystemFontDependent]
    [InlineData("kitchen-sink-8")]
    [InlineData("kitchen-sink-16")]
    public Task SavingAPreMoveFileWithText_WritesWhatThePreMoveBuildWrote(string name) =>
        AssertResaveAsync(name);

    private static async Task AssertResaveAsync(string name)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"df-premove-{Guid.NewGuid():N}.dfp");
        try
        {
            await using var engine = EngineRuntime.Create(
                new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
            );
            await PreMoveDfp.RewriteAsync(engine, PreMoveDfp.Original(name), saved, Ct);
            PreMoveDfp.AssertSamePackage(PreMoveDfp.Rewrite(name), saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}
```

- [ ] **Step 2: Run the guard to verify it fails**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Formats.PreMoveDfpTests` (timeout 300 s).
Expected: `total: 5, failed: 5` (three plain cases, two `SystemFontDependent` kitchen-sink cases), each failing to find its fixture.

- [ ] **Step 3: Add the generator**

Create `tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs`:

```csharp
using Darkfoto.Engine.Color;
using Darkfoto.Engine.Documents;
using Darkfoto.Engine.Formats.Dfp;
using Darkfoto.Engine.Formats.Wic;
using Darkfoto.Engine.Gpu;
using Darkfoto.Engine.Tiles;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

public sealed class PreMoveDfpGenerator
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WriteThePreMoveFixtures()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DARKFOTO_WRITE_PREMOVE_DFP") == "1",
            "Writes the committed pre-move .dfp fixtures; run with DARKFOTO_WRITE_PREMOVE_DFP=1."
        );
        Directory.CreateDirectory(PreMoveDfp.Directory());
        WriteTestDoc("raster", TestDocs.TwoLayerRgb8(px: 512));
        WriteTestDoc("kitchen-sink-8", TestDocs.KitchenSink(ColorDepth.Bpc8));
        WriteTestDoc("kitchen-sink-16", TestDocs.KitchenSink(ColorDepth.Bpc16));

        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var psd = await engine.Documents.OpenPsdLayeredAsync(PsdPath(), ct: Ct);
        await engine.Documents.SaveAsync(psd.Document, PreMoveDfp.Original("psd-layered"), ct: Ct);
        await engine.Documents.CloseAsync(psd.Document.Id);

        // D-IM13's stand-in keeps the raw-linked file small; a real frame develops to 137 MB.
        await using (
            var rawEngine = EngineRuntime.Create(
                new EngineOptions
                {
                    WorkerThreads = 2,
                    Gpu = GpuMode.Off,
                    RawDecoder = new FixtureRawDecoder(),
                }
            )
        )
        {
            var raw = await rawEngine.Documents.OpenRawAsync(RawTestCorpus.SonyArwPath(), ct: Ct);
            Assert.NotNull(raw.Document.CurrentRevision.Develop);
            await rawEngine.Documents.SaveAsync(
                raw.Document,
                PreMoveDfp.Original("raw-linked"),
                ct: Ct
            );
            await rawEngine.Documents.CloseAsync(raw.Document.Id);
        }

        foreach (string name in PreMoveDfp.EngineNames)
        {
            await PreMoveDfp.RewriteAsync(
                engine,
                PreMoveDfp.Original(name),
                PreMoveDfp.Rewrite(name),
                Ct
            );
            // A second rewrite must match the first, or the comparison would test the clock.
            string again = Path.Combine(Path.GetTempPath(), $"df-premove-{Guid.NewGuid():N}.dfp");
            try
            {
                await PreMoveDfp.RewriteAsync(engine, PreMoveDfp.Original(name), again, Ct);
                PreMoveDfp.AssertSamePackage(PreMoveDfp.Rewrite(name), again);
            }
            finally
            {
                File.Delete(again);
            }
        }
    }

    private static void WriteTestDoc(string name, (TileStore Store, DocumentRevision Revision) doc)
    {
        var (store, revision) = doc;
        try
        {
            using var factory = new WicFactory();
            using var file = File.Create(PreMoveDfp.Original(name));
            new DfpWriter(new WicEncoder(factory), store, new ColorEngine()).Write(
                file,
                revision,
                new DfpSaveOptions(),
                null,
                progress: null,
                CancellationToken.None
            );
        }
        finally
        {
            revision.Release();
        }
    }

    private static string PsdPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(
            dir!.FullName,
            "assets/verification/corpus/psd/groups-adjustments-text-rgb8.psd"
        );
    }
}
```

- [ ] **Step 4: Generate the fixtures, then run the guard to verify it passes**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s), then in PowerShell from the darkfoto root:
`$env:DARKFOTO_WRITE_PREMOVE_DFP='1'; tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Formats.PreMoveDfpGenerator; Remove-Item Env:DARKFOTO_WRITE_PREMOVE_DFP` (timeout 600 s).
Expected: `total: 1, failed: 0, skipped: 0`, and `ls assets/verification/corpus/dfp-premove` lists the ten files `raster`, `kitchen-sink-8`, `kitchen-sink-16`, `psd-layered` and `raw-linked`, each as `.dfp` and `.rewrite.dfp` (about 5.5 MB together; `raw-linked` about 2.7 MB each).

Run: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Formats.PreMoveDfpTests` (timeout 300 s).
Expected: `total: 5, failed: 0`.

- [ ] **Step 5: Register the fixtures and keep their README out of LFS**

Append to `.gitattributes`, after the `assets/verification/corpus/malformed/*.dcp -text` line:

```gitattributes

# The pre-move .dfp fixtures are LFS like the rest of corpus/**, but their README stays readable text.
assets/verification/corpus/dfp-premove/README.md !filter !diff !merge text
```

In `assets/verification/register.json`, add this entry after the `corpus.malformed` entry, keeping the file's one-object-per-entry layout:

```json
    { "id": "corpus.dfp-premove", "kind": "corpus", "requirementIds": ["FR-FILE-01"], "owningDoc": "10",
      "pathGlob": "corpus/dfp-premove/*.dfp", "storage": "lfs", "gate": "commit",
      "passCriteriaRef": "opening each <name>.dfp and saving it writes <name>.rewrite.dfp again, every entry byte-identical and the preview pixel-identical (imaging engine move spec §3.4)" },
```

Create `assets/verification/corpus/dfp-premove/README.md`:

```markdown
# Pre-move .dfp fixtures

Written on darkfoto `build/imaging-1b` before the engine moved into darkraise-framework, by the
`PreMoveDfpGenerator` test (the commit that adds these files also adds it; the next commit deletes it).

- `raster`: `TestDocs.TwoLayerRgb8(px: 512)`.
- `kitchen-sink-8`, `kitchen-sink-16`: `TestDocs.KitchenSink` at each depth (every layer kind).
- `psd-layered`: `corpus/psd/groups-adjustments-text-rgb8.psd` through the layered PSD import.
- `raw-linked`: the Sony stand-in opened through `FixtureRawDecoder` (D-IM13) into Develop.

Each `<name>.rewrite.dfp` is what the same build wrote after opening `<name>.dfp`; the generator wrote
it twice and checked the two matched. `PreMoveDfpTests` requires every later build to write it again.
Generated with .NET 10.0.12 on x64. Tile bytes come from the runtime's zlib: if a later runtime
compresses differently, `PreMoveDfpTests` fails on `tiles/…` entries while the documents still match,
which is a runtime change, not an engine one. Never regenerate these after the move: they are the record
of the pre-move engine.
```

Run: `pwsh build/verify-register.ps1` (timeout 900 s).
Expected: the register gate passes.

- [ ] **Step 6: Commit the generator with the fixtures, then delete it**

```bash
cd C:/Repositories/Personal/darkfoto
csharpier format tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpTests.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs
pwsh build/verify-format.ps1
git add .gitattributes assets/verification/register.json assets/verification/corpus/dfp-premove tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpTests.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs
git lfs ls-files | grep dfp-premove
git commit -m "test(formats): record what the pre-move build saves" -- .gitattributes assets/verification/register.json assets/verification/corpus/dfp-premove tests/Darkfoto.Engine.Tests/Formats/PreMoveDfp.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpTests.cs tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs
git rm -q tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs
git commit -m "test(formats): drop the pre-move fixture generator" -- tests/Darkfoto.Engine.Tests/Formats/PreMoveDfpGenerator.cs
```

Expected: `git lfs ls-files` lists the ten `.dfp` files and not `README.md`. The engine suite keeps its zero skips, because the generator is gone.

---

### Task 8: Phase 1b checkpoint

**Files:**
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register`)

**Interfaces:**
- Consumes: every earlier task.
- Produces: the recorded checkpoint.

**Items:** 1, 4, 5

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Run every suite, one at a time**

From the darkfoto root, with free memory checked between runs (`pwsh -NoProfile -Command "(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory"`):
1. `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s): no darkfoto error or warning.
2. The engine suite by namespace shard: list namespaces with `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --list-tests`, and run each with `--filter-namespace` (timeout 1800 s each; `Formats` alone). Record each shard's `total:`.
3. `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe` (timeout 1200 s).
4. `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe` (timeout 3600 s).
Expected: `failed: 0` everywhere. Then count with discovery, `Darkfoto.Engine.Tests.exe --list-tests`, and compare with the baseline in Assumptions: 2,761 in total, every shard unchanged except Runtime 6 (+2), a new Architecture shard of 2, and Formats 637 (+5). The report shows the per-shard figures.

- [ ] **Step 2: Run the gates and the GUI checks**

`pwsh build/verify-aot.ps1`, `verify-format.ps1`, `verify-deps.ps1`, `verify-licenses.ps1`, `verify-register.ps1`, `verify-startup-path.ps1`, `verify-tolerances.ps1` (timeout 1800 s each): all pass. Then the GUI checks standalone: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe <name>` for `raw-opens`, `raw-reopen`, `develop-mode`, `develop-detail`, `develop-crop`, `develop-preset`, `crop-and-rotate` and `layer-mask` (timeout 600 s each): all pass.

Then the timing check of spec §5.1, against the pre-move build:

```bash
cd C:/Repositories/Personal
git -C darkfoto worktree add ../darkfoto-baseline efe773ef
cd darkfoto-baseline && dotnet publish tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj -c Release -r win-x64 -o publish/dfverify
```

(timeout 1800 s for the publish; `verify-aot.ps1` has already published this branch's `publish/dfverify`.) Run three alternating pairs, baseline first, each from its own repository root: `publish/dfverify/dfverify.exe bench develop.scrub develop.scrub.detail` in `C:/Repositories/Personal/darkfoto-baseline`, then the same in `C:/Repositories/Personal/darkfoto` (timeout 1800 s each). Record each run's P99 for both rows. Expected: for each row, this branch's median P99 is at most 1.05 × the baseline's median P99. If a row is slower, stop and report both medians and all six runs; tune nothing. Afterwards `git -C C:/Repositories/Personal/darkfoto worktree remove ../darkfoto-baseline --force`.

- [ ] **Step 3: Confirm the modder is untouched**

From `C:/Repositories/Personal/darkraise-modder`: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -v q -nologo` (timeout 900 s) → 0 errors, then `pwsh -NoProfile -File scripts/run-regression.ps1` (timeout 1800 s) → no suite FAILs outside the baseline set `MODDER_CONTENTSEARCHTEST`, `MODDER_MODINFOCORPUSTEST`, `MODDER_PALETTEKEYTEST`, `MODDER_SAVEKEYTEST`, `MODDER_SCRIPTEDITTEST` (spec §10). Then, from the framework root, `bash tools/test.sh --timeout 3600` in the background: no failures (spec §5.1). Phase 1b changes no framework code, so these only prove nothing leaked.

- [ ] **Step 4: Record the checkpoint**

From the framework root:

```bash
R=C:/Users/Darkraise/.claude-alt/plugins/cache/darkraise/dr-superpowers/1.23.0/scripts/register
F=docs/superpowers/registers/2026-10-05-imaging-programme.md
H=$(git -C C:/Repositories/Personal/darkfoto rev-parse --short HEAD)
bash $R set $F 4 done --note "fixed in phase 1b at darkfoto $H"
bash $R set $F 5 done --note "fixed in phase 1b at darkfoto $H"
bash $R set $F 1 planned --note "phase 1a at darkfoto 95389de3, phase 1b at darkfoto $H; 1c and 1d follow"
bash $R check $F
```

Then `dotnet build-server shutdown` in both repositories, and confirm no process this plan started is running.

- [ ] **Step 5: Commit the register**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 1b"
```
