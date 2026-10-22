# Framework closeout: every deferred framework item resolved

**Status:** approved, revision 3 (2026-10-18). Owner ruling: "let fable review and decide". A Fable review seat checked the spec against the code (verdict "ready after the listed changes", fifteen findings, all folded in) and ruled on every owner call (section 12).

**Revision 3 (2026-10-18):** section 8 only, from the plan 1 design notes (`docs/superpowers/notes/2026-10-18-closeout-plan1-design-notes.md`). Step 1 is measured: the 2 ms test takes 4.47 ms alone, so the 63 to 76 ms failures were contention and no regression row is filed. The pump copies a frame's pixels for analysis on the UI thread at drain, and only for a frame the canvas reports as shown, instead of on the render lane for every frame; the second timing test therefore pins that copy. The fingerprint move keeps darkfoto building, because both darkfoto files that call it already import `Darkraise.Imaging.Testing`.

**Revision 2 (2026-10-18):** XP-141 closes popups synchronously through the router's overlay list; the reference-machine fingerprint stays portable; the canvas-capture and palette seams are named; checkerboard cost is measured before an API is added; plan order runs captures before the editor plan, so canvas fixes can be seen; owner calls ruled.

**Source:** owner, 2026-10-18, framework session: "Resolve all remaining items to finish the framework part". The owner chose every deferred framework row, building all eight large items, and triage before the spec. Per-item record: `docs/superpowers/notes/2026-10-18-framework-closeout-triage.md` (643 items). Item register: `docs/superpowers/registers/2026-10-18-framework-closeout.md`.

**Execution strategy:** sequential. `tools/test.sh` and `tools/capture.sh` kill every darkraise process started since their run began and shut the shared build servers down (`tools/lib.sh`), so two plans running at once would kill each other's runs (the proposed-controls spec, revision 3, found the same).

## 1. Goals and non-goals

Goals:

1. Every deferred or open row in the six framework registers, and every item of the editor-redesign follow-ups note (register row 32), ends in one of: fixed with a test, closed with a written reason, or moved to one of the three follow-on specs in section 11. No framework item is left "deferred" without an owner.
2. Each real defect is fixed test-first: a test that fails on master, then passes.
3. Each test gap is closed by a test that would fail if the behaviour it pins broke. Where the gap is a "cannot fail" or tautological test, the replacement is shown red against a deliberate one-line fault before the fault is reverted.
4. The eight large items the owner chose to build are built: Padding in every public control that ignores it, deterministic captures, canvas pixels in captures, tall menus, banded interlaced PNG decode (all in this spec), and Win32 interop dedupe, managed JPEG and TIFF codecs and a CoreText text backend (each in its own follow-on spec, section 11).
5. The registers say so: each old row points at the new register or carries its closing ruling.

Non-goals:

- Work in other repositories. darkfoto items (cross-platform rows 96 and 102, the darkfoto parts of rows 35 and 50, consumer-options row 14, follow-ups ER-FR-13) and modder items (editor-redesign row 58) stay deferred and are handed to sessions in those repositories. The out-of-scope rows keep their current state with a note naming this spec.
- Reopening owner rulings already on record: cross-platform row 75 (the xUnit1051 suppression stays) and row 142 (no further test-count reduction) close as ruled.
- Behaviour changes beyond the items. A tidy item never changes behaviour; a defect fix changes only the behaviour it names.

## 2. What triage found

Four read-only passes read every item against master `9d96bd35`. Totals across the triage note:

| Disposition | Count |
|---|---|
| close | 282 |
| test-gap | 150 |
| tidy | 117 |
| defect | 52 (48 distinct after section 3's duplicates; section 3 adds three more) |
| owner | 30 |
| own-spec or large item | 8 (ER-T64-1, which becomes owner call OC-8; ERR-56; ECO-8; cross-platform rows 9, 10, 11, 48 and 151) |
| out-of-scope | 4 |

The triage note gives each item its status (holds, fixed, partly, cannot-tell), area, size and the evidence (file and symbol). It is the source of truth for the per-item work; the plans name items by their triage ID.

## 3. Corrections to the triage

Duplicates (one fix closes both):

- ER-T17-5, ER-T19-4 and ER-D-T17-a are ER-T15-1 (`ToggleTab` ignores the tab restriction).
- ER-D-T17-b is ER-T17-2 (`PanelTabGroup.Restrict` raises no `ColumnChanged`); triage's close reason for it is withdrawn.
- ER-D-T18 is ER-T18-1 (`TextBox.TabMovesFocus` ignores `WantsShiftTabKey`).
- ER-D-T91-a is ER-D-T83-a (`SelectionVersion.Next` restarts at 1).
- ER-FR-04 is ER-T04-4 (RichTooltip values read once at attach).
- ER-FR-07 is the cost half of ER-T26-2 (checkerboard fills).
- ER-P-T29-b and ER-P-T70-gate are editor-redesign row 69 (section 8).

Promoted (triage called them tidy or near-miss; they change behaviour a person can hit):

- **IS4-6 becomes a defect:** the benchmark runner (`tests/Darkraise.Imaging.Benchmarks.Runner/Program.cs`) ignores unknown `--` flags, so a mistyped `--gate` silently turns gating off. Fix: an unknown flag prints usage and exits 2. The flag names stay as they are (renaming is cross-repo).
- **XP-35-2 becomes a defect:** the editor recognises the "no text backend" refusal by matching the message text "EngineOptions.Text". Fix: the engine (`Document.cs`, the text-edit refusal) throws a dedicated exception type derived from `NotSupportedException`, so hosts that already catch that type keep working, and the editor (`TypeToolController`) matches on the type.
- **XP-21-1 becomes a fix:** `portable-tests.yml` gets `timeout-minutes` on the job and passes `--timeout 3600` like `ci.yml` and `publish.yml`. The original ruling ("matches the existing workflows") no longer holds.

Added (found during triage, not on any list):

- **NEW-1:** Breadcrumb has the same Padding hit-geometry bug as rows 42 to 54 (`CurrentSlots` lays the slots out with `ComputeSlots(Width)` from x = 0, and hit-testing and activation read them). It joins section 5.2.
- **NEW-2:** in single-selection mode `FilterChipGroup` recomputes its one tab stop only on add, remove or select, so disabling the tab-stop chip leaves the group unreachable by Tab. Defect, Part A.

Closed by triage as internal: ERR-43 (`CascadeLevelRows`) and ERR-48 (`MenuItemsView`) are internal types whose owners set no Padding; they close with that reason.

## 4. Rules that apply to every part

- Defects and test gaps follow the repo's test rules (`CLAUDE.md`, Testing and Build Gotchas): no real popup or window HWND in a test except the owner-approved `AutomationWindows` collection; theme tests in `[Collection("ThemeManager")]`.
- Win32UI contracts (`CLAUDE.md`) bind every Win32UI change: a visual-state setter invalidates, explicit size beats a stretching parent, hit-testing does not bubble.
- A tidy item is committed separately from behaviour changes, changes no production behaviour and no assertion's meaning, and the suite it touches stays green.
- A visual change is looked at before it is reported done (`tools/capture.sh --mode dark,light`), and a state the capture cannot reach is checked by driving the Win32UI Demo.
- `close` items need no code. Each plan's last task writes their closing rulings into the registers (section 13); the triage note's reason is the ruling text.
- `TreatWarningsAsErrors` stays on; `tools/warnings.sh core|win32ui` shows no new warning per plan.

## 5. Part A: Win32UI

### 5.1 Defects

| ID | Defect | Size |
|---|---|---|
| ER-T01-2 | Disabling a ScrubField or NumberInput mid-edit leaves the input box visible, focused and editable; disable ends the edit (cancel, not commit) | S |
| ER-T01-3 | A horizontal wheel or touchpad scroll steps a focused ScrubField or NumberInput; horizontal scroll is ignored | S |
| ER-T03-1 | A replaced `Collapsible.HeaderSummaryContent` keeps `IsHitTestVisible = false` and `Visible` changes; the setter restores both on the old control | S |
| ER-T04-3 | A long RichTooltip title is clipped; it wraps within the content width | S |
| ER-T04-4 | RichTooltip insets, width and bold weight are read once at attach; they follow theme and density changes | S |
| ER-T18-1 | `TextBox.TabMovesFocus` gates Shift+Tab on `WantsTabKey`; it reads `WantsShiftTabKey` for Shift+Tab (latent) | S |
| ER-D-T44-a | `UniformGridLayout.Arrange` stretches a child with an explicit Width or Height; it honours `HasExplicitWidth`/`HasExplicitHeight` and aligns the child in its cell (latent) | S |
| ER-P-T50-b | A right press dragged off a control and released elsewhere still raises its right-click (tiles, preset thumbnails, rail slots); section 5.3 | M |
| NEW-2 | FilterChipGroup in single mode loses its tab stop when the tab-stop chip is disabled; the tab stop is recomputed on a chip's enabled change | M |
| XP-141 | A MenuPopup open when its window is destroyed stays on screen holding capture and leaks its HWND. `CloseAll` will not do: on a live HWND it only starts the leave fade and defers `Teardown` to the popup's own `WM_TIMER`, which never fires once the last window's `WM_DESTROY` exits the message loop. The window's `WM_DESTROY` closes every open overlay synchronously before `DisposeContentTree`, walking a snapshot of `InputRouter`'s open-overlay list (every root popup is already pushed there by `PushOverlay`) through a new internal close-now member on `IDismissibleOverlay`; for MenuPopup it disposes at once (`Dispose` → `Teardown`, the `Popover.OnDisposing` pattern) without touching the router being disposed. Tested through the `*ForTest` seams, with no real popup HWND | S |

### 5.2 Padding in every public control (rows 42 to 54, NEW-1)

The layout margin and padding contract (merged 2026-10-17) makes Padding part of the content box, but these public controls paint inside `contentArea` while hit-testing, measuring or positioning from (0, 0, Width, Height): AvatarGroup (ERR-42), CodeDisplay pre-paint `InnerBox` and measure (ERR-44), ColorSpectrum, HueSlider and AlphaSlider (ERR-45), ImageView zoom anchor and `CanPan` (ERR-46), ListBox `RowContentRect` and every site derived from it (ERR-47), Pagination (ERR-49), SegmentedControl, whose paint is also off (ERR-50), SegmentedDateTimeField (ERR-51), Slider (ERR-52), Textarea's five `(0, 0, Width, Height)` sites and the native EDIT position (ERR-53), ToggleSwitch (ERR-54) and Breadcrumb (NEW-1).

Approach: one internal helper on `Control` returns the local content box (the rectangle `OnPaintContent` receives, in local coordinates). Every hit-test, pointer mapping and child-position site in these controls reads it, and each `MeasureOverride` adds the box insets through the existing `InflateByBoxInsets`. A setter that changes a border width the box depends on calls `RequestHostLayout()` (CodeDisplay `ShowBorder`, the ColorPicker swatch). Each control gets one test that sets a non-zero Padding and checks that a press on the painted geometry hits it. Textarea's EDIT position is also checked by driving the demo.

### 5.3 Right-button release check (ER-P-T50-b)

`InputRouter.HandleMouseUp` hands the release to the armed control wherever the pointer is, which is right for capture. Left clicks are already filtered (the router raises a click only when the release is over the armed control); right releases are not. The fix is one shared check, not three patches: the router tells the armed control whether the release landed inside it (a flag on the release call or a protected `Control` member set for the duration of `OnMouseUp`). `PresetThumbnailTile`, the Adjustments tile and `ToolRailView.RailButton` raise their right-click only when it is set. A router test drives a right press, a move off the control and a release, and expects no right-click.

### 5.4 Test gaps and tidy

All Win32UI items with disposition test-gap or tidy in the triage note: proposed-controls rows 21 and 22 (PC-21-*, PC-22-*), and the editor follow-ups items whose evidence lies in `src/Darkraise.Win32UI` (ScrubField, NumberInput, Collapsible, RichTooltip, Slider and similar). Owner call OC-1 (section 12) is a Slider change and belongs here. Proposed-controls row 23 closes: each parked ruling stands and is documented (PC-23-*).

## 6. Part B: the image editor

### 6.1 Defects

| ID | Defect | Size |
|---|---|---|
| ER-T84-3 | `"RecentCommands": null` in a settings file throws inside System.Text.Json's `ImmutableArray<string>` converter and fails the whole `EditorSettings` record, so every editor setting reverts. A null-tolerant converter (null reads as empty) on every `ImmutableArray` member reachable from `EditorSettings` (`RecentCommands`, the panel layout's `Order`, the gradient `ColorStops` and `AlphaStops` in `EditorSettingsRecords.cs`), and a JSON test per member. First confirm the failure with a test | S |
| ER-D-T83-a | `SelectionVersion.Next` restarts at 1 after Deselect, so fast Ctrl+D then Ctrl+A can keep the old marching ants; the version becomes a monotonic per-document counter | S |
| ER-T15-1 | `ToggleTab` ignores the tab restriction: in Develop, Window ▸ Layers persists a tab change that never shows; a restricted tab toggle is refused (the command stays enabled only where it can act) | S |
| ER-T17-2 | `PanelTabGroup.Restrict` raises no `ColumnChanged`, so a host calling it directly gets a stale icon strip | S |
| ER-T19-3 | Image ▸ Develop while in canvas-only leaves no way back; entering Develop restores the normal screen mode | S |
| ER-T20-2 | Holding Tab auto-repeats and strobes the panel column; Tab toggles once per press (latched until key-up) | S |
| ER-T21-1 | Renaming one's own layout to a different letter case is refused as a duplicate; the duplicate check skips the layout being renamed, and name lookups use one comparison throughout | S |
| ER-T26-3 | Above 800% zoom the pixel grid's last line falls one device pixel outside the picture | S |
| ER-T38-2 | The histogram keeps analysing every frame while hidden in canvas-only and icon modes; `IsPanelShowing` respects `PaneSuppressed` (the icon-mode flyout case keeps it on while the flyout shows Histogram) | M |
| ER-T43-1 | Thumbnail-size settings written from two threads can leave rows at the older size; the posted closure reads the current setting | S |
| ER-T47-2 | Reset on an imported identity Curves layer records a no-change history step; identity is compared by meaning, not by reference | S |
| ER-T50-4 | A zero-size preset thumbnail gives NaN geometry; a zero-size bitmap paints as empty | S |
| ER-T09-2, ER-T52-2 | A long press released off a rail slot or an adjustment tile swallows that control's next Enter or Space; the latch clears on any mouse-up | S |
| ER-T09-3 | The rail flyout's insets go stale after a density change | S |
| ER-T61-1 | A Develop preset thumbnail render failure is swallowed; it reaches the host's error reporter | S |
| ER-T67-3 | In side-by-side compare the gutter covers one pixel column of the after picture, and an odd-width gutter press lands one pixel past the viewport | S |
| ER-T67-4 | The divider's resize cursor can stay after leaving Split until the pointer moves | S |
| ER-T77-1 | The brush picker keeps editing the previous tool's options after a tool change; a tool change closes it | S |
| ER-T85-2 | A double-spaced query loses the whole-title bonus; the query's internal whitespace is collapsed before matching | S |
| ER-T86-1, ER-T86-2 | Workspace teardown removes the command-search card without disposing it and sends focus to the dying canvas; teardown disposes the card and returns no focus | S |
| ER-T86-3 | The command-search card is not re-centred when the window resizes | S |
| ER-FR-03 | The Navigator thumbnail (and the preset source) composites level 0; it reads the pyramid level nearest the thumbnail size | M |
| ER-T26-2, ER-FR-07 | The checkerboard draws one rectangle per square (hundreds of thousands at Small on 4K). Measure the paint cost first. If it warrants a change, add a tiled bitmap-brush fill to `IDrawingContext` (none exists today) with a per-square fallback for contexts that cannot tile, such as the headless capture context. An unknown `CheckerSize` name reads as Medium (owner call OC-6) | M |
| ER-FR-09 | Develop preset thumbnails render while the presets grid is hidden; rendering waits until the group is shown | S |

### 6.2 Test gaps and tidy

All items with an ER prefix (ER-T, ER-P, ER-D, ER-FR) and disposition test-gap or tidy in the triage note: 117 test gaps and 73 tidy items, less the Win32UI-area ones Part A takes (section 5.4).

### 6.3 Live-check pass

Items whose only open question is what the running app shows. The implementer drives the Win32UI Demo (`tools/app.sh demo start`), observes each, records what was seen with a screenshot path, and files anything wrong as a defect fixed in the same plan: ER-T01-4 (Alt during a scrub), ER-T08-3 (compare badge and guides), ER-T09-4 and ER-T10-5 (hairlines), ER-T09-5 (flyout, hover fill, long press, right-click), ER-T10-7 (view-switch relayout), ER-T14-4 (tab-caption hover), ER-T43-3 (Large/Small thumbnail menu), ER-T78-4 (progress line clipping), ER-P-T23-a (Save and Rename prompts, Manage layouts), ER-P-T25-b (canvas focus and Tab), ER-D-T48 (Properties footer buttons), ER-D-T52 (tile right-click, long press, click-to-apply), ERR-55 (rail flyout state).

## 7. Part C: engine, core, tooling and CI

Defects: XP-59 (EDQUOT, 122 on Linux and 69 on macOS, classifies as disk-full), IS4-6 and XP-35-2 (section 3). Fix: XP-21-1 (section 3). All engine, core, automation, tooling, docs and CI items with disposition test-gap or tidy in the triage note, including `tools/test.sh --project "core,"` rejecting the empty field (XP-119).

## 8. Part D: editor-redesign row 69 and the analysis worker

Facts: `FrameAnalysisTests.BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget` is gated only by `Category=Timing` and a Debug skip. It has no reference-hardware check and is not in a non-parallel collection, so every local Release editor run executes it beside the other Canvas classes. `FrameAnalyzer.Bin` measured 4.15 ms in isolation when it landed (2026-10-15) and runs at 63 to 76 ms now, with no change found in it, the test project or `tools/test.sh` since. Spec 6.1 of the editor redesign says that if the 2 ms budget cannot be met, analysis moves to a copy of the surviving frame on a dedicated worker. That fallback was never built: `ViewportFramePump.Analyse` runs `FrameAnalyzer.Analyze` synchronously on the render lane.

Work, in order:

1. Measure first (systematic debugging): put the test in a `DisableParallelization` collection and run it alone, to separate contention from a real regression. A regression found here is filed as its own register row and debugged there; it does not block steps 2 and 3. **Done 2026-10-18:** `tools/test.sh --project editor BinningATwoMegapixelFrame` in Release, the test alone, best of nine 4.47 ms (log `.superpowers/run/test-editor-20261018-194340.log`), matching the 4.15 ms at landing and Task 70's 4.18 ms. The 63 to 76 ms figures were contention from the parallel Canvas classes; no regression row is filed. This machine is not the reference machine.
2. Build spec 6.1's fallback, copying only frames that are shown. The canvas already decides per frame whether a frame becomes the picture (`CanvasControl.ApplyFrame` drops the measurement of a frame the compare capture withholds and of a superseded spec's frame that `UploadRegion` refuses), so the copy is taken there rather than on the render lane:
   - The render lane stops measuring: `ViewportFramePump.OnFrameAvailable` no longer analyses.
   - The pump's apply callback becomes `Func<IFramePayload, RectI, bool>`, returning whether the frame is now the shown picture: true exactly where `ApplyFrame` publishes the analysis today, false where it drops it. The analysis-free `Action<IFramePayload, RectI>` constructor maps to true.
   - In the drain (UI thread), after the callback returns true and while the payload is still owned, the pump copies the payload's pixels into an `ArrayPool<byte>.Shared` buffer when `FrameAnalyzer.Wants(Analysis, payload.IsPreviewQuality)`, and stores the job in a latest-wins slot (a newer job replaces an unstarted one and returns its buffer). One run is outstanding at a time.
   - The run, on one dedicated analysis worker (a background thread named "Darkraise frame analysis", one per pump, created on first use), rents a result from the existing pool, analyses, returns the buffer, and posts delivery to the UI thread. Delivery drops (recycles) a result older than the last one delivered and any result after disposal. A measurement exception is caught and dropped, so the worker cannot crash the process; the next frame measures again.
   - The canvas's `PublishAnalysis` becomes the delivery callback; its guard that recycles a result arriving after the request was dropped stays. The result pooling and `LatestAnalysis` keep their contracts.
   - Disposal stops the worker, joins it with a timeout and returns every rented buffer.
   - Tests: a slow analyser does not delay frame delivery; a newer job supersedes a queued one; dispose mid-analysis returns every buffer and delivers no result; an older result arriving after a newer one is dropped, so no result is delivered twice.
3. The 2 ms test then pins `FrameAnalyzer.Analyze` itself and runs only on the reference machine. The hardware fingerprint the benchmark harness uses (`tests/Darkraise.Imaging.Benchmarks/HardwareFingerprint.cs`) moves to `Darkraise.Imaging.Testing`, which both the benchmarks and the editor tests reference. That project is `net10.0` and loads in `Darkraise.Tests` on Ubuntu and macOS, so the move drops the type's kernel32 `GlobalMemoryStatusEx` import: memory comes from `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes`, and the `X86Base.CpuId` read keeps its existing `X86Base.IsSupported` guard (Apple silicon has no x86 CPUID). The reference fingerprint, today only in `tests/Darkraise.Imaging.Benchmarks/targets/imaging-benchmarks.json`, becomes a constant in `Darkraise.Imaging.Testing` that the benchmarks' JSON is checked against by a test. The 2 ms test skips elsewhere with a message naming the machine. A second test, `Category=Timing` in the same non-parallel collection with the same Debug skip but not hardware-gated, pins the new UI-thread cost: a drain that copies a 2-megapixel frame for the worker stays under a budget of four times the implementer's measured best of nine, rounded up to whole milliseconds and recorded in the test's summary. Both darkfoto callers of `HardwareFingerprint.Current()` (`tests/Darkfoto.Benchmarks/DfverifyProgram.cs`, `Spikes/SpikeApplication.cs`) already import `Darkraise.Imaging.Testing`, so the type moves to that namespace with `ReferenceFingerprint` and darkfoto needs no edit.

## 9. Part E: deterministic captures and canvas pixels

- **ERR-56, determinism.** Before each capture the harness parks the pointer outside the window and freezes animation phases, so two captures of the same page are identical. Freezing needs one clock seam: `FrameScheduler` is the only reader of time (`Environment.TickCount64`), and the spinner and the other animations are tick-driven from it, so the scheduler reads time through an internal clock the capture harness can pin. Acceptance: two consecutive `tools/capture.sh` runs of the MultiSelect page and the showcase code-editor and data-manager pages produce identical PNGs.
- **ECO-8, canvas pixels.** `Window.CaptureClient` deliberately builds its drawing context without a render target manager, so a retained bitmap cannot be drawn and the canvas paints a bare checkerboard. A new public `ImageEditorWorkspace.KeepPresentedFrameCopy` (default false; the editor cannot reference the demo, so the seam lives on the editor's public surface) makes the canvas keep the last presented frame's pixels, which can be the retained payload's `PixelsBgra` rather than a fresh copy. When the context cannot draw the retained bitmap, the canvas draws those pixels through `IDrawingContext.DrawImageData`, and requests a frame even when no retained bitmap could be allocated. The demo's capture harness sets the flag before it shows an editor page and waits until the workspace reports a first frame. Live painting is unchanged while the flag is false. Acceptance: the Image Editor demo pages show the picture in dark and light captures.
- **ER-FR-02, palette after a killed run.** The persisting party is the framework: when `ApplicationConfiguration.PersistTheme` is set, `DarkraiseApplication` saves the theme on every `ThemeManager.TokensChanged`, which every `SetSurface` raises. A new Win32UI seam, `DarkraiseApplication.SuspendThemePersistence()` returning an `IDisposable` scope, skips persistence while it is open. The capture harness opens it for the whole run, so a run killed by `capture.sh`'s timeout leaves the saved palette unchanged.

## 10. Parts F and G: tall menus and banded interlaced PNG

### 10.1 Part F: MenuPopup taller than the work area (XP-151)

`MenuPopup.CalculateSize` has no cap, and `PopoverPositioner.ClampToWorkArea` pins the bottom edge, so a menu taller than the screen loses its top rows. MenuPopup gains:

- a height cap at the work area;
- a scroll offset applied to paint, `IndexFromY`, `ItemYFromIndex` and the submenu anchor;
- wheel handling;
- scroll-into-view from arrow keys, Home, End and type-ahead;
- the shared scrollbar painter (`Controls/Scrolling/ScrollbarPainter.cs`).

Paint and hit-testing touch only the visible rows. Item heights vary (separators), so rows are located by a prefix sum of item heights. That meets the old T-4.17 acceptance: a 2,000-item ContextMenu opens without a visible delay. `MenuItemsView` is the pattern to reuse. MenuPopup handles no wheel message today, and Windows sends the wheel to the focus window, not to the capture holder, so the owner `Window`'s WndProc forwards `WM_MOUSEWHEEL` to the open root popup (`Popover.RouteMouseWheel` is the precedent). The first task confirms this with a probe in the running demo. A demo entry adds a long context menu.

### 10.2 Part G: banded interlaced PNG decode (XP-48)

`PngDecoder.DecodeInterlaced` allocates the whole image (192 MB at 6000 by 4000, 16-bit) before one `WriteRows`. The sink accepts rows strictly top-down. Approach (owner call OC-14):

- Decode Adam7 passes 1 to 6 into a buffer holding only the even rows, which is half the image.
- Then stream pass 7, which carries every odd row, band by band. Each band interleaves its even rows from the buffer with its odd rows from pass 7 and writes through `WriteRows`.

Peak memory halves, the `IRasterSink` contract and the WIC and BMP decoders stay untouched, and the IDAT plausibility check stays. When pass 7 has no rows (an image one row tall), the even-row buffer is flushed in bands on its own. `PngDecoderTests` and `PngWicParityTests` stay green. A new test, through a recording sink, shows a tall interlaced image arrives in more than one `WriteRows` band. It also checks that the decoder's largest single buffer stays under 60 percent of the full image: band buffers are pooled, and the even-row buffer is the largest allocation. (`GC.GetAllocatedBytesForCurrentThread` counts a total, not a peak, so it is not the measure.)

## 11. Follow-on specs (queued, each brought to the owner)

Each is written after Parts A to G land, through the normal brainstorm and approval gate, and gets its own register rows. Triage facts for each are in the triage note's "Big items" section.

- **XP-9, Win32 interop dedupe (L).** 66 entry points declared in both `Core.NativeMethods` and `Automation.Interop.NativeMethods`, a third copy in `AutomationApp/Internals/WinApi.cs`, five duplicated structs, six DirectWrite interfaces declared twice with the same GUIDs, and two public TrayIcon classes. The Automation one has no known consumer, and removing it breaks public API (owner call OC-15).
- **XP-10, managed JPEG and TIFF codecs (XL).** These plug in behind `IImageCodecBackend` as portable codecs. Risks: the 1,000 ms `open.jpeg24` gate likely needs a SIMD IDCT; rounding parity with WIC; CMYK; hostile-file hardening against the malformed corpus.
- **XP-11, CoreText text backend (L).** It needs a new project, because core forbids native imports and Win32UI's allowlist permits only Windows DLLs. It can be verified only on hosted macOS CI.

## 12. Owner calls

Product preferences triage could not decide. Ruled 2026-10-18 by the Fable review seat on the owner's delegation ("let fable review and decide").

| # | Item | Ruling | Reason |
|---|---|---|---|
| OC-1 | ER-T05-1: the light tone ramp's white end and E5E5E5 stop are nearly invisible | Slider stop mode only draws a 1 px `BorderSubtle` hairline around the track; `range-pickers.md` notes it | The rail has no border because its host-step fill guarantees 3:1 contrast (`range-pickers.md`); a ramp ending at the surface colour loses that guarantee |
| OC-2 | ER-T05-3: ScrubField Sm 22 and Md 26 read similar | Keep | The editor redesign spec fixes the two heights |
| OC-3 | ER-T14-1: the Layers tab strip claims the header's empty area with a hand cursor and does nothing on a click there | The strip measures to its tabs only; the empty area belongs to the header and toggles collapse | `containers.md`: the whole row is the toggle, and only the chevron must not be the hit target |
| OC-4 | ER-T16-2: the Properties summary truncates at 280 px | Keep the ellipsis | 280 is the column default, and a collapsed summary is a hint, not the content |
| OC-5 | ER-T16-3: a black foreground swatch has no outline on the dark surface | Colour swatches get a 1 px `Border` outline | `range-pickers.md`: stroke every swatch with 1 px `Border` |
| OC-6 | ER-T26-2: an unknown `CheckerSize` falls to Small, the costliest | It falls to Medium, through a per-member fallback parameter on `LenientEnumConverter`, not an enum reorder | `LayerThumbnailSize` documents that an unknown name reads as the first size, so the fallback must be per member |
| OC-7 | ER-T26-4: `DocumentRect` is not snapped to device pixels | Snap it, together with ER-T26-3; the frame blit, checkerboard and grid share the snapped rectangle | The editor spec requires whole-device-pixel strokes, and unshared rectangles leave a 1 px seam |
| OC-8 | ER-T64-1: the compare capture keeps a frame buffer (about 33 MB at 4K) while compare is Single | Release it on Single and on disable; the next Split recaptures | Editor spec 6.5: compare costs nothing otherwise |
| OC-9 | ER-FR-01: the Slider origin notch uses `BorderHover` | Keep | The editor spec mandates `BorderHover` for the notch |
| OC-10 | ER-FR-11: the Curves channel colours differ from the histogram hues | Keep | Histogram hues are alpha area fills built to screen-blend; curves are 1 px lines that need saturation; no spec asks for parity |
| OC-11 | ER-D-T61: the demo ships no starter Develop presets | Seed three starter presets in the demo | The presets grid, ER-FR-09 and ER-T61-1 cannot be looked at against an empty store, and every state ships with a demo entry |
| OC-12 | ER-P-T38, ER-T63-5, ER-T58-3: light histogram overlap contrast, the sunken plot, tone-track end contrast | The implementer measures with `ColorHelper` contrast in the live-check pass and changes only what fails; screenshots recorded | Criteria: light-theme overlap fills at least 3:1 against the plot background; the plot fill is `SurfaceSunken` and one visible step from its host (`HoverStepFor`); tone-track ends at least 3:1 against the panel, else OC-1 covers them |
| OC-13 | Row 69: the 2 ms budget | Section 8 as written | Step 3's gating alone turns the local run green, so a regression found in step 1 is its own row and does not block plan 1 |
| OC-14 | XP-48 approach | Section 10.2: buffer the even rows, stream pass 7 | The split is exact: passes 1 to 6 start on even rows with even steps, pass 7 is every odd row |
| OC-15 | XP-9: the unused public Automation TrayIcon | Its own spec decides; the steer is `[Obsolete]` first and removal a release later | No consumer in this repo, darkfoto or the modder, but it is public API |

## 13. Plans, order and registers

| Plan | Part | Contents |
|---|---|---|
| 1 | D | Row 69 measurement and the analysis worker (first: it clears the red local editor run every later plan depends on) |
| 2 | A | Win32UI defects, Padding, right-release check, test gaps, tidy, owner call OC-1 |
| 3 | E | Capture determinism, canvas pixels, palette restore (before plan 4, so the editor's canvas fixes can be seen in a capture) |
| 4 | B | Editor defects, test gaps, tidy, then the live-check pass and owner calls OC-2 to OC-12 |
| 5 | C | Engine, core, tooling and CI |
| 6 | F | Tall menus |
| 7 | G | Banded interlaced PNG |

Each plan is reviewed to convergence before execution and executed subagent-driven (`CLAUDE.md` standing rules). Each ends with a commit on its branch, and its last task writes the closing rulings for its `close` items into the registers.

Registers: the new register `docs/superpowers/registers/2026-10-18-framework-closeout.md` has one row per plan and one per follow-on spec. Each deferred or open row in the six old registers gets one of three notes: assigned to a closeout plan row, closed with its ruling, or out of scope with the repository named.

## 14. Acceptance

1. Every triage item has a final state in the registers: fixed (commit), closed (ruling) or moved to a follow-on spec row.
2. `tools/test.sh --project all` passes in Release on this machine, with the reference-machine-only timing tests skipping by name (and `--exclude-trait Category=Corpus` where the LFS corpus is not checked out).
3. `tools/warnings.sh core` and `tools/warnings.sh win32ui` show no warning the programme added.
4. Dark and light captures of every page a visual change touched have been opened and looked at, and the live-check pass records what it saw.
5. No darkraise process started by the programme is left running (`tools/orphans.ps1`).
