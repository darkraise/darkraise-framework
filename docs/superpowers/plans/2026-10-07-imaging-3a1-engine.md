# Imaging Phase 3a-1 — The Engine Seams for a Second Host Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give `Darkraise.Imaging` the seams a second host needs to open its own file formats, read a document's flattened pixels, save a flattened copy beside the `.dfp` with a fingerprint, and run without recovery, and give the editor's ports the three members that reach them, with nothing a darkfoto user can see changed.

**Architecture:** Spec §3.1, §3.2 and D-MA13 (Part A of the modder-adoption design), the first of two plans. Task 1 takes the §5.1 baseline and Task 2 pins every export format's bytes before anything changes. Tasks 3 to 6 add plug-in identity and probing to `CodecRegistry` and prove the three `FileFormat` switches never see `Plugin`. Task 7 adds `ExportService.FlattenToRgba8` from the helpers `Encode` already uses, so `Encode` is untouched. Tasks 8 to 11 thread a flattened copy and its fingerprint through the save job, the manifest and the reader. Tasks 12 to 14 add the editor's port members and their fakes. Task 15 makes recovery switchable, Task 16 documents the API, and Task 17 is the phase checkpoint against Task 1's baseline.

**Tech Stack:** C# 13 / .NET 10, Darkraise.Imaging (WIC, Direct2D-free), Darkraise.Imaging.Editor over Darkraise.Win32UI, xUnit v3 1.0.0 under Microsoft Testing Platform 1.9.1 (`Assert.SkipWhen` for the machine-pinned export goldens), NativeAOT (`IsAotCompatible`), csharpier 1.2.6 at width 130, PowerShell 7, Git Bash.

**Spec:** `docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md` — read §1, §2, §3.1, §3.2, §5, §7, §8 and §13 before any task; §3.3 to §3.5 are the next plan's.

**Execution:** inline — `claude --model sonnet --effort high` — two tasks are heavy (Task 5 totals 5; Task 10 totals 5 with risk 3) and are delegated; the other fifteen are self-implemented, the highest of them totalling 4.

**Program:** docs/superpowers/specs/2026-10-07-imaging-modder-adoption-design.md — sub-project 1 of 2 — next: 3a-2, the editor (several workspaces per session, ShowDevelop, EditorMenus)

**Plan review:** 2026-10-07 — dr-superpowers:judge-opus — executability 13 / coherence 18 / coverage 18 / assumptions 15 (round 1; both Important and every Minor finding applied)

## Global Constraints

- **Repository and branch.** Framework: `C:/Repositories/Personal/darkraise-framework` (`FW` below), a new branch `feat/imaging-3a1` cut from `master` (`1867b3ab` or later), in place, never a worktree: darkfoto (`C:/Repositories/Personal/darkfoto`, `DF` below, branch `main` at `db72bad4`) builds against the framework's working tree through `DarkraisePath`. Every command names the repository it runs in. New files under `FW/docs/superpowers/` are git-ignored and need `git add -f`.
- **Local commits only; the owner pushes and merges.** One conventional commit per task (subject ≤ 50 characters, imperative, no period). Nothing is pushed or merged.
- **The Part A rule (spec, Part A preamble):** no change under `src/Darkraise` or `src/Darkraise.Win32UI`. A task that needs one stops and asks. Task 17 proves it with `git diff --stat master -- src/Darkraise src/Darkraise.Win32UI` printing nothing.
- **darkfoto needs no commit in this plan** (Assumptions): its `WebPCodecPlugin` compiles against the new default interface members unchanged, it constructs neither `ProbeResult` nor `CodecDescriptor`, it implements none of the three editor ports this plan extends, and its `SaveAsync(path, null, ct)` calls still bind to the unchanged member. It must still build after every task that changes a public type (Tasks 3, 12, 13, 14), and its suites, gates and GuiVerify must be green at the checkpoint. If a darkfoto commit ever becomes necessary, commit with explicit paths (`git commit -m "…" -- <paths>`): its index holds staged deletions under `.claude/agents/` that are never to be committed; confirm with `git -C C:/Repositories/Personal/darkfoto show --stat HEAD | grep -c '\.claude/'` printing `0`.
- **Behaviour in darkfoto is unchanged** (spec §4): nothing opens, saves or exports differently; every export stays byte-identical (Task 2's pin holds at every later task).
- **Warnings.** Every touched project sets `TreatWarningsAsErrors` and `AnalysisLevel latest-recommended`: zero new warnings. `Darkraise.Imaging` and `Darkraise.Imaging.Editor` keep `IsAotCompatible`; no reflection-based serialization, no dynamic code. The framework's `Darkraise`, `Darkraise.Win32UI` and `Darkraise.WpfEx` print pre-existing warnings: ignore warning lines under those three source trees only.
- **Formatting:** `csharpier format <paths>` (the standalone CLI, never `dotnet csharpier`, which has no tool manifest and silently does nothing), width 130 from `.csharpierrc`. Run it on every file a task touches before the task's commit; `csharpier check src/Darkraise.Imaging src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests` must report no unformatted file at the checkpoint.
- **Tests never create a real window handle** (CLAUDE.md). The editor tests here use `EditorTestHost` (test doubles, an unrealized `Window`) and the engine; no new HWND.
- **Commands** (Release; one suite at a time; explicit timeouts; never a watch mode; kill only processes you started, with `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`):
  - Framework builds: `dotnet build <project> -c Release -v q -nologo` from `FW` (timeout 1200 s). Imaging tests project: `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`; editor tests project: `tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj` (building it builds the editor, the testing library and the engine).
  - Imaging suite executable: `FW/tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe`; editor suite executable: `FW/tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe`. One class: `--filter-class <Namespace.Class>`; one namespace: `--filter-namespace <Namespace>` (exact). **Mixing filter kinds in one call ANDs them and can run zero tests with a green summary**: one kind per call, and read the `total:` line. Read results with `| grep -aE '^\s+(total|failed|skipped):|^failed '`.
  - Whole suites: `timeout 3900 bash tools/test.sh --timeout 3600` (framework `Darkraise.Tests`), `timeout 7200 bash tools/test-imaging.sh` (imaging, one namespace shard per process), `timeout 1800 bash tools/test-imaging.sh --project editor` (editor), each as a background task with the Monitor tool, never a sleep loop. Both scripts shut the build server down themselves.
  - darkfoto build: `dotnet build darkfoto.sln -c Release -v q -nologo` from `DF` (timeout 1500 s). App suite: `bash T/app-sequence.sh` (below), never one process. Native suite: `DF/tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe`; Verification suite: `DF/tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe`; GuiVerify: `DF/tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe` (opens a real window; needs the desktop and nothing else running; timeout 1800 s); gates: `pwsh build/verify-format.ps1`, `verify-register.ps1`, `verify-licenses.ps1`, `verify-startup-path.ps1`, `verify-aot.ps1` (timeout 1800 s) from `DF`.
  - After any `dotnet build` or test run: `dotnet build-server shutdown` in the repository you built, then confirm no `testhost`, `Darkraise.Imaging*.Tests`, `Darkfoto.*` or `dfverify` process you started is still running.
- **Scratch files** the plan supplies are saved under `C:/Users/Darkraise/AppData/Local/Temp/imaging-3a1/` (`T` below) and never committed. **`T/app-sequence.sh`** (saved by Task 1):

  ```bash
  #!/usr/bin/env bash
  # The App suite one namespace per process, free memory checked first (register row 15).
  cd C:/Repositories/Personal/darkfoto
  EXE=tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe
  for ns in Darkfoto.App.Tests Darkfoto.App.Tests.{Develop,Diagnostics,Dialogs,Input,Ports,Preferences,Services,Shell,Spikes,Startup,Tools,Verification,Desktop}; do
    free=$(pwsh -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB,2)")
    if awk "BEGIN{exit !($free < 1.5)}"; then echo "STOP: only $free GB free before $ns"; exit 1; fi
    echo "== $ns (free $free GB)"
    timeout 1800 "$EXE" --filter-namespace "$ns" 2>&1 | grep -aE '^\s+(total|failed):|^failed '
  done
  ```

  A green run prints `failed: 0` for every namespace. Two known exceptions, neither caused by this plan: `Darkfoto.App.Tests.Desktop` fails inside the sequence when Windows refuses the test the foreground (`SetForegroundWindow was refused`, register row 41): rerun it alone with `--filter-namespace Darkfoto.App.Tests.Desktop` and count the solo result; and `BenchmarkHarnessDevelopRawProfileScrubRowTests.DevelopRawProfileScrub_DrivesARealDevelopScrub_AndTimesEveryFrame` compares two timings and can fail under load (register row 40): rerun it alone with `--filter-class`. Only a failure that repeats alone is a finding.
- **Known imaging-suite failures:** `TextRenderTests.RenderPointText_IsDeterministic_AndMatchesBundledFontGolden` and `TextRenderTests.RenderPointText_16Bit_IsDeterministic_AndMatchesGolden` carry `[SystemFontDependent]` and failed on the 2b checkpoint; they count as green only if Task 1's baseline shows the same two.
- **Comments:** none unless the WHY is non-obvious; never reference a task or this plan in a comment. Decision ids (`D-MA10`) and spec sections may appear. Doc comments on new public members are expected (the repository documents its ports).
- **Register:** rows 3 and 31 are completed by plan 3a-2, not this one; this plan sets no register row and carries no `Items` lines.

## Contracts

- **`FileFormat.Plugin`** (Task 3): the last member of `Darkraise.Imaging.Formats.FileFormat`, appended after `JpegXl`.
- **`IImageCodecPlugin` default members** (Task 3): `string FormatId => Format.ToString().ToLowerInvariant();` and `bool Probe(ReadOnlySpan<byte> header, string extension) => false;`. `header` is at most the 16 leading bytes (fewer for a shorter file); `extension` is `Path.GetExtension(path).ToLowerInvariant()` (with the dot; `""` when the path has none).
- **`ProbeResult`** (Task 3): `public sealed record ProbeResult(FileFormat Format, CodecSource Source, bool NeedsDevelop, string? PluginId = null);` — `PluginId` is the matching plug-in's `FormatId` when `Format` is `Plugin`, otherwise null.
- **`CodecDescriptor`** (Task 3): `public sealed record CodecDescriptor(FileFormat Format, ImmutableArray<string> Extensions, bool CanDecode, bool CanEncode, CodecSource Source, string? PluginId = null);` — `PluginId` is the plug-in's `FormatId` on a `Plugin` row, otherwise null.
- **`CodecRegistry.PluginFor`** (Task 4): `internal IImageCodecPlugin? PluginFor(FileFormat format, string? pluginId = null)` — for `Plugin`, the plug-in whose `FormatId` equals `pluginId` (ordinal); for any other format, the plug-in with that `Format`, as today.
- **Validation** (Task 4): `CodecRegistry.Validate` (and so `EngineRuntime.Create`) throws `ArgumentException` for a plug-in claiming a built-in format; two plug-ins with one `Format` unless it is `Plugin`; two plug-ins with one `FormatId` (ordinal); a `Plugin` plug-in whose `FormatId` is null, empty or white space, or equals any `FileFormat` member name ignoring case.
- **Probe order** (Task 5): the signature table, then the RIFF/WEBP check, then each plug-in whose `Format` is `Plugin` in registration order until one `Probe` returns true (`ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, false, plugin.FormatId)`), then `UnsupportedFormatException`. The open path looks the decoder up with `PluginFor(probe.Format, probe.PluginId)`.
- **`FlattenedImage`** (Task 7): `public sealed record FlattenedImage(SizeI Size, byte[] Rgba);` in `src/Darkraise.Imaging/Formats/Export/FlattenedImage.cs`, namespace `Darkraise.Imaging.Formats.Export`. `Rgba` is `Size.Width * Size.Height * 4` bytes, rows top to bottom, no padding, straight alpha, 8 bits per channel, R G B A, in sRGB.
- **`ExportService.FlattenToRgba8`** (Task 7): `public FlattenedImage FlattenToRgba8(DocumentRevision revision, CancellationToken ct)` — the caller pins `revision`; `Encode` is unchanged.
- **`DfpManifest.SourceFingerprint`** (Task 8): `public string? SourceFingerprint { get; init; }`, serialized as `sourceFingerprint` (the context's camelCase policy) and omitted when null.
- **`DfpWriter.Write` overload** (Task 8): `public SaveResult Write(Stream output, DocumentRevision revision, DfpSaveOptions options, DfpUnknownNodeSidecar? unknownNodes, string? sourceFingerprint, IProgress<OperationProgress>? progress, CancellationToken ct)`; the existing six-parameter `Write` delegates to it with `sourceFingerprint: null`.
- **`SaveRefusedException`** (Task 9): `public sealed class SaveRefusedException(string reason) : ImagingException(reason);` in `src/Darkraise.Imaging/SaveRefusedException.cs`, namespace `Darkraise.Imaging`.
- **`DfpSaveOptions.WriteFlattened`** (Task 9): `public Func<FlattenedImage, CancellationToken, string?>? WriteFlattened { get; init; }` on the existing `public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)` (`Formats/Dfp/DfpWriter.cs`).
- **The save order** (Task 10, `DocumentManager.SaveAsync`): pin the revision; when `WriteFlattened` is set, `FlattenToRgba8(pinned, ct)` and call the callback on the Background-lane worker; write the `.dfp` of the same pinned revision with `sourceFingerprint` set to the callback's result; `History.MarkSaved(pinned)`; `Recovery.NotifySaved`. Any throw from the callback or the write propagates through the returned task (an `OperationCanceledException` as a cancelled task) and leaves the save point and the dirty flag unchanged.
- **`Document.SourceFingerprint`** (Task 11): `public string? SourceFingerprint { get; }` on `Document` (`Documents/Document.Formats.cs`), set by the `Document` constructor's new trailing parameter `string? sourceFingerprint = null`, passed by `DocumentManager.AdoptAsync(DocumentRevision revision, DfpUnknownNodeSidecar? unknownNodes, string? sourceFingerprint = null)` from `DfpReader.ReadAsync` (`manifest.SourceFingerprint`). Null for every other open path.
- **`IExportPort.FlattenToRgba8Async`** (Task 12): `Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default);` — `ExportServiceAdapter` runs it on the thread pool over `Document.PinForComposite()`; `FakeExportPort` gains `FlattenedImage Flattened { get; set; }` (default a 4×4 zero image), `int FlattenCalls { get; }` and `Exception? FlattenFailure { get; set; }`.
- **`IDocumentSavePort.SaveAsync` overload** (Task 13): `Task<SaveOutcome> SaveAsync(string path, DfpSaveOptions options, IProgress<OperationProgress>? progress, CancellationToken ct);` — no optional parameters, so `SaveAsync(path, null, ct)` still binds to the existing member. `DocumentSavePort` maps `SaveRefusedException` to `SaveOutcome.Refused(ex.Message)` beside `IOException`, `UnauthorizedAccessException` and `FileFormatException`; `OperationCanceledException` stays `SaveOutcome.Cancelled()`. `FakeSavePort` gains `List<DfpSaveOptions?> Options { get; }`, one entry per call (null for the plain member).
- **`IDocumentSurface.SourceFingerprint`** (Task 14): `string? SourceFingerprint { get; }` — `DocumentSurface` returns `Document.SourceFingerprint`; `FakeDocumentSurface` gets `public string? SourceFingerprint { get; set; }`; **`EditorDocument.SourceFingerprint`**: `public string? SourceFingerprint => Surface.SourceFingerprint;`.
- **`RecoveryOptions.Enabled`** (Task 15): `public bool Enabled { get; init; } = true;`. False: `RecoveryManager` creates no session directory and no `session.lock`, starts no `AutosaveScheduler`, `SnapshotNowAsync`/`TickAsync`/`NotifySaved` are no-ops, `HeadGeneration` is `-1`, `ScanAsync` returns an empty list, `RecoverAsync`/`DiscardAsync` throw `InvalidOperationException("Recovery is disabled on this engine.")`. Test seam: `internal bool HasAutosaveSchedulerForTests`.
- **Test helpers** (Task 5): `tests/Darkraise.Imaging.Tests/Formats/FixturePluginFormat.cs` holds `FixturePluginFormat.Encode(ReadOnlySpan<byte> magic, byte[] bgra, SizeI size)` and `FixturePluginCodec(string formatId, byte[] magic, params string[] extensions)` (`ProbeCalls`, `DecodeCalls`, `LastExtension`).
- **The export goldens** (Task 2): `tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json`, copied to the test output, read by `ExportGoldenTests.EveryExportFormat_WritesTheRecordedBytes`; recorded with the environment variable `DARKRAISE_IMAGING_EXPORT_GOLDENS=record`.
- **The checkpoint note** (Task 17): `FW/docs/superpowers/notes/2026-10-07-imaging-3a1-checkpoint.md`; the baseline record (Task 1): `T/baseline.md`.

## Assumptions (evidence)

- **The editor has no Open or Place file dialog of its own; the spec's §3.1 last bullet does not apply to this repository.** `rg "Codecs\.All|CodecDescriptor|OpenFileDialog|PickOpen" src/Darkraise.Imaging.Editor` finds nothing (2026-10-07); `EditorHost` exposes only `PickExportPath` (`src/Darkraise.Imaging.Editor/EditorHost.cs:27`). The Open picker is darkfoto's, and its filter is a hardcoded constant, not the catalogue (`DF/src/Darkfoto.App/Shell/DarkfotoApplication.cs:29-35`, `OpenFilter`); only darkfoto's file associations and drop predicate read `Codecs.All` (`Startup/FileAssociations.cs:87-105`, `Shell/DropController.cs:352-358`, both `Extensions` and `CanDecode` only). This plan changes no dialog; **3a-2 and Part B decide** whether the modder lists plug-in extensions itself (it owns its own open flow).
- **Nothing in the editor assumes `FilePath` names the file the surface was read from** (spec §3.2): the only read is `ImageEditorSession.cs:206`, the Export As default file name (`Path.GetFileNameWithoutExtension(workspace.FilePath ?? workspace.DisplayTitle)`); `EditorDocument.FilePath` (`Canvas/EditorDocument.cs:65-69`) is a plain settable string. darkfoto's reads (`SaveCoordinator.cs:113,115,195,258`, `DarkfotoApplication.cs:121`) are the host's.
- **The three `FileFormat` switches** are `DocumentManager.Open.cs:501-506` (`ExtractMetadata`, JPEG/TIFF else `Guid.Empty`) and `:533` (`ExtractBlocks`, JPEG/TIFF/PNG), both reached only from the WIC arm of `DecodeToSurfaceAsync` (`:248-255`) after the plug-in arm has returned (`:230-240`); and the editor's `ExportAsViewModel.CreatePane` (`Dialogs/ExportAsViewModel.cs:286-310`), fed only from `ExportFormats.All` (`Dialogs/ExportOptionsViewModels.cs:108-117`, a fixed list of JPEG, PNG, TIFF, WebP). Nothing enumerates `FileFormat` in either repository (`rg "GetValues.*FileFormat"` empty in both).
- **darkfoto implements none of the three editor ports** and constructs neither record: `rg ": IExportPort|: IDocumentSavePort|: IDocumentSurface|new ProbeResult\(|new CodecDescriptor\(" DF/src DF/tests` finds no implementer and no construction (2026-10-07); darkfoto's tests use the framework's `FakeDocumentSurface`, `FakeSavePort` and `FakeExportPort`, which this plan updates. `WebPCodecPlugin` (`DF/src/Darkfoto.Engine.Native/WebPCodecPlugin.cs`) implements only the four existing members. darkfoto's three `Save.SaveAsync(path, null, ct)` calls (`AdjustmentRoundTripTests.cs:68`, `DevelopSessionTests.cs:887,1184`) and `SaveAsync(path, scope?.Progress, ct)` (`SaveCoordinator.cs:181`) bind to the three-parameter member because the new overload has no optional parameters.
- **Coupling scores for the port tasks (12 to 14) are 2, not 3:** each changes an interface whose every implementer (the engine adapter and the fake) lives in this repository and is updated inside the same task, and consumers only gain a member.
- **`DfpSaveOptions` already exists and the engine save already takes it** (`Formats/Dfp/DfpWriter.cs:12`; `DocumentManager.Save.cs:14-20`), so spec §13's correction holds: this plan extends that record.
- **The save job is one synchronous `EngineJob.FromAction` on the Background lane** (`Save.cs:26-30`), pins the revision (`:31`), opens its own `WicFactory` (`:41`) and marks the save point with `History.MarkSaved(pinned)` (`:60`, revision-keyed, `History/HistoryLog.cs:341`). Worker threads are named `<application>-worker-<n>` (`ApplicationPaths.WorkerThreadName`, `WorkerPool.cs:17-27`), which Task 10's test asserts on. Commands run on the Refine lane (`Document.cs:517-519`), so with `WorkerThreads = 4` an edit can land while the save's callback blocks (the shape `AtomicSaveTests.SaveAsync_EditCommittedDuringWrite_LeavesDocumentDirty` already uses).
- **`Document.PinForComposite()` is public and returns a disposable `CompositePin`** whose `Dispose` releases the revision (`Documents/CompositePin.cs:8-20`); `Document.Revisions` is internal (`Document.cs:129`), so the editor adapter pins through `PinForComposite`.
- **`ExportService.Encode` composites straight BGRA at the revision's depth, converts colour with `PixelLayout.Bgra8Straight`/`Bgra16Straight` only when asked, and reduces depth per encoder** (`Formats/Export/ExportService.cs:107-149`, `151-160`, `232-264`); `FlattenComposite` reads the whole canvas through a private `Compositor` (`:297-323`). `FlattenToRgba8` composes `FlattenComposite`, `ConvertToSRgb` and `ConvertDepth` and adds only the channel swap.
- **`ColorProfile.AdobeRgbCompatible` is a built-in profile a fresh `ColorEngine` can transform from** (`ExportServiceTests.ExportAsync_ConvertsNonSRgbProfile_WithoutThrowing`), `ColorEngine.GetTransform` is public (`Color/ColorEngine.cs:38`) and `ColorTransform.Transform(ReadOnlySpan<byte>, Span<byte>, int)` is public (`Color/ColorTransform.cs:36`); `DepthMath.Reduce16To8` is public (`Color/DepthMath.cs:9`).
- **The `.dfp` manifest serializes through `DfpJsonContext`** with `PropertyNamingPolicy = CamelCase` and `DefaultIgnoreCondition = WhenWritingNull` (`Formats/Dfp/DfpJsonContext.cs:18-25`), so a new `string?` property on `DfpManifest` is written as `sourceFingerprint` and omitted when null without touching the context. `ToManifest` rebuilds the manifest from the revision every save (`DfpDocumentSerializer.cs:44-122`), which is what drops a fingerprint on a plain re-save (D-MA6).
- **`DfpWriter.Write` has fourteen positional call sites in the imaging tests and one in `Save.cs`**, most written `unknownNodes: null, progress: null, ct` (`DfpWriterTests.cs:36,61,…`), so the fingerprint arrives through a new overload (Contracts) rather than a parameter inserted before `progress`, which would break those calls (CS1738).
- **`DfpReader.ReadAsync` adopts through `runtime.Documents.AdoptAsync(revision, sidecar)`** (`Formats/Dfp/DfpReader.cs:103`); the `Document` constructor already takes the sidecar the same way (`Document.cs:96-109`), and `Document.UnknownNodes` lives in `Documents/Document.Formats.cs:14`, where `SourceFingerprint` joins it.
- **`RecoveryManager`'s constructor creates the session directory, takes `session.lock` and starts the `AutosaveScheduler` eagerly** (`Recovery/RecoveryManager.cs:122-134`); `EngineRuntime` builds it before `StorageHygiene` and reads only `RecoveryRoot` from it (`EngineRuntime.cs:74-76`), so disabling it changes nothing in hygiene. `HeadGeneration` is `-1` with no store (`:161`). Test engines redirect the default root through `DARKRAISE_IMAGING_RECOVERY_ROOT` (`tests/Darkraise.Imaging.Tests/TestRecoveryRootInitializer.cs`; the editor suite has the same file).
- **Test conventions copied:** engines are built with `EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off, Codecs = [...] })` (`WebPOpenTests.cs:16-24`); `FixtureCodecPlugin`/`FixtureWebP` are the WebP stand-in (`Formats/FixtureWebP.cs`); documents are edited with a file-local `FillTileCommand` (`AtomicSaveTests.cs:15-29`); fault injection is `VerificationHooks.ResetForTests` with `save.temp-write@<SessionId>=112:1` under `[Collection("VerificationHooks")]` (`AtomicSaveTests.cs:106-136`); `TestDocs.Common`/`TestDocs.Paint` build revisions by hand (`DocumentSerializerTests.cs`); the editor suite opens `fixtures/source.png` through `EditorTestHost.OpenAsync` (`MinimalHostTests.cs:15`, `EditorTestHost.cs:91-99`) and dirties a document through `ILayerEditPort.ExecuteAsync` (`Ports/LayerPorts.cs:96`) with the public `RenameLayerCommand` (`Documents/Commands/StructuralCommands.cs:265`).
- **xUnit v3 1.0.0 has `Assert.SkipWhen(bool, string)`** (`~/.nuget/packages/xunit.v3.assert/1.0.0/lib/net6.0/xunit.v3.assert.xml:1832`), so the export goldens skip honestly on another Windows build instead of failing; the repository has never used it before (`rg Assert.Skip tests` finds only an xunit-2 comment).
- **The export goldens are machine-pinned by design:** WIC's PNG, JPEG and TIFF encoders ship with Windows, so `ExportGoldens.json` records `Environment.OSVersion.Version` and the test skips on any other build. A Windows update that changes an encoder without changing the build number would read as a regression; Task 17 re-records in that case only after proving `git diff master -- src/Darkraise.Imaging/Formats/Export` is empty.
- **Hygiene with recovery off:** `StorageHygiene` still sweeps the recovery root and the scratch directory for the engine's application name; a session with recovery off holds no lock, so its scratch file reads as orphaned to a sweep after the ten-minute grace, and only its own open `FileShare.None` handle (`StorageHygiene.cs:175-178`) stops the delete. That handle holds for the engine's whole life, as the comment there records, so no behaviour changes; recorded so 3a-2 or Part B can revisit it if a host ever closes the scratch file early.
- **Baseline numbers expected at Task 1** (the 2b checkpoint note, `docs/superpowers/notes/2026-10-07-imaging-2b-checkpoint.md`, on the same source): `Darkraise.Tests` 13,454 passed, 1 skipped; imaging 2,738 tests in 27 shards with the two font-golden failures; editor 1,890 in 11 shards; darkfoto App 1,110 listed, Native 29/0 failed/1 skipped, Verification 53/0, GuiVerify 57/57. Commits since `3dfe2248` touch only `docs/` (`git log --oneline 3dfe2248..master -- src tests tools` is empty, 2026-10-07), which is why Task 1 reuses the GuiVerify baseline unless that check prints something.
- **plan-lint warns that a register covers this spec but no task carries an `Items` line:** rows 3 and 31 are completed by plan 3a-2 (Global Constraints), row 45 is already deferred, and no row is discharged outright here, so the warning stands by design.
- **No external executor is offered:** `scripts/executors list` names only `codex`, whose gate printed `usable=false reason=plugin-not-enabled review=false lane=false` (2026-10-07).
- **Timing is not re-measured in this plan:** spec §5.1's tab-switch and develop-scrub allowance concerns the workspace changes of 3a-2; 3a-1 changes no editor behaviour and adds no work to darkfoto's open path (its WebP plug-in is a named format, never probed).
- **unverified — Task 12 verifies it:** that `fixtures/source.png` exports and flattens to identical pixels (the agreement test); a mismatch there is a finding about `Encode` and `FlattenToRgba8` sharing their helpers, not something to tune.
- **unverified — Task 17 verifies it:** that `verify-aot.ps1` publishes darkfoto with the new default interface members and `FlattenedImage` warning-free.
- **`ReadOnlyDestinationException`'s message contains "read-only"**, which Task 13's read-only test matches: `src/Darkraise.Imaging/FileFormatException.cs:21-22` (read 2026-10-07).
- **unverified — Task 2 verifies it:** WIC's PNG, JPEG and TIFF encoders write identical bytes from run to run on one Windows build; Task 2 Step 3's check run (record, rebuild, check) proves it before any golden is relied on.
- **Recovery off reports misuse:** with `RecoveryOptions.Enabled = false`, `ScanAsync` returns an empty list and `RecoverAsync`/`DiscardAsync` throw `InvalidOperationException("Recovery is disabled on this engine.")`; nothing can be recovered, so a call that reaches them is a host bug (decided while planning, 2026-10-07, extending spec D-MA13's "no store, no snapshot, no timer").
- **`CodecDescriptor.PluginId` is set only on `Plugin` rows**, null on a WebP plug-in's row, mirroring `ProbeResult.PluginId` (spec §3.1).
- **Task 12's cancellation fact pins only cancellation** and would pass against a stub; the agreement fact beside it carries the behaviour, so it stays as written (plan review round 1, Minor).
- **Plan review round 1 scored executability 13 (borderline):** both Important findings (Task 2's golden-file item breaking the first build, Task 11's nonexistent `WicTestImages`) and the Minor count and wording findings were fixed in the plan; no score was 8 or below and none was Critical, so no second round ran.

## Task index

1. Branch and baseline
2. Pin every export format's bytes
3. Add FileFormat.Plugin and the plug-in identity members
4. Validate plug-in ids and list Plugin rows apart
5. Probe plug-in formats after every built-in signature misses
6. Prove the FileFormat switches never see Plugin
7. Add ExportService.FlattenToRgba8
8. Carry sourceFingerprint through the manifest and the writer
9. Add SaveRefusedException and DfpSaveOptions.WriteFlattened
10. Write the flattened copy inside the save job
11. Read the fingerprint back on open
12. Add IExportPort.FlattenToRgba8Async
13. Add the IDocumentSavePort overload with options
14. Expose SourceFingerprint on the surface and the editor document
15. Make recovery switchable with RecoveryOptions.Enabled
16. Document the 3a-1 API
17. Phase 3a-1 checkpoint

---

### Task 1: Branch and baseline

**Files:**
- Create: `T/app-sequence.sh`, `T/baseline.md`

**Interfaces:**
- Consumes: nothing.
- Produces: the §5.1 baseline Task 17 compares against (`T/baseline.md`, Contracts).

**Implementer:** dr-superpowers:impl-haiku
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

- [ ] **Step 1: Cut the branch and save the sequence script**

```bash
cd C:/Repositories/Personal/darkraise-framework
git status --short -- src tests tools
git switch -c feat/imaging-3a1 master
git log --oneline -1
mkdir -p C:/Users/Darkraise/AppData/Local/Temp/imaging-3a1
git -C C:/Repositories/Personal/darkfoto status --short | grep -v '^D  .claude/' | head -3
```

Expected: the first status prints nothing; the log shows `1867b3ab` or later; the darkfoto status prints nothing besides the staged `.claude/agents/` deletions it filters out. Save `T/app-sequence.sh` with the text in Global Constraints.

- [ ] **Step 2: Framework baseline**

Each as a background task, one at a time, watched with the Monitor tool:

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 3900 bash tools/test.sh --timeout 3600 2>&1 | tail -5
timeout 7200 bash tools/test-imaging.sh 2>&1 | tail -32
timeout 1800 bash tools/test-imaging.sh --project editor 2>&1 | tail -14
```

Expected: `tools/test.sh` reports 13,454 passed, 1 skipped, 0 failed (or more passed, never a failure); the imaging run prints 27 shard lines and `--- summary: 2738 tests in 27 shards` with at most the two `TextRenderTests` font-golden failures named in Global Constraints; the editor run prints 11 shard lines, every one `failed 0`, and `--- summary: 1890 tests in 11 shards`, `exit 0`. Any other failure is a finding about `master`, not this plan: stop and report it.

- [ ] **Step 3: darkfoto baseline**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-3a1/app-sequence.sh
timeout 900 tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe | grep -aE '^\s+(total|failed|skipped):'
timeout 900 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe | grep -aE '^\s+(total|failed):'
git -C C:/Repositories/Personal/darkraise-framework log --oneline 3dfe2248..HEAD -- src tests tools
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `1110`; the sequence green as Global Constraints defines it; Native `total: 29`, `failed: 0`, `skipped: 1`; Verification `total: 53`, `failed: 0`; the `git log` prints nothing (then the 2b checkpoint's GuiVerify `57/57 passed` is the baseline). If the `git log` prints a commit or an error, run `timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe | tail -3` now with nothing else running and record its result as the baseline.

- [ ] **Step 4: Record the baseline**

Write `T/baseline.md` with: the framework head, the three framework suite summaries of Step 2 (counts and the names of any failing tests), and the darkfoto counts of Step 3 (list count, each namespace's `total`/`failed`, Native, Verification, and the GuiVerify figure used). Nothing is committed: the branch exists and the working tree is clean (`git status --short -- src tests tools` prints nothing).

---

### Task 2: Pin every export format's bytes

**Files:**
- Create: `tests/Darkraise.Imaging.Tests/Formats/ExportGoldenTests.cs`, `tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json` (recorded by Step 3)
- Modify: `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`

**Interfaces:**
- Consumes: nothing (the export pipeline as it is on `master`).
- Produces: the export goldens (Contracts), re-run by Tasks 7 and 17.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

Spec §3.2 promises every export stays byte-identical because `Encode` is not changed. This task records what every format writes today, before any code changes, so Task 7 and the checkpoint can prove it.

- [ ] **Step 1: Write the golden test**

`tests/Darkraise.Imaging.Tests/Formats/ExportGoldenTests.cs`:

```csharp
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Pins the bytes every export format writes for three fixed documents, so a change meant to leave Encode
// alone (modder-adoption spec §3.2) is caught by a hash rather than by eye. WIC's encoders ship with
// Windows, so the hashes are recorded per Windows build: on another build the fact skips rather than
// fails, and DARKRAISE_IMAGING_EXPORT_GOLDENS=record rewrites Formats/ExportGoldens.json in the source tree.
public sealed class ExportGoldenTests
{
    private const string RecordVariable = "DARKRAISE_IMAGING_EXPORT_GOLDENS";
    private const string FileName = "ExportGoldens.json";

    private enum GoldenDoc
    {
        Rgb8,
        Rgb16,
        AdobeRgb8,
    }

    private static readonly PngOptions Png8Alpha = new(PixelDepthOption.Bpc8, Alpha: true);

    private static ExportSettings Settings(
        FileFormat format,
        FormatOptions options,
        ResizeOnExport? resize = null,
        MetadataPolicy metadata = MetadataPolicy.StripAll,
        ExportColorMode color = ExportColorMode.KeepWorkingProfile
    ) => new(format, options, resize, metadata, color);

    private static readonly (string Name, GoldenDoc Doc, ExportSettings Settings)[] Cases =
    [
        ("png8-alpha", GoldenDoc.Rgb8, Settings(FileFormat.Png, Png8Alpha)),
        ("png8-opaque", GoldenDoc.Rgb8, Settings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc8, Alpha: false))),
        ("png16-from8", GoldenDoc.Rgb8, Settings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc16, Alpha: true))),
        ("png8-from16", GoldenDoc.Rgb16, Settings(FileFormat.Png, Png8Alpha)),
        ("png16-from16", GoldenDoc.Rgb16, Settings(FileFormat.Png, new PngOptions(PixelDepthOption.Bpc16, Alpha: true))),
        ("jpeg-444", GoldenDoc.Rgb8, Settings(FileFormat.Jpeg, new JpegOptions(90, ChromaSubsampling.Y444))),
        ("jpeg-420-from16", GoldenDoc.Rgb16, Settings(FileFormat.Jpeg, new JpegOptions(75, ChromaSubsampling.Y420))),
        ("tiff8-lzw", GoldenDoc.Rgb8, Settings(FileFormat.Tiff, new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8))),
        ("tiff16-none-from16", GoldenDoc.Rgb16, Settings(FileFormat.Tiff, new TiffOptions(TiffCompression.None, PixelDepthOption.Bpc16))),
        ("tiff8-zip-from16", GoldenDoc.Rgb16, Settings(FileFormat.Tiff, new TiffOptions(TiffCompression.Zip, PixelDepthOption.Bpc8))),
        (
            "png8-lanczos-long-edge-100",
            GoldenDoc.Rgb8,
            Settings(FileFormat.Png, Png8Alpha, new ResizeOnExport(ResizeAxis.LongEdge, 100, ResampleFilter.Lanczos3))
        ),
        (
            "png8-nearest-percent-50",
            GoldenDoc.Rgb8,
            Settings(FileFormat.Png, Png8Alpha, new ResizeOnExport(ResizeAxis.Percent, 50, ResampleFilter.Nearest))
        ),
        (
            "png8-bicubic-width-333-from16",
            GoldenDoc.Rgb16,
            Settings(FileFormat.Png, Png8Alpha, new ResizeOnExport(ResizeAxis.Width, 333, ResampleFilter.Bicubic))
        ),
        ("png8-adobe-converted", GoldenDoc.AdobeRgb8, Settings(FileFormat.Png, Png8Alpha, color: ExportColorMode.ConvertToSRgb)),
        ("png8-adobe-kept", GoldenDoc.AdobeRgb8, Settings(FileFormat.Png, Png8Alpha)),
        (
            "jpeg-adobe-converted-preserve",
            GoldenDoc.AdobeRgb8,
            Settings(
                FileFormat.Jpeg,
                new JpegOptions(85, ChromaSubsampling.Y422),
                metadata: MetadataPolicy.Preserve,
                color: ExportColorMode.ConvertToSRgb
            )
        ),
    ];

    [Fact]
    public async Task EveryExportFormat_WritesTheRecordedBytes()
    {
        var ct = TestContext.Current.CancellationToken;
        var hashes = await HashAllAsync(ct);
        string build = Environment.OSVersion.Version.ToString();

        if (string.Equals(Environment.GetEnvironmentVariable(RecordVariable), "record", StringComparison.OrdinalIgnoreCase))
        {
            string source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Formats", FileName));
            WriteGoldens(source, build, hashes);
            return;
        }

        string recorded = Path.Combine(AppContext.BaseDirectory, "Formats", FileName);
        Assert.True(File.Exists(recorded), $"{FileName} is missing from the test output: run once with {RecordVariable}=record");
        var (recordedBuild, expected) = ReadGoldens(recorded);
        Assert.SkipWhen(
            recordedBuild != build,
            $"the export goldens were recorded on Windows {recordedBuild}; this machine runs {build}"
        );

        var mismatches = new List<string>();
        foreach (var (name, hash) in hashes)
        {
            if (!expected.TryGetValue(name, out var want) || want != hash)
                mismatches.Add($"{name}: recorded {want ?? "nothing"}, got {hash}");
        }
        Assert.Empty(mismatches);
        Assert.Equal(expected.Count, hashes.Count);
    }

    private static async Task<SortedDictionary<string, string>> HashAllAsync(CancellationToken ct)
    {
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var factory = new WicFactory();
        var service = new ExportService(new WicEncoder(factory), new ColorEngine());
        foreach (var (name, doc, settings) in Cases)
        {
            var (_, revision) = Build(doc);
            string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-golden-{Guid.NewGuid():N}.bin");
            try
            {
                await service.ExportAsync(revision, path, settings, null, ct);
                hashes[name] = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, ct))).ToLowerInvariant();
            }
            finally
            {
                File.Delete(path);
                revision.Release();
            }
        }
        return hashes;
    }

    // A 256x256 gradient raster with a half-opaque Multiply layer over it: one tile, every channel distinct,
    // a real blend, and nothing that depends on a font or a file.
    private static (TileStore Store, DocumentRevision Revision) Build(GoldenDoc kind)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(256, 256);
        bool wide = kind == GoldenDoc.Rgb16;
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] pixels = wide ? SyntheticImage.Bgra16(256, 256, seed: 7) : SyntheticImage.Gradient(256, 256);

        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        pixels.CopyTo(writer.GetTileSpan(new TileIndex(0, 0)));
        var painted = writer.Complete(out var delta);

        ulong overlayFill = wide ? 0xFFFF_4000_8000_C000ul : 0xFF4080C0ul;
        var overlay = TileSurface.CreateUniform(size, format, overlayFill, store);
        var bottom = new RasterLayer(TestDocs.Common(1, "Picture"), painted, new PointI(0, 0));
        var top = new RasterLayer(TestDocs.Common(2, "Tint", BlendMode.Multiply, opacity: 0.5f), overlay, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(bottom, top));
        var profile = kind == GoldenDoc.AdobeRgb8 ? ColorProfile.AdobeRgbCompatible.Id : ColorProfileId.SRgb;
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72.0,
            wide ? ColorDepth.Bpc16 : ColorDepth.Bpc8,
            profile,
            root
        );
        delta.ReleaseAfters();
        delta.Dispose();
        return (store, revision);
    }

    private static void WriteGoldens(string path, string build, SortedDictionary<string, string> hashes)
    {
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("windowsBuild", build);
        writer.WriteStartObject("hashes");
        foreach (var (name, hash) in hashes)
            writer.WriteString(name, hash);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static (string Build, Dictionary<string, string> Hashes) ReadGoldens(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in root.GetProperty("hashes").EnumerateObject())
            hashes[property.Name] = property.Value.GetString()!;
        return (root.GetProperty("windowsBuild").GetString()!, hashes);
    }
}
```

- [ ] **Step 2: Copy the goldens file to the test output**

In `tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj`, directly before the closing `</Project>`, add:

```xml
  <ItemGroup>
    <!-- Per-Windows-build export hashes (ExportGoldenTests); re-recorded with DARKRAISE_IMAGING_EXPORT_GOLDENS=record. -->
    <None Include="Formats/ExportGoldens.json" CopyToOutputDirectory="PreserveNewest" Condition="Exists('Formats/ExportGoldens.json')" />
  </ItemGroup>
```

- [ ] **Step 3: Record, then check**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Formats/ExportGoldenTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
DARKRAISE_IMAGING_EXPORT_GOLDENS=record timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.ExportGoldenTests | grep -aE '^\s+(total|failed):'
grep -c '"png' tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo >/dev/null
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.ExportGoldenTests | grep -aE '^\s+(total|failed|skipped):'
dotnet build-server shutdown
```

Expected: the build filter prints nothing; the record run `total: 1`, `failed: 0`, and the JSON now holds `windowsBuild` and 16 hashes (the `grep -c` prints `10`, the png-named rows); the second build copies it; the check run `total: 1`, `failed: 0`, `skipped: 0`.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add tests/Darkraise.Imaging.Tests/Formats/ExportGoldenTests.cs tests/Darkraise.Imaging.Tests/Formats/ExportGoldens.json tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj
git commit -m "test(imaging): pin every export format's bytes"
```

---

### Task 3: Add FileFormat.Plugin and the plug-in identity members

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/FormatTypes.cs:7-22`, `src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs`, `src/Darkraise.Imaging/Formats/CodecRegistry.cs:12-20`
- Test: `tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `FileFormat.Plugin`, the `IImageCodecPlugin` default members, `ProbeResult.PluginId`, `CodecDescriptor.PluginId` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs`, after the fact `AFormatWithNoPlugin_HasNone`, add:

```csharp

    [Fact]
    public void APluginForANamedFormat_DefaultsItsIdToThatFormatsName_AndNeverProbes()
    {
        IImageCodecPlugin plugin = new Plugin(FileFormat.OpenRaster);

        Assert.Equal("openraster", plugin.FormatId);
        Assert.False(plugin.Probe("ORA!"u8, ".ora"));
    }

    [Fact]
    public void AProbeResultAndADescriptor_CarryNoPluginId_UnlessOneIsGiven()
    {
        Assert.Null(new ProbeResult(FileFormat.Png, CodecSource.WicInbox, NeedsDevelop: false).PluginId);
        Assert.Null(new CodecDescriptor(FileFormat.Png, [".png"], true, true, CodecSource.WicInbox).PluginId);
        Assert.Equal("gi", new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, false, "gi").PluginId);
        Assert.Equal("gi", new CodecDescriptor(FileFormat.Plugin, [".gi"], true, false, CodecSource.BuiltIn, "gi").PluginId);
    }
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -5
```

Expected: errors naming `FormatId`, `Probe`, `Plugin` and `PluginId` (the members do not exist yet).

- [ ] **Step 3: Add the enum member, the default members and the record parameters**

In `src/Darkraise.Imaging/Formats/FormatTypes.cs`, replace

```csharp
    JpegXl,
}
```

with

```csharp
    JpegXl,
    // A format the engine knows only through a registered plug-in, told apart by IImageCodecPlugin.FormatId.
    Plugin,
}
```

Replace the whole of `src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs` with:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// A decoder the host registers for a format the engine does not decode itself (D-IM12). Decoding and,
/// for a format of its own, signature probing; encoding stays off this seam (modder-adoption spec D-MA5).
/// One instance serves every open on the runtime, concurrently, so an implementation must be thread-safe.
/// </summary>
public interface IImageCodecPlugin
{
    FileFormat Format { get; }

    /// <summary>
    /// Tells plug-ins apart when <see cref="Format"/> is <see cref="FileFormat.Plugin"/>: a short lower-case
    /// id such as <c>"gi"</c>, never the name of a format the engine knows. A plug-in for a named format
    /// keeps the default, that format's name in lower case.
    /// </summary>
    string FormatId => Format.ToString().ToLowerInvariant();

    ImmutableArray<string> Extensions { get; }

    /// <summary>The registry's CanEncode flag for this format.</summary>
    bool AdvertisesEncode { get; }

    /// <summary>
    /// Whether a file is this plug-in's format: <paramref name="header"/> is its leading bytes (at most
    /// 16, fewer for a shorter file) and <paramref name="extension"/> the path's extension in lower case
    /// with its dot (empty when it has none). Asked only for a plug-in whose <see cref="Format"/> is
    /// <see cref="FileFormat.Plugin"/>, in registration order, and only after every built-in signature
    /// has missed, so a weak signature can lean on the extension.
    /// </summary>
    bool Probe(ReadOnlySpan<byte> header, string extension) => false;

    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read. Any other exception is not
    /// handled as a bad file and fails the open.</summary>
    void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct);
}
```

In `src/Darkraise.Imaging/Formats/CodecRegistry.cs`, replace

```csharp
public sealed record CodecDescriptor(
    FileFormat Format,
    ImmutableArray<string> Extensions,
    bool CanDecode,
    bool CanEncode,
    CodecSource Source
);

public sealed record ProbeResult(FileFormat Format, CodecSource Source, bool NeedsDevelop);
```

with

```csharp
// PluginId is the plug-in's FormatId on a FileFormat.Plugin row and null everywhere else, so two
// plug-in formats list apart (modder-adoption spec §3.1).
public sealed record CodecDescriptor(
    FileFormat Format,
    ImmutableArray<string> Extensions,
    bool CanDecode,
    bool CanEncode,
    CodecSource Source,
    string? PluginId = null
);

// PluginId names the plug-in whose Probe matched when Format is FileFormat.Plugin, and is null otherwise.
public sealed record ProbeResult(FileFormat Format, CodecSource Source, bool NeedsDevelop, string? PluginId = null);
```

- [ ] **Step 4: Build, run the class, build darkfoto**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Formats/FormatTypes.cs src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs src/Darkraise.Imaging/Formats/CodecRegistry.cs tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.CodecPluginRegistryTests | grep -aE '^\s+(total|failed):'
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
dotnet build-server shutdown
cd C:/Repositories/Personal/darkraise-framework && dotnet build-server shutdown
```

Expected: both build filters print nothing (darkfoto's `WebPCodecPlugin` compiles unchanged against the default members); `total: 6`, `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Formats/FormatTypes.cs src/Darkraise.Imaging/Formats/IImageCodecPlugin.cs src/Darkraise.Imaging/Formats/CodecRegistry.cs tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs
git commit -m "feat(imaging): give codec plug-ins an id and a probe"
```

---

### Task 4: Validate plug-in ids and list Plugin rows apart

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/CodecRegistry.cs:61-104`
- Test: `tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs`

**Interfaces:**
- Consumes: `FileFormat.Plugin`, `IImageCodecPlugin.FormatId`, `CodecDescriptor.PluginId` (Task 3).
- Produces: the validation rules and `PluginFor(format, pluginId)` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs`, after the nested `Plugin` class, add a second test plug-in:

```csharp

    private sealed class PluginFormatPlugin(string id) : IImageCodecPlugin
    {
        public FileFormat Format => FileFormat.Plugin;
        public string FormatId => id;
        public ImmutableArray<string> Extensions { get; } = ["." + id];
        public bool AdvertisesEncode => false;

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) => throw new NotSupportedException();
    }
```

and at the end of the class add:

```csharp

    [Fact]
    public void TwoPluginFormatPlugins_WithDifferentIds_AreAccepted_AndListedApart()
    {
        var gi = new PluginFormatPlugin("gi");
        var ktex = new PluginFormatPlugin("ktex");
        var registry = new CodecRegistry([gi, ktex]);

        var rows = registry.All.Where(d => d.Format == FileFormat.Plugin).ToList();
        Assert.Equal(new[] { "gi", "ktex" }, rows.Select(d => d.PluginId));
        Assert.Equal(new[] { ".gi" }, rows[0].Extensions);
        Assert.All(rows, d => Assert.True(d.CanDecode && !d.CanEncode && d.Source == CodecSource.BuiltIn));
        Assert.Equal(registry.All.ToList().FindIndex(d => d.Format == FileFormat.Psd) - 1, registry.All.ToList().IndexOf(rows[1]));
        Assert.All(registry.All.Where(d => d.Format != FileFormat.Plugin), d => Assert.Null(d.PluginId));

        Assert.Same(ktex, registry.PluginFor(FileFormat.Plugin, "ktex"));
        Assert.Same(gi, registry.PluginFor(FileFormat.Plugin, "gi"));
        Assert.Null(registry.PluginFor(FileFormat.Plugin, "nope"));
        Assert.Null(registry.PluginFor(FileFormat.Plugin));
    }

    [Fact]
    public void ANamedFormatPlugin_IsStillFoundByItsFormat_WhateverIdIsAsked()
    {
        var plugin = new Plugin(FileFormat.OpenRaster);
        var registry = new CodecRegistry([plugin]);

        Assert.Same(plugin, registry.PluginFor(FileFormat.OpenRaster));
        Assert.Same(plugin, registry.PluginFor(FileFormat.OpenRaster, "ignored"));
    }

    [Fact]
    public void TwoPluginsCannotShareAFormatId() =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new PluginFormatPlugin("gi"), new PluginFormatPlugin("gi")]));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void APluginFormatPlugin_NeedsAFormatId(string id) =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new PluginFormatPlugin(id)]));

    [Theory]
    [InlineData("png")]
    [InlineData("WebP")]
    [InlineData("cameraraw")]
    [InlineData("plugin")]
    public void APluginFormatPlugin_CannotTakeAKnownFormatsName(string id) =>
        Assert.Throws<ArgumentException>(() => new CodecRegistry([new PluginFormatPlugin(id)]));

    [Fact]
    public void APluginFormatPlugin_AndANamedFormatPlugin_Coexist()
    {
        var registry = new CodecRegistry([new Plugin(FileFormat.OpenRaster), new PluginFormatPlugin("gi")]);

        Assert.NotNull(registry.PluginFor(FileFormat.OpenRaster));
        Assert.NotNull(registry.PluginFor(FileFormat.Plugin, "gi"));
    }
```

- [ ] **Step 2: Run the class to see the new facts fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: an error on `PluginFor(FileFormat.Plugin, "ktex")` (no two-argument overload yet). If it builds instead, run the class and expect `TwoPluginFormatPlugins_WithDifferentIds_AreAccepted_AndListedApart` and the two `Cannot`/`Needs` theories to fail.

- [ ] **Step 3: Implement validation, the catalogue rows and the lookup**

In `src/Darkraise.Imaging/Formats/CodecRegistry.cs`, replace the private `Validate` method (from `private static void Validate(IReadOnlyList<IImageCodecPlugin> plugins, ImmutableArray<CodecDescriptor> builtIn)` through its closing brace) with:

```csharp
    private static void Validate(IReadOnlyList<IImageCodecPlugin> plugins, ImmutableArray<CodecDescriptor> builtIn)
    {
        foreach (var plugin in plugins)
        {
            if (builtIn.Any(d => d.Format == plugin.Format))
                throw new ArgumentException(
                    $"{plugin.Format} is decoded by a built-in codec; a plug-in cannot replace it.",
                    nameof(plugins)
                );
            if (plugin.Format != FileFormat.Plugin && plugins.Count(p => p.Format == plugin.Format) > 1)
                throw new ArgumentException($"Two plug-ins claim {plugin.Format}.", nameof(plugins));

            string id = plugin.FormatId;
            if (plugin.Format == FileFormat.Plugin)
            {
                if (string.IsNullOrWhiteSpace(id))
                    throw new ArgumentException("A plug-in for FileFormat.Plugin must declare a FormatId.", nameof(plugins));
                if (Enum.GetNames<FileFormat>().Any(name => string.Equals(name, id, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"FormatId '{id}' names a format the engine already knows.", nameof(plugins));
            }
            if (plugins.Count(p => string.Equals(p.FormatId, id, StringComparison.Ordinal)) > 1)
                throw new ArgumentException($"Two plug-ins claim the FormatId '{id}'.", nameof(plugins));
        }
    }
```

Replace `PluginFor`:

```csharp
    // A plug-in format is looked up by the id the probe named; a named format by its FileFormat, as before.
    internal IImageCodecPlugin? PluginFor(FileFormat format, string? pluginId = null)
    {
        foreach (var plugin in _plugins)
        {
            if (plugin.Format != format)
                continue;
            if (format != FileFormat.Plugin || string.Equals(plugin.FormatId, pluginId, StringComparison.Ordinal))
                return plugin;
        }
        return null;
    }
```

In `Compose`, replace

```csharp
            plugins.Select(p => new CodecDescriptor(p.Format, p.Extensions, true, p.AdvertisesEncode, CodecSource.BuiltIn))
```

with

```csharp
            plugins.Select(p => new CodecDescriptor(
                p.Format,
                p.Extensions,
                true,
                p.AdvertisesEncode,
                CodecSource.BuiltIn,
                p.Format == FileFormat.Plugin ? p.FormatId : null
            ))
```

- [ ] **Step 4: Build and run**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Formats/CodecRegistry.cs tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.CodecPluginRegistryTests | grep -aE '^\s+(total|failed):'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Runtime.EngineRuntimeCodecValidationTests | grep -aE '^\s+(total|failed):'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.WebPOpenTests | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: the filter prints nothing; `CodecPluginRegistryTests` `total: 16`, `failed: 0` (the six of Task 3 plus four new facts and two theories of two and four rows: 16 test cases); the other two classes `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Formats/CodecRegistry.cs tests/Darkraise.Imaging.Tests/Formats/CodecPluginRegistryTests.cs
git commit -m "feat(imaging): validate and list plug-in formats"
```

---

### Task 5: Probe plug-in formats after every built-in signature misses

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/CodecRegistry.cs:106-134,258-266`, `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs:222`
- Create: `tests/Darkraise.Imaging.Tests/Formats/FixturePluginFormat.cs`, `tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs`

**Interfaces:**
- Consumes: Task 3's members and Task 4's `PluginFor(format, pluginId)`.
- Produces: the probe order and the fixture plug-in (Contracts); Task 6 extends `PluginProbeTests`.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the fixture plug-in**

`tests/Darkraise.Imaging.Tests/Formats/FixturePluginFormat.cs`:

```csharp
using System.Buffers.Binary;
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// A stand-in for a host's own format (modder-adoption spec §3.1): four magic bytes the built-in table
/// does not know, a width and a height, then BGRA8 rows. <see cref="FixturePluginCodec"/> probes and
/// decodes it.
/// </summary>
internal static class FixturePluginFormat
{
    internal static byte[] Encode(ReadOnlySpan<byte> magic, byte[] bgra, SizeI size)
    {
        var file = new byte[12 + bgra.Length];
        magic[..4].CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), size.Width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), size.Height);
        bgra.CopyTo(file.AsSpan(12));
        return file;
    }
}

/// <summary>A FileFormat.Plugin codec that counts what the registry asks of it.</summary>
internal sealed class FixturePluginCodec(string formatId, byte[] magic, params string[] extensions) : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.Plugin;

    public string FormatId => formatId;

    public ImmutableArray<string> Extensions { get; } = [.. extensions];

    public bool AdvertisesEncode => false;

    public int ProbeCalls { get; private set; }

    public int DecodeCalls { get; private set; }

    public string? LastExtension { get; private set; }

    public bool Probe(ReadOnlySpan<byte> header, string extension)
    {
        ProbeCalls++;
        LastExtension = extension;
        return header.Length >= magic.Length && header[..magic.Length].SequenceEqual(magic) && Extensions.Contains(extension);
    }

    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct)
    {
        DecodeCalls++;
        if (file.Length < 12 || !file[..magic.Length].SequenceEqual(magic))
            throw new MalformedFileException("Not a fixture plug-in file.");
        var size = new SizeI(BinaryPrimitives.ReadInt32LittleEndian(file[4..]), BinaryPrimitives.ReadInt32LittleEndian(file[8..]));
        int stride = size.Width * 4;
        if (file.Length - 12 < (long)stride * size.Height)
            throw new MalformedFileException("The fixture plug-in file is truncated.");
        sink.Begin(size, TileFormat.Bgra8);
        sink.WriteRows(0, size.Height, file[12..], stride);
    }
}
```

- [ ] **Step 2: Write the failing probe tests**

`tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The probe funnel's plug-in tail (modder-adoption spec §3.1): the built-in table and the WebP check run
// first, exactly as before, then each FileFormat.Plugin plug-in in registration order.
public sealed class PluginProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] GiMagic = [(byte)'g', (byte)'i', 0, 0];
    private static readonly byte[] KtexMagic = "KTEX"u8.ToArray();
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static EngineRuntime NewEngine(params IImageCodecPlugin[] codecs) =>
        EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );

    private static async Task<string> WriteAsync(string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    private static byte[] Picture(byte[] magic, SizeI size) => FixturePluginFormat.Encode(magic, SyntheticImage.Gradient(size.Width, size.Height), size);

    // A plug-in that would claim anything with its extension: proves the built-in table runs first.
    private static FixturePluginCodec Greedy(string extension) => new("any", [], extension);

    private sealed class ProbingWebPPlugin : IImageCodecPlugin
    {
        public int ProbeCalls { get; private set; }
        public FileFormat Format => FileFormat.WebP;
        public ImmutableArray<string> Extensions { get; } = [".webp"];
        public bool AdvertisesEncode => false;

        public bool Probe(ReadOnlySpan<byte> header, string extension)
        {
            ProbeCalls++;
            return true;
        }

        public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task APlugin_IsAskedOnlyAfterEveryBuiltInSignatureMissed()
    {
        var greedy = Greedy(".png");
        await using var engine = NewEngine(greedy);
        string path = await WriteAsync(".png", [.. PngMagic, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R']);
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);

            Assert.Equal(FileFormat.Png, probe.Format);
            Assert.Null(probe.PluginId);
            Assert.Equal(0, greedy.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnUnknownHeader_ReachesPluginsInRegistrationOrder_AndTheFirstMatchWins()
    {
        var first = new FixturePluginCodec("gi", GiMagic, ".gi");
        var second = new FixturePluginCodec("gi2", GiMagic, ".gi");
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            await using (var engine = NewEngine(first, second))
            {
                var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);
                Assert.Equal(FileFormat.Plugin, probe.Format);
                Assert.Equal("gi", probe.PluginId);
                Assert.Equal(CodecSource.BuiltIn, probe.Source);
                Assert.False(probe.NeedsDevelop);
                Assert.Equal(1, first.ProbeCalls);
                Assert.Equal(0, second.ProbeCalls);
            }
            await using (var reversed = NewEngine(second, first))
            {
                Assert.Equal("gi2", (await reversed.Documents.Codecs.ProbeAsync(path, Ct)).PluginId);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AWeakHeader_IsRefusedOnTheWrongExtension_AndTheExtensionArrivesLowerCaseWithItsDot()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        string wrong = await WriteAsync(".bin", Picture(GiMagic, new SizeI(4, 4)));
        string upper = await WriteAsync(".GI", Picture(GiMagic, new SizeI(4, 4)));
        string none = await WriteAsync("", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(wrong, Ct));
            Assert.Equal(".bin", gi.LastExtension);

            Assert.Equal("gi", (await engine.Documents.Codecs.ProbeAsync(upper, Ct)).PluginId);
            Assert.Equal(".gi", gi.LastExtension);

            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(none, Ct));
            Assert.Equal("", gi.LastExtension);
            Assert.Equal(3, gi.ProbeCalls);
        }
        finally
        {
            File.Delete(wrong);
            File.Delete(upper);
            File.Delete(none);
        }
    }

    [Fact]
    public async Task AWebPFile_WithNoWebPPlugin_StillThrowsCodecUnavailable_EvenWithAGreedyPlugin()
    {
        var greedy = Greedy(".webp");
        await using var engine = NewEngine(greedy);
        var size = new SizeI(8, 8);
        string path = await WriteAsync(".webp", FixtureWebP.Encode(SyntheticImage.Gradient(size.Width, size.Height), size));
        try
        {
            await Assert.ThrowsAsync<CodecUnavailableException>(() => engine.Documents.OpenAsync(path, ct: Ct));
            Assert.Equal(0, greedy.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ANamedFormatPlugin_IsNeverAskedToProbe()
    {
        var webp = new ProbingWebPPlugin();
        await using var engine = NewEngine(webp);
        string path = await WriteAsync(".webp", Picture(GiMagic, new SizeI(4, 4)));
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(path, Ct));
            Assert.Equal(0, webp.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFileTooShortForTheMagic_IsRefused_NotRead()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        string path = await WriteAsync(".gi", [(byte)'g', (byte)'i']);
        try
        {
            await Assert.ThrowsAsync<UnsupportedFormatException>(() => engine.Documents.Codecs.ProbeAsync(path, Ct));
            Assert.Equal(1, gi.ProbeCalls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheOpenPath_DecodesThroughThePluginTheProbeNamed()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        var ktex = new FixturePluginCodec("ktex", KtexMagic, ".tex");
        await using var engine = NewEngine(gi, ktex);
        var size = new SizeI(40, 24);
        byte[] pixels = SyntheticImage.Gradient(size.Width, size.Height);
        string path = await WriteAsync(".tex", FixturePluginFormat.Encode(KtexMagic, pixels, size));
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(1, ktex.DecodeCalls);
            Assert.Equal(0, gi.DecodeCalls);
            Assert.Equal(size, result.Document.CurrentRevision.CanvasSize);
            Assert.Empty(result.Warnings);
            var layer = Assert.IsType<RasterLayer>(result.Document.CurrentRevision.Root.Children[0]);
            using var lease = layer.Surface.ReadTile(new TileIndex(0, 0));
            for (int i = 0; i < 8; i++)
                Assert.Equal(pixels[i], lease.Pixels[i]);
            Assert.Same(ktex, engine.Documents.Codecs.PluginFor(FileFormat.Plugin, "ktex"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ATruncatedPluginFile_ReportsMalformed_NotCodecUnavailable()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        byte[] full = Picture(GiMagic, new SizeI(16, 16));
        string path = await WriteAsync(".gi", full[..(full.Length / 2)]);
        try
        {
            await Assert.ThrowsAsync<MalformedFileException>(() => engine.Documents.OpenAsync(path, ct: Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheCatalogue_ListsEachPluginFormatRow_ByItsId()
    {
        await using var engine = NewEngine(new FixturePluginCodec("gi", GiMagic, ".gi"), new FixturePluginCodec("ktex", KtexMagic, ".tex"));

        var rows = engine.Documents.Codecs.All.Where(d => d.Format == FileFormat.Plugin).ToList();

        Assert.Equal(new[] { "gi", "ktex" }, rows.Select(d => d.PluginId));
        Assert.Equal(new[] { ".tex" }, rows[1].Extensions);
        Assert.All(rows, d => Assert.True(d.CanDecode));
    }
}
```

- [ ] **Step 3: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.PluginProbeTests | grep -aE '^\s+(total|failed):|^failed '
```

Expected: the build is clean (Task 3's members exist); `total: 9` with failures in every fact that expects a `Plugin` probe or a plug-in decode (`UnsupportedFormatException` where `PluginId` was expected; `CodecUnavailableException` from the open); `APlugin_IsAskedOnlyAfterEveryBuiltInSignatureMissed`, `AWebPFile_…`, `ANamedFormatPlugin_…` and `TheCatalogue_ListsEachPluginFormatRow_ByItsId` (Task 4 already writes the catalogue id) already pass: four pass, five fail.

- [ ] **Step 4: Implement the probe tail and the decoder lookup**

In `src/Darkraise.Imaging/Formats/CodecRegistry.cs`, replace the `ProbeAsync` method together with the `[SuppressMessage(...)]` attribute directly above it (the method now reads `_plugins`, so the CA1822 justification no longer applies) with:

```csharp
    public async Task<ProbeResult> ProbeAsync(string path, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] header = new byte[HeaderBytes];
        int read;
        ProbeResult probe;
        await using (
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, HeaderBytes, useAsync: true)
        )
        {
            read = await stream.ReadAtLeastAsync(header, HeaderBytes, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            probe = Sniff(header.AsSpan(0, read), Path.GetExtension(path).ToLowerInvariant());

            // Camera raw is the one format the leading bytes CANNOT identify: CR2, NEF, ARW and DNG all
            // open with TIFF magic, so the signature table above matches every one of them as TIFF. The
            // tie is broken by looking further into the file, which needs the stream — hence here rather
            // than in Sniff, which stays a pure function of the fixed-size header (doc 10 §Probe funnel).
            if (probe.Format == FileFormat.Tiff)
            {
                probe = await RefineTiffAsync(stream, path, header, ct).ConfigureAwait(false);
            }
        }
        return probe;
    }
```

Replace the `Sniff` method with:

```csharp
    // The built-in table and the WebP check decide first, exactly as before, so a WebP file with no
    // plug-in still fails later with CodecUnavailableException; only a header nothing knows reaches the
    // plug-in formats, in registration order (modder-adoption spec §3.1).
    private ProbeResult Sniff(ReadOnlySpan<byte> header, string extension)
    {
        foreach (var (format, magic, source) in Signatures)
            if (StartsWith(header, magic))
                return new ProbeResult(format, source, NeedsDevelop: false);
        if (IsRiffWebp(header))
            return new ProbeResult(FileFormat.WebP, CodecSource.BuiltIn, NeedsDevelop: false);
        foreach (var plugin in _plugins)
            if (plugin.Format == FileFormat.Plugin && plugin.Probe(header, extension))
                return new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, NeedsDevelop: false, plugin.FormatId);
        throw new UnsupportedFormatException("The file matches no known image signature (content, not extension, governs).");
    }
```

In `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs`, replace

```csharp
            var plugin = Codecs.PluginFor(probe.Format);
```

with

```csharp
            var plugin = Codecs.PluginFor(probe.Format, probe.PluginId);
```

- [ ] **Step 5: Build and run the probe, open and WebP classes**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Formats/CodecRegistry.cs src/Darkraise.Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Imaging.Tests/Formats/FixturePluginFormat.cs tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
for c in PluginProbeTests WebPOpenTests OpenAsyncTests RawProbeTests PsdTieredOpenTests PlacedSourceLoaderTests; do
  timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.$c | grep -aE '^\s+(total|failed):' | tr '\n' ' '; echo " <- $c"
done
dotnet build-server shutdown
```

Expected: the filter prints nothing; `PluginProbeTests` `total: 9`, `failed: 0`; every other class `failed: 0` with a non-zero total (an unchanged built-in probe).

- [ ] **Step 6: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Formats/CodecRegistry.cs src/Darkraise.Imaging/Formats/DocumentManager.Open.cs tests/Darkraise.Imaging.Tests/Formats/FixturePluginFormat.cs tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs
git commit -m "feat(imaging): probe plug-in formats after built-ins"
```

---

### Task 6: Prove the FileFormat switches never see Plugin

**Files:**
- Modify: `tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs`, `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs`

**Interfaces:**
- Consumes: `FileFormat.Plugin` (Task 3), `FixturePluginCodec` (Task 5).
- Produces: nothing later tasks consume.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

Spec §3.1: the three `FileFormat` switches need no `Plugin` arm, and the plan proves each unreachable with a test rather than adding one. The engine's two switches (`ExtractMetadata`, `ExtractBlocks`) run only on the WIC arm of `DecodeToSurfaceAsync`, which a plug-in decode returns before; the editor's `CreatePane` switches only over `ExportFormats.All`.

- [ ] **Step 1: The engine switches**

At the end of the class in `tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs`, add:

```csharp

    // DocumentManager.Open.cs's two FileFormat switches (ExtractMetadata, ExtractBlocks) feed only the WIC
    // arm of DecodeToSurfaceAsync. A plug-in decode returns from the plug-in arm first, with no metadata
    // blocks at all, so neither switch can ever be handed FileFormat.Plugin and neither needs an arm for it.
    [Fact]
    public async Task APluginDecode_TakesThePluginArm_AndCarriesNoSourceMetadata()
    {
        var gi = new FixturePluginCodec("gi", GiMagic, ".gi");
        await using var engine = NewEngine(gi);
        string path = await WriteAsync(".gi", Picture(GiMagic, new SizeI(8, 8)));
        try
        {
            var probe = await engine.Documents.Codecs.ProbeAsync(path, Ct);
            var decoded = await engine.Documents.DecodeToSurfaceAsync(path, probe, null, Ct);
            try
            {
                Assert.Equal(1, gi.DecodeCalls);
                Assert.Equal(1, decoded.FrameCount);
                Assert.True(decoded.MetadataBlocks.IsEmpty);
                Assert.True(decoded.Blocks.IsEmpty);
                Assert.Equal(new SizeI(8, 8), decoded.Image.Surface.Size);
            }
            finally
            {
                decoded.Delta.ReleaseAfters();
                decoded.Delta.Dispose();
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
```

- [ ] **Step 2: The editor switches**

At the end of the class in `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs`, add:

```csharp

    // The export dialog's two FileFormat switches (ExportAsViewModel.CreatePane) are fed only from
    // ExportFormats.All, a fixed list of export targets; a plug-in format is never among them, so the
    // switches need no Plugin arm and refuse it like any other non-target.
    [Fact]
    public void TheExportDialog_OffersNoPluginFormat_AndBuildsNoPaneForOne()
    {
        Assert.DoesNotContain(ExportFormats.All, f => f.Format == FileFormat.Plugin);
        Assert.Throws<ArgumentOutOfRangeException>(() => ExportAsViewModel.CreatePane(FileFormat.Plugin));
        Assert.Throws<ArgumentException>(() =>
            ExportAsViewModel.CreatePane(FileFormat.Plugin, new PngOptions(PixelDepthOption.Bpc8, Alpha: true))
        );
    }
```

- [ ] **Step 3: Build and run both classes**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.PluginProbeTests | grep -aE '^\s+(total|failed):'
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.Dialogs.ExportAsViewModelTests | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: both filters print nothing; `PluginProbeTests` `total: 10`, `failed: 0`; `ExportAsViewModelTests` `failed: 0`, and running it again with `--list-tests` lists the test Step 1 added.

- [ ] **Step 4: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add tests/Darkraise.Imaging.Tests/Formats/PluginProbeTests.cs tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs
git commit -m "test(imaging): pin the switches that never see Plugin"
```

---

### Task 7: Add ExportService.FlattenToRgba8

**Files:**
- Create: `src/Darkraise.Imaging/Formats/Export/FlattenedImage.cs`
- Modify: `src/Darkraise.Imaging/Formats/Export/ExportService.cs:97-105`
- Test: `tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs` (new, beside `ExportServiceTests.cs`)

**Interfaces:**
- Consumes: nothing.
- Produces: `FlattenedImage`, `ExportService.FlattenToRgba8` (Contracts), consumed by Tasks 9, 10 and 12.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

Spec §13 (majors): routing `Encode` through a new flatten would convert colour before resizing and drop 16-bit exports, so `FlattenToRgba8` reuses `Encode`'s private helpers and `Encode` is untouched. Task 2's golden pin proves it at the end of this task.

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs`:

```csharp
using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// FlattenToRgba8 (modder-adoption spec §3.2): the composite, colour and depth steps an export runs, then a
// channel swap — never a resize. The documents are one opaque colour with four distinct channel values,
// so a swapped, dropped or unconverted channel changes the answer.
public sealed class FlattenToRgba8Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] Pixel8 = [0x10, 0x20, 0x30, 0xFF]; // B G R A
    private static readonly byte[] Pixel16 = [0x00, 0x10, 0x00, 0x20, 0x00, 0x30, 0xFF, 0xFF]; // B G R A, little-endian

    private static ExportService NewService(ColorEngine color) => new(new WicEncoder(new WicFactory()), color);

    private static (TileStore Store, DocumentRevision Revision) OneColour(SizeI size, bool wide, ColorProfileId profile)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] pixel = wide ? Pixel16 : Pixel8;
        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        int tilesX = (size.Width + 255) / 256;
        int tilesY = (size.Height + 255) / 256;
        for (int ty = 0; ty < tilesY; ty++)
        {
            for (int tx = 0; tx < tilesX; tx++)
            {
                var span = writer.GetTileSpan(new TileIndex(tx, ty));
                for (int o = 0; o < span.Length; o += pixel.Length)
                    pixel.CopyTo(span[o..]);
            }
        }
        var surface = writer.Complete(out var delta);
        var layer = new RasterLayer(TestDocs.Common(1, "A"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72.0,
            wide ? ColorDepth.Bpc16 : ColorDepth.Bpc8,
            profile,
            root
        );
        delta.ReleaseAfters();
        delta.Dispose();
        return (store, revision);
    }

    private static int CountMismatches(FlattenedImage image, byte[] expectedRgba)
    {
        int mismatches = 0;
        for (int o = 0; o < image.Rgba.Length; o += 4)
            if (!image.Rgba.AsSpan(o, 4).SequenceEqual(expectedRgba))
                mismatches++;
        return mismatches;
    }

    [Fact]
    public void AnEightBitSRgbDocument_FlattensToItsPixels_InRgbaOrder()
    {
        var size = new SizeI(300, 200);
        var (_, revision) = OneColour(size, wide: false, ColorProfileId.SRgb);
        try
        {
            var image = NewService(new ColorEngine()).FlattenToRgba8(revision, Ct);

            Assert.Equal(size, image.Size);
            Assert.Equal(300 * 200 * 4, image.Rgba.Length);
            Assert.Equal(0, CountMismatches(image, [0x30, 0x20, 0x10, 0xFF]));
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void ASixteenBitDocument_FlattensToEightBits()
    {
        var size = new SizeI(64, 64);
        var (_, revision) = OneColour(size, wide: true, ColorProfileId.SRgb);
        try
        {
            var image = NewService(new ColorEngine()).FlattenToRgba8(revision, Ct);

            byte[] expected =
            [
                DepthMath.Reduce16To8(0x3000),
                DepthMath.Reduce16To8(0x2000),
                DepthMath.Reduce16To8(0x1000),
                0xFF,
            ];
            Assert.Equal(64 * 64 * 4, image.Rgba.Length);
            Assert.Equal(0, CountMismatches(image, expected));
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void ANonSRgbDocument_IsConvertedToSRgb()
    {
        var size = new SizeI(32, 32);
        var color = new ColorEngine();
        var (_, revision) = OneColour(size, wide: false, ColorProfile.AdobeRgbCompatible.Id);
        try
        {
            var transform = color.GetTransform(
                new ColorTransformKey(ColorProfile.AdobeRgbCompatible.Id, ColorProfile.SRgb.Id, PixelLayout.Bgra8Straight)
            );
            Assert.False(transform.IsIdentity);
            byte[] converted = new byte[4];
            transform.Transform(Pixel8, converted, 1);
            byte[] expected = [converted[2], converted[1], converted[0], converted[3]];

            var image = NewService(color).FlattenToRgba8(revision, Ct);

            Assert.Equal(0, CountMismatches(image, expected));
            Assert.NotEqual(0, CountMismatches(image, [0x30, 0x20, 0x10, 0xFF]));
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task TheFlattenedPixels_AreTheOnesAnExportWrites()
    {
        var size = new SizeI(300, 200);
        var (_, revision) = OneColour(size, wide: false, ColorProfile.AdobeRgbCompatible.Id);
        var service = NewService(new ColorEngine());
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var image = service.FlattenToRgba8(revision, Ct);
            await service.ExportAsync(
                revision,
                path,
                new ExportSettings(
                    FileFormat.Png,
                    new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                    Resize: null,
                    MetadataPolicy.StripAll,
                    ExportColorMode.ConvertToSRgb
                ),
                null,
                Ct
            );
            var exported = Png.Decode(path);

            Assert.Equal(size.Width, exported.Width);
            Assert.Equal(size.Height, exported.Height);
            Assert.Equal(BitDepth.Eight, exported.Depth);
            int mismatches = 0;
            for (int y = 0; y < exported.Height; y++)
            {
                for (int x = 0; x < exported.Width; x++)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        byte want = c < exported.Channels ? exported.Data[(y * exported.Stride) + (x * exported.Channels) + c] : (byte)0xFF;
                        if (want != image.Rgba[(((y * exported.Width) + x) * 4) + c])
                            mismatches++;
                    }
                }
            }
            Assert.Equal(0, mismatches);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    [Fact]
    public void ACancelledToken_IsHonoured()
    {
        var (_, revision) = OneColour(new SizeI(16, 16), wide: false, ColorProfileId.SRgb);
        try
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => NewService(new ColorEngine()).FlattenToRgba8(revision, cancelled.Token));
        }
        finally
        {
            revision.Release();
        }
    }
}
```

- [ ] **Step 2: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `FlattenedImage` and `FlattenToRgba8`.

- [ ] **Step 3: Write the record and the method**

`src/Darkraise.Imaging/Formats/Export/FlattenedImage.cs`:

```csharp
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Export;

/// <summary>
/// A document's flattened picture as 8-bit straight-alpha RGBA rows, top to bottom, with no padding, in
/// sRGB (modder-adoption spec §3.2). <see cref="Rgba"/> holds <c>Size.Width * Size.Height * 4</c> bytes.
/// </summary>
public sealed record FlattenedImage(SizeI Size, byte[] Rgba);
```

In `src/Darkraise.Imaging/Formats/Export/ExportService.cs`, directly before the comment that begins `// Batch execution (FR-FILE-11)`, add:

```csharp
    /// <summary>
    /// The revision's flattened picture as 8-bit straight RGBA in sRGB (modder-adoption spec §3.2): the
    /// composite, the sRGB conversion and the depth reduction an export runs, with no resize, then a
    /// BGRA-to-RGBA swap. The caller pins <paramref name="revision"/> for the call's duration.
    /// </summary>
    public FlattenedImage FlattenToRgba8(DocumentRevision revision, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var (pixels, size, format) = FlattenComposite(revision, ct);
        if (revision.Profile != ColorProfile.SRgb.Id)
            pixels = ConvertToSRgb(pixels, size, format, revision.Profile);
        int pixelCount = size.Width * size.Height;
        byte[] bgra = ConvertDepth(pixels, pixelCount, srcWide: format.Depth == PixelDepth.Unorm16, dstWide: false);
        ct.ThrowIfCancellationRequested();

        var rgba = new byte[pixelCount * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }
        return new FlattenedImage(size, rgba);
    }

```

- [ ] **Step 4: Build, run the class, and re-run the export pin**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Formats/Export/FlattenedImage.cs src/Darkraise.Imaging/Formats/Export/ExportService.cs tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.FlattenToRgba8Tests | grep -aE '^\s+(total|failed):|^failed '
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.ExportServiceTests | grep -aE '^\s+(total|failed):'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.ExportGoldenTests | grep -aE '^\s+(total|failed|skipped):'
git diff --stat HEAD -- src/Darkraise.Imaging/Formats/Export/ExportService.cs
dotnet build-server shutdown
```

Expected: the filter prints nothing; `FlattenToRgba8Tests` `total: 5`, `failed: 0`; `ExportServiceTests` `failed: 0`; `ExportGoldenTests` `total: 1`, `failed: 0`, `skipped: 0` (every export byte-identical); the diff stat shows only insertions in `ExportService.cs` (`Encode` untouched: `git diff HEAD -- src/Darkraise.Imaging/Formats/Export/ExportService.cs | grep '^-' | grep -v '^---'` prints nothing).

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Formats/Export/FlattenedImage.cs src/Darkraise.Imaging/Formats/Export/ExportService.cs tests/Darkraise.Imaging.Tests/Formats/FlattenToRgba8Tests.cs
git commit -m "feat(imaging): flatten a revision to RGBA8"
```

---

### Task 8: Carry sourceFingerprint through the manifest and the writer

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/Dfp/DfpManifest.cs:38-39`, `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs:43-64`
- Test: `tests/Darkraise.Imaging.Tests/Formats/ManifestJsonTests.cs`, `tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: `DfpManifest.SourceFingerprint`, the `DfpWriter.Write` overload (Contracts), consumed by Tasks 10 and 11.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

At the end of the class in `tests/Darkraise.Imaging.Tests/Formats/ManifestJsonTests.cs`, add:

```csharp

    private static DfpManifest Minimal() =>
        new()
        {
            Canvas = new DfpCanvas(16, 16, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children = [],
            },
            TileMap = new DfpTileMap([]),
        };

    // D-MA6: the field is optional and additive. An older reader ignores it; this one keeps it only for
    // the save that supplies it.
    [Fact]
    public void SourceFingerprint_IsWrittenAsSourceFingerprint_AndOmittedWhenNull()
    {
        string json = JsonSerializer.Serialize(Minimal() with { SourceFingerprint = "sha256:abc" }, DfpJsonContext.Default.DfpManifest);
        Assert.Contains("\"sourceFingerprint\":\"sha256:abc\"", json, StringComparison.Ordinal);
        Assert.Equal("sha256:abc", JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpManifest)!.SourceFingerprint);

        string bare = JsonSerializer.Serialize(Minimal(), DfpJsonContext.Default.DfpManifest);
        Assert.DoesNotContain("sourceFingerprint", bare, StringComparison.Ordinal);
        Assert.Null(JsonSerializer.Deserialize(bare, DfpJsonContext.Default.DfpManifest)!.SourceFingerprint);
    }
```

At the end of the class in `tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs`, add:

```csharp

    private static MemoryStream WriteWithFingerprint(WicFactory factory, TileStore store, DocumentRevision revision, string? fingerprint)
    {
        var ms = new MemoryStream();
        NewWriter(factory, store).Write(ms, revision, new DfpSaveOptions(), null, fingerprint, null, TestContext.Current.CancellationToken);
        ms.Position = 0;
        return ms;
    }

    private static DfpManifest ManifestOf(MemoryStream ms)
    {
        using (ms)
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        using (var entry = zip.GetEntry("manifest.json")!.Open())
            return JsonSerializer.Deserialize(entry, DfpJsonContext.Default.DfpManifest)!;
    }

    [Fact]
    public void Write_StoresTheSourceFingerprintItIsGiven_AndNoneOtherwise()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 256);
        using var factory = new WicFactory();
        try
        {
            Assert.Equal("fp-1", ManifestOf(WriteWithFingerprint(factory, store, revision, "fp-1")).SourceFingerprint);
            Assert.Null(ManifestOf(WriteWithFingerprint(factory, store, revision, null)).SourceFingerprint);

            using var plain = new MemoryStream();
            NewWriter(factory, store).Write(plain, revision, new DfpSaveOptions(), unknownNodes: null, progress: null, TestContext.Current.CancellationToken);
            plain.Position = 0;
            using var zip = new ZipArchive(plain, ZipArchiveMode.Read);
            using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
            Assert.DoesNotContain("sourceFingerprint", reader.ReadToEnd(), StringComparison.Ordinal);
        }
        finally
        {
            revision.Release();
        }
    }
```

- [ ] **Step 2: Run them to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `SourceFingerprint` and the seven-argument `Write`.

- [ ] **Step 3: Add the field and the overload**

In `src/Darkraise.Imaging/Formats/Dfp/DfpManifest.cs`, replace

```csharp
    public DfpMetadataRef? Metadata { get; init; }
    public DfpDevelopDto? Develop { get; init; }
```

with

```csharp
    public DfpMetadataRef? Metadata { get; init; }
    public DfpDevelopDto? Develop { get; init; }

    // File provenance, not document state (modder-adoption spec D-MA6): an opaque string the host supplied
    // when it wrote a flattened copy beside this .dfp, so it can tell whether that copy still matches.
    // Rebuilt from the revision on every save, so a save that supplies none drops it: the safe direction.
    public string? SourceFingerprint { get; init; }
```

In `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs`, replace the `Write` method's signature and its first lines, from `public SaveResult Write(` through `var manifest = new DfpDocumentSerializer().ToManifest(revision, collector, unknownNodes);`, with:

```csharp
    public SaveResult Write(
        Stream output,
        DocumentRevision revision,
        DfpSaveOptions options,
        DfpUnknownNodeSidecar? unknownNodes,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => Write(output, revision, options, unknownNodes, sourceFingerprint: null, progress, ct);

    public SaveResult Write(
        Stream output,
        DocumentRevision revision,
        DfpSaveOptions options,
        DfpUnknownNodeSidecar? unknownNodes,
        string? sourceFingerprint,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(options);
        if (!output.CanSeek)
            throw new FileFormatException("The .dfp container requires a seekable output stream.");

        long startPos = output.Position;

        // Phase 1 — serialize: the collector fills the manifest's chunk-relative tile offsets as it stages
        // chunks. The document's unknown-node sidecar is threaded so a .dfp opened and re-saved re-emits its
        // forward-compat nodes verbatim (doc 10 §Versioning round-trip promise).
        var collector = new ChunkCollector(new DeflateTileCodec(), progress, ct);
        var manifest = new DfpDocumentSerializer().ToManifest(revision, collector, unknownNodes) with
        {
            SourceFingerprint = sourceFingerprint,
        };
```

The rest of the method is unchanged.

- [ ] **Step 4: Build and run the two classes plus the round trips**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Formats/Dfp/DfpManifest.cs src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs tests/Darkraise.Imaging.Tests/Formats/ManifestJsonTests.cs tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
for c in ManifestJsonTests DfpWriterTests DfpRoundTripTests DfpSharedSurfaceTests; do
  timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.$c | grep -aE '^\s+(total|failed):' | tr '\n' ' '; echo " <- $c"
done
dotnet build-server shutdown
```

Expected: the filter prints nothing; every class `failed: 0`, and `--list-tests` on `ManifestJsonTests` and `DfpWriterTests` lists the test Step 1 added to each.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Formats/Dfp/DfpManifest.cs src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs tests/Darkraise.Imaging.Tests/Formats/ManifestJsonTests.cs tests/Darkraise.Imaging.Tests/Formats/DfpWriterTests.cs
git commit -m "feat(imaging): carry a source fingerprint in the manifest"
```

---

### Task 9: Add SaveRefusedException and DfpSaveOptions.WriteFlattened

**Files:**
- Create: `src/Darkraise.Imaging/SaveRefusedException.cs`
- Modify: `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs:1-12`
- Test: `tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs` (new, beside `AtomicSaveTests.cs`; Task 10 extends it)

**Interfaces:**
- Consumes: `FlattenedImage` (Task 7).
- Produces: `SaveRefusedException`, `DfpSaveOptions.WriteFlattened` (Contracts), consumed by Tasks 10 and 13.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A save that writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10).
[Collection("VerificationHooks")]
public sealed class FlattenedSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SaveRefusedException_IsAnImagingException_CarryingTheReason()
    {
        var ex = new SaveRefusedException("The texture is too large for the game.");

        Assert.IsAssignableFrom<ImagingException>(ex);
        Assert.Equal("The texture is too large for the game.", ex.Message);
    }

    [Fact]
    public void DfpSaveOptions_WriteNoFlattenedCopy_ByDefault()
    {
        Func<FlattenedImage, CancellationToken, string?> write = (_, _) => "fp";

        Assert.Null(new DfpSaveOptions().WriteFlattened);
        var options = new DfpSaveOptions { WriteFlattened = write };
        Assert.Same(write, options.WriteFlattened);
        Assert.Equal(2048, options.PreviewMaxEdge);
        Assert.Equal(new SizeI(2, 1), new FlattenedImage(new SizeI(2, 1), new byte[8]).Size);
    }
}
```

- [ ] **Step 2: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `SaveRefusedException` and `WriteFlattened`.

- [ ] **Step 3: Add the exception and the option**

`src/Darkraise.Imaging/SaveRefusedException.cs`:

```csharp
namespace Darkraise.Imaging;

/// <summary>
/// Thrown by a <see cref="Formats.Dfp.DfpSaveOptions.WriteFlattened"/> callback to refuse the save with a
/// message a person can act on (modder-adoption spec §3.2). The save point does not move and the .dfp is
/// not written.
/// </summary>
public sealed class SaveRefusedException(string reason) : ImagingException(reason);
```

In `src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs`, add `using Darkraise.Imaging.Formats.Export;` after `using Darkraise.Imaging.Documents;`, and replace

```csharp
public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048);
```

with

```csharp
public sealed record DfpSaveOptions(int PreviewMaxEdge = 2048)
{
    /// <summary>
    /// Writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10). Runs on the engine
    /// worker that runs the save, after the revision is pinned and before the .dfp is written, with that
    /// revision's pixels as <see cref="ExportService.FlattenToRgba8"/> returns them. Returns the
    /// fingerprint the manifest stores as <c>sourceFingerprint</c>, or null for none. It must not wait on
    /// the UI thread. Throw <see cref="SaveRefusedException"/> to refuse with a message; any throw leaves
    /// the save point where it was and the .dfp unwritten.
    /// </summary>
    public Func<FlattenedImage, CancellationToken, string?>? WriteFlattened { get; init; }
}
```

- [ ] **Step 4: Build and run**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/SaveRefusedException.cs src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.FlattenedSaveTests | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: the filter prints nothing; `total: 2`, `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/SaveRefusedException.cs src/Darkraise.Imaging/Formats/Dfp/DfpWriter.cs tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs
git commit -m "feat(imaging): declare the flattened-copy save contract"
```

---

### Task 10: Write the flattened copy inside the save job

**Files:**
- Modify: `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs`
- Test: `tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs`

**Interfaces:**
- Consumes: `FlattenToRgba8` (Task 7), the `DfpWriter.Write` overload (Task 8), `SaveRefusedException` and `WriteFlattened` (Task 9).
- Produces: the save order (Contracts), observed by Tasks 11 and 13.

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 3 = 5

Risk 3 because this is the one path that moves a document's save point while edits continue: the order (pin, flatten, callback, `.dfp`, mark saved) and the failure rule (any throw leaves the save point and the dirty flag unchanged) are what the tests pin.

- [ ] **Step 1: Write the failing tests**

Replace the whole of `tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs` with:

```csharp
using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Paints one whole tile of the background layer an opaque colour, so the flattened pixels are exact.
file sealed class PaintTileCommand(TileIndex tile, byte b, byte g, byte r) : DocumentCommand
{
    public override string DisplayName => "Paint Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        var span = w.GetTileSpan(tile);
        for (int o = 0; o < span.Length; o += 4)
        {
            span[o] = b;
            span[o + 1] = g;
            span[o + 2] = r;
            span[o + 3] = 0xFF;
        }
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// A save that writes a flattened copy beside the .dfp (modder-adoption spec §3.2, D-MA10): the callback
// runs on the save's worker over the pinned revision, before the .dfp, and any failure on either write
// leaves the save point and the dirty flag where they were.
[Collection("VerificationHooks")]
public sealed class FlattenedSaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(int workers = 4) =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = workers, Gpu = GpuMode.Off });

    private static Task<Document> NewDocumentAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(512, 256), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static string TempDfp() => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");

    private static byte[] PixelAt(FlattenedImage image, int x, int y) => image.Rgba.AsSpan(((y * image.Size.Width) + x) * 4, 4).ToArray();

    private static DfpManifest ReadManifest(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var entry = zip.GetEntry("manifest.json")!.Open();
        return JsonSerializer.Deserialize(entry, DfpJsonContext.Default.DfpManifest)!;
    }

    private static string ReadManifestText(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
        return reader.ReadToEnd();
    }

    private static DfpSaveOptions Writing(Func<FlattenedImage, CancellationToken, string?> write) => new() { WriteFlattened = write };

    [Fact]
    public void SaveRefusedException_IsAnImagingException_CarryingTheReason()
    {
        var ex = new SaveRefusedException("The texture is too large for the game.");

        Assert.IsAssignableFrom<ImagingException>(ex);
        Assert.Equal("The texture is too large for the game.", ex.Message);
    }

    [Fact]
    public void DfpSaveOptions_WriteNoFlattenedCopy_ByDefault()
    {
        Func<FlattenedImage, CancellationToken, string?> write = (_, _) => "fp";

        Assert.Null(new DfpSaveOptions().WriteFlattened);
        var options = new DfpSaveOptions { WriteFlattened = write };
        Assert.Same(write, options.WriteFlattened);
        Assert.Equal(2048, options.PreviewMaxEdge);
        Assert.Equal(new SizeI(2, 1), new FlattenedImage(new SizeI(2, 1), new byte[8]).Size);
    }

    // The callback blocks the save's worker while a second edit commits on the Refine lane. It must see
    // the pixels pinned before the edit, the .dfp written afterwards must hold the same pinned state,
    // and the document must stay dirty because the mid-save edit is in neither file.
    [Fact]
    public async Task TheCallback_RunsOnAnEngineWorker_OverThePinnedRevision_WhileAnEditLandsMidSave()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        string? threadName = null;
        byte[]? left = null;
        byte[]? right = null;
        bool dirtyInsideCallback = false;
        bool fileInsideCallback = true;
        try
        {
            await engine.Documents.SaveAsync(
                doc,
                path,
                Writing(
                    (image, _) =>
                    {
                        threadName = Thread.CurrentThread.Name;
                        left = PixelAt(image, 0, 0);
                        right = PixelAt(image, 256, 0);
                        dirtyInsideCallback = doc.History.IsDirty;
                        fileInsideCallback = File.Exists(path);
                        doc.ExecuteAsync(new PaintTileCommand(new TileIndex(1, 0), 1, 2, 3), ct: Ct).GetAwaiter().GetResult();
                        return "fp-mid-save";
                    }
                ),
                ct: Ct
            );

            Assert.Contains("-worker-", threadName, StringComparison.Ordinal);
            Assert.Equal(new byte[] { 30, 20, 10, 255 }, left);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, right);
            Assert.True(dirtyInsideCallback);
            Assert.False(fileInsideCallback);
            Assert.True(doc.History.IsDirty);
            Assert.Equal("fp-mid-save", ReadManifest(path).SourceFingerprint);

            var reopened = await engine.Documents.OpenDfpAsync(path, ct: Ct);
            var layer = (RasterLayer)reopened.Document.CurrentRevision.Root.Children[0];
            using var painted = layer.Surface.ReadTile(new TileIndex(0, 0));
            using var untouched = layer.Surface.ReadTile(new TileIndex(1, 0));
            Assert.Equal(new byte[] { 10, 20, 30, 255 }, painted.Pixels[..4].ToArray());
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, untouched.Pixels[..4].ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheSavePoint_MovesOnlyAfterBothWrites()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        bool dirtyInsideCallback = false;
        try
        {
            var result = await engine.Documents.SaveAsync(
                doc,
                path,
                Writing(
                    (_, _) =>
                    {
                        dirtyInsideCallback = doc.History.IsDirty;
                        return "fp";
                    }
                ),
                ct: Ct
            );

            Assert.True(dirtyInsideCallback);
            Assert.False(doc.History.IsDirty);
            Assert.True(result.BytesWritten > 0 && File.Exists(path));
            Assert.Equal("fp", ReadManifest(path).SourceFingerprint);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ARefusal_LeavesTheSavePoint_AndThePreviousFile_Untouched()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string path = TempDfp();
        try
        {
            await engine.Documents.SaveAsync(doc, path, ct: Ct);
            byte[] original = await File.ReadAllBytesAsync(path, Ct);
            await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
            Assert.True(doc.History.IsDirty);

            var ex = await Assert.ThrowsAsync<SaveRefusedException>(() =>
                engine.Documents.SaveAsync(doc, path, Writing((_, _) => throw new SaveRefusedException("Too large.")), ct: Ct)
            );

            Assert.Equal("Too large.", ex.Message);
            Assert.True(doc.History.IsDirty);
            Assert.Equal(original, await File.ReadAllBytesAsync(path, Ct));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnIOExceptionFromTheCallback_LeavesTheSavePoint_AndWritesNoDfp()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                engine.Documents.SaveAsync(doc, path, Writing((_, _) => throw new IOException("The disk is full.")), ct: Ct)
            );

            Assert.True(doc.History.IsDirty);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ACancellationFromTheCallback_LeavesTheSavePoint_AndWritesNoDfp()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                engine.Documents.SaveAsync(doc, path, Writing((_, _) => throw new OperationCanceledException()), ct: Ct)
            );

            Assert.True(doc.History.IsDirty);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFailingDfpWrite_AfterTheCallbackSucceeded_LeavesTheSavePoint()
    {
        await using var engine = NewEngine(workers: 1);
        var doc = await NewDocumentAsync(engine);
        await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
        string path = TempDfp();
        int callbacks = 0;
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                // Scoped to THIS engine: unscoped, any parallel save consumed the injection.
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{engine.SessionId}=112:1",
            }
        );
        try
        {
            await Assert.ThrowsAsync<DiskFullException>(() =>
                engine.Documents.SaveAsync(
                    doc,
                    path,
                    Writing(
                        (_, _) =>
                        {
                            callbacks++;
                            return "fp";
                        }
                    ),
                    ct: Ct
                )
            );

            Assert.Equal(1, callbacks);
            Assert.True(doc.History.IsDirty);
            Assert.False(File.Exists(path));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(path);
        }
    }

    [Fact]
    public async Task APlainSave_WritesNoFingerprint_AndANullReturn_WritesNone()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string plain = TempDfp();
        string nulled = TempDfp();
        try
        {
            await engine.Documents.SaveAsync(doc, plain, ct: Ct);
            Assert.DoesNotContain("sourceFingerprint", ReadManifestText(plain), StringComparison.Ordinal);

            await doc.ExecuteAsync(new PaintTileCommand(new TileIndex(0, 0), 10, 20, 30), ct: Ct);
            await engine.Documents.SaveAsync(doc, nulled, Writing((_, _) => null), ct: Ct);
            Assert.False(doc.History.IsDirty);
            Assert.DoesNotContain("sourceFingerprint", ReadManifestText(nulled), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(plain);
            File.Delete(nulled);
        }
    }
}
```

- [ ] **Step 2: Run the class to see the new facts fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.FlattenedSaveTests | grep -aE '^\s+(total|failed):|^failed '
```

Expected: the build is clean; `total: 9` with 6 failures (the callback never runs today, so no fingerprint is written, no refusal is thrown and the save point moves regardless); `APlainSave_…` and the two declaration facts pass.

- [ ] **Step 3: Rewrite the save job**

Replace the whole of `src/Darkraise.Imaging/Formats/DocumentManager.Save.cs` with:

```csharp
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Documents
{
    // The .dfp save path (doc 10 §Atomic & incremental save): runs on the Background lane so a save never
    // competes with interactive rendering or command dispatch for the Interactive/Refine lanes. The
    // revision is pinned for the write's whole lifetime (RenderDirector's precedent) — a concurrent
    // command's Publish must not free the tiles DfpWriter is still reading (use-after-free).
    public sealed partial class DocumentManager
    {
        public Task<SaveResult> SaveAsync(
            Document document,
            string path,
            DfpSaveOptions? options = null,
            IProgress<OperationProgress>? progress = null,
            CancellationToken ct = default
        )
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(path);
            var effective = options ?? new DfpSaveOptions();

            var tcs = new TaskCompletionSource<SaveResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _runtime.Workers.Enqueue(
                EngineJob.FromAction(
                    JobLane.Background,
                    _ =>
                    {
                        var pinned = document.Revisions.Pin(); // editing continues while this writes
                        // Captured now, not after the write: the store's head can only move forward from
                        // here on, so a generation this call later stamps clean is never one a concurrent
                        // autosave advanced to AFTER this save's content was already fixed by the pin.
                        int generation = _runtime.Recovery.HeadGeneration(document.Id);
                        try
                        {
                            SaveResult result;
                            using (var ms = new MemoryStream())
                            {
                                using (var wic = new WicFactory())
                                {
                                    var encoder = new WicEncoder(wic);
                                    // The host's flattened copy goes first (modder-adoption spec §3.2,
                                    // D-MA10): it reads the same pinned revision the .dfp will hold, so an
                                    // edit landing meanwhile is in neither file, and a throw here leaves
                                    // the .dfp and the save point exactly as they were.
                                    string? fingerprint = null;
                                    if (effective.WriteFlattened is { } writeFlattened)
                                    {
                                        var flattened = new ExportService(encoder, _runtime.Color).FlattenToRgba8(pinned, ct);
                                        fingerprint = writeFlattened(flattened, ct);
                                    }
                                    var writer = new DfpWriter(encoder, _runtime.Store, _runtime.Color);
                                    result = writer.Write(ms, pinned, effective, document.UnknownNodes, fingerprint, progress, ct);
                                }
                                AtomicFile.Replace(
                                    path,
                                    ms.GetBuffer().AsSpan(0, (int)ms.Length),
                                    AtomicWriteChannel.Save,
                                    _runtime.SessionId // scope: only THIS engine's saves take its fault
                                );
                            }
                            document.History.MarkSaved(pinned);
                            _runtime.Recovery.NotifySaved(document.Id, generation);
                            tcs.TrySetResult(result);
                        }
                        catch (OperationCanceledException)
                        {
                            tcs.TrySetCanceled(ct);
                        }
                        catch (Exception ex)
                        {
                            tcs.TrySetException(ex);
                        }
                        finally
                        {
                            pinned.Release();
                        }
                    }
                ),
                ct
            );
            return tcs.Task;
        }
    }
}
```

- [ ] **Step 4: Build, run the save classes and the export pin**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Formats/DocumentManager.Save.cs tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
for c in Formats.FlattenedSaveTests Formats.AtomicSaveTests Formats.FaultInjectionTests Formats.FaultChannelIsolationTests Recovery.AutosaveTests Formats.ExportGoldenTests; do
  timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.$c | grep -aE '^\s+(total|failed):' | tr '\n' ' '; echo " <- $c"
done
dotnet build-server shutdown
```

Expected: the filter prints nothing; `FlattenedSaveTests` `total: 9`, `failed: 0`; every other class `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Formats/DocumentManager.Save.cs tests/Darkraise.Imaging.Tests/Formats/FlattenedSaveTests.cs
git commit -m "feat(imaging): write a flattened copy inside the save"
```

---

### Task 11: Read the fingerprint back on open

**Files:**
- Modify: `src/Darkraise.Imaging/Documents/Document.cs:96-109`, `src/Darkraise.Imaging/Documents/Document.Formats.cs`, `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs:444-459`, `src/Darkraise.Imaging/Formats/Dfp/DfpReader.cs:103`
- Test: `tests/Darkraise.Imaging.Tests/Formats/SourceFingerprintTests.cs` (new, beside `DfpRoundTripTests.cs`)

**Interfaces:**
- Consumes: `DfpManifest.SourceFingerprint` (Task 8), the save order (Task 10).
- Produces: `Document.SourceFingerprint` (Contracts), consumed by Task 14.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Formats/SourceFingerprintTests.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The fingerprint on open (modder-adoption spec §3.2, D-MA6): file provenance read once from the .dfp,
// never part of a revision, dropped by a save that supplies none.
public sealed class SourceFingerprintTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDocumentAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(64, 64), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static string TempFile(string extension) => Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}{extension}");

    private static DfpSaveOptions Fingerprinting(string fingerprint) => new() { WriteFlattened = (_, _) => fingerprint };

    [Fact]
    public async Task AFingerprint_RoundTrips_ThroughSaveAndOpen()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string path = TempFile(".dfp");
        try
        {
            await engine.Documents.SaveAsync(doc, path, Fingerprinting("sha256:feed"), ct: Ct);

            Assert.Null(doc.SourceFingerprint);
            Assert.Equal("sha256:feed", (await engine.Documents.OpenDfpAsync(path, ct: Ct)).Document.SourceFingerprint);
            Assert.Equal("sha256:feed", (await engine.Documents.OpenAsync(path, ct: Ct)).Document.SourceFingerprint);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADocumentOpenedFromAnythingElse_HasNone()
    {
        await using var engine = NewEngine();
        var created = await NewDocumentAsync(engine);
        string plain = TempFile(".dfp");
        string png = TempFile(".png");
        try
        {
            await engine.Documents.SaveAsync(created, plain, ct: Ct);
            var size = new SizeI(8, 8);
            await File.WriteAllBytesAsync(png, PngBuilder.FromBgra8(SyntheticImage.Gradient(size.Width, size.Height), size), Ct);

            Assert.Null(created.SourceFingerprint);
            Assert.Null((await engine.Documents.OpenDfpAsync(plain, ct: Ct)).Document.SourceFingerprint);
            Assert.Null((await engine.Documents.OpenAsync(png, ct: Ct)).Document.SourceFingerprint);
        }
        finally
        {
            File.Delete(plain);
            File.Delete(png);
        }
    }

    [Fact]
    public async Task AReSaveWithoutACallback_DropsTheFingerprint()
    {
        await using var engine = NewEngine();
        var doc = await NewDocumentAsync(engine);
        string first = TempFile(".dfp");
        string second = TempFile(".dfp");
        try
        {
            await engine.Documents.SaveAsync(doc, first, Fingerprinting("fp-1"), ct: Ct);
            var reopened = (await engine.Documents.OpenDfpAsync(first, ct: Ct)).Document;
            Assert.Equal("fp-1", reopened.SourceFingerprint);

            await engine.Documents.SaveAsync(reopened, second, ct: Ct);

            Assert.Equal("fp-1", reopened.SourceFingerprint); // provenance of the file it came from, unchanged by a save
            Assert.Null((await engine.Documents.OpenDfpAsync(second, ct: Ct)).Document.SourceFingerprint);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }
}
```

- [ ] **Step 2: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `SourceFingerprint` on `Document`.

- [ ] **Step 3: Thread the fingerprint from the reader to the document**

In `src/Darkraise.Imaging/Documents/Document.cs`, replace the constructor

```csharp
    internal Document(
        EngineRuntime runtime,
        DocumentId id,
        DocumentRevision revision0,
        Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes = null,
        bool recoveredDirty = false
    )
    {
        _runtime = runtime;
        Id = id;
        _revisions = new RevisionChain(revision0, HighestUnknownNodeId(unknownNodes));
        History = new HistoryLog(this, recoveredDirty); // pins revision0 as the index -1 anchor
        UnknownNodes = unknownNodes;
    }
```

with

```csharp
    internal Document(
        EngineRuntime runtime,
        DocumentId id,
        DocumentRevision revision0,
        Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes = null,
        bool recoveredDirty = false,
        string? sourceFingerprint = null
    )
    {
        _runtime = runtime;
        Id = id;
        _revisions = new RevisionChain(revision0, HighestUnknownNodeId(unknownNodes));
        History = new HistoryLog(this, recoveredDirty); // pins revision0 as the index -1 anchor
        UnknownNodes = unknownNodes;
        SourceFingerprint = sourceFingerprint;
    }
```

In `src/Darkraise.Imaging/Documents/Document.Formats.cs`, after the `UnknownNodes` property, add:

```csharp

    /// <summary>
    /// The <c>sourceFingerprint</c> the .dfp this document was opened from carried (modder-adoption spec
    /// D-MA6), or null for a document opened from anything else. File provenance, not document state: set
    /// once at open, never part of a revision, never undone, and unchanged by a later save of this
    /// document (the file that save writes carries whatever that save's callback returned).
    /// </summary>
    public string? SourceFingerprint { get; }
```

In `src/Darkraise.Imaging/Formats/DocumentManager.Open.cs`, replace

```csharp
        internal async Task<Document> AdoptAsync(DocumentRevision revision, Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes)
        {
            Document? doc = null;
            try
            {
                doc = new Document(_runtime, DocumentId.New(), revision, unknownNodes);
```

with

```csharp
        internal async Task<Document> AdoptAsync(
            DocumentRevision revision,
            Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes,
            string? sourceFingerprint = null
        )
        {
            Document? doc = null;
            try
            {
                doc = new Document(_runtime, DocumentId.New(), revision, unknownNodes, sourceFingerprint: sourceFingerprint);
```

In `src/Darkraise.Imaging/Formats/Dfp/DfpReader.cs`, replace

```csharp
        var doc = await runtime.Documents.AdoptAsync(revision, sidecar).ConfigureAwait(false);
```

with

```csharp
        var doc = await runtime.Documents.AdoptAsync(revision, sidecar, manifest.SourceFingerprint).ConfigureAwait(false);
```

- [ ] **Step 4: Build and run**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Documents/Document.cs src/Darkraise.Imaging/Documents/Document.Formats.cs src/Darkraise.Imaging/Formats/DocumentManager.Open.cs src/Darkraise.Imaging/Formats/Dfp/DfpReader.cs tests/Darkraise.Imaging.Tests/Formats/SourceFingerprintTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
for c in Formats.SourceFingerprintTests Formats.DfpRoundTripTests Formats.PsdLayeredOpenTests Recovery.RelaunchTests Documents.DocumentRegistrationGuardTests; do
  timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.$c | grep -aE '^\s+(total|failed):' | tr '\n' ' '; echo " <- $c"
done
dotnet build-server shutdown
```

Expected: the filter prints nothing; `SourceFingerprintTests` `total: 3`, `failed: 0`; every other class `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Documents/Document.cs src/Darkraise.Imaging/Documents/Document.Formats.cs src/Darkraise.Imaging/Formats/DocumentManager.Open.cs src/Darkraise.Imaging/Formats/Dfp/DfpReader.cs tests/Darkraise.Imaging.Tests/Formats/SourceFingerprintTests.cs
git commit -m "feat(imaging): read the source fingerprint on open"
```

---

### Task 12: Add IExportPort.FlattenToRgba8Async

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Ports/IExportPort.cs`, `src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs`, `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeExportPort.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Ports/ExportPortTests.cs` (new)

**Interfaces:**
- Consumes: `FlattenedImage`, `ExportService.FlattenToRgba8` (Task 7).
- Produces: `IExportPort.FlattenToRgba8Async` and the fake's members (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Editor.Tests/Ports/ExportPortTests.cs`:

```csharp
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

// A host reaches a document's flattened pixels through its surface (modder-adoption spec §3.2).
public sealed class ExportPortTests
{
    [Fact]
    public async Task FlattenToRgba8Async_ReturnsThePixelsAnExportWrites()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var surface = document.Surface;

        var image = await surface.Export.FlattenToRgba8Async(ct);

        Assert.Equal(surface.CanvasSize, image.Size);
        Assert.Equal(image.Size.Width * image.Size.Height * 4, image.Rgba.Length);

        string png = Path.Combine(h.TempPath, "flatten.png");
        await surface.Export.ExportAsync(
            png,
            new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            ),
            null,
            ct
        );
        var exported = Png.Decode(png);
        Assert.Equal(image.Size.Width, exported.Width);
        Assert.Equal(image.Size.Height, exported.Height);
        Assert.Equal(BitDepth.Eight, exported.Depth);
        int mismatches = 0;
        for (int y = 0; y < exported.Height; y++)
        {
            for (int x = 0; x < exported.Width; x++)
            {
                for (int c = 0; c < 4; c++)
                {
                    byte want = c < exported.Channels ? exported.Data[(y * exported.Stride) + (x * exported.Channels) + c] : (byte)0xFF;
                    if (want != image.Rgba[(((y * exported.Width) + x) * 4) + c])
                        mismatches++;
                }
            }
        }
        Assert.Equal(0, mismatches);
        Assert.Empty(h.Errors);
    }

    [Fact]
    public async Task AnAlreadyCancelledToken_IsHonoured()
    {
        await using var h = new EditorTestHost();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => document.Surface.Export.FlattenToRgba8Async(cancelled.Token));
        Assert.False(document.Surface.IsDirty);
    }

    [Fact]
    public async Task TheFakePort_HandsOutWhatItWasGiven_AndCounts()
    {
        var port = new FakeExportPort { Flattened = new FlattenedImage(new SizeI(2, 1), new byte[8]) };

        var image = await port.FlattenToRgba8Async(TestContext.Current.CancellationToken);

        Assert.Same(port.Flattened, image);
        Assert.Equal(1, port.FlattenCalls);
        port.FlattenFailure = new InvalidOperationException("closed");
        await Assert.ThrowsAsync<InvalidOperationException>(() => port.FlattenToRgba8Async(TestContext.Current.CancellationToken));
        Assert.Equal(2, port.FlattenCalls);
    }
}
```

The adapter runs the flatten through `Task.Run`, so it never composites on the caller's thread; that is read from the code in Step 3 rather than asserted, since a thread-identity assertion over a pool continuation is racy.

- [ ] **Step 2: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `FlattenToRgba8Async`, `Flattened` and `FlattenCalls`.

- [ ] **Step 3: Add the port member, the adapter and the fake**

In `src/Darkraise.Imaging.Editor/Ports/IExportPort.cs`, replace

```csharp
    Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct);
}
```

with

```csharp
    Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct);

    /// <summary>
    /// The document's flattened picture as 8-bit straight RGBA in sRGB (modder-adoption spec §3.2): the
    /// same composite, colour conversion and depth reduction an export runs, over the current revision,
    /// off the calling thread. A host that keeps its own file format encodes from this.
    /// </summary>
    Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default);
}
```

In `src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs`, replace

```csharp
    public Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct) =>
        _service.EstimateSizeAsync(_document.CurrentRevision, settings, ct);
```

with

```csharp
    public Task<long> EstimateSizeAsync(ExportSettings settings, CancellationToken ct) =>
        _service.EstimateSizeAsync(_document.CurrentRevision, settings, ct);

    // Pinned for the flatten's whole duration: a command publishing meanwhile must not free the tiles the
    // composite is still reading. PinForComposite is the document's public pin.
    public Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default) =>
        Task.Run(
            () =>
            {
                using var pin = _document.PinForComposite();
                return _service.FlattenToRgba8(pin.Revision, ct);
            },
            ct
        );
```

In `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeExportPort.cs`, add `using Darkraise.Imaging.Primitives;` after `using Darkraise.Imaging.Formats.Export;`, and before the closing brace of the class add:

```csharp

    /// <summary>What <see cref="FlattenToRgba8Async"/> hands back: a 4×4 transparent picture unless a test sets one.</summary>
    public FlattenedImage Flattened { get; set; } = new(new SizeI(4, 4), new byte[4 * 4 * 4]);

    public int FlattenCalls { get; private set; }

    public Exception? FlattenFailure { get; set; }

    public Task<FlattenedImage> FlattenToRgba8Async(CancellationToken ct = default)
    {
        FlattenCalls++;
        return FlattenFailure is null ? Task.FromResult(Flattened) : Task.FromException<FlattenedImage>(FlattenFailure);
    }
```

- [ ] **Step 4: Build, run, build darkfoto**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging.Editor/Ports/IExportPort.cs src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeExportPort.cs tests/Darkraise.Imaging.Editor.Tests/Ports/ExportPortTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 600 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.Ports.ExportPortTests | grep -aE '^\s+(total|failed):|^failed '
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-namespace Darkraise.Imaging.Editor.Tests.Dialogs | grep -aE '^\s+(total|failed):'
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
dotnet build-server shutdown
cd C:/Repositories/Personal/darkraise-framework && dotnet build-server shutdown
```

Expected: both filters print nothing; `ExportPortTests` `total: 3`, `failed: 0`; the `Dialogs` namespace `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging.Editor/Ports/IExportPort.cs src/Darkraise.Imaging.Editor/Ports/ExportServiceAdapter.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeExportPort.cs tests/Darkraise.Imaging.Editor.Tests/Ports/ExportPortTests.cs
git commit -m "feat(editor): expose flattened pixels on the export port"
```

---

### Task 13: Add the IDocumentSavePort overload with options

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Ports/SavePorts.cs:50-58`, `src/Darkraise.Imaging.Editor/Ports/DocumentSaveAdapters.cs`, `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeSavePort.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs` (new, beside `SaveOutcomeTests.cs`)

**Interfaces:**
- Consumes: `DfpSaveOptions.WriteFlattened`, `SaveRefusedException` (Task 9), the save order (Task 10).
- Produces: the `IDocumentSavePort.SaveAsync` overload, `DocumentSavePort`'s mapping, `FakeSavePort.Options` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

// The editor's save port with options (modder-adoption spec §3.2): a flattened copy through the callback,
// and every way that copy can fail mapped to the outcome the shell shows, with the save point untouched.
public sealed class DocumentSavePortTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<EditorDocument> OpenDirtyAsync(EditorTestHost host)
    {
        var document = await host.OpenAsync(MinimalHostTests.Fixture());
        var result = await document.Surface.Edit.ExecuteAsync(new RenameLayerCommand(new LayerId(1), "Renamed"), Ct);
        Assert.True(result.Succeeded);
        Assert.True(document.Surface.IsDirty);
        return document;
    }

    private static DfpSaveOptions Writing(Func<FlattenedImage, CancellationToken, string?> write) => new() { WriteFlattened = write };

    [Fact]
    public async Task ASaveWithAFlattenedCopy_IsSaved_AndClearsTheDirtyFlag()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "with-copy.dfp");
        FlattenedImage? received = null;

        var outcome = await document.Surface.Save.SaveAsync(path, Writing((image, _) => { received = image; return "fp"; }), null, Ct);

        Assert.True(outcome.IsSaved);
        Assert.True(outcome.BytesWritten > 0);
        Assert.False(document.Surface.IsDirty);
        Assert.True(File.Exists(path));
        Assert.NotNull(received);
        Assert.Equal(document.Surface.CanvasSize, received!.Size);
        Assert.Equal("fp", (await h.Engine.Documents.OpenDfpAsync(path, ct: Ct)).Document.SourceFingerprint);
    }

    [Fact]
    public async Task ARefusedCallback_MapsToRefused_WithItsReason_AndLeavesTheDocumentDirty()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "refused.dfp");

        var outcome = await document.Surface.Save.SaveAsync(
            path,
            Writing((_, _) => throw new SaveRefusedException("Too large for the game.")),
            null,
            Ct
        );

        Assert.False(outcome.IsSaved);
        Assert.False(outcome.WasCancelled);
        Assert.Equal("Too large for the game.", outcome.RefusalReason);
        Assert.True(document.Surface.IsDirty);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task AnIOExceptionFromTheCallback_MapsToRefused()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "io.dfp");

        var outcome = await document.Surface.Save.SaveAsync(path, Writing((_, _) => throw new IOException("The disk is full.")), null, Ct);

        Assert.Equal("The disk is full.", outcome.RefusalReason);
        Assert.True(document.Surface.IsDirty);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ACancelledCallback_MapsToCancelled()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "cancelled.dfp");

        var outcome = await document.Surface.Save.SaveAsync(path, Writing((_, _) => throw new OperationCanceledException()), null, Ct);

        Assert.True(outcome.WasCancelled);
        Assert.False(outcome.IsSaved);
        Assert.Null(outcome.RefusalReason);
        Assert.True(document.Surface.IsDirty);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task AFailingDfpWrite_AfterTheCallbackSucceeded_MapsToRefused_AndLeavesTheDocumentDirty()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "read-only.dfp");
        int callbacks = 0;
        Assert.True((await document.Surface.Save.SaveAsync(path, null, Ct)).IsSaved);
        Assert.True((await document.Surface.Edit.ExecuteAsync(new RenameLayerCommand(new LayerId(1), "Again"), Ct)).Succeeded);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var outcome = await document.Surface.Save.SaveAsync(
                path,
                Writing(
                    (_, _) =>
                    {
                        callbacks++;
                        return "fp";
                    }
                ),
                null,
                Ct
            );

            Assert.Equal(1, callbacks);
            Assert.False(outcome.IsSaved);
            Assert.Contains("read-only", outcome.RefusalReason, StringComparison.Ordinal);
            Assert.True(document.Surface.IsDirty);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task ThePlainMember_StillWritesNoFingerprint()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "plain.dfp");

        var outcome = await document.Surface.Save.SaveAsync(path, null, Ct);

        Assert.True(outcome.IsSaved);
        Assert.Null((await h.Engine.Documents.OpenDfpAsync(path, ct: Ct)).Document.SourceFingerprint);
    }

    [Fact]
    public async Task TheFakePort_RecordsTheOptionsOfEveryCall()
    {
        var fake = new FakeSavePort();
        var options = Writing((_, _) => "fp");

        await fake.SaveAsync("a.dfp", null, Ct);
        var outcome = await fake.SaveAsync("b.dfp", options, null, Ct);

        Assert.Equal(new[] { "a.dfp", "b.dfp" }, fake.Saves);
        Assert.Equal(new DfpSaveOptions?[] { null, options }, fake.Options);
        Assert.True(outcome.IsSaved);
    }
}
```

- [ ] **Step 2: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors on the four-argument `SaveAsync` and `fake.Options`.

- [ ] **Step 3: Add the overload, the mapping and the fake's record**

In `src/Darkraise.Imaging.Editor/Ports/SavePorts.cs`, add `using Darkraise.Imaging.Formats.Dfp;` after `using Darkraise.Imaging.Documents;`, and replace

```csharp
    Task<SaveOutcome> SaveAsync(string path, IProgress<OperationProgress>? progress = null, CancellationToken ct = default);
}
```

with

```csharp
    Task<SaveOutcome> SaveAsync(string path, IProgress<OperationProgress>? progress = null, CancellationToken ct = default);

    /// <summary>
    /// The same save with <paramref name="options"/> (modder-adoption spec §3.2): a flattened copy
    /// through <see cref="DfpSaveOptions.WriteFlattened"/>, and its fingerprint in the manifest. A
    /// <see cref="SaveRefusedException"/> from the callback is <see cref="SaveOutcome.Refused"/>, an
    /// <see cref="IOException"/> likewise, and a cancellation is <see cref="SaveOutcome.Cancelled"/>;
    /// the save point does not move on any of them. No parameter is optional, so a call with a null
    /// second argument still reaches the member above.
    /// </summary>
    Task<SaveOutcome> SaveAsync(string path, DfpSaveOptions options, IProgress<OperationProgress>? progress, CancellationToken ct);
}
```

Replace the whole of `src/Darkraise.Imaging.Editor/Ports/DocumentSaveAdapters.cs` with:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps <c>DocumentManager.SaveAsync</c> (Formats/DocumentManager.Save.cs:14). The one place a save
/// fault becomes a message a person can act on.
/// </summary>
public sealed class DocumentSavePort(DocumentManager manager, Document document) : IDocumentSavePort
{
    private readonly DocumentManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));
    private readonly Document _document = document ?? throw new ArgumentNullException(nameof(document));

    public Task<SaveOutcome> SaveAsync(string path, IProgress<OperationProgress>? progress = null, CancellationToken ct = default) =>
        SaveCoreAsync(path, options: null, progress, ct);

    public Task<SaveOutcome> SaveAsync(string path, DfpSaveOptions options, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        return SaveCoreAsync(path, options, progress, ct);
    }

    private async Task<SaveOutcome> SaveCoreAsync(
        string path,
        DfpSaveOptions? options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var result = await _manager.SaveAsync(_document, path, options, progress, ct).ConfigureAwait(true);
            return SaveOutcome.Saved(result.BytesWritten);
        }
        catch (OperationCanceledException)
        {
            // Deliberately NOT a refusal: see SaveOutcome's remarks.
            return SaveOutcome.Cancelled();
        }
        catch (SaveRefusedException ex)
        {
            // The host's own WriteFlattened callback declined, with the message it chose (D-MA10).
            return SaveOutcome.Refused(ex.Message);
        }
        catch (IOException ex)
        {
            return SaveOutcome.Refused(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return SaveOutcome.Refused(ex.Message);
        }
        catch (FileFormatException ex)
        {
            return SaveOutcome.Refused(ex.Message);
        }
        // Every other exception propagates. The catches name their types rather than a common base for
        // the reason DocumentPaintAdapters.cs:34-38 records: an unrelated engine fault must surface as
        // a defect instead of being downgraded to a dismissable message.
    }
}
```

Replace the whole of `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeSavePort.cs` with:

```csharp
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeSavePort : IDocumentSavePort
{
    public List<string> Saves { get; } = [];
    public List<IProgress<OperationProgress>?> Progress { get; } = [];

    /// <summary>One entry per call: the options the caller passed, or null for the member without them.</summary>
    public List<DfpSaveOptions?> Options { get; } = [];

    public SaveOutcome Result { get; set; } = SaveOutcome.Saved(1024);

    /// <summary>
    /// Full control over timing — a test proving the in-flight guard needs a save that has not finished
    /// yet. Takes priority over <see cref="Result"/>.
    /// </summary>
    public Func<string, CancellationToken, Task<SaveOutcome>>? Behavior { get; set; }

    public Task<SaveOutcome> SaveAsync(string path, IProgress<OperationProgress>? progress = null, CancellationToken ct = default) =>
        Record(path, null, progress, ct);

    public Task<SaveOutcome> SaveAsync(string path, DfpSaveOptions options, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        Record(path, options, progress, ct);

    private Task<SaveOutcome> Record(string path, DfpSaveOptions? options, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        Saves.Add(path);
        Progress.Add(progress);
        Options.Add(options);
        return Behavior is { } behavior ? behavior(path, ct) : Task.FromResult(Result);
    }
}
```

- [ ] **Step 4: Build, run, build darkfoto**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging.Editor/Ports/SavePorts.cs src/Darkraise.Imaging.Editor/Ports/DocumentSaveAdapters.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeSavePort.cs tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.Ports.DocumentSavePortTests | grep -aE '^\s+(total|failed):|^failed '
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.MinimalHostTests | grep -aE '^\s+(total|failed):'
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 1800 tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --filter-namespace Darkfoto.App.Tests.Shell | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
cd C:/Repositories/Personal/darkraise-framework && dotnet build-server shutdown
```

Expected: both filters print nothing (darkfoto's `SaveAsync(path, null, ct)` calls still compile); `DocumentSavePortTests` `total: 7`, `failed: 0`; `MinimalHostTests` `failed: 0`; darkfoto's `Shell` namespace `failed: 0` (apply Global Constraints' two known exceptions).

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging.Editor/Ports/SavePorts.cs src/Darkraise.Imaging.Editor/Ports/DocumentSaveAdapters.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeSavePort.cs tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs
git commit -m "feat(editor): save with options through the port"
```

---

### Task 14: Expose SourceFingerprint on the surface and the editor document

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Ports/IDocumentSurface.cs`, `src/Darkraise.Imaging.Editor/Ports/EngineAdapters.cs:142-148`, `src/Darkraise.Imaging.Editor/Canvas/EditorDocument.cs:52-72`, `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentSurface.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/EditorDocumentTests.cs`, `tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs`

**Interfaces:**
- Consumes: `Document.SourceFingerprint` (Task 11), the save port overload (Task 13).
- Produces: `IDocumentSurface.SourceFingerprint`, `EditorDocument.SourceFingerprint` (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

At the end of the class in `tests/Darkraise.Imaging.Editor.Tests/Canvas/EditorDocumentTests.cs`, add:

```csharp

    [Fact]
    public void SourceFingerprint_ComesFromTheSurface()
    {
        Assert.Null(New(new FakeDocumentSurface()).SourceFingerprint);
        Assert.Equal("fp", New(new FakeDocumentSurface { SourceFingerprint = "fp" }).SourceFingerprint);
    }
```

At the end of the class in `tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs`, add:

```csharp

    // A host opens a sidecar through the open port and builds its EditorDocument over the game file's
    // path (spec §3.2): the fingerprint reaches it through the surface, and the path is whatever it says.
    [Fact]
    public async Task AReopenedSidecar_ExposesItsFingerprint_ThroughTheSurface_WhateverPathTheHostGivesIt()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        Assert.Null(document.SourceFingerprint);
        string sidecar = Path.Combine(h.TempPath, "texture.tex.dfp");
        Assert.True((await document.Surface.Save.SaveAsync(sidecar, Writing((_, _) => "sha256:game"), null, Ct)).IsSaved);

        var reopened = await h.OpenAsync(sidecar);
        var overGameFile = new EditorDocument(reopened.Surface, "texture.tex", Path.Combine(h.TempPath, "texture.tex"), null, a => a());

        Assert.Equal("sha256:game", reopened.Surface.SourceFingerprint);
        Assert.Equal("sha256:game", reopened.SourceFingerprint);
        Assert.Equal("sha256:game", overGameFile.SourceFingerprint);
        Assert.Equal(Path.Combine(h.TempPath, "texture.tex"), overGameFile.FilePath);
    }
```

`overGameFile` is a second `EditorDocument` over the same surface and is deliberately not disposed: the host's `reopened` owns the close, and a second dispose would close the surface twice.

- [ ] **Step 2: Run both classes to see them fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `SourceFingerprint`.

- [ ] **Step 3: Add the member on the surface, the adapter, the fake and the editor document**

In `src/Darkraise.Imaging.Editor/Ports/IDocumentSurface.cs`, replace

```csharp
    /// <summary>Doc 11's saved-marker state, from HistoryLog.IsDirty (History/HistoryLog.cs:130).</summary>
    bool IsDirty { get; }
```

with

```csharp
    /// <summary>Doc 11's saved-marker state, from HistoryLog.IsDirty (History/HistoryLog.cs:130).</summary>
    bool IsDirty { get; }

    /// <summary>
    /// The <c>sourceFingerprint</c> the .dfp this document was opened from carried (modder-adoption spec
    /// D-MA6), or null. File provenance, not document state: fixed at open, never undone. A host that
    /// keeps a flattened copy beside the .dfp compares it with that copy before trusting the layers.
    /// </summary>
    string? SourceFingerprint { get; }
```

In `src/Darkraise.Imaging.Editor/Ports/EngineAdapters.cs`, replace

```csharp
    public bool IsDirty => _document.History.IsDirty;
```

with

```csharp
    public bool IsDirty => _document.History.IsDirty;
    public string? SourceFingerprint => _document.SourceFingerprint;
```

In `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentSurface.cs`, replace

```csharp
    public bool IsDirty { get; set; }
```

with

```csharp
    public bool IsDirty { get; set; }
    public string? SourceFingerprint { get; set; }
```

In `src/Darkraise.Imaging.Editor/Canvas/EditorDocument.cs`, replace

```csharp
    /// <summary>Doc 16 seam S8: stored in v1, consumed by Library mode in v2.</summary>
    public SourceContext? Source { get; }
```

with

```csharp
    /// <summary>Doc 16 seam S8: stored in v1, consumed by Library mode in v2.</summary>
    public SourceContext? Source { get; }

    /// <summary>
    /// The fingerprint of the file the surface was read from (modder-adoption spec D-MA6), or null.
    /// Independent of <see cref="FilePath"/>, which a host may point at another file, such as the game
    /// file a .dfp sidecar belongs to.
    /// </summary>
    public string? SourceFingerprint => Surface.SourceFingerprint;
```

- [ ] **Step 4: Build, run, build darkfoto**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging.Editor/Ports/IDocumentSurface.cs src/Darkraise.Imaging.Editor/Ports/EngineAdapters.cs src/Darkraise.Imaging.Editor/Canvas/EditorDocument.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentSurface.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/EditorDocumentTests.cs tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Editor.Tests/Darkraise.Imaging.Editor.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.Canvas.EditorDocumentTests | grep -aE '^\s+(total|failed):'
timeout 900 tests/Darkraise.Imaging.Editor.Tests/bin/Release/net10.0-windows/Darkraise.Imaging.Editor.Tests.exe --filter-class Darkraise.Imaging.Editor.Tests.Ports.DocumentSavePortTests | grep -aE '^\s+(total|failed):|^failed '
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
dotnet build-server shutdown
cd C:/Repositories/Personal/darkraise-framework && dotnet build-server shutdown
```

Expected: both filters print nothing; `EditorDocumentTests` `failed: 0`, and `--list-tests` on it lists the test Step 1 added; `DocumentSavePortTests` `total: 8`, `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging.Editor/Ports/IDocumentSurface.cs src/Darkraise.Imaging.Editor/Ports/EngineAdapters.cs src/Darkraise.Imaging.Editor/Canvas/EditorDocument.cs tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeDocumentSurface.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/EditorDocumentTests.cs tests/Darkraise.Imaging.Editor.Tests/Ports/DocumentSavePortTests.cs
git commit -m "feat(editor): surface the source fingerprint"
```

---

### Task 15: Make recovery switchable with RecoveryOptions.Enabled

**Files:**
- Modify: `src/Darkraise.Imaging/Recovery/RecoveryManager.cs:11-17,61-66,122-136,141-161,169-179,257-273,276,282-290,297-300`
- Test: `tests/Darkraise.Imaging.Tests/Recovery/RecoveryDisabledTests.cs` (new, beside `AutosaveTests.cs`)

**Interfaces:**
- Consumes: nothing.
- Produces: `RecoveryOptions.Enabled` and its contract (Contracts).

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3

D-MA13: the modder offers no recovery prompt, so its snapshots would be pure cost, and with recovery off a test engine locks no session directory.

- [ ] **Step 1: Write the failing tests**

`tests/Darkraise.Imaging.Tests/Recovery/RecoveryDisabledTests.cs`:

```csharp
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect — the minimal edit that
// makes a document dirty, mirroring the helper of the same name in AutosaveTests.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// RecoveryOptions.Enabled = false (modder-adoption spec D-MA13): no session directory, no lock, no store,
// no snapshot, no autosave timer; saves still complete; close and dispose still return.
public sealed class RecoveryDisabledTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(string recDir, bool enabled) =>
        EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir, Enabled = enabled },
            }
        );

    private static async Task<Document> DirtyDocumentAsync(EngineRuntime e)
    {
        var doc = await e.Documents.CreateAsync(new SizeI(256, 256), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        Assert.True(doc.History.IsDirty);
        return doc;
    }

    [Fact]
    public void Recovery_IsOnByDefault() => Assert.True(new RecoveryOptions().Enabled);

    [Fact]
    public async Task WithRecoveryOff_TheEngineCreatesNoSessionDirectory_TakesNoSnapshot_AndRunsNoTimer()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-off-").FullName;
        await using var e = NewEngine(recDir, enabled: false);
        var doc = await DirtyDocumentAsync(e);

        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);
        await e.Recovery.TickAsync(Ct);
        e.Recovery.NotifySaved(doc.Id, 0);

        Assert.False(Directory.Exists(Path.Combine(recDir, e.SessionId)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(recDir));
        Assert.Equal(-1, e.Recovery.HeadGeneration(doc.Id));
        Assert.False(RecoveryProbe.TryFindStoreDirectory(recDir, doc.Id, out _));
        Assert.False(e.Recovery.HasAutosaveSchedulerForTests);
        Assert.Empty(await e.Recovery.ScanAsync(Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => e.Recovery.DiscardAsync(new RecoveryCandidateId(doc.Id.Value), Ct));
    }

    [Fact]
    public async Task WithRecoveryOff_ASave_StillCompletes_AndLeavesTheDirectoryEmpty()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-off-").FullName;
        await using var e = NewEngine(recDir, enabled: false);
        var doc = await DirtyDocumentAsync(e);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-off-{Guid.NewGuid():N}.dfp");
        try
        {
            var result = await e.Documents.SaveAsync(doc, path, ct: Ct);

            Assert.True(result.BytesWritten > 0 && File.Exists(path));
            Assert.False(doc.History.IsDirty);
            Assert.Empty(Directory.EnumerateFileSystemEntries(recDir));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WithRecoveryOff_CloseAndDispose_DoNotWedge()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-off-").FullName;
        var e = NewEngine(recDir, enabled: false);
        var doc = await DirtyDocumentAsync(e);

        await e.Documents.CloseAsync(doc.Id).WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await e.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);

        Assert.Empty(Directory.EnumerateFileSystemEntries(recDir));
    }

    [Fact]
    public async Task WithRecoveryOn_TheDefault_TheSessionIsLockedAndScheduled_AsBefore()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-on-").FullName;
        await using var e = NewEngine(recDir, enabled: true);
        var doc = await DirtyDocumentAsync(e);

        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);

        Assert.True(File.Exists(Path.Combine(recDir, e.SessionId, "session.lock")));
        Assert.True(e.Recovery.HasAutosaveSchedulerForTests);
        Assert.True(RecoveryProbe.TryFindStoreDirectory(recDir, doc.Id, out _));
        Assert.True(e.Recovery.HeadGeneration(doc.Id) >= 0);
    }
}
```

- [ ] **Step 2: Run the class to see it fail**

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E "error CS" | awk '!s[$0]++' | head -3
```

Expected: errors naming `Enabled` and `HasAutosaveSchedulerForTests`.

- [ ] **Step 3: Make the manager switchable**

In `src/Darkraise.Imaging/Recovery/RecoveryManager.cs`, replace

```csharp
public sealed record RecoveryOptions
{
    public TimeSpan AutosaveInterval { get; init; } = TimeSpan.FromMinutes(5); // FR-UI-12
```

with

```csharp
public sealed record RecoveryOptions
{
    // D-MA13: a host that offers no recovery prompt turns it off. False creates no recovery store, takes no
    // snapshot, locks no session directory and runs no autosave timer; saves are unaffected.
    public bool Enabled { get; init; } = true;
    public TimeSpan AutosaveInterval { get; init; } = TimeSpan.FromMinutes(5); // FR-UI-12
```

Replace the four fields

```csharp
    private readonly string _recoveryRoot;
    private readonly string _sessionRoot;
    private readonly Recovery.SessionLock _sessionLock;
    private readonly Recovery.AutosaveScheduler _scheduler;
```

with

```csharp
    private readonly string _recoveryRoot;
    private readonly string _sessionRoot;
    private readonly bool _enabled;
    private readonly Recovery.SessionLock? _sessionLock; // null while recovery is off (D-MA13)
    private readonly Recovery.AutosaveScheduler? _scheduler; // likewise
```

Replace the constructor with:

```csharp
    internal RecoveryManager(EngineRuntime runtime, RecoveryOptions options)
    {
        _runtime = runtime;
        _enabled = options.Enabled;
        _recoveryRoot = ResolveBaseDirectory(options.RecoveryDirectory, runtime.ApplicationName);
        _sessionRoot = Path.Combine(_recoveryRoot, runtime.SessionId);
        if (!_enabled)
            return; // D-MA13: nothing on disk, nothing scheduled; every write below is a no-op
        // Created and locked eagerly (not lazily on first snapshot, unlike the per-document stores below):
        // a session with zero dirty documents must still read as ALIVE for as long as it runs, and
        // ScanAsync's liveness probe (doc 11 §Recovery-on-relaunch flow step 1) has nothing else to check.
        Directory.CreateDirectory(_sessionRoot);
        _sessionLock = Recovery.SessionLock.Acquire(Path.Combine(_sessionRoot, "session.lock"));
        _scheduler = new Recovery.AutosaveScheduler(this, runtime.Documents, options.AutosaveInterval);
        runtime.Documents.Changed += OnDocumentLifecycleChanged;
    }

    internal bool HasAutosaveSchedulerForTests => _scheduler is not null;
```

In `NotifySaved`, replace the first line of the lambda body

```csharp
            if (_closing.ContainsKey(id))
                return;
            object gate = GateFor(id);
```

with

```csharp
            if (!_enabled || _closing.ContainsKey(id))
                return;
            object gate = GateFor(id);
```

Replace `ScanAsync`:

```csharp
    public Task<IReadOnlyList<RecoveryCandidate>> ScanAsync(CancellationToken ct = default) =>
        _enabled
            ? RunBackground<IReadOnlyList<RecoveryCandidate>>(() => ScanCore(ct), ct)
            : Task.FromResult<IReadOnlyList<RecoveryCandidate>>([]);
```

In `ResolveStore`, replace

```csharp
        string docDirName = id.Value.ToString("N");
        if (Directory.Exists(_recoveryRoot))
```

with

```csharp
        if (!_enabled)
            throw new InvalidOperationException("Recovery is disabled on this engine.");
        string docDirName = id.Value.ToString("N");
        if (Directory.Exists(_recoveryRoot))
```

Replace `TickAsync`:

```csharp
    internal Task TickAsync(CancellationToken ct = default) => _scheduler?.TickAsync(ct) ?? Task.CompletedTask;
```

Replace `Shutdown`:

```csharp
    internal void Shutdown()
    {
        _runtime.Documents.Changed -= OnDocumentLifecycleChanged;
        _scheduler?.Dispose();
        var remaining = new List<DocumentId>(_lastSnapshotted.Keys);
        foreach (var id in remaining)
            ReleaseDocumentState(id);
        _sessionLock?.Dispose(); // released last: this session now reads as dead to a later ScanAsync
    }
```

In `SnapshotCore`, replace the first guard

```csharp
        if (_closing.ContainsKey(id))
            return; // closing: never START a snapshot, and never re-create state a close already removed
```

with

```csharp
        if (!_enabled || _closing.ContainsKey(id))
            return; // off, or closing: never START a snapshot, and never re-create state a close already removed
```

- [ ] **Step 4: Build and run the recovery namespace and the save classes**

```bash
cd C:/Repositories/Personal/darkraise-framework
csharpier format src/Darkraise.Imaging/Recovery/RecoveryManager.cs tests/Darkraise.Imaging.Tests/Recovery/RecoveryDisabledTests.cs
timeout 1200 dotnet build tests/Darkraise.Imaging.Tests/Darkraise.Imaging.Tests.csproj -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
timeout 1800 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-namespace Darkraise.Imaging.Tests.Recovery | grep -aE '^\s+(total|failed):|^failed '
timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-namespace Darkraise.Imaging.Tests.Runtime | grep -aE '^\s+(total|failed):'
timeout 900 tests/Darkraise.Imaging.Tests/bin/Release/net10.0/Darkraise.Imaging.Tests.exe --filter-class Darkraise.Imaging.Tests.Formats.AtomicSaveTests | grep -aE '^\s+(total|failed):'
dotnet build-server shutdown
```

Expected: the filter prints nothing; `Recovery` `failed: 0`, and `--list-tests` on it lists the five tests Step 1 added; `Runtime` and `AtomicSaveTests` `failed: 0`.

- [ ] **Step 5: Commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add src/Darkraise.Imaging/Recovery/RecoveryManager.cs tests/Darkraise.Imaging.Tests/Recovery/RecoveryDisabledTests.cs
git commit -m "feat(imaging): let a host turn recovery off"
```

---

### Task 16: Document the 3a-1 API

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/README.md`, `CHANGELOG.md` (`[Unreleased]` → `Added`)

**Interfaces:**
- Consumes: every API of Tasks 3 to 15.
- Produces: nothing later tasks consume.

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

- [ ] **Step 1: The editor README**

In `src/Darkraise.Imaging.Editor/README.md`, replace the line

```
var engine = EngineRuntime.Create(new EngineOptions());
```

with

```
var engine = EngineRuntime.Create(new EngineOptions
{
    Codecs = [new MyFormatCodecPlugin()],        // optional: the host's own formats (see below)
    Recovery = new RecoveryOptions { Enabled = false }, // optional: no autosave, no recovery store
});
```

and append at the end of the file:

````markdown

## A host's own file formats

A codec plug-in for a format the engine does not know sets `Format` to `FileFormat.Plugin`, overrides
`FormatId` with a short lower-case id (`"gi"`, `"ktex"`, never the name of a format the engine knows) and
overrides `Probe(header, extension)`: `header` is the file's leading bytes (at most 16) and `extension` the
path's extension in lower case with its dot, so a weak signature can lean on the extension. The registry asks
such plug-ins, in registration order, only after every built-in signature has missed; the catalogue lists each
one as its own `Plugin` row with its `PluginId`, and the open path decodes through the plug-in the probe named.
A plug-in for a named format (`FileFormat.WebP`) needs neither override.

```csharp
public sealed class GiCodecPlugin : IImageCodecPlugin
{
    public FileFormat Format => FileFormat.Plugin;
    public string FormatId => "gi";
    public ImmutableArray<string> Extensions { get; } = [".gi"];
    public bool AdvertisesEncode => false;
    public bool Probe(ReadOnlySpan<byte> header, string extension) =>
        header.StartsWith("gi\0\0"u8) && extension == ".gi";
    public void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct) { /* decode into the sink as BGRA8 */ }
}
```

## Flattened pixels, and a save that writes a flattened copy

`surface.Export.FlattenToRgba8Async()` returns a `FlattenedImage(SizeI Size, byte[] Rgba)`: the document's
flattened picture as 8-bit straight RGBA in sRGB, through the same composite, colour and depth steps an export
runs, off the UI thread. A host that keeps its own file format encodes from it.

A host whose file is not a `.dfp` saves the layers in a `.dfp` beside it and the flattened picture in its own
file, in one save:

```csharp
var outcome = await surface.Save.SaveAsync(
    "texture.tex.dfp",
    new DfpSaveOptions
    {
        WriteFlattened = (image, ct) =>
        {
            byte[] encoded = MyEncoder.Encode(image);            // runs on the engine worker that runs the save
            if (encoded.Length > MyLimit)
                throw new SaveRefusedException("The texture is too large for the game."); // the save point stays
            WriteAllBytesAtomic("texture.tex", encoded);
            return Convert.ToHexString(SHA256.HashData(encoded)); // stored in the .dfp manifest as sourceFingerprint
        },
    },
    progress,
    ct
);
```

The callback runs after the revision is pinned and before the `.dfp` is written, so an edit that lands
meanwhile is in neither file and leaves the document dirty. It must not wait on the UI thread: ask any question
(a lossy encoding, layers being flattened) before calling `SaveAsync`. A `SaveRefusedException` or an
`IOException` from the callback is `SaveOutcome.Refused` with its message, a cancellation is
`SaveOutcome.Cancelled`, and the save point moves only after both writes succeed.

On open, the fingerprint the `.dfp` carries is `surface.SourceFingerprint` (and `EditorDocument.SourceFingerprint`);
a document opened from anything but such a `.dfp` has null, and a save with no callback writes none. A host
opens the `.dfp` through `IDocumentOpenPort` and may build its `EditorDocument` with `FilePath` set to the game
file: nothing in the editor assumes `FilePath` names the file the surface was read from.

## Recovery off

`new RecoveryOptions { Enabled = false }` on the `EngineOptions`: the engine creates no recovery store, locks no
session directory, takes no snapshot and runs no autosave timer. Saves are unaffected; `ScanAsync` returns
nothing.
````

- [ ] **Step 2: The framework changelog**

In `CHANGELOG.md`, under `## [Unreleased]` → `### Added`, directly after the line `` - `tools/test-imaging.sh --project editor` runs the editor's suite shard by shard. ``, add:

```markdown
- `Darkraise.Imaging` codec plug-ins can own a format of their own: `FileFormat.Plugin`,
  `IImageCodecPlugin.FormatId` and `IImageCodecPlugin.Probe(header, extension)` (default interface members,
  so an existing plug-in compiles unchanged), `ProbeResult.PluginId` and `CodecDescriptor.PluginId`. The
  probe asks such plug-ins, in registration order, only after every built-in signature has missed.
- `ExportService.FlattenToRgba8` and `IExportPort.FlattenToRgba8Async`: a document's flattened picture as
  8-bit straight RGBA in sRGB (`FlattenedImage`), through the same composite, colour and depth steps an
  export runs.
- `DfpSaveOptions.WriteFlattened`: a save writes a host's flattened copy on the engine worker before the
  `.dfp`, and the manifest's new optional `sourceFingerprint` field records what the callback returns;
  `SaveRefusedException` refuses the save with a message; `IDocumentSavePort.SaveAsync(path, options,
  progress, ct)` carries the options and maps the refusal to `SaveOutcome.Refused`. The fingerprint reads
  back as `Document.SourceFingerprint`, `IDocumentSurface.SourceFingerprint` and
  `EditorDocument.SourceFingerprint`; a save with no callback writes none.
- `RecoveryOptions.Enabled` (default true): off, an engine creates no recovery store, locks no session
  directory, takes no snapshot and runs no autosave timer.
```

- [ ] **Step 3: Check and commit**

```bash
cd C:/Repositories/Personal/darkraise-framework
grep -c "FlattenToRgba8Async\|RecoveryOptions.Enabled\|SaveRefusedException\|FileFormat.Plugin" src/Darkraise.Imaging.Editor/README.md CHANGELOG.md
git add src/Darkraise.Imaging.Editor/README.md CHANGELOG.md
git commit -m "docs(imaging): describe the second-host seams"
```

Expected: both counts are at least 4.

---

### Task 17: Phase 3a-1 checkpoint

**Files:**
- Create: `docs/superpowers/notes/2026-10-07-imaging-3a1-checkpoint.md`

**Interfaces:**
- Consumes: everything above and Task 1's `T/baseline.md`.
- Produces: the phase checkpoint.

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 1 = 4

- [ ] **Step 1: The Part A rule and formatting**

```bash
cd C:/Repositories/Personal/darkraise-framework
git diff --stat master -- src/Darkraise src/Darkraise.Win32UI
git diff --stat master -- src tests
csharpier check src/Darkraise.Imaging src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Tests tests/Darkraise.Imaging.Editor.Testing tests/Darkraise.Imaging.Editor.Tests
git status --short -- src tests tools
```

Expected: the first stat prints nothing; the second lists only files under `src/Darkraise.Imaging`, `src/Darkraise.Imaging.Editor` and the three test projects; csharpier reports no unformatted file; the status prints nothing.

- [ ] **Step 2: The framework's suites**

Each as a background task, one at a time:

```bash
cd C:/Repositories/Personal/darkraise-framework
timeout 3900 bash tools/test.sh --timeout 3600 2>&1 | tail -5
timeout 7200 bash tools/test-imaging.sh 2>&1 | tail -32
timeout 1800 bash tools/test-imaging.sh --project editor 2>&1 | tail -14
```

Expected, against `T/baseline.md`: `Darkraise.Tests` unchanged (this plan touches nothing it tests); the imaging run `exit 0` apart from exactly the font-golden failures the baseline showed, with a total higher than the baseline's by this plan's new tests (Tasks 2 to 11 and 15: 1 + 2 + 10 + 9 + 1 + 5 + 2 + 9 + 3 + 5 = 47 test cases, counting theory rows); the editor run `exit 0`, 11 shards, with a total higher than the baseline's 1,890 by this plan's 1 + 3 + 8 + 1 = 13. A failure outside those is a finding: stop and report it. If `ExportGoldenTests` reports a skip, Windows updated since Task 2: confirm `git diff master -- src/Darkraise.Imaging/Formats/Export/ExportService.cs | grep '^-' | grep -v '^---'` prints nothing, re-record with `DARKRAISE_IMAGING_EXPORT_GOLDENS=record` as Task 2 Step 3 does, commit the JSON as `test(imaging): re-record export goldens`, and say so in the note.

- [ ] **Step 3: darkfoto's suites, gates and GuiVerify**

```bash
cd C:/Repositories/Personal/darkfoto
timeout 1500 dotnet build darkfoto.sln -c Release -v q -nologo 2>&1 | grep -E ": (error|warning) " | grep -vE "[\\/]src[\\/]Darkraise(\.Win32UI|\.WpfEx)?[\\/]" | awk '!s[$0]++'
tests/Darkfoto.App.Tests/bin/Release/net10.0-windows/Darkfoto.App.Tests.exe --list-tests | grep -cE '^\s+Darkfoto\.'
bash C:/Users/Darkraise/AppData/Local/Temp/imaging-3a1/app-sequence.sh
timeout 900 tests/Darkfoto.Engine.Native.Tests/bin/Release/net10.0/Darkfoto.Engine.Native.Tests.exe | grep -aE '^\s+(total|failed|skipped):'
timeout 900 tests/Darkfoto.Verification.Tests/bin/Release/net10.0/Darkfoto.Verification.Tests.exe | grep -aE '^\s+(total|failed):'
pwsh build/verify-format.ps1; pwsh build/verify-register.ps1; pwsh build/verify-licenses.ps1; pwsh build/verify-startup-path.ps1; pwsh build/verify-tolerances.ps1
timeout 1800 pwsh build/verify-aot.ps1 2>&1 | tail -5
timeout 1800 tests/Darkfoto.GuiVerify/bin/Release/net10.0-windows/Darkfoto.GuiVerify.exe | tail -3
git status --short | grep -v '^D  .claude/'
dotnet build-server shutdown
```

Expected: the build filter prints nothing; `1110`; the sequence green as Global Constraints defines it; Native `total: 29`, `failed: 0`, `skipped: 1`; Verification `total: 53`, `failed: 0`; every gate passes (`verify-aot.ps1` publishes and smokes the app with this branch's engine and editor); GuiVerify `57/57 passed, 0 failed`, exit 0 (nothing else running); the darkfoto status prints nothing (no darkfoto change was needed).

- [ ] **Step 4: Clear processes and build servers**

```bash
cd C:/Repositories/Personal/darkraise-framework && dotnet build-server shutdown
pwsh -NoProfile -Command "Get-Process testhost,Darkraise.Imaging.Tests,Darkraise.Imaging.Editor.Tests,Darkfoto.App.Tests,Darkfoto.Engine.Native.Tests,Darkfoto.Verification.Tests,Darkfoto.GuiVerify,dfverify,Darkfoto.App -ErrorAction SilentlyContinue | Select-Object Id,Name"
```

Expected: no process listed (kill only ones this plan started).

- [ ] **Step 5: The record**

Create `docs/superpowers/notes/2026-10-07-imaging-3a1-checkpoint.md` in the shape of `2026-10-07-imaging-2b-checkpoint.md`: a heading and a one-paragraph summary naming this plan and the spec sections it covers (§3.1, §3.2, D-MA13); a `## Heads` table (framework branch and head; the baseline `master` head; darkfoto `main` at `db72bad4`, unchanged) and the list of this branch's commits; a `## Results` table with every row of Steps 1 to 4 against `T/baseline.md` (the Part A diff, csharpier, the three framework suites with their totals and any font-golden failures, darkfoto build, App list and sequence, Native, Verification, the five gates, GuiVerify, the process check); a `## What darkfoto needed` paragraph stating no darkfoto commit was made and why (Global Constraints); and a `## Deferred to 3a-2` list: the Open/Place dialog filters finding (Assumptions), the timing allowance, and register rows 3 and 31.

- [ ] **Step 6: Commit the record**

```bash
cd C:/Repositories/Personal/darkraise-framework
git add -f docs/superpowers/notes/2026-10-07-imaging-3a1-checkpoint.md
git commit -m "docs(imaging): record phase 3a-1"
git log --oneline master..HEAD
```

Expected: the log lists this plan's commits (Tasks 2 to 17), newest first. The branch stays as it is: the owner merges and pushes.
