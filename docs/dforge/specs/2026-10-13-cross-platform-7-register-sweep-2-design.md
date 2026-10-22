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
   call without `MessageLoop.Run()`. The local `instanceGuard` becomes its parameter. `Container` is `null!` until
   `RunCore` assigns it, so the method null-guards `Container.Dispose()`; `D2DFactoryManager.Shutdown` and
   `StopForwardListener` are already safe when never started. `Dispose(bool)` has no re-entry guard, so two tests
   pin the two facts separately with a subclass that counts `Dispose(bool)` calls: one teardown makes exactly one
   call, and a further `Dispose()` after it releases nothing twice (no exception, `_settingsSaveCts` stays null).
   Consumers are unaffected: darkfoto's `DarkfotoApplication` and the GuiVerify sample override only `OnExit`, the
   modder overrides neither, and all return straight after `RunAot` (read 2026-10-13).
3. **Row 88 — `ContextMenu`.** `ContextMenu.Close()` runs `MenuPopup.CloseAll()`, whose `Teardown` disposes the
   popup's Direct2D context and manager, so a closed menu leaks nothing. Whether a menu still open at exit is closed
   by the window's teardown is not yet verified (no `CloseAll` call in `Window.cs`): the task traces how an open
   popup is dismissed at exit (light dismiss on deactivation, `WM_DESTROY` of its owner) and records the answer in
   the row's Note. If nothing closes it, the leak is one popup per process exit and is recorded, not fixed.
4. **Row 106 — framework.** `ApplicationBootstrapper.ConfigureAot` registers `ShellContentPage` → `ShellContentPageView`
   through `DataTemplateBinder.RegisterAot`. `ShowRootViewAot` binds the root view model to `AppShellView` when it is
   an `AppShellViewModel` and the AOT factory table (`_aotFactories`, the table `CreateRegisteredViewWithInstance`
   reads) has no entry for its type, using an internal AOT-safe factory (`new AppShellView()` plus `Initialize`, the
   same shape `RegisterAot` builds), because the public `RegisterAot<MyShell, AppShellView>` cannot satisfy
   `TView : ViewBase<TViewModel>`. The `RunAot` and `RootViewModelFactory` doc comments state that a root app shell
   binds itself and a non-root one is not supported.
4a. **Row 106 — pages and dialogs use the AOT factories too.** `NavigationHost.ResolveView` and `DialogService` create
   every page and dialog view through the reflective `DataTemplateBinder.CreateViewWithInstance`, which never reads
   `_aotFactories`, so registering views with `RegisterAot` alone does not make a navigating sample AOT-safe; the 13
   warnings are suppressed at `NavigationHost` and would not show it. `CreateViewWithInstance` therefore tries
   `_aotFactories` first and falls back to the reflective path only when no AOT factory is registered. The change is
   inside `DataTemplateBinder.cs`; `NavigationHost` and `DialogService` are not edited. A test pins that a view
   registered with `RegisterAot` is created by its factory through `CreateViewWithInstance`.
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
   the implementer's choice; it must not open a file, and it is never assigned to `_logger`, so `HasLoggerForTest`
   keeps meaning "a real logger exists".
3. **Row 108 — no self-join, corrected premise.** The row's premise does not hold for `ScriptBase`: it builds
   `new TriggerManager()`, whose `TriggerOptions.UseThreadPool` defaults to `true`, and `ExecuteAction` then runs
   every hotkey action on the thread pool, so Ctrl+X's `ExitScript` → `Teardown` → `_triggers.Dispose()` → `Stop`
   joins a loop that exits within one 10 ms sleep. The self-join is real for a manager built with
   `UseThreadPool = false`, whose actions run on the message thread: `Stop` from an action would wait the full 5 s.
   `TriggerManager.Stop` posts `WM_QUIT` as now but skips `_messageThread.Join(5000)` when the caller is the message
   thread itself (`Thread.CurrentThread == _messageThread`); the loop exits when the action returns and its `finally`
   uninstalls the hooks as before. The task also times Ctrl+X's real path once (an `ExitScript` from a pool thread)
   and records the result in the row's Note; the row's Item is corrected to name `UseThreadPool = false`.
4. **Row 109 — the clipboard flake.** dr-superpowers:systematic-debugging first, on
   `ClipboardTests.SetText_UnderTransientContention_RetriesAndSucceeds` ("contender thread never acquired the
   clipboard" in full parallel Win32UI runs). The fix goes where the root cause is: the test's contender handshake, the
   test's isolation from other clipboard tests (a non-parallel collection), or `Clipboard`'s retry. If the cause is
   outside the code (another process holding the clipboard), the task records the evidence and stops for a ruling.
5. **Testing.** Row 107: `TeardownWait` is `internal static readonly` and stays so (a mutable static would leak
   between parallel tests), so the test waits the full 5 s as `ScriptBaseDisposeTests`'
   `Dispose_WhenTheBodyIgnoresCancellation_ReturnsAfterTheBound` already does: its body outlives the wait, then logs,
   and the test asserts `HasLoggerForTest` stays false. Row 108: a new internal seam
   `TriggerManager.EnqueueForTest(Action)` puts an action on `_actionQueue`, which the message loop drains, so no hook
   or synthesized input is needed (a manager with no triggers installs no hooks). The test builds a manager with
   `UseThreadPool = false`, calls `RunAsync`, enqueues an action that calls `Stop` and records its elapsed time, and
   asserts it returned in under 1 s. It lives in `tests/Darkraise.Win32UI.Tests/Automation/Triggers/` (a new folder)
   in a collection with `DisableParallelization = true`. Both tests are seen red before the fix. Every test that
   installs a hook wraps the script or manager in `using` (row 90's lesson). Row 109: 10 consecutive full parallel
   `tools/test.sh --project win32ui` runs with the test green.

## 5. Lane C — imaging and the test hosts

**Rows 98 (the thread cap), 105, 110, 112.**

**Owns:** `src/Darkraise/Imaging/Formats/CodecRegistry.cs`, `tests/Darkraise.Tests/Imaging/Formats/**`,
`tests/Darkraise.Win32UI.Tests/Imaging/Formats/**`, `tests/Darkraise.Imaging.Testing/PngFixture*.cs`,
`tools/orphans.ps1`. Item 4's attribute files belong to wave 1b, not to lane C.

1. **Row 105 — descriptors follow the backend.** `BuildDescriptors` takes the registry's `IImageCodecBackend?`: the
   JPEG, TIFF and GIF rows get `CanDecode = backend?.DecodeFormats.Contains(format) ?? false` and
   `CanEncode = backend?.EncodeFormats.Contains(format) ?? false`; the built-in rows are unchanged. `Validate` keeps
   its own static descriptor list (format ownership does not depend on a backend). `ProbeAsync` is unchanged, so a
   JPEG opened on a portable host is still recognised and refused by name. Tests pin both cases (a fake backend that
   decodes and encodes JPEG and TIFF and decodes GIF; no backend). `OpenAsyncTests` (which asserts `gif.CanDecode` on
   the portable host) and any other assertion on these rows are updated to the new truth. With the Windows backends
   registered nothing changes for darkfoto, the editor or the modder.
2. **Row 110 — the fault tests, scoped to the other writer.** The two writers' scopes can never be equal:
   `engine.SessionId` is a 12-character prefix of a Guid (`EngineRuntime`), `RecoveryStore`'s scope is its document
   Guid in full `"N"` form, and `VerificationHooks.FaultPoint` matches scope by ordinal equality; only one fault is
   armed at a time. Every arm in `FaultChannelIsolationTests` is therefore scoped, and each cross-channel check is
   scoped to the identity of the writer that must *not* consume it, so that writer would match if it moved channels:
   - **Recovery must not take a save fault:** arm `save.temp-write@<store scope>`; `RecoveryStore.WriteSnapshot` must
     not throw. Red if the recovery writer moves onto the save channel.
   - **Save must not take a recovery fault:** arm `recovery.temp-write@<engine.SessionId>`; `SaveAsync` must succeed.
     Red if the document save moves onto the recovery channel.
   - **Positive controls,** so neither arm above is dead: `save.temp-write@<engine.SessionId>` makes `SaveAsync`
     throw `DiskFullException`, and `recovery.temp-write@<store scope>` makes `WriteSnapshot` throw it.
   Scoped arms cannot be consumed by another test's writers, which ends row 78's race class in this file. The two
   cross-channel tests are seen red against the deliberate mutation each guards (the writer moved channels).
3. **Row 112 — the leftovers.** `PsdReaderTests` imports `Darkraise.Imaging.Testing` with a `using` and drops the
   qualified name. `ExportServiceTests` and `ExportServiceJpegTests` dispose the `TileStore` (and with it its pool)
   they create. The `TheoryData` wrappers duplicated in `PngDecoderTests` and `PngWicParityTests` are replaced by
   one set of tuple enumerables on `PngFixture` (for example `IEnumerable<(int, int, bool)>`), which xUnit v3's
   `MemberData` accepts; `Darkraise.Imaging.Testing` references no xUnit package and gets none. The core suite's 18th skipped test is identified and the row's Note says which and why; a stale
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
   added and the row's Note records the timings. The attribute is xUnit v3's `Xunit.v3.ParallelizationAttribute`
   (`[assembly: Parallelization(MaxThreads = 16)]`, as the deleted file had it; xUnit 4 made
   `CollectionBehavior.MaxParallelThreads` obsolete). An attribute in `Darkraise.Tests` also reaches the Ubuntu and
   macOS CI runners, whose 3 to 4 cores row 93 already watches for load-sensitive waits; if core keeps the cap, row
   93's Note gains that as one more thing to watch on the first hosted run.

## 6. Lane D — capture rendering

**Row 111.**

**Owns:** `src/Darkraise.Win32UI/Graphics/ControlRasterizer.cs`, `src/Darkraise.Win32UI/Graphics/ImageSource.cs`,
`src/Darkraise.Win32UI/Controls/Image.cs`, `src/Darkraise.Win32UI/Controls/Avatar.cs`,
`src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs`, `src/Darkraise.Win32UI/Graphics/Direct2D/D2DRenderTargetManager.cs`,
`src/Darkraise.Win32UI/Graphics/RetainedBitmap.cs`, the capture code in
`src/Darkraise.Win32UI/Controls/Window.cs` (the members `CaptureClient` reaches; no other part of that file), and their
tests at the root of `tests/Darkraise.Win32UI.Tests/`: `ControlRasterizerTests.cs`, `ImageControlTests.cs`,
`ImageSourceTests.cs`, `AvatarTests.cs`.

1. **Debugging first.** dr-superpowers:systematic-debugging on `tools/capture.sh --mode dark,light "Image"`: the File,
   Clipboard and Embedded resource boxes come out blank or flat. The lead, from the spec review: `Window`'s capture
   and `ControlRasterizer` create a `Direct2DDrawingContext` with `renderTargetManager: null`, on which
   `CreateRetainedBitmap` throws `NotSupportedException` and `CanDrawRetainedBitmap` is false, and
   `Image.OnPaintContent` (like `Avatar.PaintImage`) swallows the `ImageSource.GetBitmap` failure. The task records
   the exception `GetBitmap` throws there before changing anything.
2. **The fix.** The capture path draws retained bitmaps' pixels; the live HWND path is unchanged. Two places are in
   lane D: give the capture context a render-target manager (`Direct2DDrawingContext`, `D2DRenderTargetManager`,
   `RetainedBitmap`), or, when `CanDrawRetainedBitmap` is false, have `Image` and `Avatar` draw the source's CPU
   pixels through the context's existing image-data path. The root cause decides, and the task report says which and
   why. `Image.OnPaintContent` and `Avatar.PaintImage` keep swallowing a `GetBitmap` failure in live paint, where a
   throw would tear down the paint.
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
- Row 108's Item is corrected to the `UseThreadPool = false` premise (§4 item 3).
- Row 93's Note gains the core thread cap if wave 1b keeps it (§5 item 4).
- New row: darkfoto's `src/Darkfoto.App/Shell/DarkfotoApplication.cs` line 17 comment names
  `CodecRegistry.BuildDescriptors`' `CanDecode: true`, which row 105 makes backend-dependent; a darkfoto change, not
  made here.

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

## 13. Amendments after the Fable review (2026-10-13)

A read-only review of `57f9df75` against the code found two false premises and seven gaps; each was re-checked
against the code before amending.

1. Row 108 (§4 items 3, 5): `ScriptBase`'s trigger actions run on the thread pool, so its Ctrl+X never self-joins;
   the fix stays for `UseThreadPool = false` managers, tested through a new `EnqueueForTest` seam.
2. Row 110 (§5 item 2): the two writers' scopes cannot be equal; every arm is now scoped to the writer that must not
   consume it, with positive controls.
3. Row 112 (§5 item 3): `PngFixture` exposes tuple enumerables, since the testing project has no xUnit reference.
4. Row 111 (§6): lane D owns the Direct2D context, render-target manager and retained bitmap, where the capture's
   manager-less context refuses retained bitmaps; method names corrected.
5. Row 88 (§3 items 2, 3): the teardown seam null-guards `Container`, takes the guard as a parameter, and is pinned by
   two tests; the open-menu-at-exit claim is now a check, not a fact.
6. Row 107 (§4 items 2, 5): the silent logger is never stored in `_logger`; the test waits the real 5 s.
7. Row 106 (§3 items 4, 4a): the shell binding checks the AOT factory table, and `CreateViewWithInstance` tries the
   AOT factories first, so navigated pages and dialogs are AOT-safe too.
8. Row 98 (§5 item 4): the attribute files belong to wave 1b only; CI inherits a core cap and row 93 watches it.

Not taken: the review's doubt about the attribute name. The deleted file
(`git show b31e7fda^:tests/Darkraise.Win32UI.Tests/Imaging/ParallelismCap.cs`) uses `Xunit.v3`'s
`[assembly: Parallelization(MaxThreads = 16)]`; the reviewer could not run git.

## 14. Amendments while planning (2026-10-13)

1. **Owner ruling 3 amended.** The Win32UI Showcase opens `DashboardShellViewModel`, an `AppShellViewModel` that is not
   the root, in a second window with no view of its own, so a non-root shell needs a binding under AOT. The owner
   chose a public `DataTemplateBinder.RegisterAppShellAot<TShell>()` beside the implicit root binding (option "Both").
   §3 item 4's "no new public API", §1 ruling 3's "non-root unsupported" and §12's first bullet are superseded; §7's
   Added entry names the new method.
2. **Row 107's test** calls `Logger` after `Dispose` directly instead of from a body that outlives the 5 s wait: both
   reach the same getter after `Teardown`, and the direct form needs no wait.
3. **Row 112's tile-store item closes without a change:** `TileBufferPool.Dispose` is empty and `TileStore` is not
   `IDisposable`, so the export tests leak nothing.
4. **Row 108's one-off Ctrl+X timing** is replaced by the code evidence (`TriggerOptions.UseThreadPool` defaults to
   true, so `ScriptBase`'s actions run on the pool).
5. **Row 111's approach** is the second of §6 item 2's two: the capture contexts keep refusing retained bitmaps (their
   `renderTargetManager: null` is deliberate), and `Image` and `Avatar` draw the source's CPU pixels for that frame.
6. **Order:** Tasks 7 (demo capture), 11 (demo capture) and 12 (real clipboard, full suite runs) cannot share a wave
   with a task that runs the demo or the Win32UI suite, so the plan runs nine waves instead of §10's two.
