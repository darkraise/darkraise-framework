# Spec 4 (portable Imaging) — Fable adversarial review, 2026-10-09

Reviewer: Fable 5.1 (read-only), against framework `master` @ c06b8c35, darkfoto `main`, modder `master`, and the
.NET runtime sources (`FileSystem.Unix.cs`, `SafeFileHandle.Unix.cs`, `Interop.IOErrors.cs`). Verdict: the owner
rulings hold against the code; three majors and ten minors, all fixable in spec text. Spec §13 records the
disposition of each.

## Major

- **M1, §3.1/§3.4.** `IRasterSink` (`Formats/IRasterSink.cs:10-18`) has only `Begin(size, format)` and top-down
  `WriteRows`; `TileRasterSink.Complete` hard-codes `ExifOrientation: 1` (`Formats/Ingest/TileRasterSink.cs:91`).
  Today's orientation bake is `SurfaceIngest.WriteBandOriented` (internal) inside `WicDecoder.Ingest`
  (`WicDecoder.cs:151-165`). A Win32UI backend writing through the public sink cannot transpose per band, so it
  would materialise and permute the whole image: the copy §3.1 forbids. Fix: `Begin` gains an orientation
  parameter; `TileRasterSink` applies `WriteBandOriented`; the `DocumentLimits` check is the sink's
  (`TileRasterSink.cs:33`), so the backend calls `Begin` before renting its band buffer.
- **M2, §5/§6.** `Darkraise.Imaging.Testing` and `Darkraise.Imaging.Benchmarks` are `net10.0`; a `net10.0` project
  cannot reference `net10.0-windows` Win32UI, and the portable `Darkraise.Tests` could not reference them if they
  became Windows-only. `Darkraise.Imaging.Tests.csproj:30` references Benchmarks. Testing uses no WIC or DirectWrite.
  Fix: Testing references core only and stays `net10.0`; Benchmarks and its runner become `net10.0-windows`; tests
  that reference Benchmarks move to `Darkraise.Win32UI.Tests`.
- **M3, §7.1.** darkfoto creates engines in about 25 places outside the composition root (App.Tests Shell and
  Diagnostics, Verification.Tests `SessionPlayerTests`, `Verification.Core/CrashInjectionRunner.cs:294`,
  `GuiVerify/Checks/RecoveryCrashVictim.cs:59`, `Darkfoto.Benchmarks` (5), `Engine.Native.Tests` (2)). Several go
  through `EngineOptions.WithNativeCodecs()` (`src/Darkfoto.Engine.Native/NativeCodecs.cs:13`). Fix: list
  `WithNativeCodecs()` and every direct `EngineRuntime.Create` site as 4a work; darkfoto `main` breaks against
  framework `master` from the 4a merge until its branch merges, so both merge together.

## Minor

- **m1.** `StorageHygiene` does not classify by Windows codes (`Recovery/StorageHygiene.cs:293-309` uses
  `DriveInfo` and a fault point); only `AtomicFile.cs:97,101` and `SessionLock.cs:110` do.
- **m2.** On Unix, .NET builds a default `IOException` with the raw errno as `HResult` (ENOSPC 28; EAGAIN 11 on
  Linux, 35 on macOS), not a `0x8007xxxx` value; `AtomicFile.MakeHResult` always ORs `0x80070000`. `0x27` is new.
  `FileShare.None` locking is advisory and disabled by `DOTNET_SYSTEM_IO_DISABLEFILELOCKING` or an unsupported
  filesystem (`SafeFileHandle.Unix.cs` `CanLockTheFile`), where `SessionLock` would report a live session dead.
- **m3.** `File.Move(overwrite: true)` is a bare `rename()`; `File.Replace` with a null backup throws
  `FileNotFoundException` if the destination vanished. Prefer try-Replace, fall back to Move, over `File.Exists`.
- **m4.** WIC never writes a 24-bit PNG (`ExportService.cs:292-293`; `EncodePng` is always 32bppBGRA/64bppRGBA),
  and `PreMoveDfp.AssertSamePackage` (`tests/.../Formats/PreMoveDfp.cs:53-61`) compares the preview's channel count:
  encode must be always RGBA. `WicMetadata.IsDeep` (`WicMetadata.cs:460-466`) lists only 48/64bpp, so 16-bit grey
  decodes to `Bgra8` today: pin the depth per colour type. `Testing/Png.cs` rejects interlaced and types 3/4, so it
  cannot verify the codec: add a one-off managed-versus-WIC parity run. `eXIf` reading is new, not parity.
- **m5.** HEIF is not decoded today (`IsWicDecodable`, `DocumentManager.Open.cs:612-613`, excludes it); only the
  install probe behind `QueryStoreCodecs` exists (`CodecRegistry.cs:266-277, 336-352`). A missing codec raises
  `CodecUnavailableException` (`Open.cs:223-224`).
- **m6.** Probe order is built-in signatures first, plug-ins last (`CodecRegistry.cs:283-298`,
  `IImageCodecPlugin.cs:28-35`); decoder dispatch is plug-in, PSD, then WIC (`Open.cs:230-262`). The spec's "open
  order" conflated the two.
- **m7.** `PreMoveDfpTests` carries `SystemFontDependent` and holds DirectWrite-rendered text tiles; it stays in
  the Windows suite. CI excludes `SystemFontDependent` (`ci.yml:46`, `publish.yml:93`); spec 3's runner must keep
  that.
- **m8.** Core and Win32UI set `GenerateDocumentationFile`; the engine never has, so engine crefs become errors
  under spec 2's strict core. Win32UI has neither `TreatWarningsAsErrors` nor `AnalysisLevel`, so the moved WIC
  code loses its strict build unless Win32UI gains them.
- **m9.** `publish.yml:5-8,118-129` packs `Darkraise.Imaging` on every `master` push to GitHub Packages; it was
  never tagged, but preview builds were published.
- **m10.** `.gitattributes:8` pins LFS to `tests/Darkraise.Imaging.Tests/assets/verification/corpus/**`; the engine
  suite's module initialisers (`TestRecoveryRootInitializer`, `ParallelismCap`, `TempHygiene`) will run for all of
  `Darkraise.Tests`.

## Nit

- **n1.** `RecoveryManager.cs:365-366`; `ExportService` is `Formats/Export/ExportService.cs`, comment at 188;
  `EngineRuntime.cs:127-177`.
- **n2.** 8 files call `BeginTextEdit`/`new TextParametricContent`; 21 touch text types at all.
- **n3.** Nothing outside the engine constructs `TextParametricContent` (`LayerCompositor`, `TransformGeometry`,
  four test files), so that breaking item is test-only.
- **n4.** Inside `namespace Darkraise.Win32UI.Imaging`, relative names rebind, and `using
  Darkraise.Win32UI.Graphics.Direct2D` would make `IDWriteFactory` ambiguous with the moved
  `Interop/DWrite.cs:151`; expected zero after the plan's using cleanup.
