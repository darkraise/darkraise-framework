# Cross-platform spec 7 — register sweep 2

**Execution strategy:** parallel — lanes A to D own disjoint files and consume only `master`; the thread-cap
measurement then runs alone because it needs an idle machine, and the documentation wave runs alone last because it
writes `CHANGELOG.md` entries for all four lanes (§10).

**Written 2026-10-13**, from a read of darkraise-framework at `b330a5a6` (`master`, clean), darkfoto at `main` and
darkraise-modder at `master` (read only, for consumers of the renamed parameters). Designed in conversation with the
owner, who triaged the rows, ruled on rows 87, 88, 97, 105 and 106, chose parallel execution, and approved both design
sections before this draft was written.

**Why.** The cross-platform register held 21 unassigned framework rows after spec 6 and the settings user-folder plan.
The triage on 2026-10-13 (commit `b330a5a6`) closed five, deferred two, gave row 137 its own spec, left row 93 to the
owner's push and row 76 to dr-superpowers:test-simplifier, and assigned the remaining eleven to this spec.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, rows 87, 88, 98, 105, 106, 107, 108, 109, 110,
111, 112.

## 1. Owner rulings (2026-10-13)

1. **Rows 87 and 88 are taken now.** Spec 5 deferred them as a breaking rename and a shutdown behaviour change; 2.0.0
   is unreleased (`VersionPrefix` 2.0.0, newest tag `v1.0.1`), so they ride the same major version.
2. **Row 105: both flags follow the backend.** `CanDecode` and `CanEncode` of the JPEG, TIFF and GIF descriptors come
   from the registered system codec backend, not only `CanEncode`.
3. **Row 106: the app shell binds implicitly under `RunAot`.** No new public registration method. A non-root
   `AppShellViewModel` subclass stays unsupported under AOT until a consumer needs one.
4. **Row 97 is ratified** (closed in the triage), so nothing here shards the corpus.
5. **Execution is parallel**, in the shape of spec 6.

## 2. Row disposition

| Group | Rows |
|---|---|
| Done in this spec | 87, 88, 105, 106, 107, 108, 110, 112 |
| Done in this spec, debugging first | 109, 111 |
| Done in this spec, by measurement | 98 (the `MaxThreads` question, the row's last framework part; its NEEDS CI parts moved to row 93 in the triage) |

## 3. Lane A — application lifecycle and AOT start-up

**Rows 88, 106.**

**Owns:** `src/Darkraise.Win32UI/Application/DarkraiseApplication.cs`,
`src/Darkraise.Win32UI/Application/ApplicationBootstrapper.cs`, `src/Darkraise.Win32UI/Mvvm/AppShellRegistration.cs`,
`src/Darkraise.Win32UI/Mvvm/DataTemplateBinder.cs`, the `App.cs` and `Program.cs` (and any new registration file) of
`samples/Darkraise.Win32UIDemo`, `samples/Darkraise.Win32UIDramlDemo`, `samples/Darkraise.Win32UIShowcase` and
`samples/Darkraise.Win32UIDramlShowcase`, and in `tests/Darkraise.Win32UI.Tests/` (whose control and application
tests sit at the project root) `AppShellRegistrationTests.cs`, `ApplicationBootstrapperScanTests.cs` and new files
named `DarkraiseApplicationTeardownTests.cs` and `AotShellBindingTests.cs`.

1. **Row 88 — dispose on exit.** `RunCore`'s `finally` block (`DarkraiseApplication.cs`, the teardown after
   `MessageLoop.Run()`) ends by calling `Dispose()`; the single-instance early return (after
   `MessageLoop.NotifyPumpAbandoned()`) calls it too. `Dispose` is already idempotent (`_settingsSaveCts` is nulled),
   so an application that also wraps itself in `using` is unaffected; a test pins that a second call is harmless.
   The public `Dispose()` summary changes from "Releases the cancellation source of the debounced settings save" to
   say that a run disposes the application when it ends.
2. **Testing row 88.** Tests never pump a message loop, so the teardown moves into one internal method that a test can
   call without `MessageLoop.Run()`. The implementer confirms the method creates no HWND (it calls
   `D2DFactoryManager.Shutdown`, `StopForwardListener` and `Container.Dispose`; each must be safe when its start-up
   counterpart never ran) and pins with a subclass that counts `Dispose(bool)` calls: exactly one per teardown.
3. **Row 88 — `ContextMenu` needs no change.** `ContextMenu.Close()` already runs `MenuPopup.CloseAll()`, whose
   `Teardown` disposes the popup's Direct2D context and manager; only a menu still open at exit was never disposed,
   and the window teardown closes it. The row's Note records this.
4. **Row 106 — framework.** `ApplicationBootstrapper.ConfigureAot` registers `ShellContentPage` → `ShellContentPageView`
   through `DataTemplateBinder.RegisterAot`. `ShowRootViewAot` binds the root view model to `AppShellView` when it is
   an `AppShellViewModel` and `DataTemplateBinder.GetViewType` finds no view for its type, using an internal AOT-safe
   factory (`new AppShellView()` plus `Initialize`, the same shape `RegisterAot` builds), because the public
   `RegisterAot<MyShell, AppShellView>` cannot satisfy `TView : ViewBase<TViewModel>`. The `RunAot` and
   `RootViewModelFactory` doc comments state that a root app shell binds itself and a non-root one is not supported.
5. **Row 106 — samples.** The four samples call `RunAot`, set `config.UseReflectionBootstrap = false` and
   `config.RootViewModelFactory`, register every view model in `ConfigureServices` with a factory or an explicit type,
   and register every view with `DataTemplateBinder.RegisterAot`. A `.drui`-generated view is registered the same way
   as a hand-written one. The demo's capture harness (`DRUI_CAPTURE_DIR`) and the showcase's keep working.
6. **Testing row 106.** A test drives `ConfigureAot` and the shell binding without showing a window (the root factory
   returns a test `AppShellViewModel`; the binding is asserted through `DataTemplateBinder`). A second test pins that a
   root with an explicitly registered view keeps that view.
7. **Acceptance row 106.** A non-incremental `tools/build.sh solution` reports none of the 13 IL2026/IL3050 warnings;
   `tools/capture.sh --mode dark,light` of one demo page and one showcase page renders (looked at); the two Draml
   samples are started with `dotnet run` under a timeout, seen to open, and closed by PID.

## 4. Lane B — automation

**Rows 87, 107, 108, 109.**

**Owns:** `src/Darkraise.Win32UI/Automation/Screen/ScreenCapture.cs`, `src/Darkraise.Win32UI/Automation/Screen/ImageFinder.cs`,
`src/Darkraise.Win32UI/Automation/Ocr/OcrFinder.cs`, `src/Darkraise.Win32UI/Automation/Triggers/TriggerManager.cs`,
`src/Darkraise.Win32UI/AutomationApp/Script/**`, `src/Darkraise.Win32UI/Automation/Input/Clipboard.cs`,
`samples/Darkraise.AutomationHelper/**`, `tests/Darkraise.Win32UI.Tests/Automation/**`,
`tests/Darkraise.Win32UI.Tests/AutomationApp/**`.

1. **Row 87 — the rename.** The `CaptureOptions` parameter is renamed `flags` → `options` on
   `ScreenCapture.CaptureWindow` and on the three `ImageFinder` overloads that take it, and `captureFlags` →
   `captureOptions` on every `OcrFinder` method, with their `<param>` docs and the internal named-argument call in
   `OcrFinder`. `ImageFinder` is not named in the row; it uses the same pattern and is renamed with it. The Automation
   Helper's `ImageFinderViewModel` emits `flags: CaptureOptions.…` in generated code text; it emits `options:` instead,
   and its `SearchConfig.CaptureFlags` property becomes `CaptureOptions`. A read of darkraise-modder and darkfoto on
   2026-10-13 found no caller passing either name, so the break is source-level for named-argument callers only.
2. **Row 107 — the logger after teardown.** Once `Teardown` has run, the `Logger` getter returns a logger that writes
   nothing instead of creating a new `ScriptLogger` (whose file handle would then leak until process exit); a body
   that outlives `TeardownWait` and the `ProcessStop` continuation both reach this getter. `_bodyThreadId` is reset to
   `-1` in a `finally` inside the body's `Task.Run` delegate, so a later `Dispose` from a reused thread-pool thread is
   not mistaken for the body's own thread. Whether the silent logger is a `ScriptLogger` mode or a separate instance is
   the implementer's choice; it must not open a file.
3. **Row 108 — no self-join.** `TriggerManager.Stop` posts `WM_QUIT` as now but skips `_messageThread.Join(5000)` when
   the caller is the message thread itself (`Thread.CurrentThread == _messageThread`); the loop exits when the hotkey
   callback returns. This fixes the Ctrl+X path (`ScriptBase.SetupTriggers` → `ExitScript` → `Teardown` →
   `_triggers.Dispose()`) and any other callback that stops its own trigger manager.
4. **Row 109 — the clipboard flake.** dr-superpowers:systematic-debugging first, on
   `ClipboardTests.SetText_UnderTransientContention_RetriesAndSucceeds` ("contender thread never acquired the
   clipboard" in full parallel Win32UI runs). The fix goes where the root cause is: the test's contender handshake, the
   test's isolation from other clipboard tests (a non-parallel collection), or `Clipboard`'s retry. If the cause is
   outside the code (another process holding the clipboard), the task records the evidence and stops for a ruling.
5. **Testing.** Row 107: a test whose body outlives a shortened teardown wait, then logs; it asserts no logger was
   recreated (`HasLoggerForTest` stays false). Row 108: a test that stops a trigger manager from inside its own
   callback and asserts `Stop` returns well under the 5 s join. Both are seen red before the fix. Every test that
   installs a hook wraps the script or manager in `using` (row 90's lesson). Row 109: 10 consecutive full parallel
   `tools/test.sh --project win32ui` runs with the test green.

## 5. Lane C — imaging and the test hosts

**Rows 98 (the thread cap), 105, 110, 112.**

**Owns:** `src/Darkraise/Imaging/Formats/CodecRegistry.cs`, `tests/Darkraise.Tests/Imaging/Formats/**`,
`tests/Darkraise.Win32UI.Tests/Imaging/Formats/**`, `tests/Darkraise.Imaging.Testing/PngFixture*.cs`,
`tools/orphans.ps1`, and one new file per test project for the parallelism attribute
(`tests/Darkraise.Tests/Parallelism.cs`, `tests/Darkraise.Win32UI.Tests/Parallelism.cs`) if item 4 keeps it.

1. **Row 105 — descriptors follow the backend.** `BuildDescriptors` takes the registry's `IImageCodecBackend?`: the
   JPEG, TIFF and GIF rows get `CanDecode = backend?.DecodeFormats.Contains(format) ?? false` and
   `CanEncode = backend?.EncodeFormats.Contains(format) ?? false`; the built-in rows are unchanged. `Validate` keeps
   its own static descriptor list (format ownership does not depend on a backend). `ProbeAsync` is unchanged, so a
   JPEG opened on a portable host is still recognised and refused by name. Tests pin both cases (a fake backend that
   decodes and encodes JPEG and TIFF and decodes GIF; no backend). `OpenAsyncTests` (which asserts `gif.CanDecode` on
   the portable host) and any other assertion on these rows are updated to the new truth. With the Windows backends
   registered nothing changes for darkfoto, the editor or the modder.
2. **Row 110 — the fault test.** In `FaultChannelIsolationTests`: `ADocumentSave_DoesNotConsume_AnArmedRecoveryFault`
   arms `recovery.temp-write@<its store's document Guid, "N" format>` instead of an unscoped fault, so a parallel test's
   recovery writer cannot consume it. `ARecoverySnapshot_DoesNotConsume_AnArmedDocumentSaveFault` gives its
   `RecoveryStore` a document Guid whose scope string equals the save fault's scope, so a recovery writer moved back
   onto the save channel would match the scope, consume the fault, and fail the test. If `engine.SessionId` and the
   store's `"N"` scope cannot be made equal, the implementer arms the save fault with the store's scope string and
   records why. Both changes are seen red against a deliberate mutation (the recovery writer on the save channel).
3. **Row 112 — the leftovers.** `PsdReaderTests` imports `Darkraise.Imaging.Testing` with a `using` and drops the
   qualified name. `ExportServiceTests` and `ExportServiceJpegTests` dispose the `TileStore` (and with it its pool)
   they create. The `TheoryData` wrappers duplicated in `PngDecoderTests` and `PngWicParityTests` move into
   `PngFixture` once. The core suite's 18th skipped test is identified and the row's Note says which and why; a stale
   skip is reported in the Note, not unskipped here, because its file may lie outside this lane. `tools/orphans.ps1` excludes its own process and its parent PowerShell host.
   `VerificationAssets.s_root` is closed without a change: two threads racing on it compute the same path.
4. **Row 98 — the thread cap, measured.** The deleted `ParallelismCap.cs` set `[assembly: Parallelization(MaxThreads = 16)]`
   on the Win32UI suite because it was faster (7 m 46 s against 10 m 05 s at 6 threads, 2026-08-27), not for
   correctness; plan 4c moved `CompositeSamplerParallelTests`, the load it was tuned against, into `Darkraise.Tests`.
   The measurement runs after wave 1 merges, on `feat/cross-platform-7-sweep`, as the last step before wave 2, so the
   machine is idle and the suites are the final ones (§10). Each of `tools/test.sh --project core` and
   `--project win32ui` runs twice at the default and twice with the attribute at 16, in Debug, in the background with
   a timeout. A suite gets the attribute only
   where its mean is at least 10% faster; its comment records the four timings, the machine's logical processor count
   and the one-paragraph history (value chosen for wall clock, not for flakes). Where it is not faster, no file is
   added and the row's Note records the timings.

## 6. Lane D — capture rendering

**Row 111.**

**Owns:** `src/Darkraise.Win32UI/Graphics/ControlRasterizer.cs`, `src/Darkraise.Win32UI/Graphics/ImageSource.cs`,
`src/Darkraise.Win32UI/Controls/Image.cs`, `src/Darkraise.Win32UI/Controls/Avatar.cs`, the capture code in
`src/Darkraise.Win32UI/Controls/Window.cs` (the members `CaptureClient` reaches; no other part of that file), and their
tests at the root of `tests/Darkraise.Win32UI.Tests/`: `ControlRasterizerTests.cs`, `ImageControlTests.cs`,
`ImageSourceTests.cs`, `AvatarTests.cs`.

1. **Debugging first.** dr-superpowers:systematic-debugging on `tools/capture.sh --mode dark,light "Image"`: the File,
   Clipboard and Embedded resource boxes come out blank or flat. The row's lead: the headless `CaptureClient` renders
   through a CPU DC render target, and `Image.OnRender` swallows the `ImageSource.GetBitmap` failure. The task records
   the exception `GetBitmap` throws there before changing anything.
2. **The fix.** The capture path draws retained bitmaps; the live HWND path is unchanged. Where the fix lands (the
   capture's render target, or `ImageSource`'s residency for that target) follows the root cause. `Image.OnRender` and
   `Avatar` keep swallowing a `GetBitmap` failure in live paint, where a throw would tear down the paint.
3. **Testing.** A test that fails before the fix where one can run without an HWND (for example, rasterizing an `Image`
   with a loaded source through `ControlRasterizer` and asserting non-background pixels in its content box). The
   existing Image and Avatar tests stay green.
4. **Acceptance.** `tools/capture.sh --mode dark,light "Image"` shows the File, Clipboard and Embedded resource boxes
   with their pictures, and the PNGs are opened and looked at before the row is reported done. Spec 6 §8 item 6 (the
   regenerated `solid.png` renders) is then checkable by capture too.

## 7. Documentation wave

Runs alone after lanes A to D merge. **Owns:** `CHANGELOG.md` and the register.

`CHANGELOG.md`, under `[Unreleased]`, in the sections the file already uses:

- **Breaking:** the `CaptureOptions` parameter renames (row 87), naming every method.
- **Changed:** `DarkraiseApplication` disposes itself when `Run`/`RunAot` returns (row 88); the JPEG, TIFF and GIF codec
  descriptors report decode and encode support from the registered system codec backend (row 105);
  `TriggerManager.Stop` called on its own message thread returns without joining (row 108).
- **Added:** `RunAot` binds a root `AppShellViewModel` to `AppShellView` and registers `ShellContentPage` (row 106).
- **Fixed:** a script's logger is no longer recreated after teardown (row 107), and whatever rows 109 and 111 fix.

The register rows are set as §9 says.

## 8. Assumptions

- The 13 IL2026/IL3050 warnings of row 106 come from the four samples' reflective `Run()` only (measured on a
  non-incremental build during spec 6); lane A re-measures before changing anything.
- `tools/test.sh --project core` takes about 14 minutes in Debug, so the eight measurement runs of §5 item 4 take
  roughly two to three hours of background time on an otherwise idle machine.
- `ImageSource.GetBitmap` is the only image path whose failure the capture hides; lane D confirms this while debugging.
- No lane touches the modder or darkfoto.

## 9. Register changes

- Rows 87, 88, 105, 106, 107, 108, 109, 110, 111, 112: `done` with the commit and evidence in the Note.
- Row 98: `done` with the measured timings and the outcome (the NEEDS CI parts already moved to row 93).
- A row 109 or 111 whose root cause lies outside the framework stays `open` with the evidence and the owner's ruling.

## 10. Order and lanes

| Wave | Runs | Consumes |
|---|---|---|
| 1 | A, B, C (items 1 to 3), D in parallel, each in its own worktree under `.worktrees/` | `master` at the plan's base commit |
| 1b | The thread-cap measurement (§5 item 4), alone, on the merged branch | wave 1's merged commit |
| 2 | Documentation (§7), alone | wave 1b's commit |

After wave 1 the controller merges the lanes into `feat/cross-platform-7-sweep`, runs `tools/build.sh solution` and
`tools/test.sh --project all`, then runs wave 1b, and only then starts wave 2.

## Parallel decomposition

| Part | Owns (exclusively) | Consumes | May run with |
|---|---|---|---|
| A | §3 list | base commit | B, C, D |
| B | §4 list | base commit | A, C, D |
| C | §5 list, items 1 to 3 | base commit | A, B, D |
| D | §6 list | base commit | A, B, C |
| Thread cap (wave 1b) | the two `Parallelism.cs` files | wave 1 | nothing |
| Docs (wave 2) | `CHANGELOG.md`, the register | wave 1b | nothing |

**Shared files.** No lane edits a csproj, `Directory.Build.props`, the solution or `global.json`; lane C's
parallelism attribute is a new `.cs` file in each test project, which needs no csproj change. `Window.cs` belongs to
lane D only for the capture members; no other lane opens it. `CHANGELOG.md` belongs to the documentation wave alone,
so lanes describe their changes in their task reports, not in the file.

**Test isolation.** Each lane builds and runs its suites in its own worktree. The timing runs need an otherwise idle
machine, which is why they are wave 1b and run alone. Lane B's and
lane D's tests create no HWND outside the `AutomationWindows` collection; lane A's sample checks start real
processes and kill them by PID.

## 11. Acceptance

1. Every row in §2's "Done" groups has a commit or test named in its register Note; every added test was seen red
   against the defect or a deliberate mutation, recorded in the task report.
2. On the merged branch: `tools/test.sh --project all` passes (counts recorded against `b330a5a6` plus the new tests),
   `tools/build.sh solution` reports none of the 13 IL2026/IL3050 warnings and no new warning, `tools/warnings.sh core`
   and `tools/warnings.sh win32ui` add nothing, and `pwsh -NoProfile -File tools/orphans.ps1` shows nothing the run
   started.
3. The captures of §3 item 7 and §6 item 4 are looked at.
4. Row 109's test passes 10 consecutive full parallel Win32UI runs, or the row holds the evidence and a ruling.

## 12. Out of scope

- A non-root `AppShellViewModel` under AOT (owner ruling 3).
- The CI-only parts of rows 93 and 98.
- Row 137 (`ApplicationSettings<T>` default path), which gets its own spec.
- Row 76 (test simplification), which runs after this sweep with dr-superpowers:test-simplifier.
- The modder rows (12, 26, 28, 63, 86).
