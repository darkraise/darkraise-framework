# Imaging Phase 1a — Seams Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Inside darkfoto, replace LittleCMS with a managed ICC reader and put LibRaw and libwebp behind public seams in a new `Darkfoto.Engine.Native` project, so phases 1b to 1d can move a third-party-free engine into the framework.

**Architecture:** Phase 1a of the imaging engine move (spec §3.1, amended by its §9). A managed `IccProfileReader` replaces LittleCMS, proven against it by an oracle before `lcms2.dll` is deleted. Decoders write rows into a public `IRasterSink`; the engine's internal `TileRasterSink` turns them into tiles exactly as `SurfaceIngest` does today. `IRawDecoder` and `IImageCodecPlugin` reach the engine through `EngineOptions`. Engine tests that only need a raw or WebP input switch to fixture decoders, and the real adapters move to `Darkfoto.Engine.Native`, which the app and `dfverify` register.

**Tech Stack:** C# 13 / .NET 10, xUnit v3 under Microsoft Testing Platform, NativeAOT, csharpier (width 100 in darkfoto), LibRaw 0.21.2, libwebp 1.4.0, LittleCMS 2.19.1 (until Task 4).

**Spec:** `docs/superpowers/specs/2026-10-05-imaging-engine-design.md` (decisions D-IM1 to D-IM14 and the planning amendments in §9). Read §3.1, §8 and §9 before any task.

**Execution:** inline — `claude --model sonnet --effort high` — 6 of 20 tasks are heavy and delegated (Tasks 3, 6, 7, 9, 13 and 16: total 5); the rest total 4 or less.

**Plan review:** 2026-10-05 — dr-superpowers:judge-opus — executability 16 / coherence 17 / coverage 17 / assumptions 16 (round 2)

## Global Constraints

- **Every code change is in darkfoto:** `C:/Repositories/Personal/darkfoto`, branch `build/imaging-engine`. This plan and its spec live in the framework repository (`C:/Repositories/Personal/darkraise-framework`, branch `feat/imaging-engine`) and are only read there. Run every darkfoto command from the darkfoto root; commit with `git -C C:/Repositories/Personal/darkfoto`.
- **darkfoto's index holds 20 staged deletions under `.claude/agents/`** that predate this plan. Never commit them: stage only the files a task names (`git add <paths>`), and commit with `git commit -m "…" -- <paths>` if `git status` shows anything else staged.
- Native AOT stays warning-free: `pwsh build/verify-aot.ps1` must pass at the checkpoint (NFR-12).
- The engine keeps zero darkraise references (NFR-18) throughout this phase.
- darktable is GPL-3.0 and is not read. LittleCMS source is not available locally; its behaviour is established by the oracle in Task 3, not by reading it.
- Formatting: `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`); `pwsh build/verify-format.ps1` must pass.
- Test commands (Release, in-process runner; this machine has 8 GB, so one suite at a time):
  - Build: `dotnet build darkfoto.sln -c Release -v q -nologo`
  - Engine class: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class <Namespace.Class>`
  - Engine namespace shard: `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-namespace <Namespace>` (exact match; sub-namespaces are separate shards)
  - Native class (from Task 17): `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe --filter-class <Namespace.Class>`
  - App class: `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-class <Namespace.Class>`
  - One GUI check: `tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe <check-name>`
  - Several `--filter-class` switches OR together. **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**, so run each kind in its own call and read the `total:` line.
  - After any build or test session: `dotnet build-server shutdown`, and confirm no `testhost`, `Darkfoto.*.Tests` or `Darkfoto.GuiVerify` process you started is still running.
- Run every build and test command with an explicit timeout. Never use a watch mode.
- Comments: none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-IM12`) may appear.
- `Directory.Build.props:19` sets `TreatWarningsAsErrors` and `:21` `AnalysisLevel latest-recommended`: new code must build with zero warnings.
- Every new engine type is `internal` unless a contract below says `public`. Engine tests reach internals through `InternalsVisibleTo` (`src/Darkfoto.Engine/Darkfoto.Engine.csproj:6`).
- **Behaviour is unchanged** (spec §4). The only new runtime paths are a missing decoder's, and those are reachable only from Task 16 on.
- Commit after every task with a conventional message, subject ≤ 50 characters, imperative, no period. Nothing is pushed; the owner pushes.

## Contracts

Paths are under `C:/Repositories/Personal/darkfoto` unless written in full.

- **ICC fixtures** (Task 1): `assets/verification/icc/*.icc`, generated by LittleCMS, plain git, `-text` in `.gitattributes`. Names: `srgb.icc`, `gamma-1.8.icc`, `gamma-2.2.icc`, `gamma-2.6.icc`, `v2-srgb.icc`, `v2-gamma-2.2.icc`, `table-256.icc`, `para-type1.icc`, `para-type2.icc`, `para-type3.icc`, `para-type4.icc`, `gray.icc`, `desc-non-ascii.icc`, `desc-empty.icc`, `desc-multilang-us.icc`, `desc-multilang-gb.icc`, `desc-multilang-none.icc`, `bad-truncated.icc`, `bad-magic.icc`, `bad-too-many-tags.icc`, `bad-trc-past-end.icc`, `bad-trc-zero-size.icc`, `bad-curve-count.icc`, `bad-colorant-past-end.icc`, `bad-colorspace.icc`. Read through **`IccFixtures`** (`tests/Darkfoto.Engine.Tests/Color/IccFixtures.cs`, `internal static`): `string Path(string name)`, `byte[] Bytes(string name)`, `IReadOnlyList<string> All`.
- **`IccProfileReader`** (`internal static`, `src/Darkfoto.Engine/Color/IccProfileReader.cs`, namespace `Darkfoto.Engine.Color`): `internal static ColorProfile Read(ReadOnlyMemory<byte> iccBytes)`. Task 2; called by `ColorEngine.LoadProfile` from Task 3.
- **`LcmsProfileOracle`** (`internal static`, `tests/Darkfoto.Engine.Tests/Color/LcmsProfileOracle.cs`): `internal static ColorProfile Load(ReadOnlyMemory<byte> iccBytes)`, today's LittleCMS parse verbatim. Task 3; deleted in Task 4.
- **`IRasterSink`** (`public interface`, `src/Darkfoto.Engine/Formats/IRasterSink.cs`, namespace `Darkfoto.Engine.Formats`): `void Begin(SizeI size, TileFormat format)`; `void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)`. Rules: `Begin` once; `format` is `TileFormat.Bgra8` or `TileFormat.Bgra16`; rows arrive top-down from row 0 with no gaps; `stride ≥ width × bytes per pixel`; pixels are straight-alpha BGRA. Task 5.
- **`TileRasterSink`** (`internal sealed class`, `src/Darkfoto.Engine/Formats/Ingest/TileRasterSink.cs`, namespace `Darkfoto.Engine.Formats.Ingest`): `TileRasterSink(TileStore store) : IRasterSink, IDisposable`; `internal DecodedImage Complete(out TileDeltaSet delta)`. Task 5; used by Tasks 6, 7, 13 and 18.
- **`MemoryRasterSink`** (`internal sealed class`, `tests/Darkfoto.Engine.Tests/Formats/MemoryRasterSink.cs`): `SizeI Size`, `TileFormat Format`, `byte[] Pixels`, `int RowsWritten`, `ushort[] Pixel16At(int x, int y)`, `byte[] Pixel8At(int x, int y)`. Task 5; used by Tasks 6, 7 and 10; copied to the native tests in Task 17.
- **`RawDecoder`** (internal, `src/Darkfoto.Engine/Formats/Raw/RawDecoder.cs`) after Task 6: `DecodeToSurface(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct = default)` (void), `DecodeWithCurve(ReadOnlySpan<byte> bytes, IRasterSink sink, float power, float toe, int outputColor, bool unityWhiteBalance, CancellationToken ct)` (void), `RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct = default)`, `RawCameraColor ReadCameraColor(ReadOnlySpan<byte> bytes)` (unchanged). `DecodedRaw` is deleted.
- **`WebPCodec.DecodeToSink`** (internal static, `src/Darkfoto.Engine/Formats/WebP/WebPCodec.cs`): `internal static void DecodeToSink(ReadOnlySpan<byte> data, IRasterSink sink)`, replacing `DecodeToSurface`. Task 7.
- **`IRawDecoder`** (`public interface`, `src/Darkfoto.Engine/Formats/Raw/IRawDecoder.cs`, namespace `Darkfoto.Engine.Formats.Raw`): `RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file)`; `RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)`. Both throw `RawDecodeException` for a file they cannot read. **`LibRawDecoder`** (`public sealed class : IRawDecoder`, `src/Darkfoto.Engine/Formats/Raw/LibRawDecoder.cs`): forwards to `RawDecoder`. Task 8; `LibRawDecoder` moves to `Darkfoto.Engine.Native` (namespace `Darkfoto.Engine.Native`) in Task 18.
- **`EngineOptions.RawDecoder`** (`public IRawDecoder? RawDecoder { get; init; }`) and **`EngineRuntime.RawDecoder`** (`public IRawDecoder? RawDecoder { get; }`). Task 9. Until Task 16 the runtime substitutes `new LibRawDecoder()` when the option is null; from Task 16 it is the option as given.
- **`IDocumentSerializer.FromManifest` / `DfpDocumentSerializer.FromManifest`** gain a trailing `Formats.Raw.IRawDecoder? rawDecoder = null`; `DfpReader.Rebuild` and `RecoveryStore.Rebuild` pass `runtime.RawDecoder`. Task 9.
- **`FixtureRawDecoder`** (`internal sealed class : IRawDecoder`, `tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoder.cs`): `static ReadOnlySpan<byte> Magic` (`"DFRAWFIX"u8`), `static SizeI PixelSize` (600 × 400), `static RawCameraColor Camera`, `static byte[] StandIn(string tag)`, fields `int CameraColorReads`, `int CameraSpaceDecodes`. Camera fixture `assets/verification/raw-fixtures/sony-ilce6400.camera.txt`, read by **`RawCameraFixture`** (`internal static`, same folder): `RawCameraColor Read(string path)`, `void Write(string path, RawCameraColor color)`, `string FixturePath()`. Task 10.
- **`RawTestCorpus`** after Task 11: `SonyArw()` and `SonyArwPath()` return a fixture stand-in; `Camera` is `FixtureRawDecoder.Camera`; `RealSonyArw()` and `RealSonyArwPath()` return the tracked ARW.
- **`IImageCodecPlugin`** (`public interface`, `src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs`, namespace `Darkfoto.Engine.Formats`): `FileFormat Format { get; }`, `ImmutableArray<string> Extensions { get; }`, `bool AdvertisesEncode { get; }`, `void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)`. **`CodecRegistry`** gains `public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)` (the parameterless constructor means no plug-ins in Task 12; from Task 13 until Task 16 it lists `[new WebPCodecPlugin()]`; from Task 16 it lists none again) and `internal IImageCodecPlugin? PluginFor(FileFormat format)`. Task 12.
- **`WebPCodecPlugin`** (`public sealed class : IImageCodecPlugin`, `src/Darkfoto.Engine/Formats/WebP/WebPCodecPlugin.cs`): Format `WebP`, Extensions `[".webp"]`, `AdvertisesEncode` true. **`EngineOptions.Codecs`** (`public IReadOnlyList<IImageCodecPlugin>? Codecs { get; init; }`), **`EngineRuntime.CodecPlugins`** (`internal IReadOnlyList<IImageCodecPlugin>`). `DocumentManager.Codecs` is built from `runtime.CodecPlugins`. Task 13. Until Task 16 a null option means `[new WebPCodecPlugin()]`; from Task 16 it means none. `WebPCodecPlugin` moves to `Darkfoto.Engine.Native` in Task 17.
- **`FixtureWebP`** (`internal static`, `tests/Darkfoto.Engine.Tests/Formats/FixtureWebP.cs`): `byte[] Encode(byte[] bgra, SizeI size)`; **`FixtureCodecPlugin`** (`internal sealed class : IImageCodecPlugin`, same file): Format `WebP`. Task 14.
- **`NativeCodecs`** (`public static class`): `public static EngineOptions WithNativeCodecs(this EngineOptions options)`, `public static IReadOnlyList<IImageCodecPlugin> Plugins()`, `public static CodecRegistry Registry()`. Created in the engine (`src/Darkfoto.Engine/Formats/NativeCodecs.cs`, namespace `Darkfoto.Engine.Formats`) in Task 15; moved to `src/Darkfoto.Engine.Native/NativeCodecs.cs`, namespace `Darkfoto.Engine.Native`, in Task 17.
- **Projects** (Task 17): `src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj` (references `Darkfoto.Engine`; holds the native DLLs as `Content`), `tests/Darkfoto.Engine.Native.Tests/Darkfoto.Engine.Native.Tests.csproj` (references `Darkfoto.Engine.Native`). `Darkfoto.Engine.Native` grants `InternalsVisibleTo` to `Darkfoto.Engine.Native.Tests`.

## Assumptions (evidence)

- LittleCMS is used by the engine only in `src/Darkfoto.Engine/Color/ColorEngine.cs:94-252`, to read the colour-space class, the description (`cmsGetProfileInfoASCII` into a 256-byte buffer with `"en"`, `"US"`, decoded as UTF-8, trailing NULs stripped), the three colourants (Bradford-adapted D50 → D65 through `Matrix3.BradfordD50ToD65`), and the three TRCs sampled at `i / 8192` for i in 0..8192 into `TabulatedToneCurve`. A missing TRC gives `SrgbToneCurve.Instance`; a missing colourant throws `UnsupportedFormatException`; an open failure throws `MalformedFileException`. Read 2026-10-05.
- `IccTestProfiles` (`tests/Darkfoto.Engine.Tests/Color/IccTestProfiles.cs:9,25`) is the only test-side LittleCMS writer; its callers use γ 1.8, 2.2 (`TransferCurveTests.cs:18`'s `TestGamma`) and 2.6 (`rg SRgbPrimariesWithGamma tests`, 2026-10-05).
- Both decoders already write 256-row BGRA bands through `SurfaceIngest.WriteBands` into `TileSurface.CreateUniform(size, format, 0ul, store)` and `SurfaceWriter` (`RawDecoder.cs:210-247`, `WebPCodec.cs:94-113`), so a sink that buffers 256-row bands and calls `WriteBands` reproduces their tiles.
- `RawDecoder` has two production call sites, `DocumentManager.Open.cs:152` and `DfpDocumentSerializer.cs:1207`; `WebPCodec.DecodeToSurface` one, `DocumentManager.Open.cs:249`. `IsWicDecodable` excludes WebP (`DocumentManager.Open.cs:665-671`), so a WebP file with no plug-in is never routed to WIC.
- Camera-raw probing is managed (`CodecRegistry.cs:121-157`: TIFF inspection plus extension) and calls no decoder.
- `FromManifest` has two production callers, `DfpReader.Rebuild` (`DfpReader.cs:337-358`, given `runtime.CameraProfiles`) and `RecoveryStore.Rebuild` (`RecoveryStore.cs:369-377`, whose `Load(EngineRuntime runtime, …)` at `:167` holds a runtime).
- No engine test asserts on real raw pixels: `RawOpenTests`, `RawReopenTests`, `DfpDevelopRoundTripTests` and `DevelopTableOracleTests` need the Sony camera colour and any pixels (read 2026-10-05). `RawDecodeTests` and `RawCameraColorTests` test LibRaw itself.
- `EngineRuntime.Create` callers that open raw or WebP outside the engine tests: `src/Darkfoto.App/Shell/ShellComposition.cs:130` (through `EngineOptionsFactory.From`), `src/Darkfoto.App/Diagnostics/TabSwitchProbe.cs:42`, `tests/Darkfoto.Benchmarks/DevelopRawProfileScrubBench.cs:268`, `tests/Darkfoto.Benchmarks/DfverifyProgram.cs:296,330`, `tests/Darkfoto.Benchmarks/DevelopScrubBench.cs:175`, `tests/Darkfoto.Benchmarks/DevelopCommitBench.cs:52`, and `tests/Darkfoto.App.Tests/Shell/DevelopSessionTests.cs` (six sites). The app also builds plug-in-free registries at `src/Darkfoto.App/Startup/FileAssociations.cs:84` and `src/Darkfoto.App/Shell/ShellWindowBuilder.cs:2180`.
- `CodecRegistry.BuildDescriptors` (`CodecRegistry.cs:312-325`) lists Dfp, Jpeg, Png, Tiff, Bmp, Gif, WebP, Psd in that order; inserting plug-in rows before Psd keeps the order identical when WebP is the one plug-in.
- `licenses/register.json:4` lists `lcms2.dll`; `build/verify-licenses.ps1:9-11` checks every file in `native/win-x64` against it.
- **Unverified — Task 3 verifies it:** how LittleCMS 2.19.1 folds a non-ASCII description to ASCII. Task 2 implements variant C (a unit below 0xFF kept as one byte, anything else `?`, then UTF-8 decoding, which gives the `?`/U+FFFD spec §3.1 describes) and gives variants A (low byte) and B (proper UTF-8); Task 3's oracle on `desc-non-ascii.icc` decides which stays.
- **Unverified — Task 3 verifies it:** which outcomes LittleCMS gives the malformed fixtures. Task 2's rules (tag-table entries with size 0, offset 0 or past the end are skipped; more than 100 tags or a missing `acsp` fails the open) are the plan's reading of ICC and LittleCMS behaviour; the oracle is authoritative.

- **Recorded gap:** `assets/verification/icc` and `assets/verification/raw-fixtures` get no `register.json` entries in this phase. Spec §3.4's register split happens in 1c/1d, which add the framework's entries; `verify-register.ps1` checks only registered globs, so the gap cannot fail a gate here.
- **Recorded ruling:** spec §3.1's "a plug-in is found by extension" has no test, because §9 item 4 makes the 1a seam decode-only with probing unchanged; `PluginFor` is keyed by the probed format. Extension and signature lookup join the seam in step 3.

## Task index

1. Generate the ICC fixtures with LittleCMS
2. Add the managed ICC reader
3. Prove the reader against LittleCMS and switch to it
4. Remove LittleCMS
5. Add IRasterSink and the engine's tile sink
6. Decode raw through the sink
7. Decode WebP through the sink
8. Add IRawDecoder and the LibRaw adapter
9. Route raw decoding through EngineOptions
10. Add the raw camera fixture and FixtureRawDecoder
11. Move engine raw tests onto the fixture decoder
12. Add codec plug-ins to the registry
13. Make WebP a codec plug-in
14. Move engine WebP tests onto a fixture plug-in
15. Wire the native codecs into darkfoto's callers
16. Remove the transitional decoder defaults
17. Create Darkfoto.Engine.Native with the WebP slice
18. Move the raw slice into Darkfoto.Engine.Native
19. Add native end-to-end tests
20. Phase 1a checkpoint

---

### Task 1: Generate the ICC fixtures with LittleCMS

**Files:**
- Modify: `src/Darkfoto.Engine/Color/LibLcms2Native.cs`
- Create: `tests/Darkfoto.Engine.Tests/Color/IccFixtures.cs`
- Create: `tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs`
- Create: `assets/verification/icc/README.md` and the generated `assets/verification/icc/*.icc`
- Modify: `.gitattributes`

**Interfaces:**
- Consumes: none.
- Produces: the ICC fixtures and `IccFixtures` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Add the LittleCMS bindings the generator needs**

Append inside `LibLcms2Native` (`src/Darkfoto.Engine/Color/LibLcms2Native.cs`), after `cmsCreateRGBProfile`:

```csharp
    [LibraryImport(Lib)]
    internal static partial void cmsSetProfileVersion(nint profile, double version);

    [LibraryImport(Lib)]
    internal static partial nint cmsBuildTabulatedToneCurve16(
        nint contextId,
        uint entries,
        [In] ushort[] values
    );

    [LibraryImport(Lib)]
    internal static partial nint cmsBuildParametricToneCurve(
        nint contextId,
        int type,
        [In] double[] parameters
    );

    [LibraryImport(Lib)]
    internal static partial nint cmsCreateGrayProfile(in CieXyY whitePoint, nint transferFunction);

    [LibraryImport(Lib)]
    internal static partial nint cmsMLUalloc(nint contextId, uint items);

    [LibraryImport(Lib)]
    internal static partial void cmsMLUfree(nint mlu);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.I4)]
    internal static partial int cmsMLUsetWide(
        nint mlu,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string languageCode,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string countryCode,
        [MarshalAs(UnmanagedType.LPWStr)] string text
    );

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.I4)]
    internal static partial int cmsWriteTag(nint profile, uint tag, nint data);

    internal const uint SigProfileDescriptionTag = 0x64657363; // 'desc'
```

- [ ] **Step 2: Add the fixture locator**

`tests/Darkfoto.Engine.Tests/Color/IccFixtures.cs`:

```csharp
using System.IO;

namespace Darkfoto.Engine.Tests.Color;

/// <summary>
/// The committed ICC profiles under <c>assets/verification/icc</c>, generated once by LittleCMS
/// (see that folder's README). Located by walking up to <c>assets</c>, as the corpus helpers do.
/// </summary>
internal static class IccFixtures
{
    internal static IReadOnlyList<string> All { get; } =
    [
        "srgb.icc",
        "gamma-1.8.icc",
        "gamma-2.2.icc",
        "gamma-2.6.icc",
        "v2-srgb.icc",
        "v2-gamma-2.2.icc",
        "table-256.icc",
        "para-type1.icc",
        "para-type2.icc",
        "para-type3.icc",
        "para-type4.icc",
        "gray.icc",
        "desc-non-ascii.icc",
        "desc-empty.icc",
        "desc-multilang-us.icc",
        "desc-multilang-gb.icc",
        "desc-multilang-none.icc",
        "bad-truncated.icc",
        "bad-magic.icc",
        "bad-too-many-tags.icc",
        "bad-trc-past-end.icc",
        "bad-trc-zero-size.icc",
        "bad-curve-count.icc",
        "bad-colorant-past-end.icc",
        "bad-colorspace.icc",
    ];

    internal static string Directory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return System.IO.Path.Combine(dir!.FullName, "assets", "verification", "icc");
    }

    internal static string Path(string name) => System.IO.Path.Combine(Directory(), name);

    internal static byte[] Bytes(string name) => File.ReadAllBytes(Path(name));
}
```

- [ ] **Step 3: Write the generator**

`tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs`. It runs only when `DARKFOTO_WRITE_ICC_FIXTURES=1`, so an ordinary test run never rewrites the files:

```csharp
using System.Buffers.Binary;
using System.IO;
using Darkfoto.Engine.Color;
using Xunit;

namespace Darkfoto.Engine.Tests.Color;

public sealed class IccFixtureGenerator
{
    private static readonly LibLcms2Native.CieXyY D65 = new() { x = 0.3127, y = 0.3290, Y = 1.0 };

    private static readonly LibLcms2Native.CieXyYTriple SrgbPrimaries = new()
    {
        Red = new LibLcms2Native.CieXyY { x = 0.6400, y = 0.3300, Y = 1.0 },
        Green = new LibLcms2Native.CieXyY { x = 0.3000, y = 0.6000, Y = 1.0 },
        Blue = new LibLcms2Native.CieXyY { x = 0.1500, y = 0.0600, Y = 1.0 },
    };

    [Fact]
    public void WriteFixtures()
    {
        if (Environment.GetEnvironmentVariable("DARKFOTO_WRITE_ICC_FIXTURES") != "1")
            return;

        string dir = IccFixtures.Directory();
        Directory.CreateDirectory(dir);
        void Write(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(dir, name), bytes);

        byte[] srgb = Save(LibLcms2Native.cmsCreate_sRGBProfile(), version: null);
        Write("srgb.icc", srgb);
        Write("gamma-1.8.icc", Rgb(Gamma(1.8), version: null));
        Write("gamma-2.2.icc", Rgb(Gamma(2.2), version: null));
        Write("gamma-2.6.icc", Rgb(Gamma(2.6), version: null));
        Write("v2-srgb.icc", Save(LibLcms2Native.cmsCreate_sRGBProfile(), version: 2.1));
        byte[] v2Gamma = Rgb(Gamma(2.2), version: 2.1);
        Write("v2-gamma-2.2.icc", v2Gamma);

        var table = new ushort[256];
        for (int i = 0; i < table.Length; i++)
            table[i] = (ushort)Math.Round(65535.0 * Math.Pow(i / 255.0, 2.0));
        Write("table-256.icc", Rgb(LibLcms2Native.cmsBuildTabulatedToneCurve16(0, 256, table), null));

        // LittleCMS numbers its parametric types one above ICC's: its 2..5 are ICC functions 1..4.
        Write("para-type1.icc", Rgb(Para(2, [2.2, 0.95, 0.05]), null));
        Write("para-type2.icc", Rgb(Para(3, [2.2, 0.95, 0.05, 0.01]), null));
        Write("para-type3.icc", Rgb(Para(4, [2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045]), null));
        Write(
            "para-type4.icc",
            Rgb(Para(5, [2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045, 0.0, 0.001]), null)
        );

        nint grayCurve = Gamma(2.2);
        try
        {
            Write("gray.icc", Save(LibLcms2Native.cmsCreateGrayProfile(D65, grayCurve), null));
        }
        finally
        {
            LibLcms2Native.cmsFreeToneCurve(grayCurve);
        }

        Write("desc-non-ascii.icc", WithDescription([("en", "US", "Café profil ✓")]));
        Write("desc-empty.icc", WithDescription([("en", "US", "")]));
        Write(
            "desc-multilang-us.icc",
            WithDescription([("fr", "FR", "Profil"), ("en", "GB", "Profile GB"), ("en", "US", "Profile US")])
        );
        Write("desc-multilang-gb.icc", WithDescription([("fr", "FR", "Profil"), ("en", "GB", "Profile GB")]));
        Write("desc-multilang-none.icc", WithDescription([("fr", "FR", "Profil"), ("de", "DE", "Profil DE")]));

        Write("bad-truncated.icc", srgb[..100]);
        Write("bad-magic.icc", Patched(srgb, b => b.AsSpan(36, 4).Clear()));
        Write(
            "bad-too-many-tags.icc",
            Patched(srgb, b => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(128), 101))
        );
        Write("bad-trc-past-end.icc", PatchedEntry(srgb, 0x72545243, (b, e) => SetOffset(b, e, (uint)b.Length)));
        Write("bad-trc-zero-size.icc", PatchedEntry(srgb, 0x72545243, (b, e) => SetSize(b, e, 0)));
        Write(
            "bad-curve-count.icc",
            PatchedEntry(
                v2Gamma,
                0x72545243,
                (b, e) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan((int)Offset(b, e) + 8), 0x7FFFFFFF)
            )
        );
        Write(
            "bad-colorant-past-end.icc",
            PatchedEntry(srgb, 0x7258595A, (b, e) => SetOffset(b, e, (uint)b.Length))
        );
        Write("bad-colorspace.icc", Patched(srgb, b => "XYZ "u8.CopyTo(b.AsSpan(16))));
    }

    private static nint Gamma(double gamma) => LibLcms2Native.cmsBuildGamma(0, gamma);

    private static nint Para(int type, double[] parameters) =>
        LibLcms2Native.cmsBuildParametricToneCurve(0, type, parameters);

    private static byte[] Rgb(nint curve, double? version)
    {
        try
        {
            return Save(LibLcms2Native.cmsCreateRGBProfile(D65, SrgbPrimaries, [curve, curve, curve]), version);
        }
        finally
        {
            LibLcms2Native.cmsFreeToneCurve(curve);
        }
    }

    private static byte[] WithDescription((string Lang, string Country, string Text)[] records)
    {
        nint profile = LibLcms2Native.cmsCreate_sRGBProfile();
        nint mlu = LibLcms2Native.cmsMLUalloc(0, (uint)records.Length);
        try
        {
            foreach (var (lang, country, text) in records)
                Assert.NotEqual(0, LibLcms2Native.cmsMLUsetWide(mlu, lang, country, text));
            Assert.NotEqual(0, LibLcms2Native.cmsWriteTag(profile, LibLcms2Native.SigProfileDescriptionTag, mlu));
            return Save(profile, version: null);
        }
        finally
        {
            LibLcms2Native.cmsMLUfree(mlu);
        }
    }

    private static byte[] Save(nint profile, double? version)
    {
        Assert.NotEqual(0, profile);
        try
        {
            if (version is { } v)
                LibLcms2Native.cmsSetProfileVersion(profile, v);
            uint size = 0;
            Assert.NotEqual(0, LibLcms2Native.cmsSaveProfileToMem(profile, Span<byte>.Empty, ref size));
            byte[] buffer = new byte[size];
            Assert.NotEqual(0, LibLcms2Native.cmsSaveProfileToMem(profile, buffer, ref size));
            return buffer;
        }
        finally
        {
            _ = LibLcms2Native.cmsCloseProfile(profile);
        }
    }

    private static byte[] Patched(byte[] source, Action<byte[]> patch)
    {
        byte[] copy = (byte[])source.Clone();
        patch(copy);
        return copy;
    }

    private static byte[] PatchedEntry(byte[] source, uint signature, Action<byte[], int> patch) =>
        Patched(source, b => patch(b, EntryOf(b, signature)));

    // The byte offset of the tag-table entry for a signature: 12 bytes each, after the count at 128.
    private static int EntryOf(byte[] b, uint signature)
    {
        uint count = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(128));
        for (int i = 0; i < count; i++)
        {
            int entry = 132 + (i * 12);
            if (BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(entry)) == signature)
                return entry;
        }
        throw new InvalidOperationException($"no tag 0x{signature:X8}");
    }

    private static uint Offset(byte[] b, int entry) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(entry + 4));

    private static void SetOffset(byte[] b, int entry, uint offset) =>
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(entry + 4), offset);

    private static void SetSize(byte[] b, int entry, uint size) =>
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(entry + 8), size);
}
```

- [ ] **Step 4: Build, then run the generator**

Run: `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 600 s), then in PowerShell
`$env:DARKFOTO_WRITE_ICC_FIXTURES='1'; tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Color.IccFixtureGenerator; Remove-Item Env:DARKFOTO_WRITE_ICC_FIXTURES` (timeout 300 s).
Expected: `total: 1, failed: 0`, and `assets/verification/icc/` holds the 25 files of the Contracts list. Confirm with `ls assets/verification/icc | wc -l` → 25.

- [ ] **Step 5: Mark the fixtures binary and write the README**

Add to `.gitattributes`, after the golden-PNG rule:

```
# Committed ICC fixtures are binary (plain git, not LFS; generated once by LittleCMS).
assets/verification/icc/*.icc -text
```

`assets/verification/icc/README.md`:

```markdown
# ICC fixtures

Generated once by LittleCMS 2.19.1 (`native/win-x64/lcms2.dll` as vendored on 2026-08-07) through
`tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs`, run with `DARKFOTO_WRITE_ICC_FIXTURES=1`.
The generator and the LittleCMS bindings are removed once the managed reader is proven against
LittleCMS (spec D-IM5); the generator stays readable in git history at the commit that adds these
files. Do not regenerate them by hand: every test that reads a profile reads these bytes.

| File | What it covers |
|---|---|
| `srgb.icc` | `cmsCreate_sRGBProfile`, v4 |
| `gamma-1.8.icc`, `gamma-2.2.icc`, `gamma-2.6.icc` | sRGB primaries, D65 white, pure gamma (`IccTestProfiles.SRgbPrimariesWithGamma`) |
| `v2-srgb.icc`, `v2-gamma-2.2.icc` | the same written as v2.1 (`curveType`, `textDescriptionType`) |
| `table-256.icc` | a 256-entry tabulated curve, y = x² |
| `para-type1.icc` … `para-type4.icc` | ICC parametric functions 1 to 4 |
| `gray.icc` | a gray profile |
| `desc-*.icc` | non-ASCII, empty and multi-language descriptions |
| `bad-*.icc` | malformed profiles, each one fault |
```

- [ ] **Step 6: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Color/LibLcms2Native.cs tests/Darkfoto.Engine.Tests/Color/IccFixtures.cs tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs assets/verification/icc .gitattributes
git -C C:/Repositories/Personal/darkfoto commit -m "test(color): generate ICC fixtures with lcms2"
```

---

### Task 2: Add the managed ICC reader

**Files:**
- Create: `src/Darkfoto.Engine/Color/IccProfileReader.cs`
- Test: `tests/Darkfoto.Engine.Tests/Color/IccProfileReaderTests.cs`

**Interfaces:**
- Consumes: the ICC fixtures and `IccFixtures` (Contracts).
- Produces: `IccProfileReader.Read` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkfoto.Engine.Tests/Color/IccProfileReaderTests.cs`:

```csharp
using Darkfoto.Engine.Color;
using Darkfoto.Engine.Formats;
using Xunit;

namespace Darkfoto.Engine.Tests.Color;

public sealed class IccProfileReaderTests
{
    private static ColorProfile Read(string name) => IccProfileReader.Read(IccFixtures.Bytes(name));

    [Fact]
    public void Srgb_IsAnRgbProfileWhoseCurveDecodesLikeSrgb()
    {
        var profile = Read("srgb.icc");

        Assert.Equal(ColorSpaceClass.Rgb, profile.ColorSpace);
        foreach (float encoded in new[] { 0f, 0.02f, 0.25f, 0.5f, 0.75f, 1f })
            Assert.True(Math.Abs(Srgb.Decode(encoded) - profile.Trc.Red.ToLinear(encoded)) < 0.001f);
    }

    [Theory]
    [InlineData("gamma-1.8.icc", 1.8)]
    [InlineData("gamma-2.2.icc", 2.2)]
    [InlineData("v2-gamma-2.2.icc", 2.2)]
    public void PureGamma_DecodesAsAPower(string name, double gamma)
    {
        var profile = Read(name);

        foreach (float x in new[] { 0.1f, 0.5f, 0.9f })
            Assert.True(Math.Abs(Math.Pow(x, gamma) - profile.Trc.Green.ToLinear(x)) < 0.001);
    }

    [Fact]
    public void Primaries_MatchTheBuiltInSrgbMatrix()
    {
        var profile = Read("gamma-2.2.icc");

        // sRGB primaries and white, so the adapted matrix is the built-in one to the colorants'
        // s15Fixed16 precision. Columns are recovered by applying unit vectors (Matrix3 has no
        // element accessor), with IccProfileLoadTests' tolerance.
        const float tolerance = 0.003f;
        foreach ((float r, float g, float b) in ((float, float, float)[])[(1, 0, 0), (0, 1, 0), (0, 0, 1)])
        {
            profile.RgbToXyz.Apply(r, g, b, out float ax, out float ay, out float az);
            Matrix3.SRgbToXyz.Apply(r, g, b, out float ex, out float ey, out float ez);
            Assert.True(
                Math.Abs(ax - ex) < tolerance && Math.Abs(ay - ey) < tolerance && Math.Abs(az - ez) < tolerance,
                $"primary ({r},{g},{b}) mapped to ({ax},{ay},{az}), expected about ({ex},{ey},{ez})"
            );
        }
    }

    [Fact]
    public void Gray_UsesTheSrgbPlaceholders()
    {
        var profile = Read("gray.icc");

        Assert.Equal(ColorSpaceClass.Gray, profile.ColorSpace);
        Assert.Same(SrgbToneCurve.Instance, profile.Trc.Red);
        Assert.Equal(Matrix3.SRgbToXyz, profile.RgbToXyz);
    }

    [Theory]
    [InlineData("desc-multilang-us.icc", "Profile US")]
    [InlineData("desc-multilang-gb.icc", "Profile GB")]
    [InlineData("desc-multilang-none.icc", "Profil")]
    [InlineData("desc-empty.icc", "")]
    public void Description_PicksEnUsThenEnThenTheFirstRecord(string name, string expected) =>
        Assert.Equal(expected, Read(name).Description);

    [Fact]
    public void Id_IsAContentHash()
    {
        var a = Read("srgb.icc");
        var b = IccProfileReader.Read(IccFixtures.Bytes("srgb.icc"));
        var c = Read("gamma-2.2.icc");

        Assert.Equal(a.Id, b.Id);
        Assert.NotEqual(a.Id, c.Id);
        Assert.StartsWith("icc:", a.Id.Name);
    }

    [Theory]
    [InlineData("bad-truncated.icc")]
    [InlineData("bad-magic.icc")]
    [InlineData("bad-too-many-tags.icc")]
    public void AnUnreadableHeader_IsMalformed(string name) =>
        Assert.Throws<MalformedFileException>(() => Read(name));

    [Fact]
    public void AnEmptyBuffer_IsMalformed() =>
        Assert.Throws<MalformedFileException>(() => IccProfileReader.Read(ReadOnlyMemory<byte>.Empty));

    [Theory]
    [InlineData("bad-colorant-past-end.icc")]
    [InlineData("bad-colorspace.icc")]
    public void AMissingColorantOrAnUnknownSpace_IsUnsupported(string name) =>
        Assert.Throws<UnsupportedFormatException>(() => Read(name));

    [Theory]
    [InlineData("bad-trc-past-end.icc")]
    [InlineData("bad-trc-zero-size.icc")]
    [InlineData("bad-curve-count.icc")]
    public void AnUnreadableRedCurve_FallsBackToSrgb(string name) =>
        Assert.Same(SrgbToneCurve.Instance, Read(name).Trc.Red);
}
```

`ColorProfileId` is `record struct ColorProfileId(string Name)` (`src/Darkfoto.Engine/Color/ColorTypes.cs:12`) and `Matrix3` exposes only `Apply` (no element accessor); the code above uses exactly those.

- [ ] **Step 2: Run the tests to verify they fail**

Run: build, then `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-class Darkfoto.Engine.Tests.Color.IccProfileReaderTests` (timeout 300 s).
Expected: build error, `IccProfileReader` does not exist.

- [ ] **Step 3: Write the reader**

`src/Darkfoto.Engine/Color/IccProfileReader.cs`:

```csharp
using System.Buffers.Binary;
using System.Text;
using Darkfoto.Engine.Documents;
using Darkfoto.Engine.Formats;

namespace Darkfoto.Engine.Color;

/// <summary>
/// Reads the parts of an ICC profile <see cref="ColorEngine"/> uses: the colour-space class, the
/// description, the three colourants and the three tone curves (D-IM5). It reproduces LittleCMS
/// 2.19.1's answers, which the oracle in the engine tests pins: a header it cannot read is
/// malformed, a tag-table entry it cannot use is skipped, a missing colourant is unsupported, and
/// a missing or unreadable curve falls back to sRGB's.
/// </summary>
internal static class IccProfileReader
{
    private const int HeaderBytes = 128;
    private const int MaxTags = 100;
    private const uint Acsp = 0x61637370;
    private const uint SpaceRgb = 0x52474220;
    private const uint SpaceGray = 0x47524159;
    private const uint SpaceCmyk = 0x434D594B;
    private const uint TagDescription = 0x64657363;
    private const uint TagRedColorant = 0x7258595A;
    private const uint TagGreenColorant = 0x6758595A;
    private const uint TagBlueColorant = 0x6258595A;
    private const uint TagRedTrc = 0x72545243;
    private const uint TagGreenTrc = 0x67545243;
    private const uint TagBlueTrc = 0x62545243;
    private const uint TypeXyz = 0x58595A20;
    private const uint TypeCurve = 0x63757276;
    private const uint TypeParametric = 0x70617261;
    private const uint TypeTextDescription = 0x64657363;
    private const uint TypeMultiLocalized = 0x6D6C7563;

    // ColorEngine read the description into 256 bytes, terminator included.
    private const int DescriptionBytes = 255;

    private static readonly int[] ParametricCounts = [1, 3, 4, 5, 7];

    internal static ColorProfile Read(ReadOnlyMemory<byte> iccBytes)
    {
        if (iccBytes.IsEmpty)
            throw new MalformedFileException("An empty buffer is not an ICC profile.");

        ReadOnlySpan<byte> bytes = iccBytes.Span;
        var tags =
            ReadTagTable(bytes)
            ?? throw new MalformedFileException("The bytes are not a readable ICC profile.");

        uint space = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        var colorSpace = space switch
        {
            SpaceRgb => ColorSpaceClass.Rgb,
            SpaceGray => ColorSpaceClass.Gray,
            SpaceCmyk => ColorSpaceClass.Cmyk,
            _ => throw new UnsupportedFormatException($"ICC colour space 0x{space:X8} is not supported."),
        };

        string description = ReadDescription(bytes, tags);
        var rgbToXyz =
            colorSpace == ColorSpaceClass.Rgb ? ReadAdaptedPrimaries(bytes, tags) : Matrix3.SRgbToXyz;
        var trc =
            colorSpace == ColorSpaceClass.Rgb
                ? new ToneCurveSet(
                    ReadToneCurve(bytes, tags, TagRedTrc),
                    ReadToneCurve(bytes, tags, TagGreenTrc),
                    ReadToneCurve(bytes, tags, TagBlueTrc)
                )
                : ToneCurveSet.Srgb;

        return new ColorProfile(
            new ColorProfileId(ContentId(bytes)),
            description,
            colorSpace,
            rgbToXyz,
            iccBytes,
            trc
        );
    }

    // Entries a reader cannot use are skipped rather than fatal, so one bad tag costs that tag alone.
    private static Dictionary<uint, (int Offset, int Size)>? ReadTagTable(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes + 4)
            return null;
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes[36..]) != Acsp)
            return null;

        long declared = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        long end = Math.Min(declared, bytes.Length);
        uint count = BinaryPrimitives.ReadUInt32BigEndian(bytes[HeaderBytes..]);
        if (count > MaxTags || HeaderBytes + 4 + (count * 12L) > bytes.Length)
            return null;

        var tags = new Dictionary<uint, (int, int)>();
        for (int i = 0; i < count; i++)
        {
            var entry = bytes.Slice(HeaderBytes + 4 + (i * 12), 12);
            uint signature = BinaryPrimitives.ReadUInt32BigEndian(entry);
            long offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            if (size == 0 || offset == 0 || offset + size > end)
                continue;
            tags.TryAdd(signature, ((int)offset, (int)size));
        }
        return tags;
    }

    private static ReadOnlySpan<byte> Tag(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature
    ) => tags.TryGetValue(signature, out var t) ? bytes.Slice(t.Offset, t.Size) : default;

    private static uint TypeOf(ReadOnlySpan<byte> tag) =>
        tag.Length >= 8 ? BinaryPrimitives.ReadUInt32BigEndian(tag) : 0;

    private static double S15Fixed16(ReadOnlySpan<byte> b) =>
        BinaryPrimitives.ReadInt32BigEndian(b) / 65536.0;

    // ICC stores colorants adapted to the D50 connection space; every built-in matrix here is D65.
    private static Matrix3 ReadAdaptedPrimaries(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int, int)> tags
    )
    {
        var r = ReadXyz(Tag(bytes, tags, TagRedColorant));
        var g = ReadXyz(Tag(bytes, tags, TagGreenColorant));
        var b = ReadXyz(Tag(bytes, tags, TagBlueColorant));
        var d50 = new Matrix3(
            (float)r.X,
            (float)g.X,
            (float)b.X,
            (float)r.Y,
            (float)g.Y,
            (float)b.Y,
            (float)r.Z,
            (float)g.Z,
            (float)b.Z
        );
        return Matrix3.BradfordD50ToD65.Multiply(d50);
    }

    private static (double X, double Y, double Z) ReadXyz(ReadOnlySpan<byte> tag)
    {
        if (TypeOf(tag) != TypeXyz || tag.Length < 20)
            throw new UnsupportedFormatException(
                "The ICC profile has no colorant tags; LUT-based profiles are not supported yet."
            );
        return (S15Fixed16(tag[8..]), S15Fixed16(tag[12..]), S15Fixed16(tag[16..]));
    }

    private static ToneCurve ReadToneCurve(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int, int)> tags,
        uint signature
    )
    {
        var evaluate = CurveOf(Tag(bytes, tags, signature));
        if (evaluate is null)
            return SrgbToneCurve.Instance;

        var samples = new float[TabulatedToneCurve.Samples + 1];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (float)evaluate((float)i / TabulatedToneCurve.Samples);
        return new TabulatedToneCurve(samples);
    }

    private static Func<double, double>? CurveOf(ReadOnlySpan<byte> tag)
    {
        uint type = TypeOf(tag);
        if (type == TypeCurve && tag.Length >= 12)
        {
            long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (12 + (count * 2) > tag.Length)
                return null;
            if (count == 0)
                return x => x;
            if (count == 1)
            {
                double gamma = BinaryPrimitives.ReadUInt16BigEndian(tag[12..]) / 256.0;
                return x => Math.Pow(x, gamma);
            }
            var table = new ushort[count];
            for (int i = 0; i < count; i++)
                table[i] = BinaryPrimitives.ReadUInt16BigEndian(tag[(12 + (i * 2))..]);
            return x => Tabulated(table, x);
        }

        if (type == TypeParametric && tag.Length >= 12)
        {
            int function = BinaryPrimitives.ReadUInt16BigEndian(tag[8..]);
            if (function >= ParametricCounts.Length)
                return null;
            int n = ParametricCounts[function];
            if (12 + (n * 4) > tag.Length)
                return null;
            var p = new double[7];
            for (int i = 0; i < n; i++)
                p[i] = S15Fixed16(tag[(12 + (i * 4))..]);
            return x => Parametric(function, p, x);
        }

        return null;
    }

    // LittleCMS evaluates a tabulated curve in 16 bits: the input is rounded to a 16-bit word, the
    // table is interpolated linearly, and the result is rounded to a word again.
    private static double Tabulated(ushort[] table, double x)
    {
        int input = SaturateWord(x * 65535.0);
        int last = table.Length - 1;
        if (input == 0xFFFF)
            return table[last] / 65535.0;
        double position = last * (input / 65535.0);
        int cell0 = (int)Math.Floor(position);
        int cell1 = (int)Math.Ceiling(position);
        double rest = position - cell0;
        double value = table[cell0] + ((table[cell1] - table[cell0]) * rest);
        return SaturateWord(value) / 65535.0;
    }

    private static int SaturateWord(double d)
    {
        d += 0.5;
        if (d <= 0)
            return 0;
        if (d >= 65535.0)
            return 0xFFFF;
        return (int)Math.Floor(d);
    }

    // ICC.1 parametricCurveType functions 0 to 4, parameters g, a, b, c, d, e, f in that order.
    private static double Parametric(int function, double[] p, double x)
    {
        double g = p[0],
            a = p[1],
            b = p[2],
            c = p[3],
            d = p[4],
            e = p[5],
            f = p[6];
        double Power(double v) => v > 0 ? Math.Pow(v, g) : 0;
        return function switch
        {
            0 => x >= 0 ? Math.Pow(x, g) : 0,
            1 => a != 0 && x >= -b / a ? Power((a * x) + b) : 0,
            2 => a != 0 && x >= -b / a ? Power((a * x) + b) + c : c,
            3 => x >= d ? Power((a * x) + b) : c * x,
            _ => x >= d ? Power((a * x) + b) + e : (c * x) + f,
        };
    }

    private static string ReadDescription(ReadOnlySpan<byte> bytes, Dictionary<uint, (int, int)> tags)
    {
        var tag = Tag(bytes, tags, TagDescription);
        string? text = TypeOf(tag) switch
        {
            TypeTextDescription => ReadTextDescription(tag),
            TypeMultiLocalized => ReadMultiLocalized(tag),
            _ => null,
        };
        return text is null ? "Embedded ICC profile" : ToAscii(text);
    }

    private static string? ReadTextDescription(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 12)
            return null;
        long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
        if (12 + count > tag.Length)
            return null;
        var ascii = tag.Slice(12, (int)count);
        int nul = ascii.IndexOf((byte)0);
        return Encoding.Latin1.GetString(nul >= 0 ? ascii[..nul] : ascii);
    }

    // The record LittleCMS picks for "en"/"US": an exact match, else the first "en", else the first.
    private static string? ReadMultiLocalized(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 16)
            return null;
        long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
        long recordSize = BinaryPrimitives.ReadUInt32BigEndian(tag[12..]);
        if (count == 0 || recordSize < 12 || 16 + (count * recordSize) > tag.Length)
            return null;

        int best = -1;
        for (int i = 0; i < count; i++)
        {
            var record = tag.Slice(16 + (int)(i * recordSize), 12);
            bool en = record[0] == (byte)'e' && record[1] == (byte)'n';
            bool us = record[2] == (byte)'U' && record[3] == (byte)'S';
            if (en && us)
            {
                best = i;
                break;
            }
            if (en && best < 0)
                best = i;
        }
        if (best < 0)
            best = 0;

        var chosen = tag.Slice(16 + (int)(best * recordSize), 12);
        long length = BinaryPrimitives.ReadUInt32BigEndian(chosen[4..]);
        long offset = BinaryPrimitives.ReadUInt32BigEndian(chosen[8..]);
        if (offset + length > tag.Length)
            return null;
        return Encoding.BigEndianUnicode.GetString(tag.Slice((int)offset, (int)length));
    }

    // LittleCMS's ASCII fold keeps a UTF-16 unit below 0xFF as one byte and writes '?' for any
    // other, and ColorEngine decoded the result as UTF-8. Task 3's oracle confirms this variant (C)
    // or selects variant A or B instead.
    private static string ToAscii(string text)
    {
        int length = Math.Min(text.Length, DescriptionBytes);
        var buffer = new byte[length];
        for (int i = 0; i < length; i++)
            buffer[i] = text[i] < 0xFF ? (byte)text[i] : (byte)'?';
        int end = length;
        while (end > 0 && buffer[end - 1] == 0)
            end--;
        return Encoding.UTF8.GetString(buffer, 0, end);
    }

    private static string ContentId(ReadOnlySpan<byte> iccBytes)
    {
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(iccBytes, digest);
        return "icc:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }
}
```

Two fallbacks, used only if Task 3's oracle rejects the variant above (C) on `desc-non-ascii.icc`. **Variant A** keeps every unit's low byte: replace the loop body with `buffer[i] = (byte)text[i];`. **Variant B** encodes properly:

```csharp
    private static string ToAscii(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int end = Math.Min(utf8.Length, DescriptionBytes);
        while (end > 0 && utf8[end - 1] == 0)
            end--;
        return Encoding.UTF8.GetString(utf8, 0, end);
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Color.IccProfileReaderTests` (timeout 300 s).
Expected: `failed: 0`. A failure on a malformed fixture is resolved in Task 3 by the oracle; if one fails here, record it in the task report and change the test's expected outcome only after Task 3 shows LittleCMS gives that outcome.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Color/IccProfileReader.cs tests/Darkfoto.Engine.Tests/Color/IccProfileReaderTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "feat(color): add a managed ICC profile reader"
```

---

### Task 3: Prove the reader against LittleCMS and switch to it

**Files:**
- Create: `tests/Darkfoto.Engine.Tests/Color/LcmsProfileOracle.cs`
- Create: `tests/Darkfoto.Engine.Tests/Color/IccOracleTests.cs`
- Modify: `src/Darkfoto.Engine/Color/ColorEngine.cs`
- Modify: `tests/Darkfoto.Engine.Tests/Color/IccTestProfiles.cs`

**Interfaces:**
- Consumes: `IccProfileReader.Read`, the ICC fixtures (Contracts).
- Produces: `ColorEngine.LoadProfile` backed by the managed reader.

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Copy today's LittleCMS parse into a test oracle**

Create `tests/Darkfoto.Engine.Tests/Color/LcmsProfileOracle.cs` holding `internal static class LcmsProfileOracle` in namespace `Darkfoto.Engine.Tests.Color`, whose `internal static ColorProfile Load(ReadOnlyMemory<byte> iccBytes)` is the body of `ColorEngine.LoadProfile` (`ColorEngine.cs:87-131`) copied verbatim, with the private helpers it calls (`ReadToneCurves`, `ReadToneCurve`, `ContentId`, `ReadDescription`, `ReadAdaptedPrimaries`, `ReadColorant`, `ColorEngine.cs:139-253`) copied verbatim as private static members. Add `using Darkfoto.Engine.Color; using Darkfoto.Engine.Documents; using Darkfoto.Engine.Formats;`. Change nothing in the copied code.

- [ ] **Step 2: Write the oracle test**

`tests/Darkfoto.Engine.Tests/Color/IccOracleTests.cs`:

```csharp
using Darkfoto.Engine.Color;
using Xunit;

namespace Darkfoto.Engine.Tests.Color;

/// <summary>
/// D-IM5's proof: on every committed fixture, the managed reader and LittleCMS 2.19.1 agree. Deleted
/// together with LittleCMS; its last green run is recorded in the plan's ledger.
/// </summary>
public sealed class IccOracleTests
{
    public static TheoryData<string> Fixtures() => [.. IccFixtures.All];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheManagedReader_AgreesWithLittleCms(string name)
    {
        byte[] bytes = IccFixtures.Bytes(name);
        var (lcms, lcmsError) = Attempt(() => LcmsProfileOracle.Load(bytes));
        var (managed, managedError) = Attempt(() => IccProfileReader.Read(bytes));

        Assert.Equal(lcmsError?.GetType(), managedError?.GetType());
        if (lcms is null || managed is null)
            return;

        Assert.Equal(lcms.Id, managed.Id);
        Assert.Equal(lcms.Description, managed.Description);
        Assert.Equal(lcms.ColorSpace, managed.ColorSpace);
        Assert.Equal(lcms.RgbToXyz, managed.RgbToXyz);
        AssertCurve(lcms.Trc.Red, managed.Trc.Red, name);
        AssertCurve(lcms.Trc.Green, managed.Trc.Green, name);
        AssertCurve(lcms.Trc.Blue, managed.Trc.Blue, name);
    }

    // Fixtures whose curves are tables on disk: LittleCMS writes v2 sRGB as a 4096-entry curv table.
    private static readonly HashSet<string> TabulatedFixtures = ["table-256.icc", "v2-srgb.icc"];

    // 2/65535 covers a tabulated curve, which LittleCMS rounds through 16 bits; gamma and parametric
    // curves agree to float precision.
    private static void AssertCurve(ToneCurve expected, ToneCurve actual, string name)
    {
        Assert.Equal(expected.GetType(), actual.GetType());
        double tolerance = TabulatedFixtures.Contains(name) ? 2.0 / 65535 : 1e-6;
        for (int i = 0; i <= TabulatedToneCurve.Samples; i++)
        {
            float x = (float)i / TabulatedToneCurve.Samples;
            Assert.True(
                Math.Abs(expected.ToLinear(x) - actual.ToLinear(x)) <= tolerance,
                $"{name}: at {x} LittleCMS gives {expected.ToLinear(x)}, the reader {actual.ToLinear(x)}"
            );
        }
    }

    private static (ColorProfile? Profile, Exception? Error) Attempt(Func<ColorProfile> read)
    {
        try
        {
            return (read(), null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }
}
```

- [ ] **Step 3: Run the oracle and resolve every disagreement toward LittleCMS**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Color.IccOracleTests` (timeout 600 s).
Expected: `total: 25`. For every failing fixture, change `IccProfileReader` (never the oracle's comparisons or the fixture) until it agrees. The one edit allowed in the oracle is `TabulatedFixtures`: a fixture that disagrees only by at most 2/65535 joins that list only after its bytes confirm its `rTRC` tag is a `curv` with a count above 1 (read the tag-table entry for `0x72545243` and the count at the tag's offset + 8), named in the task report with that count; a gamma or parametric curve that disagrees is a reader defect; on `desc-non-ascii.icc`, if variant C disagrees, try variant A, then variant B (Task 2); on a `bad-*` fixture, change the matching rule in `ReadTagTable`, `CurveOf` or `ReadXyz`. Then rerun `IccProfileReaderTests` and change an expected outcome there only to the one the oracle just showed. Both classes must end with `failed: 0`. Record in the task report which variant `ToAscii` uses and every rule changed.

- [ ] **Step 4: Switch ColorEngine to the reader**

In `src/Darkfoto.Engine/Color/ColorEngine.cs`, replace the body of `LoadProfile` with `=> IccProfileReader.Read(iccBytes);` (keep its doc comment and signature), and delete the now-unused private helpers `ReadToneCurves`, `ReadToneCurve`, `ContentId`, `ReadDescription`, `ReadAdaptedPrimaries` and `ReadColorant`. Keep `ColorEngine`'s `using` lines only as far as the remaining code needs them.

- [ ] **Step 5: Read the committed fixtures in IccTestProfiles**

Replace the body of `tests/Darkfoto.Engine.Tests/Color/IccTestProfiles.cs` with:

```csharp
namespace Darkfoto.Engine.Tests.Color;

// Real ICC bytes from the committed LittleCMS-generated fixtures (assets/verification/icc), so the
// tests parse genuine profiles without a native dependency.
internal static class IccTestProfiles
{
    public static byte[] SRgb() => IccFixtures.Bytes("srgb.icc");

    /// <summary>
    /// An RGB profile with sRGB's published primaries and white point but a PURE GAMMA transfer
    /// curve. Sharing sRGB's primaries is the point: the matrix between this and the built-in sRGB is
    /// the identity, so a transform between them isolates the transfer curve from the matrix.
    /// </summary>
    public static byte[] SRgbPrimariesWithGamma(double gamma) =>
        gamma switch
        {
            1.8 => IccFixtures.Bytes("gamma-1.8.icc"),
            2.2 => IccFixtures.Bytes("gamma-2.2.icc"),
            2.6 => IccFixtures.Bytes("gamma-2.6.icc"),
            _ => throw new ArgumentOutOfRangeException(
                nameof(gamma),
                gamma,
                "No committed fixture has this gamma; add one through IccFixtureGenerator."
            ),
        };
}
```

- [ ] **Step 6: Run the Color shard and the profile-using Formats classes**

Run: build, then `--filter-namespace Darkfoto.Engine.Tests.Color` (timeout 600 s), then `--filter-class Darkfoto.Engine.Tests.Formats.EmbeddedIccTests --filter-class Darkfoto.Engine.Tests.Formats.DfpProfileRoundTripTests --filter-class Darkfoto.Engine.Tests.Formats.DfpEntryCapTests` (timeout 600 s).
Expected: `failed: 0` in both. If a listed class lives in another namespace, find it with `rg -l "class EmbeddedIccTests" tests` and run it by its full name.

- [ ] **Step 7: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Color tests/Darkfoto.Engine.Tests/Color
git -C C:/Repositories/Personal/darkfoto commit -m "feat(color): read ICC profiles without lcms2"
```

---

### Task 4: Remove LittleCMS

**Files:**
- Delete: `src/Darkfoto.Engine/Color/LibLcms2Native.cs`, `tests/Darkfoto.Engine.Tests/Color/LcmsProfileOracle.cs`, `tests/Darkfoto.Engine.Tests/Color/IccOracleTests.cs`, `tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs`, `native/win-x64/lcms2.dll`
- Modify: `licenses/register.json`, `native/win-x64/README.md`

**Interfaces:**
- Consumes: Task 3's green oracle run.
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

- [ ] **Step 1: Record the oracle's last green run**

Run: `--filter-class Darkfoto.Engine.Tests.Color.IccOracleTests` (timeout 600 s). Expected `total: 25, failed: 0`. Put the `total:` line in the task report; the controller copies it to the ledger.

- [ ] **Step 2: Delete the LittleCMS code and binary**

```bash
cd C:/Repositories/Personal/darkfoto
git rm src/Darkfoto.Engine/Color/LibLcms2Native.cs tests/Darkfoto.Engine.Tests/Color/LcmsProfileOracle.cs tests/Darkfoto.Engine.Tests/Color/IccOracleTests.cs tests/Darkfoto.Engine.Tests/Color/IccFixtureGenerator.cs native/win-x64/lcms2.dll
```

Remove the `lcms2.dll` line from `licenses/register.json`. In `native/win-x64/README.md`, delete the `lcms2.dll` provenance row and the LittleCMS build instructions, and add one line under the provenance table: `lcms2.dll was removed on 2026-10-05: the engine reads ICC profiles itself (imaging spec D-IM5).`

- [ ] **Step 3: Prove nothing still needs it**

Run: `rg -n "LibLcms2Native|cms[A-Z]\w+\(|\"lcms2\"" src tests --type cs` → no output (comments that mention LittleCMS by name may stay; they describe history). Build (timeout 600 s), then `--filter-namespace Darkfoto.Engine.Tests.Color` (timeout 600 s) → `failed: 0`, then `pwsh build/verify-licenses.ps1` → `PASSED`.

- [ ] **Step 4: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add licenses/register.json native/win-x64/README.md
git -C C:/Repositories/Personal/darkfoto commit -m "chore(color): remove lcms2"
```

---

### Task 5: Add IRasterSink and the engine's tile sink

**Files:**
- Create: `src/Darkfoto.Engine/Formats/IRasterSink.cs`, `src/Darkfoto.Engine/Formats/Ingest/TileRasterSink.cs`
- Create: `tests/Darkfoto.Engine.Tests/Formats/MemoryRasterSink.cs`
- Test: `tests/Darkfoto.Engine.Tests/Formats/TileRasterSinkTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: `IRasterSink`, `TileRasterSink`, `MemoryRasterSink` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkfoto.Engine.Tests/Formats/TileRasterSinkTests.cs`. The equivalence test is the byte-identity guarantee of D-IM12: whatever chunks rows arrive in, the tiles equal those today's `SurfaceIngest.WriteBands` loop writes from 256-row bands:

```csharp
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Formats.Ingest;
using Darkfoto.Engine.Primitives;
using Darkfoto.Engine.Tiles;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

public sealed class TileRasterSinkTests
{
    private static TileStore NewStore() => TileStore.CreateForTests(512L * 1024 * 1024);

    public static TheoryData<int, int, string> Shapes() =>
        new()
        {
            { 300, 600, "bgra8" },
            { 600, 300, "bgra16" },
            { 256, 256, "bgra8" },
            { 1, 513, "bgra16" },
        };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnyRowChunking_WritesTheTilesTheBandLoopWrites(int width, int height, string depth)
    {
        var format = depth == "bgra8" ? TileFormat.Bgra8 : TileFormat.Bgra16;
        int stride = width * format.BytesPerPixel;
        var pixels = new byte[stride * height];
        new Random(width * 31 + height).NextBytes(pixels);
        var store = NewStore();

        var expected = BandLoop(store, new SizeI(width, height), format, pixels, stride, out var expectedDelta);
        using var sink = new TileRasterSink(store);
        sink.Begin(new SizeI(width, height), format);
        int[] chunks = [1, 7, 256, 3, 100];
        for (int y = 0, c = 0; y < height; c++)
        {
            int rows = Math.Min(chunks[c % chunks.Length], height - y);
            sink.WriteRows(y, rows, pixels.AsSpan(y * stride, rows * stride), stride);
            y += rows;
        }
        var actual = sink.Complete(out var actualDelta);

        try
        {
            Assert.Equal(format, actual.Format);
            Assert.Equal(expected.Size, actual.Surface.Size);
            for (int ty = 0; ty * 256 < height; ty++)
            for (int tx = 0; tx * 256 < width; tx++)
            {
                using var a = expected.ReadTile(new TileIndex(tx, ty));
                using var b = actual.Surface.ReadTile(new TileIndex(tx, ty));
                Assert.True(a.Pixels.SequenceEqual(b.Pixels), $"tile ({tx},{ty}) differs");
            }
        }
        finally
        {
            expectedDelta.ReleaseAfters();
            actualDelta.ReleaseAfters();
        }
    }

    [Fact]
    public void AWiderStride_IsRepackedToTheImageWidth()
    {
        var store = NewStore();
        var size = new SizeI(3, 2);
        byte[] padded = new byte[2 * 20];
        for (int i = 0; i < 12; i++)
        {
            padded[i] = (byte)(i + 1);
            padded[20 + i] = (byte)(i + 101);
        }
        using var sink = new TileRasterSink(store);
        sink.Begin(size, TileFormat.Bgra8);
        sink.WriteRows(0, 2, padded, 20);
        var image = sink.Complete(out var delta);
        try
        {
            using var lease = image.Surface.ReadTile(new TileIndex(0, 0));
            Assert.Equal(padded[..12], lease.Pixels[..12].ToArray());
            Assert.Equal(padded[20..32], lease.Pixels[(256 * 4)..((256 * 4) + 12)].ToArray());
        }
        finally
        {
            delta.ReleaseAfters();
        }
    }

    [Fact]
    public void RowsOutOfOrder_AreRefused()
    {
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(new SizeI(4, 4), TileFormat.Bgra8);
        Assert.Throws<InvalidOperationException>(() => sink.WriteRows(1, 1, new byte[16], 16));
    }

    [Fact]
    public void CompletingEarly_IsRefused()
    {
        using var sink = new TileRasterSink(NewStore());
        sink.Begin(new SizeI(4, 4), TileFormat.Bgra8);
        sink.WriteRows(0, 2, new byte[32], 16);
        Assert.Throws<InvalidOperationException>(() => sink.Complete(out _));
    }

    [Fact]
    public void AnUnsupportedFormat_IsRefused()
    {
        using var sink = new TileRasterSink(NewStore());
        Assert.Throws<ArgumentException>(() =>
            sink.Begin(new SizeI(4, 4), TileFormat.Alpha8)
        );
    }

    [Fact]
    public void AnOversizedImage_IsRefusedBeforeAnythingIsAllocated()
    {
        using var sink = new TileRasterSink(NewStore());
        Assert.ThrowsAny<FileFormatException>(() => sink.Begin(new SizeI(400_000, 400_000), TileFormat.Bgra8));
    }

    [Fact]
    public void DisposingWithoutCompleting_ReturnsThePoolToBaseline()
    {
        var store = NewStore();
        long before = store.Pool.ResidentBytes;
        using (var sink = new TileRasterSink(store))
        {
            sink.Begin(new SizeI(600, 300), TileFormat.Bgra8);
            sink.WriteRows(0, 300, new byte[600 * 4 * 300], 600 * 4);
        }
        Assert.Equal(before, store.Pool.ResidentBytes);
    }

    private static TileSurface BandLoop(
        TileStore store,
        SizeI size,
        TileFormat format,
        byte[] pixels,
        int stride,
        out TileDeltaSet delta
    )
    {
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        for (int y = 0; y < size.Height; y += 256)
        {
            int rows = Math.Min(256, size.Height - y);
            SurfaceIngest.WriteBands(writer, pixels.AsSpan(y * stride, rows * stride), y, rows, stride, format);
        }
        return writer.Complete(out delta);
    }
}
```

`TileFormat.Alpha8` is the engine's single-channel format (`src/Darkfoto.Engine/Primitives/TileFormat.cs`). If `DocumentLimits.CheckDimensions` throws a type outside `FileFormatException`, assert that type.

- [ ] **Step 2: Run the tests to verify they fail**

Run: build. Expected: build error, `TileRasterSink` does not exist.

- [ ] **Step 3: Write the interface, the tile sink and the memory sink**

`src/Darkfoto.Engine/Formats/IRasterSink.cs`:

```csharp
using Darkfoto.Engine.Primitives;

namespace Darkfoto.Engine.Formats;

/// <summary>
/// Where a decoder writes pixels (D-IM12). A decoder never sees the engine's tile store: it calls
/// <see cref="Begin"/> once, then hands rows over top-down from row 0 with no gaps, as straight-alpha
/// BGRA in the format it declared.
/// </summary>
public interface IRasterSink
{
    /// <summary>Declares the image. <paramref name="format"/> is <c>Bgra8</c> or <c>Bgra16</c>.</summary>
    void Begin(SizeI size, TileFormat format);

    /// <summary>Writes rows [y, y + rowCount). Each row starts at a multiple of
    /// <paramref name="stride"/>, which is at least the image width times the bytes per pixel.</summary>
    void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride);
}
```

`src/Darkfoto.Engine/Formats/Ingest/TileRasterSink.cs`:

```csharp
using System.Buffers;
using Darkfoto.Engine.Documents;
using Darkfoto.Engine.Formats.Wic;
using Darkfoto.Engine.Primitives;
using Darkfoto.Engine.Tiles;

namespace Darkfoto.Engine.Formats.Ingest;

/// <summary>
/// The engine's <see cref="IRasterSink"/>: it gathers rows into 256-row bands and writes each band
/// through <see cref="SurfaceIngest.WriteBands"/>, exactly the calls every decoder made before the
/// seam, so a decoded surface is byte-identical to what it was.
/// </summary>
internal sealed class TileRasterSink(TileStore store) : IRasterSink, IDisposable
{
    private const int BandRows = TileFormat.TileSize;

    private SurfaceWriter? _writer;
    private byte[]? _band;
    private TileFormat _format;
    private SizeI _size;
    private int _stride;
    private int _bandY;
    private int _bandFill;
    private int _nextRow;

    public void Begin(SizeI size, TileFormat format)
    {
        if (_writer is not null)
            throw new InvalidOperationException("Begin was already called on this sink.");
        if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
            throw new ArgumentException($"A decoder must write Bgra8 or Bgra16, not {format}.", nameof(format));
        DocumentLimits.CheckDimensions(size.Width, size.Height);

        _size = size;
        _format = format;
        _stride = size.Width * format.BytesPerPixel;
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        _writer = new SurfaceWriter(surface, store);
        _band = ArrayPool<byte>.Shared.Rent(_stride * BandRows);
    }

    public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)
    {
        if (_writer is null || _band is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
        if (y != _nextRow)
            throw new InvalidOperationException($"Rows must arrive top-down: expected row {_nextRow}, got {y}.");
        if (rowCount < 0 || y + rowCount > _size.Height)
            throw new ArgumentOutOfRangeException(nameof(rowCount));
        if (stride < _stride)
            throw new ArgumentOutOfRangeException(nameof(stride));

        for (int row = 0; row < rowCount; row++)
        {
            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
            _bandFill++;
            _nextRow++;
            if (_bandFill == BandRows)
                Flush();
        }
    }

    internal DecodedImage Complete(out TileDeltaSet delta)
    {
        if (_writer is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
        if (_nextRow != _size.Height)
            throw new InvalidOperationException($"Only {_nextRow} of {_size.Height} rows were written.");
        Flush();
        return new DecodedImage(_writer.Complete(out delta), _format, ExifOrientation: 1);
    }

    private void Flush()
    {
        if (_bandFill == 0)
            return;
        SurfaceIngest.WriteBands(_writer!, _band.AsSpan(0, _bandFill * _stride), _bandY, _bandFill, _stride, _format);
        _bandY += _bandFill;
        _bandFill = 0;
    }

    // After Complete the writer's Dispose is a no-op; before it, it releases the unpublished tiles.
    public void Dispose()
    {
        _writer?.Dispose();
        if (_band is not null)
        {
            ArrayPool<byte>.Shared.Return(_band);
            _band = null;
        }
    }
}
```

`tests/Darkfoto.Engine.Tests/Formats/MemoryRasterSink.cs`:

```csharp
using System.Runtime.InteropServices;
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Primitives;

namespace Darkfoto.Engine.Tests.Formats;

/// <summary>A sink that keeps the decoded image as one flat buffer, for decoder tests.</summary>
internal sealed class MemoryRasterSink : IRasterSink
{
    private int _stride;

    public SizeI Size { get; private set; }
    public TileFormat Format { get; private set; }
    public byte[] Pixels { get; private set; } = [];
    public int RowsWritten { get; private set; }

    public void Begin(SizeI size, TileFormat format)
    {
        Size = size;
        Format = format;
        _stride = size.Width * format.BytesPerPixel;
        Pixels = new byte[(long)_stride * size.Height];
    }

    public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)
    {
        if (y != RowsWritten)
            throw new InvalidOperationException($"expected row {RowsWritten}, got {y}");
        for (int row = 0; row < rowCount; row++)
            pixels.Slice(row * stride, _stride).CopyTo(Pixels.AsSpan((y + row) * _stride, _stride));
        RowsWritten += rowCount;
    }

    public ushort[] Pixel16At(int x, int y) =>
        MemoryMarshal.Cast<byte, ushort>(Pixels.AsSpan((y * _stride) + (x * 8), 8)).ToArray();

    public byte[] Pixel8At(int x, int y) => Pixels.AsSpan((y * _stride) + (x * 4), 4).ToArray();
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.TileRasterSinkTests` (timeout 300 s). Expected: `failed: 0`.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Formats/IRasterSink.cs src/Darkfoto.Engine/Formats/Ingest/TileRasterSink.cs tests/Darkfoto.Engine.Tests/Formats/MemoryRasterSink.cs tests/Darkfoto.Engine.Tests/Formats/TileRasterSinkTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "feat(formats): add a row sink for decoders"
```

---

### Task 6: Decode raw through the sink

**Files:**
- Modify: `src/Darkfoto.Engine/Formats/Raw/RawDecoder.cs`
- Modify: `src/Darkfoto.Engine/Formats/DocumentManager.Open.cs:140-200` (`OpenRawAsync`)
- Modify: `tests/Darkfoto.Engine.Tests/Formats/RawDecodeTests.cs`

**Interfaces:**
- Consumes: `IRasterSink`, `TileRasterSink`, `MemoryRasterSink` (Contracts).
- Produces: the sink-based `RawDecoder` (Contracts).

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Point RawDecodeTests at the sink API (the failing test)**

In `tests/Darkfoto.Engine.Tests/Formats/RawDecodeTests.cs`:
- Every `RawDecoder.DecodeToSurface(bytes, store, out var d, Ct)` becomes `var sink = new MemoryRasterSink(); RawDecoder.DecodeToSurface(bytes, sink, Ct);`; every `RawDecoder.DecodeWithCurve(bytes, store, out var d, …rest)` becomes `RawDecoder.DecodeWithCurve(bytes, sink, …rest)`; every `RawDecoder.DecodeCameraSpace(bytes, store, out var d, Ct)` becomes `var camera = RawDecoder.DecodeCameraSpace(bytes, sink, Ct);`.
- `Pixel16At(surface, x, y)` becomes `sink.Pixel16At(x, y)`; `image.Surface.Size` becomes `sink.Size`; `cameraSpace.Image.…` becomes the sink, and `cameraSpace.Color` becomes `camera`.
- Remove each `delta.ReleaseAfters()`, `NewStore()` and the `Pixel16At(TileSurface …)` helper once unused.
- `GarbageBytes_AreRefusedAsATypedRawFailure` becomes (the store assertion moves to the pool fact below, since a memory sink holds no tiles):

```csharp
    [Fact]
    public void GarbageBytes_AreRefusedAsATypedRawFailure()
    {
        // NFR-10: a hostile or truncated file must come back as a typed engine error, never a native
        // crash and never a raw LibRaw code. The message carries LibRaw's own wording.
        byte[] garbage = new byte[4096];
        Array.Fill(garbage, (byte)0x7F);
        var sink = new MemoryRasterSink();

        var ex = Assert.Throws<RawDecodeException>(() => RawDecoder.DecodeToSurface(garbage, sink, Ct));

        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        Assert.Equal(0, sink.RowsWritten);
    }
```

- `ReleasingTheDecode_ReturnsThePoolToBaseline` keeps its store and asserts through the engine's sink instead:

```csharp
    [Fact]
    public void ReleasingTheDecode_ReturnsThePoolToBaseline()
    {
        var store = TileStore.CreateForTests(2048L * 1024 * 1024);
        long baseline = store.Pool.ResidentBytes;
        using (var sink = new TileRasterSink(store))
        {
            RawDecoder.DecodeToSurface(CorpusRaw(), sink, Ct);
            _ = sink.Complete(out var delta);
            Assert.True(store.Pool.ResidentBytes > baseline);
            // No revision adopted the surface, so ReleaseAfters frees the freshly written tiles outright.
            delta.ReleaseAfters();
        }
        Assert.Equal(baseline, store.Pool.ResidentBytes);
    }
```

Add `using Darkfoto.Engine.Formats.Ingest;`. Keep every other assertion as it is.

- [ ] **Step 2: Run to verify it fails**

Run: build. Expected: build errors at the changed call sites (the sink overloads do not exist).

- [ ] **Step 3: Move RawDecoder onto the sink**

In `src/Darkfoto.Engine/Formats/Raw/RawDecoder.cs`:
- Delete the `DecodedRaw` record (line 14).
- `DecodeToSurface` becomes `internal static void DecodeToSurface(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct = default) => DecodeWithCurve(bytes, sink, LinearPower, LinearToe, LibRawNative.OutputColorSrgb, unityWhiteBalance: false, ct);`.
- `DecodeWithCurve` takes `IRasterSink sink` in place of `TileStore store, out TileDeltaSet delta`, returns `void`, and ends with `Ingest(image + headerBytes, size, sink, ct);` in place of `return Ingest(…, store, out delta, ct);`. Keep `DocumentLimits.CheckDimensions` where it is.
- `DecodeCameraSpace` becomes `internal static RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct = default)`: it notes the counter, reads the colour, calls `DecodeWithCurve(bytes, sink, LinearPower, LinearToe, LibRawNative.OutputColorCamera, unityWhiteBalance: true, ct)` and returns the colour.
- `Ingest` becomes:

```csharp
    // LibRaw hands back interleaved RGB16 in host order; a tile is BGRA16. The alpha channel is filled
    // opaque because a raw capture has no transparency — leaving it would render the whole frame void.
    private static unsafe void Ingest(nint pixels, SizeI size, IRasterSink sink, CancellationToken ct)
    {
        var format = TileFormat.Bgra16;
        sink.Begin(size, format);
        int stride = size.Width * format.BytesPerPixel;
        const int bandRows = TileFormat.TileSize;
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * bandRows);
        try
        {
            var source = new ReadOnlySpan<ushort>((void*)pixels, size.Width * size.Height * 3);
            for (int y = 0; y < size.Height; y += bandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(bandRows, size.Height - y);
                var destination = MemoryMarshal.Cast<byte, ushort>(band.AsSpan(0, rows * stride));
                for (int row = 0; row < rows; row++)
                {
                    int sourceRow = (y + row) * size.Width * 3;
                    int destinationRow = row * size.Width * 4;
                    for (int x = 0; x < size.Width; x++)
                    {
                        int s = sourceRow + (x * 3);
                        int d = destinationRow + (x * 4);
                        destination[d] = source[s + 2]; // B
                        destination[d + 1] = source[s + 1]; // G
                        destination[d + 2] = source[s]; // R
                        destination[d + 3] = ushort.MaxValue; // opaque
                    }
                }
                sink.WriteRows(y, rows, band.AsSpan(0, rows * stride), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }
```

Remove `using` lines for `Darkfoto.Engine.Formats.Ingest`, `Darkfoto.Engine.Formats.Wic` and `Darkfoto.Engine.Tiles` if nothing else in the file needs them; add `using Darkfoto.Engine.Formats;` if `IRasterSink` is not already in scope (the file is in `Darkfoto.Engine.Formats.Raw`, so it is).

- [ ] **Step 4: Move OpenRawAsync onto the engine's sink**

In `DocumentManager.Open.cs`, replace:

```csharp
            var decoded = Formats.Raw.RawDecoder.DecodeCameraSpace(
                bytes,
                _runtime.Store,
                out var delta,
                ct
            );
```

with:

```csharp
            Formats.Raw.RawCameraColor color;
            Formats.Wic.DecodedImage image;
            TileDeltaSet delta;
            using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
            {
                color = Formats.Raw.RawDecoder.DecodeCameraSpace(bytes, sink, ct);
                image = sink.Complete(out delta);
            }
```

and in the rest of `OpenRawAsync` replace `decoded.Image` with `image` and `decoded.Color` with `color`. Nothing else in the method changes.

- [ ] **Step 5: Run the raw tests and the open funnel**

Run: build (timeout 600 s), then `--filter-class Darkfoto.Engine.Tests.Formats.RawDecodeTests --filter-class Darkfoto.Engine.Tests.Formats.RawOpenTests --filter-class Darkfoto.Engine.Tests.Formats.RawReopenTests --filter-class Darkfoto.Engine.Tests.Formats.RawCameraColorTests` (timeout 900 s), then `--filter-class Darkfoto.Engine.Tests.Formats.DfpDevelopRoundTripTests` (timeout 900 s).
Expected: `failed: 0` in both runs.

- [ ] **Step 6: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Formats/Raw/RawDecoder.cs src/Darkfoto.Engine/Formats/DocumentManager.Open.cs tests/Darkfoto.Engine.Tests/Formats/RawDecodeTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "refactor(raw): decode raw through the row sink"
```

---

### Task 7: Decode WebP through the sink

**Files:**
- Modify: `src/Darkfoto.Engine/Formats/WebP/WebPCodec.cs:63-119`
- Modify: `src/Darkfoto.Engine/Formats/DocumentManager.Open.cs:247-260`
- Test: `tests/Darkfoto.Engine.Tests/Formats/WebPCodecTests.cs`

**Interfaces:**
- Consumes: `IRasterSink`, `TileRasterSink`, `MemoryRasterSink` (Contracts).
- Produces: `WebPCodec.DecodeToSink` (Contracts).

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Append to `WebPCodecTests` (`tests/Darkfoto.Engine.Tests/Formats/WebPCodecTests.cs`):

```csharp
    [Fact]
    public async Task DecodeToSink_WritesThePixelsTheBgraDecodeReturns()
    {
        var ct = TestContext.Current.CancellationToken;
        var size = new SizeI(37, 300);
        byte[] source = SyntheticImage.Gradient(size.Width, size.Height);
        using var ms = new MemoryStream();
        await WebPCodec.EncodeBgraAsync(source, size, new WebPOptions(true, 100), ms, ct);
        byte[] encoded = ms.ToArray();

        var sink = new MemoryRasterSink();
        WebPCodec.DecodeToSink(encoded, sink);
        WebPImage reference = await WebPCodec.DecodeToBgraAsync(new MemoryStream(encoded), ct);

        Assert.Equal(size, sink.Size);
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        Assert.Equal(reference.Bgra, sink.Pixels);
    }
```

Add any missing `using` (`Darkfoto.Engine.Primitives`, `Darkfoto.Engine.Formats.Export`).

- [ ] **Step 2: Run to verify it fails**

Run: build. Expected: build error, `WebPCodec.DecodeToSink` does not exist.

- [ ] **Step 3: Replace DecodeToSurface with DecodeToSink**

In `WebPCodec.cs`, replace the whole `DecodeToSurface` method (its doc comment included) with:

```csharp
    /// <summary>Decodes into a row sink. libwebp decodes 8-bit BGRA only; there is no deep-colour
    /// WebP path.</summary>
    internal static void DecodeToSink(ReadOnlySpan<byte> data, IRasterSink sink)
    {
        if (LibWebPNative.WebPGetInfo(data, (nuint)data.Length, out int width, out int height) == 0)
        {
            throw new MalformedFileException("Not a valid WebP stream.");
        }

        DocumentLimits.CheckDimensions(width, height);

        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        if (
            LibWebPNative.WebPDecodeBGRAInto(
                data,
                (nuint)data.Length,
                pixels,
                (nuint)pixels.Length,
                stride
            ) == 0
        )
        {
            throw new MalformedFileException("libwebp could not decode the stream.");
        }

        sink.Begin(new SizeI(width, height), TileFormat.Bgra8);
        sink.WriteRows(0, height, pixels, stride);
    }
```

Remove `using` lines the file no longer needs (`Formats.Ingest`, `Formats.Wic`, `Tiles`).

- [ ] **Step 4: Move the open path onto the engine's sink**

In `DocumentManager.Open.cs`, replace the WebP branch's call:

```csharp
                var webp = Formats.WebP.WebPCodec.DecodeToSurface(
                    bytes,
                    _runtime.Store,
                    out var webpDelta
                );
```

with:

```csharp
                Formats.Wic.DecodedImage webp;
                TileDeltaSet webpDelta;
                using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
                {
                    Formats.WebP.WebPCodec.DecodeToSink(bytes, sink);
                    webp = sink.Complete(out webpDelta);
                }
```

- [ ] **Step 5: Run the WebP tests and the open and place funnels**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.WebPCodecTests --filter-class Darkfoto.Engine.Tests.Formats.WebPOpenTests --filter-class Darkfoto.Engine.Tests.Formats.PlacedSourceLoaderTests --filter-class Darkfoto.Engine.Tests.Formats.DocumentMetadataTests` (timeout 600 s). Expected: `failed: 0`.

- [ ] **Step 6: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Formats/WebP/WebPCodec.cs src/Darkfoto.Engine/Formats/DocumentManager.Open.cs tests/Darkfoto.Engine.Tests/Formats/WebPCodecTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "refactor(webp): decode WebP through the row sink"
```

---

### Task 8: Add IRawDecoder and the LibRaw adapter

**Files:**
- Create: `src/Darkfoto.Engine/Formats/Raw/IRawDecoder.cs`, `src/Darkfoto.Engine/Formats/Raw/LibRawDecoder.cs`
- Test: `tests/Darkfoto.Engine.Tests/Formats/LibRawDecoderTests.cs`

**Interfaces:**
- Consumes: the sink-based `RawDecoder` (Contracts).
- Produces: `IRawDecoder`, `LibRawDecoder` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

`tests/Darkfoto.Engine.Tests/Formats/LibRawDecoderTests.cs`:

```csharp
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Formats.Raw;
using Darkfoto.Engine.Primitives;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

public sealed class LibRawDecoderTests
{
    [Fact]
    public void TheAdapter_ReturnsWhatTheDecoderReturns()
    {
        IRawDecoder decoder = new LibRawDecoder();
        byte[] bytes = RawTestCorpus.SonyArw();

        var sink = new MemoryRasterSink();
        var camera = decoder.DecodeCameraSpace(bytes, sink, TestContext.Current.CancellationToken);
        var direct = RawDecoder.ReadCameraColor(bytes);

        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(sink.Size.Height, sink.RowsWritten);
        Assert.Equal(direct.CamMul, camera.CamMul);
        Assert.Equal(direct.RgbCam, decoder.ReadCameraColor(bytes).RgbCam);
    }

    [Fact]
    public void Garbage_IsARawDecodeFailure() =>
        Assert.Throws<RawDecodeException>(() =>
            new LibRawDecoder().ReadCameraColor([.. Enumerable.Repeat((byte)0x7F, 4096)])
        );
}
```

- [ ] **Step 2: Run to verify it fails**

Run: build. Expected: build error, `IRawDecoder` does not exist.

- [ ] **Step 3: Write the interface and the adapter**

`src/Darkfoto.Engine/Formats/Raw/IRawDecoder.cs`:

```csharp
namespace Darkfoto.Engine.Formats.Raw;

/// <summary>
/// A camera raw decoder (D-IM12). The engine has none of its own: the host supplies one through
/// <c>EngineOptions.RawDecoder</c>. Both members throw <see cref="RawDecodeException"/> for a file
/// they cannot read.
/// </summary>
public interface IRawDecoder
{
    /// <summary>The camera's colour facts, without decoding pixels.</summary>
    RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file);

    /// <summary>Writes LINEAR CAMERA-SPACE BGRA16 pixels, matrix and white balance unapplied, into
    /// <paramref name="sink"/>, and returns the camera's colour facts.</summary>
    RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct);
}
```

`src/Darkfoto.Engine/Formats/Raw/LibRawDecoder.cs`:

```csharp
namespace Darkfoto.Engine.Formats.Raw;

/// <summary>The LibRaw-backed <see cref="IRawDecoder"/>.</summary>
public sealed class LibRawDecoder : IRawDecoder
{
    public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file) => RawDecoder.ReadCameraColor(file);

    public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
        RawDecoder.DecodeCameraSpace(file, sink, ct);
}
```

- [ ] **Step 4: Run to verify it passes**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.LibRawDecoderTests` (timeout 300 s). Expected: `failed: 0`.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Formats/Raw/IRawDecoder.cs src/Darkfoto.Engine/Formats/Raw/LibRawDecoder.cs tests/Darkfoto.Engine.Tests/Formats/LibRawDecoderTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "feat(raw): add the raw decoder seam"
```

---

### Task 9: Route raw decoding through EngineOptions

**Files:**
- Modify: `src/Darkfoto.Engine/EngineOptions.cs`, `src/Darkfoto.Engine/EngineRuntime.cs`
- Modify: `src/Darkfoto.Engine/Formats/DocumentManager.Open.cs` (`OpenRawAsync`)
- Modify: `src/Darkfoto.Engine/Formats/Dfp/IDocumentSerializer.cs`, `src/Darkfoto.Engine/Formats/Dfp/DfpDocumentSerializer.cs`, `src/Darkfoto.Engine/Formats/Dfp/DfpReader.cs`, `src/Darkfoto.Engine/Recovery/RecoveryStore.cs`
- Test: `tests/Darkfoto.Engine.Tests/Formats/RawDecoderSeamTests.cs`

**Interfaces:**
- Consumes: `IRawDecoder`, `LibRawDecoder` (Contracts).
- Produces: `EngineOptions.RawDecoder`, `EngineRuntime.RawDecoder`, the `rawDecoder` parameter of `FromManifest` (Contracts).

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

`tests/Darkfoto.Engine.Tests/Formats/RawDecoderSeamTests.cs`:

```csharp
using Darkfoto.Engine;
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Formats.Raw;
using Darkfoto.Engine.Primitives;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

public sealed class RawDecoderSeamTests
{
    private sealed class CountingDecoder : IRawDecoder
    {
        internal int Decodes;

        public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file) => new LibRawDecoder().ReadCameraColor(file);

        public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
        {
            Interlocked.Increment(ref Decodes);
            return new LibRawDecoder().DecodeCameraSpace(file, sink, ct);
        }
    }

    [Fact]
    public async Task OpenRawAsync_UsesTheDecoderTheOptionsSupply()
    {
        var decoder = new CountingDecoder();
        await using var engine = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off, RawDecoder = decoder }
        );

        var opened = await engine.Documents.OpenRawAsync(
            RawTestCorpus.SonyArwPath(),
            ct: TestContext.Current.CancellationToken
        );

        Assert.Same(decoder, engine.RawDecoder);
        Assert.Equal(1, decoder.Decodes);
        await engine.Documents.CloseAsync(opened.Document.Id);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: build. Expected: build error, `EngineOptions.RawDecoder` does not exist.

- [ ] **Step 3: Add the option and the runtime property**

`EngineOptions.cs`: add `public Formats.Raw.IRawDecoder? RawDecoder { get; init; }` after `Recovery`.

`EngineRuntime.cs`: add the property after `CameraProfiles`:

```csharp
    /// <summary>The camera raw decoder the host supplied (D-IM12), or null when it supplied none.</summary>
    public Formats.Raw.IRawDecoder? RawDecoder { get; }
```

and as the constructor's first statement, before `SessionId` is set:

```csharp
        // Until the native adapters leave the engine, a host that names none still gets LibRaw.
        RawDecoder = options.RawDecoder ?? new Formats.Raw.LibRawDecoder();
```

- [ ] **Step 4: Decode through the runtime's decoder**

In `OpenRawAsync`, replace `color = Formats.Raw.RawDecoder.DecodeCameraSpace(bytes, sink, ct);` with:

```csharp
                var decoder =
                    _runtime.RawDecoder
                    ?? throw new CodecUnavailableException(
                        "No camera raw decoder is available in this build."
                    );
                color = decoder.DecodeCameraSpace(bytes, sink, ct);
```

- [ ] **Step 5: Thread the decoder into the .dfp read**

- `IDocumentSerializer.FromManifest` and `DfpDocumentSerializer.FromManifest`: add a trailing parameter `Formats.Raw.IRawDecoder? rawDecoder = null` (in `IDocumentSerializer.cs` write `Raw.IRawDecoder? rawDecoder = null`, matching its `Dcp.` style).
- `DfpDocumentSerializer`: pass `rawDecoder` from `FromManifest` to `ReadDevelop` (add `Formats.Raw.IRawDecoder? rawDecoder,` after its `cameraProfiles` parameter, and at the call site at line ~804 after `cameraProfiles,`), and from `ReadDevelop` to `ReadRawCameraFromRawFile(dto.Source.Path, dto.Source.Sha256, rawDecoder)`.
- `ReadRawCameraFromRawFile(string? path, string? sha256, Formats.Raw.IRawDecoder? rawDecoder)`: its first guard becomes `if (rawDecoder is null || string.IsNullOrEmpty(path) || DfpReader.CheckRawSource(path, sha256) is not DfpReader.DevelopSourceState.Ok) return null;`, and `RawDecoder.ReadCameraColor(bytes)` becomes `rawDecoder.ReadCameraColor(bytes)`.
- `DfpReader.Rebuild`: add `Raw.IRawDecoder? rawDecoder,` after `cameraProfiles,`; pass it to `FromManifest` after `cameraProfiles`; at the call site at line ~83 pass `runtime.RawDecoder` after `runtime.CameraProfiles,`.
- `RecoveryStore.Rebuild`: add `Formats.Raw.IRawDecoder? rawDecoder` as its last parameter and call `FromManifest(manifest, resolver, warn, out _, rawDecoder: rawDecoder)`; at its call site in `Load(EngineRuntime runtime, …)` (line ~193) pass `runtime.RawDecoder`.

- [ ] **Step 6: Run the seam test, the raw tests and the recovery shard**

Run: build (timeout 600 s), then `--filter-class Darkfoto.Engine.Tests.Formats.RawDecoderSeamTests --filter-class Darkfoto.Engine.Tests.Formats.RawOpenTests --filter-class Darkfoto.Engine.Tests.Formats.RawReopenTests --filter-class Darkfoto.Engine.Tests.Formats.DfpDevelopRoundTripTests` (timeout 900 s), then `--filter-namespace Darkfoto.Engine.Tests.Recovery` (timeout 900 s).
Expected: `failed: 0` in both.

- [ ] **Step 7: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/EngineOptions.cs src/Darkfoto.Engine/EngineRuntime.cs src/Darkfoto.Engine/Formats src/Darkfoto.Engine/Recovery/RecoveryStore.cs tests/Darkfoto.Engine.Tests/Formats/RawDecoderSeamTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "feat(raw): take the raw decoder from options"
```

---

### Task 10: Add the raw camera fixture and FixtureRawDecoder

**Files:**
- Create: `tests/Darkfoto.Engine.Tests/Formats/RawCameraFixture.cs`, `tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoder.cs`
- Create: `tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoderTests.cs`
- Create: `assets/verification/raw-fixtures/sony-ilce6400.camera.txt` (generated)

**Interfaces:**
- Consumes: `IRawDecoder`, `IRasterSink` (Contracts).
- Produces: `RawCameraFixture`, `FixtureRawDecoder`, the camera fixture (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the fixture reader and writer**

`tests/Darkfoto.Engine.Tests/Formats/RawCameraFixture.cs`:

```csharp
using System.Globalization;
using System.IO;
using Darkfoto.Engine.Formats.Raw;

namespace Darkfoto.Engine.Tests.Formats;

/// <summary>
/// The Sony ILCE-6400 corpus frame's camera colour as LibRaw 0.21.2 read it (D-IM13), stored as exact
/// float bit patterns so a test compares the same numbers LibRaw produced.
/// </summary>
internal static class RawCameraFixture
{
    internal static string FixturePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "assets", "verification", "raw-fixtures", "sony-ilce6400.camera.txt");
    }

    internal static void Write(string path, RawCameraColor color)
    {
        static string Bits(float[] values) =>
            string.Join(' ', values.Select(v => BitConverter.SingleToInt32Bits(v).ToString("X8", CultureInfo.InvariantCulture)));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(
            path,
            [
                "# LibRaw 0.21.2 ReadCameraColor of assets/verification/corpus/raw/sony-ilce6400.arw; floats as IEEE bits",
                $"make={color.Make}",
                $"model={color.Model}",
                $"camMul={Bits(color.CamMul)}",
                $"preMul={Bits(color.PreMul)}",
                $"rgbCam={Bits(color.RgbCam)}",
            ]
        );
    }

    internal static RawCameraColor Read(string path)
    {
        var fields = File.ReadAllLines(path)
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('=', 2))
            .ToDictionary(p => p[0], p => p[1]);
        static float[] Floats(string text) =>
            [.. text.Split(' ').Select(h => BitConverter.Int32BitsToSingle(int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture)))];
        return new RawCameraColor(
            Floats(fields["camMul"]),
            Floats(fields["preMul"]),
            Floats(fields["rgbCam"]),
            fields["make"],
            fields["model"]
        );
    }
}
```

- [ ] **Step 2: Write the fixture decoder**

`tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoder.cs`:

```csharp
using System.Runtime.InteropServices;
using System.Text;
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Formats.Raw;
using Darkfoto.Engine.Primitives;

namespace Darkfoto.Engine.Tests.Formats;

/// <summary>
/// A raw decoder for tests of the engine around a raw file, not of LibRaw (D-IM13). It accepts only a
/// stand-in that starts with <see cref="Magic"/>, answers with the Sony corpus frame's real camera
/// colour, and writes a deterministic synthetic camera-space image.
/// </summary>
internal sealed class FixtureRawDecoder : IRawDecoder
{
    internal static ReadOnlySpan<byte> Magic => "DFRAWFIX"u8;

    internal static readonly SizeI PixelSize = new(600, 400);

    private static readonly RawCameraColor Fixture = RawCameraFixture.Read(RawCameraFixture.FixturePath());

    internal int CameraColorReads;
    internal int CameraSpaceDecodes;

    /// <summary>A copy each time: the record's arrays are compared by reference.</summary>
    internal static RawCameraColor Camera =>
        new(
            (float[])Fixture.CamMul.Clone(),
            (float[])Fixture.PreMul.Clone(),
            (float[])Fixture.RgbCam.Clone(),
            Fixture.Make,
            Fixture.Model
        );

    internal static byte[] StandIn(string tag) => [.. Magic, .. Encoding.ASCII.GetBytes(tag)];

    public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file)
    {
        Require(file);
        Interlocked.Increment(ref CameraColorReads);
        return Camera;
    }

    public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        Require(file);
        Interlocked.Increment(ref CameraSpaceDecodes);
        sink.Begin(PixelSize, TileFormat.Bgra16);
        int stride = PixelSize.Width * 8;
        var row = new byte[stride];
        var px = MemoryMarshal.Cast<byte, ushort>(row);
        for (int y = 0; y < PixelSize.Height; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < PixelSize.Width; x++)
            {
                px[(x * 4) + 0] = (ushort)(x * 97);
                px[(x * 4) + 1] = (ushort)(y * 151);
                px[(x * 4) + 2] = (ushort)((x + y) * 53);
                px[(x * 4) + 3] = ushort.MaxValue;
            }
            sink.WriteRows(y, 1, row, stride);
        }
        return Camera;
    }

    private static void Require(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith(Magic))
            throw new RawDecodeException("LibRaw could not open the file (not a fixture stand-in).");
    }
}
```

- [ ] **Step 3: Write the tests, the gated generator among them**

`tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoderTests.cs`:

```csharp
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Formats.Raw;
using Darkfoto.Engine.Primitives;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

public sealed class FixtureRawDecoderTests
{
    // Runs only with DARKFOTO_WRITE_RAW_FIXTURE=1, while LibRaw is still in reach.
    [Fact]
    public void WriteTheCameraFixture()
    {
        if (Environment.GetEnvironmentVariable("DARKFOTO_WRITE_RAW_FIXTURE") != "1")
            return;
        RawCameraFixture.Write(RawCameraFixture.FixturePath(), RawDecoder.ReadCameraColor(RawTestCorpus.SonyArw()));
    }

    [Fact]
    public void TheCommittedFixture_IsWhatLibRawReads()
    {
        var libRaw = RawDecoder.ReadCameraColor(RawTestCorpus.SonyArw());
        var fixture = FixtureRawDecoder.Camera;

        Assert.Equal(libRaw.CamMul, fixture.CamMul);
        Assert.Equal(libRaw.PreMul, fixture.PreMul);
        Assert.Equal(libRaw.RgbCam, fixture.RgbCam);
        Assert.Equal(libRaw.Make, fixture.Make);
        Assert.Equal(libRaw.Model, fixture.Model);
    }

    [Fact]
    public void AStandIn_DecodesToTheSyntheticImageAndTheFixtureCamera()
    {
        var decoder = new FixtureRawDecoder();
        var sink = new MemoryRasterSink();

        var camera = decoder.DecodeCameraSpace(FixtureRawDecoder.StandIn("x"), sink, TestContext.Current.CancellationToken);

        Assert.Equal(FixtureRawDecoder.PixelSize, sink.Size);
        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(ushort.MaxValue, sink.Pixel16At(599, 399)[3]);
        Assert.Equal("ILCE-6400", camera.Model);
        Assert.Equal(1, decoder.CameraSpaceDecodes);
    }

    [Fact]
    public void AnythingElse_IsARawDecodeFailure() =>
        Assert.Throws<RawDecodeException>(() => new FixtureRawDecoder().ReadCameraColor([0x7F, 0x7F]));
}
```

- [ ] **Step 4: Generate the fixture, then run the tests**

Run: build, then in PowerShell `$env:DARKFOTO_WRITE_RAW_FIXTURE='1'; tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --filter-method Darkfoto.Engine.Tests.Formats.FixtureRawDecoderTests.WriteTheCameraFixture; Remove-Item Env:DARKFOTO_WRITE_RAW_FIXTURE` (timeout 300 s). Run the generator alone: `FixtureRawDecoder`'s static field reads the fixture file, so any other fact of the class run before the file exists fails and poisons the type for that run. Confirm `assets/verification/raw-fixtures/sony-ilce6400.camera.txt` exists with six lines. Then run the class again without the variable. Expected: `failed: 0`.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add tests/Darkfoto.Engine.Tests/Formats/RawCameraFixture.cs tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoder.cs tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoderTests.cs assets/verification/raw-fixtures
git -C C:/Repositories/Personal/darkfoto commit -m "test(raw): add a fixture raw decoder"
```

---

### Task 11: Move engine raw tests onto the fixture decoder

**Files:**
- Modify: `tests/Darkfoto.Engine.Tests/Formats/RawTestCorpus.cs`
- Modify: `tests/Darkfoto.Engine.Tests/Formats/RawOpenTests.cs`, `RawReopenTests.cs`, `DfpDevelopRoundTripTests.cs`, `RawDecoderSeamTests.cs`, `RawDecodeTests.cs`, `RawCameraColorTests.cs`, `LibRawDecoderTests.cs`, `FixtureRawDecoderTests.cs`
- Modify: `tests/Darkfoto.Engine.Tests/Develop/DevelopTestHarness.cs`, `tests/Darkfoto.Engine.Tests/Develop/DevelopTableOracleTests.cs`

**Interfaces:**
- Consumes: `FixtureRawDecoder`, `RawCameraFixture` (Contracts).
- Produces: `RawTestCorpus`'s stand-in and `Real*` members (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Split RawTestCorpus into the stand-in and the real frame**

Replace `tests/Darkfoto.Engine.Tests/Formats/RawTestCorpus.cs` with:

```csharp
using System.IO;
using Darkfoto.Engine.Formats.Raw;

namespace Darkfoto.Engine.Tests.Formats;

/// <summary>
/// Raw inputs for engine tests (D-IM13). <see cref="SonyArw"/> and <see cref="SonyArwPath"/> are a
/// stand-in that <see cref="FixtureRawDecoder"/> decodes to the Sony frame's real camera colour; tests
/// of LibRaw itself use <see cref="RealSonyArw"/>, the tracked 25 MB frame.
/// </summary>
internal static class RawTestCorpus
{
    private static readonly Lazy<string> StandInPath = new(() =>
    {
        string path = Path.Combine(AppContext.BaseDirectory, "raw-standin-sony-ilce6400.arw");
        File.WriteAllBytes(path, SonyArw());
        return path;
    });

    internal static byte[] SonyArw() => FixtureRawDecoder.StandIn("sony-ilce6400");

    internal static string SonyArwPath() => StandInPath.Value;

    internal static RawCameraColor Camera => FixtureRawDecoder.Camera;

    internal static byte[] RealSonyArw() => File.ReadAllBytes(RealSonyArwPath());

    internal static string RealSonyArwPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "assets/verification/corpus/raw/sony-ilce6400.arw");
    }
}
```

- [ ] **Step 2: Point LibRaw's own tests at the real frame**

In `RawDecodeTests.cs`, `RawCameraColorTests.cs`, `LibRawDecoderTests.cs`, and in `FixtureRawDecoderTests.WriteTheCameraFixture` and `TheCommittedFixture_IsWhatLibRawReads`, replace `RawTestCorpus.SonyArw()` with `RawTestCorpus.RealSonyArw()` and `RawTestCorpus.SonyArwPath()` with `RawTestCorpus.RealSonyArwPath()`. If `RawDecodeTests` reads the corpus through its own helper (`CorpusRaw()`), make that helper return `RawTestCorpus.RealSonyArw()`.

- [ ] **Step 3: Give every engine that opens the stand-in the fixture decoder**

- `RawOpenTests.NewEngine` and `RawReopenTests.NewEngine` become `private static EngineRuntime NewEngine(FixtureRawDecoder? decoder = null) => EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off, RawDecoder = decoder ?? new FixtureRawDecoder() });`.
- Both `EngineRuntime.Create` calls in `DevelopTestHarness.cs` (lines ~932 and ~973) gain `RawDecoder = new Formats.FixtureRawDecoder(),` in their `EngineOptions` initialiser (add `using Darkfoto.Engine.Tests.Formats;` if the short name is preferred).
- `RawDecoderSeamTests.CountingDecoder` forwards to `new FixtureRawDecoder()` instead of `new LibRawDecoder()`.
- In `RawReopenTests.ReopeningAFileWithAPersistedCamera_NeverTouchesTheRawDecoder`: write `var decoder = new FixtureRawDecoder();` before the engine, create it with `NewEngine(decoder)`, delete `using var counts = RawDecodeCounters.Start();`, and replace every `counts.` with `decoder.`.
- Replace `RawDecoder.ReadCameraColor(RawTestCorpus.SonyArw())` with `RawTestCorpus.Camera` in `RawReopenTests.cs` (lines ~161 and ~320) and `DevelopTableOracleTests.cs` (~199), and `RawDecoder.ReadCameraColor(corpusBytes)` with `RawTestCorpus.Camera` in `DfpDevelopRoundTripTests.cs` (~688).
- `RawOpenTests.OpenRawAsync_WhenTheDecodeRefusesTheFile_LeavesNoTilesBehind` already writes `0x7F` bytes, which the fixture decoder refuses with `RawDecodeException`; leave it.

- [ ] **Step 4: Prove no engine-behaviour test still reaches LibRaw**

Run: `rg -n "\bRawDecoder\.|RawDecodeCounters|\bLibRawDecoder|\bSonyArw\(\)|\bSonyArwPath\(\)" tests/Darkfoto.Engine.Tests --type cs`. Expected: `RawDecoder.`, `RawDecodeCounters` and `LibRawDecoder` appear only in `RawDecodeTests.cs`, `RawCameraColorTests.cs`, `LibRawDecoderTests.cs` and `FixtureRawDecoderTests.cs`; `SonyArw()`/`SonyArwPath()` (without `Real`) appear only outside those four files.

- [ ] **Step 5: Run every raw-touching class and the Develop shard**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.RawOpenTests --filter-class Darkfoto.Engine.Tests.Formats.RawReopenTests --filter-class Darkfoto.Engine.Tests.Formats.RawDecoderSeamTests --filter-class Darkfoto.Engine.Tests.Formats.DfpDevelopRoundTripTests --filter-class Darkfoto.Engine.Tests.Formats.RawDecodeTests --filter-class Darkfoto.Engine.Tests.Formats.RawCameraColorTests --filter-class Darkfoto.Engine.Tests.Formats.LibRawDecoderTests --filter-class Darkfoto.Engine.Tests.Formats.FixtureRawDecoderTests` (timeout 900 s), then `--filter-namespace Darkfoto.Engine.Tests.Develop` (timeout 1200 s).
Expected: `failed: 0` in both. `DevelopTableOracleTests` must still pass: it compares against values measured on the real camera colour, which the fixture reproduces bit for bit.

- [ ] **Step 6: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add tests/Darkfoto.Engine.Tests/Formats tests/Darkfoto.Engine.Tests/Develop
git -C C:/Repositories/Personal/darkfoto commit -m "test(raw): run engine raw tests on the fixture"
```

---

### Task 12: Add codec plug-ins to the registry

**Files:**
- Create: `src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs`
- Modify: `src/Darkfoto.Engine/Formats/CodecRegistry.cs`
- Test: `tests/Darkfoto.Engine.Tests/Formats/CodecPluginRegistryTests.cs`

**Interfaces:**
- Consumes: `IRasterSink` (Contracts).
- Produces: `IImageCodecPlugin`, `CodecRegistry(IEnumerable<IImageCodecPlugin>)`, `PluginFor` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkfoto.Engine.Tests/Formats/CodecPluginRegistryTests.cs`:

```csharp
using System.Collections.Immutable;
using Darkfoto.Engine.Formats;
using Xunit;

namespace Darkfoto.Engine.Tests.Formats;

public sealed class CodecPluginRegistryTests
{
    private sealed class Plugin(FileFormat format, bool encode = false) : IImageCodecPlugin
    {
        public FileFormat Format => format;
        public ImmutableArray<string> Extensions { get; } = [".x" + format.ToString().ToLowerInvariant()];
        public bool AdvertisesEncode => encode;

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void APlugin_AppearsInAll_BeforePsd()
    {
        var registry = new CodecRegistry([new Plugin(FileFormat.OpenRaster, encode: true)]);

        var formats = registry.All.Select(d => d.Format).ToList();
        int plugin = formats.IndexOf(FileFormat.OpenRaster);
        Assert.Equal(formats.IndexOf(FileFormat.Psd) - 1, plugin);
        var row = registry.All[plugin];
        Assert.True(row.CanDecode && row.CanEncode);
        Assert.Equal(CodecSource.BuiltIn, row.Source);
        Assert.NotNull(registry.PluginFor(FileFormat.OpenRaster));
    }

    [Fact]
    public void APluginCannotReplaceABuiltInCodec() =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new Plugin(FileFormat.Png)]));

    [Fact]
    public void TwoPluginsCannotClaimOneFormat() =>
        Assert.Throws<ArgumentException>(() =>
            new CodecRegistry([new Plugin(FileFormat.OpenRaster), new Plugin(FileFormat.OpenRaster)])
        );

    [Fact]
    public void AFormatWithNoPlugin_HasNone() => Assert.Null(new CodecRegistry().PluginFor(FileFormat.OpenRaster));
}
```

- [ ] **Step 2: Run to verify it fails**

Run: build. Expected: build error, `IImageCodecPlugin` does not exist.

- [ ] **Step 3: Write the interface and extend the registry**

`src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs`:

```csharp
using System.Collections.Immutable;

namespace Darkfoto.Engine.Formats;

/// <summary>
/// A decoder the host registers for a format the engine does not decode itself (D-IM12). Decode only
/// for now; encoding and signature probing join this seam when a consumer needs them.
/// </summary>
public interface IImageCodecPlugin
{
    FileFormat Format { get; }

    ImmutableArray<string> Extensions { get; }

    /// <summary>The registry's CanEncode flag for this format.</summary>
    bool AdvertisesEncode { get; }

    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read.</summary>
    void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct);
}
```

In `CodecRegistry.cs`, replace `public IReadOnlyList<CodecDescriptor> All { get; } = BuildDescriptors();` with:

```csharp
    private readonly ImmutableArray<IImageCodecPlugin> _plugins;

    public CodecRegistry()
        : this([]) { }

    public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        var list = plugins.ToImmutableArray();
        var builtIn = BuildDescriptors();
        foreach (var plugin in list)
        {
            if (builtIn.Any(d => d.Format == plugin.Format))
                throw new ArgumentException(
                    $"{plugin.Format} is decoded by a built-in codec; a plug-in cannot replace it.",
                    nameof(plugins)
                );
            if (list.Count(p => p.Format == plugin.Format) > 1)
                throw new ArgumentException($"Two plug-ins claim {plugin.Format}.", nameof(plugins));
        }
        _plugins = list;
        All = Compose(builtIn, list);
    }

    public IReadOnlyList<CodecDescriptor> All { get; }

    internal IImageCodecPlugin? PluginFor(FileFormat format)
    {
        foreach (var plugin in _plugins)
            if (plugin.Format == format)
                return plugin;
        return null;
    }

    // Plug-in rows sit before PSD, where WebP sat while it was built in, so a build that registers
    // WebP lists the same rows in the same order as before.
    private static ImmutableArray<CodecDescriptor> Compose(
        ImmutableArray<CodecDescriptor> builtIn,
        ImmutableArray<IImageCodecPlugin> plugins
    )
    {
        var rows = builtIn.ToBuilder();
        int psd = rows.FindIndex(d => d.Format == FileFormat.Psd);
        rows.InsertRange(
            psd,
            plugins.Select(p => new CodecDescriptor(p.Format, p.Extensions, true, p.AdvertisesEncode, CodecSource.BuiltIn))
        );
        return rows.ToImmutable();
    }
```

If `ImmutableArray<T>.Builder` has no `FindIndex`, compute `psd` with a loop over `rows`.

- [ ] **Step 4: Run the registry tests and the probe tests**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.CodecPluginRegistryTests --filter-class Darkfoto.Engine.Tests.Formats.OpenAsyncTests` (timeout 300 s). Expected: `failed: 0`.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Formats/IImageCodecPlugin.cs src/Darkfoto.Engine/Formats/CodecRegistry.cs tests/Darkfoto.Engine.Tests/Formats/CodecPluginRegistryTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "feat(formats): let hosts register codec plug-ins"
```

---

### Task 13: Make WebP a codec plug-in

**Files:**
- Create: `src/Darkfoto.Engine/Formats/WebP/WebPCodecPlugin.cs`
- Modify: `src/Darkfoto.Engine/EngineOptions.cs`, `src/Darkfoto.Engine/EngineRuntime.cs`, `src/Darkfoto.Engine/Documents/DocumentManager.cs`, `src/Darkfoto.Engine/Formats/DocumentManager.Open.cs`, `src/Darkfoto.Engine/Formats/CodecRegistry.cs:312-325`
- Test: `tests/Darkfoto.Engine.Tests/Formats/WebPOpenTests.cs`

**Interfaces:**
- Consumes: `IImageCodecPlugin`, `CodecRegistry(IEnumerable<IImageCodecPlugin>)`, `PluginFor`, `TileRasterSink`, `WebPCodec.DecodeToSink` (Contracts).
- Produces: `WebPCodecPlugin`, `EngineOptions.Codecs`, `EngineRuntime.CodecPlugins` (Contracts).

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

Append to `WebPOpenTests`:

```csharp
    [Fact]
    public async Task TheRegistryRow_ComesFromThePlugin()
    {
        await using var engine = NewEngine();

        Assert.IsType<WebPCodecPlugin>(engine.Documents.Codecs.PluginFor(FileFormat.WebP));
    }
```

- [ ] **Step 2: Run to verify it fails**

Run: build. Expected: build error, `WebPCodecPlugin` does not exist.

- [ ] **Step 3: Write the plug-in**

`src/Darkfoto.Engine/Formats/WebP/WebPCodecPlugin.cs`:

```csharp
using System.Collections.Immutable;

namespace Darkfoto.Engine.Formats.WebP;

/// <summary>WebP through the vendored libwebp, as a codec plug-in.</summary>
public sealed class WebPCodecPlugin : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.WebP;

    public ImmutableArray<string> Extensions { get; } = [".webp"];

    // The row WebP carried while it was built in. Export still refuses WebP (ExportService), an
    // inconsistency recorded in the imaging spec and deliberately left as it was.
    public bool AdvertisesEncode => true;

    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) =>
        WebPCodec.DecodeToSink(file, sink);
}
```

- [ ] **Step 4: Supply plug-ins through the options and build the registry from them**

- `EngineOptions.cs`: add `public IReadOnlyList<Formats.IImageCodecPlugin>? Codecs { get; init; }` after `RawDecoder`.
- `EngineRuntime.cs`: add `internal IReadOnlyList<Formats.IImageCodecPlugin> CodecPlugins { get; }` next to `RawDecoder`, and set it beside the `RawDecoder` line, before `Documents = new Documents.DocumentManager(this);`:

```csharp
        // Until the native adapters leave the engine, a host that names no plug-ins still gets WebP.
        CodecPlugins = options.Codecs ?? [new Formats.WebP.WebPCodecPlugin()];
```

- `DocumentManager.Open.cs`: `public CodecRegistry Codecs { get; } = new();` becomes `public CodecRegistry Codecs { get; }`.
- `Documents/DocumentManager.cs` constructor: add `Codecs = new Formats.CodecRegistry(runtime.CodecPlugins);` after `_runtime = runtime;`.
- `CodecRegistry.BuildDescriptors`: delete the `FileFormat.WebP` row. The parameterless constructor, which the app uses at `FileAssociations.cs:84` and `ShellWindowBuilder.cs:2180`, keeps listing WebP until the callers name their codecs:

```csharp
    // Until the native adapters leave the engine, a registry built without plug-ins still lists WebP.
    public CodecRegistry()
        : this([new WebP.WebPCodecPlugin()]) { }
```
- `DecodeToSurfaceAsync` in `DocumentManager.Open.cs`: replace the guard and the WebP branch with:

```csharp
            var plugin = Codecs.PluginFor(probe.Format);
            if (plugin is null && probe.Format != FileFormat.Psd && !IsWicDecodable(probe.Format))
                throw new CodecUnavailableException(
                    $"No decoder is available for {probe.Format} in this build."
                );

            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OperationProgress(null, "Decoding"));

            if (plugin is not null)
            {
                Formats.Wic.DecodedImage image;
                TileDeltaSet pluginDelta;
                using (var sink = new Formats.Ingest.TileRasterSink(_runtime.Store))
                {
                    plugin.Decode(bytes, sink, ct);
                    image = sink.Complete(out pluginDelta);
                }
                return new HardenedDecode(
                    image,
                    pluginDelta,
                    FrameCount: 1,
                    MetadataBlocks: default,
                    Blocks: default
                );
            }
```

  Keep the PSD and WIC branches that follow unchanged, and update the method's leading comment so it says WebP decodes through a registered plug-in.

- [ ] **Step 5: Run the WebP and Formats classes that open files**

Run: build (timeout 600 s), then `--filter-class Darkfoto.Engine.Tests.Formats.WebPOpenTests --filter-class Darkfoto.Engine.Tests.Formats.WebPCodecTests --filter-class Darkfoto.Engine.Tests.Formats.OpenAsyncTests --filter-class Darkfoto.Engine.Tests.Formats.PlacedSourceLoaderTests --filter-class Darkfoto.Engine.Tests.Formats.DocumentMetadataTests --filter-class Darkfoto.Engine.Tests.Formats.CodecPluginRegistryTests` (timeout 900 s), then the app classes `Darkfoto.App.Tests.Startup.FileAssociationsTests` and `Darkfoto.App.Tests.Shell.DropControllerTests` (timeout 600 s).
Expected: `failed: 0`. `FileAssociationsTests.Supported_ContainsDfpAndWebp_AllLowerCaseWithLeadingDot` still finds `.webp`, because the parameterless registry keeps WebP as its default plug-in. `CodecPluginRegistryTests.AFormatWithNoPlugin_HasNone` still passes (it asks for OpenRaster).

- [ ] **Step 6: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine tests/Darkfoto.Engine.Tests/Formats/WebPOpenTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "refactor(webp): register WebP as a codec plug-in"
```

---

### Task 14: Move engine WebP tests onto a fixture plug-in

**Files:**
- Create: `tests/Darkfoto.Engine.Tests/Formats/FixtureWebP.cs`
- Modify: `tests/Darkfoto.Engine.Tests/Formats/WebPOpenTests.cs`, `PlacedSourceLoaderTests.cs` (the WebP fact at ~197), `DocumentMetadataTests.cs` (the WebP fact at ~90)

**Interfaces:**
- Consumes: `IImageCodecPlugin`, `EngineOptions.Codecs` (Contracts).
- Produces: `FixtureWebP`, `FixtureCodecPlugin` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the fixture plug-in**

`tests/Darkfoto.Engine.Tests/Formats/FixtureWebP.cs`:

```csharp
using System.Buffers.Binary;
using System.Collections.Immutable;
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Primitives;

namespace Darkfoto.Engine.Tests.Formats;

/// <summary>
/// A WebP-shaped stand-in for engine tests (D-IM13): a RIFF/WEBP envelope, so the probe routes it as
/// WebP, around a payload of exact BGRA8 pixels that <see cref="FixtureCodecPlugin"/> decodes.
/// Tests of libwebp itself use the real codec.
/// </summary>
internal static class FixtureWebP
{
    internal static ReadOnlySpan<byte> Marker => "DFWEBFIX"u8;

    internal static byte[] Encode(byte[] bgra, SizeI size)
    {
        int payload = 8 + 8 + bgra.Length;
        var file = new byte[12 + payload];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        "WEBP"u8.CopyTo(file.AsSpan(8));
        Marker.CopyTo(file.AsSpan(12));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(20), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(24), size.Height);
        bgra.CopyTo(file.AsSpan(28));
        return file;
    }
}

internal sealed class FixtureCodecPlugin : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.WebP;

    public ImmutableArray<string> Extensions { get; } = [".webp"];

    public bool AdvertisesEncode => true;

    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        if (file.Length < 28 || !file[12..20].SequenceEqual(FixtureWebP.Marker))
            throw new MalformedFileException("Not a fixture WebP stand-in.");
        var size = new SizeI(
            BinaryPrimitives.ReadInt32LittleEndian(file[20..]),
            BinaryPrimitives.ReadInt32LittleEndian(file[24..])
        );
        int stride = size.Width * 4;
        if (file.Length - 28 < (long)stride * size.Height)
            throw new MalformedFileException("The fixture WebP stand-in is truncated.");
        sink.Begin(size, TileFormat.Bgra8);
        sink.WriteRows(0, size.Height, file[28..], stride);
    }
}
```

- [ ] **Step 2: Switch the engine-behaviour WebP tests to it**

- `WebPOpenTests`: `NewEngine` becomes `EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off, Codecs = [new FixtureCodecPlugin()] })`; `WriteWebPAsync` writes `FixtureWebP.Encode(bgra, size)` instead of encoding with libwebp; `OpenAsync_TruncatedWebP_ReportsMalformed_NotCodecUnavailable` builds `full` with `FixtureWebP.Encode(SyntheticImage.Gradient(size.Width, size.Height), size)`; `TheRegistryRow_ComesFromThePlugin` (Task 13) asserts `IsType<FixtureCodecPlugin>`. Remove `using Darkfoto.Engine.Formats.WebP;` and `using Darkfoto.Engine.Formats.Export;` if unused.
- `PlacedSourceLoaderTests.LoadAsync_WebP_GoesThroughTheSameLoader`: the engine it uses is created with `Codecs = [new FixtureCodecPlugin()]` (if the class shares one `NewEngine`, add a `NewEngine(IReadOnlyList<IImageCodecPlugin>? codecs = null)` overload used only by this fact), and the file is `FixtureWebP.Encode(pixels, size)`.
- `DocumentMetadataTests.OpenAsync_OfAWebP_ReportsUpright_BecauseTheFormatCarriesNoOrientationTag`: the same two changes.

- [ ] **Step 3: Prove no engine-behaviour test still reaches libwebp**

Run: `rg -n "WebPCodec\.|WebPCodecPlugin" tests/Darkfoto.Engine.Tests --type cs`. Expected: matches only in `WebPCodecTests.cs`.

- [ ] **Step 4: Run the changed classes**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.WebPOpenTests --filter-class Darkfoto.Engine.Tests.Formats.PlacedSourceLoaderTests --filter-class Darkfoto.Engine.Tests.Formats.DocumentMetadataTests --filter-class Darkfoto.Engine.Tests.Formats.WebPCodecTests` (timeout 600 s). Expected: `failed: 0`.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add tests/Darkfoto.Engine.Tests/Formats
git -C C:/Repositories/Personal/darkfoto commit -m "test(webp): run engine WebP tests on a fixture"
```

---

### Task 15: Wire the native codecs into darkfoto's callers

**Files:**
- Create: `src/Darkfoto.Engine/Formats/NativeCodecs.cs`
- Modify: `src/Darkfoto.App/Services/EngineOptionsFactory.cs`, `src/Darkfoto.App/Diagnostics/TabSwitchProbe.cs`, `src/Darkfoto.App/Startup/FileAssociations.cs`, `src/Darkfoto.App/Shell/ShellWindowBuilder.cs`
- Modify: `tests/Darkfoto.Benchmarks/DevelopRawProfileScrubBench.cs`, `DfverifyProgram.cs`, `DevelopScrubBench.cs`, `DevelopCommitBench.cs`
- Modify: `tests/Darkfoto.App.Tests/Shell/DevelopSessionTests.cs`, `tests/Darkfoto.App.Tests/Startup/FileAssociationsTests.cs`

**Interfaces:**
- Consumes: `LibRawDecoder`, `WebPCodecPlugin`, `EngineOptions.RawDecoder`, `EngineOptions.Codecs` (Contracts).
- Produces: `NativeCodecs` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write NativeCodecs**

`src/Darkfoto.Engine/Formats/NativeCodecs.cs`:

```csharp
namespace Darkfoto.Engine.Formats;

/// <summary>darkfoto's third-party decoders, LibRaw and libwebp, in the shape the engine takes them.</summary>
public static class NativeCodecs
{
    public static IReadOnlyList<IImageCodecPlugin> Plugins() => [new WebP.WebPCodecPlugin()];

    public static CodecRegistry Registry() => new(Plugins());

    public static EngineOptions WithNativeCodecs(this EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            RawDecoder = new Raw.LibRawDecoder(),
            Codecs = [.. options.Codecs ?? [], .. Plugins()],
        };
    }
}
```

- [ ] **Step 2: Wire every caller**

- `EngineOptionsFactory.From`: `return new EngineOptions { … };` becomes `return new EngineOptions { … }.WithNativeCodecs();` (add `using Darkfoto.Engine.Formats;`).
- `TabSwitchProbe.cs:41`: `var options = new EngineOptions { Gpu = GpuMode.Off }.WithNativeCodecs();`.
- `FileAssociations.cs:84` and `ShellWindowBuilder.cs:2180`: `new CodecRegistry()` becomes `NativeCodecs.Registry()`.
- `DevelopRawProfileScrubBench.cs:268`, `DevelopScrubBench.cs:175`, `DevelopCommitBench.cs:52`, `DfverifyProgram.cs:330`: `EngineRuntime.Create(new EngineOptions())` becomes `EngineRuntime.Create(new EngineOptions().WithNativeCodecs())`; `DfverifyProgram.cs:289`: `var options = new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.WithNativeCodecs();`.
- `DevelopSessionTests.cs`: each `new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }` becomes `new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.WithNativeCodecs()`.
- Run `rg -n "EngineRuntime.Create\(" src/Darkfoto.App tests/Darkfoto.Benchmarks tests/Darkfoto.GuiVerify tests/Darkfoto.App.Tests --type cs` and give every site that opens a raw or WebP file the same treatment; sites that only build synthetic documents may stay as they are. List what you changed in the task report.

- [ ] **Step 3: Build and run the app's codec-facing classes**

Run: build (timeout 600 s), then app classes `Darkfoto.App.Tests.Startup.FileAssociationsTests`, `Darkfoto.App.Tests.Shell.DropControllerTests`, `Darkfoto.App.Tests.Shell.OpenFilterTests`, `Darkfoto.App.Tests.Shell.DevelopSessionTests`, `Darkfoto.App.Tests.Shell.OpenRouterTests` (timeout 900 s). Expected: `failed: 0`. `FileAssociationsTests.Supported_TracksTheCodecRegistry_RatherThanALiteralList` compares the app's list with `new CodecRegistry()`; in the same step change that to `NativeCodecs.Registry()`, so the test follows the registry the app now uses.

- [ ] **Step 4: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/Formats/NativeCodecs.cs src/Darkfoto.App tests/Darkfoto.Benchmarks tests/Darkfoto.App.Tests
git -C C:/Repositories/Personal/darkfoto commit -m "feat(app): register darkfoto's native codecs"
```

---

### Task 16: Remove the transitional decoder defaults

**Files:**
- Modify: `src/Darkfoto.Engine/EngineRuntime.cs`
- Modify: `src/Darkfoto.Engine/Formats/CodecRegistry.cs` (the parameterless constructor)
- Modify: `tests/Darkfoto.Engine.Tests/Formats/RawDecoderSeamTests.cs`, `tests/Darkfoto.Engine.Tests/Formats/DfpDevelopRoundTripTests.cs`, `tests/Darkfoto.Engine.Tests/Develop/DevelopTestHarness.cs`, and any engine test the full `Formats` shard shows still expecting a built-in WebP

**Interfaces:**
- Consumes: `EngineOptions.RawDecoder`, `EngineOptions.Codecs`, `NativeCodecs` (Contracts; Tasks 9, 13, 15).
- Produces: a runtime that has exactly the decoders its options name.

**Implementer:** dr-superpowers:impl-opus-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

Every caller already names its codecs (Task 15), so the runtime can stop substituting them.

- [ ] **Step 1: Write the failing tests**

Append to `RawDecoderSeamTests`:

```csharp
    [Fact]
    public async Task WithNoDecoder_ARawOpenIsCodecUnavailable()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

        Assert.Null(engine.RawDecoder);
        await Assert.ThrowsAsync<CodecUnavailableException>(() =>
            engine.Documents.OpenRawAsync(RawTestCorpus.SonyArwPath(), ct: TestContext.Current.CancellationToken)
        );
        Assert.Empty(engine.Documents.OpenDocuments);
    }

    [Fact]
    public async Task WithNoPlugin_AWebPOpenIsCodecUnavailable()
    {
        await using var engine = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.webp");
        await File.WriteAllBytesAsync(path, FixtureWebP.Encode(new byte[16 * 4], new SizeI(4, 4)));
        try
        {
            Assert.DoesNotContain(engine.Documents.Codecs.All, d => d.Format == FileFormat.WebP);
            await Assert.ThrowsAsync<CodecUnavailableException>(() =>
                engine.Documents.OpenAsync(path, ct: TestContext.Current.CancellationToken)
            );
        }
        finally
        {
            File.Delete(path);
        }
    }
```

Then add the two `.dfp` cases of spec §3.1 to `DfpDevelopRoundTripTests`.

In `DevelopTestHarness.cs`, `DocumentWith` (line ~966) gains a trailing `bool withRawDecoder = true` and its options become `RawDecoder = withRawDecoder ? new Formats.FixtureRawDecoder() : null`; add `public static DevelopTestHarness SingleLayerDocumentWithoutRawDecoder(int width, int height) => DocumentWith(width, height, textAtTheBottom: false, withRawDecoder: false);` beside `SingleLayerDocument`.

In `DfpDevelopRoundTripTests.cs`, give `RawDocumentWith` (line ~41) the overload

```csharp
    private static DevelopTestHarness RawDocumentWith(
        RawCameraColor camera,
        bool withRawDecoder,
        string path,
        string sha256
    )
    {
        var h = withRawDecoder
            ? DevelopTestHarness.SingleLayerDocument(512, 512)
            : DevelopTestHarness.SingleLayerDocumentWithoutRawDecoder(512, 512);
        h.Document.SeedDevelopSourceForTests(
            new RawFileSource(path, sha256, h.Document.BaseRasterForTests(), camera)
        );
        return h;
    }
```

and add two facts:
- `ARawSectionWithNoPersistedCamera_AndNoDecoder_TakesTheUnusableCameraExit`: a copy of `ARawSectionWithNoPersistedCamera_ReconstructsFromAReadableRawFile` whose harness is `RawDocumentWith(ACorpusShapedCamera(), withRawDecoder: false, "C:/photos/IMG_0001.ARW", new string('a', 64))`. Assert `opened.Document.CurrentRevision.Develop` is null and that one of `opened.Warnings` has a message containing `no usable camera colour` (the existing `DevelopDropped` exit, `DfpDocumentSerializer.cs:988-990`).
- `ARawSectionWithAPersistedCamera_AndNoDecoder_OpensAsWithOne`: harness `RawDocumentWith(ACorpusShapedCamera(), withRawDecoder: false, RawTestCorpus.SonyArwPath(), Convert.ToHexStringLower(SHA256.HashData(RawTestCorpus.SonyArw())))`; `string path = h.TempDfpPath(); await h.SaveAsync(path); var opened = await h.OpenWithWarningsAsync(path);`. Assert `Develop` is not null, `Assert.IsType<RawFileSource>(develop.Source).Camera.Model` is `ACorpusShapedCamera().Model`, and `opened.Warnings` is empty (the source path exists and hashes to the recorded SHA-256, so no `DevelopSourceMissing`).

- [ ] **Step 2: Run to verify they fail**

Run: build, then `--filter-class Darkfoto.Engine.Tests.Formats.RawDecoderSeamTests --filter-class Darkfoto.Engine.Tests.Formats.DfpDevelopRoundTripTests` (timeout 900 s). Expected: the two `RawDecoderSeamTests` facts fail (the runtime still substitutes LibRaw and WebP). The two new `.dfp` facts may already pass, since the serializer reads the decoder from the runtime; they pin the behaviour once the default is gone.

- [ ] **Step 3: Drop both defaults**

In `EngineRuntime.cs`, replace the two transitional lines with `RawDecoder = options.RawDecoder;` and `CodecPlugins = options.Codecs ?? [];`, and delete their comments. In `CodecRegistry.cs`, the parameterless constructor becomes `public CodecRegistry() : this([]) { }` and loses its comment.

- [ ] **Step 4: Update the tests that expected a built-in WebP**

- `WebPOpenTests` already names `FixtureCodecPlugin` (Task 14) and `FileAssociationsTests` already follows `NativeCodecs.Registry()` (Task 15).
- Run the `Formats` shard (Step 5). An engine test that fails because a runtime built from bare `EngineOptions` no longer decodes WebP or raw gets `Codecs = [new FixtureCodecPlugin()]` or `RawDecoder = new FixtureRawDecoder()` in its options; if a fact in `OpenAsyncTests.cs` asserts a WebP descriptor on `new CodecRegistry()`, construct its registry as `new CodecRegistry([new FixtureCodecPlugin()])`. List every test changed in the task report.

- [ ] **Step 5: Run the Formats shard and the app's codec-facing classes**

Run: build (timeout 600 s), then `--filter-namespace Darkfoto.Engine.Tests.Formats` (timeout 1800 s; run it alone), then the app classes `Darkfoto.App.Tests.Startup.FileAssociationsTests`, `Darkfoto.App.Tests.Shell.DropControllerTests`, `Darkfoto.App.Tests.Shell.OpenFilterTests` and `Darkfoto.App.Tests.Shell.DevelopSessionTests` (timeout 900 s).
Expected: `failed: 0` in every run.

- [ ] **Step 6: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine/EngineRuntime.cs src/Darkfoto.Engine/Formats/CodecRegistry.cs tests/Darkfoto.Engine.Tests
git -C C:/Repositories/Personal/darkfoto commit -m "feat(formats): drop the built-in codec fallback"
```

---

### Task 17: Create Darkfoto.Engine.Native with the WebP slice

**Files:**
- Create: `src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj`, `src/Darkfoto.Engine.Native/NativeInfo.cs`, `tests/Darkfoto.Engine.Native.Tests/Darkfoto.Engine.Native.Tests.csproj`, and the copied test helpers (`MemoryRasterSink.cs`, `SyntheticImage.cs`, `ImageAssert.cs`, `WebPTestData.cs`)
- Move: `src/Darkfoto.Engine/Formats/WebP/{LibWebPNative,WebPCodec,WebPCodecPlugin}.cs` and `src/Darkfoto.Engine/Formats/NativeCodecs.cs` → `src/Darkfoto.Engine.Native/`; `tests/Darkfoto.Engine.Tests/Formats/WebPCodecTests.cs` → `tests/Darkfoto.Engine.Native.Tests/`
- Modify: `src/Darkfoto.Engine/Darkfoto.Engine.csproj`, `src/Darkfoto.App/Darkfoto.App.csproj`, `tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj`, `darkfoto.sln`, every file that `using`s the moved types

**Interfaces:**
- Consumes: `WebPCodecPlugin`, `NativeCodecs` (Contracts).
- Produces: the two projects and `Darkfoto.Engine.Native.NativeCodecs` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Create the projects**

`src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <RootNamespace>Darkfoto.Engine.Native</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="Darkfoto.Engine.Native.Tests" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../Darkfoto.Engine/Darkfoto.Engine.csproj" />
  </ItemGroup>
  <ItemGroup>
    <!-- Content rather than None so the natives flow into every referencing project's output and
         into the AOT publish; LibraryImport probes the app directory. -->
    <Content
      Include="$(MSBuildThisFileDirectory)../../native/win-x64/libwebp*.dll;$(MSBuildThisFileDirectory)../../native/win-x64/libsharpyuv.dll"
      Link="%(Filename)%(Extension)"
      CopyToOutputDirectory="PreserveNewest"
    />
  </ItemGroup>
</Project>
```

`tests/Darkfoto.Engine.Native.Tests/Darkfoto.Engine.Native.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsTestProject>true</IsTestProject>
    <OutputType>Exe</OutputType>
    <UseMicrosoftTestingPlatformRunner>true</UseMicrosoftTestingPlatformRunner>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="../../src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj" />
  </ItemGroup>
</Project>
```

Run: `dotnet sln darkfoto.sln add src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj tests/Darkfoto.Engine.Native.Tests/Darkfoto.Engine.Native.Tests.csproj`.

- [ ] **Step 2: Move the WebP slice and NativeCodecs**

```bash
cd C:/Repositories/Personal/darkfoto
git mv src/Darkfoto.Engine/Formats/WebP/LibWebPNative.cs src/Darkfoto.Engine.Native/LibWebPNative.cs
git mv src/Darkfoto.Engine/Formats/WebP/WebPCodec.cs src/Darkfoto.Engine.Native/WebPCodec.cs
git mv src/Darkfoto.Engine/Formats/WebP/WebPCodecPlugin.cs src/Darkfoto.Engine.Native/WebPCodecPlugin.cs
git mv src/Darkfoto.Engine/Formats/NativeCodecs.cs src/Darkfoto.Engine.Native/NativeCodecs.cs
git mv tests/Darkfoto.Engine.Tests/Formats/WebPCodecTests.cs tests/Darkfoto.Engine.Native.Tests/WebPCodecTests.cs
```

- The four moved source files take `namespace Darkfoto.Engine.Native;` and `using Darkfoto.Engine.Formats; using Darkfoto.Engine.Primitives; using Darkfoto.Engine.Documents;` as needed. In `NativeCodecs`, `new WebP.WebPCodecPlugin()` becomes `new WebPCodecPlugin()` and `new Raw.LibRawDecoder()` becomes `new Darkfoto.Engine.Formats.Raw.LibRawDecoder()`.
- `WebPCodec.DecodeToSink` was `internal`; the engine no longer calls it, so it stays `internal` to the native project.
- `WebPCodecTests` takes `namespace Darkfoto.Engine.Native.Tests;`; copy `tests/Darkfoto.Engine.Tests/Formats/MemoryRasterSink.cs` to `tests/Darkfoto.Engine.Native.Tests/MemoryRasterSink.cs` with that namespace. `WebPCodecTests` also uses four engine-test helpers. Copy each into the native tests with namespace `Darkfoto.Engine.Native.Tests`, keeping only the members `WebPCodecTests` calls: `SyntheticImage.Gradient` (from `tests/Darkfoto.Engine.Tests/Formats/WicTestImages.cs`) to `SyntheticImage.cs`; `ImageAssert` and `PixelMismatchException` (from `tests/Darkfoto.Engine.Tests/Formats/ImageAssert.cs`) to `ImageAssert.cs`; `WebPTestData` (from `tests/Darkfoto.Engine.Tests/Formats/WebPTestData.cs`) to `WebPTestData.cs`. The engine-test originals stay. Delete `using Darkfoto.Engine.Formats.WebP;` from `WebPCodecTests.cs`, `tests/Darkfoto.Engine.Tests/Formats/PlacedSourceLoaderTests.cs:12` and, if Task 14 left it, `WebPOpenTests.cs`; then `rg -n "Formats\.WebP" src tests --type cs` must print nothing.
- Add `src/Darkfoto.Engine.Native/NativeInfo.cs` holding only `[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]`: every call into the Windows-only engine (`EngineInfo.cs:3`) would otherwise raise CA1416, which `TreatWarningsAsErrors` makes a build error. (The test project gets the attribute from `tests/Directory.Build.props:8`.)
- In `src/Darkfoto.Engine/Darkfoto.Engine.csproj`, the `Content` `Include` becomes `$(MSBuildThisFileDirectory)../../native/win-x64/libraw.dll` (LibRaw is still in the engine until Task 18).
- `src/Darkfoto.App/Darkfoto.App.csproj` and `tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj` gain `<ProjectReference Include="../../src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj" />` (in the app: `../Darkfoto.Engine.Native/…`).
- Every file that names `NativeCodecs` or `WebPCodecPlugin` replaces `using Darkfoto.Engine.Formats;`-based resolution with `using Darkfoto.Engine.Native;` (find them with `rg -ln "NativeCodecs|WebPCodecPlugin" src tests`).
- `src/Darkfoto.App` code that used `Darkfoto.Engine.Formats.WebP` types (only `WebPOptions`, which lives in `Formats.Export`, is expected) keeps compiling unchanged; if anything else breaks, add `using Darkfoto.Engine.Native;`.

- [ ] **Step 3: Build and run the WebP tests in their new home**

Run: build (timeout 600 s), then `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe --filter-class Darkfoto.Engine.Native.Tests.WebPCodecTests` (timeout 300 s), then engine `--filter-class Darkfoto.Engine.Tests.Formats.WebPOpenTests` and app `Darkfoto.App.Tests.Startup.FileAssociationsTests` (timeout 600 s). Expected: `failed: 0` in each. Then `rg -n "LibWebPNative|WebPDecode|WebPGetInfo|libwebp\.dll" src/Darkfoto.Engine` → no output (comments naming libwebp, such as `PlacedSourceLoader.cs:49`, may stay).

- [ ] **Step 4: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add darkfoto.sln src/Darkfoto.Engine.Native tests/Darkfoto.Engine.Native.Tests src/Darkfoto.Engine src/Darkfoto.App tests/Darkfoto.Benchmarks tests/Darkfoto.App.Tests tests/Darkfoto.Engine.Tests
git -C C:/Repositories/Personal/darkfoto commit -m "refactor: move WebP into Darkfoto.Engine.Native"
```

---

### Task 18: Move the raw slice into Darkfoto.Engine.Native

**Files:**
- Move: `src/Darkfoto.Engine/Formats/Raw/{LibRawNative,RawDecoder,RawDecodeCounters,LibRawDecoder}.cs` → `src/Darkfoto.Engine.Native/`; `tests/Darkfoto.Engine.Tests/Formats/{RawDecodeTests,RawCameraColorTests,LibRawDecoderTests}.cs` → `tests/Darkfoto.Engine.Native.Tests/`
- Modify: `src/Darkfoto.Engine/Darkfoto.Engine.csproj`, `src/Darkfoto.Engine.Native/Darkfoto.Engine.Native.csproj`, `src/Darkfoto.Engine.Native/NativeCodecs.cs`, `tests/Darkfoto.Engine.Tests/Formats/FixtureRawDecoderTests.cs`, `CLAUDE.md`

**Interfaces:**
- Consumes: the native projects (Task 17), `RawCameraFixture` (Contracts).
- Produces: `Darkfoto.Engine.Native.LibRawDecoder` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Move the code and the native binary's Content item**

```bash
cd C:/Repositories/Personal/darkfoto
git mv src/Darkfoto.Engine/Formats/Raw/LibRawNative.cs src/Darkfoto.Engine.Native/LibRawNative.cs
git mv src/Darkfoto.Engine/Formats/Raw/RawDecoder.cs src/Darkfoto.Engine.Native/RawDecoder.cs
git mv src/Darkfoto.Engine/Formats/Raw/RawDecodeCounters.cs src/Darkfoto.Engine.Native/RawDecodeCounters.cs
git mv src/Darkfoto.Engine/Formats/Raw/LibRawDecoder.cs src/Darkfoto.Engine.Native/LibRawDecoder.cs
git mv tests/Darkfoto.Engine.Tests/Formats/RawDecodeTests.cs tests/Darkfoto.Engine.Native.Tests/RawDecodeTests.cs
git mv tests/Darkfoto.Engine.Tests/Formats/RawCameraColorTests.cs tests/Darkfoto.Engine.Native.Tests/RawCameraColorTests.cs
git mv tests/Darkfoto.Engine.Tests/Formats/LibRawDecoderTests.cs tests/Darkfoto.Engine.Native.Tests/LibRawDecoderTests.cs
```

- The four sources take `namespace Darkfoto.Engine.Native;` plus `using Darkfoto.Engine.Formats; using Darkfoto.Engine.Formats.Raw; using Darkfoto.Engine.Documents; using Darkfoto.Engine.Primitives;` as needed. `RawCameraColor`, `IRawDecoder` and `RawDecodeException` stay in the engine.
- `NativeCodecs`: `new Darkfoto.Engine.Formats.Raw.LibRawDecoder()` becomes `new LibRawDecoder()`.
- Remove the engine's `Content` item (the whole `<ItemGroup>` holding it) from `src/Darkfoto.Engine/Darkfoto.Engine.csproj`, and add `$(MSBuildThisFileDirectory)../../native/win-x64/libraw.dll` to the native project's `Content` `Include` (semicolon-separated).

- [ ] **Step 2: Move LibRaw's tests and keep the pool fact in the engine**

- The three moved test classes take `namespace Darkfoto.Engine.Native.Tests;`. Each needs the real frame: add `tests/Darkfoto.Engine.Native.Tests/NativeRawCorpus.cs` holding `internal static class NativeRawCorpus` with `RealSonyArw()` and `RealSonyArwPath()` copied from `RawTestCorpus` (Task 11), and replace `RawTestCorpus.RealSonyArw*` with `NativeRawCorpus.RealSonyArw*`.
- `RawDecodeTests.ReleasingTheDecode_ReturnsThePoolToBaseline` uses `TileRasterSink` and `TileStore`, which are engine internals. Delete it from `RawDecodeTests` and add this fact to `tests/Darkfoto.Engine.Tests/Formats/TileRasterSinkTests.cs`, where the fixture decoder supplies the rows:

```csharp
    [Fact]
    public void ADecodersImage_ReleasedUnadopted_ReturnsThePoolToBaseline()
    {
        var store = NewStore();
        long baseline = store.Pool.ResidentBytes;
        using (var sink = new TileRasterSink(store))
        {
            new FixtureRawDecoder().DecodeCameraSpace(FixtureRawDecoder.StandIn("pool"), sink, TestContext.Current.CancellationToken);
            sink.Complete(out var delta);
            Assert.True(store.Pool.ResidentBytes > baseline);
            delta.ReleaseAfters();
        }
        Assert.Equal(baseline, store.Pool.ResidentBytes);
    }
```

- `FixtureRawDecoderTests.WriteTheCameraFixture` and `TheCommittedFixture_IsWhatLibRawReads` need LibRaw: remove both from `FixtureRawDecoderTests`, copy `RawCameraFixture.cs` (Task 10) to `tests/Darkfoto.Engine.Native.Tests/RawCameraFixture.cs` with namespace `Darkfoto.Engine.Native.Tests`, and add `tests/Darkfoto.Engine.Native.Tests/RawCameraFixtureTests.cs`:

```csharp
using Xunit;

namespace Darkfoto.Engine.Native.Tests;

public sealed class RawCameraFixtureTests
{
    // Runs only with DARKFOTO_WRITE_RAW_FIXTURE=1.
    [Fact]
    public void WriteTheCameraFixture()
    {
        if (Environment.GetEnvironmentVariable("DARKFOTO_WRITE_RAW_FIXTURE") != "1")
            return;
        RawCameraFixture.Write(RawCameraFixture.FixturePath(), RawDecoder.ReadCameraColor(NativeRawCorpus.RealSonyArw()));
    }

    // The engine tests trust this file in place of LibRaw (D-IM13); this is what keeps it honest.
    [Fact]
    public void TheCommittedFixture_IsWhatLibRawReads()
    {
        var libRaw = RawDecoder.ReadCameraColor(NativeRawCorpus.RealSonyArw());
        var fixture = RawCameraFixture.Read(RawCameraFixture.FixturePath());

        Assert.Equal(libRaw.CamMul, fixture.CamMul);
        Assert.Equal(libRaw.PreMul, fixture.PreMul);
        Assert.Equal(libRaw.RgbCam, fixture.RgbCam);
        Assert.Equal(libRaw.Make, fixture.Make);
        Assert.Equal(libRaw.Model, fixture.Model);
    }
}
```

- [ ] **Step 3: Update the LibRaw binding rule in CLAUDE.md**

In darkfoto's `CLAUDE.md`, replace `src/Darkfoto.Engine/Formats/Raw/LibRawNative.cs` with `src/Darkfoto.Engine.Native/LibRawNative.cs`, and add after that paragraph: `LibRaw and libwebp live in Darkfoto.Engine.Native, which the engine never references; the engine reaches them only through IRawDecoder and IImageCodecPlugin (imaging spec D-IM12).`

- [ ] **Step 4: Prove the engine is free of third-party natives**

Run: `rg -n "LibRaw|libraw|LibWebP|libwebp|lcms" src/Darkfoto.Engine` → only comments or doc strings that mention the libraries by name (no `LibraryImport`, no `Content`); `rg -n "LibraryImport\(" src/Darkfoto.Engine --type cs` → only `kernel32`, WIC/`ole32`/`shlwapi` and `dwrite` targets.
Build (timeout 600 s), then native tests `--filter-class Darkfoto.Engine.Native.Tests.RawDecodeTests --filter-class Darkfoto.Engine.Native.Tests.RawCameraColorTests --filter-class Darkfoto.Engine.Native.Tests.LibRawDecoderTests --filter-class Darkfoto.Engine.Native.Tests.RawCameraFixtureTests` (timeout 900 s), then engine `--filter-class Darkfoto.Engine.Tests.Formats.TileRasterSinkTests --filter-class Darkfoto.Engine.Tests.Formats.FixtureRawDecoderTests` (timeout 300 s). Expected: `failed: 0`.

- [ ] **Step 5: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add src/Darkfoto.Engine src/Darkfoto.Engine.Native tests/Darkfoto.Engine.Native.Tests tests/Darkfoto.Engine.Tests CLAUDE.md
git -C C:/Repositories/Personal/darkfoto commit -m "refactor: move LibRaw into Darkfoto.Engine.Native"
```

---

### Task 19: Add native end-to-end tests

**Files:**
- Test: `tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs`

**Interfaces:**
- Consumes: `NativeCodecs`, `LibRawDecoder`, `WebPCodecPlugin` (Contracts).
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the tests (public API only)**

`tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs`:

```csharp
using Darkfoto.Engine;
using Darkfoto.Engine.Develop;
using Darkfoto.Engine.Documents;
using Darkfoto.Engine.Formats;
using Darkfoto.Engine.Formats.Export;
using Darkfoto.Engine.Primitives;
using Xunit;

namespace Darkfoto.Engine.Native.Tests;

/// <summary>The real decoders through the engine's public seams, as darkfoto registers them.</summary>
public sealed class NativeCodecsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.WithNativeCodecs());

    [Fact]
    public async Task TheRealArw_OpensIntoDevelopWithTheCamerasColour()
    {
        await using var engine = NewEngine();

        var opened = await engine.Documents.OpenRawAsync(NativeRawCorpus.RealSonyArwPath(), ct: Ct);

        var raw = Assert.IsType<RawFileSource>(opened.Document.CurrentRevision.Develop!.Source);
        Assert.Equal("Sony", raw.Camera.Make);
        Assert.Equal("ILCE-6400", raw.Camera.Model);
        Assert.Equal(ColorDepth.Bpc16, opened.Document.CurrentRevision.Depth);
        await engine.Documents.CloseAsync(opened.Document.Id);
    }

    [Fact]
    public async Task ARealWebP_OpensThroughThePlugin()
    {
        await using var engine = NewEngine();
        var size = new SizeI(48, 300);
        var pixels = new byte[size.Width * size.Height * 4];
        new Random(7).NextBytes(pixels);
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;
        using var ms = new MemoryStream();
        await WebPCodec.EncodeBgraAsync(pixels, size, new WebPOptions(true, 100), ms, Ct);
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.webp");
        await File.WriteAllBytesAsync(path, ms.ToArray(), Ct);
        try
        {
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(size, opened.Document.CurrentRevision.CanvasSize);
            Assert.Contains(engine.Documents.Codecs.All, d => d.Format == FileFormat.WebP && d.CanDecode);
            await engine.Documents.CloseAsync(opened.Document.Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheRegistry_ListsWhatTheBuildListedBefore()
    {
        var formats = NativeCodecs.Registry().All.Select(d => d.Format).ToArray();

        Assert.Equal(
            [
                FileFormat.Dfp,
                FileFormat.Jpeg,
                FileFormat.Png,
                FileFormat.Tiff,
                FileFormat.Bmp,
                FileFormat.Gif,
                FileFormat.WebP,
                FileFormat.Psd,
            ],
            formats
        );
    }
}
```

If `ColorDepth.Bpc16` is not the 16-bit member's name, or `OpenRawAsync`'s document reports depth elsewhere, use what `src/Darkfoto.Engine/Documents` declares; if `RawFileSource` is not in `Darkfoto.Engine.Develop`, fix the `using`.

- [ ] **Step 2: Run them**

Run: build, then `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe --filter-class Darkfoto.Engine.Native.Tests.NativeCodecsTests` (timeout 600 s). Expected: `failed: 0`.

- [ ] **Step 3: Commit**

```bash
git -C C:/Repositories/Personal/darkfoto add tests/Darkfoto.Engine.Native.Tests/NativeCodecsTests.cs
git -C C:/Repositories/Personal/darkfoto commit -m "test(native): open real raw and WebP files"
```

---

### Task 20: Phase 1a checkpoint

**Files:**
- Modify: `C:/Repositories/Personal/darkraise-framework/docs/superpowers/registers/2026-10-05-imaging-programme.md` (through `scripts/register`)

**Interfaces:**
- Consumes: every earlier task.
- Produces: the recorded checkpoint.

**Items:** 1

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Run every suite, one at a time**

From the darkfoto root, with free memory checked between runs (`pwsh -NoProfile -Command "(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory"`):
1. `dotnet build darkfoto.sln -c Release -v q -nologo` (timeout 900 s): 0 warnings, 0 errors.
2. The engine suite by namespace shard: list them with `tests/Darkfoto.Engine.Tests/bin/Release/net10.0/Darkfoto.Engine.Tests.exe --list-tests` and run each namespace with `--filter-namespace` (timeout 1800 s each; `Formats` alone). Record each shard's `total:`.
3. `tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe` (timeout 1200 s).
4. `tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe` (timeout 3600 s).
Expected: `failed: 0` everywhere. The engine total plus the native total equals v0.36's 2,726, minus the deleted `IccOracleTests` (25) and `IccFixtureGenerator` (1), plus every test this plan added; the report shows the arithmetic.

- [ ] **Step 2: Run the gates and the GUI checks**

`pwsh build/verify-aot.ps1`, `verify-format.ps1`, `verify-deps.ps1`, `verify-licenses.ps1`, `verify-register.ps1`, `verify-startup-path.ps1`, `verify-tolerances.ps1` (timeout 1800 s each): all pass. Then GUI checks standalone: `raw-opens`, `raw-reopen`, `develop-mode`, `develop-detail`, `develop-crop`, `develop-preset`, `crop-and-rotate` and `layer-mask` (timeout 600 s each): all pass.

Then the timing check of spec §5.1, against the pre-move build:

```bash
cd C:/Repositories/Personal
git -C darkfoto worktree add ../darkfoto-baseline efe773ef
cd darkfoto-baseline && dotnet publish tests/Darkfoto.Benchmarks/Darkfoto.Benchmarks.csproj -c Release -r win-x64 -o publish/dfverify
```

(timeout 1800 s for the publish)

(`verify-aot.ps1` has already published this branch's `publish/dfverify`.) Run three alternating pairs, baseline first, each from its own repository root so the two `artifacts/bench-report.json` files stay apart: `publish/dfverify/dfverify.exe bench develop.scrub develop.scrub.detail` in `C:/Repositories/Personal/darkfoto-baseline`, then the same in `C:/Repositories/Personal/darkfoto` (timeout 1800 s each). Record each run's P99 for both rows. Expected: for each row, this branch's median P99 is at most 1.05 × the baseline's median P99. Afterwards `git -C C:/Repositories/Personal/darkfoto worktree remove ../darkfoto-baseline --force`.

- [ ] **Step 3: Confirm the modder is untouched**

From `C:/Repositories/Personal/darkraise-modder`: `dotnet build src/DarkraiseModder/DarkraiseModder.csproj -c Debug -v q -nologo` (timeout 900 s) → 0 errors, then `powershell -File scripts/run-regression.ps1` (timeout 1800 s) → every suite PASS, SKIP-EXTERNAL or METRICS, none FAIL. (Phase 1a changes no framework code, so this only proves nothing leaked.)

- [ ] **Step 4: Record the checkpoint**

From the framework root, run
`bash C:/Users/Darkraise/.claude-alt/plugins/cache/darkraise/dr-superpowers/1.23.0/scripts/register set docs/superpowers/registers/2026-10-05-imaging-programme.md 1 planned --note "phase 1a (seams) complete at darkfoto $(git -C C:/Repositories/Personal/darkfoto rev-parse --short HEAD); plans for 1b-1d follow"`.
Then `dotnet build-server shutdown` in both repositories, and confirm no process this plan started is running.

- [ ] **Step 5: Commit the register**

```bash
git -C C:/Repositories/Personal/darkraise-framework add -f docs/superpowers/registers/2026-10-05-imaging-programme.md
git -C C:/Repositories/Personal/darkraise-framework commit -m "docs(imaging): record phase 1a"
```
