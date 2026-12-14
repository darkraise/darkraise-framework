# Control size changes reach layout

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

## Decisions

- **Source.** The December proof found that assigning `Control.Width` requests no layout, so a wrapped label keeps the height of its old width until another layout pass runs (`docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md`, UX-4 note; ledger ruling of 2026-12-14). On 2026-12-14 the owner asked "how can we fix that issue?" and, to the three options offered (guarded request in the setter, split the setter's two jobs, leave and document), answered "as your recommendation, ensure the performance and memory footprint".
- **Process.** "For the Control.Width/Height fix: fast mode, fast mode for this session, or the full dforge flow?" Owner: "Full dforge flow (Recommended)".
- **Branch.** "Where should the Control.Width/Height fix go?" Owner: "On the December branch". The work is committed on `feat/win32ui-december-scope`, on top of `102fb5a53`. It reopens that branch: the December UI proof is captured, stamped and judged again, and the branch is pushed for CI again, before the owner's E2E check.
- **Performance bar.** "What should count as 'performance and memory footprint held'?" Owner: "Scenes, counts, allocations (Recommended)": the five fixed scenes stay within budgets on the hosted runner; the number of layout passes in each scene equals the base's; a test proves the setters allocate nothing and `Control` gains no instance field; cards-50 and grid-sort medians are measured locally against the base.
- **Scope.** "How far should the Control.Width/Height work go?" Owner: "Both together": the setters are fixed and the framework's internal placement assignments move off the public setters in the same plan.
- **Approach.** "How should a changed Width or Height reach layout?" Owner: "Coalesced before next paint (Recommended)". Rejected: an immediate layout per assignment (two passes for `Width` then `Height`, and two or three where code already calls `PerformLayout` afterwards), and no setter change.
- **State boards.** "Should the proof include annotated before-and-after state boards of the affected surfaces?" Owner: "Yes, boards (Recommended)".
- **Standing decisions kept.** The UI profile's 2026-12-13 decisions apply: the December matrix (960x640, 1200x800 and 1600x1000; Default and Flat in Light and Dark; 100% with 125%, 150% and 200% application zoom for label geometry) and "Retain the existing visual identity and startup defaults". Tests create no window (CLAUDE.md, Testing & Build Gotchas).
- **Not a roadmap epic.** `docs/dforge/roadmaps/framework-improvement.md` names neither this spec nor its register, as it does not name the December ones, so the start gate (framework R1) and gate 11 do not apply.
- **Spec review, 2026-12-14.** A15 ("Is 5% above the base's median the right ceiling for 'performance held'?", three runs each, base and head interleaved): owner "Right". A18 ("Should a size assignment in a process with no message loop do nothing, as today?"): owner "Right". "Should that rule [no new instance field] also cover ContainerControl and Window?": owner "Control + Container (Recommended)", so `Control` and `ContainerControl` gain no instance field and a field on `Window` is allowed. Approval: owner "Approve, keep normal stops (Recommended)".
- **Finish.** CLAUDE.md, Standing Rules: "End of a plan or phase: commit locally, keep the branch, no merge and no push unless told."

Finish: keep

Worktree: in-place

- **CI.** `ci.yml`'s push run covers the portable suite on Linux and the fixed scenes on `windows-latest`; the Win32UI and editor suites run only on Windows, which is this dev host, and in the `windows=true` dispatch. macOS runs no Win32UI code. No platform this change touches is uncovered, so there is no early CI run.

Early CI: none

## Problem

`Control.Width` and `Control.Height` (`src/Darkraise.Win32UI/Controls/Control.cs:245` and `:262`) record the authored size and call `UpdateBounds()`, which repaints a visual node or moves an HWND. They request no layout, unlike `MinWidth`, `MaxWidth`, `MinHeight` and `MaxHeight` just below them, and unlike the rule in CLAUDE.md that a setter which changes the measured size calls `RequestHostLayout()`.

The setters cannot simply call `RequestHostLayout()`, because they serve two callers:

- **Authors** set an explicit size. 139 sites do so while a control is built, 21 change it at run time and 58 are a control sizing itself (the inventory in Appendix A).
- **Framework placement code** uses the same setters to put a child somewhere: 31 sites, of which several run while painting or hit-testing (`HostedControlSlot.Arrange`, `DataGrid.RenderHeaderControl`, `DataGrid.HeaderControlHit`, `CodeDisplay.ArrangeFindBar`). A synchronous layout from those would be a layout started inside a paint. Placement through the public setter also marks the child as explicitly sized, which two hosts already work around (`HostedControlSlot.cs:26-33`, `InlineEditorHost.cs:90-93`).

`RequestHostLayout()` is synchronous and has no general re-entrancy guard (`FrameTimer._layoutDepth` counts nesting only while a window's frame timer is on). Many run-time sites already ask for layout after assigning (`SplitButton.ApplySize`, `TagsInput.OnThemeChanged`, `Textarea`'s resize drag, the `Sidebar` animation tick), so a synchronous request in the setter would add a pass to each of them.

## Design

### 1. A coalesced layout request

`Control` gains one internal operation, the *pending host layout request*:

- It finds the control's host by the walk of `RequestHostLayout()` (`Control.cs:1892-1904`): the nearest ancestor that is not a visual node, else the owner window. The host found is recorded only when it is attached: it is a `Window`, or has a window handle, or has an `OwnerWindow`. A control that is its own host by that walk (a `Window`, whose own `WM_SIZE` lays it out) and a control whose walk ends at an unattached parent (a tree under construction, where no node is a visual node yet) request nothing.
- It records the host in a per-thread set of hosts awaiting layout. A host is in the set at most once. Recording an already recorded host does nothing and allocates nothing.
- When the set goes from empty to non-empty it schedules one flush on the UI thread through the existing `MessageLoop.BeginInvoke`. The posted flush runs before the next input message and, unless the invoke drain has yielded (`MessageLoop.cs:341`), before the next `WM_PAINT`. Every paint entry flushes the entry of its own host first, before the update region is read and before `BeginPaint`, so the invalidations the pass makes belong to that same paint: `Window.HandleRetainedPaint` (`Window.cs:2759-2772`) and the three other HWND paint entries (`Popover.cs:1317-1318`, `MenuPopup.cs:594`, `NotificationBanner.cs:279`). This is what makes the request precede a paint forced with `UpdateWindow` or `RedrawWindow`, which the scenes, the capture harness and `UpdateRenderHostNow` all use.
- The flush lays out each recorded host once, in request order, through `Control.LayoutHost`, so it takes part in frame timing like any other host layout. It takes the recorded hosts and empties the set before the first pass, inside a try/finally that leaves the set empty whatever a pass throws; the exception propagates to the dispatcher and later hosts of that flush are not laid out. It reuses one buffer and allocates nothing. A host that is disposed is skipped. Hosts recorded while a flush runs are laid out by one further round of the same flush; hosts recorded during that second round are dropped, with one debug line naming their types, the bound `OnResponsiveStateChangedLate` already uses (`ContainerControl.Responsive.cs:110-125`). A request made inside `BatchHostLayouts` is recorded in the pending set, not the batch; the batch-end pass of that host clears it (`Control.cs:1864-1868`).
- **A layout pass of the recorded host removes it from the set when the pass ends**, at one of six points: `LayoutHost` and the batch end (`Control.cs:1878`, `:1866`), `ContainerControl.Add` and `Remove` (`ContainerControl.cs:146`, `:166`), the base `ContainerControl.PerformLayout` (`ContainerControl.cs:437`) and `Window.ArrangeClientArea` (`Window.cs:1096`), including a pass that returns early. The clear in the base `PerformLayout` tests `IsVisualNode` first and reads no thread-static for a visual node, because that method runs once per nested container of every pass. A `RequestHostLayout()` after an assignment therefore absorbs the request, and an assignment made during a pass of its host starts no further pass. This is the re-entrancy guard; no depth counter is added. **Only a pass of the recorded host absorbs a request**: a `PerformLayout()` of the control itself, of its parent or of any other visual-node container does not. A direct `PerformLayout()` call on a host whose override does not reach the base method (31 of the 39 Win32UI overrides do not call base), and on a `Window` with no handle (`Window.cs:1087-1088`), clears nothing: the request is flushed as one further pass.
- While `IsResolvingResponsive` is true the request is suppressed, as `RequestHostLayout()` and `UpdateBounds()` already are.
- **Without a scheduler nothing is recorded.** The set is `[ThreadStatic]`, as `_batchedHosts` is (`Control.cs:1843-1844`); `MessageLoop` itself is process-wide. A request is recorded only when the calling thread is the UI thread and its pump is running or promised (`MessageLoop.CheckAccess()` and `MessageLoop.IsRunning || MessageLoop.IsPumpPending`, `MessageLoop.cs:307`, `:285`, `:302`), or when a test scheduler is installed on the calling thread. Otherwise it is dropped, which is today's behaviour, and `BeginInvoke` is not called. No host is retained by a thread that never flushes.
- **The test seam** is internal and `[ThreadStatic]`, installed through a disposable scope whose `Dispose` empties the thread's set; it records without posting and exposes the flush. Tests that use it are synchronous and create no window. Geometry statements (A1, A2, A5, A11) use a non-visual test host that overrides `PerformLayout` to arrange against fixed client bounds and count calls, as `FakeHost` does (`tests/Darkraise.Win32UI.Tests/ContainerControlTests.cs:44-70`), with `OwnerWindow` set to a never-shown `Window` so that it counts as attached. Count statements on a window (A3, A6, A7, A10, A14, A21) use a never-shown `Window` laid out with `ArrangeForHostTest` and count passes through `FrameTimed` and `TimeFrameForTest`.
- **Counters.** The operation keeps internal per-thread counters for tests (recorded, dropped by reason: no host, no scheduler, resolving responsive, second-round drop; flushed), as `InvalidateCountForTest` does for repaints (`Control.cs:1800`), so a negative test asserts why nothing happened and not only that the set is empty.

The existing synchronous `RequestHostLayout()` and every setter that calls it are unchanged.

### 2. The setters

`Width` and `Height` keep their current bookkeeping and bounds update, and make a pending host layout request when the assignment changes the authored size or the explicit flag (`value > 0`). Re-asserting the current authored value requests nothing. `X` and `Y` are out of scope.

### 3. Placement leaves the public setters

`Control` gains one internal *authored-size operation*: the body of today's setters (authored bookkeeping, explicit flag, bounds update) with no request. The public setters become that operation followed by the request of §2. No arranged-size setter is added: a site that only needs the arranged size calls the existing `SetVisualBoundsSilently` (`Control.cs:1736-1748`) with its current position, and the plan confirms per site that the caller already invalidates (as `NodeGraph.Overlay.cs:33` and `:62` do) or adds the `Invalidate()`; a new setter is added only if the plan shows a site that needs one. Appendix A fixes what happens to each of the 31 placement sites:

- **Drop** — the assignment is followed by `ArrangeOverride` or `PerformLayout` with the same size, so it is redundant: it is deleted (or replaced by `SetVisualBoundsSilently` where the arranged size is needed before the arrange). Drop also stops marking the target as explicitly sized, which `ContainerControl.RequestHostLayoutIfNeeded` reads to skip its walk-up (`ContainerControl.cs:229`); the plan checks each Drop target that is a container for an added host pass on `Add` or `Remove`.
- **Stays authored** — the site depends on the authored value being read by a later measure. It keeps the public setter. Such a site requests nothing while its value is unchanged, its request is absorbed when it runs inside its host's layout pass, and otherwise it costs one host pass at the flush when the value really changes. The two editor sites are in this class; the editor has no access to Win32UI internals and needs none.
- **Preserve** — `DataGrid.RenderHeaderControl` and `HeaderControlHit` rely by accident on the previous placement being read back as an explicit size by `HeaderControlFit`. They keep today's pixels through the authored-size operation, which records the size as the old setter did without requesting layout. The accident itself is registered as follow-up work, not fixed here.

`HostedControlSlot` and `InlineEditorHost` keep the size intent they capture: the slot reads it in `Fit` (`HostedControlSlot.cs:29-46`) and cannot read the authored size otherwise.

The plan commits the placement moves and the self-size moves of §4, which request nothing and change no pass count, before the setter request of §2, so §2 is one commit that can be reverted alone.

### 4. Run-time authored sites

The 21 run-time authored sites and the run-time self-size sites keep the public setter, with the exceptions named here. Sites followed by `RequestHostLayout()` (`SplitButton.cs:189`, `TagsInput.cs:497`, `Textarea.cs:672`) cost the same passes as today. Self-size sites that relay out locally, `Sidebar.cs:422`, `:508`, `:512` (`RelayoutRail` lays out the Sidebar's parent and the Sidebar, `Sidebar.cs:490-496`, not the window) and `GraphPanel.cs:35-36`, move to the authored-size operation of §3 (no request) and run exactly today's passes. `Sidebar.cs:615` and the editor's `PlaceCommandSearch` keep the public setter and cost one host pass at the flush when the value changes. Sites that lay out nothing today (for example the `Sidebar` width setters, `RichTooltip.ApplyTokens`, the Draml and generated `{Bind}` pushes, the editor's rulers) gain one pass before the next paint: that is the fix.

## UI/UX contract

**UI/UX depth:** feature — base `Control` sizing changes under every control, and 28 of the 31 placement sites, in the DataGrid, TreeView, CodeDisplay and NodeGraph, are rewritten (Toast and the two editor sites keep the public setter)

### UI

- **UI-1** — No surface changes its settled appearance except where UX-1 corrects stale geometry. Boards, before (`102fb5a53`) and after, in Dark and Light:
  `artifacts/win32ui-review/boards/size-layout/cards.png` (wrapped-label cards: default, edited, width changed, resized),
  `.../grid.png` (DataGrid: header controls left, centre and right aligned, hosted cell controls, inline text, number, combo and date editors open),
  `.../graph.png` (NodeGraph: minimap, zoom toolbar, node and edge toolbars, node, edge and annotation label editors, at two zooms),
  `.../code.png` (CodeDisplay find and replace bar: closed, find, find and replace),
  `.../shell.png` (Toast stack, Sidebar expanded, collapsing and collapsed, TagsInput, ThemeSettings, StatusBar, RichTooltip),
  `.../editor.png` (Image Editor: control rows, rulers, command search).
- **UI-2** — Theme and preset changes leave every board surface at the size its tokens give (FindReplaceBar, TagsInput, StatusBar, TimelineStrip, RichTooltip), in Default and Flat.

### UX

- **UX-1** — A run-time change of a control's explicit `Width` or `Height` is laid out before the window next paints: the control takes its new size, a wrapped label takes the height of its new width, and following siblings and the scroll range move with it. No manual layout call is needed.
- **UX-2** — State matrix of a size assignment:

  | State | Result |
  |---|---|
  | value grows or shrinks | one layout of the host before the next paint |
  | several assignments to one or many controls of a host | still one layout of that host |
  | followed by an explicit layout of the host | that layout only; nothing later |
  | same authored value again | nothing |
  | value 0 | the explicit size is cleared; the control returns to its natural or stretched size after the pass |
  | control not attached | nothing until it is attached |
  | made during a layout pass of its host | absorbed by that pass |
  | made during paint or hit-testing by a framework host | no request at all |
  | top-level window sizing itself | its own resize layout, nothing added |
  | worst case: 1,852 controls (cards-50), every title edited in one step | one layout pass |

- **UX-3** — The placement surfaces behave as before by pointer and by keyboard: an inline editor opens on its cell and takes focus; header and cell hosted controls hit-test where they paint; the find bar follows the editor's size; the NodeGraph label editor follows pan, zoom and node drags; node and edge toolbars follow hover and selection; the minimap follows its resize grip; toasts stack; the Sidebar animates its collapse.

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The after boards equal the before boards pixel for pixel outside the regions UX-1 corrects and the animated or caret regions the December proof already lists (sort arrow, caret strip, dark editor border). Every difference is listed with its cause. |
| OP-2 | Proven on Windows at 960x640, 1200x800 and 1600x1000, Default and Flat, Dark and Light, at 100% and at 125%, 150% and 200% application zoom for the label cards. |
| OP-3 | Performance: every fixed scene reports the same median layout passes per frame (`passes=`) as at `102fb5a53`; the hosted scenes run is `budget: within`; the local NativeAOT frame and action medians of cards-50 and grid-sort-100k, three runs each, are at most 5% above the base's. |
| OP-4 | Memory: `Control` and `ContainerControl` declare no new instance field (a field on `Window` is allowed); a changed assignment allocates nothing once its host is recorded; a flush allocates nothing; the pending set never holds a host twice and is empty after a flush. |
| OP-5 | Declared deviation: a size read straight after an assignment shows the previous arrangement until the pass runs, as today. A thread with no message loop gets no automatic layout, as today. Re-asserting the current authored value over a different arranged value still overwrites the arranged size with no layout, as today (`Control.cs:253-258`). An assignment made during a pass of its host to a control that pass has already arranged is absorbed and is not laid out until the next pass, as today. |
| OP-6 | Out of scope: `X` and `Y`; consumers' own code; the DataGrid header fit accident (registered); keyboard and focus order, which no site changes. |
| OP-7 | Compatibility: a consumer that places a child calls `ArrangeOverride` and does not assign `Width` or `Height`; an assignment is an authored size and costs one host pass when it changes. CLAUDE.md (Win32UI Contracts) and `docs/win32ui/extending-controls.md` say so. |

## Acceptance

A1. [test, high] UX-1: A wrapped label and a sibling sit in a vertical stack under a host; assigning the label a narrower `Width` lays the host out zero times before the flush, and after the flush the label has the wrapped height of the new width and the sibling's `Y` has moved by the difference.
A2. [test, high] UX-2: Assigning `Width` and `Height` on each of several controls under one host results in exactly one layout pass of that host at the flush.
A3. [test, high] UX-2: An assignment followed by `RequestHostLayout()`, or by a pass of the host that ends at a clearing point (`Window.ArrangeForHostTest`, or a container on the base `PerformLayout`), results in exactly one pass and the flush then runs none; followed by a direct `PerformLayout()` on a host whose override does not call base, the flush runs one.
A4. [test, neg, high] UX-2: With the test scheduler installed, re-asserting the current authored value, assigning on a detached control or on a control whose parent is not attached, assigning while `IsResolvingResponsive`, and assigning during a layout pass of the control's host each cause no layout pass beyond the one already running, and the dropped-by-reason counter names the reason where a request was dropped.
A5. [test, high] UX-2: Assigning `Width = 0` to an explicitly sized control clears `HasExplicitWidth`, and after the flush the control has its natural or stretched width.
A6. [test, neg, high] UX-2: With the test scheduler installed, a top-level window assigning its own `Width` or `Height` records no pending request; a child that is not a visual node assigning its size records its parent host, not itself.
A7. [test, neg, high] UX-2: With the test scheduler installed, painting and hit-testing a DataGrid with hosted cell controls and header controls, a TreeView with hosted row controls, and a CodeDisplay with its find bar open, one hundred times each, under a never-shown `Window` arranged with `ArrangeForHostTest` so each hosted control has an owner window, records no pending request and runs no host layout pass.
A8. [test, neg, high] UX-3: None of the methods Appendix A marks Drop or Preserve assigns another control's `Width` or `Height` through the public setter.
A9. [test, high] UX-3: A control with no explicit size, hosted in a DataGrid cell, a TreeView row or an inline editor and then painted, reports `HasExplicitWidth` and `HasExplicitHeight` false (at `102fb5a53` both read true after the first paint); one with an explicit size still measures at its authored size.
A10. [test, high] UX-3: Each `Sidebar` animation tick with the Sidebar under a visual-node panel that is not the host, each `Textarea` resize-drag move with a displacement, `SplitButton.Size` and a theme change on a window holding a FindReplaceBar and a TagsInput run the same number of host layout passes as at `102fb5a53` (the theme change at most two).
A11. [test, high] UX-1: A size change made where nothing laid out before (`Sidebar.ExpandedWidth` while expanded, a Draml `{Bind}` push to `Width`, `RichTooltip` tokens) results in one host pass at the flush.
A12. [demo, high] UI-1: The six before and after boards exist in Dark and Light, annotated with contract IDs, and match as OP-1 says. The before boards are captured at the spec commit, whose `src` tree equals `102fb5a53`'s, before the first source change.
A13. [demo, high] UI-2: After switching Dark to Light and Default to Flat on the shell board's page, every listed control has the size of a fresh launch in that theme and preset.
A14. [test, high] OP-3: Each of the five scenes of `SceneCatalog`, mounted in a never-shown `Window` (`ArrangeForHostTest(960, 640)`) with `FrameTimed` subscribed and the test scheduler installed, run for its first twenty steps with the paint-entry flush and `TimeFrameForTest` after each, reports per step the layout pass counts measured the same way at `102fb5a53`; the plan records those counts and the test asserts them as literals.
A15. [demo, confirmed] OP-3: The hosted scenes dispatch reports `budget: within`, each scene's median passes per frame (`passes=`) equals the base's, and the local NativeAOT medians of cards-50 and grid-sort-100k (frame and action, three runs each, base and head runs interleaved) are at most 5% above the base's.
A16. [test, high] OP-4: Ten thousand changed `Width` and `Height` assignments on attached controls, made after the first has recorded the host, allocate zero bytes on the calling thread; one thousand cycles of a changed assignment followed by a flush, after a warm-up cycle, allocate zero bytes on the calling thread; `Control` and `ContainerControl` each declare the same number of instance fields as at `102fb5a53`.
A17. [test, neg, high] OP-4: With the test scheduler installed the pending set holds each host at most once, and is empty after a flush and after any clearing pass of its last host; on a thread with no scheduler it stays empty however many assignments are made.
A18. [test, confirmed] OP-5: On a thread that is not the UI thread of a running or promised pump and has no test scheduler, an assignment records nothing, lays out nothing, calls no `BeginInvoke` and counts one drop for the reason "no scheduler".
A19. [test, high] OP-1: The Win32UI and editor suites fail no test at the head that they pass at `102fb5a53`, and no existing test is changed except those this spec's sites require, each named in the plan; and `Win32UINativeReferenceTests` reports no difference from its committed baseline, or the baseline changes in the same commit with the reason named in the plan.
A20. [demo, high] OP-2: The label cards are proven at the three window sizes, both presets, both themes and the four zoom levels.
A21. [test, high] UX-1: With a request pending for a window and its scheduled flush not yet run, the window's paint entry lays the window out before rendering: that frame's `FrameTimings.LayoutPasses` counts the pass, the set no longer holds the window, and the scheduled flush then runs none. The entry flush is a method shared by `HandleRetainedPaint` and a test seam beside `TimeFrameForTest`.
A22. [demo, high] UI-1: `docs/dforge/ui-ux/proofs/2026-12-13-win32ui-december.md` is captured again at the head, stamped with the head commit and judged, its UX-4 note no longer reports the stale label height, and the push run of the head on `feat/win32ui-december-scope` is green.
A23. [demo, high] OP-7: CLAUDE.md (Win32UI Contracts) and `docs/win32ui/extending-controls.md` each state that assigning `Width` or `Height` is an authored size laid out before the next paint, and that code placing a child arranges it and does not assign its size.

## Riskiest assumption

That a layout already following an assignment is a pass of the recorded host, that one posted flush plus the paint-entry flush reaches every kind of host before it paints, and that the six clearing points are sufficient. Evidence for the ordering: Windows delivers `WM_PAINT` only when the queue holds no other message (https://learn.microsoft.com/windows/win32/gdi/wm-paint), and `MessageLoop.BeginInvoke` posts `WM_INVOKE` to the dispatcher window (`src/Darkraise.Win32UI/Core/MessageLoop.cs:203-208`); `ContainerControl.OnResponsiveStateChangedLate` already defers one relayout this way (`ContainerControl.Responsive.cs:114-125`). Evidence for the clearing point: every host layout the framework counts enters through `FrameTimer.EnterLayout` (`ContainerControl.cs:146`, `:166` and `:437`, `Control.cs:1866` and `:1878`, `Window.cs:1096`), read on 2026-12-14. Not yet shown: that every run-time site whose follow-up layout is local has been found (the Sidebar tick and `GraphPanel` were found by the spec review); hosts whose `PerformLayout` override bypasses those entry points (39 overrides exist in Win32UI, one more in the editor), where a request survives the pass and costs one extra pass at the flush; and paints forced with `UpdateWindow` or `RedrawWindow` before the posted flush, which only the paint-entry flush covers. unverified — the plan's first task verifies it: it builds the request with its test seam and counts passes (a) per scene step as A14 says, (b) per Sidebar tick with the Sidebar under a visual-node panel, (c) per Textarea drag move and per theme change, and (d) asserts new geometry in a frame painted through the paint entry with the scheduled flush not yet run; it stops if a count rises or (d) shows the old geometry.

## Appendix A: the inventory

249 assignments through the public setters were found in `src/Darkraise.Win32UI`, `src/Darkraise.Imaging.Editor` and the generator on 2026-12-14, none uncertain: 139 at construction, 21 authored at run time, 58 self-size, 31 placement. Construction sites and self-size sites keep the public setter and are not listed. W is `src/Darkraise.Win32UI/`, E is `src/Darkraise.Imaging.Editor/`.

### Placement sites (31)

| Site | Method | Runs in | Resolution |
|---|---|---|---|
| W/Controls/NodeGraph/GraphZoomControls.cs:237-238 | `ToolbarGrid.PerformLayout` | layout | Drop (arrange with the same rectangle follows) |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:109-110 | `SyncPanelBounds` | layout, options change, grip drag | Drop to `SetVisualBoundsSilently` (`GraphMinimap.MeasureOverride` returns its arranged `Width` and `Height`, not the authored size, so the panel's layout that follows measures the same value) |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:143-144 | `SyncOverlayBounds` | layout | Drop to `SetVisualBoundsSilently` |
| W/Controls/Toast.cs:274 | `Toast.PerformLayout` | layout | Stays authored (`NotificationCard.MeasureOverride` reads the authored width) |
| E/Controls/ControlRow.cs:64 | `ControlRow.ArrangeOverride` | layout | Stays authored (the label measures at its authored width) |
| E/ImageEditorWorkspace.cs:2746 | `PlaceCommandSearch` | layout and chrome events | Stays authored; followed by `searchOverlay.PerformLayout()` |
| W/Controls/CodeDisplay.FindBar.cs:158-159 | `ArrangeFindBar` | paint, input, caret | Drop |
| W/Controls/DataGrid.Editing.cs:515-516 | `FocusCompositeEditor` | begin edit | Drop |
| W/Controls/DataGrid.HeaderHost.cs:103-104 | `RenderHeaderControl` | paint | Preserve |
| W/Controls/DataGrid.HeaderHost.cs:153-154 | `HeaderControlHit` | hit-test | Preserve |
| W/Controls/HostedControlSlot.cs:50-51 | `Arrange` | paint, hit-test | Drop |
| W/Controls/InlineEditorHost.cs:138-139 | `FocusTextEditor` | begin edit | Drop |
| W/Controls/NodeGraph/NodeGraph.LabelEdit.cs:141-142, 147-148, 157-158 | `PlaceLabelEditor` | open, pan, zoom, drag | Drop |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:265-266 | `SyncNodeToolbars` | hover, selection | Drop to `SetVisualBoundsSilently` (the toolbar's own layout follows) |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:342-343 | `SyncEdgeToolbars` | hover, selection | Drop to `SetVisualBoundsSilently` |

### Run-time authored sites (21)

| Site | Today lays out afterwards |
|---|---|
| W/Controls/Sidebar.cs:615 | local `PerformLayout()` only, not a host pass |
| W/Controls/SplitButton.cs:183 | yes, `RequestHostLayout()` |
| W/Controls/TagsInput.cs:493-494 | yes, `RequestHostLayout()` |
| W/Controls/FindReplaceBar.cs:144-154 (eleven) | only through the window's batched theme layout |
| W/Controls/RichTooltip.cs:107 | no |
| W/Draml/DramlBuilder.cs:471, 473 | no |
| Darkraise.Win32UI.Generators/DruiGenerator.cs:556 (emitted) | no |
| E/ImageEditorWorkspace.cs:2179-2180 | no |

### Run-time self-size sites the plan must count passes on

Each site is resolved in the plan as either no-request (the authored-size operation, passes unchanged; §4 names `Sidebar.cs:422`, `:508`, `:512` and `GraphPanel.cs:35-36`) or public setter (one more host pass at the flush where nothing absorbs it, stated per site).

`Sidebar.cs:335`, `:350`, `:422`, `:508`, `:512`; `Textarea.cs:671`; `ThemeSettings.cs:192`, `:220`, `:227`; `StatusBar.cs:173`; `TimelineStrip.cs:127`; `WindowDialog.cs:1155-1156`, `:1312-1313`; `GraphPanel.cs:35-36` (inside its own layout); `Control.Responsive.cs:125`, `:128` (suppressed while resolving).

### Tests that pin today's behaviour

`ContainerControlTests.cs:176-221`, `TagsInputTests.cs:527-540`, `TextareaTests.cs:160-164`, `DockPaneTests.cs:629-632`, `OverflowTests.cs:146-159`, `Responsive/ResponsiveSuppressionTests.cs:56-71`, `MarqueeTests.cs:385-403` (paint must not re-enter host layout), `TransitionThemeRelayoutCycleTests.cs:79-89` (at most two passes per theme change), `Diagnostics/LayoutTimingTests.cs`, `frame-counters-fixed-scenes.acceptance.cs`.

## Review rulings

Fable, one round on 2026-12-14 with the critic folded in (`.dforge/spec-review-2026-12-14-control-size-layout-design-1-report.md`). Every ruling is applied above.

- R1. Absorption — only a pass of the recorded host absorbs a request; the locally relaying self-size sites (`Sidebar.cs:422`, `:508`, `:512`, `GraphPanel.cs:35-36`) move to the authored-size operation; A10's Sidebar sits under a visual-node panel that is not the host.
- R2. Host definition — the host found is recorded only when it is attached; a control that is its own host and one whose walk ends at an unattached parent request nothing.
- R3. Scheduler — the set is `[ThreadStatic]`; a request is recorded only on the UI thread with a running or promised pump, or under a test scheduler; otherwise no record and no `BeginInvoke`.
- R4. Clearing points — six named points clear a host; the base `PerformLayout` tests `IsVisualNode` before any thread-static read; a direct call on an override that skips base clears nothing and costs one further pass.
- R5. A3 — reworded for clearing points and for hosts whose override skips base.
- R6. Paint ordering — the posted flush precedes the next input; every paint entry flushes its own host before the update region is read, which is what covers forced paints.
- R7. A21 added — the paint-entry flush lays the window out in the frame it paints.
- R8. Flush semantics — set emptied first inside try/finally, a disposed host skipped, one further round for hosts recorded during the flush and then a drop with a debug line, requests inside a batch go to the pending set.
- R9. Test seam — internal, `[ThreadStatic]`, a disposable scope; the two kinds of headless host the statements use are named.
- R10. A4, A6, A7 and A17 — each now runs with the test scheduler installed, so it can fail.
- R11. A14 — replaced by per-step pass counts of the five `SceneCatalog` scenes asserted as literals measured at `102fb5a53`.
- R12. OP-3 and A15 — "mean" becomes the median the scene report prints (`passes=`).
- R13. A16 — also one thousand assignment-and-flush cycles with zero bytes allocated.
- R14. A9 — "reports", with today's value stated; Drop targets that are containers are checked for an added host pass on `Add` or `Remove`.
- R15. §3 — the sentence removing the intent capture of `HostedControlSlot` and `InlineEditorHost` is deleted; the capture stays.
- R16. A22 added — the December proof is captured, stamped and judged again and the head's push run is green.
- R17. A12 — the before boards are captured at the spec commit, before the first source change.
- R18. Riskiest assumption — restated around host-pass absorption, the paint-entry flush and the six clearing points, with a check that can detect each.
- R19. A19 — `Win32UINativeReferenceTests` added.
- R20. OP-5 — two further deviations that already hold today are declared.
- R21. UI/UX depth line — 28 of the 31 placement sites are rewritten.
- R22. Claims checked and standing — the setters, the suppression while resolving, the appendix counts and lines, the minimap measure, the header accident, the find-bar Drop and the pinned tests match the code.

## Critic findings

Critic: 1 Blocker, 3 High (4 fixed, 0 answered), 5 Medium, 2 Nit (in Fable's review).

- [Blocker] §4 — self-size sites kept on the public setter would add a window pass per Sidebar animation tick. Fixed by R1.
- [High] §1 — "has a scheduler" was defined against a per-thread dispatcher that does not exist. Fixed by R3.
- [High] §1 — the host walk of `RequestHostLayout()` records unattached parents and the window itself. Fixed by R2.
- [High] §1 — the paint-entry flush carried "before next paint" with no acceptance and only `Window` covered. Fixed by R6 and R7.
- [Medium] §1 — "any layout pass of a host clears it" had no single place to live. Applied: R4 and R5.
- [Medium] §1 — the flush had no defined outcome for a throw, a disposed host or hosts that re-record each other. Applied: R8.
- [Medium] §3 — a new arranged-size setter beside two existing ones. Applied: §3 uses one authored-size operation and the existing `SetVisualBoundsSilently`.
- [Medium] OP-6 — consumers' code is out of scope but the behaviour change reaches it. Applied: OP-7 and A23.
- [Medium] §1 — nothing shows why a size change did not reach layout. Applied in part: per-thread test counters by reason (§1, A4, A18); no DEBUG line for a missing pump, which every headless test run would print.
- [Nit] §3 — removing the intent capture was extra scope. Applied: R15.
- [Nit] §3 — no way back short of reverting everything. Applied: the placement and self-size moves are committed before the setter request.
