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

- It finds the control's host exactly as `RequestHostLayout()` does: the nearest ancestor that is not a visual node, else the owner window. A control with no host (detached, or a top-level window, whose own `WM_SIZE` lays it out) requests nothing.
- It records the host in a per-thread set of hosts awaiting layout. A host is in the set at most once. Recording an already recorded host does nothing and allocates nothing.
- When the set goes from empty to non-empty it schedules one flush on the UI thread through the existing `MessageLoop.BeginInvoke`. Posted messages are delivered before `WM_PAINT`, so the flush precedes the next paint. A window's paint entry also flushes that window's own entry first, for paints forced synchronously.
- The flush lays out each recorded host once, in request order, through `Control.LayoutHost`, so it takes part in `BatchHostLayouts` and in frame timing like any other host layout.
- **Any layout pass of a host removes that host from the set when the pass ends.** An explicit `PerformLayout()` or `RequestHostLayout()` after an assignment therefore absorbs the request, and an assignment made during a pass of its host starts no further pass. This is the re-entrancy guard; no depth counter is added.
- While `IsResolvingResponsive` is true the request is suppressed, as `RequestHostLayout()` and `UpdateBounds()` already are.
- **Without a scheduler nothing is recorded.** A thread whose message loop has no dispatcher window cannot run a posted flush and will never paint, so the request is dropped, which is today's behaviour. Tests install a per-thread test scheduler seam to observe and run the flush. No host is retained by a thread that never flushes.

The existing synchronous `RequestHostLayout()` and every setter that calls it are unchanged.

### 2. The setters

`Width` and `Height` keep their current bookkeeping and bounds update, and make a pending host layout request when the assignment changes the authored size or the explicit flag (`value > 0`). Re-asserting the current authored value requests nothing. `X` and `Y` are out of scope.

### 3. Placement leaves the public setters

`Control` gains an internal arranged-size setter that writes the arranged width and height and updates bounds, with no authored bookkeeping and no request. Appendix A fixes what happens to each of the 31 placement sites:

- **Drop** — the assignment is followed by `ArrangeOverride` or `PerformLayout` with the same size, so it is redundant: it is deleted (or replaced by the arranged-size setter where the bounds update is needed before the arrange).
- **Stays authored** — the site depends on the authored value being read by a later measure. It keeps the public setter. Such a site requests nothing while its value is unchanged, its request is absorbed when it runs inside its host's layout pass, and otherwise it costs one host pass at the flush when the value really changes. The two editor sites are in this class; the editor has no access to Win32UI internals and needs none.
- **Preserve** — `DataGrid.RenderHeaderControl` and `HeaderControlHit` rely by accident on the previous placement being read back as an explicit size by `HeaderControlFit`. They keep today's pixels through an internal operation that records the size as the old setter did without requesting layout. The accident itself is registered as follow-up work, not fixed here.

`HostedControlSlot` and `InlineEditorHost` stop capturing and restoring the size intent their own writes used to clobber, where the plan shows the capture is now dead code.

### 4. Run-time authored sites

The 21 run-time authored sites and the run-time self-size sites keep the public setter. Those that already lay out afterwards cost the same number of passes as today, because that layout absorbs the request. Those that lay out nothing today (for example the `Sidebar` width setters, `RichTooltip.ApplyTokens`, the Draml and generated `{Bind}` pushes, the editor's rulers) gain one pass before the next paint: that is the fix.

## UI/UX contract

**UI/UX depth:** feature — base `Control` sizing changes under every control, and 31 placement sites in the DataGrid, TreeView, CodeDisplay, NodeGraph, Toast and the editor are rewritten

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
| OP-3 | Performance: every fixed scene reports the same mean layout passes per frame as at `102fb5a53`; the hosted scenes run is `budget: within`; the local NativeAOT frame and action medians of cards-50 and grid-sort-100k, three runs each, are at most 5% above the base's. |
| OP-4 | Memory: `Control` declares no new instance field; a changed assignment allocates nothing once its host is recorded; the pending set never holds a host twice and is empty after a flush. |
| OP-5 | Declared deviation: a size read straight after an assignment shows the previous arrangement until the pass runs, as today. A thread with no message loop gets no automatic layout, as today. |
| OP-6 | Out of scope: `X` and `Y`; consumers' own code; the DataGrid header fit accident (registered); keyboard and focus order, which no site changes. |

## Acceptance

A1. [test, high] UX-1: A wrapped label and a sibling sit in a vertical stack under a host; assigning the label a narrower `Width` lays the host out zero times before the flush, and after the flush the label has the wrapped height of the new width and the sibling's `Y` has moved by the difference.
A2. [test, high] UX-2: Assigning `Width` and `Height` on each of several controls under one host results in exactly one layout pass of that host at the flush.
A3. [test, high] UX-2: An assignment followed by an explicit `PerformLayout()` of the host, or by `RequestHostLayout()`, results in exactly one pass, and the flush then runs none.
A4. [test, neg, high] UX-2: Re-asserting the current authored value, assigning on a detached control, assigning while `IsResolvingResponsive`, and assigning during a layout pass of the control's host each cause no layout pass beyond the one already running.
A5. [test, high] UX-2: Assigning `Width = 0` to an explicitly sized control clears `HasExplicitWidth`, and after the flush the control has its natural or stretched width.
A6. [test, neg, high] UX-2: A top-level window assigning its own `Width` or `Height` records no pending request; a child that is not a visual node assigning its size records its parent host, not itself.
A7. [test, neg, high] UX-2: Painting and hit-testing a DataGrid with hosted cell controls and header controls, a TreeView with hosted row controls, and a CodeDisplay with its find bar open, one hundred times each, records no pending request and runs no host layout pass.
A8. [test, neg, high] UX-3: None of the methods Appendix A marks Drop or Preserve assigns another control's `Width` or `Height` through the public setter.
A9. [test, high] UX-3: A control with no explicit size, hosted in a DataGrid cell, a TreeView row or an inline editor and then painted, still reports `HasExplicitWidth` and `HasExplicitHeight` false; one with an explicit size still measures at its authored size.
A10. [test, high] UX-3: Each `Sidebar` animation tick, each `Textarea` resize-drag move with a displacement, `SplitButton.Size` and a theme change on a window holding a FindReplaceBar and a TagsInput run the same number of host layout passes as at `102fb5a53` (the theme change at most two).
A11. [test, high] UX-1: A size change made where nothing laid out before (`Sidebar.ExpandedWidth` while expanded, a Draml `{Bind}` push to `Width`, `RichTooltip` tokens) results in one host pass at the flush.
A12. [demo, high] UI-1: The six before and after boards exist in Dark and Light, annotated with contract IDs, and match as OP-1 says.
A13. [demo, high] UI-2: After switching Dark to Light and Default to Flat on the shell board's page, every listed control has the size of a fresh launch in that theme and preset.
A14. [test, high] OP-3: The headless scene steps of `frame-counters-fixed-scenes.acceptance.cs` report the same layout pass counts as at `102fb5a53` for all five scenes.
A15. [demo, medium] OP-3: The hosted scenes dispatch reports `budget: within`, each scene's mean passes per frame equals the base's, and the local NativeAOT medians of cards-50 and grid-sort-100k (frame and action, three runs each) are at most 5% above the base's. Q: Is 5% above the base's median, on three local runs each, the right ceiling for "performance held", given the December runs spread about 8% between p10 and p90?
A16. [test, high] OP-4: Ten thousand changed `Width` and `Height` assignments on attached controls, made after the first has recorded the host, allocate zero bytes on the calling thread; `Control` declares the same number of instance fields as at `102fb5a53`.
A17. [test, neg, high] OP-4: The pending set holds each host at most once, is empty after a flush and after any pass of its last host, and stays empty on a thread with no scheduler however many assignments are made.
A18. [test, medium] OP-5: On a thread with no message loop dispatcher and no test scheduler, an assignment records nothing and lays out nothing. Q: Should a size assignment in a process with no message loop do nothing, as today, or lay the host out at once?
A19. [test, high] OP-1: The Win32UI and editor suites fail no test at the head that they pass at `102fb5a53`, and no existing test is changed except those this spec's sites require, each named in the plan.
A20. [demo, high] OP-2: The label cards are proven at the three window sizes, both presets, both themes and the four zoom levels.

## Riskiest assumption

That one posted flush reaches every kind of host before it paints, and that ending a host's pass is a sufficient point to clear its request. Evidence for the ordering: Windows delivers `WM_PAINT` only when the queue holds no other message (https://learn.microsoft.com/windows/win32/gdi/wm-paint), and `MessageLoop.BeginInvoke` posts `WM_INVOKE` to the dispatcher window (`src/Darkraise.Win32UI/Core/MessageLoop.cs:203-208`); `ContainerControl.OnResponsiveStateChangedLate` already defers one relayout this way (`ContainerControl.Responsive.cs:114-125`). Evidence for the clearing point: every host layout the framework counts enters through `FrameTimer.EnterLayout` (`ContainerControl.cs:437`, `Control.cs:1866` and `:1878`, `Window.cs:1096`), read on 2026-12-14. Not yet shown: hosts whose `PerformLayout` override bypasses those entry points (39 overrides exist), where a request would survive the pass and cost one extra pass at the flush, and paints forced with `UpdateWindow` before the flush. unverified — the plan's first task verifies it: it builds the request with its test seam, counts passes on the five scenes and on the Sidebar, Textarea and theme paths, and stops if any count rises.

## Appendix A: the inventory

249 assignments through the public setters were found in `src/Darkraise.Win32UI`, `src/Darkraise.Imaging.Editor` and the generator on 2026-12-14, none uncertain: 139 at construction, 21 authored at run time, 58 self-size, 31 placement. Construction sites and self-size sites keep the public setter and are not listed. W is `src/Darkraise.Win32UI/`, E is `src/Darkraise.Imaging.Editor/`.

### Placement sites (31)

| Site | Method | Runs in | Resolution |
|---|---|---|---|
| W/Controls/NodeGraph/GraphZoomControls.cs:237-238 | `ToolbarGrid.PerformLayout` | layout | Drop (arrange with the same rectangle follows) |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:109-110 | `SyncPanelBounds` | layout, options change, grip drag | Drop to the arranged-size setter (`GraphMinimap.MeasureOverride` returns its arranged `Width` and `Height`, not the authored size, so the panel's layout that follows measures the same value) |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:143-144 | `SyncOverlayBounds` | layout | Drop to the arranged-size setter |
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
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:265-266 | `SyncNodeToolbars` | hover, selection | Drop to the arranged-size setter (the toolbar's own layout follows) |
| W/Controls/NodeGraph/NodeGraph.Overlay.cs:342-343 | `SyncEdgeToolbars` | hover, selection | Drop to the arranged-size setter |

### Run-time authored sites (21)

| Site | Today lays out afterwards |
|---|---|
| W/Controls/Sidebar.cs:615 | yes, `PerformLayout()` in each caller |
| W/Controls/SplitButton.cs:183 | yes, `RequestHostLayout()` |
| W/Controls/TagsInput.cs:493-494 | yes, `RequestHostLayout()` |
| W/Controls/FindReplaceBar.cs:144-154 (eleven) | only through the window's batched theme layout |
| W/Controls/RichTooltip.cs:107 | no |
| W/Draml/DramlBuilder.cs:471, 473 | no |
| Darkraise.Win32UI.Generators/DruiGenerator.cs:556 (emitted) | no |
| E/ImageEditorWorkspace.cs:2179-2180 | no |

### Run-time self-size sites the plan must count passes on

`Sidebar.cs:335`, `:350`, `:422`, `:508`, `:512`; `Textarea.cs:671`; `ThemeSettings.cs:192`, `:220`, `:227`; `StatusBar.cs:173`; `TimelineStrip.cs:127`; `WindowDialog.cs:1155-1156`, `:1312-1313`; `GraphPanel.cs:35-36` (inside its own layout); `Control.Responsive.cs:125`, `:128` (suppressed while resolving).

### Tests that pin today's behaviour

`ContainerControlTests.cs:176-221`, `TagsInputTests.cs:527-540`, `TextareaTests.cs:160-164`, `DockPaneTests.cs:629-632`, `OverflowTests.cs:146-159`, `Responsive/ResponsiveSuppressionTests.cs:56-71`, `MarqueeTests.cs:385-403` (paint must not re-enter host layout), `TransitionThemeRelayoutCycleTests.cs:79-89` (at most two passes per theme change), `Diagnostics/LayoutTimingTests.cs`, `frame-counters-fixed-scenes.acceptance.cs`.
