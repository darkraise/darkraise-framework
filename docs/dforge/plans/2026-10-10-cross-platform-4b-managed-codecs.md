# Cross-platform spec 4, plan 4b — managed codecs and portable file I/O Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make `Darkraise.Imaging` read and write PNG and read BMP with its own managed codecs on every OS, and save files atomically without `kernel32`, so that an engine with no Windows backend can open PNG and BMP, save a `.dfp` with its preview, recover it, copy to the clipboard and export PNG on Windows, Linux and macOS.

**Architecture:** A managed PNG codec (`Formats/Png/`: chunk reader, scanline filters, row converter, decoder, encoder) and a managed BMP reader (`Formats/Bmp/`) decode into the existing `IRasterSink` seam, so the size limits stay the sink's. Every engine-internal use of WIC for PNG and BMP (open and place, clipboard, `.dfp` and recovery previews, PNG export) is rerouted to them, after which the engine's own `WicFactory` disappears; WIC stays only behind `EngineOptions.SystemCodecs` for JPEG, TIFF and GIF. `AtomicFile` renames with `File.Replace`/`File.Move`, and one helper (`IoErrors`) classifies an `IOException` as disk-full or in-use from the `HResult` shape of the OS it runs on. Tests that need no Windows backend carry the trait `Category=Portable`, and a new CI job runs exactly those on Ubuntu and macOS.

**Tech Stack:** .NET 10 (`net10.0`), C# latest, `System.IO.Compression.ZLibStream`, xUnit v3 on Microsoft Testing Platform (`tools/test-imaging.sh`), WIC only as the Windows parity oracle, GitHub Actions, Git Bash.

**Spec:** docs/superpowers/specs/2026-10-09-cross-platform-4-portable-imaging-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the project's standing rule (CLAUDE.md: plans are executed subagent-driven via `/next-phase`); 4 of 19 tasks are heavy (Tasks 4, 12, 14 and 15).

**Plan review:** 2026-10-10 — dr-superpowers:judge-opus — executability 17 / coherence 18 / coverage 17 / assumptions 14 (round 1)

## Global Constraints

- Repositories: framework `FW` = `C:/Repositories/Personal/darkraise-framework`; darkfoto `DF` = `C:/Repositories/Personal/darkfoto`. Neither darkfoto nor darkraise-modder is edited by this plan; darkfoto only has its suites run (Tasks 1 and 19).
- Framework work happens on the in-place branch `feat/cross-platform-4b` in `FW` (Task 1 creates it). Never a git worktree: darkfoto builds against the `FW` path.
- Scratch directory `T` = `C:/Users/Darkraise/AppData/Local/Temp/cross-platform-4b`; ledger directory `L` = `FW/.superpowers/sdd/2026-10-10-cross-platform-4b-managed-codecs` (git-ignored). Shell state does not persist between Bash calls: start every Bash call that uses them with
  `T=C:/Users/Darkraise/AppData/Local/Temp/cross-platform-4b; L=C:/Repositories/Personal/darkraise-framework/.superpowers/sdd/2026-10-10-cross-platform-4b-managed-codecs; mkdir -p "$T" "$L"`.
- **The code in this plan was compiled and run before the plan was written** (Assumptions, first bullet): every new file, every diff and every script, in task order, with the tests each task names. Transcribe it exactly. If a build or a test disagrees with this plan, first suspect the transcription and compare your file with the plan's text; if they match and it still fails, stop and report BLOCKED with the output. Never change a codec's behaviour, a test's expected value or a diff's content to make something pass.
- A ```` ```diff ```` block is the exact change to make to the named file with the Edit tool: lines starting `-` are removed, lines starting `+` are added, the others are unchanged context that locates the change. Do not save it as a patch or run `git apply`. A context line may contain `—`, `→`, `§` or `×`; copy such a line from the file, not from the plan.
- What the engine does with a file WIC decoded does not change, with four intended exceptions that tests in this plan pin: a plain 16-bit greyscale PNG opens as `Bgra16` (C5); a PNG whose image data is truncated or corrupt is refused with `MalformedFileException`; a PNG's `eXIf` block is now read into the document's metadata; and a PNG's XMP packet is stored as written (WIC re-serialized it). Encoded PNG bytes change (same pixels); nothing else an export writes changes.
- `Darkraise.Imaging` and `Darkraise.Imaging.Tests` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: an unread parameter (CS9113), an unread private field or a range indexer passed as a span (CA1832) is a build error.
- Portable tests (C2): a test that carries `[Portable]` never calls `TestEngines.Create`, `TestEngines.Codecs`, `TestEngines.Text` or any `Wic*` or DirectWrite type, and creates its engine with `EngineRuntime.Create(new EngineOptions { ... })`.
- Build with `bash tools/build.sh <project>` (it deduplicates diagnostics and never filters). Run an engine namespace shard with `bash tools/test-imaging.sh <namespace>...` (Release, one process per namespace, children are separate shards) and the editor suite with `bash tools/test-imaging.sh --project editor`. Trust the test run over the build summary.
- Run one or more test classes, after a Release build, with `CLASSES`: from `FW`,
  `timeout 900 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": error " | sed -E 's/ \[[^]]*\]$//' | awk '!s[$0]++'; timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --no-ansi --filter-class <Full.Class.Name> [--filter-class <Another>] 2>&1 | grep -aE "^failed |^skipped |^\s+(total|failed|succeeded|skipped):|Expected|Actual"; dotnet build-server shutdown`.
  A build error prints first and the test lines then describe the previous binary: fix the build before reading them. "Run `CLASSES` for X and Y" in a step means this command with one `--filter-class` per class, each prefixed `Darkraise.Imaging.Tests.`.
- Long runs (the whole suite, more than four namespaces, the darkfoto App sequence, benchmarks) start as background Bash tasks with an explicit `timeout`, watched with the Monitor tool; never a `sleep` loop, never a watch mode.
- After every `dotnet build`, `dotnet run` or `dotnet test` outside the scripts: `dotnet build-server shutdown` in that directory. Before reporting a task done: `pwsh -NoProfile -File C:/Repositories/Personal/darkraise-framework/tools/orphans.ps1` lists no process you started. Kill only PIDs you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`.
- Tests never create a real window handle (CLAUDE.md).
- Line endings: `.cs` files are LF (`.gitattributes`); `.yml`, `.md`, `.json` and `.csproj` files are CRLF in the working tree; a file that starts with a UTF-8 BOM keeps it. Edit with the Edit tool. A Python script opens files with `encoding="utf-8", newline=""` for both reading and writing; never `sed -i` on a CRLF file.
- Save a script this plan gives with the Write tool, not a heredoc (long heredocs with mixed quotes break Git Bash). `fd` is not installed in Git Bash; use `rg --files` or `find`. `rg` is a shell function there, so it cannot follow `xargs`: pass it files with `$(...)`.
- Formatting: `csharpier format <files>` (the standalone CLI, never `dotnet csharpier`), width 130, on every `.cs` file the task created or changed, before its commit; the commit hook refuses unformatted files. The plan's code is already formatted, so the formatter should report nothing to change in a correctly transcribed file.
- Comments: only the ones the plan's code carries; never name a task, a register row or this plan in a comment.
- `docs/superpowers/` is git-ignored: this plan never adds a file there.
- Commits are local, conventional (`<type>(<scope>): <subject>`, 50 characters max). Never push; never merge.

## Contracts

- **C1 — Baseline file** `L/baseline.md` (Task 1; read by Task 19): sections `## Imaging suite` (the per-shard `<namespace> total N  failed M` lines `tools/test-imaging.sh` prints), `## Editor suite`, `## Benchmarks` (the `open.jpeg24` and `export.estimate` rows' measured values and targets, verbatim from `artifacts/imaging-bench-report.json`), `## darkfoto suites` (per-namespace `total:`/`failed:` lines of the App suite, and the summary lines of `Darkfoto.Engine.Native.Tests` and `Darkfoto.Verification.Tests`), `## PNG timing` (the `decode-ms`, `encode-ms` and `exported-bytes` lines of C10's harness), each with the commit it ran on.
- **C2 — Portable trait** (Task 2): `tests/Darkraise.Imaging.Tests/PortableAttribute.cs`, `namespace Darkraise.Imaging.Tests`, `public sealed class PortableAttribute : Attribute, ITraitAttribute` whose traits are `Category=Portable`. `[Portable]` goes on a test class or a test method; from any namespace under `Darkraise.Imaging.Tests` it resolves without a `using`.
- **C3 — I/O error classification** (Task 2), `src/Darkraise.Imaging/Formats/IoErrors.cs`, `namespace Darkraise.Imaging.Formats`, all internal:
  ```csharp
  internal enum IoFailure { Other, DiskFull, InUse }
  internal enum IoPlatform { Windows, Linux, Bsd }
  internal static class IoErrors
  {
      public static IoPlatform Current { get; }
      public static int DiskFullError { get; }                              // 0x70 on Windows, 28 elsewhere
      public static IoFailure Classify(IOException exception);              // by Current
      public static IoFailure Classify(int hResult, IoPlatform platform);
      public static int ToHResult(int nativeError);                         // by Current
      public static int ToHResult(int nativeError, IoPlatform platform);
  }
  ```
  Windows: the low 16 bits of the `HResult` are `0x70` or `0x27` (disk full) or `0x20` or `0x21` (in use), and `ToHResult` is `0x80070000 | error`. Linux and the rest (`Bsd`, which includes macOS): the whole `HResult` is the errno, 28 for disk full and 11 (Linux) or 35 (`Bsd`) for in use, and `ToHResult` is the errno itself.
- **C4 — AtomicFile and SessionLock** (Tasks 3 and 4): `AtomicFile.Replace(string finalPath, ReadOnlySpan<byte> bytes, AtomicWriteChannel channel, string? faultScope = null)` keeps its signature. A test arms a fault with `VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "save.temp-write@<scope>=<native error>:1" })` and disarms with `VerificationHooks.ResetForTests(new Dictionary<string, string?>())`; the injected `IOException` carries `IoErrors.ToHResult(<native error>)`. `AtomicFile` translates through `IoErrors.Classify`: `DiskFull` gives `DiskFullException`, `InUse` gives `FileInUseException`. `SessionLock.IsDead` treats `IoFailure.InUse` as the sharing violation it retries.
- **C5 — PNG codec** (Tasks 5 to 9), `src/Darkraise.Imaging/Formats/Png/`, `namespace Darkraise.Imaging.Formats.Png`, all internal:
  - `PngChunkReader.cs` (Task 5): `enum PngColorType : byte { Gray = 0, Rgb = 2, Palette = 3, GrayAlpha = 4, Rgba = 6 }`; `readonly record struct PngHeader(int Width, int Height, int BitDepth, PngColorType ColorType, bool Interlaced)` with `int Channels`, `int FilterUnit` and `int RowBytes(int width)`; `sealed class PngFile` with `required PngHeader Header`, `required IReadOnlyList<ReadOnlyMemory<byte>> ImageData` and `byte[]?` `Palette`, `Transparency`, `IccProfile`, `Exif`, `Xmp`; `static class PngChunkReader` with `ReadOnlySpan<byte> Signature`, `const int MaxMetadataBytes = 16 * 1024 * 1024` and `PngFile Read(ReadOnlyMemory<byte> file)`.
  - `PngFilters.cs` (Task 6): `const int Count = 5`, `void Unfilter(byte type, Span<byte> row, ReadOnlySpan<byte> previous, int unit)`, `void Filter(byte type, ReadOnlySpan<byte> row, ReadOnlySpan<byte> previous, int unit, Span<byte> residual)`, `void FilterBest(ReadOnlySpan<byte> row, ReadOnlySpan<byte> previous, int unit, Span<byte> output, Span<byte> scratch)` (`output` is one byte longer than `row`: the filter type, then the residuals), `byte Paeth(byte a, byte b, byte c)`.
  - `PngRowConverter.cs` (Task 7): `PngRowConverter(PngHeader header, byte[]? palette, byte[]? transparency)`, `TileFormat OutputFormat { get; }`, `void Convert(ReadOnlySpan<byte> row, int width, Span<byte> destination)`.
  - `PngDecoder.cs` (Task 8): `readonly record struct PngDecodeResult(byte[]? IccProfile, MetadataBlocks Blocks)`; `static PngDecodeResult PngDecoder.Decode(ReadOnlyMemory<byte> file, IRasterSink sink, CancellationToken ct)`.
  - `PngEncoder.cs` (Task 9): `static byte[] PngEncoder.Encode(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format)` — packed straight BGRA in (`Bgra8` or `Bgra16`), an RGBA PNG (colour type 6, 8 or 16 bits) out, no ancillary chunks, deterministic.
  - Rules the tests pin: a 16-bit image of any colour type decodes to `Bgra16`, everything else to `Bgra8`; a grey `tRNS` key match below 16 bits is transparent black `(0, 0, 0, 0)`, while a 16-bit grey or any RGB key match keeps its colour with alpha 0; a palette index past the palette is opaque black; every failure is a `MalformedFileException`; damaged metadata (`iCCP`, `eXIf`, XMP `iTXt`) is dropped, never a failure; orientation is always 1 (`eXIf` is stored, never baked).
- **C6 — BMP reader** (Task 10), `src/Darkraise.Imaging/Formats/Bmp/BmpDecoder.cs`, `namespace Darkraise.Imaging.Formats.Bmp`: `internal static class BmpDecoder` with `static void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)`; always `Bgra8`, orientation 1. Header sizes 12, 40, 52, 56, 108 and 124; `BI_RGB` at 1, 4, 8, 16, 24 and 32 bits, `BI_BITFIELDS` at 16 and 32, `BI_RLE8`, `BI_RLE4`. Alpha counts only for 32-bit `BI_BITFIELDS` with masks `0x00FF0000`, `0x0000FF00`, `0x000000FF`, `0xFF000000` and a 108 or 124-byte header.
- **C7 — Test fixtures** (Tasks 5, 8 and 10), all `internal static`, sharing no code with the codecs:
  - `tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.cs` (Task 5), `namespace Darkraise.Imaging.Tests.Formats.Png`, `partial class PngFixture`: `Signature`, `Chunk(string type, byte[] data)`, `ChunkWithBadCrc(type, data)`, `Ihdr(width, height, depth, colorType, interlaced = false, compression = 0, filter = 0, interlace = null)`, `Iend()`, `Zlib(byte[] raw)`, `Iccp(profile, name = "icc", method = 0)`, `ItxtXmp(packet, compressed = false, keyword = "XML:com.adobe.xmp")`, `File(params byte[][] chunks)`, `ChunkTypes(byte[] file)`.
  - `tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.Encode.cs` (Task 8), the other half of the same partial class: `Channels(colorType)`, `Encode(width, height, depth, colorType, interlaced, int[] samples, int? filter = null, byte[]? palette = null, byte[]? transparency = null, IEnumerable<byte[]>? extra = null, int idatChunks = 1)`, `Scanlines(width, height, depth, colorType, interlaced, samples, filter = null)`, `Samples(width, height, depth, colorType)`, `Palette(entries)`, `PaletteFor(colorType, depth)`, `Transparency(colorType, kind, samples, palette)`.
  - `tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpFixture.cs` (Task 10), `namespace Darkraise.Imaging.Tests.Formats.Bmp`: `Build(headerSize, width, height, bitCount, compression, byte[] pixels, byte[]? palette = null, uint[]? masks = null, int colorsUsed = 0)`, `Rows(width, height, bitCount, Func<int, int, uint> valueAt, bool topDown = false)`, `Palette(entries, entrySize)`.
  - `PngDecoderTests.EveryTypeDepthAndInterlace()` (`TheoryData<int, int, bool>`: colour type, depth, interlaced) and `PngDecoderTests.TransparencyVariants()` (`TheoryData<int, int, bool, string>`: the same plus `"key"`, `"partial"` or `"full"`), public static on Task 8's test class; Task 11's parity theories take their rows from them.
  - Existing helpers the tests use, all in `namespace Darkraise.Imaging.Tests.Formats`: `MemoryRasterSink` (`Size`, `Format`, `Pixels`, `RowsWritten`, `ExifOrientation`, `Pixel8At`, `Pixel16At`), `SyntheticImage`, `PngBuilder`, `BmpBuilder` and the test project's own `Crc32` (`Formats/WicTestImages.cs`), and `TestDocs.TwoLayerRgb8(px)` (`Formats/DocumentSerializerTests.cs`).
  - Because of the test namespace `Darkraise.Imaging.Tests.Formats.Png`, the simple name `Png` inside `namespace Darkraise.Imaging.Tests.Formats` means that namespace: the `Darkraise.Imaging.Testing.Png` class is written `Testing.Png` there (Task 5 fixes the three existing sites), and a test file there reaches the codec with `using Darkraise.Imaging.Formats.Png;` and the bare type name.
- **C8 — Constructors that lose their WIC argument:** `internal ClipboardCodec(TileStore store, ITextBackend? text)` (Task 13); `DfpWriter(TileStore store, ColorEngine color, ITextBackend? text)` and `DfpPreview.RenderPng(DocumentRevision revision, int maxEdge, CompositeSampler sampler, CancellationToken ct)` (Task 14); `internal ExportService(IImageCodecBackend? systemCodecs, ColorEngine color, ITextBackend? text)` (Task 15).
- **C9 — Order of removal:** Tasks 13 and 15 take the last users off `EngineRuntime`'s `WicFactory`; Task 14 leaves the `using (var wic = new WicFactory())` block in `DocumentManager.Save.cs` in place for the export line, and Task 15 removes it; only Task 17 deletes `EngineRuntime`'s `_wicFactory`, `_wicDecoder`, `FactoryLocked` and `WicDecoder`, and `WicEncoder.EncodePng`/`EncodeBmp`. `WicDecoder` itself stays: it decodes JPEG, TIFF and GIF, and it is the oracle of Task 11.
- **C10 — PNG timing harness** (Task 1, rerun by Task 19): the console project `T/pngtiming` (`pngtiming.csproj`, `Program.cs`), referencing `FW/src/Darkraise.Imaging/Darkraise.Imaging.csproj` and using only public API. It writes a 6000x4000 PNG, opens it and exports it as PNG three times, and prints `decode-ms <best>`, `encode-ms <best>` and `exported-bytes <n>`.
- **C11 — Parity rule** (Task 11): the Windows-only tests in `Formats/Png/PngWicParityTests.cs` and `Formats/Bmp/BmpWicParityTests.cs` compare the managed codecs with `new WicDecoder(factory).DecodeToSink(bytes, sink, ct, out icc)`. The intended differences are asserted there as rules (plain 16-bit grey; `samples/Darkraise.Win32UIDemo/Assets/solid.png`; the 52-byte BMP header and a palette cut short by the pixel offset). Any other difference stops the task BLOCKED with the variant or file name and the first differing byte, for the owner to rule on.

## Assumptions (evidence)

- Every code block of Tasks 2 to 18 was applied in task order to a scratch worktree at `9c569c7b` on 2026-10-10, with a Release build of `Darkraise.Imaging.Tests` after every task (17 builds, 0 errors); the diffs in this plan are those commits' diffs. At the final state: the whole engine suite ran through `tools/test-imaging.sh` with 3,468 tests in 32 shards and 0 failures (`Formats` 743, `Formats.Png` 347 and `Formats.Bmp` 78 including the WIC parity classes, root namespace 4); the `Category=Portable` subset ran 373 tests with 372 passed and 1 skipped (`/dev/full`, absent on Windows); `bash tools/build.sh` on the whole solution reported 0 errors; and `dotnet build ... -r linux-x64` of the test project succeeded. The red tests of Tasks 3, 12 and 15 were seen failing before their change. The editor suite, the benchmarks and the darkfoto suites were not run: Task 19 runs them. The production code of Tasks 2 and 5 to 10 is the code verified against WIC in `docs/superpowers/notes/2026-10-10-cross-platform-4b-code/` (447 comparisons), reformatted to width 130.
- Owner ruling 1 (2026-10-10): every 16-bit PNG opens as `Bgra16`, plain 16-bit grey included. Owner ruling 2: BMP gets a broad managed reader instead of spec §4.2's "DibV5 plus the file header"; clipboard `DibV5` is unchanged (`docs/superpowers/notes/2026-10-10-cross-platform-4b-plan-findings.md`).
- Spec errata, superseded by measurement (same note): §4.1 says 16-bit grey types 0 and 4 decode to `Bgra8`, but WIC reduces only plain 16-bit grey (ruling 1 overrides it anyway); §4.1 calls reading XMP `iTXt` new, but WIC already read it, re-serialized, and only `eXIf` is new (the managed decoder stores the packet as written); §4.2 is superseded by ruling 2.
- Spec §4.1 calls the WIC parity run "one-off"; this plan keeps it as permanent Windows tests (Task 11), because the comparison costs under a second and guards every later change to the codec.
- WIC zeroes the colour of a grey `tRNS` key match at depths 1 to 8, and honours BMP alpha only for the exact 32-bit B-G-R-A 8-8-8-8 bitfields layout with a 108 or 124-byte header (measured 2026-10-10, design note "Verified code and measurements"); the managed codecs do the same.
- `samples/Darkraise.Win32UIDemo/Assets/solid.png` is malformed (a 2x2 RGB header with 12-byte rows). WIC decodes it leniently; the managed decoder refuses it, and Task 11 asserts that. So spec §10 item 7 ("matches WIC on every PNG fixture") passes with this one recorded exception, which no owner ruling covers yet: register row 40 holds it for the owner, who may have the asset regenerated instead.
- The design note says nothing in `Darkraise.Imaging.Tests.Formats` uses the `Darkraise.Imaging.Testing.Png` class. Three sites do (`Formats/PreMoveDfp.cs:55-56`, `Formats/FlattenToRgba8Tests.cs:167`; build errors CS0234 in the scratch worktree, 2026-10-10); Task 5 qualifies them (C7).
- The design note's line numbers predate `9c569c7b` by one commit; every site named in this plan was re-read at `9c569c7b` on 2026-10-10 (`rg -n "WicFactory|WicEncoder|WicDecoder" src/Darkraise.Imaging -g '*.cs' -g '!**/Windows/**' -g '!**/Formats/Wic/**'`: 29 lines in 11 files, all removed by Tasks 12 to 17).
- `DiskFullException`'s free-byte figure comes from `new DriveInfo(Path.GetPathRoot(path))`, as `Recovery/StorageHygiene.cs:297` already reads it. For a UNC destination that throws `ArgumentException` and the figure reads 0, where `GetDiskFreeSpaceExW` reported the share's free space; the exception type and the save's outcome are unchanged.
- `File.Replace` throws `FileNotFoundException` when the destination does not exist, on Windows and on Unix (spec §4.3, checked against the .NET runtime sources in the spec's review; on Windows the scratch run's `Replace_WithNoDestination_CreatesTheFile` passed through that branch).
- Nothing in this plan has run on Linux or macOS, because this machine has neither: unverified — Task 18 adds the CI job that verifies it, Task 19 reports it as open, and register row 37 stays open until that job is green on a `feat/**` push, which is the owner's to make. What that job is the first to show: the Unix values of C3 (errno 28; 11 on Linux, 35 on macOS; the raw errno as the whole `HResult`) and `SessionLock` over `flock`; that `EngineRuntime.Create` starts with no backend off Windows; that the test host loads the Windows-annotated test assembly there and its module initialiser (`TestRecoveryRootInitializer`) runs; and that the pixel assertions of the portable tests hold on macOS arm64, whose kernels are AdvSimd (spec §6). The only local evidence is the `linux-x64` cross-build. A red job is a finding to bring back to the owner after the push.
- `PngEncoder` output depends on the runtime's zlib (`CompressionLevel.Optimal`). The ten `png*` hashes in `ExportGoldens.json` are therefore pinned to this machine's .NET runtime as well as its Windows build; `ExportGoldenTests` already skips on another Windows build, and a .NET servicing update that changes zlib output needs a re-record. No portable test compares encoded bytes across machines.
- PNG timing through C10's harness on 2026-10-10, under load, 6000x4000: WIC decode 409 ms and export 4,362 ms (39.4 MB); managed decode 593 ms and export 4,088 ms (42.3 MB). Task 19 records both runs; neither is gated (no benchmark row covers PNG).
- `tools/test-imaging.sh` shards by exact namespace, so the new tests in `Darkraise.Imaging.Tests.Formats.Png` and `.Formats.Bmp` are their own fast shards (`tools/test-imaging.sh:8`).
- `Assert.SkipUnless` and `Assert.SkipWhen` are already used in this suite (`TempHygieneTests`, `Formats/ExportGoldenTests.cs:110`), so a skipped fact is accepted there.
- No test asserted a PNG's XMP or `eXIf` before this plan, and the golden PNGs are read by `Darkraise.Imaging.Testing/Png.cs`, not by WIC (design note, "Verified code facts").
- darkfoto names none of the internal constructors this plan changes and does not use `CodecSource` (`rg -l "WicEncoder|WicFactory|ClipboardCodec\(|DfpWriter|CodecSource|EncodePng" DF/src DF/tests`, 2026-10-10: one comment in `tests/Darkfoto.GuiVerify/Checks/ExportAsDialogCheck.cs:39`), so it needs no edit.
- Register row 5 (portable Imaging) spans plans 4a, 4b and 4c and stays assigned to the spec until plan 4c finishes; this plan's own register row is 37, on Task 18.
- `plan-lint` warns that the Execution line is `subagent` with 4 of 19 tasks heavy: the project's standing rule (CLAUDE.md) decides it, as in plan 4a.
- `python` and `npx` are on the Git Bash path (`python --version`: 3.14.6; `npx --version`: 11.16.0; 2026-10-10); Tasks 13 to 15 run Python scripts and Task 18 validates YAML with `npx`.
- The Codex executor lane is off (`codex-gate usable=false reason=plugin-not-enabled review=false lane=false`, 2026-10-10), so no task carries an Executor line.

## Task index

1. Record the baseline
2. Classify I/O failures per OS
3. SessionLock and AtomicFile classify through IoErrors
4. AtomicFile renames and measures portably
5. The PNG chunk reader
6. The PNG scanline filters
7. The PNG row converter
8. The PNG decoder
9. The PNG encoder
10. The BMP reader
11. Parity with WIC
12. Open and place through the managed codecs
13. The clipboard through the managed PNG codec
14. Previews through the managed PNG encoder
15. PNG export through the managed encoder
16. PNG and BMP report as built-in
17. Remove the engine's WIC PNG and BMP paths
18. The portable CI job
19. Acceptance run

---

### Task 1: Record the baseline

**Files:**
- Create: `L/baseline.md`, `T/app-sequence.sh`, `T/pngtiming/pngtiming.csproj`, `T/pngtiming/Program.cs` (scratch and ledger files, none committed)

**Interfaces:**
- Consumes: none.
- Produces: C1, C10.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: Check both repositories and take the branch**

Run: `git -C C:/Repositories/Personal/darkraise-framework status --short; git -C C:/Repositories/Personal/darkraise-framework branch --show-current; git -C C:/Repositories/Personal/darkfoto status --short; git -C C:/Repositories/Personal/darkfoto branch --show-current`
Expected: no paths listed for either repository, the framework on `master` or `feat/cross-platform-4b`, darkfoto on `main`. If a repository is dirty or darkfoto is elsewhere, stop and report the branch and the paths.
If the framework is on `master`: `git -C C:/Repositories/Personal/darkraise-framework switch -c feat/cross-platform-4b`.

- [ ] **Step 2: Run the engine and editor suites**

Run as one background task watched with Monitor, from `FW`:
`timeout 10800 bash tools/test-imaging.sh > "$T/baseline-imaging.txt" 2>&1; timeout 3600 bash tools/test-imaging.sh --project editor > "$T/baseline-editor.txt" 2>&1`
Expected: both files end with the script's per-shard summary; note any failing test by name.

- [ ] **Step 3: Run the two benchmark rows**

Run as a background task: `timeout 3600 bash tools/bench-imaging.sh open.jpeg24 export.estimate > "$T/baseline-bench.txt" 2>&1`
Expected: the run ends with both rows reported; `artifacts/imaging-bench-report.json` holds them.

- [ ] **Step 4: Run the darkfoto suites**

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

From `DF`: `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'` — expected: prints nothing. Then run as a background task watched with Monitor:
`timeout 7200 bash "$T/app-sequence.sh" > "$T/baseline-darkfoto.txt" 2>&1; for s in Engine.Native Verification; do echo "== Darkfoto.$s.Tests"; timeout 1800 "C:/Repositories/Personal/darkfoto/tests/Darkfoto.$s.Tests/bin/Release/net10.0/Darkfoto.$s.Tests.exe" --no-ansi 2>&1 | grep -aE '^\s+(total|failed|skipped):|^failed '; done >> "$T/baseline-darkfoto.txt" 2>&1`
then `dotnet build-server shutdown` in `DF`.
Expected: one `== <namespace>` block per App namespace and one each for `Darkfoto.Engine.Native.Tests` and `Darkfoto.Verification.Tests`. Known flakes: `Darkfoto.App.Tests.Desktop` when Windows refuses the foreground, and `BenchmarkHarnessDevelopRawProfileScrubRowTests` under load; rerun either alone with `timeout 1800 C:/Repositories/Personal/darkfoto/tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace <ns>` and keep the alone-run's lines.

- [ ] **Step 5: Create the PNG timing harness and run it**

`$T/pngtiming/pngtiming.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NoWarn>$(NoWarn);CA1416</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="C:/Repositories/Personal/darkraise-framework/src/Darkraise.Imaging/Darkraise.Imaging.csproj" />
  </ItemGroup>
</Project>
```

`$T/pngtiming/Program.cs`:

```csharp
// Times a 24-megapixel PNG through the engine's public API: open (decode) and export (encode), best of three.
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Windows;

const int Width = 6000;
const int Height = 4000;

string dir = Path.Combine(Path.GetTempPath(), $"pngtiming-{Guid.NewGuid():N}");
Directory.CreateDirectory(dir);
string source = Path.Combine(dir, "source.png");
string exported = Path.Combine(dir, "exported.png");
File.WriteAllBytes(source, BuildPng());

var options = new EngineOptions { Gpu = GpuMode.Off, Recovery = new RecoveryOptions { Enabled = false } }.UseWindowsImaging();
await using (var engine = EngineRuntime.Create(options))
{
    var settings = new ExportSettings(
        FileFormat.Png,
        new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
        null,
        MetadataPolicy.StripAll,
        ExportColorMode.KeepWorkingProfile
    );
    long decode = long.MaxValue;
    long encode = long.MaxValue;
    for (int run = 0; run < 3; run++)
    {
        var clock = Stopwatch.StartNew();
        var document = (await engine.Documents.OpenAsync(source)).Document;
        decode = Math.Min(decode, clock.ElapsedMilliseconds);
        clock.Restart();
        await engine.Export.ExportAsync(document.CurrentRevision, exported, settings, null, CancellationToken.None);
        encode = Math.Min(encode, clock.ElapsedMilliseconds);
        await engine.Documents.CloseAsync(document.Id);
    }
    Console.WriteLine($"decode-ms {decode}");
    Console.WriteLine($"encode-ms {encode}");
    Console.WriteLine($"exported-bytes {new FileInfo(exported).Length}");
}
Directory.Delete(dir, recursive: true);

// A gradient with three bits of deterministic noise per channel, as an RGBA8 PNG with filter type 0.
static byte[] BuildPng()
{
    var raw = new byte[Height * (1 + (Width * 4))];
    uint state = 2463534242;
    int o = 0;
    for (int y = 0; y < Height; y++)
    {
        raw[o++] = 0;
        for (int x = 0; x < Width; x++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            raw[o++] = (byte)(((x + y) * 247 / (Width + Height)) + ((state >> 6) & 7));
            raw[o++] = (byte)((y * 247 / Height) + ((state >> 3) & 7));
            raw[o++] = (byte)((x * 247 / Width) + (state & 7));
            raw[o++] = 255;
        }
    }
    using var compressed = new MemoryStream();
    using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        zlib.Write(raw);

    using var file = new MemoryStream();
    file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    var header = new byte[13];
    BinaryPrimitives.WriteInt32BigEndian(header, Width);
    BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
    header[8] = 8;
    header[9] = 6;
    WriteChunk(file, "IHDR"u8, header);
    WriteChunk(file, "IDAT"u8, compressed.ToArray());
    WriteChunk(file, "IEND"u8, []);
    return file.ToArray();
}

static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
{
    Span<byte> word = stackalloc byte[4];
    BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
    output.Write(word);
    output.Write(type);
    output.Write(data);
    BinaryPrimitives.WriteUInt32BigEndian(word, Crc(data, Crc(type, 0xFFFFFFFF)) ^ 0xFFFFFFFF);
    output.Write(word);
}

static uint Crc(ReadOnlySpan<byte> bytes, uint crc)
{
    foreach (byte b in bytes)
    {
        crc ^= b;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
    }
    return crc;
}
```

Run from `$T/pngtiming`: `timeout 900 dotnet run -c Release 2>&1 | grep -E "^(decode-ms|encode-ms|exported-bytes) " | tee "$T/baseline-png.txt"; dotnet build-server shutdown`
Expected: three lines, `decode-ms`, `encode-ms` and `exported-bytes`, each with a number (on the reference machine roughly 400, 4,400 and 39,000,000). If the build fails, report the error; do not change the engine.

- [ ] **Step 6: Write the baseline file**

Write `L/baseline.md` with the five sections of C1, copying lines verbatim from the scratch files of Steps 2 to 5 and naming the framework and darkfoto commits (`git rev-parse --short HEAD` in each). Then `pwsh -NoProfile -File tools/orphans.ps1`: no process you started. Nothing to commit.

---

### Task 2: Classify I/O failures per OS

**Files:**
- Create: `src/Darkraise.Imaging/Formats/IoErrors.cs`, `tests/Darkraise.Imaging.Tests/PortableAttribute.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/IoErrorsTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: C2, C3.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the trait attribute and the failing tests**

`tests/Darkraise.Imaging.Tests/PortableAttribute.cs`:

```csharp
using Xunit.v3;

namespace Darkraise.Imaging.Tests;

// Marks a test that also runs on Linux and macOS: it creates its engine with EngineRuntime.Create and no
// Windows backend, and names no WIC or DirectWrite type. The portable CI job runs exactly the tests that
// carry this trait.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PortableAttribute : Attribute, ITraitAttribute
{
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "Portable")];
}
```

`tests/Darkraise.Imaging.Tests/Formats/IoErrorsTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

[Portable]
public sealed class IoErrorsTests
{
    [Theory]
    [InlineData("Windows", unchecked((int)0x80070070), "DiskFull")]
    [InlineData("Windows", unchecked((int)0x80070027), "DiskFull")]
    [InlineData("Windows", unchecked((int)0x80070020), "InUse")]
    [InlineData("Windows", unchecked((int)0x80070021), "InUse")]
    [InlineData("Windows", unchecked((int)0x80070005), "Other")]
    [InlineData("Windows", 28, "Other")]
    [InlineData("Linux", 28, "DiskFull")]
    [InlineData("Linux", 11, "InUse")]
    [InlineData("Linux", 35, "Other")]
    [InlineData("Linux", unchecked((int)0x80070070), "Other")]
    [InlineData("Bsd", 28, "DiskFull")]
    [InlineData("Bsd", 35, "InUse")]
    [InlineData("Bsd", 11, "Other")]
    public void Classify_ReadsTheHResultTheWayThePlatformWritesIt(string platform, int hResult, string expected) =>
        Assert.Equal(Enum.Parse<IoFailure>(expected), IoErrors.Classify(hResult, Enum.Parse<IoPlatform>(platform)));

    [Theory]
    [InlineData("Windows", 0x70, "DiskFull")]
    [InlineData("Windows", 0x27, "DiskFull")]
    [InlineData("Windows", 0x20, "InUse")]
    [InlineData("Linux", 28, "DiskFull")]
    [InlineData("Linux", 11, "InUse")]
    [InlineData("Bsd", 35, "InUse")]
    public void ToHResult_GivesTheShapeClassifyReads(string platform, int nativeError, string expected)
    {
        var os = Enum.Parse<IoPlatform>(platform);

        Assert.Equal(Enum.Parse<IoFailure>(expected), IoErrors.Classify(IoErrors.ToHResult(nativeError, os), os));
    }

    [Fact]
    public void ToHResult_WrapsAWin32Error_AndLeavesAnErrnoBare()
    {
        Assert.Equal(unchecked((int)0x80070070), IoErrors.ToHResult(0x70, IoPlatform.Windows));
        Assert.Equal(28, IoErrors.ToHResult(28, IoPlatform.Linux));
        Assert.Equal(28, IoErrors.ToHResult(28, IoPlatform.Bsd));
    }

    [Fact]
    public void DiskFullError_ClassifiesAsDiskFull_OnThisOs()
    {
        var injected = new IOException("injected", IoErrors.ToHResult(IoErrors.DiskFullError));

        Assert.Equal(IoFailure.DiskFull, IoErrors.Classify(injected));
    }

    // The real thing, on whichever OS runs the test: a second exclusive open of a held file.
    [Fact]
    public void ASecondExclusiveOpen_ClassifiesAsInUse()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-ioerrors-{Guid.NewGuid():N}.lock");
        try
        {
            using var first = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

            var ex = Assert.ThrowsAny<IOException>(() =>
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None).Dispose()
            );

            Assert.Equal(IoFailure.InUse, IoErrors.Classify(ex));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AWriteToAFullDevice_ClassifiesAsDiskFull()
    {
        Assert.SkipUnless(File.Exists("/dev/full"), "this OS has no /dev/full");

        var ex = Assert.ThrowsAny<IOException>(() =>
        {
            using var full = new FileStream("/dev/full", FileMode.Open, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
            full.Write([1, 2, 3, 4]);
            full.Flush();
        });

        Assert.Equal(IoFailure.DiskFull, IoErrors.Classify(ex));
    }
}
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with CS0103 or CS0246 errors naming `IoErrors`, `IoFailure` and `IoPlatform`.

- [ ] **Step 3: Write the classifier**

`src/Darkraise.Imaging/Formats/IoErrors.cs`:

```csharp
namespace Darkraise.Imaging.Formats;

internal enum IoFailure
{
    Other,
    DiskFull,
    InUse,
}

internal enum IoPlatform
{
    Windows,
    Linux,
    Bsd,
}

// What an IOException means, per OS. Windows puts the Win32 error in the low 16 bits of an 0x8007xxxx
// HResult. On Unix .NET builds the IOException with the raw errno as its whole HResult, and FileShare.None is
// an flock whose conflict surfaces as EWOULDBLOCK (11 on Linux, 35 on macOS and the BSDs).
internal static class IoErrors
{
    private const int WindowsSharingViolation = 0x20;
    private const int WindowsLockViolation = 0x21;
    private const int WindowsHandleDiskFull = 0x27;
    private const int WindowsDiskFull = 0x70;
    private const int UnixNoSpace = 28;
    private const int LinuxWouldBlock = 11;
    private const int BsdWouldBlock = 35;

    public static IoPlatform Current { get; } =
        OperatingSystem.IsWindows() ? IoPlatform.Windows
        : OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() ? IoPlatform.Linux
        : IoPlatform.Bsd;

    /// <summary>The native disk-full error of this OS, in the form a fault injection names it.</summary>
    public static int DiskFullError => Current == IoPlatform.Windows ? WindowsDiskFull : UnixNoSpace;

    public static IoFailure Classify(IOException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Classify(exception.HResult, Current);
    }

    public static IoFailure Classify(int hResult, IoPlatform platform)
    {
        if (platform == IoPlatform.Windows)
        {
            return (hResult & 0xFFFF) switch
            {
                WindowsDiskFull or WindowsHandleDiskFull => IoFailure.DiskFull,
                WindowsSharingViolation or WindowsLockViolation => IoFailure.InUse,
                _ => IoFailure.Other,
            };
        }
        if (hResult == UnixNoSpace)
            return IoFailure.DiskFull;
        int wouldBlock = platform == IoPlatform.Linux ? LinuxWouldBlock : BsdWouldBlock;
        return hResult == wouldBlock ? IoFailure.InUse : IoFailure.Other;
    }

    /// <summary>The HResult this OS gives an IOException for <paramref name="nativeError"/>.</summary>
    public static int ToHResult(int nativeError) => ToHResult(nativeError, Current);

    public static int ToHResult(int nativeError, IoPlatform platform) =>
        platform == IoPlatform.Windows ? unchecked((int)(0x80070000u | ((uint)nativeError & 0xFFFFu))) : nativeError;
}
```

- [ ] **Step 4: Run the tests**

Run `CLASSES` for `Formats.IoErrorsTests`.
Expected: `total: 23`, `failed: 0`, `skipped: 1` (`AWriteToAFullDevice_ClassifiesAsDiskFull`: Windows has no `/dev/full`; it runs on Linux in Task 18's job).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/IoErrors.cs tests/Darkraise.Imaging.Tests/PortableAttribute.cs tests/Darkraise.Imaging.Tests/Formats/IoErrorsTests.cs
git add src/Darkraise.Imaging/Formats/IoErrors.cs tests/Darkraise.Imaging.Tests/PortableAttribute.cs tests/Darkraise.Imaging.Tests/Formats/IoErrorsTests.cs
git commit -m "feat(imaging): classify I/O failures per OS"
```

---

### Task 3: SessionLock and AtomicFile classify through IoErrors

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/AtomicFile.cs`, `src/Darkraise.Imaging/Recovery/SessionLock.cs`, `tests/Darkraise.Imaging.Tests/Recovery/RelaunchTests.cs` (four `[Portable]` lines)
- Test: `tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs` (new)

**Interfaces:**
- Consumes: C2, C3.
- Produces: C4 (the classification half).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs`:

```csharp
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// AtomicFile on its own, below the save and export paths that FaultInjectionTests drives. Every call passes
// a fresh fault scope, so an injection armed here can only be consumed here.
[Collection("VerificationHooks")]
public sealed class AtomicFileTests
{
    private static readonly byte[] New = [9, 8, 7, 6, 5];

    private static string NewPath() => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-atomic-{Guid.NewGuid():N}.bin");

    private static string NewScope() => Guid.NewGuid().ToString("N");

    private static string[] TempsOf(string path) =>
        Directory.GetFiles(Path.GetDirectoryName(path)!, $"{Path.GetFileName(path)}.tmp-*");

    private static void Arm(string scope, int nativeError) =>
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{scope}={nativeError}:1" }
        );

    private static void Disarm() => VerificationHooks.ResetForTests(new Dictionary<string, string?>());

    // ERROR_HANDLE_DISK_FULL (39): the second Windows code for a full disk, which the classifier adds.
    [Fact]
    public void Replace_OnInjectedHandleDiskFull_ThrowsDiskFull()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "39 is a Windows error code");
        string path = NewPath();
        string scope = NewScope();
        Arm(scope, 39);
        try
        {
            Assert.Throws<DiskFullException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, scope));

            Assert.False(File.Exists(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            Disarm();
            File.Delete(path);
        }
    }
}
```

- [ ] **Step 2: Run it to see it fail**

Run `CLASSES` for `Formats.AtomicFileTests`.
Expected: `failed: 1` — `Replace_OnInjectedHandleDiskFull_ThrowsDiskFull` with `Expected: typeof(Darkraise.Imaging.DiskFullException)`, `Actual: typeof(System.IO.IOException)`: today only `0x70` counts as a full disk.

- [ ] **Step 3: AtomicFile translates through the classifier**

In `src/Darkraise.Imaging/Formats/AtomicFile.cs` (the two `kernel32` imports and `Rename` stay as they are; Task 4 replaces them):

```diff
@@ -30,10 +30,6 @@ internal sealed record AtomicWriteChannel(string TempWrite, string TempWritten,
 
 internal static partial class AtomicFile
 {
-    private const int ErrorSharingViolation = 0x20;
-    private const int ErrorLockViolation = 0x21;
-    private const int ErrorDiskFull = 0x70;
-
     private const uint MoveFileReplaceExisting = 0x1;
     private const uint MoveFileWriteThrough = 0x8;
 
@@ -72,7 +68,7 @@ internal static partial class AtomicFile
         // id lets two writers consume each other's Nth injection across threads (phantom disk-full on one,
         // a lost hit on the other).
         if (VerificationHooks.FaultPoint(channel.TempWrite, faultScope, out int err))
-            throw new IOException($"Injected {channel.TempWrite} fault", MakeHResult(err));
+            throw new IOException($"Injected {channel.TempWrite} fault", IoErrors.ToHResult(err));
         fs.Write(bytes);
         fs.Flush(flushToDisk: true); // FlushFileBuffers: bytes are physically committed before the checkpoint
     }
@@ -87,20 +83,18 @@ internal static partial class AtomicFile
         if (!MoveFileEx(tmp, finalPath, MoveFileReplaceExisting | MoveFileWriteThrough))
         {
             int error = Marshal.GetLastWin32Error();
-            throw new IOException($"MoveFileEx failed with Win32 error {error}.", MakeHResult(error));
+            throw new IOException($"MoveFileEx failed with Win32 error {error}.", IoErrors.ToHResult(error));
         }
     }
 
     private static Exception Translate(Exception ex, string finalPath, long neededBytes) =>
         ex switch
         {
-            IOException io when (io.HResult & 0xFFFF) == ErrorDiskFull => new DiskFullException(
+            IOException io when IoErrors.Classify(io) == IoFailure.DiskFull => new DiskFullException(
                 FreeBytes(finalPath),
                 neededBytes
             ),
-            IOException io when (io.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation => new FileInUseException(
-                finalPath
-            ),
+            IOException io when IoErrors.Classify(io) == IoFailure.InUse => new FileInUseException(finalPath),
             UnauthorizedAccessException => new ReadOnlyDestinationException(finalPath),
             _ => ex,
         };
@@ -121,8 +115,6 @@ internal static partial class AtomicFile
         catch (UnauthorizedAccessException) { }
     }
 
-    private static int MakeHResult(int win32Error) => unchecked((int)(0x80070000u | (uint)win32Error));
-
     [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
     [return: MarshalAs(UnmanagedType.Bool)]
     private static partial bool MoveFileEx(string existingFileName, string newFileName, uint flags);
```

- [ ] **Step 4: SessionLock asks the classifier**

In `src/Darkraise.Imaging/Recovery/SessionLock.cs`:

```diff
@@ -1,3 +1,5 @@
+using Darkraise.Imaging.Formats;
+
 namespace Darkraise.Imaging.Recovery;
 
 // Session liveness marker (doc 11 §Recovery-on-relaunch flow step 1, Task 20). Held open exclusively for
@@ -10,6 +12,12 @@ namespace Darkraise.Imaging.Recovery;
 // becomes openable again the instant the process is gone. That is exactly what makes IsDead authoritative
 // rather than a heuristic: "openable exclusively" and "no live holder" are the same fact on this platform,
 // for both a crash and a clean shutdown (which reaches the same state by disposing the handle instead).
+/// <summary>The session liveness marker: a lock file its engine holds open exclusively for as long as it lives.</summary>
+/// <remarks>
+/// On Linux and macOS .NET implements <see cref="FileShare.None"/> with an advisory <c>flock</c>, and skips it
+/// when <c>DOTNET_SYSTEM_IO_DISABLEFILELOCKING</c> is set or the filesystem does not support locks. There
+/// <see cref="IsDead"/> reads a live session as dead.
+/// </remarks>
 internal sealed class SessionLock : IDisposable
 {
     private readonly FileStream _stream;
@@ -47,12 +55,6 @@ internal sealed class SessionLock : IDisposable
         }
     }
 
-    // Windows surfaces a FileShare.None open conflict as an IOException whose low-16-bit HResult is
-    // ERROR_SHARING_VIOLATION (or ERROR_LOCK_VIOLATION for a byte-range lock) — matched the same way
-    // AtomicFile.Translate distinguishes an in-use destination from any other I/O failure.
-    private const int ErrorSharingViolation = 0x20;
-    private const int ErrorLockViolation = 0x21;
-
     // A sharing violation on the probe has two possible sources that must be told apart, and elapsed time
     // is the only discriminator. A REAL live session holds its session.lock open (FileShare.None) for the
     // whole session lifetime, so its lock keeps violating no matter how long we wait. A TRANSIENT collision
@@ -106,8 +108,8 @@ internal sealed class SessionLock : IDisposable
         }
     }
 
-    private static bool IsSharingViolation(IOException ex) =>
-        (ex.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation;
+    // A FileShare.None open conflict, which each OS reports its own way (IoErrors).
+    private static bool IsSharingViolation(IOException ex) => IoErrors.Classify(ex) == IoFailure.InUse;
 
     public void Dispose() => _stream.Dispose();
 }
```

- [ ] **Step 5: Mark the four SessionLock facts portable**

In `tests/Darkraise.Imaging.Tests/Recovery/RelaunchTests.cs`, add a `[Portable]` line directly under the `[Fact]` line of exactly these four facts, and of no other: `SessionLock_IsDead_FalseWhileHeld_TrueAfterRelease`, `IsDead_TransientHolderReleasesQuickly_ReadsDead`, `IsDead_PersistentHolder_ReadsAlive`, `SessionLock_Acquire_ReCreatesSessionDir_DeletedBeforeAcquire`. The first one then reads:

```csharp
    [Fact]
    [Portable]
    public void SessionLock_IsDead_FalseWhileHeld_TrueAfterRelease()
```

- [ ] **Step 6: Run the tests**

Run `CLASSES` for `Formats.AtomicFileTests`, `Formats.FaultInjectionTests` and `Recovery.RelaunchTests`.
Expected: `total: 13`, `failed: 0` (the new fact, the five facts that already prove a locked or full destination is reported, and the seven relaunch facts).

- [ ] **Step 7: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/AtomicFile.cs src/Darkraise.Imaging/Recovery/SessionLock.cs tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs tests/Darkraise.Imaging.Tests/Recovery/RelaunchTests.cs
git add src/Darkraise.Imaging/Formats/AtomicFile.cs src/Darkraise.Imaging/Recovery/SessionLock.cs tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs tests/Darkraise.Imaging.Tests/Recovery/RelaunchTests.cs
git commit -m "refactor(imaging): classify lock and save errors"
```

---

### Task 4: AtomicFile renames and measures portably

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/AtomicFile.cs`, `tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs:21`
- Test: `tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs` (replaced by its full version)

**Interfaces:**
- Consumes: C2, C3, C4.
- Produces: C4 (the portable rename).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 3 = 5

- [ ] **Step 1: Pin today's behaviour and forbid kernel32**

Replace the whole of `tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs` with this (Task 3's fact is kept; four facts are new):

```csharp
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// AtomicFile on its own, below the save and export paths that FaultInjectionTests drives. Every call passes
// a fresh fault scope, so an injection armed here can only be consumed here.
[Collection("VerificationHooks")]
public sealed class AtomicFileTests
{
    private static readonly byte[] Old = [1, 2, 3, 4];
    private static readonly byte[] New = [9, 8, 7, 6, 5];

    private static string NewPath() => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-atomic-{Guid.NewGuid():N}.bin");

    private static string NewScope() => Guid.NewGuid().ToString("N");

    private static string[] TempsOf(string path) =>
        Directory.GetFiles(Path.GetDirectoryName(path)!, $"{Path.GetFileName(path)}.tmp-*");

    private static void Arm(string scope, int nativeError) =>
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{scope}={nativeError}:1" }
        );

    private static void Disarm() => VerificationHooks.ResetForTests(new Dictionary<string, string?>());

    [Fact]
    [Portable]
    public void Replace_WithNoDestination_CreatesTheFile()
    {
        string path = NewPath();
        try
        {
            AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope());

            Assert.Equal(New, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Portable]
    public void Replace_OverAnExistingFile_SwapsTheBytes()
    {
        string path = NewPath();
        File.WriteAllBytes(path, Old);
        try
        {
            AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope());

            Assert.Equal(New, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Portable]
    public void Replace_OnInjectedDiskFull_ThrowsDiskFull_AndLeavesTheOldFile()
    {
        string path = NewPath();
        string scope = NewScope();
        File.WriteAllBytes(path, Old);
        Arm(scope, IoErrors.DiskFullError);
        try
        {
            Assert.Throws<DiskFullException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, scope));

            Assert.Equal(Old, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            Disarm();
            File.Delete(path);
        }
    }

    // ERROR_HANDLE_DISK_FULL (39): the second Windows code for a full disk, which the classifier adds.
    [Fact]
    public void Replace_OnInjectedHandleDiskFull_ThrowsDiskFull()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "39 is a Windows error code");
        string path = NewPath();
        string scope = NewScope();
        Arm(scope, 39);
        try
        {
            Assert.Throws<DiskFullException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, scope));

            Assert.False(File.Exists(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            Disarm();
            File.Delete(path);
        }
    }

    [Fact]
    public void Replace_OverAFileHeldExclusively_ThrowsFileInUse_AndLeavesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a Unix rename ignores the advisory lock on its destination");
        string path = NewPath();
        File.WriteAllBytes(path, Old);
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<FileInUseException>(() => AtomicFile.Replace(path, New, AtomicWriteChannel.Save, NewScope()));

            Assert.Equal(Old, File.ReadAllBytes(path));
            Assert.Empty(TempsOf(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
```

In `tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs`:

```diff
@@ -18,7 +18,7 @@ public sealed class ImagingAssemblyTests
     private static readonly string[] AllowedGrants = ["Darkraise.Imaging.Testing", "Darkraise.Imaging.Tests"];
 
     // D-IM2: Windows system libraries only, never a third-party native library.
-    private static readonly string[] AllowedNativeLibraries = ["dwrite", "kernel32", "ole32", "shlwapi"];
+    private static readonly string[] AllowedNativeLibraries = ["dwrite", "ole32", "shlwapi"];
 
     // D-IM7
     [Fact]
```

- [ ] **Step 2: Run to see the one failure**

Run `CLASSES` for `Formats.AtomicFileTests` and `Architecture.ImagingAssemblyTests`.
Expected: `failed: 1` — `ImagingAssemblyTests.CallsOnlyWindowsSystemLibraries` (it finds `KERNEL32`). The five `AtomicFileTests` facts pass already: they pin the behaviour the rewrite must keep.

- [ ] **Step 3: Rename and measure without native calls**

In `src/Darkraise.Imaging/Formats/AtomicFile.cs`:

```diff
@@ -1,4 +1,3 @@
-using System.Runtime.InteropServices;
 using Darkraise.Imaging;
 using Darkraise.Imaging.Diagnostics;
 
@@ -28,11 +27,15 @@ internal sealed record AtomicWriteChannel(string TempWrite, string TempWritten,
         new($"{prefix}.temp-write", $"{prefix}.temp-written", $"{prefix}.pre-rename");
 }
 
-internal static partial class AtomicFile
+/// <summary>Replaces a file with new bytes so that a reader sees the old file or the new one, never a torn one.</summary>
+/// <remarks>
+/// The bytes are flushed to a temporary file beside the destination, which is then renamed over it; the rename
+/// is atomic on every supported OS. The rename itself is not flushed, because .NET has no portable directory
+/// flush: a power cut right after a save can leave the previous version, on Windows when the destination did
+/// not exist yet and on Linux and macOS always.
+/// </remarks>
+internal static class AtomicFile
 {
-    private const uint MoveFileReplaceExisting = 0x1;
-    private const uint MoveFileWriteThrough = 0x8;
-
     // channel is required rather than defaulted: a new caller silently inheriting the document-save ids is
     // exactly the collision this parameter exists to prevent.
     // faultScope identifies WHICH writer this is (an engine session, a recovery document), so an armed fault
@@ -73,17 +76,16 @@ internal static partial class AtomicFile
         fs.Flush(flushToDisk: true); // FlushFileBuffers: bytes are physically committed before the checkpoint
     }
 
+    // File.Replace needs a destination to replace; without one, or if it vanished meanwhile, a plain move does.
     private static void Rename(string tmp, string finalPath)
     {
-        if (File.Exists(finalPath))
+        try
         {
             File.Replace(tmp, finalPath, destinationBackupFileName: null);
-            return;
         }
-        if (!MoveFileEx(tmp, finalPath, MoveFileReplaceExisting | MoveFileWriteThrough))
+        catch (FileNotFoundException)
         {
-            int error = Marshal.GetLastWin32Error();
-            throw new IOException($"MoveFileEx failed with Win32 error {error}.", IoErrors.ToHResult(error));
+            File.Move(tmp, finalPath, overwrite: true);
         }
     }
 
@@ -101,8 +103,14 @@ internal static partial class AtomicFile
 
     private static long FreeBytes(string finalPath)
     {
-        string dir = Path.GetDirectoryName(finalPath)!;
-        return GetDiskFreeSpaceEx(dir, out ulong freeAvailable, out _, out _) ? (long)freeAvailable : 0;
+        try
+        {
+            return new DriveInfo(Path.GetPathRoot(finalPath)!).AvailableFreeSpace;
+        }
+        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
+        {
+            return 0;
+        }
     }
 
     private static void SafeDelete(string path)
@@ -114,22 +122,4 @@ internal static partial class AtomicFile
         catch (IOException) { }
         catch (UnauthorizedAccessException) { }
     }
-
-    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
-    [return: MarshalAs(UnmanagedType.Bool)]
-    private static partial bool MoveFileEx(string existingFileName, string newFileName, uint flags);
-
-    [LibraryImport(
-        "kernel32.dll",
-        EntryPoint = "GetDiskFreeSpaceExW",
-        StringMarshalling = StringMarshalling.Utf16,
-        SetLastError = true
-    )]
-    [return: MarshalAs(UnmanagedType.Bool)]
-    private static partial bool GetDiskFreeSpaceEx(
-        string directoryName,
-        out ulong freeBytesAvailable,
-        out ulong totalBytes,
-        out ulong totalFreeBytes
-    );
 }
```

After the change the file contains no `[LibraryImport]`, no `Marshal` and no `partial`.

- [ ] **Step 4: Run the tests**

Run `CLASSES` for `Formats.AtomicFileTests`, `Formats.FaultInjectionTests`, `Formats.AtomicSaveTests` and `Architecture.ImagingAssemblyTests`, then `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Recovery`.
Expected: `failed: 0` everywhere (the held-destination and read-only facts of `FaultInjectionTests` prove `File.Replace` still reports a locked or read-only destination the same way).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/AtomicFile.cs tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git add src/Darkraise.Imaging/Formats/AtomicFile.cs tests/Darkraise.Imaging.Tests/Formats/AtomicFileTests.cs tests/Darkraise.Imaging.Tests/Architecture/ImagingAssemblyTests.cs
git commit -m "refactor(imaging): make atomic saves portable"
```

---

### Task 5: The PNG chunk reader

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Png/PngChunkReader.cs`, `tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.cs`
- Modify: `tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs:55-56`, `tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs:167`
- Test: `tests/Darkraise.Imaging.Tests/Formats/Png/PngChunkReaderTests.cs`

**Interfaces:**
- Consumes: C2.
- Produces: C5 (`PngChunkReader.cs`), C7 (`PngFixture.cs` and the `Testing.Png` rule).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the fixture and the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.cs`:

```csharp
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Imaging.Tests.Formats.Png;

// Builds PNG files chunk by chunk for the managed codec's tests. It shares no code with the codec: the CRC is
// the test project's own (Formats/WicTestImages.cs).
internal static partial class PngFixture
{
    public static byte[] Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] Chunk(string type, byte[] data) => Chunk(type, data, corruptCrc: false);

    public static byte[] ChunkWithBadCrc(string type, byte[] data) => Chunk(type, data, corruptCrc: true);

    private static byte[] Chunk(string type, byte[] data, bool corruptCrc)
    {
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        typeBytes.CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        uint crc = Crc32.Compute(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), corruptCrc ? crc ^ 1 : crc);
        return chunk;
    }

    // `interlace` overrides the byte `interlaced` would write, for headers that declare an unknown method.
    public static byte[] Ihdr(
        int width,
        int height,
        int depth,
        int colorType,
        bool interlaced = false,
        byte compression = 0,
        byte filter = 0,
        byte? interlace = null
    )
    {
        var data = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(data, width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), height);
        data[8] = (byte)depth;
        data[9] = (byte)colorType;
        data[10] = compression;
        data[11] = filter;
        data[12] = interlace ?? (byte)(interlaced ? 1 : 0);
        return Chunk("IHDR", data);
    }

    public static byte[] Iend() => Chunk("IEND", []);

    public static byte[] Zlib(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw);
        return output.ToArray();
    }

    // Profile name, NUL, compression method, then the zlib-compressed profile.
    public static byte[] Iccp(byte[] profile, string name = "icc", byte method = 0) =>
        Chunk("iCCP", [.. Encoding.ASCII.GetBytes(name), 0, method, .. Zlib(profile)]);

    // Keyword, NUL, compression flag, compression method, an empty language tag and an empty translated
    // keyword (one NUL each), then the packet.
    public static byte[] ItxtXmp(byte[] packet, bool compressed = false, string keyword = "XML:com.adobe.xmp") =>
        Chunk(
            "iTXt",
            [.. Encoding.ASCII.GetBytes(keyword), 0, (byte)(compressed ? 1 : 0), 0, 0, 0, .. compressed ? Zlib(packet) : packet]
        );

    public static byte[] File(params byte[][] chunks) => [.. Signature, .. chunks.SelectMany(c => c)];

    public static string[] ChunkTypes(byte[] file)
    {
        var types = new List<string>();
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            types.Add(Encoding.ASCII.GetString(file, pos + 4, 4));
            pos += 12 + length;
        }
        return [.. types];
    }
}
```

`tests/Darkraise.Imaging.Tests/Formats/Png/PngChunkReaderTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Png;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Portable]
public sealed class PngChunkReaderTests
{
    private static readonly byte[] Data = [1, 2, 3];

    private static byte[] Idat() => PngFixture.Chunk("IDAT", Data);

    private static byte[] Rgba(params byte[][] afterHeader) =>
        PngFixture.File([PngFixture.Ihdr(3, 2, 8, 6), .. afterHeader, PngFixture.Iend()]);

    private static void AssertMalformed(byte[] file) => Assert.Throws<MalformedFileException>(() => PngChunkReader.Read(file));

    [Fact]
    public void Read_AMinimalFile_ReturnsTheHeaderAndTheImageData()
    {
        var png = PngChunkReader.Read(Rgba(Idat()));

        Assert.Equal(new PngHeader(3, 2, 8, PngColorType.Rgba, Interlaced: false), png.Header);
        Assert.Equal(Data, Assert.Single(png.ImageData).ToArray());
        Assert.Null(png.Palette);
        Assert.Null(png.Transparency);
        Assert.Null(png.IccProfile);
        Assert.Null(png.Exif);
        Assert.Null(png.Xmp);
    }

    [Fact]
    public void Read_KeepsEveryIdatSegmentInFileOrder()
    {
        var png = PngChunkReader.Read(
            Rgba(PngFixture.Chunk("IDAT", [1]), PngFixture.Chunk("IDAT", []), PngFixture.Chunk("IDAT", [2, 3]))
        );

        byte[][] expected =
        [
            [1],
            [],
            [2, 3],
        ];
        Assert.Equal(expected, png.ImageData.Select(segment => segment.ToArray()).ToArray());
    }

    [Fact]
    public void Read_WithoutTheSignature_IsMalformed()
    {
        AssertMalformed([]);
        AssertMalformed([0x89, 0x50, 0x4E, 0x47]);
        AssertMalformed([.. "GIF89a__"u8, .. Rgba(Idat())]);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(0, 4)]
    [InlineData(0, 8)]
    [InlineData(0, 16)]
    [InlineData(2, 8)]
    [InlineData(2, 16)]
    [InlineData(3, 1)]
    [InlineData(3, 2)]
    [InlineData(3, 4)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(4, 16)]
    [InlineData(6, 8)]
    [InlineData(6, 16)]
    public void Read_AcceptsEveryColourTypeAtItsDepths(int colorType, int depth)
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(5, 4, depth, colorType, interlaced: true),
            PngFixture.Chunk("PLTE", [1, 2, 3]),
            Idat(),
            PngFixture.Iend()
        );

        var header = PngChunkReader.Read(file).Header;

        Assert.Equal(new PngHeader(5, 4, depth, (PngColorType)colorType, Interlaced: true), header);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(0, 32)]
    [InlineData(2, 4)]
    [InlineData(3, 16)]
    [InlineData(4, 4)]
    [InlineData(6, 2)]
    [InlineData(1, 8)]
    [InlineData(5, 8)]
    [InlineData(7, 8)]
    public void Read_ADepthTheColourTypeCannotHave_IsMalformed(int colorType, int depth) =>
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(5, 4, depth, colorType), Idat(), PngFixture.Iend()));

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    [InlineData(4, -1)]
    public void Read_ASizeOutsideOneToIntMax_IsMalformed(int width, int height) =>
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(width, height, 8, 6), Idat(), PngFixture.Iend()));

    [Fact]
    public void Read_AnUnknownCompressionFilterOrInterlaceMethod_IsMalformed()
    {
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6, compression: 1), Idat(), PngFixture.Iend()));
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6, filter: 1), Idat(), PngFixture.Iend()));
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6, interlace: 2), Idat(), PngFixture.Iend()));
    }

    [Fact]
    public void Read_AnIhdrOfTheWrongLength_IsMalformed() =>
        AssertMalformed(PngFixture.File(PngFixture.Chunk("IHDR", new byte[12]), Idat(), PngFixture.Iend()));

    [Fact]
    public void Read_WhenTheFirstChunkIsNotIhdr_IsMalformed() =>
        AssertMalformed(PngFixture.File(Idat(), PngFixture.Ihdr(3, 2, 8, 6), PngFixture.Iend()));

    [Fact]
    public void Read_ASecondIhdr_IsMalformed() => AssertMalformed(Rgba(PngFixture.Ihdr(3, 2, 8, 6), Idat()));

    [Fact]
    public void Read_ACriticalChunkWithABadCrc_IsMalformed()
    {
        AssertMalformed(Rgba(PngFixture.ChunkWithBadCrc("IDAT", Data)));
        AssertMalformed(PngFixture.File(PngFixture.ChunkWithBadCrc("IHDR", new byte[13]), Idat(), PngFixture.Iend()));
    }

    [Fact]
    public void Read_AnAncillaryChunkWithABadCrc_IsSkipped()
    {
        var png = PngChunkReader.Read(
            Rgba(PngFixture.ChunkWithBadCrc("tRNS", [0, 1]), PngFixture.ChunkWithBadCrc("eXIf", [4, 5]), Idat())
        );

        Assert.Null(png.Transparency);
        Assert.Null(png.Exif);
        Assert.Single(png.ImageData);
    }

    [Fact]
    public void Read_AnUnknownCriticalChunk_IsMalformed() => AssertMalformed(Rgba(PngFixture.Chunk("XYZa", [1]), Idat()));

    [Fact]
    public void Read_UnknownAncillaryAndAnimationChunks_AreSkipped()
    {
        var png = PngChunkReader.Read(
            Rgba(
                PngFixture.Chunk("xYZa", [1]),
                PngFixture.Chunk("gAMA", [0, 0, 0xB1, 0x8F]),
                PngFixture.Chunk("acTL", new byte[8]),
                PngFixture.Chunk("fcTL", new byte[26]),
                Idat(),
                PngFixture.Chunk("fdAT", [0, 0, 0, 1, 9, 9, 9])
            )
        );

        Assert.Equal(Data, Assert.Single(png.ImageData).ToArray());
    }

    [Fact]
    public void Read_AChunkTypeThatIsNotFourLetters_IsMalformed() => AssertMalformed(Rgba(PngFixture.Chunk("ID4T", Data)));

    [Fact]
    public void Read_AFileCutOffAfterItsImageData_StillReads()
    {
        byte[] whole = Rgba(Idat(), PngFixture.Chunk("IDAT", [4, 5, 6, 7]));
        int secondIdat = 8 + 25 + 15;

        // No IEND, a few stray bytes, a second IDAT that runs past the end of the file.
        Assert.Single(PngChunkReader.Read(whole.AsMemory(0, secondIdat)).ImageData);
        Assert.Single(PngChunkReader.Read(whole.AsMemory(0, secondIdat + 5)).ImageData);
        Assert.Single(PngChunkReader.Read(whole.AsMemory(0, secondIdat + 14)).ImageData);
    }

    [Fact]
    public void Read_AFileCutOffBeforeAnyImageData_IsMalformed()
    {
        byte[] whole = Rgba(Idat());

        AssertMalformed(whole[..(8 + 25)]);
        AssertMalformed(whole[..(8 + 25 + 13)]);
    }

    [Fact]
    public void Read_WithoutImageData_IsMalformed() => AssertMalformed(Rgba());

    [Fact]
    public void Read_ChunksAfterIend_AreIgnored()
    {
        byte[] file = [.. Rgba(Idat()), .. PngFixture.Chunk("IDAT", [7, 7]), .. PngFixture.Chunk("XYZa", [1])];

        Assert.Single(PngChunkReader.Read(file).ImageData);
    }

    [Fact]
    public void Read_KeepsThePaletteThatPrecedesTheImageData()
    {
        byte[] first = [10, 20, 30, 40, 50, 60];
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(3, 2, 8, 3),
            PngFixture.Chunk("PLTE", first),
            PngFixture.Chunk("PLTE", [1, 2, 3]),
            Idat(),
            PngFixture.Iend()
        );

        Assert.Equal(first, PngChunkReader.Read(file).Palette);
    }

    [Fact]
    public void Read_APaletteAfterTheImageData_IsIgnored() =>
        Assert.Null(PngChunkReader.Read(Rgba(Idat(), PngFixture.Chunk("PLTE", [1, 2, 3]))).Palette);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(257 * 3)]
    public void Read_APaletteOfAnInvalidLength_IsMalformed(int length) =>
        AssertMalformed(Rgba(PngFixture.Chunk("PLTE", new byte[length]), Idat()));

    [Fact]
    public void Read_APaletteImageWithoutAPalette_IsMalformed() =>
        AssertMalformed(PngFixture.File(PngFixture.Ihdr(3, 2, 8, 3), Idat(), PngFixture.Iend()));

    [Fact]
    public void Read_KeepsTransparencyAndExifAsWritten()
    {
        var png = PngChunkReader.Read(
            Rgba(PngFixture.Chunk("tRNS", [0, 7]), PngFixture.Chunk("eXIf", [0x4D, 0x4D, 0, 42]), Idat())
        );

        Assert.Equal(new byte[] { 0, 7 }, png.Transparency);
        Assert.Equal(new byte[] { 0x4D, 0x4D, 0, 42 }, png.Exif);
    }

    [Fact]
    public void Read_AnEmptyExifChunk_IsNoExif() =>
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("eXIf", []), Idat())).Exif);

    [Fact]
    public void Read_InflatesTheIccProfile()
    {
        byte[] profile = [.. Enumerable.Range(0, 600).Select(i => (byte)(i * 7))];

        Assert.Equal(profile, PngChunkReader.Read(Rgba(PngFixture.Iccp(profile), Idat())).IccProfile);
    }

    [Fact]
    public void Read_ADamagedIccChunk_IsNoProfile()
    {
        byte[] profile = [1, 2, 3, 4, 5];

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Iccp(profile, name: ""), Idat())).IccProfile);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Iccp(profile, name: new string('n', 80)), Idat())).IccProfile);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Iccp(profile, method: 1), Idat())).IccProfile);
        Assert.Null(
            PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0, 0x78, 0x9C, 0xFF, 0xFF]), Idat())).IccProfile
        );
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iCCP", [(byte)'n', 0, 0]), Idat())).IccProfile);
    }

    [Fact]
    public void Read_AProfileThatInflatesPastTheCap_IsNoProfile()
    {
        byte[] file = Rgba(PngFixture.Iccp(new byte[PngChunkReader.MaxMetadataBytes + 1]), Idat());

        Assert.True(file.Length < 1024 * 1024);
        Assert.Null(PngChunkReader.Read(file).IccProfile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_ReturnsTheXmpPacket(bool compressed)
    {
        byte[] packet = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];

        Assert.Equal(packet, PngChunkReader.Read(Rgba(PngFixture.ItxtXmp(packet, compressed), Idat())).Xmp);
    }

    [Fact]
    public void Read_OtherTextChunks_AreNotXmp()
    {
        byte[] packet = [.. "<x:xmpmeta/>"u8];

        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.ItxtXmp(packet, keyword: "Comment"), Idat())).Xmp);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.ItxtXmp([]), Idat())).Xmp);
        Assert.Null(PngChunkReader.Read(Rgba(PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 0]), Idat())).Xmp);
        Assert.Null(
            PngChunkReader.Read(Rgba(PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, 0xFF, 0xFF]), Idat())).Xmp
        );
    }

    [Fact]
    public void Read_KeepsTheFirstOfARepeatedAncillaryChunk()
    {
        var png = PngChunkReader.Read(Rgba(PngFixture.Chunk("tRNS", [0, 1]), PngFixture.Chunk("tRNS", [0, 2]), Idat()));

        Assert.Equal(new byte[] { 0, 1 }, png.Transparency);
    }

    [Theory]
    [InlineData(0, 1, 9, 1, 1, 2)]
    [InlineData(0, 16, 3, 1, 2, 6)]
    [InlineData(2, 8, 4, 3, 3, 12)]
    [InlineData(2, 16, 3, 3, 6, 18)]
    [InlineData(3, 4, 5, 1, 1, 3)]
    [InlineData(4, 8, 4, 2, 2, 8)]
    [InlineData(4, 16, 4, 2, 4, 16)]
    [InlineData(6, 8, 4, 4, 4, 16)]
    [InlineData(6, 16, 1, 4, 8, 8)]
    public void Header_DerivesChannelsFilterUnitAndRowBytes(
        int colorType,
        int depth,
        int width,
        int channels,
        int unit,
        int rowBytes
    )
    {
        var header = new PngHeader(width, 1, depth, (PngColorType)colorType, Interlaced: false);

        Assert.Equal(channels, header.Channels);
        Assert.Equal(unit, header.FilterUnit);
        Assert.Equal(rowBytes, header.RowBytes(width));
    }
}
```

- [ ] **Step 2: Keep the existing `Png` helper reachable**

The new test namespace `Darkraise.Imaging.Tests.Formats.Png` hides the `Darkraise.Imaging.Testing.Png` class from the three places in `namespace Darkraise.Imaging.Tests.Formats` that call it (C7). Qualify them.

In `tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs`:

```diff
@@ -52,8 +52,8 @@ internal static class PreMoveDfp
             byte[] got = ReadAll(actual.GetEntry(entry.FullName)!);
             if (entry.FullName == "preview.png")
             {
-                var a = Png.Decode(want);
-                var b = Png.Decode(got);
+                var a = Testing.Png.Decode(want);
+                var b = Testing.Png.Decode(got);
                 if (
                     (a.Width, a.Height, a.Channels, a.Depth) != (b.Width, b.Height, b.Channels, b.Depth)
                     || !a.Data.AsSpan().SequenceEqual(b.Data)
```

In `tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs`:

```diff
@@ -164,7 +164,7 @@ public sealed class FlattenToRgba8Tests
                 null,
                 Ct
             );
-            var exported = Png.Decode(path);
+            var exported = Testing.Png.Decode(path);
 
             Assert.Equal(size.Width, exported.Width);
             Assert.Equal(size.Height, exported.Height);
```

- [ ] **Step 3: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with errors naming `PngChunkReader`, `PngHeader`, `PngColorType` and the namespace `Darkraise.Imaging.Formats.Png`, and no CS0234 error about `Png.Decode` (Step 2 fixed those).

- [ ] **Step 4: Write the chunk reader**

`src/Darkraise.Imaging/Formats/Png/PngChunkReader.cs`:

```csharp
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Formats.Png;

internal enum PngColorType : byte
{
    Gray = 0,
    Rgb = 2,
    Palette = 3,
    GrayAlpha = 4,
    Rgba = 6,
}

internal readonly record struct PngHeader(int Width, int Height, int BitDepth, PngColorType ColorType, bool Interlaced)
{
    public int Channels =>
        ColorType switch
        {
            PngColorType.Gray or PngColorType.Palette => 1,
            PngColorType.GrayAlpha => 2,
            PngColorType.Rgb => 3,
            _ => 4,
        };

    public int FilterUnit => Math.Max(1, Channels * BitDepth / 8);

    public int RowBytes(int width) => checked((int)(((long)width * Channels * BitDepth + 7) / 8));
}

internal sealed class PngFile
{
    public required PngHeader Header { get; init; }
    public required IReadOnlyList<ReadOnlyMemory<byte>> ImageData { get; init; }
    public byte[]? Palette { get; init; }
    public byte[]? Transparency { get; init; }
    public byte[]? IccProfile { get; init; }
    public byte[]? Exif { get; init; }
    public byte[]? Xmp { get; init; }
}

// Splits a PNG into its header, its IDAT segments and the ancillary chunks the engine keeps. Metadata is
// best-effort: a damaged iCCP, eXIf or iTXt chunk yields no metadata rather than failing the open.
internal static class PngChunkReader
{
    public const int MaxMetadataBytes = 16 * 1024 * 1024;

    private const uint Ihdr = 0x49484452;
    private const uint Plte = 0x504C5445;
    private const uint Idat = 0x49444154;
    private const uint Iend = 0x49454E44;
    private const uint Trns = 0x74524E53;
    private const uint Iccp = 0x69434350;
    private const uint Exif = 0x65584966;
    private const uint Itxt = 0x69545874;

    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> XmpKeyword => "XML:com.adobe.xmp"u8;

    public static PngFile Read(ReadOnlyMemory<byte> file)
    {
        var bytes = file.Span;
        if (bytes.Length < Signature.Length || !bytes[..Signature.Length].SequenceEqual(Signature))
            throw new MalformedFileException("Not a PNG file: the signature is missing.");

        PngHeader? header = null;
        var imageData = new List<ReadOnlyMemory<byte>>();
        byte[]? palette = null;
        byte[]? transparency = null;
        byte[]? icc = null;
        byte[]? exif = null;
        byte[]? xmp = null;
        int pos = Signature.Length;
        bool ended = false;
        while (!ended)
        {
            // A file cut off after its image data still opens (libpng and WIC accept a missing IEND).
            if (bytes.Length - pos < 12)
            {
                if (imageData.Count > 0)
                    break;
                throw new MalformedFileException("The PNG file ends before its image data.");
            }
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(pos, 4));
            if (length > (uint)(bytes.Length - pos - 12))
            {
                if (imageData.Count > 0)
                    break;
                throw new MalformedFileException("A PNG chunk runs past the end of the file.");
            }
            var type = bytes.Slice(pos + 4, 4);
            foreach (byte b in type)
            {
                if (!char.IsAsciiLetter((char)b))
                    throw new MalformedFileException("A PNG chunk has an invalid type.");
            }
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(type);
            if (header is null && tag != Ihdr)
                throw new MalformedFileException("The PNG file does not start with an IHDR chunk.");

            int dataLength = (int)length;
            var data = file.Slice(pos + 8, dataLength);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(pos + 8 + dataLength, 4));
            bool crcValid = Crc32.Compute(bytes.Slice(pos + 4, 4 + dataLength)) == crc;
            bool critical = (type[0] & 0x20) == 0;
            pos += 12 + dataLength;
            if (!crcValid)
            {
                if (critical)
                    throw new MalformedFileException($"The PNG {Encoding.ASCII.GetString(type)} chunk fails its CRC check.");
                continue;
            }

            switch (tag)
            {
                case Ihdr:
                    if (header is not null)
                        throw new MalformedFileException("The PNG file has a second IHDR chunk.");
                    header = ParseHeader(data.Span);
                    break;
                case Plte:
                    if (dataLength == 0 || dataLength % 3 != 0 || dataLength > 256 * 3)
                        throw new MalformedFileException("The PNG palette has an invalid length.");
                    if (palette is null && imageData.Count == 0)
                        palette = data.ToArray();
                    break;
                case Idat:
                    imageData.Add(data);
                    break;
                case Iend:
                    ended = true;
                    break;
                case Trns:
                    transparency ??= data.ToArray();
                    break;
                case Iccp:
                    icc ??= ReadIccp(data.Span);
                    break;
                case Exif:
                    if (exif is null && dataLength > 0)
                        exif = data.ToArray();
                    break;
                case Itxt:
                    xmp ??= ReadXmp(data.Span);
                    break;
                default:
                    if (critical)
                        throw new MalformedFileException(
                            $"The PNG file has an unknown critical chunk {Encoding.ASCII.GetString(type)}."
                        );
                    break;
            }
        }

        var h = header ?? throw new MalformedFileException("The PNG file has no IHDR chunk.");
        if (imageData.Count == 0)
            throw new MalformedFileException("The PNG file has no image data.");
        if (h.ColorType == PngColorType.Palette && palette is null)
            throw new MalformedFileException("The PNG palette image has no PLTE chunk.");
        return new PngFile
        {
            Header = h,
            ImageData = imageData,
            Palette = palette,
            Transparency = transparency,
            IccProfile = icc,
            Exif = exif,
            Xmp = xmp,
        };
    }

    private static PngHeader ParseHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length != 13)
            throw new MalformedFileException("The PNG IHDR chunk is not 13 bytes long.");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(data);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
        if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue)
            throw new MalformedFileException($"The PNG declares an invalid size {width}x{height}.");
        int depth = data[8];
        var colorType = (PngColorType)data[9];
        bool valid = colorType switch
        {
            PngColorType.Gray => depth is 1 or 2 or 4 or 8 or 16,
            PngColorType.Rgb or PngColorType.GrayAlpha or PngColorType.Rgba => depth is 8 or 16,
            PngColorType.Palette => depth is 1 or 2 or 4 or 8,
            _ => false,
        };
        if (!valid)
            throw new MalformedFileException($"The PNG colour type {data[9]} cannot have bit depth {depth}.");
        if (data[10] != 0 || data[11] != 0)
            throw new MalformedFileException("The PNG uses an unknown compression or filter method.");
        if (data[12] > 1)
            throw new MalformedFileException("The PNG uses an unknown interlace method.");
        return new PngHeader((int)width, (int)height, depth, colorType, data[12] == 1);
    }

    private static byte[]? ReadIccp(ReadOnlySpan<byte> data)
    {
        int nul = data.IndexOf((byte)0);
        if (nul < 1 || nul > 79 || data.Length < nul + 2 || data[nul + 1] != 0)
            return null;
        return Inflate(data[(nul + 2)..]);
    }

    private static byte[]? ReadXmp(ReadOnlySpan<byte> data)
    {
        int nul = data.IndexOf((byte)0);
        if (nul < 0 || !data[..nul].SequenceEqual(XmpKeyword) || data.Length < nul + 3)
            return null;
        byte compressed = data[nul + 1];
        byte method = data[nul + 2];
        var rest = data[(nul + 3)..];
        int language = rest.IndexOf((byte)0);
        if (language < 0)
            return null;
        rest = rest[(language + 1)..];
        int translated = rest.IndexOf((byte)0);
        if (translated < 0)
            return null;
        var text = rest[(translated + 1)..];
        if (compressed == 0)
            return text.IsEmpty ? null : text.ToArray();
        return compressed == 1 && method == 0 ? Inflate(text) : null;
    }

    private static byte[]? Inflate(ReadOnlySpan<byte> compressed)
    {
        try
        {
            using var input = new MemoryStream(compressed.ToArray(), writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = zlib.Read(buffer)) > 0)
            {
                if (output.Length + read > MaxMetadataBytes)
                    return null;
                output.Write(buffer, 0, read);
            }
            return output.Length == 0 ? null : output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
```

- [ ] **Step 5: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Png`, then `CLASSES` for `Formats.FlattenToRgba8Tests`.
Expected: `failed 0` in the shard and `failed: 0` for the class.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Png tests/Darkraise.Imaging.Tests/Formats/Png tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs
git add src/Darkraise.Imaging/Formats/Png tests/Darkraise.Imaging.Tests/Formats/Png tests/Darkraise.Imaging.Tests/Formats/PreMoveDfp.cs tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs
git commit -m "feat(imaging): add the PNG chunk reader"
```

---

### Task 6: The PNG scanline filters

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Png/PngFilters.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/Png/PngFiltersTests.cs`

**Interfaces:**
- Consumes: C2.
- Produces: C5 (`PngFilters.cs`).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/Png/PngFiltersTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Png;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Portable]
public sealed class PngFiltersTests
{
    private static byte[] Bytes(int length, int seed) =>
        [.. Enumerable.Range(0, length).Select(i => (byte)((i * 73) + (seed * 31) + (i * i)))];

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(10, 20, 20, 10)] // p = 10: the left byte is exact
    [InlineData(10, 20, 10, 20)] // p = 20: the byte above is exact
    [InlineData(10, 20, 15, 15)] // p = 15: the upper-left byte is exact
    [InlineData(4, 6, 0, 6)] // p = 10: above (4 away) beats left (6 away)
    [InlineData(2, 2, 0, 2)] // a tie goes to the left byte
    [InlineData(255, 0, 0, 255)]
    public void Paeth_PicksTheNeighbourNearestTheGradient(byte a, byte b, byte c, byte expected) =>
        Assert.Equal(expected, PngFilters.Paeth(a, b, c));

    [Fact]
    public void Filter_ProducesTheResidualsOfEachType()
    {
        byte[] row = [10, 20, 40, 80];
        byte[] previous = [4, 6, 30, 100];
        var residual = new byte[4];

        PngFilters.Filter(0, row, previous, 1, residual);
        Assert.Equal(new byte[] { 10, 20, 40, 80 }, residual);
        PngFilters.Filter(1, row, previous, 1, residual);
        Assert.Equal(new byte[] { 10, 10, 20, 40 }, residual);
        PngFilters.Filter(2, row, previous, 1, residual);
        Assert.Equal(new byte[] { 6, 14, 10, 236 }, residual);
        PngFilters.Filter(3, row, previous, 1, residual);
        Assert.Equal(new byte[] { 8, 12, 15, 10 }, residual);
        PngFilters.Filter(4, row, previous, 1, residual);
        Assert.Equal(new byte[] { 6, 10, 10, 236 }, residual);
    }

    [Fact]
    public void Filter_ReachesBackAWholePixel()
    {
        byte[] row = [10, 20, 13, 25];
        var residual = new byte[4];

        PngFilters.Filter(1, row, new byte[4], 2, residual);

        Assert.Equal(new byte[] { 10, 20, 3, 5 }, residual);
    }

    [Theory]
    [MemberData(nameof(TypesAndUnits))]
    public void Unfilter_UndoesFilter(int type, int unit, int length)
    {
        byte[] row = Bytes(length, seed: type + unit);
        byte[] previous = Bytes(length, seed: 99);
        var residual = new byte[length];

        PngFilters.Filter((byte)type, row, previous, unit, residual);
        PngFilters.Unfilter((byte)type, residual, previous, unit);

        Assert.Equal(row, residual);
    }

    public static TheoryData<int, int, int> TypesAndUnits()
    {
        var data = new TheoryData<int, int, int>();
        for (int type = 0; type < PngFilters.Count; type++)
        {
            foreach (int unit in new[] { 1, 2, 3, 4, 6, 8 })
            {
                data.Add(type, unit, 24);
                data.Add(type, unit, 1); // a row shorter than one pixel
            }
        }
        return data;
    }

    [Fact]
    public void Unfilter_AnUnknownType_IsMalformed() =>
        Assert.Throws<MalformedFileException>(() => PngFilters.Unfilter(5, new byte[4], new byte[4], 1));

    [Fact]
    public void Filter_AnUnknownType_IsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PngFilters.Filter(5, new byte[4], new byte[4], 1, new byte[4]));

    [Fact]
    public void FilterBest_PicksTheSmallestResiduals_AndTheLowerTypeOnATie()
    {
        byte[] flat = [7, 7, 7, 7, 7, 7, 7, 7];
        var output = new byte[9];

        // Sub and Paeth both leave one 7; Sub is the lower type.
        PngFilters.FilterBest(flat, new byte[8], 1, output, new byte[8]);

        Assert.Equal(new byte[] { 1, 7, 0, 0, 0, 0, 0, 0, 0 }, output);
    }

    [Fact]
    public void FilterBest_OnAllZeros_KeepsTypeNone()
    {
        var output = new byte[5];
        Array.Fill(output, (byte)0xEE);

        PngFilters.FilterBest(new byte[4], new byte[4], 4, output, new byte[4]);

        Assert.Equal(new byte[5], output);
    }

    [Fact]
    public void FilterBest_PicksUp_WhenTheRowRepeatsTheOneAbove()
    {
        byte[] row = [200, 13, 90, 41, 250, 3];
        var output = new byte[7];

        PngFilters.FilterBest(row, row, 3, output, new byte[6]);

        Assert.Equal(new byte[] { 2, 0, 0, 0, 0, 0, 0 }, output);
    }

    // A residual of 0x80 is -128 as a signed byte, whose absolute value overflows an sbyte.
    [Fact]
    public void FilterBest_ScoresTheMostNegativeResidual()
    {
        var output = new byte[3];

        PngFilters.FilterBest([0x80, 0x80], new byte[2], 2, output, new byte[2]);

        Assert.Equal(new byte[] { 0, 0x80, 0x80 }, output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void FilterBest_OutputUnfiltersBackToTheRow(int unit)
    {
        byte[] row = Bytes(40, seed: unit);
        byte[] previous = Bytes(40, seed: 7);
        var output = new byte[41];

        PngFilters.FilterBest(row, previous, unit, output, new byte[40]);
        byte[] restored = output[1..];
        PngFilters.Unfilter(output[0], restored, previous, unit);

        Assert.InRange(output[0], 0, PngFilters.Count - 1);
        Assert.Equal(row, restored);
    }
}
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with CS0103 errors naming `PngFilters`.

- [ ] **Step 3: Write the filters**

`src/Darkraise.Imaging/Formats/Png/PngFilters.cs`:

```csharp
namespace Darkraise.Imaging.Formats.Png;

// The five PNG scanline filters. `unit` is the filter's byte distance to the pixel on the left: the bytes per
// complete pixel, rounded up to one byte. The row above the first row is all zeros.
internal static class PngFilters
{
    public const int Count = 5;

    public static void Unfilter(byte type, Span<byte> row, ReadOnlySpan<byte> previous, int unit)
    {
        int head = Math.Min(unit, row.Length);
        switch (type)
        {
            case 0:
                return;
            case 1:
                for (int i = head; i < row.Length; i++)
                    row[i] += row[i - unit];
                return;
            case 2:
                for (int i = 0; i < row.Length; i++)
                    row[i] += previous[i];
                return;
            case 3:
                for (int i = 0; i < head; i++)
                    row[i] += (byte)(previous[i] >> 1);
                for (int i = head; i < row.Length; i++)
                    row[i] += (byte)((row[i - unit] + previous[i]) >> 1);
                return;
            case 4:
                for (int i = 0; i < head; i++)
                    row[i] += previous[i];
                for (int i = head; i < row.Length; i++)
                    row[i] += Paeth(row[i - unit], previous[i], previous[i - unit]);
                return;
            default:
                throw new MalformedFileException($"The PNG uses an unknown filter type {type}.");
        }
    }

    public static void Filter(byte type, ReadOnlySpan<byte> row, ReadOnlySpan<byte> previous, int unit, Span<byte> residual)
    {
        int head = Math.Min(unit, row.Length);
        switch (type)
        {
            case 0:
                row.CopyTo(residual);
                return;
            case 1:
                row[..head].CopyTo(residual);
                for (int i = head; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - row[i - unit]);
                return;
            case 2:
                for (int i = 0; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - previous[i]);
                return;
            case 3:
                for (int i = 0; i < head; i++)
                    residual[i] = (byte)(row[i] - (previous[i] >> 1));
                for (int i = head; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - ((row[i - unit] + previous[i]) >> 1));
                return;
            case 4:
                for (int i = 0; i < head; i++)
                    residual[i] = (byte)(row[i] - previous[i]);
                for (int i = head; i < row.Length; i++)
                    residual[i] = (byte)(row[i] - Paeth(row[i - unit], previous[i], previous[i - unit]));
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "PNG filter types are 0 to 4.");
        }
    }

    // libpng's heuristic: the filter whose residuals, read as signed bytes, have the smallest absolute sum.
    // output receives the filter type byte followed by the residuals, so it is one byte longer than row.
    public static void FilterBest(
        ReadOnlySpan<byte> row,
        ReadOnlySpan<byte> previous,
        int unit,
        Span<byte> output,
        Span<byte> scratch
    )
    {
        var residual = scratch[..row.Length];
        long best = long.MaxValue;
        for (byte type = 0; type < Count; type++)
        {
            Filter(type, row, previous, unit, residual);
            long score = 0;
            foreach (byte b in residual)
                score += Math.Abs((int)(sbyte)b);
            if (score < best)
            {
                best = score;
                output[0] = type;
                residual.CopyTo(output[1..]);
            }
        }
    }

    public static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
            return a;
        return pb <= pc ? b : c;
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Png`
Expected: `failed 0`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Png/PngFilters.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngFiltersTests.cs
git add src/Darkraise.Imaging/Formats/Png/PngFilters.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngFiltersTests.cs
git commit -m "feat(imaging): add the PNG scanline filters"
```

---

### Task 7: The PNG row converter

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Png/PngRowConverter.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/Png/PngRowConverterTests.cs`

**Interfaces:**
- Consumes: C2, C5 (`PngHeader`, `PngColorType` from Task 5).
- Produces: C5 (`PngRowConverter.cs`).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/Png/PngRowConverterTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

// One scanline at a time, against values worked out by hand from the PNG specification and the rules the
// engine pins (a 16-bit image is Bgra16; a grey key match below 16 bits is transparent black).
[Portable]
public sealed class PngRowConverterTests
{
    private static byte[] Convert(
        int colorType,
        int depth,
        int width,
        byte[] row,
        byte[]? palette = null,
        byte[]? transparency = null
    )
    {
        var converter = new PngRowConverter(
            new PngHeader(width, 1, depth, (PngColorType)colorType, Interlaced: false),
            palette,
            transparency
        );
        var destination = new byte[width * converter.OutputFormat.BytesPerPixel];
        converter.Convert(row, width, destination);
        return destination;
    }

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(0, 8, false)]
    [InlineData(0, 16, true)]
    [InlineData(2, 8, false)]
    [InlineData(2, 16, true)]
    [InlineData(3, 8, false)]
    [InlineData(4, 8, false)]
    [InlineData(4, 16, true)]
    [InlineData(6, 8, false)]
    [InlineData(6, 16, true)]
    public void OutputFormat_IsBgra16ExactlyForSixteenBitImages(int colorType, int depth, bool wide)
    {
        var converter = new PngRowConverter(new PngHeader(1, 1, depth, (PngColorType)colorType, false), [0, 0, 0], null);

        Assert.Equal(wide ? TileFormat.Bgra16 : TileFormat.Bgra8, converter.OutputFormat);
    }

    [Fact]
    public void Gray1_ScalesToBlackAndWhite() =>
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 0, 0, 255, 255, 255, 255, 255 }, Convert(0, 1, 3, [0b1010_0000]));

    [Fact]
    public void Gray2_ScalesBy85() =>
        Assert.Equal(
            new byte[] { 0, 0, 0, 255, 85, 85, 85, 255, 170, 170, 170, 255, 255, 255, 255, 255 },
            Convert(0, 2, 4, [0b00_01_10_11])
        );

    [Fact]
    public void Gray4_ScalesBy17() =>
        Assert.Equal(new byte[] { 0, 0, 0, 255, 255, 255, 255, 255, 136, 136, 136, 255 }, Convert(0, 4, 3, [0x0F, 0x80]));

    [Fact]
    public void Gray8_CopiesTheSampleToEveryChannel() =>
        Assert.Equal(new byte[] { 7, 7, 7, 255, 200, 200, 200, 255 }, Convert(0, 8, 2, [7, 200]));

    [Fact]
    public void Gray8_AKeyMatchIsTransparentBlack() =>
        Assert.Equal(new byte[] { 0, 0, 0, 0, 8, 8, 8, 255 }, Convert(0, 8, 2, [7, 8], transparency: [0, 7]));

    [Fact]
    public void Gray4_AKeyMatchIsTransparentBlack() =>
        Assert.Equal(new byte[] { 0, 0, 0, 0, 68, 68, 68, 255 }, Convert(0, 4, 2, [0x34], transparency: [0, 3]));

    [Fact]
    public void Gray16_KeepsEverySampleBit_LittleEndian() =>
        Assert.Equal(new byte[] { 0x34, 0x12, 0x34, 0x12, 0x34, 0x12, 0xFF, 0xFF }, Convert(0, 16, 1, [0x12, 0x34]));

    [Fact]
    public void Gray16_AKeyMatchKeepsTheColour_WithAlphaZero() =>
        Assert.Equal(
            new byte[] { 0x34, 0x12, 0x34, 0x12, 0x34, 0x12, 0, 0, 0x35, 0x12, 0x35, 0x12, 0x35, 0x12, 0xFF, 0xFF },
            Convert(0, 16, 2, [0x12, 0x34, 0x12, 0x35], transparency: [0x12, 0x34])
        );

    [Fact]
    public void Rgb8_SwapsToBgra() => Assert.Equal(new byte[] { 3, 2, 1, 255 }, Convert(2, 8, 1, [1, 2, 3]));

    [Fact]
    public void Rgb8_AKeyMatchKeepsTheColour_WithAlphaZero() =>
        Assert.Equal(
            new byte[] { 3, 2, 1, 0, 3, 2, 9, 255 },
            Convert(2, 8, 2, [1, 2, 3, 9, 2, 3], transparency: [0, 1, 0, 2, 0, 3])
        );

    // The key is a 16-bit value even for an 8-bit image: 0x0101 is not the sample 1.
    [Fact]
    public void Rgb8_ComparesTheKeyAtItsFullWidth() =>
        Assert.Equal(new byte[] { 3, 2, 1, 255 }, Convert(2, 8, 1, [1, 2, 3], transparency: [1, 1, 0, 2, 0, 3]));

    [Fact]
    public void Rgb16_SwapsToBgra_LittleEndian() =>
        Assert.Equal(
            new byte[] { 0x03, 0x30, 0x02, 0x20, 0x01, 0x10, 0xFF, 0xFF },
            Convert(2, 16, 1, [0x10, 0x01, 0x20, 0x02, 0x30, 0x03])
        );

    [Fact]
    public void Rgb16_AKeyMatchKeepsTheColour_WithAlphaZero() =>
        Assert.Equal(
            new byte[] { 0x03, 0x30, 0x02, 0x20, 0x01, 0x10, 0, 0 },
            Convert(2, 16, 1, [0x10, 0x01, 0x20, 0x02, 0x30, 0x03], transparency: [0x10, 0x01, 0x20, 0x02, 0x30, 0x03])
        );

    [Fact]
    public void Palette8_LooksUpColourAndAlpha_AndPaintsAMissingEntryOpaqueBlack() =>
        Assert.Equal(
            new byte[] { 30, 20, 10, 128, 60, 50, 40, 255, 0, 0, 0, 255 },
            Convert(3, 8, 3, [0, 1, 2], palette: [10, 20, 30, 40, 50, 60], transparency: [128])
        );

    [Fact]
    public void Palette2_UnpacksTwoBitIndices() =>
        Assert.Equal(
            new byte[] { 30, 20, 10, 255, 60, 50, 40, 255, 0, 0, 0, 255, 30, 20, 10, 255 },
            Convert(3, 2, 4, [0b00_01_11_00], palette: [10, 20, 30, 40, 50, 60])
        );

    [Fact]
    public void Palette1_UnpacksOneBitIndices() =>
        Assert.Equal(
            new byte[] { 60, 50, 40, 255, 30, 20, 10, 255, 60, 50, 40, 255 },
            Convert(3, 1, 3, [0b1010_0000], palette: [10, 20, 30, 40, 50, 60])
        );

    [Fact]
    public void GrayAlpha8_CarriesTheAlphaSample() => Assert.Equal(new byte[] { 9, 9, 9, 100 }, Convert(4, 8, 1, [9, 100]));

    [Fact]
    public void GrayAlpha16_CarriesTheAlphaSample_LittleEndian() =>
        Assert.Equal(new byte[] { 9, 0, 9, 0, 9, 0, 0, 1 }, Convert(4, 16, 1, [0, 9, 1, 0]));

    [Fact]
    public void Rgba8_SwapsToBgra() => Assert.Equal(new byte[] { 3, 2, 1, 4 }, Convert(6, 8, 1, [1, 2, 3, 4]));

    [Fact]
    public void Rgba16_SwapsToBgra_LittleEndian() =>
        Assert.Equal(new byte[] { 3, 0, 2, 0, 1, 0, 4, 0 }, Convert(6, 16, 1, [0, 1, 0, 2, 0, 3, 0, 4]));
}
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with CS0246 errors naming `PngRowConverter`.

- [ ] **Step 3: Write the row converter**

`src/Darkraise.Imaging/Formats/Png/PngRowConverter.cs`:

```csharp
using System.Buffers.Binary;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Png;

// Unpacks one unfiltered scanline into straight BGRA. Every 16-bit image becomes Bgra16, plain 16-bit grey
// included, which WIC alone reduced to 8 bits; everything else becomes Bgra8. Samples arrive big-endian
// and leave little-endian.
internal sealed class PngRowConverter
{
    private readonly PngHeader _header;
    private readonly uint[]? _palette;
    private readonly int _keyGray = -1;
    private readonly int _keyRed = -1;
    private readonly int _keyGreen = -1;
    private readonly int _keyBlue = -1;

    public PngRowConverter(PngHeader header, byte[]? palette, byte[]? transparency)
    {
        _header = header;
        OutputFormat = header.BitDepth == 16 ? TileFormat.Bgra16 : TileFormat.Bgra8;
        if (header.ColorType == PngColorType.Palette)
        {
            _palette = BuildPalette(palette ?? [], transparency);
        }
        else if (header.ColorType == PngColorType.Gray && transparency is { Length: >= 2 })
        {
            _keyGray = BinaryPrimitives.ReadUInt16BigEndian(transparency);
        }
        else if (header.ColorType == PngColorType.Rgb && transparency is { Length: >= 6 })
        {
            _keyRed = BinaryPrimitives.ReadUInt16BigEndian(transparency);
            _keyGreen = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2));
            _keyBlue = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4));
        }
    }

    public TileFormat OutputFormat { get; }

    public void Convert(ReadOnlySpan<byte> row, int width, Span<byte> destination)
    {
        int depth = _header.BitDepth;
        switch (_header.ColorType)
        {
            case PngColorType.Gray when depth < 8:
                LowBitGray(row, width, depth, destination);
                break;
            case PngColorType.Gray when depth == 8:
                for (int x = 0; x < width; x++)
                {
                    byte v = row[x];
                    if (v == _keyGray)
                        Put8(destination, x, 0, 0, 0, 0);
                    else
                        Put8(destination, x, v, v, v, 255);
                }
                break;
            case PngColorType.Gray:
                for (int x = 0; x < width; x++)
                {
                    int v = Read16(row, x);
                    Put16(destination, x, v, v, v, v == _keyGray ? 0 : 0xFFFF);
                }
                break;
            case PngColorType.Rgb when depth == 8:
                for (int x = 0; x < width; x++)
                {
                    byte r = row[3 * x],
                        g = row[(3 * x) + 1],
                        b = row[(3 * x) + 2];
                    Put8(destination, x, b, g, r, r == _keyRed && g == _keyGreen && b == _keyBlue ? 0 : 255);
                }
                break;
            case PngColorType.Rgb:
                for (int x = 0; x < width; x++)
                {
                    int r = Read16(row, 3 * x),
                        g = Read16(row, (3 * x) + 1),
                        b = Read16(row, (3 * x) + 2);
                    Put16(destination, x, b, g, r, r == _keyRed && g == _keyGreen && b == _keyBlue ? 0 : 0xFFFF);
                }
                break;
            case PngColorType.Palette:
                PaletteRow(row, width, depth, destination);
                break;
            case PngColorType.GrayAlpha when depth == 8:
                for (int x = 0; x < width; x++)
                {
                    byte v = row[2 * x];
                    Put8(destination, x, v, v, v, row[(2 * x) + 1]);
                }
                break;
            case PngColorType.GrayAlpha:
                for (int x = 0; x < width; x++)
                {
                    int v = Read16(row, 2 * x);
                    Put16(destination, x, v, v, v, Read16(row, (2 * x) + 1));
                }
                break;
            case PngColorType.Rgba when depth == 8:
                for (int x = 0; x < width; x++)
                    Put8(destination, x, row[(4 * x) + 2], row[(4 * x) + 1], row[4 * x], row[(4 * x) + 3]);
                break;
            default:
                for (int x = 0; x < width; x++)
                {
                    Put16(
                        destination,
                        x,
                        Read16(row, (4 * x) + 2),
                        Read16(row, (4 * x) + 1),
                        Read16(row, 4 * x),
                        Read16(row, (4 * x) + 3)
                    );
                }
                break;
        }
    }

    private void LowBitGray(ReadOnlySpan<byte> row, int width, int depth, Span<byte> destination)
    {
        int scale = depth switch
        {
            1 => 255,
            2 => 85,
            _ => 17,
        };
        for (int x = 0; x < width; x++)
        {
            int sample = Sample(row, x, depth);
            byte v = (byte)(sample * scale);
            if (sample == _keyGray)
                Put8(destination, x, 0, 0, 0, 0);
            else
                Put8(destination, x, v, v, v, 255);
        }
    }

    private void PaletteRow(ReadOnlySpan<byte> row, int width, int depth, Span<byte> destination)
    {
        var palette = _palette!;
        for (int x = 0; x < width; x++)
        {
            int index = depth == 8 ? row[x] : Sample(row, x, depth);
            BinaryPrimitives.WriteUInt32LittleEndian(destination[(x * 4)..], palette[index]);
        }
    }

    // B | G << 8 | R << 16 | A << 24, so a little-endian write lays out B, G, R, A. An index past the palette
    // reads as opaque black, and tRNS supplies alpha for the entries it covers.
    private static uint[] BuildPalette(byte[] palette, byte[]? transparency)
    {
        var table = new uint[256];
        Array.Fill(table, 0xFF000000u);
        int entries = palette.Length / 3;
        for (int i = 0; i < entries; i++)
        {
            uint alpha = transparency is not null && i < transparency.Length ? transparency[i] : 255u;
            table[i] = palette[(i * 3) + 2] | ((uint)palette[(i * 3) + 1] << 8) | ((uint)palette[i * 3] << 16) | (alpha << 24);
        }
        return table;
    }

    private static int Sample(ReadOnlySpan<byte> row, int x, int depth)
    {
        int perByte = 8 / depth;
        int shift = 8 - (depth * ((x % perByte) + 1));
        return (row[x / perByte] >> shift) & ((1 << depth) - 1);
    }

    private static int Read16(ReadOnlySpan<byte> row, int sample) => BinaryPrimitives.ReadUInt16BigEndian(row[(sample * 2)..]);

    private static void Put8(Span<byte> destination, int x, byte b, byte g, byte r, int a)
    {
        int o = x * 4;
        destination[o] = b;
        destination[o + 1] = g;
        destination[o + 2] = r;
        destination[o + 3] = (byte)a;
    }

    private static void Put16(Span<byte> destination, int x, int b, int g, int r, int a)
    {
        var pixel = destination.Slice(x * 8, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel, (ushort)b);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[2..], (ushort)g);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[4..], (ushort)r);
        BinaryPrimitives.WriteUInt16LittleEndian(pixel[6..], (ushort)a);
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Png`
Expected: `failed 0`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Png/PngRowConverter.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngRowConverterTests.cs
git add src/Darkraise.Imaging/Formats/Png/PngRowConverter.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngRowConverterTests.cs
git commit -m "feat(imaging): add the PNG row converter"
```

---

### Task 8: The PNG decoder

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Png/PngDecoder.cs`, `tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.Encode.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/Png/PngDecoderTests.cs`

**Interfaces:**
- Consumes: C2, C5 (`PngChunkReader`, `PngFilters`, `PngRowConverter`), C7 (`PngFixture.cs`).
- Produces: C5 (`PngDecoder.cs`), C7 (`PngFixture.Encode.cs`); `PngDecoderTests.EveryTypeDepthAndInterlace` and `PngDecoderTests.TransparencyVariants` are public theory data that Task 11 reuses.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the reference encoder and the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.Encode.cs`:

```csharp
namespace Darkraise.Imaging.Tests.Formats.Png;

// A reference PNG encoder for every colour type, bit depth and interlace mode, written from the PNG
// specification. It shares nothing with the engine's filters or its Adam7 table, so the decoder is never
// tested against its own arithmetic.
internal static partial class PngFixture
{
    private static readonly (int X0, int Y0, int Dx, int Dy)[] InterlacePasses =
    [
        (0, 0, 8, 8),
        (4, 0, 8, 8),
        (0, 4, 4, 8),
        (2, 0, 4, 4),
        (0, 2, 2, 4),
        (1, 0, 2, 2),
        (0, 1, 1, 2),
    ];

    private static readonly (int X0, int Y0, int Dx, int Dy)[] OnePass = [(0, 0, 1, 1)];

    public static int Channels(int colorType) =>
        colorType switch
        {
            0 or 3 => 1,
            4 => 2,
            2 => 3,
            _ => 4,
        };

    // samples holds one int per channel sample, row-major, in PNG channel order (grey; grey, alpha; R, G, B;
    // R, G, B, A; or a palette index). filter null cycles the five filter types row by row.
    public static byte[] Encode(
        int width,
        int height,
        int depth,
        int colorType,
        bool interlaced,
        int[] samples,
        int? filter = null,
        byte[]? palette = null,
        byte[]? transparency = null,
        IEnumerable<byte[]>? extra = null,
        int idatChunks = 1
    )
    {
        byte[] compressed = Zlib(Scanlines(width, height, depth, colorType, interlaced, samples, filter));
        var chunks = new List<byte[]> { Ihdr(width, height, depth, colorType, interlaced) };
        if (extra is not null)
            chunks.AddRange(extra);
        if (palette is not null)
            chunks.Add(Chunk("PLTE", palette));
        if (transparency is not null)
            chunks.Add(Chunk("tRNS", transparency));
        int perChunk = (compressed.Length + idatChunks - 1) / idatChunks;
        for (int offset = 0; offset < compressed.Length; offset += perChunk)
            chunks.Add(Chunk("IDAT", compressed[offset..Math.Min(compressed.Length, offset + perChunk)]));
        chunks.Add(Iend());
        return File([.. chunks]);
    }

    // The filtered scanlines before compression, for tests that damage the stream themselves.
    public static byte[] Scanlines(
        int width,
        int height,
        int depth,
        int colorType,
        bool interlaced,
        int[] samples,
        int? filter = null
    )
    {
        int channels = Channels(colorType);
        int unit = Math.Max(1, channels * depth / 8);
        using var raw = new MemoryStream();
        int rowIndex = 0;
        foreach (var (x0, y0, dx, dy) in interlaced ? InterlacePasses : OnePass)
        {
            int passWidth = width > x0 ? (width - x0 + dx - 1) / dx : 0;
            int passHeight = height > y0 ? (height - y0 + dy - 1) / dy : 0;
            if (passWidth == 0 || passHeight == 0)
                continue;
            int rowBytes = ((passWidth * channels * depth) + 7) / 8;
            var previous = new byte[rowBytes];
            for (int py = 0; py < passHeight; py++)
            {
                var packed = new byte[rowBytes];
                for (int px = 0; px < passWidth; px++)
                for (int c = 0; c < channels; c++)
                {
                    int value = samples[((((y0 + (py * dy)) * width) + x0 + (px * dx)) * channels) + c];
                    int index = (px * channels) + c;
                    if (depth == 16)
                    {
                        packed[index * 2] = (byte)(value >> 8);
                        packed[(index * 2) + 1] = (byte)value;
                    }
                    else if (depth == 8)
                    {
                        packed[index] = (byte)value;
                    }
                    else
                    {
                        int bit = index * depth;
                        packed[bit / 8] |= (byte)(value << (8 - depth - (bit % 8)));
                    }
                }

                int type = filter ?? (rowIndex % 5);
                raw.WriteByte((byte)type);
                for (int i = 0; i < rowBytes; i++)
                {
                    int left = i >= unit ? packed[i - unit] : 0;
                    int up = previous[i];
                    int upLeft = i >= unit ? previous[i - unit] : 0;
                    int predicted = type switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        _ => ReferencePaeth(left, up, upLeft),
                    };
                    raw.WriteByte((byte)(packed[i] - predicted));
                }
                previous = packed;
                rowIndex++;
            }
        }
        return raw.ToArray();
    }

    private static int ReferencePaeth(int left, int up, int upLeft)
    {
        int estimate = left + up - upLeft;
        int toLeft = Math.Abs(estimate - left);
        int toUp = Math.Abs(estimate - up);
        int toUpLeft = Math.Abs(estimate - upLeft);
        if (toLeft <= toUp && toLeft <= toUpLeft)
            return left;
        return toUp <= toUpLeft ? up : upLeft;
    }

    // Deterministic samples that use the whole range of the bit depth and differ per channel.
    public static int[] Samples(int width, int height, int depth, int colorType)
    {
        int channels = Channels(colorType);
        var samples = new int[width * height * channels];
        int range = 1 << depth;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        for (int c = 0; c < channels; c++)
            samples[(((y * width) + x) * channels) + c] = ((x * 7919) + (y * 104729) + (c * 15485) + 7) % range;
        return samples;
    }

    public static byte[] Palette(int entries)
    {
        var palette = new byte[entries * 3];
        for (int i = 0; i < palette.Length; i++)
            palette[i] = (byte)((i * 37) + 11);
        return palette;
    }

    // A palette image gets at most 200 entries, so an 8-bit one also holds indices past its palette.
    public static byte[]? PaletteFor(int colorType, int depth) => colorType == 3 ? Palette(Math.Min(1 << depth, 200)) : null;

    // A tRNS chunk that makes at least one pixel of Samples transparent: a colour key taken from the image
    // for grey and RGB, and for a palette either three entries ("partial") or one per entry ("full").
    public static byte[] Transparency(int colorType, string kind, int[] samples, byte[]? palette) =>
        colorType switch
        {
            0 => [(byte)(samples[5] >> 8), (byte)samples[5]],
            2 =>
            [
                (byte)(samples[12] >> 8),
                (byte)samples[12],
                (byte)(samples[13] >> 8),
                (byte)samples[13],
                (byte)(samples[14] >> 8),
                (byte)samples[14],
            ],
            _ when kind == "partial" => [0, 128, 255],
            _ => [.. Enumerable.Range(0, palette!.Length / 3).Select(i => (byte)(i * 13))],
        };
}
```

`tests/Darkraise.Imaging.Tests/Formats/Png/PngDecoderTests.cs`:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Portable]
public sealed class PngDecoderTests
{
    private const int W = 23;
    private const int H = 19;

    private static MemoryRasterSink Decode(byte[] file)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(file, sink, CancellationToken.None);
        return sink;
    }

    private static void AssertMalformed(byte[] file) =>
        Assert.Throws<MalformedFileException>(() => PngDecoder.Decode(file, new MemoryRasterSink(), CancellationToken.None));

    // What the samples mean as straight BGRA, worked out from the PNG specification rather than through
    // the engine's row converter.
    private static byte[] Expected(
        int width,
        int height,
        int depth,
        int colorType,
        int[] samples,
        byte[]? palette,
        byte[]? transparency
    )
    {
        bool wide = depth == 16;
        int max = (1 << depth) - 1;
        int channels = PngFixture.Channels(colorType);
        var pixels = new byte[width * height * (wide ? 8 : 4)];
        for (int i = 0; i < width * height; i++)
        {
            int r,
                g,
                b,
                a = max;
            int s = i * channels;
            switch (colorType)
            {
                case 0:
                    r = g = b = samples[s];
                    if (transparency is not null && samples[s] == ((transparency[0] << 8) | transparency[1]))
                    {
                        a = 0;
                        if (!wide)
                            r = g = b = 0;
                    }
                    break;
                case 2:
                    (r, g, b) = (samples[s], samples[s + 1], samples[s + 2]);
                    if (
                        transparency is not null
                        && r == ((transparency[0] << 8) | transparency[1])
                        && g == ((transparency[2] << 8) | transparency[3])
                        && b == ((transparency[4] << 8) | transparency[5])
                    )
                        a = 0;
                    break;
                case 3:
                    int index = samples[s];
                    bool known = (index * 3) + 2 < palette!.Length;
                    (r, g, b) = known ? (palette[index * 3], palette[(index * 3) + 1], palette[(index * 3) + 2]) : (0, 0, 0);
                    a = known && transparency is not null && index < transparency.Length ? transparency[index] : 255;
                    max = 255;
                    break;
                case 4:
                    r = g = b = samples[s];
                    a = samples[s + 1];
                    break;
                default:
                    (r, g, b, a) = (samples[s], samples[s + 1], samples[s + 2], samples[s + 3]);
                    break;
            }

            int[] bgra = [b, g, r, a];
            for (int c = 0; c < 4; c++)
            {
                if (wide)
                {
                    pixels[(i * 8) + (c * 2)] = (byte)bgra[c];
                    pixels[(i * 8) + (c * 2) + 1] = (byte)(bgra[c] >> 8);
                }
                else
                {
                    pixels[(i * 4) + c] = (byte)(bgra[c] * 255 / max);
                }
            }
        }
        return pixels;
    }

    public static TheoryData<int, int, bool> EveryTypeDepthAndInterlace()
    {
        (int ColorType, int Depth)[] combos =
        [
            (0, 1),
            (0, 2),
            (0, 4),
            (0, 8),
            (0, 16),
            (2, 8),
            (2, 16),
            (3, 1),
            (3, 2),
            (3, 4),
            (3, 8),
            (4, 8),
            (4, 16),
            (6, 8),
            (6, 16),
        ];
        var data = new TheoryData<int, int, bool>();
        foreach (var (colorType, depth) in combos)
        {
            data.Add(colorType, depth, false);
            data.Add(colorType, depth, true);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryTypeDepthAndInterlace))]
    public void Decode_EveryColourTypeAndDepth_GivesTheSpecifiedPixels(int colorType, int depth, bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);

        var sink = Decode(PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette));

        Assert.Equal(new SizeI(W, H), sink.Size);
        Assert.Equal(depth == 16 ? TileFormat.Bgra16 : TileFormat.Bgra8, sink.Format);
        Assert.Equal(1, sink.ExifOrientation);
        Assert.Equal(H, sink.RowsWritten);
        Assert.Equal(Expected(W, H, depth, colorType, samples, palette, null), sink.Pixels);
    }

    public static TheoryData<int, int, bool, string> TransparencyVariants()
    {
        var data = new TheoryData<int, int, bool, string>();
        foreach (bool interlaced in new[] { false, true })
        {
            foreach (int depth in new[] { 1, 2, 4, 8, 16 })
                data.Add(0, depth, interlaced, "key");
            foreach (int depth in new[] { 8, 16 })
                data.Add(2, depth, interlaced, "key");
            foreach (int depth in new[] { 1, 2, 4, 8 })
            {
                data.Add(3, depth, interlaced, "partial");
                data.Add(3, depth, interlaced, "full");
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(TransparencyVariants))]
    public void Decode_WithTransparency_GivesTheSpecifiedAlpha(int colorType, int depth, bool interlaced, string kind)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[] transparency = PngFixture.Transparency(colorType, kind, samples, palette);

        var sink = Decode(
            PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette, transparency: transparency)
        );

        byte[] expected = Expected(W, H, depth, colorType, samples, palette, transparency);
        Assert.Equal(expected, sink.Pixels);
        Assert.Contains(
            Enumerable.Range(0, W * H),
            i => expected[(i * sink.Format.BytesPerPixel) + sink.Format.BytesPerPixel - 1] == 0
        );
    }

    // Ruling: every 16-bit PNG opens deep, plain 16-bit grey included (WIC alone reduced that one to 8 bits).
    [Fact]
    public void Decode_SixteenBitGrey_KeepsSixteenBits()
    {
        var sink = Decode(PngFixture.Encode(2, 1, 16, 0, false, [0x1234, 0xFFFE]));

        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(new ushort[] { 0x1234, 0x1234, 0x1234, 0xFFFF }, sink.Pixel16At(0, 0));
        Assert.Equal(new ushort[] { 0xFFFE, 0xFFFE, 0xFFFE, 0xFFFF }, sink.Pixel16At(1, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Decode_EachFilterType_GivesTheSamePixels(int filter)
    {
        int[] samples = PngFixture.Samples(W, H, 8, 6);

        var sink = Decode(PngFixture.Encode(W, H, 8, 6, false, samples, filter));

        Assert.Equal(Expected(W, H, 8, 6, samples, null, null), sink.Pixels);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ImageDataSplitAcrossChunks_ReadsAsOneStream(bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, 16, 6);
        byte[] file = PngFixture.Encode(W, H, 16, 6, interlaced, samples, idatChunks: 7);

        Assert.Equal(7, PngFixture.ChunkTypes(file).Count(type => type == "IDAT"));
        Assert.Equal(Expected(W, H, 16, 6, samples, null, null), Decode(file).Pixels);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 9)]
    [InlineData(9, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 4)]
    [InlineData(8, 8)]
    [InlineData(9, 9)]
    public void Decode_SmallInterlacedImages_SkipTheEmptyPasses(int width, int height)
    {
        int[] samples = PngFixture.Samples(width, height, 8, 2);

        var sink = Decode(PngFixture.Encode(width, height, 8, 2, true, samples));

        Assert.Equal(Expected(width, height, 8, 2, samples, null, null), sink.Pixels);
    }

    // 600 rows is three 256-row bands, the last one partial.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ATallImage_CrossesBands(bool interlaced)
    {
        int[] samples = PngFixture.Samples(5, 600, 8, 6);

        var sink = Decode(PngFixture.Encode(5, 600, 8, 6, interlaced, samples));

        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(Expected(5, 600, 8, 6, samples, null, null), sink.Pixels);
    }

    [Fact]
    public void Decode_TheTestBuildersPngs_RoundTrips()
    {
        var size = new SizeI(300, 270);
        byte[] pixels8 = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        byte[] pixels16 = SyntheticImage.Bgra16(size.Width, size.Height, seed: 11);

        var sink8 = Decode(PngBuilder.FromBgra8(pixels8, size));
        var sink16 = Decode(PngBuilder.FromBgra16(pixels16, size));

        Assert.Equal(TileFormat.Bgra8, sink8.Format);
        Assert.Equal(pixels8, sink8.Pixels);
        Assert.Equal(TileFormat.Bgra16, sink16.Format);
        Assert.Equal(pixels16, sink16.Pixels);
    }

    [Fact]
    public void Decode_ReturnsTheProfileAndTheMetadataBlocks()
    {
        byte[] profile = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        byte[] exif = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8];
        byte[] xmp = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];
        byte[][] extra = [PngFixture.Iccp(profile), PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(xmp)];
        var sink = new MemoryRasterSink();

        var result = PngDecoder.Decode(
            PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6), extra: extra),
            sink,
            CancellationToken.None
        );

        Assert.Equal(profile, result.IccProfile);
        Assert.Equal(exif, result.Blocks.Exif);
        Assert.Equal(xmp, result.Blocks.Xmp);
        Assert.Equal(1, sink.ExifOrientation);
    }

    [Fact]
    public void Decode_WithoutMetadata_ReturnsNone()
    {
        var result = PngDecoder.Decode(
            PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6)),
            new MemoryRasterSink(),
            CancellationToken.None
        );

        Assert.Null(result.IccProfile);
        Assert.True(result.Blocks.IsEmpty);
    }

    [Fact]
    public void Decode_AnAnimatedPng_GivesItsDefaultImage()
    {
        int[] samples = PngFixture.Samples(4, 3, 8, 6);
        byte[][] animation = [PngFixture.Chunk("acTL", new byte[8]), PngFixture.Chunk("fcTL", new byte[26])];
        byte[] still = PngFixture.Encode(4, 3, 8, 6, false, samples, extra: animation);
        byte[] file = [.. still[..^12], .. PngFixture.Chunk("fdAT", [0, 0, 0, 1, 9, 9, 9, 9]), .. PngFixture.Iend()];

        Assert.Equal(Expected(4, 3, 8, 6, samples, null, null), Decode(file).Pixels);
    }

    [Fact]
    public void Decode_TruncatedImageData_IsMalformed()
    {
        byte[] scanlines = PngFixture.Scanlines(W, H, 8, 6, false, PngFixture.Samples(W, H, 8, 6));
        byte[] compressed = PngFixture.Zlib(scanlines);

        AssertMalformed(
            PngFixture.File(
                PngFixture.Ihdr(W, H, 8, 6),
                PngFixture.Chunk("IDAT", compressed[..(compressed.Length / 2)]),
                PngFixture.Iend()
            )
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_FewerRowsThanDeclared_IsMalformed(bool interlaced)
    {
        byte[] scanlines = PngFixture.Scanlines(W, H - 1, 8, 6, interlaced, PngFixture.Samples(W, H - 1, 8, 6));

        AssertMalformed(
            PngFixture.File(
                PngFixture.Ihdr(W, H, 8, 6, interlaced),
                PngFixture.Chunk("IDAT", PngFixture.Zlib(scanlines)),
                PngFixture.Iend()
            )
        );
    }

    [Fact]
    public void Decode_ImageDataThatIsNotZlib_IsMalformed() =>
        AssertMalformed(
            PngFixture.File(
                PngFixture.Ihdr(W, H, 8, 6),
                PngFixture.Chunk("IDAT", [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]),
                PngFixture.Iend()
            )
        );

    [Fact]
    public void Decode_AnUnknownFilterType_IsMalformed()
    {
        byte[] scanlines = PngFixture.Scanlines(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6), filter: 0);
        scanlines[13] = 9; // the second row's filter byte

        AssertMalformed(
            PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6), PngFixture.Chunk("IDAT", PngFixture.Zlib(scanlines)), PngFixture.Iend())
        );
    }

    // The declared size reaches the sink before a single row is read, and the engine's sink refuses it.
    [Fact]
    public void Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSinkBeforeAnyRowIsRead()
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(100_000, 100_000, 8, 6),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[16])),
            PngFixture.Iend()
        );
        using var sink = new TileRasterSink(TileStore.CreateForTests(64L * 1024 * 1024));

        var ex = Assert.Throws<MalformedFileException>(() => PngDecoder.Decode(file, sink, CancellationToken.None));

        Assert.Contains("exceed limits", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_WhenCancelled_Throws(bool interlaced)
    {
        byte[] file = PngFixture.Encode(W, H, 8, 6, interlaced, PngFixture.Samples(W, H, 8, 6));

        Assert.Throws<OperationCanceledException>(() =>
            PngDecoder.Decode(file, new MemoryRasterSink(), new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void Decode_ThroughTheEnginesSink_FillsATileSurface()
    {
        var size = new SizeI(300, 270);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        using var sink = new TileRasterSink(store);

        PngDecoder.Decode(PngBuilder.FromBgra8(pixels, size), sink, CancellationToken.None);
        DecodedImage image = sink.Complete(out var delta);
        try
        {
            Assert.Equal(size, image.Surface.Size);
            using var lease = image.Surface.ReadTile(new TileIndex(1, 1));
            int source = ((256 * size.Width) + 256) * 4;
            Assert.True(lease.Pixels[..4].SequenceEqual(pixels.AsSpan(source, 4)));
        }
        finally
        {
            delta.ReleaseAfters();
            delta.Dispose();
        }
    }
}
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with CS0103 errors naming `PngDecoder`.

- [ ] **Step 3: Write the decoder**

`src/Darkraise.Imaging/Formats/Png/PngDecoder.cs`:

```csharp
using System.Buffers;
using System.IO.Compression;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Png;

internal readonly record struct PngDecodeResult(byte[]? IccProfile, MetadataBlocks Blocks);

// Decodes a PNG's default image into a sink. The sink checks the declared size against DocumentLimits in
// Begin, before anything is allocated, and the decoder never inflates more than the rows it expects.
internal static class PngDecoder
{
    private const int BandRows = TileFormat.TileSize;

    private static readonly (int X0, int Y0, int Dx, int Dy)[] Adam7 =
    [
        (0, 0, 8, 8),
        (4, 0, 8, 8),
        (0, 4, 4, 8),
        (2, 0, 4, 4),
        (0, 2, 2, 4),
        (1, 0, 2, 2),
        (0, 1, 1, 2),
    ];

    public static PngDecodeResult Decode(ReadOnlyMemory<byte> file, IRasterSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var png = PngChunkReader.Read(file);
        var header = png.Header;
        var converter = new PngRowConverter(header, png.Palette, png.Transparency);
        sink.Begin(new SizeI(header.Width, header.Height), converter.OutputFormat);
        try
        {
            using var zlib = new ZLibStream(new SegmentStream(png.ImageData), CompressionMode.Decompress);
            if (header.Interlaced)
                DecodeInterlaced(zlib, header, converter, sink, ct);
            else
                DecodeSequential(zlib, header, converter, sink, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new MalformedFileException("The PNG image data is truncated or corrupt.", ex);
        }
        return new PngDecodeResult(png.IccProfile, new MetadataBlocks(png.Exif, png.Xmp));
    }

    private static void DecodeSequential(
        Stream zlib,
        PngHeader header,
        PngRowConverter converter,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int rowBytes = header.RowBytes(header.Width);
        int stride = header.Width * converter.OutputFormat.BytesPerPixel;
        byte[] current = ArrayPool<byte>.Shared.Rent(rowBytes);
        byte[] previous = ArrayPool<byte>.Shared.Rent(rowBytes);
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * Math.Min(BandRows, header.Height));
        try
        {
            Array.Clear(previous, 0, rowBytes);
            Span<byte> filter = stackalloc byte[1];
            for (int bandY = 0; bandY < header.Height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, header.Height - bandY);
                for (int r = 0; r < rows; r++)
                {
                    var row = current.AsSpan(0, rowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, rowBytes), header.FilterUnit);
                    converter.Convert(row, header.Width, band.AsSpan(r * stride, stride));
                    (current, previous) = (previous, current);
                }
                sink.WriteRows(bandY, rows, band.AsSpan(0, rows * stride), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current);
            ArrayPool<byte>.Shared.Return(previous);
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    // Each pass is a small image of its own; its pixels scatter into one full buffer, which every pass
    // together covers exactly once, so the buffer needs no clearing.
    private static void DecodeInterlaced(
        Stream zlib,
        PngHeader header,
        PngRowConverter converter,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int bpp = converter.OutputFormat.BytesPerPixel;
        int stride = header.Width * bpp;
        byte[] image = GC.AllocateUninitializedArray<byte>(checked(stride * header.Height));
        int maxRowBytes = header.RowBytes(header.Width);
        byte[] current = ArrayPool<byte>.Shared.Rent(maxRowBytes);
        byte[] previous = ArrayPool<byte>.Shared.Rent(maxRowBytes);
        byte[] converted = ArrayPool<byte>.Shared.Rent(stride);
        try
        {
            Span<byte> filter = stackalloc byte[1];
            foreach (var (x0, y0, dx, dy) in Adam7)
            {
                ct.ThrowIfCancellationRequested();
                int passWidth = header.Width > x0 ? (header.Width - x0 + dx - 1) / dx : 0;
                int passHeight = header.Height > y0 ? (header.Height - y0 + dy - 1) / dy : 0;
                if (passWidth == 0 || passHeight == 0)
                    continue;
                int rowBytes = header.RowBytes(passWidth);
                Array.Clear(previous, 0, rowBytes);
                for (int r = 0; r < passHeight; r++)
                {
                    var row = current.AsSpan(0, rowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, rowBytes), header.FilterUnit);
                    converter.Convert(row, passWidth, converted);
                    int y = y0 + (r * dy);
                    for (int i = 0; i < passWidth; i++)
                        converted.AsSpan(i * bpp, bpp).CopyTo(image.AsSpan((y * stride) + ((x0 + (i * dx)) * bpp), bpp));
                    (current, previous) = (previous, current);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current);
            ArrayPool<byte>.Shared.Return(previous);
            ArrayPool<byte>.Shared.Return(converted);
        }
        sink.WriteRows(0, header.Height, image, stride);
    }

    // The IDAT payloads in file order, read as the one zlib stream they form together.
    private sealed class SegmentStream(IReadOnlyList<ReadOnlyMemory<byte>> segments) : Stream
    {
        private int _segment;
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(Span<byte> buffer)
        {
            while (_segment < segments.Count)
            {
                var remaining = segments[_segment].Span[_offset..];
                if (remaining.IsEmpty)
                {
                    _segment++;
                    _offset = 0;
                    continue;
                }
                int n = Math.Min(remaining.Length, buffer.Length);
                remaining[..n].CopyTo(buffer);
                _offset += n;
                return n;
            }
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Png`
Expected: `failed 0`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Png/PngDecoder.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.Encode.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngDecoderTests.cs
git add src/Darkraise.Imaging/Formats/Png/PngDecoder.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngFixture.Encode.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngDecoderTests.cs
git commit -m "feat(imaging): add the PNG decoder"
```

---

### Task 9: The PNG encoder

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Png/PngEncoder.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/Png/PngEncoderTests.cs`

**Interfaces:**
- Consumes: C2, C5 (`PngChunkReader.Signature`, `PngColorType`, `PngFilters.FilterBest`, and `PngDecoder` in the tests), C7.
- Produces: C5 (`PngEncoder.cs`).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/Png/PngEncoderTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Portable]
public sealed class PngEncoderTests
{
    private static MemoryRasterSink Decode(byte[] file)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(file, sink, CancellationToken.None);
        return sink;
    }

    // Noise does not compress, so the image data is as large as the pixels.
    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        uint state = 2463534242;
        for (int i = 0; i < length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            bytes[i] = (byte)state;
        }
        return bytes;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(37, 29)]
    [InlineData(300, 270)]
    public void Encode_Bgra8_DecodesBackToTheSamePixels(int width, int height)
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(width, height);

        var sink = Decode(PngEncoder.Encode(pixels, new SizeI(width, height), TileFormat.Bgra8));

        Assert.Equal(new SizeI(width, height), sink.Size);
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(37, 29)]
    [InlineData(300, 270)]
    public void Encode_Bgra16_DecodesBackToTheSamePixels(int width, int height)
    {
        byte[] pixels = SyntheticImage.Bgra16(width, height, seed: 11);

        var sink = Decode(PngEncoder.Encode(pixels, new SizeI(width, height), TileFormat.Bgra16));

        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 16)]
    public void Encode_WritesAnRgbaImageWithNoAncillaryChunks(bool wide, int depth)
    {
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] file = PngEncoder.Encode(new byte[5 * 3 * format.BytesPerPixel], new SizeI(5, 3), format);

        var png = PngChunkReader.Read(file);

        Assert.Equal(new PngHeader(5, 3, depth, PngColorType.Rgba, Interlaced: false), png.Header);
        Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, PngFixture.ChunkTypes(file));
    }

    [Fact]
    public void Encode_IsDeterministic()
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(64, 48);

        Assert.Equal(
            PngEncoder.Encode(pixels, new SizeI(64, 48), TileFormat.Bgra8),
            PngEncoder.Encode(pixels, new SizeI(64, 48), TileFormat.Bgra8)
        );
    }

    [Fact]
    public void Encode_SplitsLargeImageDataIntoOneMebibyteChunks()
    {
        var size = new SizeI(700, 700);
        byte[] pixels = Noise(size.Width * size.Height * 4);

        byte[] file = PngEncoder.Encode(pixels, size, TileFormat.Bgra8);

        var segments = PngChunkReader.Read(file).ImageData;
        Assert.True(segments.Count >= 2);
        Assert.All(segments.Take(segments.Count - 1), segment => Assert.Equal(1024 * 1024, segment.Length));
        Assert.InRange(segments[^1].Length, 1, 1024 * 1024);
        Assert.Equal(pixels, Decode(file).Pixels);
    }

    [Fact]
    public void Encode_ReadsOnlyTheImageFromALongerBuffer()
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(6, 4);
        byte[] padded = [.. pixels, 1, 2, 3, 4, 5];

        Assert.Equal(pixels, Decode(PngEncoder.Encode(padded, new SizeI(6, 4), TileFormat.Bgra8)).Pixels);
    }

    [Fact]
    public void Encode_AnAlphaOnlyFormat_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PngEncoder.Encode(new byte[4], new SizeI(2, 2), TileFormat.Alpha8));

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    public void Encode_AnEmptySize_IsRefused(int width, int height) =>
        Assert.Throws<FileFormatException>(() => PngEncoder.Encode(new byte[64], new SizeI(width, height), TileFormat.Bgra8));

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused() =>
        Assert.Throws<FileFormatException>(() => PngEncoder.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4), TileFormat.Bgra8));
}
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with CS0103 errors naming `PngEncoder`.

- [ ] **Step 3: Write the encoder**

`src/Darkraise.Imaging/Formats/Png/PngEncoder.cs`:

```csharp
using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Png;

// Packed straight BGRA in; an RGBA PNG (colour type 6) at 8 or 16 bits per channel out, with no ancillary
// chunks. Deterministic: the same pixels always give the same bytes.
internal static class PngEncoder
{
    private const int IdatChunkBytes = 1024 * 1024;

    public static byte[] Encode(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format)
    {
        if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
            throw new ArgumentException($"PNG encodes Bgra8 or Bgra16, not {format}.", nameof(format));
        if (size.Width <= 0 || size.Height <= 0)
            throw new FileFormatException($"Invalid encode dimensions {size.Width}x{size.Height}.");
        int bpp = format.BytesPerPixel;
        long needed = (long)size.Width * size.Height * bpp;
        if (pixels.Length < needed)
            throw new FileFormatException($"Pixel buffer too small for {size.Width}x{size.Height}: {pixels.Length} < {needed}.");

        bool wide = format == TileFormat.Bgra16;
        int rowBytes = checked(size.Width * bpp);
        byte[] rgba = new byte[rowBytes];
        byte[] previous = new byte[rowBytes];
        byte[] filtered = new byte[rowBytes + 1];
        byte[] scratch = new byte[rowBytes];
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (int y = 0; y < size.Height; y++)
            {
                var source = pixels.Slice(y * rowBytes, rowBytes);
                if (wide)
                    ToRgba16(source, rgba);
                else
                    ToRgba8(source, rgba);
                PngFilters.FilterBest(rgba, previous, bpp, filtered, scratch);
                zlib.Write(filtered);
                (rgba, previous) = (previous, rgba);
            }
        }

        using var output = new MemoryStream();
        output.Write(PngChunkReader.Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, size.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], size.Height);
        ihdr[8] = (byte)(wide ? 16 : 8);
        ihdr[9] = (byte)PngColorType.Rgba;
        WriteChunk(output, "IHDR"u8, ihdr);
        var data = compressed.GetBuffer().AsSpan(0, (int)compressed.Length);
        for (int offset = 0; offset < data.Length; offset += IdatChunkBytes)
            WriteChunk(output, "IDAT"u8, data.Slice(offset, Math.Min(IdatChunkBytes, data.Length - offset)));
        WriteChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        byte[] typed = new byte[4 + data.Length];
        type.CopyTo(typed);
        data.CopyTo(typed.AsSpan(4));
        output.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(word, Crc32.Compute(typed));
        output.Write(word);
    }

    private static void ToRgba8(ReadOnlySpan<byte> bgra, Span<byte> rgba)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }
    }

    // Little-endian B, G, R, A in; big-endian R, G, B, A out.
    private static void ToRgba16(ReadOnlySpan<byte> bgra, Span<byte> rgba)
    {
        for (int i = 0; i < bgra.Length; i += 8)
        {
            rgba[i] = bgra[i + 5];
            rgba[i + 1] = bgra[i + 4];
            rgba[i + 2] = bgra[i + 3];
            rgba[i + 3] = bgra[i + 2];
            rgba[i + 4] = bgra[i + 1];
            rgba[i + 5] = bgra[i];
            rgba[i + 6] = bgra[i + 7];
            rgba[i + 7] = bgra[i + 6];
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Png`
Expected: `failed 0`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Png/PngEncoder.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngEncoderTests.cs
git add src/Darkraise.Imaging/Formats/Png/PngEncoder.cs tests/Darkraise.Imaging.Tests/Formats/Png/PngEncoderTests.cs
git commit -m "feat(imaging): add the PNG encoder"
```

---

### Task 10: The BMP reader

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Bmp/BmpDecoder.cs`, `tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpFixture.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpDecoderTests.cs`

**Interfaces:**
- Consumes: C2.
- Produces: C6, C7 (`BmpFixture.cs`).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the fixture and the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpFixture.cs`:

```csharp
using System.Buffers.Binary;

namespace Darkraise.Imaging.Tests.Formats.Bmp;

// Builds .bmp files field by field for the managed reader's tests: any header size, bit count and
// compression, with the palette and colour masks placed where each header version keeps them.
internal static class BmpFixture
{
    // A 12-byte header is the OS/2 core header (16-bit size fields, no compression field). Masks follow a
    // 40-byte header as extra bytes; a larger header holds as many of them as fit from header offset 40.
    public static byte[] Build(
        int headerSize,
        int width,
        int height,
        int bitCount,
        int compression,
        byte[] pixels,
        byte[]? palette = null,
        uint[]? masks = null,
        int colorsUsed = 0
    )
    {
        int masksAfter = headerSize == 40 && masks is not null ? masks.Length * 4 : 0;
        int pixelOffset = 14 + headerSize + masksAfter + (palette?.Length ?? 0);
        var file = new byte[pixelOffset + pixels.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), pixelOffset);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), headerSize);
        if (headerSize == 12)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(20), (ushort)height);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(22), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), (ushort)bitCount);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), height);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(26), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(28), (ushort)bitCount);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(30), compression);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), pixels.Length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(46), colorsUsed);
            if (masks is not null)
            {
                int fit = headerSize == 40 ? masks.Length : Math.Min(masks.Length, (headerSize - 40) / 4);
                for (int i = 0; i < fit; i++)
                    BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(54 + (i * 4)), masks[i]);
            }
        }
        palette?.CopyTo(file, 14 + headerSize + masksAfter);
        pixels.CopyTo(file, pixelOffset);
        return file;
    }

    // valueAt(x, y) is the raw pixel value for image row y, 0 at the top: a palette index, a 16-bit or 32-bit
    // word, or B | G << 8 | R << 16 for 24 bits. Rows are padded to four bytes and stored bottom-up unless
    // topDown.
    public static byte[] Rows(int width, int height, int bitCount, Func<int, int, uint> valueAt, bool topDown = false)
    {
        int stride = ((width * bitCount) + 31) / 32 * 4;
        var data = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            var row = data.AsSpan((topDown ? y : height - 1 - y) * stride, stride);
            for (int x = 0; x < width; x++)
            {
                uint value = valueAt(x, y);
                switch (bitCount)
                {
                    case 1:
                    case 4:
                    case 8:
                        int bit = x * bitCount;
                        row[bit / 8] |= (byte)(value << (8 - bitCount - (bit % 8)));
                        break;
                    case 16:
                        BinaryPrimitives.WriteUInt16LittleEndian(row[(x * 2)..], (ushort)value);
                        break;
                    case 24:
                        row[x * 3] = (byte)value;
                        row[(x * 3) + 1] = (byte)(value >> 8);
                        row[(x * 3) + 2] = (byte)(value >> 16);
                        break;
                    default:
                        BinaryPrimitives.WriteUInt32LittleEndian(row[(x * 4)..], value);
                        break;
                }
            }
        }
        return data;
    }

    // Entries are B, G, R, and for entrySize 4 a reserved byte that a reader must ignore.
    public static byte[] Palette(int entries, int entrySize)
    {
        var palette = new byte[entries * entrySize];
        for (int i = 0; i < entries; i++)
        {
            palette[i * entrySize] = (byte)((i * 29) + 3);
            palette[(i * entrySize) + 1] = (byte)((i * 53) + 7);
            palette[(i * entrySize) + 2] = (byte)((i * 97) + 1);
            if (entrySize == 4)
                palette[(i * entrySize) + 3] = 0x5A;
        }
        return palette;
    }
}
```

`tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpDecoderTests.cs`:

```csharp
using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Bmp;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Bmp;

// Expected pixels are worked out by hand from the BMP layout and the channel rules the reader pins (a narrow
// channel widens by bit replication, alpha counts only for 32-bit B-G-R-A bitfields with a V4 or V5 header,
// an unpainted pixel is opaque black). The Windows suite compares the same files with WIC.
[Portable]
public sealed class BmpDecoderTests
{
    private const int W = 5;
    private const int H = 3;
    private const int BiRgb = 0;
    private const int BiRle8 = 1;
    private const int BiRle4 = 2;
    private const int BiBitfields = 3;

    private static readonly uint[] Bgra8888 = [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000];

    private static MemoryRasterSink Decode(byte[] file)
    {
        var sink = new MemoryRasterSink();
        BmpDecoder.Decode(file, sink, CancellationToken.None);
        return sink;
    }

    private static void AssertMalformed(byte[] file) =>
        Assert.Throws<MalformedFileException>(() => BmpDecoder.Decode(file, new MemoryRasterSink(), CancellationToken.None));

    private static byte[] Patched(byte[] file, int offset, int value)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    // Every pixel from a function of its position; (x, y) with y = 0 at the top.
    private static byte[] Pixels(int width, int height, Func<int, int, (byte B, byte G, byte R, byte A)> at)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var (b, g, r, a) = at(x, y);
            int o = ((y * width) + x) * 4;
            (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]) = (b, g, r, a);
        }
        return pixels;
    }

    private static uint Colour24(int x, int y) => (uint)((x * 0x0A0B0C) + (y * 0x030507) + 0x102030) & 0xFFFFFF;

    private static uint Colour32(int x, int y) => (uint)((x * 0x01030507) + (y * 0x0B0D1113)) | 0x10000000u;

    private static uint Index(int x, int y, int bits) => (uint)(((x * 7) + (y * 13) + 5) % (1 << bits));

    private static (byte, byte, byte, byte) Opaque24(int x, int y)
    {
        uint v = Colour24(x, y);
        return ((byte)v, (byte)(v >> 8), (byte)(v >> 16), 255);
    }

    private static (byte, byte, byte, byte) FromPalette(byte[] palette, int entrySize, uint index) =>
        (index + 1) * entrySize <= palette.Length
            ? (palette[index * entrySize], palette[(index * entrySize) + 1], palette[(index * entrySize) + 2], (byte)255)
            : ((byte)0, (byte)0, (byte)0, (byte)255);

    [Fact]
    public void Decode_ReportsBgra8_AndNoOrientation()
    {
        var sink = Decode(BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24)));

        Assert.Equal(new SizeI(W, H), sink.Size);
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        Assert.Equal(1, sink.ExifOrientation);
        Assert.Equal(H, sink.RowsWritten);
    }

    [Theory]
    [InlineData(40, false)]
    [InlineData(40, true)]
    [InlineData(12, false)]
    [InlineData(108, false)]
    [InlineData(124, true)]
    public void Decode_24Bit_ReadsRowsInEitherOrder(int headerSize, bool topDown)
    {
        byte[] file = BmpFixture.Build(headerSize, W, topDown ? -H : H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24, topDown));

        Assert.Equal(Pixels(W, H, Opaque24), Decode(file).Pixels);
    }

    [Fact]
    public void Decode_24Bit_NeedsNoPaddingAfterTheLastRow()
    {
        byte[] file = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        Assert.Equal(Pixels(W, H, Opaque24), Decode(file[..^1]).Pixels);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(108)]
    [InlineData(124)]
    public void Decode_32BitRgb_IgnoresTheFourthByte(int headerSize)
    {
        byte[] file = BmpFixture.Build(
            headerSize,
            W,
            H,
            32,
            BiRgb,
            BmpFixture.Rows(W, H, 32, Colour32),
            masks: headerSize == 40 ? null : Bgra8888
        );

        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)v, (byte)(v >> 8), (byte)(v >> 16), 255);
                }
            ),
            Decode(file).Pixels
        );
    }

    [Theory]
    [InlineData(108, true)]
    [InlineData(124, true)]
    [InlineData(56, false)]
    [InlineData(52, false)]
    [InlineData(40, false)]
    public void Decode_32BitBitfields_HonoursAlphaOnlyWithAV4OrV5Header(int headerSize, bool alphaCounts)
    {
        byte[] file = BmpFixture.Build(headerSize, W, H, 32, BiBitfields, BmpFixture.Rows(W, H, 32, Colour32), masks: Bgra8888);

        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)v, (byte)(v >> 8), (byte)(v >> 16), alphaCounts ? (byte)(v >> 24) : (byte)255);
                }
            ),
            Decode(file).Pixels
        );
    }

    // Alpha counts for the exact B-G-R-A 8-8-8-8 layout only; any other mask set reads opaque while its
    // colour masks still apply.
    [Fact]
    public void Decode_32BitBitfields_WithOtherMasks_ReadsOpaque()
    {
        byte[] rows = BmpFixture.Rows(W, H, 32, Colour32);

        byte[] swapped = BmpFixture.Build(
            108,
            W,
            H,
            32,
            BiBitfields,
            rows,
            masks: [0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000]
        );
        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255);
                }
            ),
            Decode(swapped).Pixels
        );

        byte[] narrowAlpha = Decode(
            BmpFixture.Build(108, W, H, 32, BiBitfields, rows, masks: [0x00FF0000, 0x0000FF00, 0x000000FF, 0x7F000000])
        ).Pixels;
        Assert.All(Enumerable.Range(0, W * H), i => Assert.Equal(255, narrowAlpha[(i * 4) + 3]));

        byte[] tenBit = BmpFixture.Build(
            108,
            W,
            H,
            32,
            BiBitfields,
            rows,
            masks: [0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000]
        );
        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)((v & 0x3FF) >> 2), (byte)(((v >> 10) & 0x3FF) >> 2), (byte)(((v >> 20) & 0x3FF) >> 2), 255);
                }
            ),
            Decode(tenBit).Pixels
        );
    }

    [Fact]
    public void Decode_16BitRgb_Is555_WidenedByBitReplication()
    {
        // red 16, green 1, blue 31; then white; then black.
        uint[] words = [(16u << 10) | (1u << 5) | 31u, 0x7FFF, 0x0000];
        byte[] file = BmpFixture.Build(40, 3, 1, 16, BiRgb, BmpFixture.Rows(3, 1, 16, (x, _) => words[x]));

        Assert.Equal(new byte[] { 255, 8, 132, 255, 255, 255, 255, 255, 0, 0, 0, 255 }, Decode(file).Pixels);
    }

    [Fact]
    public void Decode_16BitBitfields_Reads565()
    {
        // red 31, green 32, blue 0; then green 63 alone.
        uint[] words = [(31u << 11) | (32u << 5), 63u << 5];
        byte[] file = BmpFixture.Build(
            40,
            2,
            1,
            16,
            BiBitfields,
            BmpFixture.Rows(2, 1, 16, (x, _) => words[x]),
            masks: [0xF800, 0x07E0, 0x001F]
        );

        Assert.Equal(new byte[] { 0, 130, 255, 255, 0, 255, 0, 255 }, Decode(file).Pixels);
    }

    [Fact]
    public void Decode_16BitBitfields_4444_ReadsOpaque()
    {
        byte[] file = BmpFixture.Build(
            108,
            1,
            1,
            16,
            BiBitfields,
            BmpFixture.Rows(1, 1, 16, (_, _) => 0x3A50),
            masks: [0x0F00, 0x00F0, 0x000F, 0xF000]
        );

        Assert.Equal(new byte[] { 0x00, 0x55, 0xAA, 255 }, Decode(file).Pixels);
    }

    [Theory]
    [InlineData(1, 40)]
    [InlineData(4, 40)]
    [InlineData(8, 40)]
    [InlineData(1, 12)]
    [InlineData(4, 12)]
    [InlineData(8, 12)]
    [InlineData(8, 124)]
    public void Decode_Indexed_LooksUpThePalette(int bits, int headerSize)
    {
        int entrySize = headerSize == 12 ? 3 : 4;
        byte[] palette = BmpFixture.Palette(1 << bits, entrySize);
        byte[] file = BmpFixture.Build(
            headerSize,
            W,
            H,
            bits,
            BiRgb,
            BmpFixture.Rows(W, H, bits, (x, y) => Index(x, y, bits)),
            palette
        );

        Assert.Equal(Pixels(W, H, (x, y) => FromPalette(palette, entrySize, Index(x, y, bits))), Decode(file).Pixels);
    }

    [Fact]
    public void Decode_AnIndexPastADeclaredShortPalette_IsOpaqueBlack()
    {
        byte[] palette = BmpFixture.Palette(10, 4);
        byte[] file = BmpFixture.Build(
            40,
            W,
            H,
            8,
            BiRgb,
            BmpFixture.Rows(W, H, 8, (x, y) => Index(x, y, 8)),
            palette,
            colorsUsed: 10
        );

        byte[] pixels = Decode(file).Pixels;

        Assert.Equal(Pixels(W, H, (x, y) => FromPalette(palette, 4, Index(x, y, 8))), pixels);
        Assert.Contains(Enumerable.Range(0, W * H), i => Index(i % W, i / W, 8) >= 10);
    }

    // The header claims the full 256 colours but only four fit before the pixels: the reader keeps the four.
    [Fact]
    public void Decode_APaletteCutShortByThePixelOffset_KeepsWhatFits()
    {
        byte[] palette = BmpFixture.Palette(4, 4);
        byte[] file = BmpFixture.Build(40, W, H, 8, BiRgb, BmpFixture.Rows(W, H, 8, (x, y) => Index(x, y, 8)), palette);

        Assert.Equal(Pixels(W, H, (x, y) => FromPalette(palette, 4, Index(x, y, 8))), Decode(file).Pixels);
    }

    private static byte[] Painted(int width, int height, byte[] palette, params (int X, int YFromBottom, int Index)[] dots)
    {
        byte[] pixels = Pixels(width, height, (_, _) => (0, 0, 0, 255));
        foreach (var (x, yFromBottom, index) in dots)
        {
            int o = (((height - 1 - yFromBottom) * width) + x) * 4;
            (pixels[o], pixels[o + 1], pixels[o + 2]) = (palette[index * 4], palette[(index * 4) + 1], palette[(index * 4) + 2]);
        }
        return pixels;
    }

    [Fact]
    public void Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestBlack()
    {
        byte[] palette = BmpFixture.Palette(256, 4);
        // Three of colour 2; four literal pixels; end of line; two of colour 5; jump right 2 and up 1; four of
        // colour 3; end of bitmap.
        byte[] stream = [3, 2, 0, 4, 9, 8, 7, 6, 0, 0, 2, 5, 0, 2, 2, 1, 4, 3, 0, 1];

        byte[] pixels = Decode(BmpFixture.Build(40, 13, 7, 8, BiRle8, stream, palette)).Pixels;

        Assert.Equal(
            Painted(
                13,
                7,
                palette,
                (0, 0, 2),
                (1, 0, 2),
                (2, 0, 2),
                (3, 0, 9),
                (4, 0, 8),
                (5, 0, 7),
                (6, 0, 6),
                (0, 1, 5),
                (1, 1, 5),
                (4, 2, 3),
                (5, 2, 3),
                (6, 2, 3),
                (7, 2, 3)
            ),
            pixels
        );
    }

    [Fact]
    public void Decode_Rle4_AlternatesNibbles()
    {
        byte[] palette = BmpFixture.Palette(16, 4);
        // Five alternating 1, 2; three literal pixels 4, 5, 6; end of line; jump right 3; six alternating
        // 9, 10; end of bitmap.
        byte[] stream = [5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1];

        byte[] pixels = Decode(BmpFixture.Build(40, 13, 7, 4, BiRle4, stream, palette)).Pixels;

        Assert.Equal(
            Painted(
                13,
                7,
                palette,
                (0, 0, 1),
                (1, 0, 2),
                (2, 0, 1),
                (3, 0, 2),
                (4, 0, 1),
                (5, 0, 4),
                (6, 0, 5),
                (7, 0, 6),
                (3, 1, 9),
                (4, 1, 10),
                (5, 1, 9),
                (6, 1, 10),
                (7, 1, 9),
                (8, 1, 10)
            ),
            pixels
        );
    }

    [Fact]
    public void Decode_Rle8_DropsWritesPastTheRow_AndStopsWhereAStreamEnds()
    {
        byte[] palette = BmpFixture.Palette(256, 4);

        byte[] overrun = Decode(BmpFixture.Build(40, 4, 2, 8, BiRle8, [9, 1, 0, 1], palette)).Pixels;
        Assert.Equal(Painted(4, 2, palette, (0, 0, 1), (1, 0, 1), (2, 0, 1), (3, 0, 1)), overrun);

        // An absolute run of four with one byte left.
        byte[] cut = Decode(BmpFixture.Build(40, 4, 2, 8, BiRle8, [2, 7, 0, 4, 9], palette)).Pixels;
        Assert.Equal(Painted(4, 2, palette, (0, 0, 7), (1, 0, 7)), cut);
    }

    [Fact]
    public void Decode_ATallImage_CrossesBands()
    {
        byte[] file = BmpFixture.Build(40, 3, 600, 24, BiRgb, BmpFixture.Rows(3, 600, 24, Colour24));

        var sink = Decode(file);

        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(Pixels(3, 600, Opaque24), sink.Pixels);
    }

    [Fact]
    public void Decode_NotABmp_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        AssertMalformed([]);
        AssertMalformed(valid[..25]);
        AssertMalformed([(byte)'X', .. valid[1..]]);
    }

    [Fact]
    public void Decode_AnUnsupportedOrTruncatedHeader_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        AssertMalformed(Patched(valid, 14, 16));
        AssertMalformed(Patched(valid, 14, 64));
        AssertMalformed(Patched(BmpFixture.Build(40, 1, 1, 24, BiRgb, new byte[4]), 14, 124));
    }

    [Fact]
    public void Decode_AnInvalidSize_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        AssertMalformed(Patched(valid, 18, 0));
        AssertMalformed(Patched(valid, 18, -W));
        AssertMalformed(Patched(valid, 22, 0));
        AssertMalformed(Patched(valid, 22, int.MinValue));
    }

    [Theory]
    [InlineData(40, 2, BiRgb)]
    [InlineData(40, 48, BiRgb)]
    [InlineData(12, 16, BiRgb)]
    [InlineData(40, 24, BiBitfields)]
    [InlineData(40, 8, BiBitfields)]
    [InlineData(40, 4, BiRle8)]
    [InlineData(40, 8, BiRle4)]
    [InlineData(40, 24, 4)]
    [InlineData(40, 32, 6)]
    public void Decode_ABitCountTheCompressionCannotHave_IsMalformed(int headerSize, int bitCount, int compression) =>
        AssertMalformed(BmpFixture.Build(headerSize, W, H, bitCount, compression, new byte[4096], BmpFixture.Palette(16, 4)));

    [Fact]
    public void Decode_TopDownRle_IsMalformed() =>
        AssertMalformed(BmpFixture.Build(40, 4, -2, 8, BiRle8, [2, 7, 0, 1], BmpFixture.Palette(256, 4)));

    [Fact]
    public void Decode_TruncatedPixelsOrMasks_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));
        byte[] bitfields = BmpFixture.Build(40, 1, 1, 32, BiBitfields, new byte[4], masks: [0x00FF0000, 0x0000FF00, 0x000000FF]);

        AssertMalformed(valid[..^2]);
        AssertMalformed(Patched(valid, 10, valid.Length + 1));
        AssertMalformed(bitfields[..60]);
    }

    [Fact]
    public void Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSink()
    {
        byte[] file = BmpFixture.Build(40, 100_000, 100_000, 8, BiRle8, [0, 1], BmpFixture.Palette(256, 4));
        using var sink = new TileRasterSink(TileStore.CreateForTests(64L * 1024 * 1024));

        var ex = Assert.Throws<MalformedFileException>(() => BmpDecoder.Decode(file, sink, CancellationToken.None));

        Assert.Contains("exceed limits", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_WhenCancelled_Throws()
    {
        byte[] file = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        Assert.Throws<OperationCanceledException>(() =>
            BmpDecoder.Decode(file, new MemoryRasterSink(), new CancellationToken(canceled: true))
        );
    }
}
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with errors naming `BmpDecoder` and the namespace `Darkraise.Imaging.Formats.Bmp`.

- [ ] **Step 3: Write the reader**

`src/Darkraise.Imaging/Formats/Bmp/BmpDecoder.cs`:

```csharp
using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Bmp;

// Decodes a .bmp file into a sink as straight Bgra8. The channel rules follow what WIC does with the same
// files: a channel narrower than 8 bits widens by bit replication, 32-bit BI_RGB ignores the fourth byte,
// alpha counts only for the 32-bit BI_BITFIELDS B-G-R-A 8-8-8-8 layout with a 108 or 124-byte header, and a
// pixel nothing paints (an index past the palette, an RLE gap) is opaque black.
internal static class BmpDecoder
{
    private const int FileHeaderBytes = 14;
    private const int MaskOffset = FileHeaderBytes + 40;
    private const uint BiRgb = 0;
    private const uint BiRle8 = 1;
    private const uint BiRle4 = 2;
    private const uint BiBitfields = 3;
    private const int BandRows = TileFormat.TileSize;
    private const uint OpaqueBlack = 0xFF000000u;

    public static void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ct.ThrowIfCancellationRequested();
        if (file.Length < FileHeaderBytes + 12 || file[0] != (byte)'B' || file[1] != (byte)'M')
            throw new MalformedFileException("Not a BMP file: the BM signature is missing.");
        uint pixelOffset = ReadU32(file, 10);
        uint headerSize = ReadU32(file, FileHeaderBytes);
        if (headerSize is not (12 or 40 or 52 or 56 or 108 or 124))
            throw new MalformedFileException($"The BMP header size {headerSize} is not supported.");
        if (file.Length < FileHeaderBytes + headerSize)
            throw new MalformedFileException("The BMP header is truncated.");

        const int h = FileHeaderBytes;
        int width;
        int height;
        int bitCount;
        bool topDown = false;
        uint compression = BiRgb;
        uint colorsUsed = 0;
        if (headerSize == 12)
        {
            width = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 4)..]);
            height = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 6)..]);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 10)..]);
            if (bitCount is not (1 or 4 or 8 or 24))
                throw new MalformedFileException($"A BMP core header cannot have {bitCount} bits per pixel.");
        }
        else
        {
            width = BinaryPrimitives.ReadInt32LittleEndian(file[(h + 4)..]);
            int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(file[(h + 8)..]);
            if (rawHeight == int.MinValue)
                throw new MalformedFileException("The BMP declares an invalid height.");
            topDown = rawHeight < 0;
            height = Math.Abs(rawHeight);
            bitCount = BinaryPrimitives.ReadUInt16LittleEndian(file[(h + 14)..]);
            compression = ReadU32(file, h + 16);
            colorsUsed = ReadU32(file, h + 32);
        }
        if (width <= 0 || height <= 0)
            throw new MalformedFileException($"The BMP declares an invalid size {width}x{height}.");

        bool valid = compression switch
        {
            BiRgb => bitCount is 1 or 4 or 8 or 16 or 24 or 32,
            BiRle8 => bitCount == 8 && !topDown,
            BiRle4 => bitCount == 4 && !topDown,
            BiBitfields => bitCount is 16 or 32,
            _ => false,
        };
        if (!valid)
            throw new MalformedFileException(
                $"The BMP combination of compression {compression} and {bitCount} bits is not supported."
            );

        uint redMask;
        uint greenMask;
        uint blueMask;
        uint alphaMask = 0;
        if (compression == BiBitfields)
        {
            if (file.Length < MaskOffset + 12)
                throw new MalformedFileException("The BMP colour masks are truncated.");
            redMask = ReadU32(file, MaskOffset);
            greenMask = ReadU32(file, MaskOffset + 4);
            blueMask = ReadU32(file, MaskOffset + 8);
            if (
                headerSize >= 108
                && bitCount == 32
                && (redMask, greenMask, blueMask) == (0xFF0000u, 0x00FF00u, 0x0000FFu)
                && ReadU32(file, MaskOffset + 12) == 0xFF000000u
            )
                alphaMask = 0xFF000000u;
        }
        else if (bitCount == 16)
        {
            (redMask, greenMask, blueMask) = (0x7C00, 0x03E0, 0x001F);
        }
        else
        {
            (redMask, greenMask, blueMask) = (0xFF0000, 0x00FF00, 0x0000FF);
        }

        uint[] palette = bitCount <= 8 ? ReadPalette(file, (int)headerSize, bitCount, colorsUsed, pixelOffset) : [];
        if (pixelOffset > (uint)file.Length)
            throw new MalformedFileException("The BMP pixel data starts past the end of the file.");

        if (compression is BiRle8 or BiRle4)
        {
            sink.Begin(new SizeI(width, height), TileFormat.Bgra8);
            DecodeRle(file[(int)pixelOffset..], width, height, compression == BiRle4, palette, sink);
            return;
        }

        long stride = (((long)width * bitCount) + 31) / 32 * 4;
        long needed = (stride * (height - 1)) + (((long)width * bitCount) + 7) / 8;
        if (needed > file.Length - pixelOffset)
            throw new MalformedFileException("The BMP pixel data is truncated.");

        sink.Begin(new SizeI(width, height), TileFormat.Bgra8);
        var masks = new Masks(
            new MaskChannel(redMask),
            new MaskChannel(greenMask),
            new MaskChannel(blueMask),
            new MaskChannel(alphaMask)
        );
        DecodeRows(file[(int)pixelOffset..], width, height, bitCount, (int)stride, topDown, palette, masks, sink, ct);
    }

    private static uint[] ReadPalette(ReadOnlySpan<byte> file, int headerSize, int bitCount, uint colorsUsed, uint pixelOffset)
    {
        int entrySize = headerSize == 12 ? 3 : 4;
        int start = FileHeaderBytes + headerSize;
        long end = Math.Min(pixelOffset, (uint)file.Length);
        int fits = end > start ? (int)((end - start) / entrySize) : 0;
        int full = 1 << bitCount;
        int declared = colorsUsed == 0 || colorsUsed > full ? full : (int)colorsUsed;
        int count = Math.Min(declared, fits);
        var palette = new uint[256];
        Array.Fill(palette, OpaqueBlack);
        for (int i = 0; i < count; i++)
        {
            int o = start + (i * entrySize);
            palette[i] = file[o] | ((uint)file[o + 1] << 8) | ((uint)file[o + 2] << 16) | OpaqueBlack;
        }
        return palette;
    }

    private static void DecodeRows(
        ReadOnlySpan<byte> pixels,
        int width,
        int height,
        int bitCount,
        int stride,
        bool topDown,
        uint[] palette,
        Masks masks,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int outStride = width * 4;
        byte[] band = ArrayPool<byte>.Shared.Rent(outStride * Math.Min(BandRows, height));
        try
        {
            for (int bandY = 0; bandY < height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, height - bandY);
                for (int r = 0; r < rows; r++)
                {
                    int y = bandY + r;
                    int sourceRow = topDown ? y : height - 1 - y;
                    var source = pixels.Slice(sourceRow * stride);
                    DecodeRow(source, width, bitCount, palette, masks, band.AsSpan(r * outStride, outStride));
                }
                sink.WriteRows(bandY, rows, band.AsSpan(0, rows * outStride), outStride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    private static void DecodeRow(
        ReadOnlySpan<byte> source,
        int width,
        int bitCount,
        uint[] palette,
        Masks masks,
        Span<byte> destination
    )
    {
        switch (bitCount)
        {
            case 1:
            case 4:
            case 8:
                int perByte = 8 / bitCount;
                int mask = (1 << bitCount) - 1;
                for (int x = 0; x < width; x++)
                {
                    int shift = 8 - (bitCount * ((x % perByte) + 1));
                    int index = (source[x / perByte] >> shift) & mask;
                    BinaryPrimitives.WriteUInt32LittleEndian(destination[(x * 4)..], palette[index]);
                }
                break;
            case 24:
                for (int x = 0; x < width; x++)
                {
                    destination[x * 4] = source[x * 3];
                    destination[(x * 4) + 1] = source[(x * 3) + 1];
                    destination[(x * 4) + 2] = source[(x * 3) + 2];
                    destination[(x * 4) + 3] = 255;
                }
                break;
            default:
                int bytes = bitCount / 8;
                for (int x = 0; x < width; x++)
                {
                    uint value =
                        bytes == 2
                            ? BinaryPrimitives.ReadUInt16LittleEndian(source[(x * 2)..])
                            : BinaryPrimitives.ReadUInt32LittleEndian(source[(x * 4)..]);
                    destination[x * 4] = masks.Blue.Extract(value);
                    destination[(x * 4) + 1] = masks.Green.Extract(value);
                    destination[(x * 4) + 2] = masks.Red.Extract(value);
                    destination[(x * 4) + 3] = masks.Alpha.IsEmpty ? (byte)255 : masks.Alpha.Extract(value);
                }
                break;
        }
    }

    // RLE coordinates count rows from the bottom. Every byte starts as opaque black, so a delta jump or an
    // early end of line or bitmap leaves the skipped pixels black; a write outside the image is dropped, and a
    // stream that ends early stops where it ends.
    private static void DecodeRle(ReadOnlySpan<byte> data, int width, int height, bool rle4, uint[] palette, IRasterSink sink)
    {
        int stride = width * 4;
        byte[] image = new byte[checked(stride * height)];
        for (int i = 3; i < image.Length; i += 4)
            image[i] = 255;
        int x = 0;
        int y = 0;
        int pos = 0;
        while (pos + 1 < data.Length && y < height)
        {
            int count = data[pos];
            int value = data[pos + 1];
            pos += 2;
            if (count > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = rle4 ? ((i & 1) == 0 ? value >> 4 : value & 0x0F) : value;
                    Put(image, width, height, x++, y, palette[index]);
                }
                continue;
            }
            switch (value)
            {
                case 0:
                    x = 0;
                    y++;
                    break;
                case 1:
                    pos = data.Length;
                    break;
                case 2:
                    if (pos + 1 >= data.Length)
                    {
                        pos = data.Length;
                        break;
                    }
                    x += data[pos];
                    y += data[pos + 1];
                    pos += 2;
                    break;
                default:
                    int bytes = rle4 ? (value + 1) / 2 : value;
                    if (pos + bytes > data.Length)
                    {
                        pos = data.Length;
                        break;
                    }
                    for (int i = 0; i < value; i++)
                    {
                        int b = data[pos + (rle4 ? i / 2 : i)];
                        int index = rle4 ? ((i & 1) == 0 ? b >> 4 : b & 0x0F) : b;
                        Put(image, width, height, x++, y, palette[index]);
                    }
                    pos += bytes + (bytes & 1);
                    break;
            }
        }
        sink.WriteRows(0, height, image, stride);
    }

    private static void Put(byte[] image, int width, int height, int x, int y, uint color)
    {
        if (x < 0 || x >= width || y < 0 || y >= height)
            return;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan((((height - 1 - y) * width) + x) * 4), color);
    }

    private static uint ReadU32(ReadOnlySpan<byte> file, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(file[offset..]);

    private readonly record struct Masks(MaskChannel Red, MaskChannel Green, MaskChannel Blue, MaskChannel Alpha);

    // One colour mask: a channel narrower than 8 bits widens by bit replication through a table, a wider one
    // keeps its top 8 bits.
    private sealed class MaskChannel
    {
        private readonly int _shift;
        private readonly int _bits;
        private readonly uint _valueMask;
        private readonly byte[]? _widen;

        public MaskChannel(uint mask)
        {
            if (mask == 0)
                return;
            _shift = BitOperations.TrailingZeroCount(mask);
            _bits = 32 - BitOperations.LeadingZeroCount(mask >> _shift);
            _valueMask = _bits >= 32 ? uint.MaxValue : (1u << _bits) - 1;
            if (_bits < 8)
            {
                _widen = new byte[1 << _bits];
                for (int v = 0; v < _widen.Length; v++)
                    _widen[v] = Replicate(v, _bits);
            }
        }

        public bool IsEmpty => _bits == 0;

        public byte Extract(uint value)
        {
            if (_bits == 0)
                return 0;
            uint v = (value >> _shift) & _valueMask;
            return _widen is { } table ? table[v] : (byte)(v >> (_bits - 8));
        }

        private static byte Replicate(int value, int bits)
        {
            int result = 0;
            int filled = 0;
            while (filled < 8)
            {
                result = (result << bits) | value;
                filled += bits;
            }
            return (byte)(result >> (filled - 8));
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Bmp`
Expected: `failed 0`.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Bmp tests/Darkraise.Imaging.Tests/Formats/Bmp
git add src/Darkraise.Imaging/Formats/Bmp tests/Darkraise.Imaging.Tests/Formats/Bmp
git commit -m "feat(imaging): add the managed BMP reader"
```

---

### Task 11: Parity with WIC

**Files:**
- Test: `tests/Darkraise.Imaging.Tests/Formats/Png/PngWicParityTests.cs`, `tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpWicParityTests.cs` (both new, Windows only, not `[Portable]`)

**Interfaces:**
- Consumes: C5, C6, C7, C11; `PngDecoderTests.EveryTypeDepthAndInterlace` and `PngDecoderTests.TransparencyVariants` (Task 8).
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

- [ ] **Step 1: Write the PNG parity tests**

`tests/Darkraise.Imaging.Tests/Formats/Png/PngWicParityTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

// The managed PNG codec against WIC, which decoded every PNG before it: the same files give the same pixels,
// depth and ICC profile. Two differences are intended and asserted here as rules: a plain 16-bit greyscale
// image stays 16-bit (WIC reduced it to 8), and a file WIC decoded leniently despite corrupt image data is
// refused. Windows only, since WIC is the oracle.
public sealed class PngWicParityTests
{
    private const int W = 23;
    private const int H = 19;

    // A 2x2 RGB image whose rows are twelve bytes long instead of six; the managed decoder refuses it.
    private const string MalformedAsset = "samples/Darkraise.Win32UIDemo/Assets/solid.png";

    private static readonly string[] SkippedDirectories =
    [
        "bin",
        "obj",
        ".git",
        "node_modules",
        "artifacts",
        "TestResults",
        ".vs",
        ".superpowers",
        ".worktrees",
        ".claude",
    ];

    private static (MemoryRasterSink Sink, byte[]? Icc) Managed(byte[] file)
    {
        var sink = new MemoryRasterSink();
        var result = PngDecoder.Decode(file, sink, CancellationToken.None);
        return (sink, result.IccProfile);
    }

    private static (MemoryRasterSink Sink, byte[]? Icc) Wic(byte[] file)
    {
        using var factory = new WicFactory();
        var sink = new MemoryRasterSink();
        new WicDecoder(factory).DecodeToSink(file, sink, CancellationToken.None, out byte[]? icc);
        return (sink, icc);
    }

    // Null when both decoders agree, otherwise what differs first. A file that one decoder refuses is a
    // difference too, so one bad file is reported by name instead of ending the run.
    private static string? Difference(byte[] file)
    {
        (MemoryRasterSink Sink, byte[]? Icc) managed;
        (MemoryRasterSink Sink, byte[]? Icc) wic;
        try
        {
            managed = Managed(file);
        }
        catch (FileFormatException ex)
        {
            return $"the managed decoder refuses it: {ex.Message}";
        }
        try
        {
            wic = Wic(file);
        }
        catch (FileFormatException ex)
        {
            return $"WIC refuses it: {ex.Message}";
        }
        if (managed.Sink.Format != wic.Sink.Format)
            return $"format: managed {managed.Sink.Format}, WIC {wic.Sink.Format}";
        if (managed.Sink.Size != wic.Sink.Size)
            return $"size: managed {managed.Sink.Size}, WIC {wic.Sink.Size}";
        int at = managed.Sink.Pixels.AsSpan().CommonPrefixLength(wic.Sink.Pixels);
        if (at != managed.Sink.Pixels.Length)
            return $"first differing byte {at}: managed {managed.Sink.Pixels[at]}, WIC {wic.Sink.Pixels[at]}";
        if (!(managed.Icc ?? []).AsSpan().SequenceEqual(wic.Icc ?? []))
            return $"ICC profile: managed {managed.Icc?.Length ?? 0} bytes, WIC {wic.Icc?.Length ?? 0} bytes";
        return null;
    }

    [Theory]
    [MemberData(nameof(PngDecoderTests.EveryTypeDepthAndInterlace), MemberType = typeof(PngDecoderTests))]
    public void EveryColourTypeAndDepth_DecodesAsWicDecodesIt(int colorType, int depth, bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[] file = PngFixture.Encode(
            W,
            H,
            depth,
            colorType,
            interlaced,
            samples,
            palette: PngFixture.PaletteFor(colorType, depth)
        );

        if (colorType == 0 && depth == 16)
        {
            Assert.Equal(TileFormat.Bgra16, Managed(file).Sink.Format);
            Assert.Equal(TileFormat.Bgra8, Wic(file).Sink.Format);
            return;
        }
        Assert.Null(Difference(file));
    }

    [Theory]
    [MemberData(nameof(PngDecoderTests.TransparencyVariants), MemberType = typeof(PngDecoderTests))]
    public void Transparency_DecodesAsWicDecodesIt(int colorType, int depth, bool interlaced, string kind)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[] transparency = PngFixture.Transparency(colorType, kind, samples, palette);

        Assert.Null(
            Difference(
                PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette, transparency: transparency)
            )
        );
    }

    [Fact]
    public void AnEmbeddedProfile_IsTheOneWicReports()
    {
        byte[] profile = IccTestProfiles.SRgb();
        byte[] file = PngFixture.Encode(W, H, 8, 6, false, PngFixture.Samples(W, H, 8, 6), extra: [PngFixture.Iccp(profile)]);

        Assert.Equal(profile, Managed(file).Icc);
        Assert.Null(Difference(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatTheManagedEncoderWrites_WicReadsBackExactly(bool wide)
    {
        var size = new SizeI(37, 29);
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] pixels = wide ? SyntheticImage.Bgra16(37, 29, seed: 5) : SyntheticImage.BgraWithAlpha(37, 29);

        byte[] file = PngEncoder.Encode(pixels, size, format);

        var wic = Wic(file);
        Assert.Equal(format, wic.Sink.Format);
        Assert.Equal(pixels, wic.Sink.Pixels);
        Assert.Null(Difference(file));
    }

    [Fact]
    public void EveryPngInTheRepository_DecodesAsWicDecodesIt()
    {
        string root = RepositoryRoot();
        var differences = new List<string>();
        int compared = 0;
        bool sawMalformedAsset = false;
        foreach (string path in PngFiles(root))
        {
            string name = Path.GetRelativePath(root, path).Replace('\\', '/');
            byte[] file = File.ReadAllBytes(path);
            if (name == MalformedAsset)
            {
                sawMalformedAsset = true;
                Assert.Throws<MalformedFileException>(() => Managed(file));
                continue;
            }
            compared++;
            if (Difference(file) is { } difference)
                differences.Add($"{name}: {difference}");
        }

        Assert.Empty(differences);
        Assert.True(sawMalformedAsset, $"{MalformedAsset} is gone: drop its special case");
        Assert.True(compared >= 50, $"only {compared} PNG files were found under {root}");
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Darkraise Framework.slnx was not found above the test output.");
    }

    private static IEnumerable<string> PngFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string child in Directory.GetDirectories(directory))
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(child)))
                    pending.Push(child);
            }
            foreach (string file in Directory.GetFiles(directory, "*.png"))
                yield return file;
        }
    }
}
```

- [ ] **Step 2: Write the BMP parity tests**

`tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpWicParityTests.cs`:

```csharp
using Darkraise.Imaging.Formats.Bmp;
using Darkraise.Imaging.Formats.Wic;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Bmp;

// The managed BMP reader against WIC, which decoded every .bmp before it: each variant WIC accepts gives the
// same pixels. The two variants WIC rejects and the managed reader accepts are asserted as such. Windows
// only, since WIC is the oracle.
public sealed class BmpWicParityTests
{
    private const int W = 13;
    private const int H = 7;

    private static uint Index(int x, int y, int bits) => (uint)(((x * 7) + (y * 13) + 5) % (1 << bits));

    private static uint Colour24(int x, int y) => (uint)((x * 0x0A0B0C) + (y * 0x030507)) & 0xFFFFFF;

    private static uint Word16(int x, int y) => (uint)((x * 2311) + (y * 977)) & 0xFFFF;

    private static uint Word32(int x, int y) => (uint)((x * 0x01030507) + (y * 0x0B0D1113)) | 0x10000000u;

    private static byte[] Indexed(int headerSize, int bits, int paletteEntries, int colorsUsed = 0) =>
        BmpFixture.Build(
            headerSize,
            W,
            H,
            bits,
            0,
            BmpFixture.Rows(W, H, bits, (x, y) => Index(x, y, bits)),
            BmpFixture.Palette(paletteEntries, headerSize == 12 ? 3 : 4),
            colorsUsed: colorsUsed
        );

    private static byte[] Bitfields(int headerSize, int bits, params uint[] masks) =>
        BmpFixture.Build(headerSize, W, H, bits, 3, BmpFixture.Rows(W, H, bits, bits == 16 ? Word16 : Word32), masks: masks);

    private static readonly Dictionary<string, Func<byte[]>> Variants = new()
    {
        ["1-bit"] = () => Indexed(40, 1, 2),
        ["4-bit"] = () => Indexed(40, 4, 16),
        ["8-bit"] = () => Indexed(40, 8, 256),
        ["1-bit core header"] = () => Indexed(12, 1, 2),
        ["4-bit core header"] = () => Indexed(12, 4, 16),
        ["8-bit core header"] = () => Indexed(12, 8, 256),
        ["8-bit short palette"] = () => Indexed(40, 8, 10, colorsUsed: 10),
        ["24-bit"] = () => BmpFixture.Build(40, W, H, 24, 0, BmpFixture.Rows(W, H, 24, Colour24)),
        ["24-bit top-down"] = () => BmpFixture.Build(40, W, -H, 24, 0, BmpFixture.Rows(W, H, 24, Colour24, topDown: true)),
        ["24-bit core header"] = () => BmpFixture.Build(12, W, H, 24, 0, BmpFixture.Rows(W, H, 24, Colour24)),
        ["16-bit 555"] = () => BmpFixture.Build(40, W, H, 16, 0, BmpFixture.Rows(W, H, 16, Word16)),
        ["16-bit 565"] = () => Bitfields(40, 16, 0xF800, 0x07E0, 0x001F),
        ["16-bit 565 V5"] = () => Bitfields(124, 16, 0xF800, 0x07E0, 0x001F, 0),
        ["16-bit 4444"] = () => Bitfields(108, 16, 0x0F00, 0x00F0, 0x000F, 0xF000),
        ["16-bit 1555"] = () => Bitfields(108, 16, 0x7C00, 0x03E0, 0x001F, 0x8000),
        ["32-bit"] = () => BmpFixture.Build(40, W, H, 32, 0, BmpFixture.Rows(W, H, 32, Word32)),
        ["32-bit V5"] = () =>
            BmpFixture.Build(124, W, H, 32, 0, BmpFixture.Rows(W, H, 32, Word32), masks: [0xFF0000, 0xFF00, 0xFF, 0xFF000000]),
        ["32-bit bitfields"] = () => Bitfields(40, 32, 0xFF0000, 0xFF00, 0xFF),
        ["32-bit bitfields V3 alpha"] = () => Bitfields(56, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        ["32-bit bitfields V4 alpha"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        ["32-bit bitfields V5 alpha"] = () => Bitfields(124, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000),
        ["32-bit bitfields V4 no alpha mask"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0),
        ["32-bit bitfields 10-10-10-2"] = () => Bitfields(108, 32, 0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000),
        ["32-bit bitfields alpha in the low byte"] = () => Bitfields(108, 32, 0xFF000000, 0xFF0000, 0xFF00, 0xFF),
        ["32-bit bitfields swapped colours"] = () => Bitfields(108, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000),
        ["32-bit bitfields 4-bit alpha"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0x0F000000),
        ["32-bit bitfields 7-bit alpha"] = () => Bitfields(108, 32, 0xFF0000, 0xFF00, 0xFF, 0x7F000000),
        ["RLE8"] = () =>
            BmpFixture.Build(
                40,
                W,
                H,
                8,
                1,
                [3, 2, 0, 4, 9, 8, 7, 6, 0, 0, 2, 5, 0, 2, 2, 1, 4, 3, 0, 1],
                BmpFixture.Palette(256, 4)
            ),
        ["RLE4"] = () =>
            BmpFixture.Build(
                40,
                W,
                H,
                4,
                2,
                [5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1],
                BmpFixture.Palette(16, 4)
            ),
    };

    public static TheoryData<string> VariantNames() => [.. Variants.Keys];

    private static MemoryRasterSink Managed(byte[] file)
    {
        var sink = new MemoryRasterSink();
        BmpDecoder.Decode(file, sink, CancellationToken.None);
        return sink;
    }

    private static MemoryRasterSink Wic(byte[] file)
    {
        using var factory = new WicFactory();
        var sink = new MemoryRasterSink();
        new WicDecoder(factory).DecodeToSink(file, sink, CancellationToken.None, out _);
        return sink;
    }

    [Theory]
    [MemberData(nameof(VariantNames))]
    public void EveryVariantWicAccepts_DecodesAsWicDecodesIt(string variant)
    {
        byte[] file = Variants[variant]();

        var managed = Managed(file);
        var wic = Wic(file);

        Assert.Equal(wic.Format, managed.Format);
        Assert.Equal(wic.Size, managed.Size);
        int at = managed.Pixels.AsSpan().CommonPrefixLength(wic.Pixels);
        Assert.True(
            at == managed.Pixels.Length,
            at < managed.Pixels.Length
                ? $"first differing byte {at}: managed {managed.Pixels[at]}, WIC {wic.Pixels[at]}"
                : "lengths differ"
        );
    }

    // The managed reader is deliberately more lenient than WIC in two places.
    [Fact]
    public void TheFiftyTwoByteHeader_AndAPaletteCutShort_OpenOnlyInTheManagedReader()
    {
        byte[] v2 = Bitfields(52, 32, 0xFF0000, 0xFF00, 0xFF);
        byte[] cutPalette = Indexed(40, 8, 4);

        Assert.Equal(W * H * 4, Managed(v2).Pixels.Length);
        Assert.Equal(W * H * 4, Managed(cutPalette).Pixels.Length);
        Assert.ThrowsAny<FileFormatException>(() => Wic(v2));
        Assert.ThrowsAny<FileFormatException>(() => Wic(cutPalette));
    }
}
```

- [ ] **Step 3: Run both shards**

Run: `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats.Png Darkraise.Imaging.Tests.Formats.Bmp`
Expected: `Darkraise.Imaging.Tests.Formats.Png total 347 failed 0` and `Darkraise.Imaging.Tests.Formats.Bmp total 78 failed 0`. These tests pass on arrival: the codecs they check already exist, and the parity they assert is what Tasks 12 to 15 rely on.
If a parity test fails, do not edit a codec or the test (C11). Report BLOCKED with the failing variant or file name and the message's difference text. One case is not a codec fault: `EveryPngInTheRepository_DecodesAsWicDecodesIt` reads every `*.png` in the working tree, untracked ones included (on 2026-10-10 the walk found exactly the 78 tracked files), so for each file it names say whether `git ls-files --error-unmatch <file>` knows it.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Tests/Formats/Png/PngWicParityTests.cs tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpWicParityTests.cs
git add tests/Darkraise.Imaging.Tests/Formats/Png/PngWicParityTests.cs tests/Darkraise.Imaging.Tests/Formats/Bmp/BmpWicParityTests.cs
git commit -m "test(imaging): compare the managed codecs with WIC"
```

---

### Task 12: Open and place through the managed codecs

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/BuiltInCodecOpenTests.cs` (new)

**Interfaces:**
- Consumes: C2, C5 (`PngDecoder`, `PngDecodeResult`), C6, C7.
- Produces: `DocumentManager.DecodeToSurfaceAsync` decodes PNG and BMP without WIC (Open and Place both call it); `EngineRuntime.WicDecoder` loses its last caller (C9).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/BuiltInCodecOpenTests.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Color;
using Darkraise.Imaging.Tests.Formats.Bmp;
using Darkraise.Imaging.Tests.Formats.Png;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// PNG and BMP open through the engine's own codecs, so these engines are created with no backend at all.
[Portable]
public sealed class BuiltInCodecOpenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static async Task<DocumentRevision> OpenAsync(EngineRuntime engine, string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-builtin-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        try
        {
            return (await engine.Documents.OpenAsync(path, ct: Ct)).Document.CurrentRevision;
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The single background raster, packed row by row out of its tiles.
    private static byte[] ReadPixels(DocumentRevision revision)
    {
        var surface = Assert.IsType<RasterLayer>(Assert.Single(revision.Root.Children)).Surface;
        const int tile = TileFormat.TileSize;
        int bpp = surface.Format.BytesPerPixel;
        int width = surface.Size.Width;
        int height = surface.Size.Height;
        var pixels = new byte[width * height * bpp];
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            int rows = Math.Min(tile, height - (ty * tile));
            int columns = Math.Min(tile, width - (tx * tile));
            for (int y = 0; y < rows; y++)
            {
                lease
                    .Pixels.Slice(y * tile * bpp, columns * bpp)
                    .CopyTo(pixels.AsSpan(((((ty * tile) + y) * width) + (tx * tile)) * bpp));
            }
        }
        return pixels;
    }

    [Fact]
    public async Task OpenAsync_APng_GivesTheFilesPixels()
    {
        await using var engine = NewEngine();
        var size = new SizeI(300, 270);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);

        var revision = await OpenAsync(engine, ".png", PngBuilder.FromBgra8(pixels, size));

        Assert.Equal(size, revision.CanvasSize);
        Assert.Equal(ColorDepth.Bpc8, revision.Depth);
        Assert.Equal(ColorProfileId.SRgb, revision.Profile);
        Assert.Equal(pixels, ReadPixels(revision));
    }

    // Every 16-bit PNG opens deep, plain 16-bit greyscale included.
    [Fact]
    public async Task OpenAsync_ASixteenBitGreyPng_OpensAtSixteenBits()
    {
        await using var engine = NewEngine();

        var revision = await OpenAsync(engine, ".png", PngFixture.Encode(2, 1, 16, 0, false, [0x1234, 0xFFFE]));

        Assert.Equal(ColorDepth.Bpc16, revision.Depth);
        Assert.Equal(
            new byte[] { 0x34, 0x12, 0x34, 0x12, 0x34, 0x12, 0xFF, 0xFF, 0xFE, 0xFF, 0xFE, 0xFF, 0xFE, 0xFF, 0xFF, 0xFF },
            ReadPixels(revision)
        );
    }

    [Fact]
    public async Task OpenAsync_APng_CarriesItsProfileExifAndXmp()
    {
        await using var engine = NewEngine();
        byte[] profile = IccTestProfiles.SRgbPrimariesWithGamma(2.2);
        byte[] exif = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8, 0, 0];
        byte[] xmp = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];
        byte[][] extra = [PngFixture.Iccp(profile), PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(xmp)];

        var revision = await OpenAsync(
            engine,
            ".png",
            PngFixture.Encode(8, 6, 8, 6, false, PngFixture.Samples(8, 6, 8, 6), extra: extra)
        );

        Assert.True(engine.Color.TryGetProfile(revision.Profile, out var registered));
        Assert.Equal(profile, registered.IccBytes.ToArray());
        Assert.Equal(exif, revision.Metadata.ExifBlock.ToArray());
        Assert.Equal(xmp, revision.Metadata.XmpBlock.ToArray());
        Assert.Equal(1, revision.Metadata.ExifOrientation);
        Assert.True(revision.Metadata.MetadataBlocks.IsEmpty);
    }

    [Fact]
    public async Task OpenAsync_ABmp_GivesTheFilesPixels()
    {
        await using var engine = NewEngine();
        static uint Colour(int x, int y) => (uint)((x * 0x0A0B0C) + (y * 0x030507) + 0x102030) & 0xFFFFFF;
        var expected = new byte[5 * 3 * 4];
        for (int i = 0; i < 15; i++)
        {
            uint colour = Colour(i % 5, i / 5);
            (expected[i * 4], expected[(i * 4) + 1], expected[(i * 4) + 2], expected[(i * 4) + 3]) = (
                (byte)colour,
                (byte)(colour >> 8),
                (byte)(colour >> 16),
                255
            );
        }

        var revision = await OpenAsync(engine, ".bmp", BmpFixture.Build(40, 5, 3, 24, 0, BmpFixture.Rows(5, 3, 24, Colour)));

        Assert.Equal(new SizeI(5, 3), revision.CanvasSize);
        Assert.Equal(ColorDepth.Bpc8, revision.Depth);
        Assert.Equal(expected, ReadPixels(revision));
    }

    // WIC opened such a file with whatever rows it could decode; the engine's decoder refuses it.
    [Fact]
    public async Task OpenAsync_APngWithTruncatedImageData_IsMalformed()
    {
        await using var engine = NewEngine();
        byte[] compressed = PngFixture.Zlib(PngFixture.Scanlines(23, 19, 8, 6, false, PngFixture.Samples(23, 19, 8, 6)));
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(23, 19, 8, 6),
            PngFixture.Chunk("IDAT", compressed[..(compressed.Length / 2)]),
            PngFixture.Iend()
        );

        await Assert.ThrowsAsync<MalformedFileException>(() => OpenAsync(engine, ".png", file));
    }
}
```

- [ ] **Step 2: Run to see three failures**

Run `CLASSES` for `Formats.BuiltInCodecOpenTests`.
Expected: `total: 5`, `failed: 3` — `OpenAsync_ASixteenBitGreyPng_OpensAtSixteenBits` (`Expected: Bpc16`, `Actual: Bpc8`), `OpenAsync_APng_CarriesItsProfileExifAndXmp` (the EXIF block is empty) and `OpenAsync_APngWithTruncatedImageData_IsMalformed` (nothing is thrown). The other two pass: on Windows the engine still decodes PNG and BMP through its own WIC path.

- [ ] **Step 3: Decode PNG and BMP with the engine's codecs**

In `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs` (this file's second namespace block is `Darkraise.Imaging.Documents`, so the codecs are written `Formats.Png.PngDecoder` and `Formats.Bmp.BmpDecoder`):

```diff
@@ -25,7 +25,7 @@ namespace Darkraise.Imaging.Formats
 
 namespace Darkraise.Imaging.Documents
 {
-    // Formats open surface on the document manager (doc 10 §Open flow): probe → hardened WIC decode →
+    // Formats open surface on the document manager (doc 10 §Open flow): probe → hardened decode →
     // orientation already baked at ingest → wrap the ingested surface as revision 0's single background
     // raster. The delta the decode hands back carries the writer's transient tile refs; this path is the
     // caller that adopts them into the revision and releases them exactly once (Stage-5 ownership canon).
@@ -203,8 +203,8 @@ namespace Darkraise.Imaging.Documents
         }
 
         // THE hardened decode: a probed path in, decoded tiles out. WebP decodes through a registered
-        // codec plug-in, PSD through this build's own reader, JPEG/TIFF/GIF through the host's system codecs
-        // and PNG/BMP through the engine's WIC path, but all of them run the same declared-dimension check
+        // codec plug-in, PSD, PNG and BMP through this build's own readers and JPEG/TIFF/GIF through the host's
+        // system codecs, but all of them run the same declared-dimension check
         // before allocating (NFR-10) and report a failure as a FileFormatException rather than a
         // codec-specific error. Open and Place share it precisely so a second, unhardened probing path cannot
         // appear beside it — the failure the ClipboardCodec CF_HDROP comment also guards.
@@ -221,9 +221,8 @@ namespace Darkraise.Imaging.Documents
             var plugin = Codecs.PluginFor(probe.Format, probe.PluginId);
             var system = _runtime.SystemCodecs;
             // PNG and BMP stay the engine's own even if a backend lists them (spec §3.4).
-            bool systemDecodes =
-                !IsWicDecodable(probe.Format) && system is not null && system.DecodeFormats.Contains(probe.Format);
-            if (plugin is null && probe.Format != FileFormat.Psd && !IsWicDecodable(probe.Format) && !systemDecodes)
+            bool systemDecodes = !IsBuiltIn(probe.Format) && system is not null && system.DecodeFormats.Contains(probe.Format);
+            if (plugin is null && probe.Format != FileFormat.Psd && !IsBuiltIn(probe.Format) && !systemDecodes)
                 throw new CodecUnavailableException($"No decoder is available for {probe.Format} in this build.");
 
             byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
@@ -284,11 +283,30 @@ namespace Darkraise.Imaging.Documents
                 );
             }
 
-            var decoded = _runtime.WicDecoder.Decode(bytes, _runtime.Store, out int frameCount, out var delta);
-            return new HardenedDecode(decoded, delta, frameCount, default, ExtractBlocks(bytes, probe.Format));
+            DecodedImage decoded;
+            TileDeltaSet delta;
+            Formats.Png.PngDecodeResult png = default;
+            using (var builtInSink = new Formats.Ingest.TileRasterSink(_runtime.Store))
+            {
+                if (probe.Format == FileFormat.Png)
+                    png = Formats.Png.PngDecoder.Decode(bytes, builtInSink, ct);
+                else
+                    Formats.Bmp.BmpDecoder.Decode(bytes, builtInSink, ct);
+                decoded = builtInSink.Complete(out delta);
+            }
+            return new HardenedDecode(
+                decoded with
+                {
+                    IccProfile = png.IccProfile,
+                },
+                delta,
+                FrameCount: 1,
+                MetadataBlocks: default,
+                Blocks: png.Blocks
+            );
         }
 
-        // The .dfp open path (doc 10 §Open flow): unlike the WIC path, the container carries the whole
+        // The .dfp open path (doc 10 §Open flow): unlike a flat image, the container carries the whole
         // layer tree, so the reader reconstructs the revision itself and this only supplies the stream.
         // The reconstruction is synchronous CPU work (it seeks the zip central directory and inflates
         // tiles), so it runs on the thread pool rather than blocking the caller.
@@ -529,25 +547,6 @@ namespace Darkraise.Imaging.Documents
             }
         }
 
-        // The source's EXIF and XMP as RAW BLOCKS, which is what the .dfp container's metadata entries
-        // are specified to hold — our carrier is an implementation detail and means nothing to another
-        // tool. Best-effort: metadata must never fail an open.
-        private MetadataBlocks ExtractBlocks(byte[] bytes, FileFormat format)
-        {
-            if (format != FileFormat.Png)
-            {
-                return default;
-            }
-            try
-            {
-                return _runtime.WicDecoder.ReadFrameMetadata(bytes, Formats.Wic.WicMetadataBlocks.Read);
-            }
-            catch (FileFormatException)
-            {
-                return default;
-            }
-        }
-
         private static DocumentRevision BuildInitialRevision(
             DecodedImage decoded,
             ColorProfileId? profile = null,
@@ -599,7 +598,7 @@ namespace Darkraise.Imaging.Documents
             );
         }
 
-        // PNG and BMP stay on the engine's own WIC path; JPEG/TIFF/GIF go to EngineOptions.SystemCodecs.
-        private static bool IsWicDecodable(FileFormat format) => format is FileFormat.Png or FileFormat.Bmp;
+        // PNG and BMP are the engine's own managed codecs; JPEG/TIFF/GIF go to EngineOptions.SystemCodecs.
+        private static bool IsBuiltIn(FileFormat format) => format is FileFormat.Png or FileFormat.Bmp;
     }
 }
```

`ExtractBlocks` is deleted whole, with its comment. The dispatch order stays plug-in, PSD, system backend, and PNG or BMP last; a system backend never sees PNG or BMP because `systemDecodes` excludes them.

- [ ] **Step 4: Run the tests**

Run `CLASSES` for `Formats.BuiltInCodecOpenTests`: `total: 5`, `failed: 0`.
Then run `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Formats Darkraise.Imaging.Tests.Documents` as a background task watched with Monitor.
Expected: `failed 0` in both shards, or only failures `L/baseline.md` already lists for them. A newly failing test that opens a PNG or BMP is a finding: report its name and message instead of changing the test or the decoder.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Imaging.Tests/Formats/BuiltInCodecOpenTests.cs
git add src/Darkraise.Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Imaging.Tests/Formats/BuiltInCodecOpenTests.cs
git commit -m "feat(imaging): open PNG and BMP without WIC"
```

---

### Task 13: The clipboard through the managed PNG codec

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Clipboard/ClipboardCodec.cs`, `src/Darkraise.Imaging/EngineRuntime.cs` (the `Clipboard` getter)
- Modify by script: `tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecTests.cs`, `ClipboardSelectAllFastPathTests.cs`, `ClipboardCodecAccessTests.cs` (24 constructor sites)
- Test: two new facts in `tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecTests.cs`

**Interfaces:**
- Consumes: C2, C5 (`PngDecoder`, `PngEncoder`), C9.
- Produces: C8 (`ClipboardCodec`).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecTests.cs`, insert these two facts directly above the line `[Fact]` that precedes `public async Task DecodeHdropPaths_PassesPathsThroughWithoutDecoding()`:

```csharp
    // No backend anywhere near these two: the codec's PNG side is the engine's own.
    [Fact]
    [Portable]
    public async Task DecodePng_WithoutAnyBackend_RoundTripsThePixels()
    {
        var size = new SizeI(300, 270);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        var codec = new ClipboardCodec(NewStore(), text: null);

        using var result = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.Png, PngBuilder.FromBgra8(pixels, size), ImmutableArray<string>.Empty),
            Ct
        );

        Assert.True(result.HasAlpha);
        Assert.Equal(size, result.Surface!.Size);
        AssertPixel(result.Surface, pixels, size, 0, 0);
        AssertPixel(result.Surface, pixels, size, 256, 256);
        AssertPixel(result.Surface, pixels, size, 299, 269);
    }

    [Fact]
    [Portable]
    public async Task EncodePng_WithoutAnyBackend_HoldsThePixelsTheDibHolds()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var codec = new ClipboardCodec(store, text: null);

        var payload = await codec.EncodeAsync(revision, ClipboardScope.MergedInSelection, null, Ct);

        using var fromPng = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.Png, payload.Png, ImmutableArray<string>.Empty),
            Ct
        );
        using var fromDib = await codec.DecodeAsync(
            new ClipboardPixels(ClipboardFormat.DibV5, payload.DibV5, ImmutableArray<string>.Empty),
            Ct
        );
        Assert.Equal(new SizeI(64, 64), fromPng.Surface!.Size);
        using var pngTile = fromPng.Surface.ReadTile(new TileIndex(0, 0));
        using var dibTile = fromDib.Surface!.ReadTile(new TileIndex(0, 0));
        Assert.True(pngTile.Pixels.IndexOfAnyExcept((byte)0) >= 0);
        Assert.True(pngTile.Pixels.SequenceEqual(dibTile.Pixels));
    }
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with compile errors at the two new `new ClipboardCodec(` calls in `ClipboardCodecTests.cs`, and nowhere else: the constructor still requires a `WicFactory`.

- [ ] **Step 3: The codec decodes and encodes PNG itself**

In `src/Darkraise.Imaging/Formats/Clipboard/ClipboardCodec.cs`:

```diff
@@ -2,7 +2,8 @@
 using System.Runtime.InteropServices;
 using Darkraise.Imaging.Compositing;
 using Darkraise.Imaging.Documents;
-using Darkraise.Imaging.Formats.Wic;
+using Darkraise.Imaging.Formats.Ingest;
+using Darkraise.Imaging.Formats.Png;
 using Darkraise.Imaging.Primitives;
 using Darkraise.Imaging.Text;
 using Darkraise.Imaging.Tiles;
@@ -27,7 +28,7 @@ public enum ClipboardScope
 public readonly record struct ClipboardPixels(ClipboardFormat Format, ReadOnlyMemory<byte> Bytes, ImmutableArray<string> Paths);
 
 // Decode result ownership (doc 10 §Clipboard codec): a non-null Surface is a brand-new, freshly-written
-// tile surface — exactly like WicDecoder.Decode's raw output before DocumentManager.OpenAsync's adoption
+// tile surface — exactly like a file decode's raw output before DocumentManager.OpenAsync's adoption
 // dance. Every one of its tiles still carries its initial writer/rent reference (refcount 1); nothing has
 // claimed it yet. A caller that adopts it into a layer tree AddRefs that tree (as every DocumentRevision
 // constructor does) and must then Dispose() this result once to drop the transient reference. Because
@@ -57,19 +58,16 @@ public sealed record ClipboardPayload(ReadOnlyMemory<byte> Png, ReadOnlyMemory<b
 
 // PNG/DIBV5/DIB clipboard codec (doc 10 §Clipboard codec; consumed by doc 12 FR-INT-01/02). This type only
 // touches byte buffers — CF_BITMAP HBITMAP<->DIBV5 conversion and the actual Win32 clipboard open/set calls
-// are app-side (NFR-18). Constructed with the engine's own WicFactory/TileStore (both internal), so — like
+// are app-side (NFR-18). Constructed with the engine's own TileStore (internal), so — like
 // DfpWriter — this class is wired up by the engine runtime, not constructed directly by app code.
 public sealed class ClipboardCodec
 {
-    private readonly WicFactory _factory;
     private readonly TileStore _store;
     private readonly ITextBackend? _text;
 
-    internal ClipboardCodec(WicFactory factory, TileStore store, ITextBackend? text)
+    internal ClipboardCodec(TileStore store, ITextBackend? text)
     {
-        ArgumentNullException.ThrowIfNull(factory);
         ArgumentNullException.ThrowIfNull(store);
-        _factory = factory;
         _store = store;
         _text = text;
     }
@@ -79,7 +77,7 @@ public sealed class ClipboardCodec
         ct.ThrowIfCancellationRequested();
         return raw.Format switch
         {
-            ClipboardFormat.Png => Task.FromResult(DecodePng(raw.Bytes.Span)),
+            ClipboardFormat.Png => Task.FromResult(DecodePng(raw.Bytes, ct)),
             ClipboardFormat.DibV5 => Task.FromResult(DecodeDib(raw.Bytes.Span, legacy: false)),
             ClipboardFormat.Dib => Task.FromResult(DecodeDib(raw.Bytes.Span, legacy: true)),
             // D27, M1: paths pass through unresolved. Each one becomes a plain raster layer once a paste
@@ -91,9 +89,11 @@ public sealed class ClipboardCodec
         };
     }
 
-    private ClipboardDecodeResult DecodePng(ReadOnlySpan<byte> bytes)
+    private ClipboardDecodeResult DecodePng(ReadOnlyMemory<byte> bytes, CancellationToken ct)
     {
-        var decoded = new WicDecoder(_factory).Decode(bytes, _store, out _, out var delta);
+        using var sink = new TileRasterSink(_store);
+        PngDecoder.Decode(bytes, sink, ct);
+        var decoded = sink.Complete(out var delta);
         delta.Dispose(); // Befores are uniform (no-op); Afters keep their fresh reference — see ClipboardDecodeResult
         return new ClipboardDecodeResult(decoded.Surface, ImmutableArray<string>.Empty, HasAlpha: true);
     }
@@ -119,7 +119,7 @@ public sealed class ClipboardCodec
             );
         ct.ThrowIfCancellationRequested();
         var (pixels, size) = FlattenScope(revision, scope, activeLayer, ct);
-        byte[] png = new WicEncoder(_factory).EncodePng(pixels, size, TileFormat.Bgra8);
+        byte[] png = PngEncoder.Encode(pixels, size, TileFormat.Bgra8);
         byte[] dibV5 = DibV5.Encode(pixels, size);
         byte[] dib = DibV5.EncodeLegacyDib(pixels, size);
         return Task.FromResult(new ClipboardPayload(png, dibV5, dib));
```

In `src/Darkraise.Imaging/EngineRuntime.cs` (leave `_wicGate`, `_wicFactory` and `FactoryLocked` alone: the export service still uses them until Task 15, and Task 17 removes them):

```diff
@@ -164,7 +164,7 @@ public sealed class EngineRuntime : IAsyncDisposable
 
     /// <summary>
     /// The PNG/DIBV5/DIB clipboard codec (doc 10 §Clipboard codec). Built lazily over this runtime's
-    /// tile store and imaging factory — the codec's constructor is internal precisely so the runtime
+    /// tile store — the codec's constructor is internal precisely so the runtime
     /// wires it up rather than app code. The Win32 clipboard open/set calls stay app-side (NFR-18).
     /// </summary>
     public Formats.Clipboard.ClipboardCodec Clipboard
@@ -174,7 +174,7 @@ public sealed class EngineRuntime : IAsyncDisposable
             if (_clipboard is not null)
                 return _clipboard;
             lock (_wicGate)
-                return _clipboard ??= new Formats.Clipboard.ClipboardCodec(FactoryLocked(), Store, Text);
+                return _clipboard ??= new Formats.Clipboard.ClipboardCodec(Store, Text);
         }
     }
 
```

- [ ] **Step 4: Drop the factory argument at the 24 test sites**

Save this script as `$T/t13-sites.py` and run it from `FW` with `python "$T/t13-sites.py"`:

```python
# The clipboard codec no longer takes a WicFactory: drop that argument at every test site, and the Wic
# using from a file whose code no longer names a WIC type.
import re

FILES = [
    "tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/ClipboardSelectAllFastPathTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecAccessTests.cs",
]
total = 0
for path in FILES:
    with open(path, encoding="utf-8", newline="") as f:
        text = f.read()
    text, count = re.subn(r"new ClipboardCodec\(new WicFactory\(\),\s*", "new ClipboardCodec(", text)
    code = re.sub(r"//.*", "", text)
    if not re.search(r"\bWic[A-Z]\w*", code):
        text = re.sub(r"using Darkraise\.Imaging\.Formats\.Wic;\r?\n", "", text)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    print(f"{path}: {count}")
    total += count
print(f"total {total}")
```

Expected output: `ClipboardCodecTests.cs: 21`, `ClipboardSelectAllFastPathTests.cs: 2`, `ClipboardCodecAccessTests.cs: 1`, `total 24`. Any other count: stop and report it.

- [ ] **Step 5: Run the tests**

Run `CLASSES` for `Formats.ClipboardCodecTests`, `Formats.ClipboardSelectAllFastPathTests` and `Formats.ClipboardCodecAccessTests`.
Expected: `total: 31`, `failed: 0`.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/Clipboard/ClipboardCodec.cs src/Darkraise.Imaging/EngineRuntime.cs tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecTests.cs tests/Darkraise.Imaging.Tests/Formats/ClipboardSelectAllFastPathTests.cs tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecAccessTests.cs
git add src/Darkraise.Imaging/Formats/Clipboard/ClipboardCodec.cs src/Darkraise.Imaging/EngineRuntime.cs tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecTests.cs tests/Darkraise.Imaging.Tests/Formats/ClipboardSelectAllFastPathTests.cs tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecAccessTests.cs
git commit -m "refactor(imaging): clipboard PNG without WIC"
```

---

### Task 14: Previews through the managed PNG encoder

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Dfp/DfpPreview.cs`, `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs`, `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs` (one line), `src/Darkraise.Imaging/Recovery/RecoveryManager.cs`
- Modify by script: `tests/Darkraise.Imaging.Tests/Documents/DocumentRegistrationGuardTests.cs`, `tests/Darkraise.Imaging.Tests/Formats/DfpSharedSurfaceTests.cs`, `DfpRoundTripTests.cs`, `PlacedSourceLoaderTests.cs`, `DfpWriterTests.cs` (20 sites)
- Test: one new fact in `tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs`

**Interfaces:**
- Consumes: C2, C5 (`PngEncoder`, and `PngDecoder` in the test), C9.
- Produces: C8 (`DfpWriter`, `DfpPreview.RenderPng`).

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs`, add `using Darkraise.Imaging.Formats.Png;` directly under `using Darkraise.Imaging.Formats.Dfp;`, and insert this fact directly above the line `[Fact]` that precedes `public void Write_EmitsEntries_InMandatedOrder()`:

```csharp
    // No backend: the preview is a PNG the engine's own decoder reads back, the canvas box-downscaled to fit.
    [Fact]
    [Portable]
    public void Write_WithoutAnyBackend_EmbedsAPreviewTheEngineDecodes()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        using var ms = new MemoryStream();

        new DfpWriter(store, new ColorEngine(), text: null).Write(
            ms,
            revision,
            new DfpSaveOptions(PreviewMaxEdge: 100),
            unknownNodes: null,
            progress: null,
            TestContext.Current.CancellationToken
        );

        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        using var entry = zip.GetEntry("preview.png")!.Open();
        using var png = new MemoryStream();
        entry.CopyTo(png);
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(png.ToArray(), sink, TestContext.Current.CancellationToken);
        Assert.Equal(new SizeI(94, 94), sink.Size); // 1024 / 11, the smallest whole factor that fits 100
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        Assert.Contains(sink.Pixels, b => b != 0);
    }
```

- [ ] **Step 2: Build to see it fail**

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with compile errors at the new `new DfpWriter(` call in `DfpWriterTests.cs`, and nowhere else: the constructor still requires a `WicEncoder`.

- [ ] **Step 3: The preview encodes with PngEncoder**

In `src/Darkraise.Imaging/Formats/Dfp/DfpPreview.cs`:

```diff
@@ -1,12 +1,12 @@
 using Darkraise.Imaging.Compositing;
 using Darkraise.Imaging.Documents;
-using Darkraise.Imaging.Formats.Wic;
+using Darkraise.Imaging.Formats.Png;
 using Darkraise.Imaging.Primitives;
 
 namespace Darkraise.Imaging.Formats.Dfp;
 
 // The flattened preview.png embedded in every .dfp (doc 10 §The .dfp container): a whole-canvas composite of
-// the document, downscaled so its long edge is <= maxEdge, PNG-encoded through WIC so any ZIP tool can extract
+// the document, downscaled so its long edge is <= maxEdge, PNG-encoded by the engine so any ZIP tool can extract
 // a real image.
 //
 // Doc 10 specifies compositing at the pyramid level whose long edge already fits, then box-downscaling the
@@ -16,19 +16,13 @@ namespace Darkraise.Imaging.Formats.Dfp;
 // reproducibility.
 internal static class DfpPreview
 {
-    public static byte[] RenderPng(
-        DocumentRevision revision,
-        int maxEdge,
-        WicEncoder wic,
-        CompositeSampler sampler,
-        CancellationToken ct
-    )
+    public static byte[] RenderPng(DocumentRevision revision, int maxEdge, CompositeSampler sampler, CancellationToken ct)
     {
         int w = revision.CanvasSize.Width;
         int h = revision.CanvasSize.Height;
         var format = revision.Format;
         if (w <= 0 || h <= 0)
-            return wic.EncodePng(new byte[format.BytesPerPixel], new SizeI(1, 1), format);
+            return PngEncoder.Encode(new byte[format.BytesPerPixel], new SizeI(1, 1), format);
 
         using var lease = sampler.ReadCompositeRegion(
             revision,
@@ -41,13 +35,13 @@ internal static class DfpPreview
 
         int scale = DownscaleFactor(w, h, Math.Max(1, maxEdge));
         if (scale <= 1)
-            return wic.EncodePng(lease.Pixels, new SizeI(w, h), format);
+            return PngEncoder.Encode(lease.Pixels, new SizeI(w, h), format);
 
         int outW = (w + scale - 1) / scale;
         int outH = (h + scale - 1) / scale;
         var dst = new byte[outW * outH * format.BytesPerPixel];
         BoxDownscale(lease.Pixels, w, h, lease.Stride, format, dst, outW, outH, scale, ct);
-        return wic.EncodePng(dst, new SizeI(outW, outH), format);
+        return PngEncoder.Encode(dst, new SizeI(outW, outH), format);
     }
 
     // Smallest integer factor that brings the long edge within maxEdge: ceil(longEdge / maxEdge).
```

In `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs`:

```diff
@@ -5,7 +5,6 @@ using Darkraise.Imaging.Color;
 using Darkraise.Imaging.Compositing;
 using Darkraise.Imaging.Documents;
 using Darkraise.Imaging.Formats.Export;
-using Darkraise.Imaging.Formats.Wic;
 using Darkraise.Imaging.Text;
 using Darkraise.Imaging.Tiles;
 
@@ -40,20 +39,17 @@ public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)
 // whose tile map is already final, so the writer serializes first, then places the chunks, and never patches
 // the manifest — a reader resolves a tile by opening tiles/{chunk+1:D6}.bin and seeking to the offset.
 //
-// Zip64 auto-enables on the seekable output (documents can exceed 4 GiB). WIC (for the preview) and the tile
-// store (for the flattened composite) are injected — Task 11's SaveAsync supplies the engine's real instances.
+// Zip64 auto-enables on the seekable output (documents can exceed 4 GiB). The tile store (for the flattened
+// composite) is injected — SaveAsync supplies the engine's real instance.
 internal sealed class DfpWriter
 {
-    private readonly WicEncoder _wic;
     private readonly TileStore _store;
     private readonly Darkraise.Imaging.Color.ColorEngine _color;
     private readonly ITextBackend? _text;
 
-    public DfpWriter(WicEncoder wic, TileStore store, Darkraise.Imaging.Color.ColorEngine color, ITextBackend? text)
+    public DfpWriter(TileStore store, Darkraise.Imaging.Color.ColorEngine color, ITextBackend? text)
     {
-        ArgumentNullException.ThrowIfNull(wic);
         ArgumentNullException.ThrowIfNull(store);
-        _wic = wic;
         _store = store;
         _color = color;
         _text = text;
@@ -104,7 +100,7 @@ internal sealed class DfpWriter
         using (var compositor = new Compositor(new LayerTreeCompositeProvider(_text), _store))
         {
             var sampler = new CompositeSampler(compositor, _text);
-            preview = DfpPreview.RenderPng(revision, options.PreviewMaxEdge, _wic, sampler, ct);
+            preview = DfpPreview.RenderPng(revision, options.PreviewMaxEdge, sampler, ct);
         }
 
         // Phase 3 — place: entries in the mandated order; the manifest offsets are already final.
```

In `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs`, one line only. The surrounding `using (var wic = new WicFactory())` block and `var encoder = new WicEncoder(wic);` stay: the flattened-copy export above this line still uses `encoder` until Task 15.

```diff
@@ -58,7 +58,7 @@ namespace Darkraise.Imaging.Documents
                                         ).FlattenToRgba8(pinned, ct);
                                         fingerprint = writeFlattened(flattened, ct);
                                     }
-                                    var writer = new DfpWriter(encoder, _runtime.Store, _runtime.Color, _runtime.Text);
+                                    var writer = new DfpWriter(_runtime.Store, _runtime.Color, _runtime.Text);
                                     result = writer.Write(
                                         ms,
                                         pinned,
```

In `src/Darkraise.Imaging/Recovery/RecoveryManager.cs`:

```diff
@@ -3,7 +3,6 @@ using Darkraise.Imaging;
 using Darkraise.Imaging.Compositing;
 using Darkraise.Imaging.Documents;
 using Darkraise.Imaging.Formats.Dfp;
-using Darkraise.Imaging.Formats.Wic;
 using Darkraise.Imaging.Scheduling;
 
 namespace Darkraise.Imaging;
@@ -362,11 +361,9 @@ public sealed class RecoveryManager : IDisposable
 
     private byte[] RenderPreview(DocumentRevision revision)
     {
-        using var wicFactory = new WicFactory();
-        var wic = new WicEncoder(wicFactory);
         using var compositor = new Compositor(new LayerTreeCompositeProvider(_runtime.Text), _runtime.Store);
         var sampler = new CompositeSampler(compositor, _runtime.Text);
-        return DfpPreview.RenderPng(revision, PreviewMaxEdge, wic, sampler, CancellationToken.None);
+        return DfpPreview.RenderPng(revision, PreviewMaxEdge, sampler, CancellationToken.None);
     }
 
     private void OnDocumentLifecycleChanged(object? sender, DocumentLifecycleEventArgs e)
```

- [ ] **Step 4: Drop the encoder argument at the 20 test sites**

Save this script as `$T/t14-sites.py` and run it from `FW` with `python "$T/t14-sites.py"`:

```python
# DfpWriter no longer takes a WicEncoder: drop that argument at every test site, then each
# `using var factory = new WicFactory();` whose method no longer names `factory`, then the Wic using from a
# file whose code no longer names a WIC type.
import re

FILES = [
    "tests/Darkraise.Imaging.Tests/Documents/DocumentRegistrationGuardTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/DfpSharedSurfaceTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/DfpRoundTripTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/PlacedSourceLoaderTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs",
]
FACTORY = re.compile(r"^[ \t]*using var factory = new WicFactory\(\);\r?\n", re.M)


def drop_unused_factories(text):
    out, pos = [], 0
    for match in FACTORY.finditer(text):
        indent = len(match.group(0)) - len(match.group(0).lstrip(" \t"))
        # The enclosing block ends at the first closing brace indented less than the declaration.
        end = re.compile(r"^[ \t]{0,%d}\}" % (indent - 1), re.M).search(text, match.end())
        body = text[match.end() : end.start() if end else len(text)]
        out.append(text[pos : match.start()])
        if re.search(r"\bfactory\b", body):
            out.append(match.group(0))
        pos = match.end()
    out.append(text[pos:])
    return "".join(out)


total = 0
for path in FILES:
    with open(path, encoding="utf-8", newline="") as f:
        text = f.read()
    text, a = re.subn(r"new DfpWriter\(new WicEncoder\(factory\),\s*", "new DfpWriter(", text)
    text, b = re.subn(
        r"NewWriter\(WicFactory factory, TileStore store\) =>(\s*)new\(new WicEncoder\(factory\), ",
        r"NewWriter(TileStore store) =>\1new(",
        text,
    )
    text, c = re.subn(r"NewWriter\(factory, store\)", "NewWriter(store)", text)
    text, d = re.subn(r"WriteWithFingerprint\((\s*)WicFactory factory,\s*", r"WriteWithFingerprint(\1", text)
    text, e = re.subn(r"WriteWithFingerprint\(factory, ", "WriteWithFingerprint(", text)
    text = drop_unused_factories(text)
    code = re.sub(r"//.*", "", text)
    if not re.search(r"\bWic[A-Z]\w*", code):
        text = re.sub(r"using Darkraise\.Imaging\.Formats\.Wic;\r?\n", "", text)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    print(f"{path}: {a + b + c + d + e}")
    total += a + b + c + d + e
print(f"total {total}")
```

Expected output: `DocumentRegistrationGuardTests.cs: 1`, `DfpSharedSurfaceTests.cs: 1`, `DfpRoundTripTests.cs: 1`, `PlacedSourceLoaderTests.cs: 1`, `DfpWriterTests.cs: 16`, `total 20`. Any other count: stop and report it. Afterwards `rg -n "WicFactory|WicEncoder" tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs tests/Darkraise.Imaging.Tests/Formats/DfpRoundTripTests.cs tests/Darkraise.Imaging.Tests/Formats/DfpSharedSurfaceTests.cs tests/Darkraise.Imaging.Tests/Formats/PlacedSourceLoaderTests.cs tests/Darkraise.Imaging.Tests/Documents/DocumentRegistrationGuardTests.cs` prints nothing.

- [ ] **Step 5: Run the tests**

Run `CLASSES` for `Formats.DfpWriterTests`, `Formats.DfpRoundTripTests`, `Formats.DfpSharedSurfaceTests`, `Formats.PlacedSourceLoaderTests`, `Documents.DocumentRegistrationGuardTests` and `Recovery.AutosaveTests`.
Expected: `total: 77`, `failed: 0` (`AutosaveTests` still decodes a recovery preview with WIC, which proves WIC reads what the managed encoder writes).

- [ ] **Step 6: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs')
git add src/Darkraise.Imaging tests/Darkraise.Imaging.Tests
git commit -m "refactor(imaging): encode previews without WIC"
```

---

### Task 15: PNG export through the managed encoder

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Export/ExportService.cs`, `src/Darkraise.Imaging/EngineRuntime.cs` (the `Export` getter), `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs`, `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs` (one doc comment), `tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json` (re-recorded)
- Modify by script: `tests/Darkraise.Imaging.Tests/Compositing/CompositeSamplerParallelTests.cs`, `tests/Darkraise.Imaging.Tests/Formats/DfpMetadataRoundTripTests.cs`, `ExportGoldenTests.cs`, `ExportServiceTests.cs`, `FaultInjectionTests.cs`, `FlattenToRgba8Tests.cs`, `MetadataPreserveTests.cs` (21 sites)
- Test: one new theory in `tests/Darkraise.Imaging.Tests/Formats/ExportServiceTests.cs`

**Interfaces:**
- Consumes: C2, C5 (`PngEncoder`, and `PngDecoder` in the test), C9.
- Produces: C8 (`ExportService`); `DocumentManager.Save.cs` and `EngineRuntime.Export` no longer create a `WicEncoder`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Confirm the goldens are green before the change**

Run `CLASSES` for `Formats.ExportGoldenTests`.
Expected: `total: 1`, `failed: 0`. If it reports `skipped: 1`, this machine's Windows build is not the one the goldens were recorded on: stop and report BLOCKED, because Step 6 can only re-record on the recording machine.

- [ ] **Step 2: Write the failing test**

In `tests/Darkraise.Imaging.Tests/Formats/ExportServiceTests.cs`, add `using Darkraise.Imaging.Formats.Png;` directly under `using Darkraise.Imaging.Formats.Export;`, and insert this theory directly above the line `[Fact]` that precedes `public async Task EstimateSize_MatchesActualExactly_ForPng()`:

```csharp
    // No backend: PNG is the engine's own encoder, at either depth.
    [Theory]
    [Portable]
    [InlineData(PixelDepthOption.Bpc8)]
    [InlineData(PixelDepthOption.Bpc16)]
    public async Task ExportAsync_Png_WithoutAnyBackend_WritesAFileTheEngineDecodes(PixelDepthOption depth)
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var svc = new ExportService(systemCodecs: null, new ColorEngine(), text: null);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(depth, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await svc.ExportAsync(revision, path, settings, null, ct);

            var sink = new MemoryRasterSink();
            PngDecoder.Decode(await File.ReadAllBytesAsync(path, ct), sink, ct);
            Assert.Equal(new SizeI(64, 64), sink.Size);
            Assert.Equal(depth == PixelDepthOption.Bpc16 ? TileFormat.Bgra16 : TileFormat.Bgra8, sink.Format);
            Assert.Contains(sink.Pixels, b => b != 0);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }
```

Run: `bash tools/build.sh tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`
Expected: FAIL with compile errors at the new `new ExportService(` call in `ExportServiceTests.cs`, and nowhere else: the constructor still requires a `WicEncoder`.

- [ ] **Step 3: Export encodes PNG with PngEncoder**

In `src/Darkraise.Imaging/Formats/Export/ExportService.cs`:

```diff
@@ -5,7 +5,7 @@ using Darkraise.Imaging.Color;
 using Darkraise.Imaging.Compositing;
 using Darkraise.Imaging.Diagnostics;
 using Darkraise.Imaging.Documents;
-using Darkraise.Imaging.Formats.Wic;
+using Darkraise.Imaging.Formats.Png;
 using Darkraise.Imaging.Memory;
 using Darkraise.Imaging.Primitives;
 using Darkraise.Imaging.Text;
@@ -22,16 +22,13 @@ namespace Darkraise.Imaging.Formats.Export;
 public sealed class ExportService
 {
     private readonly IImageCodecBackend? _systemCodecs;
-    private readonly WicEncoder _png;
     private readonly ColorEngine _color;
     private readonly ITextBackend? _text;
 
-    internal ExportService(IImageCodecBackend? systemCodecs, WicEncoder png, ColorEngine color, ITextBackend? text)
+    internal ExportService(IImageCodecBackend? systemCodecs, ColorEngine color, ITextBackend? text)
     {
-        ArgumentNullException.ThrowIfNull(png);
         ArgumentNullException.ThrowIfNull(color);
         _systemCodecs = systemCodecs;
-        _png = png;
         _color = color;
         _text = text;
     }
@@ -76,8 +73,7 @@ public sealed class ExportService
     }
 
     // Real encode to an exact byte count (FR-FILE-17): Encode() always fully materializes the encoded
-    // bytes (WicEncoder round-trips every format through an in-memory COM stream and returns the
-    // complete byte[]), so the estimate and a real export share the identical code path and are
+    // bytes (every encoder returns the complete byte[]), so the estimate and a real export share the identical code path and are
     // byte-identical by construction — no separate "counting stream" abstraction exists to build one
     // against. Concurrent identical requests coalesce onto one Task via the cache below; a 300 ms UI-side
     // debounce is the dialog's concern to own (the engine has no timer facility), so this cache is the
@@ -235,13 +231,13 @@ public sealed class ExportService
             .EncodeJpeg(eightBit, size, j.Quality, j.Subsampling, new MetadataCarry(metadata, policy, stored));
     }
 
-    private byte[] EncodePng(PngOptions p, byte[] pixels, SizeI size, bool srcWide, int pixelCount)
+    private static byte[] EncodePng(PngOptions p, byte[] pixels, SizeI size, bool srcWide, int pixelCount)
     {
         bool dstWide = p.Depth == PixelDepthOption.Bpc16;
         byte[] converted = ConvertDepth(pixels, pixelCount, srcWide, dstWide);
         if (!p.Alpha)
             converted = ForceOpaque(converted, pixelCount, dstWide);
-        return _png.EncodePng(converted, size, dstWide ? TileFormat.Bgra16 : TileFormat.Bgra8);
+        return PngEncoder.Encode(converted, size, dstWide ? TileFormat.Bgra16 : TileFormat.Bgra8);
     }
 
     private byte[] EncodeTiff(
@@ -275,7 +271,7 @@ public sealed class ExportService
     // The flattened composite always reads out at the document's own bit depth (revision.Format); PNG and
     // TIFF pick their own output depth independently (FormatOptions.Depth), so a mismatch converts here,
     // exact-integer per doc 03 (DepthMath.Expand8To16 / Reduce16To8). JPEG has no depth option — it
-    // always forces 8bpc, matching WicEncoder.EncodeJpeg's fixed Bgra8 frame.
+    // always forces 8bpc, matching the JPEG encoder's fixed Bgra8 frame.
     private static byte[] ConvertDepth(byte[] src, int pixelCount, bool srcWide, bool dstWide)
     {
         if (srcWide == dstWide)
@@ -310,7 +306,7 @@ public sealed class ExportService
         }
     }
 
-    // PNG's "Alpha: false" still rides WicEncoder's BGRA container (it has no 24bpp true-color path), so
+    // PNG's "Alpha: false" still writes an RGBA file (the encoder has no 24bpp true-color path), so
     // "no alpha" means the export carries no transparency rather than a narrower pixel format.
     private static byte[] ForceOpaque(byte[] pixels, int pixelCount, bool wide)
     {
```

In `src/Darkraise.Imaging/EngineRuntime.cs` (still inside `lock (_wicGate)`; Task 17 renames the gate):

```diff
@@ -188,12 +188,7 @@ public sealed class EngineRuntime : IAsyncDisposable
             lock (_wicGate)
             {
                 ObjectDisposedException.ThrowIf(_disposed != 0, this);
-                return _export ??= new Formats.Export.ExportService(
-                    SystemCodecs,
-                    new Formats.Wic.WicEncoder(FactoryLocked()),
-                    Color,
-                    Text
-                );
+                return _export ??= new Formats.Export.ExportService(SystemCodecs, Color, Text);
             }
         }
     }
```

In `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs`, the `using (var wic = new WicFactory())` block goes: its body moves out one level and loses the encoder.

```diff
@@ -1,7 +1,6 @@
 using Darkraise.Imaging.Formats;
 using Darkraise.Imaging.Formats.Dfp;
 using Darkraise.Imaging.Formats.Export;
-using Darkraise.Imaging.Formats.Wic;
 using Darkraise.Imaging.Scheduling;
 
 namespace Darkraise.Imaging.Documents
@@ -40,35 +39,22 @@ namespace Darkraise.Imaging.Documents
                             SaveResult result;
                             using (var ms = new MemoryStream())
                             {
-                                using (var wic = new WicFactory())
+                                // The host's flattened copy goes first (modder-adoption spec §3.2,
+                                // D-MA10): it reads the same pinned revision the .dfp will hold, so an
+                                // edit landing meanwhile is in neither file, and a throw here leaves
+                                // the .dfp and the save point exactly as they were.
+                                string? fingerprint = null;
+                                if (effective.WriteFlattened is { } writeFlattened)
                                 {
-                                    var encoder = new WicEncoder(wic);
-                                    // The host's flattened copy goes first (modder-adoption spec §3.2,
-                                    // D-MA10): it reads the same pinned revision the .dfp will hold, so an
-                                    // edit landing meanwhile is in neither file, and a throw here leaves
-                                    // the .dfp and the save point exactly as they were.
-                                    string? fingerprint = null;
-                                    if (effective.WriteFlattened is { } writeFlattened)
-                                    {
-                                        var flattened = new ExportService(
-                                            _runtime.SystemCodecs,
-                                            encoder,
-                                            _runtime.Color,
-                                            _runtime.Text
-                                        ).FlattenToRgba8(pinned, ct);
-                                        fingerprint = writeFlattened(flattened, ct);
-                                    }
-                                    var writer = new DfpWriter(_runtime.Store, _runtime.Color, _runtime.Text);
-                                    result = writer.Write(
-                                        ms,
-                                        pinned,
-                                        effective,
-                                        document.UnknownNodes,
-                                        fingerprint,
-                                        progress,
-                                        ct
-                                    );
+                                    var flattened = new ExportService(
+                                        _runtime.SystemCodecs,
+                                        _runtime.Color,
+                                        _runtime.Text
+                                    ).FlattenToRgba8(pinned, ct);
+                                    fingerprint = writeFlattened(flattened, ct);
                                 }
+                                var writer = new DfpWriter(_runtime.Store, _runtime.Color, _runtime.Text);
+                                result = writer.Write(ms, pinned, effective, document.UnknownNodes, fingerprint, progress, ct);
                                 AtomicFile.Replace(
                                     path,
                                     ms.GetBuffer().AsSpan(0, (int)ms.Length),
```

In `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs`:

```diff
@@ -16,8 +16,8 @@ public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)
     /// Writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10). Runs on the engine
     /// worker that runs the save, after the revision is pinned and before the .dfp is written, with that
     /// revision's pixels as <see cref="ExportService.FlattenToRgba8"/> returns them.
-    /// The image is Width × Height × 4 bytes, allocated while the save holds the pinned revision, its own
-    /// WIC factory and the .dfp's buffers; budget about four bytes per document pixel on top of a plain save
+    /// The image is Width × Height × 4 bytes, allocated while the save holds the pinned revision and the
+    /// .dfp's buffers; budget about four bytes per document pixel on top of a plain save
     /// (64 MiB for a 4,096-pixel square texture, 800 MB at the engine's 200-megapixel limit).
     /// Returns the fingerprint the manifest stores as <c>sourceFingerprint</c>, or null for none. It must not
     /// wait on the UI thread or on engine work (a command, another save): it holds a Background worker. Throw
```

- [ ] **Step 4: Drop the encoder argument at the 21 test sites**

Save this script as `$T/t15-sites.py` and run it from `FW` with `python "$T/t15-sites.py"`:

```python
# ExportService no longer takes a WicEncoder: drop that argument at every test site, then each
# `using var factory = new WicFactory();` whose method no longer names `factory`, then the Wic using from a
# file whose code no longer names a WIC type.
import re

FILES = [
    "tests/Darkraise.Imaging.Tests/Compositing/CompositeSamplerParallelTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/DfpMetadataRoundTripTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/ExportGoldenTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/ExportServiceTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/FaultInjectionTests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs",
    "tests/Darkraise.Imaging.Tests/Formats/MetadataPreserveTests.cs",
]
FACTORY = re.compile(r"^[ \t]*using var factory = new WicFactory\(\);\r?\n", re.M)


def drop_unused_factories(text):
    out, pos = [], 0
    for match in FACTORY.finditer(text):
        indent = len(match.group(0)) - len(match.group(0).lstrip(" \t"))
        # The enclosing block ends at the first closing brace indented less than the declaration.
        end = re.compile(r"^[ \t]{0,%d}\}" % (indent - 1), re.M).search(text, match.end())
        body = text[match.end() : end.start() if end else len(text)]
        out.append(text[pos : match.start()])
        if re.search(r"\bfactory\b", body):
            out.append(match.group(0))
        pos = match.end()
    out.append(text[pos:])
    return "".join(out)


total = 0
for path in FILES:
    with open(path, encoding="utf-8", newline="") as f:
        text = f.read()
    # Only a WicEncoder passed as an argument: a fixture built with `new WicEncoder(...).Encode...` stays.
    text, count = re.subn(r"new WicEncoder\((?:new WicFactory\(\)|factory)\),\s*", "", text)
    text = drop_unused_factories(text)
    code = re.sub(r"//.*", "", text)
    if not re.search(r"\bWic[A-Z]\w*", code):
        text = re.sub(r"using Darkraise\.Imaging\.Formats\.Wic;\r?\n", "", text)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    print(f"{path}: {count}")
    total += count
print(f"total {total}")
```

Expected output: `CompositeSamplerParallelTests.cs: 1`, `DfpMetadataRoundTripTests.cs: 1`, `ExportGoldenTests.cs: 1`, `ExportServiceTests.cs: 8`, `FaultInjectionTests.cs: 2`, `FlattenToRgba8Tests.cs: 1`, `MetadataPreserveTests.cs: 7`, `total 21`. Any other count: stop and report it. The fixtures those files build with `new WicEncoder(new WicFactory()).Encode...` and the exports they read back with `new WicDecoder(...)` are untouched.

- [ ] **Step 5: See the goldens go red for PNG only**

Run `CLASSES` for `Formats.ExportGoldenTests`.
Expected: `failed: 1`, and the failure message lists only names that start with `png` (ten of them: `png16-from16`, `png16-from8`, `png8-adobe-converted`, `png8-adobe-kept`, `png8-alpha`, `png8-bicubic-width-333-from16`, `png8-from16`, `png8-lanczos-long-edge-100`, `png8-nearest-percent-50`, `png8-opaque`). A `jpeg` or `tiff` name in the list is a finding: stop and report it.

- [ ] **Step 6: Re-record the goldens and check that only PNG moved**

Run from `FW`: `DARKRAISE_IMAGING_EXPORT_GOLDENS=record timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --no-ansi --filter-class Darkraise.Imaging.Tests.Formats.ExportGoldenTests | grep -aE "^\s+(total|failed):"`
Expected: `failed: 0`; the run rewrote `tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json`.

Save this script as `$T/t15-goldens.py` and run it from `FW` with `python "$T/t15-goldens.py"`:

```python
# After re-recording: every png* hash changed, nothing else did, and the Windows build is the same.
import json
import subprocess

PATH = "tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json"
old = json.loads(subprocess.run(["git", "show", f"HEAD:{PATH}"], capture_output=True, text=True, check=True).stdout)
with open(PATH, encoding="utf-8") as f:
    new = json.load(f)
problems = []
if old["windowsBuild"] != new["windowsBuild"]:
    problems.append(f"windowsBuild {old['windowsBuild']} -> {new['windowsBuild']}: record on the machine that recorded it")
if sorted(old["hashes"]) != sorted(new["hashes"]):
    problems.append("the set of golden names changed")
for name in sorted(old["hashes"]):
    changed = old["hashes"][name] != new["hashes"].get(name)
    if name.startswith("png") and not changed:
        problems.append(f"{name}: unchanged, but PNG now comes from another encoder")
    if not name.startswith("png") and changed:
        problems.append(f"{name}: changed, but only PNG may change")
print("\n".join(problems) if problems else "ok: %d png hashes changed, %d others kept" % (
    sum(n.startswith("png") for n in old["hashes"]), sum(not n.startswith("png") for n in old["hashes"])))
raise SystemExit(1 if problems else 0)
```

Expected: `ok: 10 png hashes changed, 6 others kept`, exit code 0. Anything else: `git checkout -- tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json`, stop and report the script's lines.

- [ ] **Step 7: Run the tests**

Run `CLASSES` for `Formats.ExportGoldenTests`, `Formats.ExportServiceTests`, `Formats.FaultInjectionTests`, `Formats.FlattenToRgba8Tests`, `Formats.MetadataPreserveTests`, `Formats.DfpMetadataRoundTripTests`, `Formats.AtomicSaveTests` and `Compositing.CompositeSamplerParallelTests` (the build inside `CLASSES` copies the re-recorded goldens to the output).
Expected: `failed: 0`. Then `bash tools/test-imaging.sh --project editor Darkraise.Imaging.Editor.Tests.Dialogs`: `failed 0`, or only failures `L/baseline.md` lists (the editor's export dialog estimates PNG sizes through this service).

- [ ] **Step 8: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs')
git add src/Darkraise.Imaging tests/Darkraise.Imaging.Tests
git commit -m "feat(imaging): export PNG with the managed encoder"
```

---

### Task 16: PNG and BMP report as built-in

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/CodecRegistry.cs:35,38,335,337`, `CHANGELOG.md`
- Test: `tests/Darkraise.Imaging.Tests/Formats/OpenAsyncTests.cs:257-259`

**Interfaces:**
- Consumes: none (the codecs became the engine's own in Tasks 12 to 15).
- Produces: `CodecRegistry` descriptors and probe results for PNG and BMP carry `CodecSource.BuiltIn`.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing assertions**

In `tests/Darkraise.Imaging.Tests/Formats/OpenAsyncTests.cs`, in `CodecRegistry_All_ExposesExpectedCapabilities`:

```diff
@@ -256,7 +256,14 @@ public sealed class OpenAsyncTests
 
         var png = Single(codecs, FileFormat.Png);
         Assert.True(png.CanDecode && png.CanEncode);
-        Assert.Equal(CodecSource.WicInbox, png.Source);
+        Assert.Equal(CodecSource.BuiltIn, png.Source);
+
+        var bmp = Single(codecs, FileFormat.Bmp);
+        Assert.True(bmp.CanDecode);
+        Assert.Equal(CodecSource.BuiltIn, bmp.Source);
+
+        var jpeg = Single(codecs, FileFormat.Jpeg);
+        Assert.Equal(CodecSource.WicInbox, jpeg.Source);
 
         var dfp = Single(codecs, FileFormat.Dfp);
         Assert.True(dfp.CanDecode && dfp.CanEncode);
```

- [ ] **Step 2: Run to see it fail**

Run `CLASSES` for `Formats.OpenAsyncTests`.
Expected: `failed: 1` — `CodecRegistry_All_ExposesExpectedCapabilities` with `Expected: BuiltIn`, `Actual: WicInbox`.

- [ ] **Step 3: Mark the two formats built-in**

In `src/Darkraise.Imaging/Formats/CodecRegistry.cs` (JPEG, GIF and TIFF keep `WicInbox`):

```diff
@@ -32,10 +32,10 @@ public sealed class CodecRegistry
     // separately because its identity is a FourCC at offset 8 inside the RIFF envelope, not a leading prefix.
     private static readonly (FileFormat Format, byte[] Magic, CodecSource Source)[] Signatures =
     [
-        (FileFormat.Png, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], CodecSource.WicInbox),
+        (FileFormat.Png, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], CodecSource.BuiltIn),
         (FileFormat.Jpeg, [0xFF, 0xD8, 0xFF], CodecSource.WicInbox),
         (FileFormat.Gif, [0x47, 0x49, 0x46, 0x38], CodecSource.WicInbox), // "GIF8" (87a/89a)
-        (FileFormat.Bmp, [0x42, 0x4D], CodecSource.WicInbox), // "BM"
+        (FileFormat.Bmp, [0x42, 0x4D], CodecSource.BuiltIn), // "BM"
         (FileFormat.Tiff, [0x49, 0x49, 0x2A, 0x00], CodecSource.WicInbox), // little-endian II*
         (FileFormat.Tiff, [0x4D, 0x4D, 0x00, 0x2A], CodecSource.WicInbox), // big-endian MM*
         (FileFormat.Psd, [0x38, 0x42, 0x50, 0x53], CodecSource.BuiltIn), // "8BPS"
@@ -332,9 +332,9 @@ public sealed class CodecRegistry
         [
             new(FileFormat.Dfp, [".dfp"], true, true, CodecSource.BuiltIn),
             new(FileFormat.Jpeg, [".jpg", ".jpeg"], true, true, CodecSource.WicInbox),
-            new(FileFormat.Png, [".png"], true, true, CodecSource.WicInbox),
+            new(FileFormat.Png, [".png"], true, true, CodecSource.BuiltIn),
             new(FileFormat.Tiff, [".tif", ".tiff"], true, true, CodecSource.WicInbox),
-            new(FileFormat.Bmp, [".bmp"], true, true, CodecSource.WicInbox),
+            new(FileFormat.Bmp, [".bmp"], true, true, CodecSource.BuiltIn),
             new(FileFormat.Gif, [".gif"], true, false, CodecSource.WicInbox), // animated GIF write is Stage 9
             // Decode only — nothing in this build writes a PSD. Advertising the extension claims every
             // .psd, including the colour modes the decoder refuses; a named refusal a user can act on
```

- [ ] **Step 4: Run the tests**

Run `CLASSES` for `Formats.OpenAsyncTests`, `Formats.CodecPluginRegistryTests`, `Formats.PluginProbeTests` and `Formats.RawProbeTests`.
Expected: `failed: 0`.

- [ ] **Step 5: Record the change**

In `CHANGELOG.md`, under `## [Unreleased]`, at the end of the `### Changed` list (directly after the item that ends `skip the sink's band buffer.`), add:

```markdown
- `Darkraise.Imaging` reads and writes PNG and reads BMP with its own managed codecs on every OS; WIC no longer
  handles either, and `CodecRegistry` reports both as `CodecSource.BuiltIn`. **Behaviour changes:** a 16-bit
  greyscale PNG opens at 16 bits per channel (WIC reduced it to 8); a PNG's `eXIf` block is read into the
  document's metadata and its XMP packet is kept as written; a PNG with truncated or corrupt image data is
  refused with `MalformedFileException` instead of opening degraded; an exported PNG holds the same pixels in
  different bytes; a BMP with a 52-byte header opens.
- `Darkraise.Imaging`: an atomic save renames with `File.Replace` or `File.Move` and no longer calls `kernel32`.
  The rename of a file that did not exist before is no longer flushed to disk, so a power cut right after a
  first save can lose it, and `DiskFullException` reports 0 free bytes for a UNC destination.
```

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Imaging/Formats/CodecRegistry.cs tests/Darkraise.Imaging.Tests/Formats/OpenAsyncTests.cs
git add src/Darkraise.Imaging/Formats/CodecRegistry.cs tests/Darkraise.Imaging.Tests/Formats/OpenAsyncTests.cs CHANGELOG.md
git commit -m "feat(imaging): report PNG and BMP as built-in"
```

---

### Task 17: Remove the engine's WIC PNG and BMP paths

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Wic/WicEncoder.cs`, `src/Darkraise.Imaging/EngineRuntime.cs`, and one comment each in `src/Darkraise.Imaging/Documents/Commands/StructuralCommands.cs:195`, `src/Darkraise.Imaging/Formats/Clipboard/DibV5.cs:14`, `src/Darkraise.Imaging/Formats/Psd/PsdCodec.cs:12`
- Modify: `tests/Darkraise.Imaging.Tests/Formats/WicEncodeTests.cs`, `MetadataPreserveTests.cs`, `RawProbeTests.cs`, `ClipboardCodecAccessTests.cs`

**Interfaces:**
- Consumes: C5 (`PngEncoder` in the test fixtures), C9.
- Produces: no code outside `Windows/` and `Formats/Wic/` names `WicFactory`, `WicEncoder` or `WicDecoder` (Task 19's guard).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

- [ ] **Step 1: See what the guard still finds**

Run from `FW`: `rg -n "WicFactory|WicEncoder|WicDecoder" src/Darkraise.Imaging -g '*.cs' -g '!**/Windows/**' -g '!**/Formats/Wic/**'`
Expected: lines in exactly four files — `EngineRuntime.cs` (the factory, the decoder and `FactoryLocked`), and one comment each in `Documents/Commands/StructuralCommands.cs`, `Formats/Clipboard/DibV5.cs` and `Formats/Psd/PsdCodec.cs`. A line in any other file means an earlier task is incomplete: stop and report it.

- [ ] **Step 2: Move the test fixtures off EncodePng and EncodeBmp**

In `tests/Darkraise.Imaging.Tests/Formats/WicEncodeTests.cs` (the 16-bit PNG fact tested the WIC encoder that is about to go; `PngEncoderTests` and `PngWicParityTests` cover the managed one):

```diff
@@ -1,4 +1,5 @@
 using Darkraise.Imaging.Formats;
+using Darkraise.Imaging.Formats.Png;
 using Darkraise.Imaging.Formats.Wic;
 using Darkraise.Imaging.Primitives;
 using Darkraise.Imaging.Tiles;
@@ -29,8 +30,8 @@ public sealed class WicEncodeTests
         var encoder = new WicEncoder(factory);
         byte[] bytes = kind switch
         {
-            "png" => encoder.EncodePng(px, size, TileFormat.Bgra8),
-            "bmp" => encoder.EncodeBmp(px, size, TileFormat.Bgra8),
+            "png" => PngEncoder.Encode(px, size, TileFormat.Bgra8),
+            "bmp" => BmpBuilder.FromBgra8(px, size),
             _ => encoder.EncodeTiff(px, size, TileFormat.Bgra8, TiffCompression.Zip),
         };
 
@@ -48,32 +49,6 @@ public sealed class WicEncodeTests
         }
     }
 
-    // 16-bit PNG round-trip through the real encoder (Task 4's deferred deep-path closure): BGRA16 tiles
-    // swizzle B<->R into WIC 64bppRGBA on encode and back on decode, preserving all four 16-bit channels.
-    [Fact]
-    public void Encode_16BitPng_RoundTripsThroughRealEncoder()
-    {
-        var factory = new WicFactory();
-        var store = NewStore();
-        var size = new SizeI(20, 10);
-        byte[] px = SyntheticImage.Bgra16(size.Width, size.Height, seed: 11);
-
-        byte[] png = new WicEncoder(factory).EncodePng(px, size, TileFormat.Bgra16);
-        var decoded = new WicDecoder(factory).Decode(png, store, out _, out var delta);
-        try
-        {
-            Assert.Equal(TileFormat.Bgra16, decoded.Format);
-            Assert.Equal(size, decoded.Surface.Size);
-            using var lease = decoded.Surface.ReadTile(new TileIndex(0, 0));
-            for (int i = 0; i < 8; i++)
-                Assert.Equal(px[i], lease.Pixels[i]); // top-left BGRA16 pixel (8 bytes) round-trips
-        }
-        finally
-        {
-            Release(delta);
-        }
-    }
-
     // Every EXIF orientation baked exactly: a 2x3 asymmetric fixture (six distinct pixels) is encoded as a
     // lossless TIFF carrying the orientation tag, decoded, and each destination pixel is checked against the
     // canonical upright arrangement. Dimensions swap for the transposed values (5-8); the reported flag is
```

In `tests/Darkraise.Imaging.Tests/Formats/MetadataPreserveTests.cs`:

```diff
@@ -3,6 +3,7 @@ using Darkraise.Imaging.Color;
 using Darkraise.Imaging.Documents;
 using Darkraise.Imaging.Formats;
 using Darkraise.Imaging.Formats.Export;
+using Darkraise.Imaging.Formats.Png;
 using Darkraise.Imaging.Formats.Wic;
 using Darkraise.Imaging.Gpu;
 using Darkraise.Imaging.Primitives;
@@ -123,11 +124,7 @@ public sealed class MetadataPreserveTests
         // must carry nothing rather than an empty carrier that looks like preserved metadata.
         await using var engine = NewEngine();
         var size = new SizeI(8, 8);
-        byte[] png = new WicEncoder(new WicFactory()).EncodePng(
-            SyntheticImage.Bgra8(size.Width, size.Height, seed: 5),
-            size,
-            TileFormat.Bgra8
-        );
+        byte[] png = PngEncoder.Encode(SyntheticImage.Bgra8(size.Width, size.Height, seed: 5), size, TileFormat.Bgra8);
         string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
         await File.WriteAllBytesAsync(path, png, Ct);
         try
```

In `tests/Darkraise.Imaging.Tests/Formats/RawProbeTests.cs`:

```diff
@@ -1,6 +1,7 @@
 using Darkraise.Imaging;
 using Darkraise.Imaging.Documents;
 using Darkraise.Imaging.Formats;
+using Darkraise.Imaging.Formats.Png;
 using Darkraise.Imaging.Formats.Wic;
 using Darkraise.Imaging.Gpu;
 using Darkraise.Imaging.Primitives;
@@ -55,11 +56,7 @@ public sealed class RawProbeTests
         // "Content, not extension, governs" (FR-FILE-03) still holds: the extension only breaks the tie
         // between two files that BOTH open with TIFF magic. A PNG called .arw is a PNG.
         var size = new SizeI(4, 4);
-        byte[] png = new WicEncoder(new WicFactory()).EncodePng(
-            SyntheticImage.Bgra8(size.Width, size.Height, seed: 9),
-            size,
-            TileFormat.Bgra8
-        );
+        byte[] png = PngEncoder.Encode(SyntheticImage.Bgra8(size.Width, size.Height, seed: 9), size, TileFormat.Bgra8);
         string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.arw");
         await File.WriteAllBytesAsync(path, png, Ct);
         await using var engine = NewEngine();
```

In `tests/Darkraise.Imaging.Tests/Formats/ClipboardCodecAccessTests.cs`:

```diff
@@ -22,7 +22,7 @@ public sealed class ClipboardCodecAccessTests
         var second = engine.Clipboard;
 
         Assert.NotNull(first);
-        Assert.Same(first, second); // one codec per runtime, like WicDecoder
+        Assert.Same(first, second); // one codec per runtime
     }
 
     [Fact]
```

- [ ] **Step 3: Delete the WIC PNG and BMP encoders**

In `src/Darkraise.Imaging/Formats/Wic/WicEncoder.cs`:

```diff
@@ -16,9 +16,6 @@ internal sealed class WicEncoder(WicFactory factory)
 {
     private static readonly StrategyBasedComWrappers ComWrappers = new();
 
-    public byte[] EncodePng(ReadOnlySpan<byte> pixels, SizeI size, TileFormat fmt) =>
-        Encode(pixels, size, fmt, Wic.ContainerFormatPng, 0, default, default, default);
-
     public byte[] EncodeJpeg(
         ReadOnlySpan<byte> pixels,
         SizeI size,
@@ -85,9 +82,6 @@ internal sealed class WicEncoder(WicFactory factory)
             storedBlocks
         );
 
-    public byte[] EncodeBmp(ReadOnlySpan<byte> pixels, SizeI size, TileFormat fmt) =>
-        Encode(pixels, size, fmt, Wic.ContainerFormatBmp, 0, default, default, default);
-
     // Stamps the EXIF orientation tag while encoding (doc 10 §Metadata: export rewrites orientation). Used to
     // build oriented fixtures for the decode-side bake; container must be JPEG or TIFF to carry the tag.
     internal byte[] EncodeWithOrientation(
```

- [ ] **Step 4: The runtime owns no WIC factory**

In `src/Darkraise.Imaging/EngineRuntime.cs`: the factory, the decoder, `FactoryLocked` and the `WicDecoder` property go; `_wicGate` becomes `_gate` at its declaration and in both `lock` statements; `DisposeAsync` loses its factory line.

```diff
@@ -137,31 +137,12 @@ public sealed class EngineRuntime : IAsyncDisposable
     // queue and the real 30-minute timer.
     internal void RunHygieneSweepForTests() => RunHygieneSweep();
 
-    // One WIC imaging factory per runtime (doc 10 §WIC interop), created lazily on the first open so
-    // engines that never decode a file pay no COM cost. The decoder is stateless over the factory.
-    private readonly Lock _wicGate = new();
-    private Formats.Wic.WicFactory? _wicFactory;
-    private Formats.Wic.WicDecoder? _wicDecoder;
+    // Guards the lazy creation of the clipboard codec and the export service.
+    private readonly Lock _gate = new();
 
     private Formats.Clipboard.ClipboardCodec? _clipboard;
     private Formats.Export.ExportService? _export;
 
-    // The one COM imaging factory this runtime will ever own, shared by the decoder and the clipboard
-    // codec: DisposeAsync releases a single _wicFactory, so whichever consumer arrives first creates it
-    // and the other reuses it. Caller must hold _wicGate.
-    private Formats.Wic.WicFactory FactoryLocked() => _wicFactory ??= new Formats.Wic.WicFactory();
-
-    internal Formats.Wic.WicDecoder WicDecoder
-    {
-        get
-        {
-            if (_wicDecoder is not null)
-                return _wicDecoder;
-            lock (_wicGate)
-                return _wicDecoder ??= new Formats.Wic.WicDecoder(FactoryLocked());
-        }
-    }
-
     /// <summary>
     /// The PNG/DIBV5/DIB clipboard codec (doc 10 §Clipboard codec). Built lazily over this runtime's
     /// tile store — the codec's constructor is internal precisely so the runtime
@@ -173,7 +154,7 @@ public sealed class EngineRuntime : IAsyncDisposable
         {
             if (_clipboard is not null)
                 return _clipboard;
-            lock (_wicGate)
+            lock (_gate)
                 return _clipboard ??= new Formats.Clipboard.ClipboardCodec(Store, Text);
         }
     }
@@ -185,7 +166,7 @@ public sealed class EngineRuntime : IAsyncDisposable
         {
             if (_export is not null)
                 return _export;
-            lock (_wicGate)
+            lock (_gate)
             {
                 ObjectDisposedException.ThrowIf(_disposed != 0, this);
                 return _export ??= new Formats.Export.ExportService(SystemCodecs, Color, Text);
@@ -218,7 +199,6 @@ public sealed class EngineRuntime : IAsyncDisposable
         await Documents.CloseAllAsync().ConfigureAwait(false);
         _hygieneTimer.Dispose();
         Recovery.Shutdown(); // stop the autosave timer before Workers below: it enqueues onto the pool
-        _wicFactory?.Dispose(); // release the COM imaging factory if any open ever created it
         Color.Dispose();
         Workers.Dispose();
         Accelerator?.Dispose();
```

- [ ] **Step 5: Three comments stop naming WicDecoder**

In `src/Darkraise.Imaging/Documents/Commands/StructuralCommands.cs`:

```diff
@@ -192,7 +192,7 @@ public sealed class PasteLayerCommand : DocumentCommand
     // profile conversion via ConvertDepthCommand, assumes it) — ProfileCommands.cs:178-181 already paid
     // for skipping this once, for a placed source's depth drifting from the document's: an
     // IndexOutOfRangeException reading an 8-bit source as 16-bit, silent garbage the other way around.
-    // A clipboard source's depth is whatever WicDecoder picked for the bytes it decoded and is not
+    // A clipboard source's depth is whatever its decoder picked for the bytes it decoded and is not
     // guaranteed to match the document pasted into, so this conversion is not optional.
     private static Darkraise.Imaging.Tiles.TileSurface MatchDocumentDepth(
         Darkraise.Imaging.Tiles.TileSurface source,
```

In `src/Darkraise.Imaging/Formats/Clipboard/DibV5.cs`:

```diff
@@ -11,7 +11,7 @@ namespace Darkraise.Imaging.Formats.Clipboard;
 
 // Manual BITMAPV5HEADER / BITMAPINFOHEADER codec for the CF_DIBV5 / CF_DIB clipboard formats (doc 10
 // §Clipboard codec). Clipboard DIB payloads carry no BITMAPFILEHEADER (unlike a .bmp file on disk) — the
-// buffer starts directly at the info header, so this does not reuse WicDecoder's BMP path even though the
+// buffer starts directly at the info header, so this does not reuse the .bmp file reader even though the
 // pixel layout is otherwise the same GDI DIB shape. Only BI_RGB/BI_BITFIELDS at 24/32 bpp are recognized;
 // every other combination (indexed color, RLE, 16 bpp, JPEG/PNG-in-DIB) is a typed rejection. Every
 // size/offset read from the untrusted clipboard bytes is bounds-checked through SafeBinaryReader before the
```

In `src/Darkraise.Imaging/Formats/Psd/PsdCodec.cs`:

```diff
@@ -9,7 +9,7 @@ namespace Darkraise.Imaging.Formats.Psd;
 
 /// <summary>
 /// Decodes a PSD's merged composite into a document tile surface (FR-FILE-06, doc 10 §PSD import),
-/// mirroring <c>WicDecoder.Ingest</c>: uniform surface, one image-wide <see cref="SurfaceWriter"/>,
+/// the way every decoder ingests: uniform surface, one image-wide <see cref="SurfaceWriter"/>,
 /// 256-row bands. Per-layer rasters are a separate pass. The returned delta carries the writer's fresh
 /// tile references and the caller owns it — see OpenAsync's handoff.
 /// </summary>
```

- [ ] **Step 6: Run the guard, the solution build and the tests**

Run the command of Step 1 again. Expected: it prints nothing.
Run: `bash tools/build.sh` (the whole solution: the editor and the benchmarks also reference the engine). Expected: `errors: 0`.
Run `CLASSES` for `Formats.WicEncodeTests`, `Formats.MetadataPreserveTests`, `Formats.RawProbeTests`, `Formats.ClipboardCodecAccessTests`, `Formats.ExportServiceTests` and `EngineSmokeTests`, then `bash tools/test-imaging.sh Darkraise.Imaging.Tests.Windows Darkraise.Imaging.Tests.Recovery`.
Expected: `failed: 0` and `failed 0`.

- [ ] **Step 7: Commit**

```bash
csharpier format $(git diff --name-only -- '*.cs')
git add src/Darkraise.Imaging tests/Darkraise.Imaging.Tests
git commit -m "refactor(imaging): remove the engine's WIC PNG path"
```

---

### Task 18: The portable CI job

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Test: `tests/Darkraise.Imaging.Tests/PortableEngineRoundTripTests.cs` (new)

**Interfaces:**
- Consumes: C2, C5 (`PngDecoder` in the test); the `[Portable]` tests of Tasks 2 to 15.
- Produces: the `imaging` job of `portable-tests.yml`, which `ci.yml` and `publish.yml` already call.

**Items:** 37

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the engine round-trip tests**

`tests/Darkraise.Imaging.Tests/PortableEngineRoundTripTests.cs`:

```csharp
using System.IO.Compression;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect, like the helper of the same
// name in Recovery/RelaunchTests.cs.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        ctx.EnsureUnlocked(node, LayerMutationKind.Pixels);
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// What an engine with no backend at all must still do on every OS: save a .dfp with its PNG preview and open
// it again, and snapshot a dirty document for recovery and recover it in the next session. Saves join the
// VerificationHooks collection like every other class that saves.
[Portable]
[Collection("VerificationHooks")]
public sealed class PortableEngineRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineOptions Options(string? recoveryDirectory = null) =>
        new()
        {
            WorkerThreads = 1,
            Gpu = GpuMode.Off,
            Recovery = recoveryDirectory is null
                ? new RecoveryOptions()
                : new RecoveryOptions { RecoveryDirectory = recoveryDirectory },
        };

    private static async Task<Document> NewPaintedDocumentAsync(EngineRuntime engine)
    {
        var document = await engine.Documents.CreateAsync(
            new SizeI(300, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await document.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
        return document;
    }

    private static MemoryRasterSink DecodePng(ReadOnlyMemory<byte> png)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(png, sink, Ct);
        return sink;
    }

    private static byte[] FirstTile(Document document)
    {
        var layer = Assert.IsType<RasterLayer>(document.CurrentRevision.Root.Children[0]);
        using var lease = layer.Surface.ReadTile(new TileIndex(0, 0));
        return lease.Pixels.ToArray();
    }

    [Fact]
    public async Task ASavedDfp_HoldsADecodablePreview_AndOpensAgain()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-portable-{Guid.NewGuid():N}.dfp");
        await using var engine = EngineRuntime.Create(Options());
        try
        {
            var document = await NewPaintedDocumentAsync(engine);
            byte[] painted = FirstTile(document);

            await engine.Documents.SaveAsync(document, path, ct: Ct);

            using (var zip = ZipFile.OpenRead(path))
            {
                using var entry = zip.GetEntry("preview.png")!.Open();
                using var png = new MemoryStream();
                await entry.CopyToAsync(png, Ct);
                var preview = DecodePng(png.ToArray());
                Assert.Equal(new SizeI(300, 200), preview.Size);
                Assert.Equal(new byte[] { 0x55, 0x55, 0x55, 0x55 }, preview.Pixel8At(10, 10));
                Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, preview.Pixel8At(280, 10));
            }

            var reopened = (await engine.Documents.OpenDfpAsync(path, ct: Ct)).Document;
            Assert.Equal(new SizeI(300, 200), reopened.CurrentRevision.CanvasSize);
            Assert.Equal(painted, FirstTile(reopened));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ASnapshot_IsFoundWithItsPreview_AndRecovered_ByTheNextSession()
    {
        string recovery = Directory.CreateTempSubdirectory("darkraise-imaging-portable-").FullName;
        try
        {
            byte[] painted;
            await using (var first = EngineRuntime.Create(Options(recovery)))
            {
                var document = await NewPaintedDocumentAsync(first);
                painted = FirstTile(document);
                await first.Recovery.SnapshotNowAsync(document.Id, Ct);
            }

            await using var second = EngineRuntime.Create(Options(recovery));
            var candidate = Assert.Single(await second.Recovery.ScanAsync(Ct));
            Assert.True(candidate.IsReadable);
            var preview = DecodePng(candidate.PreviewPng);
            Assert.Equal(new SizeI(300, 200), preview.Size);
            Assert.Equal(new byte[] { 0x55, 0x55, 0x55, 0x55 }, preview.Pixel8At(10, 10));

            var recovered = await second.Recovery.RecoverAsync(candidate.Id, ct: Ct);
            Assert.Equal(new SizeI(300, 200), recovered.CurrentRevision.CanvasSize);
            Assert.True(recovered.History.IsDirty);
            Assert.Equal(painted, FirstTile(recovered));
        }
        finally
        {
            Directory.Delete(recovery, recursive: true);
        }
    }
}
```

- [ ] **Step 2: Run the portable subset on Windows**

Run from `FW`: `timeout 900 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'; timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --no-ansi --filter-trait "Category=Portable" 2>&1 | grep -aE "^failed |^skipped |^\s+(total|failed|succeeded|skipped):"; dotnet build-server shutdown`
Expected: `total: 373`, `failed: 0`, `skipped: 1` (`IoErrorsTests.AWriteToAFullDevice_ClassifiesAsDiskFull`). These two facts pass on arrival on Windows: Tasks 12 to 17 made them possible, and the job of Step 4 is what runs them where they matter. A failure here is a finding against those tasks: report it, do not change the engine in this task.

- [ ] **Step 3: Check that nothing portable names a Windows backend**

Run from `FW`: `rg -c "TestEngines\.|Wic[A-Z]|DirectWrite|DWrite" $(rg -l "\[Portable\]" tests/Darkraise.Imaging.Tests -g '*.cs')`
Expected: exactly four files are listed, the ones that mark single methods `[Portable]` beside Windows-only methods: `ClipboardCodecTests.cs`, `DfpWriterTests.cs`, `ExportServiceTests.cs` and `RelaunchTests.cs`. Any other file in the output is a test class that is `[Portable]` as a whole and names a Windows backend: report it. In those four files, read each method marked `[Portable]` (two, one, one and four of them) and confirm none names `TestEngines` or a `Wic` type.

- [ ] **Step 4: Add the job**

In `.github/workflows/portable-tests.yml`, append this job after the `core` job (same indentation as `core:`; keep one empty line between the jobs):

```yaml
  # The engine tests that need no Windows backend (Category=Portable): the managed PNG and BMP codecs,
  # atomic saves, session locks, and a .dfp and recovery round trip.
  imaging:
    strategy:
      fail-fast: false
      matrix:
        os: [ubuntu-latest, macos-latest]
    runs-on: ${{ matrix.os }}
    steps:
      - uses: actions/checkout@v4

      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      - name: Build
        run: dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release

      - name: Test
        run: >-
          dotnet tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.dll
          --filter-trait "Category=Portable" --no-ansi
          --report-trx --results-directory test-results/imaging

      - name: Upload test results
        if: failure()
        continue-on-error: true
        uses: actions/upload-artifact@v4
        with:
          name: portable-imaging-test-results-${{ matrix.os }}
          path: test-results/imaging
          if-no-files-found: ignore
          retention-days: 7
```

Also change the file's header comment so it covers both jobs:

```diff
-# Called by ci.yml and publish.yml: the core must build and pass its suite off Windows.
-# Windows needs no leg here, because the callers' Windows jobs already run this suite.
+# Called by ci.yml and publish.yml: the core must build and pass its suite off Windows, and so must the
+# imaging engine's portable tests. Windows needs no leg here, because the callers' Windows jobs already
+# run both suites whole.
```

- [ ] **Step 5: Validate the workflow and the cross-build**

Run from `FW`: `npx --yes js-yaml@4.1.0 .github/workflows/portable-tests.yml > /dev/null && echo "yaml ok"`
Expected: `yaml ok`.
Run from `FW`: `timeout 900 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -r linux-x64 -v q -nologo 2>&1 | grep -E ": error |Build succeeded" | awk '!s[$0]++'; dotnet build-server shutdown`
Expected: `Build succeeded.` and no error line (this machine cannot run the result; the job is first exercised by a `feat/**` push, which is the owner's, and register row 37 records it).

- [ ] **Step 6: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Tests/PortableEngineRoundTripTests.cs
git add tests/Darkraise.Imaging.Tests/PortableEngineRoundTripTests.cs .github/workflows/portable-tests.yml
git commit -m "ci(imaging): run the portable tests off Windows"
```

---

### Task 19: Acceptance run

**Files:**
- Create: `L/acceptance.md` (ledger, not committed)
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (the Note cell of row 33)
- Test: the whole engine and editor suites, two benchmark rows, the PNG timing harness, the darkfoto suites, a grep guard

**Interfaces:**
- Consumes: C1, C10.
- Produces: none.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: The seam guards**

Run from `FW`: `rg -n "WicFactory|WicEncoder|WicDecoder" src/Darkraise.Imaging -g '*.cs' -g '!**/Windows/**' -g '!**/Formats/Wic/**'`
Expected: prints nothing.
Run from `FW`: `rg -n "kernel32|LibraryImport|DllImport" src/Darkraise.Imaging/Formats/AtomicFile.cs src/Darkraise.Imaging/Formats/IoErrors.cs src/Darkraise.Imaging/Formats/Png src/Darkraise.Imaging/Formats/Bmp`
Expected: prints nothing.
Any line from either command is a finding: report it.

- [ ] **Step 2: Whole suites**

Run as a background task watched with Monitor: `timeout 10800 bash tools/test-imaging.sh > "$T/t19-imaging.txt" 2>&1; timeout 3600 bash tools/test-imaging.sh --project editor > "$T/t19-editor.txt" 2>&1`
Expected: every shard's `failed M` equals the baseline's. Totals differ from the baseline only by this plan's tests: the new shards `Darkraise.Imaging.Tests.Formats.Png` (`total 347`) and `Darkraise.Imaging.Tests.Formats.Bmp` (`total 78`) have no baseline line; `Darkraise.Imaging.Tests` (`total 4`) and `Darkraise.Imaging.Tests.Formats` (`total 743`) are larger than their baseline lines; every other shard's total equals the baseline's. A shard that fails more than its baseline, or whose total is smaller, is a finding with the test names.

- [ ] **Step 3: Benchmarks and the PNG timing**

Run as a background task: `timeout 3600 bash tools/bench-imaging.sh open.jpeg24 export.estimate > "$T/t19-bench.txt" 2>&1`
Expected: the run prints `[reference hardware - gating]` or `[non-reference hardware - informational]`. On reference hardware `open.jpeg24` meets its target (spec §10 item 5); otherwise its measured value is within 10% of `L/baseline.md`'s. Outside that it is a finding with both numbers. `export.estimate` reads 0.000 by construction (register row 36): record it, do not judge it.
Then, when the benchmark run has ended, from `$T/pngtiming`: `timeout 900 dotnet run -c Release 2>&1 | grep -E "^(decode-ms|encode-ms|exported-bytes) " | tee "$T/t19-png.txt"; dotnet build-server shutdown`
Expected: three lines. They are recorded beside the baseline's, not gated; say in the report by how much each moved.

- [ ] **Step 4: The darkfoto suites**

From `DF`: `git status --short` prints nothing (this plan never edits darkfoto), then `timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": error " | awk '!s[$0]++'` — expected: prints nothing. Then run as a background task watched with Monitor (the script is Task 1 Step 4's; recreate it from there if `$T` was cleaned):
`timeout 7200 bash "$T/app-sequence.sh" > "$T/t19-darkfoto.txt" 2>&1; for s in Engine.Native Verification; do echo "== Darkfoto.$s.Tests"; timeout 1800 "C:/Repositories/Personal/darkfoto/tests/Darkfoto.$s.Tests/bin/Release/net10.0/Darkfoto.$s.Tests.exe" --no-ansi 2>&1 | grep -aE '^\s+(total|failed|skipped):|^failed '; done >> "$T/t19-darkfoto.txt" 2>&1`
then `dotnet build-server shutdown` in `DF`.
Expected: every block's `total:` and `failed:` equal `L/baseline.md`'s (rerun a known flake alone as Task 1 Step 4 says; only a failure that repeats alone and is not in the baseline is a finding).

- [ ] **Step 5: Note the closed register item**

In `docs/superpowers/registers/2026-10-09-cross-platform.md`, row 33's Item lists "EngineRuntime.DisposeAsync disposes _wicFactory without taking _wicGate". With the Edit tool, append this to the end of row 33's Note cell (the last cell of the row, which currently holds `-`; replace the `-`), changing nothing else in the row:

`2026-10-10 plan 4b removed EngineRuntime's own WicFactory and renamed the gate, which closes the DisposeAsync item; the other edges stand`

Then commit that one file:

```bash
git add docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(plans): note the closed WicFactory item"
```

- [ ] **Step 6: Report**

Write `L/acceptance.md` with the two guard outputs, the per-shard totals beside the baseline's, the two benchmark rows and the three PNG timing lines beside the baseline's, and the darkfoto blocks beside the baseline's. End it with this section, verbatim, and repeat it in your report:

```markdown
## Still open: Linux and macOS

Nothing in this plan has run off Windows. Spec §4.4 (the Unix error values, confirmed on the CI runners) and §10
item 3 (a CI test on Linux saves a .dfp with a PNG preview, recovers it and round-trips it) stay open, with
register row 37, until the `imaging` job of `portable-tests.yml` is green on ubuntu-latest and macos-latest.
Owner action: push `feat/cross-platform-4b` and read that job. A red job there is a finding to bring back.
```

Then `pwsh -NoProfile -File tools/orphans.ps1`: no process you started.
