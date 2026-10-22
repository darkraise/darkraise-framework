# Closeout plan 6: tall menus, three Win32UI defects and the plan 2 followups Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make a `MenuPopup` taller than the work area cap at it and scroll (spec Part F, XP-151) so a 2,000-item ContextMenu opens without visible delay and every row is reachable by wheel and keys; fix the three Win32UI defects found while drafting closeout plan 2 (closeout register rows 22 to 24); resolve every bullet of the closeout plan 2 followups note (row 25); and write the outcomes into the registers.

**Architecture:** A new `MenuRowLayout` holds a menu's row tops as a prefix sum, so the popup finds the row at a point and the first visible row by binary search. `MenuPopup` sizes itself against the monitor's work area through one `LayOut(maxHeight, ...)` step that `Show` and the test seams share, keeps a scroll offset that paint, `IndexFromY`, `ItemYFromIndex` and the submenu anchor all read, paints only the rows its viewport shows plus the shared `ScrollbarPainter`, scrolls highlighted rows into view from the keys and type-ahead, and takes the wheel through one `RouteWheel` entry that both its own window procedure and the owner `Window` (which may be the window Windows delivers the wheel to) call. The defect and followup tasks are local: one control or one test file each.

**Tech Stack:** .NET 10, C# latest, Win32UI (Direct2D), xUnit v3 on Microsoft Testing Platform, `tools/build.sh`, `tools/test.sh`, `tools/capture.sh`, `tools/app.sh`, `tools/drive.ps1` (built by closeout plan 4), `csharpier`.

**Spec:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repo's standing rule (`CLAUDE.md`: plans are executed subagent-driven) and spec section 13 execute every closeout plan subagent-driven.
**Plan review:** 2026-10-19 — dr-superpowers:judge-opus — executability 16 / coherence 16 / coverage 13 / assumptions 13 (round 1)

**Parallelism:** sequential — the spec's execution strategy is sequential: `tools/test.sh` and `tools/capture.sh` kill each other's runs, and Tasks 3 to 6 and 40 edit `MenuPopup.cs` and `MenuPopupScrollTests.cs` in turn.

## Global Constraints

- Win32UI targets `net10.0-windows`; `Darkraise` (core) targets `net10.0` and stays portable. `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` is on in `Darkraise`, `Darkraise.Win32UI` and `Darkraise.Imaging.Editor`, and the Win32UI test project builds with `TreatWarningsAsErrors`: a task adds no warning and suppresses none (`tools/warnings.sh win32ui|core`).
- No test creates a real window or popup HWND: use the `*ForTest` seams and drive handlers directly (`CLAUDE.md`, Testing and Build Gotchas). A `MenuPopup` in a test is never shown; it is sized through `LayOutForTest` and opened through `RunShowSequenceForTest`. Theme tests carry `[Collection("ThemeManager")]`.
- Win32UI contracts bind every change: a visual-state setter invalidates; explicit `Width`/`Height` beats a stretching parent; hit-testing returns the deepest hit-visible control and does not bubble.
- A tidy task changes no production behaviour and no assertion's meaning, and is committed on its own, never with a behaviour change.
- A test gap whose behaviour already holds on master is shown red against the deliberate one-line fault its task names, and the fault is reverted before the commit (spec goal 3).
- A visual change is looked at in dark and light captures (`tools/capture.sh --mode dark,light "<page>"`, then open the PNGs) before its task is done. A state a capture cannot reach (an open popup menu) is checked by driving the running Win32UI Demo with `pwsh -NoProfile -File tools/drive.ps1 <verb> ...` (closeout plan 4's script) and opening its screenshots. Input goes only to the demo: the driver confirms the foreground window belongs to the demo process before each SendInput and aborts otherwise, because the owner's terminal is on the same desktop. Never send input by any other means. A check that still cannot be reached is recorded as not run, with the reason, and is never claimed as seen.
- The press rule, applied by every Padding item here: a press that picks one of several discrete values (a segment, a page, a row, a menu item) must land on that value's painted geometry, so a press in Padding or a border picks nothing; a single-target control (ToggleSwitch, CheckBox) takes its whole box, because the only value it can change is the one it shows; a continuous surface (Slider, ColorSpectrum, HueSlider) clamps a point outside its track to the nearest edge, because a drag must keep tracking past the edge.
- Every new control, variant, size or state ships with a demo entry (`samples/Darkraise.Win32UIDemo/Demos/*Demos.cs`, `ComponentDemos.Section(heading, code, ...)`).
- No file in `../darkfoto` or `../darkraise-modder` is edited.
- Build and test only through `tools/build.sh` and `tools/test.sh` (they shut the build servers down and kill leftover test processes); any raw `dotnet` command is followed by `dotnet build-server shutdown`. Kill a running demo (`tools/app.sh demo stop`) before rebuilding it.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`) before committing.
- Execution runs on the branch `closeout-menus`, cut from `master` before Task 1. Before Task 1 the controller runs `git switch -c closeout-menus master` in this checkout (an in-place branch, not a worktree: the modder builds against this checkout, `CLAUDE.md`) and confirms `git rev-parse --abbrev-ref HEAD` prints `closeout-menus`. The closing task reads `git log master..HEAD`, so no task commits on `master`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period), one per task, no push. Each task's commit step has exactly one `git commit -m "<subject>"` line, which the closing task looks up by subject. Files under `docs/superpowers/` are git-ignored: add them with `git add -f`.
- Every task's `**Triage:**` line lists the item IDs it discharges one by one (never as a range); the closing task maps each ID to that task's commit.
- Comments explain why, never what; existing comments stay unless the code they describe changes.

## Contracts

- **C1 `MenuRowLayout`** (Task 2; read by Tasks 3 to 6) — new `internal sealed class MenuRowLayout` in `src/Darkraise.Win32UI/Controls/MenuRowLayout.cs`, namespace `Darkraise.Win32UI.Controls`:

  ```csharp
  public MenuRowLayout(IReadOnlyList<MenuItem> items, int itemHeight, int separatorHeight)
  public int Count { get; }                // rows, separators included
  public int TotalHeight { get; }          // every row together
  public int Top(int index)                // top of row index from the first row's top; index clamped to [0, Count]
  public int RowHeight(int index)          // Top(index + 1) - Top(index)
  public int RowAt(int y)                  // row whose span holds y (separators included), -1 above or below the rows
  public int IndexAt(int y)                // RowAt, but -1 over a separator
  ```

- **C2 `MenuRendering.Paint(..., int firstIndex = 0)`** (Task 2; read by Task 3) — a new last optional parameter: painting starts at row `firstIndex`, and `startY` is that row's top. Existing callers pass nothing and are unchanged.
- **C3 `PopoverPositioner.WorkAreaFor(RECT anchor)`** (Task 3) — the private `GetWorkArea` becomes `internal static RECT WorkAreaFor(RECT anchor)`, the work area of the monitor nearest the anchor's top-left corner.
- **C4 `MenuPopup` sizing and scrolling** (Task 3; read by Tasks 4 to 7):
  - `private (int Width, int Height) LayOut(int maxHeight, IDrawingContext? measureContext)` replaces `CalculateSize`; `Show` passes the anchor monitor's work-area height in logical pixels (floored), `RenderOffscreen` the primary monitor's.
  - `private int ViewportHeight` (`_popupHeight - 2`), `private int MaxScroll` (0 until `LayOut` runs), `private bool SetScrollOffset(int offset)` (clamps, invalidates on a change, returns whether it moved), `private Layout.Rectangle ScrollbarTrack`.
  - Test seams: `internal (int Width, int Height) LayOutForTest(int maxHeight)`, `internal int ScrollOffsetForTest`, `internal int MaxScrollForTest`, `internal void ScrollToForTest(int offset)`, `internal int IndexFromYForTest(int y)`, `internal int ItemYFromIndexForTest(int index)`, `internal RECT SubmenuAnchorForTest(RECT popupRect, int parentIndex)`, `internal Layout.Rectangle ScrollbarTrackForTest`, `internal Layout.Rectangle ThumbRectForTest`.
- **C5 `MenuPopup.RouteWheel(int delta, bool horizontal, int screenX, int screenY)`** (Task 5; called by `Window`, by `Popover.RouteMouseWheel` and by Task 40's tests) — `internal`; called on the root popup (a submenu's own `WM_MOUSEWHEEL` forwards to its root). It scrolls the popup under the screen point, or the deepest open popup when the point is beside the chain, three rows per detent, and always consumes the wheel. **`InputRouter.TopmostOverlay`** (Task 5) — `internal IDismissibleOverlay? TopmostOverlay`, the newest entry of the open-overlay stack or null. **`MenuPopup.HitPopupAtCursor()`** (Task 5; read by Task 6) now returns `(MenuPopup Popup, int LocalX, int LocalY)?` (it returned `(MenuPopup Popup, int LocalY)?`), through the new `private (MenuPopup Popup, int LocalX, int LocalY)? PopupAtScreen(int screenX, int screenY)`. **`Popover.RouteMouseWheelForTest(uint msg, nint wParam, IntPtr lParam)`** (Task 5) — internal seam over `RouteMouseWheel`.
- **C6 scrollbar seams** (Task 6): `internal bool PressScrollbarForTest(int x, int y)`, `internal void DragScrollbarForTest(int x, int y)`, `internal void HoverScrollbarForTest(int x, int y)`, `internal bool IsScrollbarDraggingForTest`, `internal bool IsScrollbarHoveredForTest`, `internal void RootLeftDownForTest(MenuPopup? popup, int x, int y)` (null: a press outside the chain), `internal bool RootLeftUpForTest()` (true when the release ended a scrollbar press and activates no row).
- **C7 the probe and live-check records** (Task 1 and Task 7; read by the closing task) — git-ignored one-line text files `.superpowers/tmp/menus-wheel-probe.txt` and `.superpowers/tmp/menus-live-check.txt`, each either `seen <YYYY-MM-DD>: <what was observed>` or `not run: <reason>`.
- **C9 the owed live checks** (Task 7 drives the missing ones; the closing task writes them) — the followups note's "Owed to the owner" bullets are `CW-O-T03` (Rich tooltip), `CW-O-T07` (Slider track stops), `CW-O-T10` (Alt+F4 with an open context menu), `CW-O-T17` (SegmentedControl rows below the fold), `CW-O-T21` (borderless CodeDisplay), `CW-O-T25` (Textarea Padding), `CW-O-T25a` (the "Task 25 (when reached)" note, answered by `CW-O-T25`) and `CW-O-P35` (the "For plan 3 or 5" capture note, closeout plan 3's). The parked findings `CW-P-T03`, `CW-P-T07`, `CW-P-T10` and `CW-P-T17` take the outcome of `CW-O-T03`, `-T07`, `-T10` and `-T17`. Closeout plan 4 writes its live-check record to `docs/superpowers/notes/2026-10-19-closeout-live-checks.md`, one line per check ID with its outcome and screenshot path; a check that record lacks is driven in Task 7, which writes `.superpowers/tmp/menus-owed-checks.txt`, one line per ID: `<ID> seen <YYYY-MM-DD>: <what was observed> (<screenshot paths>)` or `<ID> not run: <reason>`.
- **C8 item IDs** (every task's `**Triage:**` line; read by the closing task) — `XP-151` (cross-platform register row 151, Part F); `CR-22`, `CR-23`, `CR-24` (closeout register rows 22 to 24); `CR-30`, `CR-31` (closeout register rows 30 and 31, added by the controller); `CW-T<task>-<n>` for the n-th distinct gap the closeout plan 2 followups note names in its bullet for that task, `CW-FR-1` for its final-review line, `CW-P-T<task>` for its parked findings, `CW-D-T<task>` for its discovered lines, and `CW-O-<id>` for its "Owed to the owner" bullets (C9). The closing task's inputs: this plan's first line starts `# Closeout plan 6`; every `**Triage:**` line and every `git commit -m` subject as written here.

## Assumptions (evidence)

- Owner rulings of 2026-10-19 override the spec where they conflict: (1) "Resolve all items you can resolve": every item ends fixed with a test, closed with a written reason, or deferred only with a named blocker; (2) "For items that depend on my actual check, mark them completed": the session desktop is interactive (session 2, a full-screen CopyFromScreen screenshot of 2174x1223 worked on 2026-10-19), so a state a capture cannot reach is checked by driving the demo, and only a check that still cannot be reached is written by the closing task as `done — closed by owner ruling 2026-10-19 without a live check`, with the reason; (3) the controller fast-forwards `master` after each plan's clean final review, so this plan runs on its own in-place branch; (4) XP-9, XP-10 and XP-11 are follow-on specs, not in this plan.
- Other closeout plans touch files this plan edits, and some may land on `master` before this plan runs, so each task re-reads its files before editing (line numbers here are from master `1f2cacb0`): closeout plan 3 (captures) may touch `src/Darkraise.Win32UI/Controls/Window.cs` and `FrameScheduler`; closeout plans 4 (editor) and 5 (engine, core, tooling) run before this one, and plan 4 writes `tools/drive.ps1`. Task 5's `Window.cs` edit is one early return inside `HandleRetainedMouseWheel`, so it merges over any plan 3 change elsewhere in the file.
- Closeout plan 4's live-check record names each owed check by the C9 IDs (the controller aligns plan 4 with them); a record line that names a check another way is not found, and Task 7 then drives that check itself.
- `tools/drive.ps1` does not exist on master `1f2cacb0`; closeout plan 4 builds it before this plan runs. This plan does not know its verbs, so Tasks 1 and 7 name the actions and observables and tell the implementer to read the script's usage block; a missing verb makes the check `not run: <reason>` rather than an invented flag.
- Where Windows delivers `WM_MOUSEWHEEL` while an unactivated `WS_EX_NOACTIVATE` popup holds mouse capture is not settled from documentation: the `WM_MOUSEWHEEL` reference says the focus window, while the "Scroll inactive windows when I hover over them" setting can route it to the window under the pointer. Task 1 probes it in the running demo; Task 5 wires both deliveries to one `RouteWheel`, so no later task depends on the probe's answer, and the closing task records it.
- MenuPopup today: `CalculateSize` returns `2 + MenuRendering.ItemsHeight(_items)` with no cap (`MenuPopup.cs:490-498`); `PopoverPositioner.ClampToWorkArea` clamps the top and then pins the bottom (`PopoverPositioner.cs:120-131`), so the top rows of a taller popup land above the screen; `HandleMessage` has no wheel case (`MenuPopup.cs:515-597`); paint, `IndexFromY` and `ItemYFromIndex` start at `startY: 1` with no offset (`MenuPopup.cs:615`, `:1109-1111`); `OpenSubPopup` anchors at `popupRect.Top + ItemYFromIndex(parentIndex)` (`MenuPopup.cs:1094-1106`).
- `MenuRendering.Paint` already skips rows outside `[clipTop, clipBottom]` but walks every earlier row to find the first visible one, and `IndexFromY`/`ItemTop` walk from the first row (`MenuRendering.cs:89-111`, `:121-148`); the prefix sum makes those lookups logarithmic. `MenuItemsView` (`MenuItemsView.cs`) is the pattern: a scrollbar reserve on the trailing edge, wheel three rows per detent scaled in floating point, and a keyboard scroll-into-view that snaps.
- The wheel scrolls without easing: `SmoothScroller` needs a frame scheduler to re-paint until it settles, and a `MenuPopup` is an ownerless top-level window that paints itself on `WM_PAINT` and has none. The scrollbar's hover fade keeps itself painting through the painter's own contract (`Invalidate()` while `IsAnimating`, `ScrollbarPainter.cs` remarks).
- A wheel can also reach a `Popover` window while a menu opened over it is open: from Windows when the pointer is over the popover, or from a focused native EDIT inside it, which sends its wheel to its parent window (`TextBox.EditSubclassProc`, `TextBox.cs:165-170`); `Popover.HandleMessage` routes it to its own content (`Popover.cs:1369-1372`, `RouteMouseWheel` at `:1662-1677`), so Task 5 gives `RouteMouseWheel` the same early return as the owner window.
- The wheel beside the chain scrolls the deepest open popup (the one the keys act on) and is always consumed: an open menu is modal for the mouse already (it holds capture), so nothing behind it may scroll.
- The 2,000-item cost: `MenuRendering.ContentWidth` measures every label through `DWriteTextMeasurer.Instance`, one `CreateTextLayout` per item with no cache (`DWriteTextMeasurer.cs:48-88`); Task 40's timing test gates sizing plus one painted frame at 100 ms, the usual threshold for a delay a person notices, the way `FrameAnalysisTimingTests` gates spec section 8's budget: `Category=Timing`, skipped in Debug, in a `DisableParallelization` collection so it runs alone, best of three after a warm-up. It is unmeasured. If it fails, the remedy is fixed in Task 40: `MenuRendering.ContentWidth` measures the labels that carry no shortcut as one DirectWrite layout per sub-arrow group (a layout's width is its widest line, so the result is the same), leaving a per-item measure only for rows with a shortcut.
- An open menu's items do not change: `ContextMenu`, `Menu` and `TabControl` build a new `MenuPopup` per opening (`ContextMenu.cs:46`, `:76`; `Menu.cs:376`; `TabControl.cs:1071`), so the row layout is rebuilt by each `LayOut` and on a theme change (density moves `ControlHeight`), not per lookup.
- Row 22: the single-line TextBox's HWND-mode `OnPaint` passes `(0, 0, w, h)` to `OnPaintContent` (`TextBox.cs:1147-1159`), and `CharIndexFromPoint` subtracts only `InnerTextPadding` (`TextBox.cs:1499`), so in both modes a press is offset by the border and `Padding.Left` from the painted text; `ClearButtonHit` reads `Width` (`TextBox.cs:1396-1401`). `Textarea` inherits `TextBox.OnPaint` and matches its HWND path through `PaintedArea()` (`Textarea.cs:248`), so Task 8 changes both together. The TextBox measure stays `ControlHeight` by design (a field lines up with buttons in a row), so Padding narrows its content box rather than growing it; that also closes `CW-T25-1` (the Textarea measure was right, the HWND paint was not).
- Row 23: `ImageView` has no border of its own (`ComputeBoxStyle` sets only `ClipContent`, `ImageView.cs:393`), and `InflateByBoxInsets` (`Control.cs`) gives the border-plus-Padding insets per axis, which Task 9 takes off the authored side before applying the image aspect.
- Row 24: `TreeView.SelectedNodes` and `SelectionChangedMulti` hand out the internal `List<TreeNode>` (`TreeView.Selection.cs:15`, `:20`); a cached `ReadOnlyCollection<TreeNode>` wrapper is live (it reads the list), so a consumer that kept the reference sees the same contents as before. `NodeGraph.SelectedNodes` and `SelectedEdges` have the same shape (`NodeGraph.Selection.cs:9-11`); they are outside row 24 and are reported for a new register row, not built here.
- The followups-note bullets were read against master `1f2cacb0` on 2026-10-19 (each task names the code it read); the bullets marked FIXED there (`CW-T01-1`, `CW-T48-1`) and the report-quality notes close without code. The note's "Owed to the owner" live checks and the parked findings that name them (`CW-P-T03`, `CW-P-T07`, `CW-P-T10`, `CW-P-T17`) belong to closeout plan 4's live-check pass, not this plan; `CW-D-T07` (capture below the fold) belongs to closeout plan 3.
- The closeout register's `check` fails today with one error, the Covers-cell limitation recorded as its row 21 (`register check`, 2026-10-19); the closing task expects exactly that error there.
- Every red step's expected failure was reasoned from the source at master `1f2cacb0` (2026-10-19), not run: no task was built during planning. A task whose Step 2 does not fail as stated stops and reports, rather than adjusting the test to fail.
- `tools/warnings.sh` matches its path prefixes against paths relative to the project folder (`tools/warnings.sh` header: `tools/warnings.sh win32ui --except Controls/`), so every warnings check here names `Controls/...` or `Core/...`; closeout plan 2's checks named `src/Darkraise.Win32UI/...`, which matches no warning line and always printed `total: 0` (its controller's whole-branch sweep is what covered it).
- Plan review round 1 scored coverage 13 and assumptions 13 (borderline); the findings were fixed without a further round because none was Critical.
- The Execution line names `subagent` although only 2 of 41 tasks are heavy (Tasks 3 and 5), which `plan-lint` warns about: `CLAUDE.md` ("Plans are executed subagent-driven") and spec section 13 require it. The other `plan-lint` warning, the missing `**Plan review:**` line, stands until the controller's plan review runs.

## Task index

1. Probe where Windows delivers the wheel while a menu is open
2. A prefix-sum row layout for menus
3. MenuPopup caps at the work area and paints through a scroll offset
4. Keys and type-ahead scroll the highlight into view
5. The wheel scrolls an open menu, from its own window or the owner's
6. The menu scrollbar hovers, steps and drags through the root's capture
7. A 2,000-item context menu in the demo, checked live with the owed checks
8. The single-line TextBox paints and hit-tests inside its border and Padding
9. ImageView applies the image aspect to its content box
10. TreeView hands out its selection read-only
11. A replaced Collapsible summary control gets a transparent flag back
12. RichTooltip re-reads its insets on a theme change
13. TextBox reads Shift once for Tab and pins a kept Shift+Tab
14. UniformGridLayout caps an explicit height and keeps the margin inset
15. FilterChipGroup tab stop with every chip disabled, a later selection and a removed chip
16. Pin the overlay CloseNow teardown, order and Esc-stack precondition
17. A right click still works after a right release that landed outside
18. Pin the LocalContentBox clamp
19. Correct the AvatarGroup measure doc
20. Pin AvatarGroup's content-box hit edges
21. Pagination hovers only on its painted cell row
22. ToggleSwitch explicit size beats Padding
23. SegmentedControl ignores a pointer in its Padding
24. SegmentedControl skips the item measure under an explicit Width
25. Pin the padded Slider's vertical measure paths
26. Pin Breadcrumb's padded overflow anchor and empty measure
27. A borderless padded CodeDisplay still adds its Padding
28. ColorPicker presses in the Padding band, and the second spectrum layer's fault check
29. ListBox does not hover or click a row from its side Padding
30. Textarea overflow threshold and scrollbar track under Padding
31. Clearing the Collapsible summary repaints, and the NumberInput Max fault check
32. The TreeView drop indicator leaves the scrollbar strip when the tree overflows
33. Pin degenerate highlight spans, a surrogate-pair match and a zero-range press
34. Pin the second-stroke timeout edge and a late failure after Dispose
35. Pin the Drawer Escape path, an in-place crumb edit and a null chevron tooltip
36. Wait for the second Every firing instead of counting after a fixed delay
37. Tidy the palette test helper, the dialog test locals and two comments
38. NodeGraph hands out its selection read-only
39. A ListBox right-click in the side Padding targets no row
40. Pin the 2,000-item acceptance and the open budget
41. Close the plan 6 register rows

---

### Task 1: Probe where Windows delivers the wheel while a menu is open

**Files:**
- Modify, temporarily (reverted in Step 5, never committed): `src/Darkraise.Win32UI/Controls/Window.cs` (first statement of `HandleMessage`, line ~1309), `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (first statement of `HandleMessage`, line 515), `src/Darkraise.Win32UI/Controls/Popover.cs` (first statement of `HandleMessage`)
- Create (git-ignored, not committed): `.superpowers/tmp/menus-wheel-probe.txt`

**Interfaces:**
- Consumes: `tools/drive.ps1` (closeout plan 4)
- Produces: C7, the probe record

**Items:** 6

**Triage:** none (the spec's first-task probe for Part F; it changes no code and has no commit)

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 0 = 2

Spec 10.1 asks the first task to confirm, in the running demo, which window procedure receives `WM_MOUSEWHEEL` while a context menu is open and holds mouse capture, including a menu opened over a popover. A temporary log line in the three window procedures shows it. Task 5 wires both deliveries either way, so the answer is recorded, not built on.

- [ ] **Step 1: Add the temporary log lines**

In `src/Darkraise.Win32UI/Controls/Window.cs`, make this the first statement of `internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)` (before `if (TryHandleNativeText(...))`), and make the same lines the first statement of `HandleMessage` in `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (before the `_leaving` check) and in `src/Darkraise.Win32UI/Controls/Popover.cs`:

```csharp
        if (msg is NativeConstants.WM_MOUSEWHEEL or NativeConstants.WM_MOUSEHWHEEL)
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "darkraise-wheel-probe.log"),
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{Environment.TickCount64} {GetType().Name} hwnd=0x{(long)Handle:X}{Environment.NewLine}"
                )
            );
```

- [ ] **Step 2: Build and start the demo**

```bash
LOG="$(cygpath "$(pwsh -NoProfile -Command '[IO.Path]::GetTempPath()' | tr -d '\r')")darkraise-wheel-probe.log"
echo "$LOG"
rm -f "$LOG"
tools/app.sh demo start
```

`LOG` is the file the log line writes (`Path.GetTempPath()` joined with `darkraise-wheel-probe.log`), resolved the way the demo resolves it; use the same `LOG` in Steps 4 and 5. Expected: `demo started, pid <n>`. If the build fails, the log lines are the cause: fix the typo, never commit them.

- [ ] **Step 3: Drive the demo**

Read the usage block at the top of `tools/drive.ps1` (closeout plan 4's driver; `pwsh -NoProfile -File tools/drive.ps1` with no arguments prints it). With its verbs, and only through it (it checks the foreground window belongs to the demo before each input):

1. Bring the demo forward and open the `ContextMenu` page from the sidebar.
2. Right-click inside the first section's box, "Right-click anywhere inside this region." A menu opens (Cut, Copy, Paste, Share, Delete).
3. Move the pointer onto the "Copy" row and send one wheel notch down.
4. Move the pointer off the menu, still inside the demo window (for example onto the page heading), and send one wheel notch down.
5. Press Esc, then take a screenshot of the demo window and open it: the menu is closed.
6. On the same page, in the "Inside a popover" section, click "Open popover", then right-click inside the popover; a menu opens over it. Move the pointer onto the menu's "Copy" row and send one wheel notch down.
7. Move the pointer onto the popover beside the menu and send one wheel notch down.
8. Press Esc twice (the menu, then the popover) and take a screenshot: both are closed.

If the script is missing or its usage lists no verb for a right-click, a pointer move or a wheel notch, do not send input any other way: go to Step 5 and record `not run: <the missing verb or file>`.

- [ ] **Step 4: Read the log**

```bash
cat "$LOG"
```

Expected: up to four lines, one per notch, each naming the class whose window procedure received it: the demo window's own class name (its `GetType().Name`, a `Window` subclass: the focus window, the spec's reading), `MenuPopup` (the capture holder or the window under the pointer), or `Popover`; a notch nobody received has no line.

- [ ] **Step 5: Stop the demo, revert, record**

```bash
tools/app.sh demo stop
git checkout -- src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/Popover.cs
git status --short
rm -f "$LOG"
mkdir -p .superpowers/tmp
printf '%s\n' "seen $(date +%F): pointer over the menu -> <class>; beside the menu -> <class or none>; over a menu opened on a popover -> <class>; over the popover beside that menu -> <class or none>" > .superpowers/tmp/menus-wheel-probe.txt
cat .superpowers/tmp/menus-wheel-probe.txt
```

Replace the four `<...>` placeholders with what the log showed before running the `printf`, or write `not run: <reason>` instead of the `seen` line when Step 3 could not run. Expected: `git status --short` prints nothing (no source change survives this task), and the record file holds one line. Nothing is committed.

### Task 2: A prefix-sum row layout for menus

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/MenuRowLayout.cs`
- Modify: `src/Darkraise.Win32UI/Controls/MenuRendering.cs:116-135` (`Paint` signature, doc and loop start)
- Test: `tests/Darkraise.Win32UI.Tests/MenuRowLayoutTests.cs` (new)

**Interfaces:**
- Consumes: nothing
- Produces: C1 `MenuRowLayout`, C2 `MenuRendering.Paint(..., firstIndex)`

**Items:** 6

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

Item heights vary (a separator is 9 px, a row `ControlHeight`), so a menu locates its rows through a prefix sum of the heights: `Top(i)` is one array read and the row at a point is a binary search. `MenuRendering.Paint` gains a first index so a scrolled menu starts painting at the row at its viewport's top instead of walking every row above it.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/MenuRowLayoutTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// XP-151: a menu's rows are located through a prefix sum of their heights, so a 2,000-item menu finds the row at a
/// point, or the top of a row, without walking every row above it.
/// </summary>
[Collection("ThemeManager")]
public class MenuRowLayoutTests
{
    public MenuRowLayoutTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text) => new() { Text = text };

    // Rows 30 tall and a separator 9 tall: tops 0, 30, 39, 69, and 99 below the last row.
    private static MenuRowLayout Mixed() =>
        new([Leaf("A"), MenuItem.Separator(), Leaf("B"), Leaf("C")], itemHeight: 30, separatorHeight: 9);

    [Fact]
    public void TheTopsAreThePrefixSumOfTheRowHeights()
    {
        var rows = Mixed();

        Assert.Equal(4, rows.Count);
        Assert.Equal(new[] { 0, 30, 39, 69, 99 }, Enumerable.Range(0, 5).Select(rows.Top));
        Assert.Equal(99, rows.TotalHeight);
        Assert.Equal(9, rows.RowHeight(1));
        Assert.Equal(30, rows.RowHeight(3));
        Assert.Equal(99, rows.Top(50)); // past the last row: the bottom of the rows
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(29, 0)]
    [InlineData(30, 1)]
    [InlineData(38, 1)]
    [InlineData(39, 2)]
    [InlineData(98, 3)]
    [InlineData(99, -1)]
    [InlineData(-1, -1)]
    public void RowAt_FindsTheRowWhoseSpanHoldsY(int y, int row) => Assert.Equal(row, Mixed().RowAt(y));

    [Theory]
    [InlineData(10, 0)]
    [InlineData(34, -1)]
    [InlineData(50, 2)]
    [InlineData(120, -1)]
    public void IndexAt_IsMinusOneOverASeparator(int y, int index) => Assert.Equal(index, Mixed().IndexAt(y));

    [Fact]
    public void AnEmptyMenuHasNoRows()
    {
        var rows = new MenuRowLayout([], itemHeight: 30, separatorHeight: 9);

        Assert.Equal(0, rows.TotalHeight);
        Assert.Equal(-1, rows.RowAt(0));
        Assert.Equal(0, rows.Top(5));
    }

    [Fact]
    public void ItPlacesEveryRowWhereTheSharedRendererDoes()
    {
        var items = new List<MenuItem>();
        for (int i = 0; i < 60; i++)
            items.Add(i % 7 == 3 ? MenuItem.Separator() : Leaf($"Row {i}"));
        var rows = new MenuRowLayout(items, ThemeManager.Current.ControlHeight, MenuRendering.SeparatorHeight);

        Assert.Equal(MenuRendering.ItemsHeight(items), rows.TotalHeight);
        for (int i = 0; i < items.Count; i++)
            Assert.Equal(MenuRendering.ItemTop(items, i, startY: 0), rows.Top(i));
        for (int y = 0; y < rows.TotalHeight; y += 5)
            Assert.Equal(MenuRendering.IndexFromY(items, y, startY: 0), rows.IndexAt(y));
    }

    [Fact]
    public void Paint_StartsAtTheFirstIndex_AtStartY()
    {
        var items = Enumerable.Range(0, 6).Select(i => Leaf($"R{i}")).ToList();
        var ctx = new RecordingDrawingContext();

        MenuRendering.Paint(ctx, items, width: 200, startY: 10, highlightedIndex: -1, SurfaceLevel.Overlay, firstIndex: 3);

        Assert.Equal(new[] { "R3", "R4", "R5" }, ctx.Texts.Select(t => t.Text));
        Assert.Equal(10f, ctx.Texts[0].Y);
    }
}
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui MenuRowLayoutTests`

Expected: the test project fails to build with `CS0246` (the type `MenuRowLayout` could not be found) and `CS1739` (`MenuRendering.Paint` has no parameter named `firstIndex`).

- [ ] **Step 3: Implement**

Create `src/Darkraise.Win32UI/Controls/MenuRowLayout.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A menu's row positions as a prefix sum of the row heights, so a long menu finds the top of a row with one read and
/// the row at a point with a binary search, instead of walking every row above it. Separators are shorter than rows,
/// which is why the positions are summed rather than multiplied. Built once per opening: an open menu's items do not
/// change.
/// </summary>
internal sealed class MenuRowLayout
{
    private readonly IReadOnlyList<MenuItem> _items;
    private readonly int[] _tops;

    public MenuRowLayout(IReadOnlyList<MenuItem> items, int itemHeight, int separatorHeight)
    {
        _items = items;
        _tops = new int[items.Count + 1];
        for (int i = 0; i < items.Count; i++)
            _tops[i + 1] = _tops[i] + (items[i].IsSeparator ? separatorHeight : itemHeight);
    }

    /// <summary>Rows, separators included.</summary>
    public int Count => _tops.Length - 1;

    /// <summary>Height of every row together.</summary>
    public int TotalHeight => _tops[^1];

    /// <summary>Top of row <paramref name="index"/>, measured from the first row's top; <see cref="TotalHeight"/> past the last row.</summary>
    public int Top(int index) => _tops[Math.Clamp(index, 0, Count)];

    public int RowHeight(int index) => Top(index + 1) - Top(index);

    /// <summary>The row whose span holds <paramref name="y"/>, separators included; -1 above the first row or below the last.</summary>
    public int RowAt(int y)
    {
        if (y < 0 || y >= TotalHeight)
            return -1;
        int lo = 0,
            hi = Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_tops[mid] <= y)
                lo = mid;
            else
                hi = mid - 1;
        }
        return lo;
    }

    /// <summary><see cref="RowAt"/>, but -1 over a separator: the item a pointer at <paramref name="y"/> would act on.</summary>
    public int IndexAt(int y)
    {
        int row = RowAt(y);
        return row >= 0 && row < _items.Count && !_items[row].IsSeparator ? row : -1;
    }
}
```

In `src/Darkraise.Win32UI/Controls/MenuRendering.cs`, replace the doc comment and signature of `Paint` and the first lines of its body (from `/// <summary>Paint the item rows starting at` through `int y = startY;` and `for (int i = 0; i < items.Count; i++)`) with:

```csharp
    /// <summary>Paint the item rows from row <paramref name="firstIndex"/>, whose top is at <paramref name="startY"/>,
    /// within a list <paramref name="width"/> wide. <paramref name="highlightedIndex"/> draws the hover fill.
    /// Rows whose vertical span falls entirely outside [<paramref name="clipTop"/>,
    /// <paramref name="clipBottom"/>] are skipped — this windows a scrolled list so a huge menu
    /// only draws its visible rows (the caller still clips; this avoids the off-screen draw work). A caller that
    /// knows the first visible row passes it as <paramref name="firstIndex"/>, so the rows above it are not walked.</summary>
    public static void Paint(
        IDrawingContext ctx,
        IReadOnlyList<MenuItem> items,
        int width,
        int startY,
        int highlightedIndex,
        SurfaceLevel host,
        int clipTop = int.MinValue,
        int clipBottom = int.MaxValue,
        int firstIndex = 0
    )
    {
        int itemHeight = Tokens.ControlHeight;
        int y = startY;
        for (int i = Math.Max(0, firstIndex); i < items.Count; i++)
```

The rest of the loop body is unchanged.

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui MenuRowLayoutTests` and `tools/test.sh --project win32ui Menu` (every menu test class, which still calls `Paint` without the new parameter).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/MenuRowLayout.cs Controls/MenuRendering.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/MenuRowLayout.cs src/Darkraise.Win32UI/Controls/MenuRendering.cs tests/Darkraise.Win32UI.Tests/MenuRowLayoutTests.cs
git add src/Darkraise.Win32UI/Controls/MenuRowLayout.cs src/Darkraise.Win32UI/Controls/MenuRendering.cs tests/Darkraise.Win32UI.Tests/MenuRowLayoutTests.cs
git commit -m "feat(menu): locate menu rows by prefix sum"
```

### Task 3: MenuPopup caps at the work area and paints through a scroll offset

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/PopoverPositioner.cs:28` (the `GetWorkArea` call), `:46-53` (`GetWorkArea` becomes `WorkAreaFor`)
- Modify: `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (fields after `_typeAhead` at line 51; `OnThemeChanged` 153-159; `Show` 197-203; `CalculateSize` 490-498 replaced; `OnPaintContent` 601-618; `RenderOffscreen` 627-639; `OpenSubPopup` 1094-1106; `IndexFromY`/`ItemYFromIndex` 1109-1111; test seams after `HandleNavigationCharForTest` at line 1079)
- Test: `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs` (new)

**Interfaces:**
- Consumes: C1, C2 (Task 2)
- Produces: C3, C4

**Items:** 6

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

`Show` sizes the popup against the work area of the monitor it opens on: a menu that does not fit keeps the work-area height, widens by the scrollbar strip so its rows keep their width, and scrolls. One `LayOut` step does the sizing for `Show`, `RenderOffscreen` and the test seam alike. Every place that turns a local y into a row, or a row into a local y, reads the scroll offset: paint (which starts at the row at the viewport's top and stops at its bottom), `IndexFromY`, `ItemYFromIndex` and the submenu anchor. A popup that was never laid out (every HWND-free test before this plan) has `MaxScroll` 0 and behaves exactly as before.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// XP-151: a MenuPopup taller than the work area caps at it and scrolls. HWND-free: each popup is sized through
/// <c>LayOutForTest</c>, the same step <c>Show</c> runs with the monitor's work-area height, and is driven through its
/// seams; none is ever shown.
/// </summary>
[Collection("ThemeManager")]
public class MenuPopupScrollTests
{
    public MenuPopupScrollTests() => ThemeManager.Initialize();

    private static int RowH => ThemeManager.Current.ControlHeight;

    private static MenuItem Leaf(string text) => new() { Text = text };

    /// <summary>Leaves named "Item 0", "Item 1", ...</summary>
    private static List<MenuItem> Items(int count) => Enumerable.Range(0, count).Select(i => Leaf($"Item {i}")).ToList();

    /// <summary>A popup over <paramref name="count"/> leaves, laid out for a work area 400 logical pixels tall.</summary>
    private static MenuPopup Tall(int count)
    {
        var popup = new MenuPopup(Items(count), onDismiss: null);
        popup.LayOutForTest(400);
        return popup;
    }

    // ── Height cap and scroll offset ──

    [Fact]
    public void AMenuThatFits_KeepsItsNaturalSize_AndDoesNotScroll()
    {
        var items = Items(5);
        var popup = new MenuPopup(items, onDismiss: null);

        var (width, height) = popup.LayOutForTest(1000);

        Assert.Equal(2 + 5 * RowH, height);
        Assert.Equal(MenuRendering.ContentWidth(items, null), width);
        Assert.Equal(0, popup.MaxScrollForTest);
    }

    [Fact]
    public void AMenuTallerThanTheWorkArea_CapsAtIt_AndWidensByTheScrollbarStrip()
    {
        var items = Items(100);
        var popup = new MenuPopup(items, onDismiss: null);

        var (width, height) = popup.LayOutForTest(400);

        Assert.Equal(400, height);
        Assert.Equal(MenuRendering.ContentWidth(items, null) + ScrollbarPainter.StripWidth, width);
        Assert.Equal(100 * RowH - (400 - 2), popup.MaxScrollForTest);
    }

    [Fact]
    public void TheScrollOffsetClampsToTheRows()
    {
        var popup = Tall(100);

        popup.ScrollToForTest(-50);
        Assert.Equal(0, popup.ScrollOffsetForTest);

        popup.ScrollToForTest(int.MaxValue);
        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void HitTestingReadsThroughTheScrollOffset()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(10 * RowH + 5);

        // Local y 1 is the first pixel inside the top border: the viewport's top edge, 5 px into row 10.
        Assert.Equal(10, popup.IndexFromYForTest(1));
        Assert.Equal(11, popup.IndexFromYForTest(1 + RowH - 5));
        Assert.Equal(-1, popup.IndexFromYForTest(0)); // the top border
        Assert.Equal(-1, popup.IndexFromYForTest(399)); // the bottom border
    }

    [Fact]
    public void ARowsTopAndTheSubmenuAnchor_FollowTheScrollOffset()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(10 * RowH);

        Assert.Equal(1 + 2 * RowH, popup.ItemYFromIndexForTest(12));

        // Never shown, so the scale is 1 and local pixels are physical ones.
        var anchor = popup.SubmenuAnchorForTest(
            new RECT
            {
                Left = 100,
                Top = 50,
                Right = 300,
                Bottom = 450,
            },
            12
        );
        Assert.Equal(50 + 1 + 2 * RowH, anchor.Top);
        Assert.Equal(anchor.Top, anchor.Bottom);
        Assert.Equal((100, 300), (anchor.Left, anchor.Right));
    }

    [Fact]
    public void PaintDrawsOnlyTheRowsTheViewportShows_AndTheScrollbarThumb()
    {
        var popup = new MenuPopup(Items(2000), onDismiss: null);
        var (width, height) = popup.LayOutForTest(400);
        popup.ScrollToForTest(1000 * RowH);
        var ctx = new RecordingDrawingContext();

        popup.OnPaintContent(ctx, new Layout.Rectangle(0, 0, width, height));

        var painted = ctx.Texts.Select(t => t.Text).ToList();
        Assert.Equal("Item 1000", painted[0]);
        Assert.True(painted.Count <= (height - 2) / RowH + 2, $"painted {painted.Count} rows");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.X >= width - 1 - ScrollbarPainter.StripWidth);
    }

    [Fact]
    public void AMenuThatFits_PaintsNoScrollbar()
    {
        var popup = new MenuPopup(Items(5), onDismiss: null);
        var (width, height) = popup.LayOutForTest(1000);
        var ctx = new RecordingDrawingContext();

        popup.OnPaintContent(ctx, new Layout.Rectangle(0, 0, width, height));

        Assert.Equal(5, ctx.Texts.Count);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect");
    }

    [Fact]
    public void AnOffscreenRenderOfATallMenu_StopsAtThePrimaryWorkArea()
    {
        var menu = new ContextMenu();
        menu.Items.AddRange(Items(2000));

        // Null only on a host without Direct2D, which is the documented contract.
        if (menu.RenderToBitmap(out _, out int height) is null)
            return;

        var monitor = NativeMethods.MonitorFromPoint(new POINT { X = 0, Y = 0 }, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        Assert.True(height <= info.rcWork.Height, $"rendered {height} px tall, work area {info.rcWork.Height}");
    }
}
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`

Expected: the test project fails to build with `CS1061` for each new seam (`LayOutForTest`, `MaxScrollForTest`, `ScrollToForTest`, `ScrollOffsetForTest`, `IndexFromYForTest`, `ItemYFromIndexForTest`, `SubmenuAnchorForTest`).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/PopoverPositioner.cs`, replace `private static RECT GetWorkArea(RECT triggerRect)` (lines 46-53) with:

```csharp
    /// <summary>The work area of the monitor nearest <paramref name="anchor"/>'s top-left corner — what a popup opened there must fit.</summary>
    internal static RECT WorkAreaFor(RECT anchor)
    {
        var pt = new POINT { X = anchor.Left, Y = anchor.Top };
        var monitor = NativeMethods.MonitorFromPoint(pt, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }
```

and in `Calculate` replace `var workArea = GetWorkArea(triggerScreenRect);` with `var workArea = WorkAreaFor(triggerScreenRect);`.

In `src/Darkraise.Win32UI/Controls/MenuPopup.cs`:

1. Add `using Darkraise.Win32UI.Controls.Scrolling;` to the usings at the top of the file.

2. Directly after `private readonly MenuTypeAhead _typeAhead = new();` (line 51), insert:

```csharp

    // ── Height cap and scrolling (XP-151) ──

    private MenuRowLayout? _rows;
    private int _popupWidth;
    private int _popupHeight; // logical; 0 until LayOut runs, so a popup that was never sized never scrolls
    private int _scrollOffset;
    private readonly ScrollbarPainter _scrollbar = new();

    private MenuRowLayout Rows => _rows ??= new MenuRowLayout(_items, Tokens.ControlHeight, MenuRendering.SeparatorHeight);

    /// <summary>The rows show between the 1 px top and bottom borders.</summary>
    private int ViewportHeight => Math.Max(0, _popupHeight - 2);

    private int MaxScroll => _popupHeight <= 0 ? 0 : Math.Max(0, Rows.TotalHeight - ViewportHeight);

    private int ScrollbarReserve => MaxScroll > 0 ? ScrollbarPainter.StripWidth : 0;

    private Layout.Rectangle ScrollbarTrack =>
        new(_popupWidth - 1 - ScrollbarPainter.StripWidth, 1, ScrollbarPainter.StripWidth, ViewportHeight);

    /// <summary>Move the rows to <paramref name="offset"/>, clamped to the scrollable range; true when they moved.</summary>
    private bool SetScrollOffset(int offset)
    {
        int clamped = Math.Clamp(offset, 0, MaxScroll);
        if (clamped == _scrollOffset)
            return false;
        _scrollOffset = clamped;
        Invalidate();
        return true;
    }
```

3. In `OnThemeChanged` (lines 153-159), add `_rows = null; // a density change moves ControlHeight, so the row tops move` directly after `base.OnThemeChanged();`.

4. In `Show(RECT anchorScreenRect, ...)`, replace these three statements (lines 199-202):

```csharp
        _dpiScale = DpiUtil.ScaleFor(_parent?.Handle ?? OwnerHandle);
        var (w, h) = CalculateSize(measureContext);
        int pw = DpiUtil.ToPhysical(w, _dpiScale),
            ph = DpiUtil.ToPhysical(h, _dpiScale);
```

with:

```csharp
        _dpiScale = DpiUtil.ScaleFor(_parent?.Handle ?? OwnerHandle);
        var work = PopoverPositioner.WorkAreaFor(anchorScreenRect);
        // Floored, not rounded: a logical height that rounds up comes back one physical pixel taller than the work
        // area, and the positioner's clamp then pushes the top row above the screen again.
        var (w, h) = LayOut((int)MathF.Floor(work.Height / _dpiScale), measureContext);
        int pw = DpiUtil.ToPhysical(w, _dpiScale),
            ph = Math.Min(DpiUtil.ToPhysical(h, _dpiScale), work.Height);
```

5. Replace `CalculateSize` (lines 490-498, with its comment) by:

```csharp
    /// <summary>
    /// Size the popup for a work area <paramref name="maxHeight"/> logical pixels tall: a menu that does not fit keeps
    /// that height and scrolls, widened by the scrollbar strip so its rows keep their width. The popup is measured
    /// before its HWND exists, so callers may pass no render context — the shared renderer then falls back to
    /// windowless DirectWrite measurement.
    /// </summary>
    private (int Width, int Height) LayOut(int maxHeight, IDrawingContext? measureContext)
    {
        _rows = null;
        int natural = 2 + Rows.TotalHeight; // border top + bottom around the shared item rows
        _popupHeight = Math.Min(natural, Math.Max(2, maxHeight));
        _popupWidth =
            MenuRendering.ContentWidth(_items, measureContext) + (natural > _popupHeight ? ScrollbarPainter.StripWidth : 0);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, MaxScroll);
        return (_popupWidth, _popupHeight);
    }
```

6. Replace the body of `OnPaintContent` (lines 601-618) with:

```csharp
    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var radius = Tokens.RadiusMd;

        // Clip to rounded interior to prevent item highlights from bleeding outside border
        var clipState = ctx.SaveState();
        using var clipPath = ctx.CreatePath();
        clipPath.AddRoundedRect(1, 1, w - 2, h - 2, Math.Max(radius - 1, 0));
        ctx.SetClipPath(clipPath);

        // Rows start at y=1, just inside the 1px border, and scroll under it: painting starts at the row at the
        // viewport's top and stops at its bottom, so a 2,000-item menu draws only what shows. DropdownMenu uses the
        // same shared renderer so the two menus look identical.
        int first = Math.Max(0, Rows.RowAt(_scrollOffset));
        MenuRendering.Paint(
            ctx,
            _items,
            w - ScrollbarReserve,
            startY: 1 + Rows.Top(first) - _scrollOffset,
            _highlightedIndex,
            HostSurface,
            clipTop: 1,
            clipBottom: h - 1,
            firstIndex: first
        );

        if (MaxScroll > 0)
        {
            _scrollbar.Paint(ctx, ScrollbarTrack, _scrollOffset, Rows.TotalHeight, ViewportHeight, Tokens);
            if (_scrollbar.IsAnimating)
                Invalidate(); // the hover fade advances only while something repaints it
        }

        ctx.RestoreState(clipState);
    }
```

7. In `RenderOffscreen`, replace `var (w, h) = CalculateSize(measureContext: null);` with:

```csharp
        // The size it would open at on the primary monitor; a monitor-less host reports an empty work area.
        int workHeight = PopoverPositioner.WorkAreaFor(default).Height;
        var (w, h) = LayOut(workHeight > 0 ? workHeight : int.MaxValue, measureContext: null);
```

8. In `OpenSubPopup`, replace the lines from `NativeMethods.GetWindowRect(Handle, out var popupRect);` through `_subPopup.Show(anchor, PopoverPlacement.RightStart);` with:

```csharp
        NativeMethods.GetWindowRect(Handle, out var popupRect);

        // Anchor to the parent item's screen rect so the submenu opens to its right, flipping to the left
        // (and clamping vertically) when it would otherwise overflow the screen edge.
        _subPopup.Show(SubmenuAnchor(popupRect, parentIndex), PopoverPlacement.RightStart);
    }

    /// <summary>The parent row's edge on screen, through the scroll offset, for a submenu to open beside.</summary>
    private RECT SubmenuAnchor(RECT popupRect, int parentIndex)
    {
        int itemY = DpiUtil.ToPhysical(ItemYFromIndex(parentIndex), _dpiScale);
        return new RECT
        {
            Left = popupRect.Left,
            Top = popupRect.Top + itemY,
            Right = popupRect.Right,
            Bottom = popupRect.Top + itemY,
        };
```

(the closing brace of `OpenSubPopup` that followed `_subPopup.Show(...)` now closes `SubmenuAnchor`).

9. Replace `IndexFromY` and `ItemYFromIndex` (lines 1109-1111) with:

```csharp
    /// <summary>The item under local <paramref name="y"/>, through the scroll offset: -1 over a separator, a border, or below the rows.</summary>
    private int IndexFromY(int y)
    {
        if (y < 1 || (_popupHeight > 0 && y >= _popupHeight - 1))
            return -1;
        return Rows.IndexAt(y - 1 + _scrollOffset);
    }

    /// <summary>Local top of row <paramref name="index"/>: less than 1 once it has scrolled up out of view.</summary>
    private int ItemYFromIndex(int index) => 1 + Rows.Top(index) - _scrollOffset;
```

10. Directly after `internal bool HandleNavigationCharForTest(char c) => HandleNavChar(c);` (line 1079), insert:

```csharp

    /// <summary>Size the popup as <c>Show</c> does, for a work area <paramref name="maxHeight"/> logical pixels tall.</summary>
    internal (int Width, int Height) LayOutForTest(int maxHeight) => LayOut(maxHeight, measureContext: null);

    internal int ScrollOffsetForTest => _scrollOffset;

    internal int MaxScrollForTest => MaxScroll;

    internal void ScrollToForTest(int offset) => SetScrollOffset(offset);

    internal int IndexFromYForTest(int y) => IndexFromY(y);

    internal int ItemYFromIndexForTest(int index) => ItemYFromIndex(index);

    internal RECT SubmenuAnchorForTest(RECT popupRect, int parentIndex) => SubmenuAnchor(popupRect, parentIndex);

    internal Layout.Rectangle ScrollbarTrackForTest => ScrollbarTrack;

    internal Layout.Rectangle ThumbRectForTest =>
        _scrollbar.ThumbRect(ScrollbarTrack, _scrollOffset, Rows.TotalHeight, ViewportHeight);
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`, then `tools/test.sh --project win32ui Menu` (every menu test class, including `ContextMenuRenderTests`, `ContextMenuPositionTests`, `MenuPopupMotionTests` and `MenuSubmenuDwellTests`), then `tools/test.sh --project win32ui OverlayCloseNowTests`.

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/MenuPopup.cs Controls/PopoverPositioner.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/PopoverPositioner.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git add src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/PopoverPositioner.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git commit -m "feat(menu): cap a tall menu at the work area"
```

### Task 4: Keys and type-ahead scroll the highlight into view

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (`UpdateHighlight`, line ~761 before Task 3's insertions; add `ScrollIntoView` after it)
- Test: `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs` (append)

**Interfaces:**
- Consumes: C4 (Task 3)
- Produces: nothing

**Items:** 6

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

Down, Up, Home, End and type-ahead can land on a row the viewport does not show; the pointer can only reach one it does. So a keyboard-set highlight moves the rows by the shortest distance that shows the row whole, and a mouse-set one never scrolls. The scroll runs before `UpdateHighlight`'s same-index early return, because Home on an already highlighted first row must still bring it back after the wheel moved the rows away. Keyboard jumps land at once, not animated (overlays.md:394), as `MenuItemsView.ScrollHighlightIntoView` does.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs`, add directly after `AnOffscreenRenderOfATallMenu_StopsAtThePrimaryWorkArea` (before the class's closing brace):

```csharp

    // ── Keys and type-ahead scroll the highlight into view ──

    private static void AssertRowShows(MenuPopup popup, int index, int height = 400)
    {
        int top = popup.ItemYFromIndexForTest(index);
        Assert.True(top >= 1 && top + RowH <= height - 1, $"row {index} is at local y {top}");
    }

    [Fact]
    public void DownPastTheBottomEdge_ScrollsTheNewRowFlushWithIt()
    {
        var popup = Tall(100);
        int whole = (400 - 2) / RowH; // rows the viewport shows whole
        popup.SetHighlightForTest(whole - 1);

        popup.HandleNavigationKeyForTest(VirtualKeys.Down);

        Assert.Equal(whole, popup.HighlightedIndexForTest);
        Assert.Equal((whole + 1) * RowH - (400 - 2), popup.ScrollOffsetForTest);
    }

    [Fact]
    public void UpAboveTheTopEdge_ScrollsTheNewRowFlushWithIt()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(50 * RowH);
        popup.SetHighlightForTest(50);

        popup.HandleNavigationKeyForTest(VirtualKeys.Up);

        Assert.Equal(49 * RowH, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void EndScrollsToTheLastRow_AndHomeBackToTheFirst()
    {
        var popup = Tall(100);

        popup.HandleNavigationKeyForTest(VirtualKeys.End);
        Assert.Equal(99, popup.HighlightedIndexForTest);
        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);

        popup.HandleNavigationKeyForTest(VirtualKeys.Home);
        Assert.Equal(0, popup.HighlightedIndexForTest);
        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void UpFromNothing_LandsOnTheLastRow_AndShowsIt()
    {
        var popup = Tall(100);

        popup.HandleNavigationKeyForTest(VirtualKeys.Up);

        Assert.Equal(99, popup.HighlightedIndexForTest);
        AssertRowShows(popup, 99);
    }

    [Fact]
    public void HomeOnTheHighlightedFirstRow_StillBringsItBack()
    {
        var popup = Tall(100);
        popup.HandleNavigationKeyForTest(VirtualKeys.Home);
        popup.ScrollToForTest(30 * RowH); // the wheel moved the rows away

        popup.HandleNavigationKeyForTest(VirtualKeys.Home);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void TypeAheadScrollsTheMatchIntoView()
    {
        var items = Items(100);
        items[70] = Leaf("Zebra");
        var popup = new MenuPopup(items, onDismiss: null);
        popup.LayOutForTest(400);

        popup.HandleNavigationCharForTest('z');

        Assert.Equal(70, popup.HighlightedIndexForTest);
        AssertRowShows(popup, 70);
    }

    [Fact]
    public void AMouseSetHighlightNeverScrolls()
    {
        var popup = Tall(100);

        popup.SetMouseHighlightForTest(60);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`

Expected: FAIL in six tests, each on its scroll assertion, because nothing scrolls yet: `DownPastTheBottomEdge_ScrollsTheNewRowFlushWithIt` (expected the flush offset, actual 0), `UpAboveTheTopEdge_ScrollsTheNewRowFlushWithIt` (expected `49 * RowH`, actual `50 * RowH`), `EndScrollsToTheLastRow_AndHomeBackToTheFirst` (expected `MaxScroll`, actual 0), `UpFromNothing_LandsOnTheLastRow_AndShowsIt` and `TypeAheadScrollsTheMatchIntoView` (the row is far below the viewport), `HomeOnTheHighlightedFirstRow_StillBringsItBack` (expected 0, actual `30 * RowH`). `AMouseSetHighlightNeverScrolls` passes: it guards the fix from scrolling for the pointer. Task 3's tests pass.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/MenuPopup.cs`, replace the first lines of `UpdateHighlight`:

```csharp
    private void UpdateHighlight(int idx, bool openSubmenu = true, HighlightSource source = HighlightSource.Mouse)
    {
        _highlightSource = source;
        if (idx == _highlightedIndex)
            return;
```

with:

```csharp
    private void UpdateHighlight(int idx, bool openSubmenu = true, HighlightSource source = HighlightSource.Mouse)
    {
        _highlightSource = source;
        // Keys and type-ahead can land on a row the viewport does not show; the pointer can only reach one it does.
        // Before the same-index return: Home on the highlighted first row must still bring it back after a wheel.
        if (source == HighlightSource.Keyboard)
            ScrollIntoView(idx);
        if (idx == _highlightedIndex)
            return;
```

and directly after the closing brace of `UpdateHighlight`, insert:

```csharp

    /// <summary>Show row <paramref name="index"/> whole, by the shortest move. Keyboard jumps land at once, not
    /// animated (overlays.md:394), as <see cref="MenuItemsView"/> does.</summary>
    private void ScrollIntoView(int index)
    {
        if (index < 0 || MaxScroll <= 0)
            return;
        int top = Rows.Top(index);
        int bottom = top + Rows.RowHeight(index);
        if (top < _scrollOffset)
            SetScrollOffset(top);
        else if (bottom > _scrollOffset + ViewportHeight)
            SetScrollOffset(bottom - ViewportHeight);
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`, then `tools/test.sh --project win32ui MenuKeyboardTests` and `tools/test.sh --project win32ui MenuTypeAhead`.

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/MenuPopup.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/MenuPopup.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git add src/Darkraise.Win32UI/Controls/MenuPopup.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git commit -m "feat(menu): scroll a keyboard highlight into view"
```

### Task 5: The wheel scrolls an open menu, from its own window or the owner's

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (`HandleMessage` switch; `HitPopupAtCursor` at line ~657; add `RouteWheel`, `ScrollByWheel`, `LowWord`, `HighWord`)
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:504-505` (add `TopmostOverlay` beside `TopmostOverlayIsMenu`)
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (`HandleRetainedMouseWheel`, line ~2507)
- Modify: `src/Darkraise.Win32UI/Controls/Popover.cs:1662-1677` (`RouteMouseWheel`, plus a seam after it)
- Test: `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs` (append)

**Interfaces:**
- Consumes: C4 (Task 3)
- Produces: C5 `MenuPopup.RouteWheel`, `InputRouter.TopmostOverlay`, the widened `HitPopupAtCursor` tuple, `Popover.RouteMouseWheelForTest`

**Items:** 6

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-high
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 2 = 5

`MenuPopup` handles no wheel message today. Windows may deliver `WM_MOUSEWHEEL` to the popup (the capture holder, or the window under the pointer when "Scroll inactive windows" is on) or to the owner `Window` (the focus window); Task 1's probe recorded which on this machine, and both are wired to one entry, `RouteWheel`, so the menu scrolls either way. `Popover.RouteMouseWheel` is the precedent for reading the wheel's screen point from `lParam`, and it gets the same early return: a wheel that reaches a popover (the pointer over it, or a focused EDIT inside it forwarding its wheel to the popover window) while a menu opened over it is open must reach the menu, not the popover's content. The popup under the point scrolls, or the deepest open one when the point is beside the chain, three rows per detent scaled in floating point (a sub-detent touchpad delta must not floor to nothing). The wheel is always consumed while a menu is open, so nothing behind it scrolls; after a scroll the row now under a still pointer takes the hover.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs`, add directly after `AMouseSetHighlightNeverScrolls` (before the class's closing brace):

```csharp

    // ── Wheel ──

    /// <summary>A WM_MOUSEWHEEL wParam: the delta in the high word, the key state in the low word.</summary>
    private static nint WheelParam(int delta, int keys = 0) => unchecked((nint)((delta << 16) | (keys & 0xFFFF)));

    [Fact]
    public void TheWheelScrollsThreeRowsADetent_AndStopsAtTheEnds()
    {
        var popup = Tall(100);

        popup.RouteWheel(-120, horizontal: false, 0, 0);
        Assert.Equal(3 * RowH, popup.ScrollOffsetForTest);

        popup.RouteWheel(240, horizontal: false, 0, 0);
        Assert.Equal(0, popup.ScrollOffsetForTest);

        for (int i = 0; i < 100; i++)
            popup.RouteWheel(-120, horizontal: false, 0, 0);
        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void ASubDetentWheelStillScrolls()
    {
        var popup = Tall(100);

        popup.RouteWheel(-30, horizontal: false, 0, 0);

        Assert.Equal((int)(30 / 120.0 * RowH * 3), popup.ScrollOffsetForTest);
    }

    [Fact]
    public void AHorizontalWheelIsIgnored()
    {
        var popup = Tall(100);

        popup.RouteWheel(-120, horizontal: true, 0, 0);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void TheWheelBesideTheChain_ScrollsTheDeepestOpenPopup()
    {
        var root = Tall(100);
        var sub = Tall(100);
        root.AttachSubmenuForTest(sub);

        root.RouteWheel(-120, horizontal: false, 0, 0);

        Assert.Equal(0, root.ScrollOffsetForTest);
        Assert.Equal(3 * RowH, sub.ScrollOffsetForTest);
    }

    [Fact]
    public void TheMenusOwnWheelMessage_ScrollsIt_AndASubmenusGoesThroughTheRoot()
    {
        var root = Tall(100);
        root.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);
        Assert.Equal(3 * RowH, root.ScrollOffsetForTest);

        var sub = Tall(100);
        root.AttachSubmenuForTest(sub);
        sub.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);
        Assert.Equal(3 * RowH, sub.ScrollOffsetForTest);
        Assert.Equal(3 * RowH, root.ScrollOffsetForTest); // unchanged: the deepest popup took it
    }

    [Fact]
    public void ShiftWheelOnTheMenu_IsHorizontal_AndIgnored()
    {
        var popup = Tall(100);

        popup.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120, NativeConstants.MK_SHIFT), IntPtr.Zero);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void TheOwnerWindowHandsTheWheelToAnOpenMenu_AndRoutesNothingItself()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        int routed = 0;
        window.WheelRouted += (_, _, _) => routed++;
        var popup = new MenuPopup(Items(100), onDismiss: null) { OwnerWindow = window };
        popup.LayOutForTest(400);
        popup.RunShowSequenceForTest(); // registers the chain on the window's overlay stack
        Assert.True(router.TopmostOverlayIsMenu); // precondition

        window.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);

        Assert.Equal(3 * RowH, popup.ScrollOffsetForTest);
        Assert.Equal(0, routed);
        popup.CloseAll();
    }

    [Fact]
    public void APopoverHandsTheWheelToAMenuOpenedOverIt()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest(); // the popover is on the window's overlay stack
        var menu = new MenuPopup(Items(100), onDismiss: null) { OwnerWindow = window };
        menu.LayOutForTest(400);
        menu.RunShowSequenceForTest(); // the menu opened over it is now the topmost overlay
        Assert.True(router.TopmostOverlayIsMenu); // precondition

        popover.RouteMouseWheelForTest(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);

        Assert.Equal(3 * RowH, menu.ScrollOffsetForTest);
        menu.CloseAll();
    }

    [Fact]
    public void WithNoMenuOpen_TheOwnerWindowRoutesTheWheelAsBefore()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetInputRouterForTest(new InputRouter(window));
        int routed = 0;
        window.WheelRouted += (_, _, _) => routed++;

        window.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);

        Assert.Equal(1, routed);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`

Expected: the test project fails to build with `CS1061` (`MenuPopup` does not contain a definition for `RouteWheel`; `Popover` none for `RouteMouseWheelForTest`).

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, directly after the `TopmostOverlayIsMenu` property (lines 504-505), insert:

```csharp

    /// <summary>The newest open overlay on this window's Esc stack, or null when none is open.</summary>
    internal IDismissibleOverlay? TopmostOverlay => _openOverlays.Count > 0 ? _openOverlays[^1] : null;
```

In `src/Darkraise.Win32UI/Controls/Window.cs`, in `HandleRetainedMouseWheel`, directly after its first statement `InputRouter?.DisarmAlt();`, insert:

```csharp
        // An open menu chain holds the mouse capture and is modal for the wheel, but Windows may deliver the wheel to
        // the focus window, which is this one: hand it to the menu instead of scrolling what lies behind it.
        if (_inputRouter?.TopmostOverlay is MenuPopup menu)
        {
            menu.RouteWheel(
                HighWord(wParam),
                msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0,
                LowWord(lParam),
                HighWord(lParam)
            );
            return;
        }
```

In `src/Darkraise.Win32UI/Controls/Popover.cs`, make this the first statement of `private void RouteMouseWheel(uint msg, IntPtr wParam, IntPtr lParam)` (before `var pt = new POINT ...`):

```csharp
        // A menu opened over this popover holds the mouse capture and is modal for the wheel, but the wheel can still
        // arrive here: from Windows with the pointer over the popover, or from a focused EDIT inside it, which sends its
        // wheel to this window. Hand it to the menu instead of scrolling the content behind it.
        if ((_overlayOwnerWindow ?? ResolveOwnerWindow())?.InputRouter?.TopmostOverlay is MenuPopup menu)
        {
            menu.RouteWheel(
                HighWord(wParam),
                msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0,
                LowWord(lParam),
                HighWord(lParam)
            );
            return;
        }
```

and directly after the closing brace of `RouteMouseWheel`, insert:

```csharp

    /// <summary>Test seam — the wheel as this popup window receives it.</summary>
    internal void RouteMouseWheelForTest(uint msg, nint wParam, IntPtr lParam) => RouteMouseWheel(msg, wParam, lParam);
```

In `src/Darkraise.Win32UI/Controls/MenuPopup.cs`:

1. In `HandleMessage`, add these cases to the `switch (msg)` directly before `case NativeConstants.WM_CAPTURECHANGED:`:

```csharp
            case NativeConstants.WM_MOUSEWHEEL:
            case NativeConstants.WM_MOUSEHWHEEL:
                // Delivered here when this popup holds capture or sits under the pointer; the owner window forwards
                // the wheel Windows sends to it instead. Either way the root decides which popup scrolls.
                Root.RouteWheel(
                    HighWord(wParam),
                    msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0,
                    LowWord(lParam),
                    HighWord(lParam)
                );
                return IntPtr.Zero;
```

2. Replace `HitPopupAtCursor` (its doc comment and body) with:

```csharp
    /// <summary>The deepest popup in the chain whose window contains the cursor, with the
    /// cursor's position relative to that popup, or <c>null</c> when the cursor is outside every popup.</summary>
    private (MenuPopup Popup, int LocalX, int LocalY)? HitPopupAtCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        return PopupAtScreen(pt.X, pt.Y);
    }

    /// <summary>The deepest shown popup in the chain whose window contains the screen point, with the point in its
    /// logical coordinates, or <c>null</c> outside every popup (always, for popups never shown).</summary>
    private (MenuPopup Popup, int LocalX, int LocalY)? PopupAtScreen(int screenX, int screenY)
    {
        (MenuPopup, int, int)? result = null;
        for (MenuPopup? p = this; p is not null; p = p._subPopup)
        {
            if (p.Handle == IntPtr.Zero)
                continue;
            NativeMethods.GetWindowRect(p.Handle, out var r);
            if (screenX >= r.Left && screenX < r.Right && screenY >= r.Top && screenY < r.Bottom)
                result = (p, DpiUtil.ToLogical(screenX - r.Left, p._dpiScale), DpiUtil.ToLogical(screenY - r.Top, p._dpiScale));
        }
        return result;
    }
```

3. Directly after `RouteMoveMiss` (its closing brace), insert:

```csharp

    /// <summary>
    /// The wheel while this chain is open (called on the root), wherever Windows delivered it: the popup under the
    /// point scrolls, or the deepest open one — the popup the keys act on — when the point is beside the chain. Always
    /// consumed: the chain holds the mouse, so nothing behind it may scroll. A horizontal wheel does nothing.
    /// </summary>
    internal void RouteWheel(int delta, bool horizontal, int screenX, int screenY)
    {
        if (_leaving || horizontal)
            return;
        var target = PopupAtScreen(screenX, screenY)?.Popup ?? Deepest();
        if (target.ScrollByWheel(delta) && Handle != IntPtr.Zero)
            RouteMove(); // the rows moved under a still pointer: the row now beneath it takes the hover
    }

    /// <summary>Three rows per detent, as the dropdown's list scrolls, without easing: an ownerless popup has no frame
    /// scheduler to repaint an eased scroll until it settles.</summary>
    private bool ScrollByWheel(int delta)
    {
        if (MaxScroll <= 0)
            return false;
        // Scaled in floating point: a sub-detent delta (every precision touchpad sends them) must not floor to zero.
        int amount = (int)((double)delta / NativeConstants.WHEEL_DELTA * Tokens.ControlHeight * 3);
        return SetScrollOffset(_scrollOffset - amount);
    }

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
```

`RouteMove` and `RouteClick` read `h.Popup` and `h.LocalY` from `HitPopupAtCursor` and compile unchanged against the wider tuple.

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`, then `tools/test.sh --project win32ui Menu`, then `tools/test.sh --project win32ui Wheel` (the window's wheel-routing classes, `ListBoxWheelRoutingTests` among them), then `tools/test.sh --project win32ui Popover`.

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/MenuPopup.cs Controls/Window.cs Controls/Popover.cs Core/InputRouter.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Popover.cs src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git add src/Darkraise.Win32UI/Controls/MenuPopup.cs src/Darkraise.Win32UI/Controls/Window.cs src/Darkraise.Win32UI/Controls/Popover.cs src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git commit -m "feat(menu): scroll an open menu with the wheel"
```

### Task 6: The menu scrollbar hovers, steps and drags through the root's capture

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (`CloseAll` root branch; `HandleMessage` mouse cases; `RouteMove`; `RouteClick`; scrollbar handlers and seams)
- Test: `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs` (append)

**Interfaces:**
- Consumes: C4 (Task 3), C5 (Task 5: `PopupAtScreen` and the `(Popup, LocalX, LocalY)` tuple `HitPopupAtCursor` returns)
- Produces: C6

**Items:** 6

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

A painted scrollbar must also work: its hover chrome, its stepper arrows and its thumb drag, exactly as `MenuItemsView` drives the same `ScrollbarPainter`. Only the root popup receives mouse messages (it holds capture), so the root routes a left press on any popup's strip to that popup, remembers it until the release, feeds the drag from the cursor, and swallows that release so it never activates a row. A press on the rows, a right press, and a press outside the chain behave as before.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs`, add directly after `WithNoMenuOpen_TheOwnerWindowRoutesTheWheelAsBefore` (before the class's closing brace):

```csharp

    // ── Scrollbar ──

    [Fact]
    public void TheIncrementStepper_ScrollsOneStep_WithoutStartingADrag()
    {
        var popup = Tall(100);
        var track = popup.ScrollbarTrackForTest;

        Assert.True(popup.PressScrollbarForTest(track.X + track.Width / 2, track.Bottom - 2));

        Assert.Equal(48, popup.ScrollOffsetForTest); // ScrollbarPainter's stepper step
        Assert.False(popup.IsScrollbarDraggingForTest);
    }

    [Fact]
    public void DraggingTheThumbPastTheTrackBottom_ScrollsToTheLastRow()
    {
        var popup = Tall(100);
        var track = popup.ScrollbarTrackForTest;
        var thumb = popup.ThumbRectForTest;
        int x = thumb.X + thumb.Width / 2;

        Assert.True(popup.PressScrollbarForTest(x, thumb.Y + thumb.Height / 2));
        Assert.True(popup.IsScrollbarDraggingForTest);
        popup.DragScrollbarForTest(x, track.Bottom + 200);

        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void APressOnTheRows_IsNoScrollbarPress()
    {
        var popup = Tall(100);

        Assert.False(popup.PressScrollbarForTest(20, 50));
        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void AMenuThatFits_HasNoScrollbarToPress()
    {
        var popup = new MenuPopup(Items(3), onDismiss: null);
        var (width, _) = popup.LayOutForTest(1000);

        Assert.False(popup.PressScrollbarForTest(width - 5, 10));
    }

    [Fact]
    public void TheReleaseOfAScrollbarPress_EndsTheDrag_AndActivatesNoRow()
    {
        var popup = Tall(100);
        var thumb = popup.ThumbRectForTest;

        popup.RootLeftDownForTest(popup, thumb.X + 1, thumb.Y + 1);
        Assert.True(popup.IsScrollbarDraggingForTest);

        Assert.True(popup.RootLeftUpForTest()); // consumed: RouteClick never runs for it
        Assert.False(popup.IsScrollbarDraggingForTest);
        Assert.False(popup.RootLeftUpForTest()); // the next release is a row click again
    }

    [Fact]
    public void ALeftPressOutsideTheChain_StillDismisses()
    {
        int dismissals = 0;
        var popup = new MenuPopup(Items(100), () => dismissals++);
        popup.LayOutForTest(400);

        popup.RootLeftDownForTest(null, 0, 0);

        Assert.Equal(1, dismissals);
    }

    [Fact]
    public void HoveringTheTrack_LightsTheScrollbar_AndMovingOffItClearsIt()
    {
        var popup = Tall(100);
        var track = popup.ScrollbarTrackForTest;

        popup.HoverScrollbarForTest(track.X + 2, track.Y + 40);
        Assert.True(popup.IsScrollbarHoveredForTest);

        popup.HoverScrollbarForTest(20, 40);
        Assert.False(popup.IsScrollbarHoveredForTest);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`

Expected: the test project fails to build with `CS1061` for `PressScrollbarForTest`, `IsScrollbarDraggingForTest`, `DragScrollbarForTest`, `RootLeftDownForTest`, `RootLeftUpForTest`, `HoverScrollbarForTest` and `IsScrollbarHoveredForTest`.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/MenuPopup.cs`:

1. Directly after `private readonly ScrollbarPainter _scrollbar = new();` (Task 3), insert:

```csharp
    private MenuPopup? _scrollbarPress; // root only: the popup whose strip the held left button pressed
```

2. In `CloseAll`, inside `if (_parent is null)`, add `_scrollbarPress = null;` as its first statement.

3. In `HandleMessage`, replace the four mouse cases (`WM_MOUSEMOVE`, the shared `WM_LBUTTONDOWN`/`WM_RBUTTONDOWN`, and `WM_LBUTTONUP`) with:

```csharp
            case NativeConstants.WM_MOUSEMOVE:
                if (_parent is null)
                {
                    if (!RootDragScrollbar())
                        RouteMove();
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_LBUTTONDOWN:
                if (_parent is null)
                {
                    RootLeftDown(HitPopupAtCursor());
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_RBUTTONDOWN:
                if (_parent is null)
                {
                    if (HitPopupAtCursor() is null)
                        Dismiss(); // clicked outside every popup in the chain
                    return IntPtr.Zero;
                }
                break;

            case NativeConstants.WM_LBUTTONUP:
                if (_parent is null)
                {
                    if (!RootLeftUpEndsScrollbarPress())
                        RouteClick();
                    return IntPtr.Zero;
                }
                break;
```

4. Replace `RouteMove` with:

```csharp
    private void RouteMove()
    {
        var hit = HitPopupAtCursor();
        for (MenuPopup? p = this; p is not null; p = p._subPopup)
        {
            if (hit is not { } over || !ReferenceEquals(over.Popup, p))
                p.ClearScrollbarHover();
        }

        int cursorId = NativeConstants.IDC_ARROW;
        if (hit is { } h)
        {
            h.Popup.HoverScrollbar(h.LocalX, h.LocalY);
            if (!h.Popup.IsOverScrollbar(h.LocalX, h.LocalY))
            {
                int idx = h.Popup.IndexFromY(h.LocalY);
                if (
                    idx >= 0
                    && idx < h.Popup._items.Count
                    && h.Popup._items[idx].IsEnabled
                    && !h.Popup._items[idx].IsSeparator
                )
                    cursorId = NativeConstants.IDC_HAND;
                h.Popup.UpdateHighlight(idx);
            }
        }
        else
        {
            RouteMoveMiss();
        }
        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)cursorId));
    }
```

5. In `RouteClick`, directly after the closing brace of `if (hit is not { } h) { ... }`, insert:

```csharp

        // A press on the rows released over the scrollbar strip activates nothing.
        if (h.Popup.IsOverScrollbar(h.LocalX, h.LocalY))
            return;
```

6. Directly after `ScrollByWheel` (Task 5), insert:

```csharp

    private bool IsOverScrollbar(int x, int y)
    {
        if (MaxScroll <= 0)
            return false;
        var track = ScrollbarTrack;
        return x >= track.X && x < track.Right && y >= track.Y && y < track.Bottom;
    }

    private void HoverScrollbar(int x, int y)
    {
        bool changed = MaxScroll > 0 ? _scrollbar.UpdateHover(ScrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (changed)
            Invalidate();
    }

    private void ClearScrollbarHover()
    {
        if (_scrollbar.ClearHover())
            Invalidate();
    }

    /// <summary>A left press at local (x, y): on the strip a stepper steps and the thumb or track starts a drag, and
    /// the press is consumed; elsewhere it is not.</summary>
    private bool PressScrollbar(int x, int y)
    {
        if (!IsOverScrollbar(x, y))
            return false;
        if (_scrollbar.BeginDrag(ScrollbarTrack, x, y, _scrollOffset, Rows.TotalHeight, ViewportHeight) is int offset)
            SetScrollOffset(offset);
        Invalidate();
        return true;
    }

    private void DragScrollbar(int x, int y) =>
        SetScrollOffset(_scrollbar.DragTo(ScrollbarTrack, x, y, Rows.TotalHeight, ViewportHeight));

    /// <summary>The root's left press, resolved to the popup under the pointer (null: outside every popup).</summary>
    private void RootLeftDown((MenuPopup Popup, int LocalX, int LocalY)? hit)
    {
        if (hit is not { } h)
        {
            Dismiss(); // clicked outside every popup in the chain
            return;
        }
        if (h.Popup.PressScrollbar(h.LocalX, h.LocalY))
            _scrollbarPress = h.Popup;
    }

    /// <summary>While a thumb drag is held, the cursor drives it, wherever it is; false when no drag is held.</summary>
    private bool RootDragScrollbar()
    {
        if (_scrollbarPress is not { } p || !p._scrollbar.IsDragging || p.Handle == IntPtr.Zero)
            return false;
        NativeMethods.GetCursorPos(out var pt);
        NativeMethods.GetWindowRect(p.Handle, out var r);
        p.DragScrollbar(DpiUtil.ToLogical(pt.X - r.Left, p._dpiScale), DpiUtil.ToLogical(pt.Y - r.Top, p._dpiScale));
        return true;
    }

    /// <summary>The root's left release: true when it ends a scrollbar press, which activates no row.</summary>
    private bool RootLeftUpEndsScrollbarPress()
    {
        if (_scrollbarPress is not { } p)
            return false;
        _scrollbarPress = null;
        if (p._scrollbar.IsDragging)
        {
            p._scrollbar.EndDrag();
            p.Invalidate();
        }
        return true;
    }
```

7. Directly after `ThumbRectForTest` (Task 3's seams), insert:

```csharp

    internal bool PressScrollbarForTest(int x, int y) => PressScrollbar(x, y);

    internal void DragScrollbarForTest(int x, int y) => DragScrollbar(x, y);

    internal void HoverScrollbarForTest(int x, int y) => HoverScrollbar(x, y);

    internal bool IsScrollbarDraggingForTest => _scrollbar.IsDragging;

    internal bool IsScrollbarHoveredForTest => _scrollbar.IsHovered;

    /// <summary>The root's left press as <c>WM_LBUTTONDOWN</c> resolves it, with the hit given instead of read from the cursor.</summary>
    internal void RootLeftDownForTest(MenuPopup? popup, int x, int y) => RootLeftDown(popup is null ? null : (popup, x, y));

    internal bool RootLeftUpForTest() => RootLeftUpEndsScrollbarPress();
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`, then `tools/test.sh --project win32ui Menu` (`MenuPopupDismissLatchTests` and `MenuHoverTransferTests` cover the press, release and move paths this task reshaped).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/MenuPopup.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/MenuPopup.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git add src/Darkraise.Win32UI/Controls/MenuPopup.cs tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs
git commit -m "feat(menu): drag and step the menu scrollbar"
```

### Task 7: A 2,000-item context menu in the demo, checked live with the owed checks

**Files:**
- Modify: `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs` (`BuildContextMenu`, line ~914: a second section; `BuildContextRegion`, line ~1061: its region moves into a helper; add `BuildTallContextRegion` and `ContextRegionFor`)
- Create (git-ignored, not committed): `.superpowers/tmp/menus-live-check.txt`, `.superpowers/tmp/menus-owed-checks.txt`

**Interfaces:**
- Consumes: C4 (Task 3), C5 (Task 5), C6 (Task 6), C9 (closeout plan 4's record), `tools/drive.ps1` (closeout plan 4)
- Produces: C7 (the live-check record), C9 (`menus-owed-checks.txt`)

**Items:** 6, 25

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

Every new state ships with a demo entry, so the ContextMenu page gains a 2,000-item menu. No capture reaches an open popup, so the open menu is checked by driving the demo: it opens without visible delay, stops at the work area, and every part of it is reached by the wheel and the keys. In the same demo session the task drives every owed live check (C9) that closeout plan 4's record lacks, so the closing task can write each one's outcome.

- [ ] **Step 1: Add the demo entry**

In `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs`, in `BuildContextMenu`, directly after the `stack.Add(Section("Right-click region", ...));` statement (it ends with the `Label` about the Theme page's Radius setting, then `)` `)` `);`), insert:

```csharp

        stack.Add(
            Section(
                "Taller than the screen (2,000 items)",
                """
                var menu = new ContextMenu();
                for (int i = 1; i <= 2000; i++)
                {
                    if (i > 1 && i % 50 == 1)
                        menu.Items.Add(MenuItem.Separator());
                    menu.Items.Add(new MenuItem { Text = $"Item {i}", Command = pickCommand });
                }
                // The menu stops at the screen's work area and scrolls: the wheel, the
                // scrollbar, the arrow keys, Home / End and type-ahead reach every row.
                menu.Show(IntPtr.Zero, region);
                """,
                BuildTallContextRegion()
            )
        );
```

Replace the tail of `BuildContextRegion`, from `var region = new ContextRegion(menu)` through `return region;`, with:

```csharp
        return ContextRegionFor(menu, text, surface);
    }

    /// <summary>A 2,000-row context menu, far taller than any screen, so the cap and the scrolling can be tried (XP-151).</summary>
    private static Control BuildTallContextRegion()
    {
        var menu = new ContextMenu();
        var pick = new RelayCommand(() => { });
        for (int i = 1; i <= 2000; i++)
        {
            if (i > 1 && i % 50 == 1)
                menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(new MenuItem { Text = $"Item {i}", Command = pick });
        }
        return ContextRegionFor(menu, "Right-click inside this region to open a 2,000-item menu.", SurfaceLevel.Surface1);
    }

    private static Control ContextRegionFor(ContextMenu menu, string text, SurfaceLevel surface)
    {
        var region = new ContextRegion(menu)
        {
            Surface = surface,
            ShowBorder = true,
            CornerRadius = 8,
            Padding = new Padding(24),
            Width = 360,
            Height = 140,
        };
        region.Add(
            new Label
            {
                Text = text,
                TextColor = ThemeColor.Muted,
                Wrap = true,
                Width = 300,
                // The label fills the region; without this it absorbs the right-click (hit-testing
                // returns the deepest control and does not bubble), so the menu never opened.
                IsHitTestVisible = false,
            }
        );
        return region;
```

(the closing brace that ended `BuildContextRegion` now ends `ContextRegionFor`). Build it: `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj` reports no error.

- [ ] **Step 2: Look at the page**

```bash
tools/capture.sh --mode dark,light "ContextMenu"
```

Open both PNGs it prints: the new "Taller than the screen (2,000 items)" section sits second, its bordered region and muted label laid out like the first section's, in dark and light.

- [ ] **Step 3: Check the open menu live**

Read the usage block at the top of `tools/drive.ps1` and send input only through it (it confirms the foreground window belongs to the demo before each input).

```bash
tools/app.sh demo start
```

1. Open the `ContextMenu` page and right-click inside the second section's region. Take a screenshot at once and open it: the menu is already up (no visible delay), its top edge at or below the work area's top and its bottom edge at or above the taskbar, the first rows ("Item 1", "Item 2", ...) visible, and a scrollbar pill on its right edge.
2. With the pointer over the menu, send ten wheel notches down; screenshot: the rows moved by about thirty ("Item 31" near the top).
3. Press End; screenshot: "Item 2000" is the last row, flush with the bottom border, highlighted.
4. Press Home; screenshot: "Item 1" is back at the top, highlighted.
5. Press Esc; screenshot: the menu is gone.

```bash
mkdir -p .superpowers/tmp
printf '%s\n' "seen $(date +%F): <one sentence per numbered step above, what each screenshot showed>" > .superpowers/tmp/menus-live-check.txt
cat .superpowers/tmp/menus-live-check.txt
```

Write what the screenshots showed in place of the `<...>` placeholder, or `not run: <reason>` (for example a verb `tools/drive.ps1` lacks) when the drive could not run. Report any step whose screenshot does not show what is listed as a finding; never record a step as seen that was not.

- [ ] **Step 4: Drive the owed checks closeout plan 4's record lacks**

```bash
REC=docs/superpowers/notes/2026-10-19-closeout-live-checks.md
for id in CW-O-T03 CW-O-T07 CW-O-T17 CW-O-T21 CW-O-T25 CW-O-T10; do grep -qF -- "$id" "$REC" 2>/dev/null || echo "$id"; done
```

The loop prints each owed check the record lacks (all six when the record does not exist). For each printed ID, in the order printed and with the demo still running, do the check its bullet describes in the "Owed to the owner" section of `docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md` (the bullet starting `- Task 3: Win32UI Demo` is `CW-O-T03`, `- Task 7: Win32UI Demo` is `CW-O-T07`, and so on by task number), switching dark and light on the Theme page where the bullet says both, taking a screenshot of each state it names and opening it. `CW-O-T10` closes the demo window with Alt+F4, so it runs last; after it, `pwsh -NoProfile -File tools/orphans.ps1` must list no leftover darkraise process. Then write one line per printed ID:

```bash
printf '%s\n' "<ID> seen $(date +%F): <what the screenshots showed> (<screenshot paths>)" >> .superpowers/tmp/menus-owed-checks.txt
```

or `<ID> not run: <reason>` for a check the driver cannot reach. A check whose screenshot shows the defect its bullet describes is recorded as seen with that finding, and reported. Finally:

```bash
tools/app.sh demo stop
cat .superpowers/tmp/menus-owed-checks.txt 2>/dev/null
```

Expected: `demo stopped` (or `demo not started by tools/app.sh` after `CW-O-T10` closed it), and one line per ID the loop printed.

- [ ] **Step 5: Commit**

```bash
csharpier format samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs
git add samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs
git commit -m "feat(menu): demo a 2,000-item context menu"
```

### Task 8: The single-line TextBox paints and hit-tests inside its border and Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:1147-1159` (`OnPaint`), `:1396-1401` (`ClearButtonHit`), `:1499` (`CharIndexFromPoint`), and a seam after `ClickClearForTest` (line 1419)
- Modify: `src/Darkraise.Win32UI/Controls/Textarea.cs:244-248` (`PaintedArea`)
- Test: `tests/Darkraise.Win32UI.Tests/TextBoxContentBoxTests.cs` (new)
- Test: `tests/Darkraise.Win32UI.Tests/TextareaTests.cs` (append after `Resize_grip_press_lands_on_the_painted_grip_with_padding`)

**Interfaces:**
- Consumes: `Control.LocalContentBox()` (closeout plan 2, on master)
- Produces: nothing

**Items:** 22, 25

**Triage:** `CR-22, CW-T25-1`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 1 = 4

The renderer hands a visual-node TextBox its content box (inside the border and Padding), but the HWND paint path passes the whole client, so there the border and Padding are painted over. `CharIndexFromPoint` subtracts only the inner text padding, so in both modes a press lands `border + Padding.Left` pixels to the right of the character painted under it, and the clear button's hit zone reads `Width`, so with right Padding it sits in the padding instead of over the painted glyph. All three now read `LocalContentBox()`. `Textarea` inherits this `OnPaint` and matches its HWND path through `PaintedArea()`, so that method now returns the content box in both modes, which also makes its measure (which already adds Padding) agree with its HWND paint (`CW-T25-1`).

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Win32UI.Tests/TextBoxContentBoxTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Closeout register row 22: the single-line TextBox paints, hit-tests and places its clear button inside its border
/// and Padding in HWND mode too, so a press lands on the character painted under it.
/// </summary>
[Collection("ThemeManager")]
public class TextBoxContentBoxTests
{
    public TextBoxContentBoxTests() => ThemeManager.Initialize();

    // Border 1 on every edge, Padding 40 left and 24 right: the content box runs from x 41 to x 275.
    private static TextBox Padded(string text) =>
        new()
        {
            Width = 300,
            Height = 36,
            Padding = new Padding(40, 0, 24, 0),
            Text = text,
        };

    [Fact]
    public void HwndModePaint_DrawsTheTextInsideTheBorderAndPadding()
    {
        var box = Padded("abcdefghij");
        var ctx = new RecordingDrawingContext();

        box.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, box.Width, box.Height)));

        var text = Assert.Single(ctx.Texts, t => t.Text == "abcdefghij");
        Assert.Equal((float)(1 + 40 + TextBox.InnerTextPadding), text.X);
    }

    [Fact]
    public void APressJustInsideThePaintedTextStart_IsCharacterZero()
    {
        var box = Padded("abcdefghij");

        Assert.Equal(0, box.CharIndexFromPointForTest(1 + 40 + TextBox.InnerTextPadding + 1, 18));
    }

    [Fact]
    public void TheClearButtonHitZone_EndsAtThePaddedContentEdge()
    {
        var box = Padded("abc");
        box.ShowClearButton = true;
        int glyphRight = 300 - 1 - 24 - TextBox.InnerTextPadding;

        box.OnMouseMove(glyphRight - 2, 18); // over the painted glyph
        Assert.Equal(CursorType.Hand, box.Cursor);

        box.OnMouseMove(300 - 5, 18); // in the right Padding, past the content edge
        Assert.Equal(CursorType.IBeam, box.Cursor);
    }
}
```

In `tests/Darkraise.Win32UI.Tests/TextareaTests.cs`, add directly after `Resize_grip_press_lands_on_the_painted_grip_with_padding` (before the class's closing brace):

```csharp

    [Fact]
    public void HwndModePaint_PutsTheResizeGripInsideThePadding_WherePressesFindIt()
    {
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Resize = TextareaResize.Vertical,
            Padding = new Padding(0, 0, 24, 24),
        };
        spy.Add(ta); // stays an HWND-mode control: IsVisualNode is left false
        ta.CursorScreenYForTests = 500;

        var ctx = new RecordingDrawingContext();
        ta.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, ta.Width, ta.Height)));
        var grip = ctx.Rects.Where(r => r.Op == "DrawLine" && r.Thickness == 1.5f).ToList();
        Assert.Equal(3, grip.Count);
        int right = (int)grip.Max(r => r.X + r.W);
        int bottom = (int)grip.Max(r => r.Y + r.H);
        Assert.True(right <= 200 - 1 - 24 && bottom <= 120 - 1 - 24, $"the grip ends at ({right}, {bottom})");

        ta.OnMouseDown(MouseButton.Left, right - 2, bottom - 2);
        ta.CursorScreenYForTests = 540;
        ta.OnMouseMove(right - 2, bottom + 38);
        ta.OnMouseUp(MouseButton.Left, right - 2, bottom + 38);

        Assert.Equal(160, ta.Height);
    }
```

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui TextBoxContentBoxTests` and `tools/test.sh --project win32ui TextareaTests`

Expected: the Win32UI test project first fails to build with `CS1061` (`TextBox` does not contain a definition for `CharIndexFromPointForTest`). With only the seam added (Step 3's last edit), the reds are: `HwndModePaint_DrawsTheTextInsideTheBorderAndPadding` (expected 50, actual 9: the text is drawn at `InnerTextPadding` from x 0), `APressJustInsideThePaintedTextStart_IsCharacterZero` (actual about 5 or 6: the press is read 41 px into the text), `TheClearButtonHitZone_EndsAtThePaddedContentEdge` (the first assertion: expected `Hand`, actual `IBeam`, because the zone starts at `Width - InnerTextPadding - 16 - SpacingXs`, right of the painted glyph), `HwndModePaint_PutsTheResizeGripInsideThePadding_WherePressesFindIt` (the grip ends at about (200, 120)). If the Textarea press in HWND mode fails to start a resize for a reason other than the box (for example a precondition only a visual node meets), stop and report.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/TextBox.cs`:

In `OnPaint`, replace `OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));` with:

```csharp
        // The renderer hands a visual node its content box; this path paints into the same box, or the border and
        // Padding are painted over and a press lands off the character drawn under it.
        OnPaintContent(e.Context, LocalContentBox());
```

Replace `ClearButtonHit` with:

```csharp
    /// <summary>Hit-test the clear button: a forgiving strip from just before the painted glyph to the content edge.</summary>
    private bool ClearButtonHit(int x, int y)
    {
        var box = LocalContentBox();
        int zoneLeft = box.Right - InnerTextPadding - ClearButtonSize - Tokens.SpacingXs;
        return x >= zoneLeft && x <= box.Right && y >= 0 && y <= Height;
    }
```

Replace `protected virtual int CharIndexFromPoint(int x, int y) => GetCharIndexFromX(x - InnerTextPadding + _scrollX);` with:

```csharp
    protected virtual int CharIndexFromPoint(int x, int y) =>
        GetCharIndexFromX(x - LocalContentBox().X - InnerTextPadding + _scrollX);
```

Directly after `internal void ClickClearForTest() => OnClearClicked();`, insert:

```csharp

    /// <summary>Test seam — the character index a press at local (x, y) places the caret before.</summary>
    internal int CharIndexFromPointForTest(int x, int y) => CharIndexFromPoint(x, y);
```

In `src/Darkraise.Win32UI/Controls/Textarea.cs`, replace `PaintedArea` and its doc comment (lines 244-248) with:

```csharp
    /// <summary>
    /// The box <see cref="OnPaintContent"/> receives: the content box, which the renderer hands a visual node and
    /// <see cref="TextBox"/>'s own HWND paint path now paints into as well.
    /// </summary>
    private Rectangle PaintedArea() => LocalContentBox();
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui TextBox` (every TextBox class), `tools/test.sh --project win32ui Textarea`, `tools/test.sh --project win32ui NumberInput` and `tools/test.sh --project win32ui ScrubField` (both host a TextBox as their input box).

Expected: PASS, no failures. If an existing test fails only by the new offset (the border plus `Padding.Left`, or a shifted clear-button zone), report it and do not edit it. Then `tools/warnings.sh win32ui Controls/TextBox.cs Controls/Textarea.cs` reports no warning. The demo window is retained (`Window.PropagateRetainedMode` makes every child a visual node), so no demo page shows the HWND paint path and no capture applies; the hit-test change is a 1 px correction plus `Padding.Left` in retained mode, which the tests pin.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs src/Darkraise.Win32UI/Controls/Textarea.cs tests/Darkraise.Win32UI.Tests/TextBoxContentBoxTests.cs tests/Darkraise.Win32UI.Tests/TextareaTests.cs
git add src/Darkraise.Win32UI/Controls/TextBox.cs src/Darkraise.Win32UI/Controls/Textarea.cs tests/Darkraise.Win32UI.Tests/TextBoxContentBoxTests.cs tests/Darkraise.Win32UI.Tests/TextareaTests.cs
git commit -m "fix(textbox): paint and hit-test inside Padding"
```

### Task 9: ImageView applies the image aspect to its content box

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ImageView.cs:578-587` (`MeasureOverride`)
- Test: `tests/Darkraise.Win32UI.Tests/ImageViewTests.cs` (after `MeasureOverride_ExplicitSize_ReturnsThatSize_NotAvailable`, line ~54)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 23

**Triage:** `CR-23`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

With one explicit side, `MeasureOverride` derives the other from the image aspect over the outer box, but the picture is drawn into the content box, so with Padding (or a consumer border) the free side comes out wrong: a 2:1 image in a 120-wide view with Padding 10 is drawn 100 by 50 inside, so the view must be 70 tall, not 60. The insets come off the authored side before the aspect is applied and go back on the free side. Without an image the square fallback stays.

- [ ] **Step 1: Write the failing tests**

In `tests/Darkraise.Win32UI.Tests/ImageViewTests.cs`, add directly after `MeasureOverride_ExplicitSize_ReturnsThatSize_NotAvailable`:

```csharp

    [Fact]
    public void MeasureOverride_ExplicitWidth_AppliesTheImageAspectInsideThePadding()
    {
        var iv = new ImageView { Width = 120, Padding = new Padding(10) };
        iv.SetImage(new byte[200 * 100 * 4], 200, 100); // 2:1

        var measured = iv.MeasureOverride(new Darkraise.Win32UI.Layout.Size(500, 500));

        Assert.Equal((120, 50 + 20), (measured.Width, measured.Height)); // content 100 x 50, plus the Padding
    }

    [Fact]
    public void MeasureOverride_ExplicitHeight_AppliesTheImageAspectInsideThePadding()
    {
        var iv = new ImageView { Height = 70, Padding = new Padding(10) };
        iv.SetImage(new byte[200 * 100 * 4], 200, 100);

        var measured = iv.MeasureOverride(new Darkraise.Win32UI.Layout.Size(500, 500));

        Assert.Equal((100 + 20, 70), (measured.Width, measured.Height)); // content 100 x 50, plus the Padding
    }
```

If the file has no `using Darkraise.Win32UI.Layout;`, `Padding` resolves through that namespace: add the using rather than qualifying it.

- [ ] **Step 2: Run the tests and watch them fail**

Run: `tools/test.sh --project win32ui ImageViewTests`

Expected: FAIL in both: the explicit-width test reports `(120, 60)` (the aspect applied to the outer 120), the explicit-height test `(140, 70)`.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ImageView.cs`, replace `MeasureOverride` with:

```csharp
    public override Size MeasureOverride(Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Size(AuthoredWidth, AuthoredHeight);

        // The picture is drawn into the content box, so the aspect belongs to it: take the border and Padding off the
        // authored side, scale, and put them back on the free side.
        var insets = InflateByBoxInsets(new Size(0, 0));
        if (HasExplicitWidth)
            return new Size(
                AuthoredWidth,
                HasImage ? Scaled(AuthoredWidth - insets.Width, _imgH, _imgW) + insets.Height : AuthoredWidth
            );
        if (HasExplicitHeight)
            return new Size(
                HasImage ? Scaled(AuthoredHeight - insets.Height, _imgW, _imgH) + insets.Width : AuthoredHeight,
                AuthoredHeight
            );
        return available;
    }

    private static int Scaled(int contentSide, int numerator, int denominator) =>
        (int)MathF.Round(Math.Max(0, contentSide) * numerator / (float)denominator);
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui ImageView` (every ImageView class).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/ImageView.cs` reports no warning. No demo ImageView sets Padding with one explicit side (`MediaDemos.cs` "width only" and "height only" use none), so no page changes and no capture applies.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/ImageView.cs tests/Darkraise.Win32UI.Tests/ImageViewTests.cs
git add src/Darkraise.Win32UI/Controls/ImageView.cs tests/Darkraise.Win32UI.Tests/ImageViewTests.cs
git commit -m "fix(imageview): keep aspect inside Padding"
```

### Task 10: TreeView hands out its selection read-only

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TreeView.Selection.cs:1-20` (usings, `SelectedNodes`, `RaiseSelectionChangedMulti`)
- Test: `tests/Darkraise.Win32UI.Tests/TreeViewSelectionTests.cs` (after `Extended_CtrlClick_TogglesMembership`, line ~49)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 24

**Triage:** `CR-24`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

`SelectedNodes` and the `SelectionChangedMulti` payload are the internal `List<TreeNode>` typed as `IReadOnlyList<TreeNode>`, so a caller can cast them back and add or remove nodes behind the tree's back (the selection flags and the primary node would then disagree with the list). A cached `ReadOnlyCollection<TreeNode>` over the list is handed out instead: still live, so a consumer that kept the reference sees what it saw before, and allocated once.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/TreeViewSelectionTests.cs`, add directly after `Extended_CtrlClick_TogglesMembership`:

```csharp

    [Fact]
    public void TheSelectionIsHandedOutReadOnly_AndStaysLive()
    {
        var tree = Flat(3, TreeSelectionMode.Extended, out var nodes);
        IReadOnlyList<TreeNode>? raised = null;
        tree.SelectionChangedMulti += selected => raised = selected;
        var held = tree.SelectedNodes;

        tree.SelectFromClickForTest(nodes[1], ctrl: false, shift: false);

        Assert.True(((ICollection<TreeNode>)held).IsReadOnly);
        Assert.False(held is List<TreeNode>);
        Assert.NotNull(raised);
        Assert.True(((ICollection<TreeNode>)raised).IsReadOnly);
        Assert.Equal(new[] { nodes[1] }, held); // the reference taken before the change sees it
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui TreeViewSelectionTests`

Expected: FAIL on the first assertion: `held` is the internal `List<TreeNode>`, whose `ICollection<T>.IsReadOnly` is false.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/TreeView.Selection.cs`, add `using System.Collections.ObjectModel;` above the `namespace` line, and replace:

```csharp
    /// <summary>Every selected node; the primary is <see cref="SelectedNode"/>.</summary>
    public IReadOnlyList<TreeNode> SelectedNodes => _selected;
```

with:

```csharp
    // A live read-only view: the list itself would let a caller cast it back and change the selection behind the
    // tree's back.
    private ReadOnlyCollection<TreeNode>? _selectedView;

    /// <summary>Every selected node, read-only and live; the primary is <see cref="SelectedNode"/>.</summary>
    public IReadOnlyList<TreeNode> SelectedNodes => _selectedView ??= _selected.AsReadOnly();
```

and replace `private void RaiseSelectionChangedMulti() => SelectionChangedMulti?.Invoke(_selected);` with:

```csharp
    private void RaiseSelectionChangedMulti() => SelectionChangedMulti?.Invoke(SelectedNodes);
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui TreeView` (every TreeView class).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/TreeView.Selection.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TreeView.Selection.cs tests/Darkraise.Win32UI.Tests/TreeViewSelectionTests.cs
git add src/Darkraise.Win32UI/Controls/TreeView.Selection.cs tests/Darkraise.Win32UI.Tests/TreeViewSelectionTests.cs
git commit -m "fix(treeview): hand out the selection read-only"
```

### Task 11: A replaced Collapsible summary control gets a transparent flag back

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs` (new test after `ReplacingTheSummaryContent_HandsTheOldControlBackAsItWasGiven`, which ends at about line 239)
- Fault check only (reverted, not committed): `src/Darkraise.Win32UI/Controls/Collapsible.cs:178`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T02-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`Collapsible.HeaderSummaryContent` saves the incoming control's `IsHitTestTransparent` and restores it when the control is replaced or cleared, but every existing test hands it a control whose flag starts `false`, so a setter that always restored `false` would pass. This test starts with `true`. The behaviour already holds on master, so the test is shown red against a deliberate fault and the fault is reverted (spec goal 3).

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`, directly after the test `ReplacingTheSummaryContent_HandsTheOldControlBackAsItWasGiven` (its closing brace, before the next `[Fact]`), add:

```csharp

    [Fact]
    public void ClearingTheSummaryContent_RestoresAHitTestTransparentFlagItCameWith()
    {
        var pane = new Collapsible { Title = "Color" };
        var transparent = new Probe(10, 10) { IsHitTestTransparent = true };

        pane.HeaderSummaryContent = transparent;
        pane.HeaderSummaryContent = null;

        Assert.True(transparent.IsHitTestTransparent);
    }
```

- [ ] **Step 2: Run it and watch it pass**

Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`

Expected: PASS. The setter saves `true` in `_summaryWasHitTestTransparent` and restores it on clear.

- [ ] **Step 3: Show it red against a deliberate fault, then revert**

In `src/Darkraise.Win32UI/Controls/Collapsible.cs`, in the `HeaderSummaryContent` setter, change the line `old.IsHitTestTransparent = _summaryWasHitTestTransparent;` to `old.IsHitTestTransparent = false;`. Run `tools/test.sh --project win32ui CollapsibleSummaryTests`.

Expected: FAIL in `ClearingTheSummaryContent_RestoresAHitTestTransparentFlagItCameWith` only (`Assert.True` failed); the other tests in the class pass, because each of them expects `false` back.

Revert: `git checkout -- src/Darkraise.Win32UI/Controls/Collapsible.cs`.

- [ ] **Step 4: Run it and watch it pass**

Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`

Expected: PASS, no failures. `git status --short` lists only the test file.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs
git add tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs
git commit -m "test(collapsible): restore summary transparency"
```

### Task 12: RichTooltip re-reads its insets on a theme change

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs` (new test after `InsetsAndContentWidthFollowADensityChangeMadeAfterAttach`, the last test in the class)
- Fault check only (reverted, not committed): `src/Darkraise.Win32UI/Controls/RichTooltip.cs:96-100` (`RichTip.OnThemeChanged`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T03-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`RichTip` re-applies its theme values in `Open()` and in `OnThemeChanged()`. The density test opens the tip, so deleting the `ApplyTokens()` call from `OnThemeChanged` leaves every test green. This test changes the density and raises the theme change directly, without an open (`OnThemeChanged` is `protected internal`, so the test assembly can call it; the tip has no HWND, so `ThemeManager` does not reach it on its own). The behaviour already holds, so the test is shown red against the deleted call and the fault is reverted.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs`, directly after the theory `InsetsAndContentWidthFollowADensityChangeMadeAfterAttach` (before the class's closing brace), add:

```csharp

    [Fact]
    public void AThemeChangeWithoutAnOpen_ReappliesTheInsetsAndContentWidth()
    {
        var tip = RichTooltip.Attach(new Button(), "Move", "V");
        int before = ThemeManager.Current.SpacingSm;
        try
        {
            ThemeManager.SetDensity(Density.Compact);
            int spacing = ThemeManager.Current.SpacingSm;
            Assert.NotEqual(before, spacing); // precondition: the density step changes the token

            tip.OnThemeChanged();

            Assert.Equal(new Padding(spacing), tip.ContentInsets);
            Assert.Equal(RichTooltip.Width - 2 * spacing, Root(tip).Width);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }
```

- [ ] **Step 2: Run it and watch it pass**

Run: `tools/test.sh --project win32ui RichTooltipTests`

Expected: PASS. `RichTip.OnThemeChanged` calls `ApplyTokens()` before `base.OnThemeChanged()`, and the HWND-free base returns after pushing the corner preference.

- [ ] **Step 3: Show it red against a deliberate fault, then revert**

In `src/Darkraise.Win32UI/Controls/RichTooltip.cs`, inside `RichTip.OnThemeChanged`, delete the line `ApplyTokens();` (keep `base.OnThemeChanged();`). Run `tools/test.sh --project win32ui RichTooltipTests`.

Expected: FAIL in `AThemeChangeWithoutAnOpen_ReappliesTheInsetsAndContentWidth` only, on `Assert.Equal(new Padding(spacing), tip.ContentInsets)` (the insets keep the Comfortable value); the density theory still passes, because `Open()` re-applies.

Revert: `git checkout -- src/Darkraise.Win32UI/Controls/RichTooltip.cs`.

- [ ] **Step 4: Run it and watch it pass**

Run: `tools/test.sh --project win32ui RichTooltipTests`

Expected: PASS, no failures. `git status --short` lists only the test file.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
git add tests/Darkraise.Win32UI.Tests/RichTooltipTests.cs
git commit -m "test(richtooltip): reapply tokens on theme change"
```

### Task 13: TextBox reads Shift once for Tab and pins a kept Shift+Tab

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:199-205` (the `vk == VkTab` branch of `EditSubclassProc`'s `WM_KEYDOWN` handling)
- Test: `tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs` (a new probe class after `ShiftTabYieldingBox`, lines 43-49; a new test after `AnEditorThatKeepsTabButYieldsShiftTab_ForwardsOnlyShiftTab`, lines 141-148)
- Fault check only (reverted, not committed): `src/Darkraise.Win32UI/Controls/TextBox.cs:132` (`TabMovesFocus`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T04-1, CW-T04-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

Two parts, no behaviour change. The tidy: the `WM_KEYDOWN` Tab branch reads `InputState.IsKeyDown(VkShift)` once for the gate and again for the forward; it now reads it once. The `else if` chain stays equivalent: Tab is not in `IsInterceptableVk`'s list, so a Tab the gate keeps fell through the chain before and still does. The test gap: no test covers an editor that yields Tab but keeps Shift+Tab (`WantsTabKey = false`, `WantsShiftTabKey = true`). The gate already returns the right answers, so the test is shown red against a fault that keeps Shift+Tab only while Tab is also kept.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs`, directly after the class `ShiftTabYieldingBox` (its closing brace, before the `/// <summary>Exposes the protected <c>IsMultiline</c>` comment), add:

```csharp

    /// <summary>Yields Tab to focus navigation but keeps Shift+Tab, the other half of the split.</summary>
    private sealed class ShiftTabKeepingBox : TextBox
    {
        protected internal override bool WantsShiftTabKey => true;
    }
```

Directly after the test `AnEditorThatKeepsTabButYieldsShiftTab_ForwardsOnlyShiftTab` (before `PlainTextBox_TabMovesFocus_IsTrueByDefault`), add:

```csharp

    [Fact]
    public void AnEditorThatYieldsTabButKeepsShiftTab_ForwardsOnlyTab()
    {
        var editor = new ShiftTabKeepingBox();

        Assert.True(editor.TabMovesFocus(shift: false)); // Tab goes to the router
        Assert.False(editor.TabMovesFocus(shift: true)); // Shift+Tab stays with the EDIT
    }
```

- [ ] **Step 2: Run it and watch it pass**

Run: `tools/test.sh --project win32ui TabForwardingTests`

Expected: PASS (`TabMovesFocus` reads `!WantsShiftTabKey` for a Shift press).

- [ ] **Step 3: Show the test red against a deliberate fault, revert, then tidy the branch**

In `src/Darkraise.Win32UI/Controls/TextBox.cs`, change `internal bool TabMovesFocus(bool shift) => shift ? !WantsShiftTabKey : !WantsTabKey;` to `internal bool TabMovesFocus(bool shift) => shift ? !(WantsShiftTabKey && WantsTabKey) : !WantsTabKey;`. Run `tools/test.sh --project win32ui TabForwardingTests`.

Expected: FAIL in `AnEditorThatYieldsTabButKeepsShiftTab_ForwardsOnlyTab` only, on `Assert.False(editor.TabMovesFocus(shift: true))`; `AnEditorThatKeepsTabButYieldsShiftTab_ForwardsOnlyShiftTab` and `WantsTabKeyEditor_KeepsTab_NoForward_NoCharSwallow` still pass.

Revert: `git checkout -- src/Darkraise.Win32UI/Controls/TextBox.cs`.

Then, in the same file, replace the Tab branch of the `WM_KEYDOWN` handling (lines 199-205):

```csharp
            else if (vk == VkTab && owner.TabMovesFocus(InputState.IsKeyDown(VkShift)))
            {
                bool shift = InputState.IsKeyDown(VkShift);
                bool ctrl = InputState.IsKeyDown(VkControl);
                if (owner.HandleTabForward(ctrl, shift))
                    return IntPtr.Zero;
            }
```

with:

```csharp
            else if (vk == VkTab)
            {
                bool shift = InputState.IsKeyDown(VkShift);
                if (owner.TabMovesFocus(shift) && owner.HandleTabForward(InputState.IsKeyDown(VkControl), shift))
                    return IntPtr.Zero;
            }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui TabForwardingTests`, `tools/test.sh --project win32ui WantsShiftTabKeyTests` and `tools/test.sh --project win32ui TextBox`

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/TextBox.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs
git add src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/TabForwardingTests.cs
git commit -m "refactor(textbox): read Shift once for Tab"
```

### Task 14: UniformGridLayout caps an explicit height and keeps the margin inset

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs` (two tests after `Arrange_AnExplicitSizeBeatsTheStretch_AtTheCellStart_AndCappedAtIt`, which ends at line 110)
- Fault check only (reverted, not committed): `src/Darkraise.Win32UI/Layout/UniformGridLayout.cs` (`Arrange` and `AlignInCell`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T05-1, CW-T05-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

The explicit-size test caps only a too-wide child, and no test gives an explicitly sized child a margin. Both behaviours hold on master (`AlignInCell` caps each explicit axis with `Math.Min`, and `Arrange` deflates the cell by the margin before aligning), so each test is shown red against its own one-line fault, reverted each time.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs`, directly after the test `Arrange_AnExplicitSizeBeatsTheStretch_AtTheCellStart_AndCappedAtIt` (before `Measure_CellWidthSet_ReportsHeightForComputedRowCount`), add:

```csharp

    [Fact]
    public void Arrange_AnExplicitHeightTallerThanTheCell_IsCappedAtTheCell()
    {
        var grid = new UniformGridLayout { Columns = 2 };
        var tooTall = new TestControl(0, 150) { Height = 150 };
        var fits = new TestControl(0, 40) { Height = 40 };

        grid.Arrange([tooTall, fits], new Rectangle(0, 0, 200, 100), Padding.Zero);

        // One row of two 100 x 100 cells.
        Assert.Equal(new Rectangle(0, 0, 100, 100), tooTall.ArrangedBounds);
        Assert.Equal(new Rectangle(100, 0, 100, 40), fits.ArrangedBounds);
    }

    [Fact]
    public void Arrange_AnExplicitSizeWithAMargin_SitsAtTheMarginInsetCellStart()
    {
        var grid = new UniformGridLayout { Columns = 2 };
        var sized = new TestControl(60, 40)
        {
            Width = 60,
            Height = 40,
            Margin = new Margin(5, 6, 7, 8),
        };
        var tooWide = new TestControl(150, 0) { Width = 150, Margin = new Margin(10, 0, 10, 0) };

        grid.Arrange([sized, tooWide], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(new Rectangle(5, 6, 60, 40), sized.ArrangedBounds);
        // The second cell is 100..200; the margin leaves 110..190, and the explicit width is capped there.
        Assert.Equal(new Rectangle(110, 0, 80, 100), tooWide.ArrangedBounds);
    }
```

- [ ] **Step 2: Run them and watch them pass**

Run: `tools/test.sh --project win32ui UniformGridLayoutTests`

Expected: PASS.

- [ ] **Step 3: Show each red against a deliberate fault, reverting each time**

Fault 1: in `src/Darkraise.Win32UI/Layout/UniformGridLayout.cs`, in `AlignInCell`, change `int h = child.HasExplicitHeight ? Math.Min(desired.Height, cell.Height) : cell.Height;` to `int h = child.HasExplicitHeight ? desired.Height : cell.Height;`. Run `tools/test.sh --project win32ui UniformGridLayoutTests`. Expected: FAIL in `Arrange_AnExplicitHeightTallerThanTheCell_IsCappedAtTheCell` (height 150, not 100). Revert: `git checkout -- src/Darkraise.Win32UI/Layout/UniformGridLayout.cs`.

Fault 2: in `Arrange`, change `child.ArrangeOverride(child.HasExplicitWidth || child.HasExplicitHeight ? AlignInCell(child, cell) : cell);` to `child.ArrangeOverride(child.HasExplicitWidth || child.HasExplicitHeight ? AlignInCell(child, new Rectangle(cellX, cellY, cellW, cellH)) : cell);`. Run the same command. Expected: FAIL in `Arrange_AnExplicitSizeWithAMargin_SitsAtTheMarginInsetCellStart` (`sized` lands at 0, 0 instead of 5, 6). Revert: `git checkout -- src/Darkraise.Win32UI/Layout/UniformGridLayout.cs`.

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui UniformGridLayoutTests`

Expected: PASS, no failures. `git status --short` lists only the test file.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs
git add tests/Darkraise.Win32UI.Tests/UniformGridLayoutTests.cs
git commit -m "test(uniformgrid): cap height, inset by margin"
```

### Task 15: FilterChipGroup tab stop with every chip disabled, a later selection and a removed chip

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs` (three tests after `DisablingTheTabStopChip_MovesTheStopToTheFirstEnabledChip_AndEnablingItMovesItBack`, which ends at about line 80)
- Fault check only (reverted, not committed): `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs` (`UpdateTabStops`, `RemoveChip`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T06-1, CW-T06-2, CW-T06-3`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

The tab-stop tests start with the first chip selected and never disable every chip or remove one before toggling it. Three cases hold on master: with every chip disabled no chip is a stop; a selected chip that is not first is the stop, and disabling it moves the stop to the first enabled chip and back; a removed chip's enabled change no longer recomputes the group's stops (`RemoveChip` unsubscribes `EnabledChanged`). Each test is shown red against its own one-line fault. The third test clears the first chip's `Focusable` by hand first, because a recompute over the remaining chips gives the same answer they already have and would otherwise be invisible.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs`, directly after the test `DisablingTheTabStopChip_MovesTheStopToTheFirstEnabledChip_AndEnablingItMovesItBack` (before `ArrowsMoveSelectionAndFocusTogether`), add:

```csharp

    [Fact]
    public void WithEveryChipDisabled_NoChipIsATabStop()
    {
        var (_, a, b, c) = Choice();

        a.Enabled = false;
        b.Enabled = false;
        c.Enabled = false;

        Assert.False(a.Focusable);
        Assert.False(b.Focusable);
        Assert.False(c.Focusable);
    }

    [Fact]
    public void ASelectedChipThatIsNotFirst_IsTheTabStop_AndDisablingItMovesTheStopToTheFirstEnabledChip()
    {
        var (_, a, b, c) = Choice();
        b.ActivateForTest();
        Assert.True(b.IsSelected); // precondition: the selection moved off the first chip

        Assert.False(a.Focusable);
        Assert.True(b.Focusable);
        Assert.False(c.Focusable);

        b.Enabled = false;

        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
        Assert.True(b.IsSelected); // disabling moves the tab stop, not the selection

        b.Enabled = true;

        Assert.False(a.Focusable);
        Assert.True(b.Focusable);
    }

    [Fact]
    public void ARemovedChipsEnabledChange_NoLongerRecomputesTheTabStops()
    {
        var (group, a, b, _) = Choice();
        group.RemoveChip(b); // no window, so it leaves at once

        // Cleared by hand: a recompute would make the selected chip the stop again, which is what would show.
        a.Focusable = false;
        b.Enabled = false;

        Assert.False(a.Focusable);
    }
```

- [ ] **Step 2: Run them and watch them pass**

Run: `tools/test.sh --project win32ui FilterChipGroupTests`

Expected: PASS.

- [ ] **Step 3: Show each red against a deliberate fault, reverting each time**

All three faults are in `src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`; after each run, revert with `git checkout -- src/Darkraise.Win32UI/Controls/FilterChipGroup.cs`. The command each time is `tools/test.sh --project win32ui FilterChipGroupTests`.

Fault 1 (all disabled): in `UpdateTabStops`, change `_chips.FirstOrDefault(chip => chip.Enabled)` to `(_chips.FirstOrDefault(chip => chip.Enabled) ?? SelectedChip)`. Expected: FAIL in `WithEveryChipDisabled_NoChipIsATabStop` (`a.Focusable` is true).

Fault 2 (selected not first): in `UpdateTabStops`, change `var stop = SelectedChip is { Enabled: true } selected ? selected : _chips.FirstOrDefault(chip => chip.Enabled);` to `var stop = _chips.FirstOrDefault(chip => chip.Enabled);`. Expected: FAIL in `ASelectedChipThatIsNotFirst_IsTheTabStop_AndDisablingItMovesTheStopToTheFirstEnabledChip` on its first `Assert.False(a.Focusable)` (other tests may fail too; only this one must).

Fault 3 (unsubscribe): in `RemoveChip`, delete the line `chip.EnabledChanged -= UpdateTabStops;`. Expected: FAIL in `ARemovedChipsEnabledChange_NoLongerRecomputesTheTabStops` (`a.Focusable` is true again).

- [ ] **Step 4: Run them and watch them pass**

Run: `tools/test.sh --project win32ui FilterChipGroupTests`

Expected: PASS, no failures. `git status --short` lists only the test file.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs
git add tests/Darkraise.Win32UI.Tests/FilterChipGroupTests.cs
git commit -m "test(filterchipgroup): cover tab-stop edge cases"
```

### Task 16: Pin the overlay CloseNow teardown, order and Esc-stack precondition

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T08-2, CW-T09-1, CW-T10-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Three gaps in one test class, all behaviour that already holds on master, so each is shown red against a deliberate one-line fault and the fault is reverted. `MenuPopup`'s `CloseNow` calls `Teardown()` explicitly because `OnDisposing` skips it without a live window; the observable effect HWND-free is that a pending submenu dwell (armed by hovering a submenu parent) is cancelled. The Popover Esc-stack test passes vacuously if the popover never reached the stack, so it gains a non-destructive precondition through `Popover.EscapeHandler` (a handler that returns `true` keeps the popover open, so one Esc proves the popover is the stack's top without closing it). The window must close its overlays before it disposes its content, because a Popover's close (`LogicalClose`) drops focus and detaches content that lives in that tree.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`, directly after the `RecordingOverlay` class (it ends `public void CloseNow() => log.Add(name);` and `}`), add:

```csharp

    /// <summary>Records whether the window's content was still alive when the window closed this overlay.</summary>
    private sealed class ContentProbeOverlay(Control content, List<string> log) : IDismissibleOverlay
    {
        public Control? DismissForEscape() => null;

        public void CloseNow() => log.Add(content.IsDisposed ? "content disposed" : "content alive");
    }
```

Directly after `MenuPopup_CloseNow_LeavesTheRouterBeingDisposedAlone`, add:

```csharp

    [Fact]
    public void MenuPopup_CloseNow_TearsDownBeforeDisposing_SoAPendingSubmenuDwellIsCancelled()
    {
        var parent = new MenuItem { Text = "More" };
        parent.Children.Add(Leaf("child"));
        var root = new MenuPopup([parent], onDismiss: null);
        root.HoverForTest(0);
        Assert.True(root.IsSubmenuDwellPendingForTest); // precondition: hovering a submenu parent armed the dwell

        ((IDismissibleOverlay)root).CloseNow();

        Assert.True(root.IsDisposed);
        Assert.False(root.IsSubmenuDwellPendingForTest); // Teardown ran: OnDisposing skips it without a live window
    }
```

Replace the whole `Popover_CloseNow_TakesItselfOffItsWindowsEscStack` test with:

```csharp
    [Fact]
    public void Popover_CloseNow_TakesItselfOffItsWindowsEscStack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        int escapesSeen = 0;
        popover.EscapeHandler = () =>
        {
            escapesSeen++;
            return true; // keeps the popover open: this Esc only proves the popover is the stack's top
        };
        popover.MarkOpenForTest();
        Assert.True(router.HandleKeyDown(VkEscape)); // precondition: the open popover is on the window's Esc stack
        Assert.Equal(1, escapesSeen);
        Assert.True(popover.IsOpen);

        ((IDismissibleOverlay)popover).CloseNow();

        Assert.False(popover.IsOpen);
        Assert.False(router.HandleKeyDown(VkEscape)); // nothing left on the stack for Esc to close
        Assert.Equal(1, escapesSeen);
    }
```

Directly after `WindowDestroy_ClosesEveryOpenOverlayAtOnce_NewestFirst_AndEmptiesTheEscStack` (the last test of `OverlayCloseNowTests`, before the class's closing brace), add:

```csharp

    [Fact]
    public void WindowDestroy_ClosesTheOverlaysBeforeItDisposesItsContent()
    {
        var window = NewWindow();
        var router = Wire(window);
        var content = new Button();
        window.Add(content);
        var log = new List<string>();
        router.PushOverlay(new ContentProbeOverlay(content, log));

        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(["content alive"], log);
        Assert.True(content.IsDisposed);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui OverlayCloseNow`
Expected: PASS (all three behaviours hold on master; the filter covers `OverlayCloseNowTests` and `OverlayCloseNowFaultTests`).

Fault checks, each reverted before the next:
1. `src/Darkraise.Win32UI/Controls/MenuPopup.cs`, inside `void IDismissibleOverlay.CloseNow()`: delete the line `        Teardown();` directly above `        Dispose();`. Run the same command. Expected FAIL: `MenuPopup_CloseNow_TearsDownBeforeDisposing_SoAPendingSubmenuDwellIsCancelled` at `Assert.False(root.IsSubmenuDwellPendingForTest)` (Dispose's `OnDisposing` skips `Teardown` when `Handle` is zero, `_d2dManager` is null and `_leaving` is false, so `CancelSubmenuDwell` never runs). Revert.
2. `src/Darkraise.Win32UI/Controls/Popover.cs`, inside `LogicalOpen()` (line 800): delete `        PushOverlayRegistration();`. Run the same command. Expected FAIL: `Popover_CloseNow_TakesItselfOffItsWindowsEscStack` at the precondition `Assert.True(router.HandleKeyDown(VkEscape))` (the stack is empty, so Esc reaches no overlay); before this task the test passed under this fault. Revert.
3. `src/Darkraise.Win32UI/Controls/Window.cs`, inside the `if (msg == NativeConstants.WM_DESTROY)` block of `HandleMessage`: move the line `            _inputRouter?.CloseOverlaysNow();` (with its two comment lines) to just below `            DisposeContentTree();`. Run the same command. Expected FAIL: `WindowDestroy_ClosesTheOverlaysBeforeItDisposesItsContent` with expected `["content alive"]`, actual `["content disposed"]`. Revert.

Confirm with `git diff --stat src` that no source file is left changed.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs`

- [ ] **Step 4: Run the class again**

Run: `tools/test.sh --project win32ui OverlayCloseNow`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/OverlayCloseNowTests.cs
git commit -m "test(overlay): pin CloseNow teardown and order"
```

### Task 17: A right click still works after a right release that landed outside

**Files:**
- Test: `tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T12-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

The Adjustments and ToolRail outside-release tests only assert that nothing opened, which would also pass if the outside release left the control unable to raise a right click at all (for instance a `ReleaseLandedOutside` flag that is never reset). Each gains a positive control: a normal right click on the same tile or slot afterwards opens what it should. `PresetThumbnailTileTests.ARightReleaseOutsideTheTile_RaisesNoRightClicked` already carries one and is the model.

- [ ] **Step 1: Extend the two tests**

In `tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs`, replace the body of `ARightReleaseOutsideATile_ShowsNoPresets` so the whole test reads:

```csharp
    [Fact]
    public async Task ARightReleaseOutsideATile_ShowsNoPresets()
    {
        var (host, attachment, _) = AttachWithPresets();
        using var handle = attachment;

        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightReleaseOutsideForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.False(AdjustmentsPanelView.PresetRowVisibleForTest(host));

        // Positive control: the outside release left the tile able to raise a right click.
        AdjustmentsPanelView.TileForTest(host, AdjustmentKind.Exposure).RightClickForTest();
        await AdjustmentsPanelView.PresetLoadForTest(attachment);

        Assert.True(AdjustmentsPanelView.PresetRowVisibleForTest(host));
    }
```

In `tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs`, replace `ARightReleaseOutsideASlot_OpensNoFlyout` with:

```csharp
    [Fact]
    public void ARightReleaseOutsideASlot_OpensNoFlyout()
    {
        var (_, rail, opened) = RailWithFlyouts();

        ToolRailView.RightReleaseSlotOutsideForTest(rail, "M");

        Assert.Empty(opened);

        // Positive control: the outside release left the slot able to open its flyout.
        ToolRailView.RightClickSlotForTest(rail, "M");

        Assert.Same(rail.Slots["M"], Assert.Single(opened).Target);
    }
```

- [ ] **Step 2: Run the tests, then the fault check**

Run: `tools/test.sh --project editor ARightReleaseOutside`
Expected: PASS (three tests: the two above and `PresetThumbnailTileTests.ARightReleaseOutsideTheTile_RaisesNoRightClicked`).

Fault check: `src/Darkraise.Win32UI/Controls/Control.cs`, inside `DispatchMouseUp`'s `finally` block (line 1400): delete `            ReleaseLandedOutside = false;`. Run the same command. Expected FAIL in all three tests at their positive control: the flag stays `true` after the outside release, so the following direct `OnMouseUp` (`RightClickForTest`) reads it and raises nothing (`Assert.True(...PresetRowVisibleForTest(host))` fails; `Assert.Single(opened)` finds an empty list; the tile's right-click count stays 0). Revert, and confirm with `git diff --stat src` that no source file is left changed.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs`

- [ ] **Step 4: Run them again**

Run: `tools/test.sh --project editor ARightReleaseOutside`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Editor.Tests/Panels/AdjustmentsPanelViewTests.cs tests/Darkraise.Imaging.Editor.Tests/ToolRailViewTests.cs
git commit -m "test(editor): right click after an outside release"
```

### Task 18: Pin the LocalContentBox clamp

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T13-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`Control.LocalContentBox()` clamps its width and height to zero when border plus Padding exceed the control's size, so a squeezed control's hit sites never see a negative extent; nothing exercises the clamp.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`, directly after `TheLocalContentBox_IsTheContentBoxTheRendererPaints`, add:

```csharp

    [Fact]
    public void TheLocalContentBox_OfAControlSmallerThanItsInsets_IsEmpty_NotNegative()
    {
        var probe = new Probe(new BoxStyle { BorderWidth = 1f })
        {
            Padding = new Padding(20),
            Width = 30,
            Height = 10,
        };

        Assert.Equal(new Rectangle(21, 21, 0, 0), probe.LocalContentBox());
    }
```

- [ ] **Step 2: Run the test, then the fault check**

Run: `tools/test.sh --project win32ui BoxInsetsTests`
Expected: PASS (the clamp holds on master).

Fault check: `src/Darkraise.Win32UI/Controls/Control.cs`, inside `LocalContentBox()` (line 958): replace `Math.Max(0, Width - left - right - Padding.Horizontal),` with `Width - left - right - Padding.Horizontal,`. Run the same command. Expected FAIL: `TheLocalContentBox_OfAControlSmallerThanItsInsets_IsEmpty_NotNegative`, expected width 0, actual -12 (30 - 1 - 1 - 40). Revert, and confirm with `git diff --stat src` that no source file is left changed.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs`

- [ ] **Step 4: Run the class again**

Run: `tools/test.sh --project win32ui BoxInsetsTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/Layout/BoxInsetsTests.cs
git commit -m "test(layout): pin the LocalContentBox clamp"
```

### Task 19: Correct the AvatarGroup measure doc

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/AvatarGroup.cs:199-204` (the `MeasureOverride` doc comment)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T14-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Tidy, no behaviour change. Closeout plan 2 made `AvatarGroup.MeasureOverride` grow the footprint by `InflateByBoxInsets` and let an explicit `Width` or `Height` win, but its doc comment still describes the bare disc footprint.

- [ ] **Step 1: Replace the doc comment**

In `src/Darkraise.Win32UI/Controls/AvatarGroup.cs`, replace the summary directly above `public override Size MeasureOverride(Size available)` (lines 199-204):

```csharp
    /// <summary>
    /// The stacked footprint: <c>(slots - 1) * <see cref="Step"/> + <see cref="DiscSize"/></c> wide by
    /// <see cref="DiscSize"/> tall. The 2px ring is deliberately NOT reserved here — it is painted at negative
    /// offsets and bleeds outside the measured box (the Badge overlay precedent), so a group's box aligns with
    /// a lone <see cref="Avatar"/> of the same size instead of sitting 2px off.
    /// </summary>
```

with:

```csharp
    /// <summary>
    /// The stacked footprint, <c>(slots - 1) * <see cref="Step"/> + <see cref="DiscSize"/></c> wide by
    /// <see cref="DiscSize"/> tall, grown on each axis by the resting border and <see cref="Control.Padding"/>; an
    /// explicit <c>Width</c> or <c>Height</c> wins over it. The 2px ring is deliberately NOT reserved here — it is
    /// painted at negative offsets and bleeds outside the measured box (the Badge overlay precedent), so a group's box
    /// aligns with a lone <see cref="Avatar"/> of the same size instead of sitting 2px off.
    /// </summary>
```

- [ ] **Step 2: Build, test and check warnings**

Run: `tools/test.sh --project win32ui AvatarGroup`
Expected: PASS, no failures (no code changed). Then `tools/warnings.sh win32ui Controls/AvatarGroup.cs` reports no warning (the new cref `Control.Padding` resolves to the public property).

- [ ] **Step 3: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/AvatarGroup.cs
git add src/Darkraise.Win32UI/Controls/AvatarGroup.cs
git commit -m "docs(avatargroup): describe the inset measure"
```

### Task 20: Pin AvatarGroup's content-box hit edges

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs` (after `Padding_MeasureGrowsByTheInsets`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T14-3`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Test gap whose behaviour already holds: `AvatarGroup.AvatarAt` rejects a point left of or above the content box through its `localX >= b.X` and `localY >= b.Y` checks, and nothing presses there today. The test is shown red against two deliberate one-line faults, each reverted before the commit.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs`, add directly after `Padding_MeasureGrowsByTheInsets` (before the `// ── Sizes: every disc shares the group's size from the Avatar ramp` comment):

```csharp
    [Fact]
    public void Padding_APointJustOutsideTheContentBoxMissesTheFirstDisc_AndJustInsideHitsIt()
    {
        var g = Group(10, Avatar.AvatarSize.Md, "AB", "CD", "EF");
        g.Padding = new Padding(6, 4, 3, 5);
        g.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(2f);
        g.Width = 200;
        g.Height = 60;
        // The content box starts at (8, 6): border 2 plus Padding.Left 6, border 2 plus Padding.Top 4.
        int midY = 6 + g.DiscSize / 2;

        Assert.Null(g.AvatarAt(7, midY)); // the left padding
        Assert.Same(g.Slots[0], g.AvatarAt(8, midY));
        Assert.Null(g.AvatarAt(10, 5)); // the top padding
        Assert.Same(g.Slots[0], g.AvatarAt(10, 6));
    }
```

- [ ] **Step 2: Run it and watch it pass**

Run: `tools/test.sh --project win32ui AvatarGroupTests`
Expected: PASS (the behaviour holds on master).

- [ ] **Step 3: Show it red against each edge fault, then revert**

Fault 1: in `src/Darkraise.Win32UI/Controls/AvatarGroup.cs`, `AvatarAt`, change `if (localX >= b.X && localX < b.X + b.Width && localY >= b.Y && localY < b.Y + b.Height)` to `if (localX < b.X + b.Width && localY >= b.Y && localY < b.Y + b.Height)`.
Run: `tools/test.sh --project win32ui AvatarGroupTests`
Expected: FAIL in `Padding_APointJustOutsideTheContentBoxMissesTheFirstDisc_AndJustInsideHitsIt` on the first `Assert.Null` (x 7 gives localX -1, which the fault no longer rejects, so slot 0 is returned). Revert with `git checkout -- src/Darkraise.Win32UI/Controls/AvatarGroup.cs`.

Fault 2: the same line changed to `if (localX >= b.X && localX < b.X + b.Width && localY < b.Y + b.Height)`.
Run: `tools/test.sh --project win32ui AvatarGroupTests`
Expected: FAIL on the third assertion, `Assert.Null(g.AvatarAt(10, 5))` (localY -1). Revert with `git checkout -- src/Darkraise.Win32UI/Controls/AvatarGroup.cs`, then run the filter once more: PASS.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs
git add tests/Darkraise.Win32UI.Tests/AvatarGroupTests.cs
git commit -m "test(avatargroup): pin the content-box hit edges"
```

### Task 21: Pagination hovers only on its painted cell row

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Pagination.cs:396-416` (`OnMouseMove`)
- Test: `tests/Darkraise.Win32UI.Tests/PaginationTests.cs` (after `Padding_MeasureGrowsByTheInsets`, the end of the class)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T15-1, CW-T15-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`Pagination.OnPaintContent` paints the cells as one row of `CellSize`-tall squares centred in the content box (`y = contentArea.Y + (contentArea.Height - size) / 2f`), but `OnMouseMove` ignores `y`, so a pointer in the top or bottom Padding (or above or below the cells in a taller control) hovers a cell it is not over and a click there changes the page (CW-T15-2, a defect). The cells are several discrete targets, unlike a ToggleSwitch's single row target, so the hover reads the painted row. CW-T15-1 pins the existing `localX >= 0` guard for the left padding against a deliberate fault.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/PaginationTests.cs`, add directly after `Padding_MeasureGrowsByTheInsets` (the last test in the class):

```csharp
    [Fact]
    public void Padding_APointerAboveOrBelowThePaintedRow_HoversNothing()
    {
        var p = Padded();
        p.ArrangeOverride(new Rectangle(0, 0, 600, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(p, ctx, 600, 60);
        var three = Assert.Single(ctx.Texts, t => t.Text == "3");
        int cx = (int)(three.X + three.W / 2f);

        p.OnMouseMove(cx, (int)three.Y - 2); // above the painted cell
        p.OnClick();
        Assert.Equal(1, p.CurrentPage);

        p.OnMouseMove(cx, (int)(three.Y + three.H) + 1); // below it
        p.OnClick();
        Assert.Equal(1, p.CurrentPage);
    }

    [Fact]
    public void Padding_APointerInTheLeftPadding_HoversNothing()
    {
        var p = Padded();
        p.CurrentPage = 3;
        p.ArrangeOverride(new Rectangle(0, 0, 600, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(p, ctx, 600, 60);
        var three = Assert.Single(ctx.Texts, t => t.Text == "3");

        // 12 px left of the content box (border 2 + Padding.Left 40), on the cell row.
        p.OnMouseMove(30, (int)(three.Y + three.H / 2f));
        p.OnClick();

        Assert.Equal(3, p.CurrentPage);
    }
```

- [ ] **Step 2: Run the tests and watch one fail**

Run: `tools/test.sh --project win32ui PaginationTests`
Expected: FAIL in `Padding_APointerAboveOrBelowThePaintedRow_HoversNothing` with expected 1, actual 3 at the first `Assert.Equal` (the hover maps x alone to page 3's cell, so the click selects it). `Padding_APointerInTheLeftPadding_HoversNothing` passes (the `localX >= 0` guard holds). Every other test passes.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/Pagination.cs`, replace the whole `OnMouseMove` method (lines 396-416) with:

```csharp
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_cells.Count == 0)
            return;

        int size = CellSize;
        int gap = CellGap;
        int stride = size + gap;
        var box = LocalContentBox();
        // The cells paint as one row of size-tall squares centred in the content box (OnPaintContent), so a
        // pointer above or below that row, in the vertical Padding or a taller control, is over no cell.
        float rowTop = box.Y + (box.Height - size) / 2f;
        bool onRow = y >= rowTop && y < rowTop + size;
        // Integer division truncates toward zero, so a point in the left padding must be rejected before
        // dividing or it would map to cell 0.
        int localX = x - box.X;
        int index = onRow && stride > 0 && localX >= 0 ? localX / stride : -1;
        int newHover = index >= 0 && index < _cells.Count ? index : -1;

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            Invalidate();
        }
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui Pagination`
Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/Pagination.cs` reports no warning.

- [ ] **Step 5: Show the left-padding test red against a fault, then revert**

Step 3 is not committed yet, so apply and undo the fault as a one-line edit rather than `git checkout`.

Fault: in `OnMouseMove`, change `int index = onRow && stride > 0 && localX >= 0 ? localX / stride : -1;` to `int index = onRow && stride > 0 ? localX / stride : -1;`.
Run: `tools/test.sh --project win32ui PaginationTests`
Expected: FAIL in `Padding_APointerInTheLeftPadding_HoversNothing` with expected 3, actual 2 (localX -12 truncates to cell 0, the Prev cell, which steps back a page). Undo the edit and run the filter: PASS.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Pagination.cs tests/Darkraise.Win32UI.Tests/PaginationTests.cs
git add src/Darkraise.Win32UI/Controls/Pagination.cs tests/Darkraise.Win32UI.Tests/PaginationTests.cs
git commit -m "fix(pagination): hover only on the cell row"
```

### Task 22: ToggleSwitch explicit size beats Padding

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs` (after `Padding_MeasureGrowsByTheInsets`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T16-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Test gap whose behaviour holds: `ToggleSwitch.MeasureOverride` returns `AuthoredWidth`/`AuthoredHeight` when set, so the explicit size wins over the inset-grown box (CLAUDE.md: explicit Width/Height beats a stretching parent), but no test combines it with Padding. Shown red against a deliberate fault.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs`, add directly after `Padding_MeasureGrowsByTheInsets` (before the `// ── Focus ring: must hug the ramped track` comment):

```csharp
    [Fact]
    public void Padding_AnExplicitWidthAndHeightWinOverTheInsets()
    {
        var toggle = new ToggleSwitch
        {
            Label = "Notifications",
            Width = 120,
            Height = 40,
            Padding = new Padding(30, 6, 4, 6),
            BorderThickness = new BorderThickness(2f),
        };

        var measured = toggle.MeasureOverride(new Size(400, 400));

        Assert.Equal((120, 40), (measured.Width, measured.Height));
    }
```

- [ ] **Step 2: Run it and watch it pass**

Run: `tools/test.sh --project win32ui ToggleSwitchTests`
Expected: PASS.

- [ ] **Step 3: Show it red against a fault, then revert**

Fault: in `src/Darkraise.Win32UI/Controls/ToggleSwitch.cs`, `MeasureOverride`, change `return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);` to `return new Size(box.Width, box.Height);`.
Run: `tools/test.sh --project win32ui ToggleSwitchTests`
Expected: FAIL in `Padding_AnExplicitWidthAndHeightWinOverTheInsets` (actual is the track plus label plus 38 by 32 plus 16). Revert with `git checkout -- src/Darkraise.Win32UI/Controls/ToggleSwitch.cs`; run the filter again: PASS.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs
git add tests/Darkraise.Win32UI.Tests/ToggleSwitchTests.cs
git commit -m "test(toggleswitch): explicit size beats Padding"
```

### Task 23: SegmentedControl ignores a pointer in its Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/SegmentedControl.cs:486-510` (`OnMouseMove`)
- Test: `tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs` (after `Padding_MeasureGrowsByTheInsets`, the end of the class)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T17-1, CW-T17-3`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`SegmentedControl.OnMouseMove` clamps any point, including one in the Padding or border, to the first or last segment, so a click in the left padding selects the first segment and a click in the top padding selects the segment below it (CW-T17-1). Closeout plan 2's brief mandated the clamp, but on the merits a press in the Padding should select nothing, as Pagination, AvatarGroup and ToggleSwitch's column already reject theirs: a click changes the selected value, so a misclick beside the control must not. The clamp stays only for the integer-division remainder inside the content box (a 301 px box of three 100 px segments leaves its last pixel to segment 2). CW-T17-3: zero-Padding hover is already exercised by `HoveringASegment_ShowsThatSegmentsTooltip` and the remainder test below; the Padding-plus-border case is new here.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs`, add directly after `Padding_MeasureGrowsByTheInsets` (the last test in the class):

```csharp
    [Theory]
    [InlineData(Orientation.Horizontal, 30, 22)] // the left padding, on the segment row
    [InlineData(Orientation.Horizontal, 150, 1)] // the top padding, above segment B
    [InlineData(Orientation.Vertical, 60, 30)] // the top padding, above segment A
    public void Padding_APressInThePadding_SelectsNothing(Orientation orientation, int x, int y)
    {
        bool vertical = orientation == Orientation.Vertical;
        var seg = ThreeItems(orientation, vertical ? new Padding(4, 60, 4, 0) : new Padding(60, 4, 0, 4));
        Render(seg, vertical ? 120 : 300, vertical ? 300 : 44);
        seg.SelectedIndex = 2;

        seg.OnMouseMove(x, y);
        seg.OnClick();

        Assert.Equal(2, seg.SelectedIndex);
    }

    [Fact]
    public void ThePixelsLeftOverByTheSegmentDivision_BelongToTheLastSegment()
    {
        var seg = ThreeItems(Orientation.Horizontal, new Padding(0));
        Render(seg, 301, 36); // three 100 px segments and one pixel left over at the right edge
        seg.SelectedIndex = 0;

        seg.OnMouseMove(300, 18);
        seg.OnClick();

        Assert.Equal(2, seg.SelectedIndex);
    }

    [Fact]
    public void PaddingAndABorder_APressAtThePaintedFirstSegmentsRightEnd_SelectsIt()
    {
        var seg = ThreeItems(Orientation.Horizontal, new Padding(60, 4, 0, 4));
        seg.BorderThickness = new BorderThickness(20f);
        var ctx = Render(seg, 300, 68); // content box (80, 24, 200, 20): 66 px segments
        seg.SelectedIndex = 2;

        var a = Assert.Single(ctx.Texts, t => t.Text == "A");
        Assert.Equal(80f, a.X);
        seg.OnMouseMove((int)(a.X + a.W) - 2, (int)(a.Y + a.H / 2f));
        seg.OnClick();

        Assert.Equal(0, seg.SelectedIndex);
    }
```

- [ ] **Step 2: Run the tests and watch the theory fail**

Run: `tools/test.sh --project win32ui SegmentedControlTests`
Expected: FAIL in the three rows of `Padding_APressInThePadding_SelectsNothing`: (30, 22) and the vertical (60, 30) give expected 2, actual 0 (C# truncates -30 / 80 to 0, then the clamp keeps 0); (150, 1) gives actual 1 (the hover reads x alone). `ThePixelsLeftOverByTheSegmentDivision_BelongToTheLastSegment` and `PaddingAndABorder_APressAtThePaintedFirstSegmentsRightEnd_SelectsIt` pass. Every other test passes.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/SegmentedControl.cs`, replace the whole `OnMouseMove` method (lines 486-510) with:

```csharp
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_items.Count == 0)
            return;

        var box = LocalContentBox();
        int localX = x - box.X;
        int localY = y - box.Y;
        int newHover = -1;
        // The segments paint inside the content box only, so a point in the Padding or border is over none of them.
        // Inside the box, Math.Min hands the integer-division remainder at the far edge to the last segment.
        if (localX >= 0 && localX < box.Width && localY >= 0 && localY < box.Height)
        {
            if (Orientation == Orientation.Vertical)
            {
                int segH = box.Height / _items.Count;
                newHover = segH > 0 ? Math.Min(localY / segH, _items.Count - 1) : -1;
            }
            else
            {
                int segW = box.Width / _items.Count;
                newHover = segW > 0 ? Math.Min(localX / segW, _items.Count - 1) : -1;
            }
        }

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            SyncTooltip();
            Invalidate();
        }
    }
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui SegmentedControl`
Expected: PASS, no failures (the tooltip tests at (50, 18) and (150, 18) lie inside their 200 by 36 content box). Then `tools/warnings.sh win32ui Controls/SegmentedControl.cs` reports no warning.

- [ ] **Step 5: Show the two kept guards red against faults, then undo each by hand**

Step 3 is not committed yet, so apply and undo each fault as a one-line edit rather than `git checkout`.

Fault 1: change `newHover = segW > 0 ? Math.Min(localX / segW, _items.Count - 1) : -1;` to `newHover = segW > 0 ? localX / segW : -1;`.
Run: `tools/test.sh --project win32ui SegmentedControlTests`
Expected: FAIL in `ThePixelsLeftOverByTheSegmentDivision_BelongToTheLastSegment` with expected 2, actual 0 (x 300 maps to index 3, which `OnClick` ignores). Undo the edit.

Fault 2: change `var box = LocalContentBox();` to `var box = new Layout.Rectangle(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical);`.
Run: `tools/test.sh --project win32ui SegmentedControlTests`
Expected: FAIL in `PaddingAndABorder_APressAtThePaintedFirstSegmentsRightEnd_SelectsIt` with expected 0, actual 1 (without the 20 px border the box is 240 wide, so x 144 maps to (144 - 60) / 80 = 1). Undo the edit and run the filter: PASS.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/SegmentedControl.cs tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs
git add src/Darkraise.Win32UI/Controls/SegmentedControl.cs tests/Darkraise.Win32UI.Tests/SegmentedControlTests.cs
git commit -m "fix(segmented): ignore presses in the Padding"
```

### Task 24: SegmentedControl skips the item measure under an explicit Width

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/SegmentedControl.cs:565-580` (`MeasureOverride`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T17-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

No behaviour change: `MeasureOverride` runs `MaxItemWidth` (one DirectWrite text measure per item) even when `HasExplicitWidth`, where the result is replaced by `AuthoredWidth`; the height on either orientation never reads it. Skipping the measure changes no returned size, so the existing measure tests stay green and no new test is possible.

- [ ] **Step 1: Implement**

In `src/Darkraise.Win32UI/Controls/SegmentedControl.cs`, `MeasureOverride`, replace:

```csharp
        var content =
            Orientation == Orientation.Vertical
                ? new Size(MaxItemWidth(fontSize), segSize * _items.Count)
                : new Size(MaxItemWidth(fontSize) * _items.Count, segSize);
```

with:

```csharp
        // An explicit Width replaces the content width on both orientations, and no height reads it.
        int itemW = HasExplicitWidth ? 0 : MaxItemWidth(fontSize);
        var content =
            Orientation == Orientation.Vertical
                ? new Size(itemW, segSize * _items.Count)
                : new Size(itemW * _items.Count, segSize);
```

- [ ] **Step 2: Run the tests**

Run: `tools/test.sh --project win32ui SegmentedControl`
Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/SegmentedControl.cs` reports no warning.

- [ ] **Step 3: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/SegmentedControl.cs
git add src/Darkraise.Win32UI/Controls/SegmentedControl.cs
git commit -m "perf(segmented): skip item measure under Width"
```

### Task 25: Pin the padded Slider's vertical measure paths

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/SliderTests.cs` (after `Padding_BoundedMeasureStillTakesTheOffer_AndTheMinimumGrows`, the end of the class)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T19-1, CW-T19-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Test gaps whose behaviour holds. CW-T19-1: the vertical branch of `Slider.MeasureOverride` grows its bounded minimum by the insets (`Math.Max(available.Height, MinLengthVertical + insets.Height)`), mirrored by no test. CW-T19-2: the vertical ruler reserve is computed on the content length, `VerticalRulerReserve(h - insets.Height)`, and nothing pins that argument. The tooltip reserves and the horizontal ruler reserve read no length, so Padding only adds the insets to them, which `Padding_UnboundedMeasureGrowsByTheInsets` already pins; the vertical ruler is the one reserve Padding can disturb. The ruler test uses Step 2.5 over 0 to 10: on a 30 px content length (a 14 px track) the milestone stride is 5 and no interior label renders, while on 94 px (a 78 px track) the stride is 1 and 2.5, 5 and 7.5 render; 2.5 and 7.5 are wider than 10 (tabular digits plus a period), so the reserve differs. Each is shown red against a deliberate fault.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/SliderTests.cs`, add directly after `Padding_BoundedMeasureStillTakesTheOffer_AndTheMinimumGrows` (the last test in the class):

```csharp
    [Fact]
    public void Padding_VerticalBoundedMeasureStillTakesTheOffer_AndTheMinimumGrows()
    {
        var slider = new Slider
        {
            Orientation = Orientation.Vertical,
            Padding = new Padding(4, 40, 4, 20),
            BorderThickness = new BorderThickness(2f),
        };

        Assert.Equal(300, slider.MeasureOverride(new Size(40, 300)).Height);
        Assert.Equal(96 + 64, slider.MeasureOverride(new Size(40, 50)).Height);
    }

    [Fact]
    public void Padding_TheVerticalRulerReserveReadsTheContentLength()
    {
        // Both sliders have a 30 px content length, so the same labels render and the same ruler is reserved.
        var plain = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 10,
            Step = 2.5,
            ShowTickLabels = true,
            Height = 30,
        }.MeasureOverride(new Size(400, 400));
        var padded = new Slider
        {
            Orientation = Orientation.Vertical,
            Min = 0,
            Max = 10,
            Step = 2.5,
            ShowTickLabels = true,
            Height = 94,
            Padding = new Padding(4, 40, 4, 20),
            BorderThickness = new BorderThickness(2f),
        }.MeasureOverride(new Size(400, 400));

        Assert.Equal(plain.Width + 12, padded.Width); // 4 + 4 + 2 * 2
    }
```

- [ ] **Step 2: Run them and watch them pass**

Run: `tools/test.sh --project win32ui SliderTests`
Expected: PASS.

- [ ] **Step 3: Show each red against its fault, then revert**

Fault 1: in `src/Darkraise.Win32UI/Controls/Slider.cs`, `MeasureOverride`, vertical branch, change `: available.Height < int.MaxValue / 2 ? Math.Max(available.Height, MinLengthVertical + insets.Height)` to `: available.Height < int.MaxValue / 2 ? Math.Max(available.Height, MinLengthVertical)`.
Run: `tools/test.sh --project win32ui SliderTests`
Expected: FAIL in `Padding_VerticalBoundedMeasureStillTakesTheOffer_AndTheMinimumGrows` with expected 160, actual 96. Revert with `git checkout -- src/Darkraise.Win32UI/Controls/Slider.cs`.

Fault 2: change `w += VerticalRulerReserve(h - insets.Height);` to `w += VerticalRulerReserve(h);`.
Run: `tools/test.sh --project win32ui SliderTests`
Expected: FAIL in `Padding_TheVerticalRulerReserveReadsTheContentLength` (the padded reserve is computed on 94 px, where the wider interior labels render, so `padded.Width` exceeds `plain.Width + 12`). If this run stays green, stop and report: the label widths on this machine do not separate the two label sets, and the test needs a different Step. Revert with `git checkout -- src/Darkraise.Win32UI/Controls/Slider.cs`; run the filter again: PASS.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/SliderTests.cs
git add tests/Darkraise.Win32UI.Tests/SliderTests.cs
git commit -m "test(slider): pin padded vertical measure paths"
```

### Task 26: Pin Breadcrumb's padded overflow anchor and empty measure

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs` (after `WithPaddingTheMeasureGrowsByTheInsets`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T20-1, CW-T20-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Test gaps whose behaviour holds. CW-T20-1: `Breadcrumb.Activate` anchors the overflow menu at `LocalContentBox().X + slot.X` (`Breadcrumb.cs:309`), so it opens under the painted ellipsis, and no test pins the content-box offset. CW-T20-2: `MeasureOverride` guards the separator sum with `if (_items.Count > 0)`, so an empty trail measures to its insets alone, and no test measures an empty trail. Breadcrumb is not a box-model control, so its content box is Padding only. Each is shown red against a deliberate fault.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`, add directly after `WithPaddingTheMeasureGrowsByTheInsets`:

```csharp
    [Fact]
    public void WithPaddingTheOverflowMenuAnchorsUnderThePaintedEllipsis()
    {
        var crumb = Trail(5);
        crumb.Padding = new Padding(120, 3, 5, 4);
        crumb.ArrangeOverride(new Rectangle(0, 0, 126, 32)); // a 1 px content box: root, ellipsis, current item
        var slots = crumb.SlotsForTest(1);
        int ellipsis = slots.ToList().FindIndex(s => s.ItemIndex == -1);

        crumb.ActivateSlotForTest(ellipsis);

        var anchor = crumb.OverflowMenuForTest!.AnchorRect!.Value;
        Assert.Equal(120 + (int)slots[ellipsis].X, anchor.X);
    }

    [Fact]
    public void WithPaddingAnEmptyTrailMeasuresToTheInsetsAlone()
    {
        var plain = new Breadcrumb().MeasureOverride(new Size(4000, 200));
        var padded = new Breadcrumb { Padding = new Padding(120, 3, 5, 4) }.MeasureOverride(new Size(4000, 200));

        Assert.Equal(0, plain.Width);
        Assert.Equal((125, plain.Height + 7), (padded.Width, padded.Height));
    }
```

- [ ] **Step 2: Run them and watch them pass**

Run: `tools/test.sh --project win32ui BreadcrumbTests`
Expected: PASS.

- [ ] **Step 3: Show each red against its fault, then revert**

Fault 1: in `src/Darkraise.Win32UI/Controls/Breadcrumb.cs`, `Activate`, change `AnchorRect = new Rectangle(LocalContentBox().X + (int)slot.X, 0, (int)MathF.Ceiling(slot.Width), Height),` to `AnchorRect = new Rectangle((int)slot.X, 0, (int)MathF.Ceiling(slot.Width), Height),`.
Run: `tools/test.sh --project win32ui BreadcrumbTests`
Expected: FAIL in `WithPaddingTheOverflowMenuAnchorsUnderThePaintedEllipsis` (actual is 120 less than expected). Revert with `git checkout -- src/Darkraise.Win32UI/Controls/Breadcrumb.cs`.

Fault 2: in `MeasureOverride`, remove the `if (_items.Count > 0)` line and its braces, keeping the two statements inside it.
Run: `tools/test.sh --project win32ui BreadcrumbTests`
Expected: FAIL in `WithPaddingAnEmptyTrailMeasuresToTheInsetsAlone` at `Assert.Equal(0, plain.Width)` (the sum starts at minus one separator width). Revert with `git checkout -- src/Darkraise.Win32UI/Controls/Breadcrumb.cs`; run the filter again: PASS.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
git add tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs
git commit -m "test(breadcrumb): pin overflow anchor, empty size"
```

### Task 27: A borderless padded CodeDisplay still adds its Padding

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs` (after `TheMeasureAddsThePaddingAndTheBorderAroundTheContent`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T21-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

The existing measure test checks Padding on a bordered editor and the border on an unpadded one, so a measure that inflated by the box insets only while `ShowBorder` is true (dropping Padding on a full-bleed editor) would pass it. This adds the borderless-and-padded case and the bordered-and-padded case against the bare editor. Behaviour already holds on master; the test is shown red against a deliberate fault.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs`, add this test directly after `TheMeasureAddsThePaddingAndTheBorderAroundTheContent`:

```csharp
    [Fact]
    public void PaddingIsAddedWithOrWithoutTheBorder_AndTheBorderOnlyOnce()
    {
        var unbounded = new Size(int.MaxValue, int.MaxValue);
        var padding = new Padding(10, 6, 14, 8);
        var bare = new CodeDisplay { Code = Doc, ShowBorder = false }.MeasureOverride(unbounded);
        var borderlessPadded = new CodeDisplay
        {
            Code = Doc,
            ShowBorder = false,
            Padding = padding,
        }.MeasureOverride(unbounded);
        var borderedPadded = new CodeDisplay { Code = Doc, Padding = padding }.MeasureOverride(unbounded);

        Assert.Equal((24, 14), (borderlessPadded.Width - bare.Width, borderlessPadded.Height - bare.Height));
        Assert.Equal((26, 16), (borderedPadded.Width - bare.Width, borderedPadded.Height - bare.Height));
    }
```

- [ ] **Step 2: Run it**

Run: `tools/test.sh --project win32ui CodeDisplayPaddingTests`
Expected: PASS (4 tests). `MeasureOverride` already wraps the content size in `InflateByBoxInsets`, which adds the resting border (none when `ShowBorder` is false) and Padding.

- [ ] **Step 3: Fault check**

In `src/Darkraise.Win32UI/Controls/CodeDisplay.cs`, inside `MeasureOverride`, change the line `        var desired = InflateByBoxInsets(` to:

```csharp
        var desired = (_showBorder ? (Func<Size, Size>)InflateByBoxInsets : static s => s)(
```

Run: `tools/test.sh --project win32ui CodeDisplayPaddingTests`
Expected: FAIL in `PaddingIsAddedWithOrWithoutTheBorder_AndTheBorderOnlyOnce` only (expected `(24, 14)`, actual `(0, 0)`); `TheMeasureAddsThePaddingAndTheBorderAroundTheContent` still passes under this fault, which is the gap. Revert the line exactly (`git diff src/Darkraise.Win32UI/Controls/CodeDisplay.cs` prints nothing).

- [ ] **Step 4: Format and run again**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs`
Run: `tools/test.sh --project win32ui CodeDisplayPaddingTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/CodeDisplayPaddingTests.cs
git commit -m "test(codedisplay): pin borderless padded measure"
```

### Task 28: ColorPicker presses in the Padding band, and the second spectrum layer's fault check

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs` (after `ColorParts_Unbounded_MeasureGrowsByThePadding`, above `// ── Default-off byte compatibility (acceptance criterion) ──`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T22-1, CW-T27-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`ColorSpectrum.UpdateFromPoint` and `HueSlider.UpdateFromX` map the pointer through `LocalContentBox()` and clamp, so a press in the Padding band lands on the nearest edge value; no test presses there. The plan 2 fault check on `ColorSpectrum_Paint_ClipsOnceAndFillsFlat` broke only the first (saturation) gradient; Step 3 also runs it on the second (value) layer. `AlphaSlider` is not pinned here: its `(byte)` conversion saturates on .NET 10, so removing its clamp changes nothing a test can see.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs`, add these two tests directly after `ColorParts_Unbounded_MeasureGrowsByThePadding` (directly above the line `    // ── Default-off byte compatibility (acceptance criterion) ──`):

```csharp
    [Fact]
    public void ColorSpectrum_APressInThePaddingBand_ClampsToTheNearestEdge()
    {
        // Content box (20, 20, 200, 120): (5, 5) is above-left of it, (235, 155) below-right.
        var spectrum = new ColorSpectrum
        {
            Width = 240,
            Height = 160,
            Padding = new Padding(20),
            Saturation = 50,
            Value = 50,
        };

        spectrum.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.Equal((0.0, 100.0), (spectrum.Saturation, spectrum.Value));
        spectrum.OnMouseUp(MouseButton.Left, 5, 5);

        spectrum.OnMouseDown(MouseButton.Left, 235, 155);
        Assert.Equal((100.0, 0.0), (spectrum.Saturation, spectrum.Value));
    }

    [Fact]
    public void HueSlider_APressInThePaddingBand_ClampsToTheNearestEnd()
    {
        // Content box x 20..220: 5 is in the left band, 235 in the right one.
        var hue = new HueSlider
        {
            Width = 240,
            Height = 14,
            Padding = new Padding(20, 0),
            Hue = 90,
        };

        hue.OnMouseDown(MouseButton.Left, 5, 7);
        Assert.Equal(0.0, hue.Hue);
        hue.OnMouseUp(MouseButton.Left, 5, 7);

        hue.OnMouseDown(MouseButton.Left, 235, 7);
        Assert.Equal(360.0, hue.Hue);
    }
```

- [ ] **Step 2: Run them**

Run: `tools/test.sh --project win32ui ColorPickerTests`
Expected: PASS (the clamps hold on master: `ColorPickerParts.cs:157-158` and `:461`).

- [ ] **Step 3: Fault checks, one at a time (apply, run, confirm, revert exactly)**

1. `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs:157`: change `double s = System.Math.Clamp((localX - area.X) / w * 100.0, 0, 100);` to `double s = (localX - area.X) / w * 100.0;`. Run `tools/test.sh --project win32ui ColorPickerTests`. Expected FAIL: `ColorSpectrum_APressInThePaddingBand_ClampsToTheNearestEdge` (expected `(0, 100)`, actual a negative saturation, -7.5). Revert.
2. `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs:461`: change `double hue = System.Math.Clamp((localX - area.X) / w * 360.0, 0, 360);` to `double hue = (localX - area.X) / w * 360.0;`. Same run. Expected FAIL: `HueSlider_APressInThePaddingBand_ClampsToTheNearestEnd` (expected 0, actual -27). Revert.
3. `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs:118` (the second `Graphics.CornerRadius.Zero,` inside `ColorSpectrum.OnPaintContent`, the black value layer): change it to `new Graphics.CornerRadius(r),`. Same run. Expected FAIL: `ColorSpectrum_Paint_ClipsOnceAndFillsFlat` (`Assert.All() Failure`, the item at index 1, the second gradient). Revert. Quote the failing line of this run in the report: it is the evidence for CW-T27-1.

Confirm `git diff src` prints nothing.

- [ ] **Step 4: Format and run again**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs`
Run: `tools/test.sh --project win32ui ColorPickerTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/ColorPickerTests.cs
git commit -m "test(colorpicker): pin padding-band presses"
```

### Task 29: ListBox does not hover or click a row from its side Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ListBox.cs:700` (`OnMouseMove`, the `newHovered` line)
- Test: `tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs` (after `AHoverInTheTopPadding_HitsNoRow`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T24-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

`ListBox.OnMouseMove` resolves the hovered row from `ItemIndexAt(y)` alone, so a pointer in the left or right Padding (or the border) hovers the row at that height and shows the hand cursor. It is worse than a cosmetic hover: `ClickRow` selects `_hoveredIndex`, so a click in the side Padding selects that row. The top and bottom Padding already hit no row (`ItemIndexAt` checks the box's y range); this adds the same x check against `LocalContentBox()`, the box the rows are painted in. Right-click targeting (`OnMouseDown`, `contextIndex = ItemIndexAt(y)`) is outside this item and unchanged.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs`, add this test directly after `AHoverInTheTopPadding_HitsNoRow`:

```csharp
    [Fact]
    public void AHoverOrAClickInTheSidePadding_HitsNoRow()
    {
        // Padding left 30, right 10 inside a 1px border: the rows span x 31..188.
        var list = MakeList(new Padding(30, 24, 10, 6), items: 3, height: 200);
        var fill = PaintedSelection(list);
        int rowOneY = (int)(fill.Y + fill.H / 2f);
        int rowZeroY = rowOneY - 22; // ItemStride

        list.OnMouseMove(10, rowOneY);
        Assert.Equal(-1, list.HoveredIndexForTest);
        Assert.Equal(CursorType.Arrow, list.Cursor);

        list.OnMouseMove(195, rowOneY);
        Assert.Equal(-1, list.HoveredIndexForTest);

        list.OnMouseMove(10, rowZeroY);
        list.ClickRow(ctrl: false, shift: false);
        Assert.Equal(1, list.SelectedIndex);

        // Positive control: the painted row itself still hovers.
        list.OnMouseMove((int)(fill.X + fill.W / 2f), rowOneY);
        Assert.Equal(1, list.HoveredIndexForTest);
    }
```

- [ ] **Step 2: Run it and watch it fail**

Run: `tools/test.sh --project win32ui ListBoxPaddingTests`
Expected: FAIL in `AHoverOrAClickInTheSidePadding_HitsNoRow` only, on the first assertion: expected -1, actual 1 (`ItemIndexAt(rowOneY)` ignores x). Every other test PASS.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ListBox.cs`, inside `OnMouseMove`, replace the line:

```csharp
        int newHovered = _scrollbar.IsHovered ? -1 : ItemIndexAt(y);
```

with:

```csharp
        // The rows are painted inside the content box, so the side Padding and the border hover no row; a click
        // selects the hovered row, so this is also what keeps a click there from selecting one.
        var box = LocalContentBox();
        bool overRows = x >= box.X && x < box.X + box.Width;
        int newHovered = _scrollbar.IsHovered || !overRows ? -1 : ItemIndexAt(y);
```

- [ ] **Step 4: Run the tests and warnings**

Run: `tools/test.sh --project win32ui ListBox` (every ListBox test class)
Expected: PASS.
Run: `tools/warnings.sh win32ui Controls/ListBox.cs`
Expected: no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs
git add src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs
git commit -m "fix(listbox): no row hover in side Padding"
```

### Task 30: Textarea overflow threshold and scrollbar track under Padding

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Textarea.cs:201` (two read-only test seams after `EffectiveResizeEnabledForTest`)
- Test: `tests/Darkraise.Win32UI.Tests/TextareaTests.cs` (after Task 8's `HwndModePaint_PutsTheResizeGripInsideThePadding_WherePressesFindIt`, the last test)

**Interfaces:**
- Consumes: Task 8's change: `Textarea.PaintedArea()` returns `LocalContentBox()` whatever `IsVisualNode` is
- Produces: nothing

**Items:** 25

**Triage:** `CW-T25-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

Precondition: Task 8 has already made `Textarea.PaintedArea()` always return `LocalContentBox()` (check: `rg -n "private Rectangle PaintedArea" src/Darkraise.Win32UI/Controls/Textarea.cs` shows no `IsVisualNode` test). If it has not, stop and report BLOCKED: this task's tests depend on it.

`ContentOverflows()` and `ScrollbarTrack(area)` both read the text region inside `PaintedArea()`, so with Padding the text overflows sooner and the track sits inside the right Padding. Neither is observable without a live EDIT (the paint returns before `PaintScrollbar` when there is no EDIT, and a drag only moves the EDIT), so the task adds two read-only seams. The seams change no behaviour.

- [ ] **Step 1: Add the seams and write the tests**

In `src/Darkraise.Win32UI/Controls/Textarea.cs`, directly after the line `    internal bool EffectiveResizeEnabledForTest => Resize == TextareaResize.Vertical && !AutoGrow;`, insert:

```csharp

    /// <summary>Test seam: whether the text overflows the region paint lays it out in (no EDIT is needed to read it).</summary>
    internal bool ContentOverflowsForTest => ContentOverflows();

    /// <summary>Test seam: the scrollbar track the paint and a press both read.</summary>
    internal Rectangle ScrollbarTrackForTest => ScrollbarTrack(PaintedArea());
```

In `tests/Darkraise.Win32UI.Tests/TextareaTests.cs`, add `using Darkraise.Win32UI.Controls.Scrolling;` directly after `using Darkraise.Win32UI.Controls;`, and add these tests directly after `HwndModePaint_PutsTheResizeGripInsideThePadding_WherePressesFindIt` (Task 8's test, the last in the class, before the class's closing brace):

```csharp
    private static Textarea FourLines(Padding padding)
    {
        var ta = new Textarea
        {
            LineHeightOverrideForTest = Lh,
            Width = 200,
            Height = 120,
            Padding = padding,
        };
        ta.SetTextForTest("a\nb\nc\nd"); // four lines, 80 px at Lh 20
        return ta;
    }

    [Fact]
    public void Padding_shrinks_the_text_region_so_the_text_overflows_sooner()
    {
        // 120 tall: the bare text region is about 100 px (80 fits); 40 px of vertical Padding leaves about 60.
        Assert.False(FourLines(Padding.Zero).ContentOverflowsForTest);
        Assert.True(FourLines(new Padding(0, 20, 0, 20)).ContentOverflowsForTest);
    }

    [Fact]
    public void The_scrollbar_track_sits_inside_the_right_padding()
    {
        var ta = FourLines(new Padding(0, 20, 24, 20));

        var track = ta.ScrollbarTrackForTest;

        Assert.Equal(ta.LocalContentBox().Right, track.Right);
        Assert.Equal(ScrollbarPainter.StripWidth, track.Width);
    }
```

- [ ] **Step 2: Run them**

Run: `tools/test.sh --project win32ui TextareaTests`
Expected: PASS (the behaviour holds once `PaintedArea()` is the content box). If `Padding_shrinks_the_text_region_so_the_text_overflows_sooner` fails on `Assert.True`, the precondition does not hold: stop and report.

- [ ] **Step 3: Fault checks, one at a time (apply, run, confirm, revert exactly)**

1. In `ContentOverflows()` (`Textarea.cs`, `private bool ContentOverflows()`), change `var (_, _, _, th) = TextRegion(PaintedArea());` to `var (_, _, _, th) = TextRegion(new Rectangle(0, 0, Width, Height));`. Run `tools/test.sh --project win32ui TextareaTests`. Expected FAIL: `Padding_shrinks_the_text_region_so_the_text_overflows_sooner` (`Assert.True() Failure`). Revert.
2. In `ScrollbarTrack` (`Textarea.cs:264`), change `return new Rectangle(area.Right - ScrollbarPainter.StripWidth, (int)ty, ScrollbarPainter.StripWidth, (int)th);` to `return new Rectangle(Width - ScrollbarPainter.StripWidth, (int)ty, ScrollbarPainter.StripWidth, (int)th);`. Same run. Expected FAIL: `The_scrollbar_track_sits_inside_the_right_padding` (expected 175, actual 200). Revert.

Confirm `git diff src/Darkraise.Win32UI/Controls/Textarea.cs` shows only the two seams.

- [ ] **Step 4: Format, run, warnings**

Run: `csharpier format src/Darkraise.Win32UI/Controls/Textarea.cs tests/Darkraise.Win32UI.Tests/TextareaTests.cs`
Run: `tools/test.sh --project win32ui Textarea`
Expected: PASS.
Run: `tools/warnings.sh win32ui Controls/Textarea.cs`
Expected: no warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Textarea.cs tests/Darkraise.Win32UI.Tests/TextareaTests.cs
git commit -m "test(textarea): pin overflow and track in Padding"
```

### Task 31: Clearing the Collapsible summary repaints, and the NumberInput Max fault check

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs:158-160` (inside `SettingHeaderSummaryOnALivePane_RepaintsItAndShowsIt_AndClearingItHidesIt`)
- Temporary fault only, never committed: `src/Darkraise.Win32UI/Controls/NumberInput.cs:86`, `src/Darkraise.Win32UI/Controls/Collapsible.cs:153`

**Interfaces:**
- Consumes: `Control.InvalidateCountForTest` (on master since closeout plan 2)
- Produces: nothing

**Items:** 25

**Triage:** `CW-T28-1, CW-T26-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

The summary test asserts that clearing `HeaderSummary` hides the text in a fresh paint, but not that the clear asked for a repaint, so a setter that repainted only on a non-null value would pass it. Separately, plan 2's `TheBoundAndFormatSetters_Repaint` theory was fault-checked for Min and Format but never for Max; Step 3 runs that check (no code change: `RefreshStepperBounds` only touches the stepper, so the counter on the field moves only through the setter's own `Invalidate()`).

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`, inside `SettingHeaderSummaryOnALivePane_RepaintsItAndShowsIt_AndClearingItHidesIt`, replace the last three lines of the method body:

```csharp
        pane.HeaderSummary = null;

        Assert.DoesNotContain(PaintHeader(pane).Texts, t => t.Text == "3 layers");
```

with:

```csharp
        int beforeClear = pane.InvalidateCountForTest;
        pane.HeaderSummary = null;

        Assert.True(pane.InvalidateCountForTest > beforeClear, "clearing the summary must repaint the header");
        Assert.DoesNotContain(PaintHeader(pane).Texts, t => t.Text == "3 layers");
```

- [ ] **Step 2: Run it**

Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`
Expected: PASS (`Collapsible.HeaderSummary`'s setter calls `Invalidate()` for every change, null included).

- [ ] **Step 3: Fault checks, one at a time (apply, run, confirm, revert exactly)**

1. `src/Darkraise.Win32UI/Controls/Collapsible.cs:153`, inside the `HeaderSummary` setter: change `            Invalidate();` to `            if (value is not null) Invalidate();`. Run `tools/test.sh --project win32ui CollapsibleSummaryTests`. Expected FAIL: `SettingHeaderSummaryOnALivePane_RepaintsItAndShowsIt_AndClearingItHidesIt` with `clearing the summary must repaint the header`. Revert.
2. `src/Darkraise.Win32UI/Controls/NumberInput.cs:86`, inside the `Max` setter: delete the line `            Invalidate();` that follows `RefreshStepperBounds();`. Run `tools/test.sh --project win32ui NumberInputTests`. Expected FAIL: `TheBoundAndFormatSetters_Repaint(property: "Max")` with `setting Max must repaint the field`; the Min and Format rows still pass. Revert. Quote that failing line in the report: it is the evidence for CW-T26-1.

Confirm `git diff src` prints nothing.

- [ ] **Step 4: Format and run again**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs`
Run: `tools/test.sh --project win32ui CollapsibleSummaryTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/CollapsibleSummaryTests.cs
git commit -m "test(collapsible): pin summary clear repaint"
```

### Task 32: The TreeView drop indicator leaves the scrollbar strip when the tree overflows

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs` (after `ThePlainTree_OutlinesARowBeingDroppedInto`, the last test)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T30-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

Since `75ac980d` (`refactor(treeview): tidy the drag-drop helpers`) `DrawDropIndicator` reads its width from `RowBounds`, so the separate reserve copy the followup named is gone; but no test checks the indicator's own width when the tree overflows (`RowBounds_LeavesTheScrollbarStrip_WhenTheTreeOverflows` checks the helper, and both indicator tests use a four-row tree that never overflows). A `DrawDropIndicator` that went back to `contentArea.Width` would pass every test today.

- [ ] **Step 1: Write the test**

In `tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs`, add this test directly after `ThePlainTree_OutlinesARowBeingDroppedInto`:

```csharp
    [Fact]
    public void ThePlainTreesIndicator_StopsShortOfTheScrollbarStrip_WhenTheTreeOverflows()
    {
        var tree = Tree<TreeView>(out _, count: 20); // 480 px of rows in 300: the scrollbar shows
        var area = new Rectangle(0, 0, 200, 300);
        int rowWidth = 200 - ScrollbarPainter.StripWidth;
        tree.OnMouseDown(MouseButton.Left, 50, 12);

        tree.OnMouseMove(50, 51); // the top third of row 2: Before
        var line = new RecordingDrawingContext();
        tree.OnPaintForeground(line, area);
        var drawn = Assert.Single(line.Rects, r => r.Op == "DrawLine" && r.Thickness == 2f);
        Assert.Equal((0f, 48f, (float)rowWidth), (drawn.X, drawn.Y, drawn.W));

        tree.OnMouseMove(50, 61); // the middle third of row 2: Into
        var outline = new RecordingDrawingContext();
        tree.OnPaintForeground(outline, area);
        var box = Assert.Single(outline.Rects, r => r.Op == "DrawRoundedRect" && r.Thickness == 2f);
        Assert.Equal((0f, 48f, (float)rowWidth, 24f), (box.X, box.Y, box.W, box.H));
    }
```

- [ ] **Step 2: Run it**

Run: `tools/test.sh --project win32ui TreeViewDragHooksTests`
Expected: PASS (`DrawDropIndicator` takes `w` from `RowBounds`, which subtracts `ScrollbarPainter.StripWidth` when `VisualContentHeight` exceeds the area).

- [ ] **Step 3: Fault check**

`src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs:246`: change `        int w = row.Width;` to `        int w = contentArea.Width;`. Run `tools/test.sh --project win32ui TreeViewDragHooksTests`. Expected FAIL: `ThePlainTreesIndicator_StopsShortOfTheScrollbarStrip_WhenTheTreeOverflows` (actual width 200); every other test in the class still passes. Revert, and confirm `git diff src` prints nothing.

- [ ] **Step 4: Format and run again**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs`
Run: `tools/test.sh --project win32ui TreeViewDragHooksTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/TreeViewDragHooksTests.cs
git commit -m "test(treeview): pin drop indicator scrollbar gap"
```

### Task 33: Pin degenerate highlight spans, a surrogate-pair match and a zero-range press

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs` (the `DegenerateSpansPaintOnlyTheirVisibleText` theory)
- Test: `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs` (after `MatchingIgnoresCase`)
- Test: `tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs` (after `MinEqualToMaxPinsBothEnds_AndNeverDividesByZero`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T32-1, CW-T47-2, CW-T33-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

Three test gaps whose behaviour already holds on master, each shown red against a deliberate one-line fault that is reverted before the commit (spec goal 3). `HighlightPainter.Merge` drops spans with a non-positive length and `Paint` clamps each span into the text, so a negative-length span, a span starting past the end and a span wholly before the text all paint the plain text only. `FuzzyMatcher`'s pre-scan (`IsSubsequence`) and its table compare the same `char.ToLowerInvariant` UTF-16 units, so a surrogate pair matches as its two units and a pair differing in its low unit is rejected. On a zero range (`Min == Max`) `RangeSlider.OnMouseDown` takes the coincident-thumb branch, where `ValueAt(p)` equals `_low`, so the press grabs and focuses the low thumb; the existing zero-range test never says which thumb it grabbed.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs`, add these three rows to the `DegenerateSpansPaintOnlyTheirVisibleText` theory, directly after its row `[InlineData(new[] { -2, 3 }, new[] { "a", "bcdef" }, 1)] // a span starting before the text keeps its visible part`:

```csharp
    [InlineData(new[] { 2, -1 }, new[] { "abcdef" }, 0)] // a negative-length span paints nothing
    [InlineData(new[] { 9, 2 }, new[] { "abcdef" }, 0)] // a span starting past the end paints nothing
    [InlineData(new[] { -5, 2 }, new[] { "abcdef" }, 0)] // a span wholly before the text paints nothing
```

In `tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs`, add this test directly after `MatchingIgnoresCase`:

```csharp
    [Fact]
    public void ASurrogatePairMatchesAsItsTwoUnits()
    {
        var match = FuzzyMatcher.Match("😀", "a😀b");

        Assert.NotNull(match);
        Assert.Equal([new MatchSpan(1, 2)], match.Spans);
        Assert.Null(FuzzyMatcher.Match("😀", "a😁b"));
    }
```

In `tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs`, add this test directly after `MinEqualToMaxPinsBothEnds_AndNeverDividesByZero`:

```csharp
    [Fact]
    public void APressOnAZeroRangeGrabsTheLowThumb()
    {
        var slider = new RangeSlider { Min = 50, Max = 50 };
        slider.ArrangeOverride(new Rectangle(0, 0, 216, 32));
        slider.OnKeyDown(VirtualKeys.Tab); // focus the high thumb, so only the press can move focus back
        Assert.False(slider.WantsTabKey);

        slider.OnMouseDown(MouseButton.Left, 150, 16);

        Assert.True(slider.WantsTabKey); // the press grabbed, and so focused, the low thumb
        slider.OnMouseUp(MouseButton.Left, 150, 16);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui HighlightRangesTests`, `tools/test.sh --project core FuzzyMatcherTests` and `tools/test.sh --project win32ui RangeSliderTests`
Expected: all PASS (the behaviour holds on master).

Fault checks, one at a time, each reverted before the next:
1. `src/Darkraise.Win32UI/Controls/HighlightPainter.cs:67`, in `Merge`: change `foreach (var span in spans.Where(s => s.Length > 0).OrderBy(s => s.Start))` to `foreach (var span in spans.Where(s => s.Length != 0).OrderBy(s => s.Start))`. Run `tools/test.sh --project win32ui HighlightRangesTests`. Expected FAIL: the negative-length row (`{ 2, -1 }`) paints `ab` and `cdef` as two runs. Revert.
2. `src/Darkraise.Win32UI/Controls/HighlightPainter.cs:35`, in `Paint`: change `int start = Math.Clamp(span.Start, cursor, text.Length);` to `int start = Math.Max(span.Start, cursor);`. Same run. Expected FAIL: the past-the-end row (`{ 9, 2 }`), which slices `text[0..9]` and throws `ArgumentOutOfRangeException`. Revert.
3. `src/Darkraise.Win32UI/Controls/HighlightPainter.cs:36`, in `Paint`: change `int stop = Math.Clamp(span.Start + span.Length, start, text.Length);` to `int stop = Math.Clamp(span.Length, start, text.Length);`. Same run. Expected FAIL: the wholly-before row (`{ -5, 2 }`), which paints `ab` as a match with one pill. Revert.
4. `src/Darkraise/Text/Matching/FuzzyMatcher.cs:152`, in `IsSubsequence`: insert `if (char.IsSurrogate(candidate[j])) continue;` as the first line inside the loop body (above the `if (char.ToLowerInvariant(candidate[j]) == ...` line). Run `tools/test.sh --project core FuzzyMatcherTests`. Expected FAIL: `ASurrogatePairMatchesAsItsTwoUnits` on `Assert.NotNull(match)` (the pre-scan never advances past the pair). Revert.
5. `src/Darkraise.Win32UI/Controls/RangeSlider.cs:326`: change `grabbed = ValueAt(p) > _low ? Thumb.High : Thumb.Low;` to `grabbed = ValueAt(p) >= _low ? Thumb.High : Thumb.Low;`. Run `tools/test.sh --project win32ui RangeSliderTests`. Expected FAIL: `APressOnAZeroRangeGrabsTheLowThumb` on `Assert.True(slider.WantsTabKey)`. Revert.

Confirm `git diff --stat -- src` prints nothing before going on.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs`

- [ ] **Step 4: Run the three classes again**

Run: `tools/test.sh --project win32ui HighlightRangesTests`, `tools/test.sh --project core FuzzyMatcherTests` and `tools/test.sh --project win32ui RangeSliderTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/HighlightRangesTests.cs tests/Darkraise.Tests/Text/FuzzyMatcherTests.cs tests/Darkraise.Win32UI.Tests/RangeSliderTests.cs
git commit -m "test(highlight): pin spans, surrogates, zero range"
```

### Task 34: Pin the second-stroke timeout edge and a late failure after Dispose

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs` (after `ASecondStrokeAfterTheTimeoutCommitsTheFirstChordAlone`)
- Test: `tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs` (after `SequenceTimeoutCommitsTheFirstChord`)
- Test: `tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs` (after `DisposeCancelsThePendingLoad_AndDropsItsResult`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T36-1, CW-T36-2, CW-T34-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

Test gaps whose behaviour holds on master, shown red against named faults. `HotkeyRecorder.Tick` commits the lone first chord once `now - _firstAt` reaches `SecondStrokeTimeout` (`HotkeyRecorder.cs:156` is a strict `<`), and `KeyDown` runs `Tick(now)` first, so a second stroke 1 ms before the timeout joins the sequence and one exactly at it does not. At the `HotkeyInput` level the late stroke's first key-down (the Ctrl) commits the first chord through that same `Tick`, so `Value` is set and `ValueChanged` is raised exactly once without any frame tick. `CommandPaletteSession.Finish` drops a result whose generation is stale (`:130`); the existing Dispose test checks only that a late success leaves no rows, and a late failure would otherwise replace `Status` with its message, which `Rows` alone cannot show.

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs`, add this theory directly after `ASecondStrokeAfterTheTimeoutCommitsTheFirstChordAlone`:

```csharp
    [Theory]
    [InlineData(1499, true)]
    [InlineData(1500, false)]
    public void ASecondStrokeJoinsTheSequenceOnlyBeforeTheTimeout(int atMs, bool joins)
    {
        var recorder = Recording(HotkeyInputMode.Sequence);
        recorder.KeyDown(Ctrl, true, false, false, T0);
        recorder.KeyDown(KeyK, true, false, false, T0);
        recorder.KeyUp(KeyK, true, false, false);

        Assert.Equal(
            HotkeyRecordResult.Committed,
            recorder.KeyDown(KeyS, true, false, false, TimeSpan.FromMilliseconds(atMs))
        );

        var first = new KeyChord(KeyK, true, false, false);
        var expected = joins ? new KeySequence(first, new KeyChord(KeyS, true, false, false)) : new KeySequence(first);
        Assert.Equal(expected, recorder.Result);
    }
```

In `tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs`, add this test directly after `SequenceTimeoutCommitsTheFirstChord`:

```csharp
    [Fact]
    public void ALateSecondStrokeCommitsTheFirstChordOnce_WithoutAFrameTick()
    {
        int changed = 0;
        var input = Make(HotkeyInputMode.Sequence);
        input.ValueChanged += () => changed++;

        input.StartRecording();
        Press(input, Ctrl, KeyK);
        _now = TimeSpan.FromSeconds(2);
        Press(input, Ctrl, KeyS);

        Assert.Equal(new KeySequence(new KeyChord(KeyK, true, false, false)), input.Value);
        Assert.False(input.IsRecording);
        Assert.Equal(1, changed);
    }
```

In `tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs`, add this test directly after `DisposeCancelsThePendingLoad_AndDropsItsResult`:

```csharp
    [Fact]
    public void DisposeDropsALateFailure_AndKeepsTheStatus()
    {
        var files = new FakeSource(null, "Files");
        var session = Session(200, files);
        session.SetQuery("x");
        var pending = files.Pending;

        session.Dispose();
        pending.SetException(new InvalidOperationException("Source offline"));

        Assert.Equal("Loading…", session.Status);
        Assert.Empty(session.Rows);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui HotkeyRecorderTests`, `tools/test.sh --project win32ui HotkeyInputTests` and `tools/test.sh --project win32ui CommandPaletteSessionTests`
Expected: all PASS (the behaviour holds on master).

Fault checks, one at a time, each reverted before the next:
1. `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs:156`, in `Tick`: change `if (now - _firstAt < SecondStrokeTimeout)` to `if (now - _firstAt <= SecondStrokeTimeout)`. Run `tools/test.sh --project win32ui HotkeyRecorderTests`. Expected FAIL: the `1500` row of `ASecondStrokeJoinsTheSequenceOnlyBeforeTheTimeout` (the stroke joins). Revert.
2. Same line: change it to `if (now - _firstAt + TimeSpan.FromMilliseconds(1) < SecondStrokeTimeout)`. Same run. Expected FAIL: the `1499` row (the first chord commits alone). Revert.
3. `src/Darkraise.Win32UI/Controls/HotkeyRecorder.cs:89-90`, in `KeyDown`: delete the two lines `if (Tick(now) == HotkeyRecordResult.Committed)` and `return HotkeyRecordResult.Committed;`. Run `tools/test.sh --project win32ui HotkeyInputTests`. Expected FAIL: `ALateSecondStrokeCommitsTheFirstChordOnce_WithoutAFrameTick` on the `Value` assertion (the value is the two-stroke K then S). Revert.
4. `src/Darkraise.Win32UI/Controls/CommandPaletteSession.cs:130-131`, in `Finish`: delete the two lines `if (generation != _generation)` and `return;`. Run `tools/test.sh --project win32ui CommandPaletteSessionTests`. Expected FAIL: `DisposeDropsALateFailure_AndKeepsTheStatus` (Status reads `Source offline`). Revert.

Confirm `git diff --stat -- src` prints nothing before going on.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs`

- [ ] **Step 4: Run the three classes again**

Run: `tools/test.sh --project win32ui Hotkey` (covers `HotkeyRecorderTests` and `HotkeyInputTests`) and `tools/test.sh --project win32ui CommandPaletteSessionTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/HotkeyRecorderTests.cs tests/Darkraise.Win32UI.Tests/HotkeyInputTests.cs tests/Darkraise.Win32UI.Tests/CommandPaletteSessionTests.cs
git commit -m "test(hotkey): pin timeout edge and late results"
```

### Task 35: Pin the Drawer Escape path, an in-place crumb edit and a null chevron tooltip

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs` (`InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer`)
- Test: `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs` (`TheSlotsFollowTheItemsTheWidthTheSizeAndTheTheme`)
- Test: `tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs` (after `TheChevronTooltipIsSettable`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T37-1, CW-T44-1, CW-T46-1`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 0 = 1

Three test gaps whose behaviour holds on master. A non-dismissible drawer stops Escape at itself, but the test never says the key reached the focused control inside it first (`InputRouter.BubbleDialogKey` starts at the focused control when it lies inside the scope). `Breadcrumb.SlotInputsMatch` compares the items one by one by reference (`Breadcrumb.cs:173-177`), and no test replaces an item in place at an unchanged count, the one case only that loop catches. `SplitButton.ChevronTooltip` stores null as empty text (`SplitButton.cs:109`); the getter's own `?? ""` hides a fault there, so the test reads the tooltip itself (`Popover.Text` is a plain `string?` auto-property).

- [ ] **Step 1: Write the tests**

In `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`, replace the whole method `InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer` with:

```csharp
    [Fact]
    public void InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer()
    {
        var (window, router) = Wire();
        var (drawer, inner) = OpenDrawer(window, router, dismissible: false);

        Assert.False(router.HandleKeyDown(VkEscape));

        Assert.Equal(new[] { VkEscape }, inner.Keys);
        Assert.True(drawer.IsOpen);
        Assert.Empty(window.Keys);
    }
```

In `tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs`, in `TheSlotsFollowTheItemsTheWidthTheSizeAndTheTheme`, directly after the line `Assert.Equal([0, 1, 2, 3], crumb.SlotsForTest(4000).Select(s => s.ItemIndex));`, insert:

```csharp

        items[1] = new BreadcrumbItem("Renamed", Tag: 1); // same count: only the per-item check sees it
        Assert.Equal("Renamed", crumb.SlotsForTest(4000)[1].Display);
```

In `tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs`, add this test directly after `TheChevronTooltipIsSettable`:

```csharp
    [Fact]
    public void ANullChevronTooltipIsStoredAsEmptyText()
    {
        var split = new SplitButton { ChevronTooltip = "More save options" };

        split.ChevronTooltip = null!;

        Assert.Equal("", split.ChevronTooltip);
        Assert.Equal("", split.ChevronTooltipForTest.Text);
    }
```

- [ ] **Step 2: Run the tests, then the fault checks**

Run: `tools/test.sh --project win32ui DialogKeyScopeTests`, `tools/test.sh --project win32ui BreadcrumbTests` and `tools/test.sh --project win32ui SplitButtonTests`
Expected: all PASS (the behaviour holds on master).

Fault checks, one at a time, each reverted before the next:
1. `src/Darkraise.Win32UI/Core/InputRouter.cs:568`, in `BubbleDialogKey`: insert the line `start = scope;` directly above `for (var c = start; c is not null; c = c.Parent)`. Run `tools/test.sh --project win32ui DialogKeyScopeTests`. Expected FAIL: `InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer` on `Assert.Equal(new[] { VkEscape }, inner.Keys)` (the inner probe saw nothing). Revert.
2. `src/Darkraise.Win32UI/Controls/Breadcrumb.cs:173-177`, in `SlotInputsMatch`: delete the `for` loop (its header, the `if (!ReferenceEquals(_slotsItems[i], _items[i]))` line, the `return false;` and the two braces). Run `tools/test.sh --project win32ui BreadcrumbTests`. Expected FAIL: `TheSlotsFollowTheItemsTheWidthTheSizeAndTheTheme` (Display is still `Level 1`). Revert.
3. `src/Darkraise.Win32UI/Controls/SplitButton.cs:109`: change `set => _chevronTooltip.Text = value ?? "";` to `set => _chevronTooltip.Text = value;`. Run `tools/test.sh --project win32ui SplitButtonTests`. Expected FAIL: `ANullChevronTooltipIsStoredAsEmptyText` on the second assertion (the tooltip holds null). Revert.

Confirm `git diff --stat -- src` prints nothing before going on.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs`

- [ ] **Step 4: Run the three classes again**

Run: `tools/test.sh --project win32ui DialogKeyScopeTests`, `tools/test.sh --project win32ui BreadcrumbTests` and `tools/test.sh --project win32ui SplitButtonTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs tests/Darkraise.Win32UI.Tests/BreadcrumbTests.cs tests/Darkraise.Win32UI.Tests/SplitButtonTests.cs
git commit -m "test(controls): pin drawer esc, crumb, chevron tip"
```

### Task 36: Wait for the second Every firing instead of counting after a fixed delay

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs` (`Every_FiresMultipleTimes`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T46-3`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 0 = 0

`Every_FiresMultipleTimes` counts firings of a 50 ms `System.Threading.Timer` after a fixed 300 ms `Task.Delay` and was seen with fewer than two under full-suite load (closeout plan 2 Task 46 and its final review): the pool runs the callbacks late when it is saturated. The fix is the idiom `After_FiresOnlyOnce` and `Now_TriggersCallbackImmediately` already use in this file: wait for the event (the second firing) with a 30 s bound, so load can delay the test but not fail it. A Timing trait would only hide the test from the portable runs; it is not a wall-clock gate, so the trait does not fit. The flake cannot be reproduced on demand, so the red step is a deliberate fault that makes `Every` fire only once.

- [ ] **Step 1: Rewrite the test**

In `tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs`, replace the whole method `Every_FiresMultipleTimes` with:

```csharp
    [Fact]
    public async Task Every_FiresMultipleTimes()
    {
        int count = 0;
        var twice = new TaskCompletionSource();
        using var timer = Timer.Every(
            50,
            () =>
            {
                if (Interlocked.Increment(ref count) >= 2)
                    twice.TrySetResult();
            }
        );

        // Waits for the second firing instead of counting after a fixed delay: under full-suite load the thread pool
        // can run a 50 ms timer late enough that a 300 ms window saw only one firing.
        Assert.Same(twice.Task, await Task.WhenAny(twice.Task, Task.Delay(TimeSpan.FromSeconds(30))));
    }
```

- [ ] **Step 2: Run the test, then the fault check**

Run: `tools/test.sh --project win32ui TimerTests`
Expected: PASS.

Fault check: `src/Darkraise.Win32UI/Automation/Timer.cs:36`, in `Every`: change `var timer = new Timer(ms, callback, oneShot: false);` to `var timer = new Timer(ms, callback, oneShot: true);`. Run `tools/test.sh --project win32ui TimerTests`. Expected FAIL after about 30 s: `Every_FiresMultipleTimes` on `Assert.Same` (only one firing). Revert, and confirm `git diff --stat -- src` prints nothing.

- [ ] **Step 3: Format**

Run: `csharpier format tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs`

- [ ] **Step 4: Run it again**

Run: `tools/test.sh --project win32ui TimerTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Win32UI.Tests/Automation/TimerTests.cs
git commit -m "test(automation): wait for the second timer firing"
```

### Task 37: Tidy the palette test helper, the dialog test locals and two comments

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs:597-600` (comment order above `SwallowsEnterChar`)
- Modify: `tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs:59-70` (`Open`) and `:91-113` (`ThePlaceholderFollowsTheActiveSource`)
- Modify: `tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs:49-68` (three `TallContentDialog` call sites)
- Modify: `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs:100` (`OpenDrawer`)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 25

**Triage:** `CW-T34-1, CW-T41-1, CW-T42-1, CW-T37-2`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 2 - spec 0 - coupling 0 - risk 0 = 2

Tidy only: no production behaviour and no assertion's meaning changes, committed on its own. `ThePlaceholderFollowsTheActiveSource` repeats `Open`'s whole body to add a second source; one helper taking extra sources removes the copy. The three `TallContentDialog(...).CardRectForTests(...)` sites never dispose the dialog, unlike every other `ModalDialog` local in the file. In `TextBox.cs` a three-line `//` rationale sits between `SwallowsEnterChar`'s `/// <summary>` and the member; it moves above the doc comment. `OpenDrawer` sets `window.IsVisualNode = true` with no reason given; the reason is the one `DrawerAnimationTests.OpenSheetWithTween` documents for the same line: opening re-attaches the drawer (Detach, then Add), Detach clears its visual-node flag, and `ContainerControl.Insert` keeps `OwnerWindow` only when the child or the parent is a visual node, so without the line the drawer pushes no focus scope. Step 1 confirms that before the comment says it.

- [ ] **Step 1: Confirm why OpenDrawer marks the window**

Temporarily delete line 100 of `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs` (`        window.IsVisualNode = true;`, inside `OpenDrawer`) and run `tools/test.sh --project win32ui DialogKeyScopeTests`.
Expected: at least one of the three drawer tests (`InsideAnOpenDrawer_AnUnclaimedEnterStopsAtTheDrawer`, `InsideAnOpenDrawer_EscapeClosesIt_AndNeverReachesTheWindow`, `InsideANonDismissibleDrawer_EscapeStopsAtTheDrawer`) FAILS (the key reaches the window, or the drawer stays open). Restore the line (`git checkout -- tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs` if this task has not yet edited the file).
If all three PASS without the line, the line is dead: delete it in Step 2 instead of commenting it, and say so in the report.

- [ ] **Step 2: Make the edits**

In `tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`, in `OpenDrawer`, replace the line `        window.IsVisualNode = true;` with:

```csharp
        // Opening re-attaches the drawer (Detach, then Add) and Detach clears its visual-node flag, so the re-Add keeps
        // OwnerWindow, and with it the focus scope the drawer pushes, only because the window is a visual node.
        window.IsVisualNode = true;
```

In `src/Darkraise.Win32UI/Controls/TextBox.cs`, replace lines 597-600:

```csharp
    /// <summary>Whether the WM_CHAR carriage return paired with an Enter key-down is dropped.</summary>
    // Keep the Submitted fallback: a box with a Submitted handler must drop the carriage return even when no
    // swallow is pending, because a handler that runs a nested message loop can let a key-down on this EDIT
    // clear the pending swallow before this character arrives.
```

with:

```csharp
    // Keep the Submitted fallback: a box with a Submitted handler must drop the carriage return even when no
    // swallow is pending, because a handler that runs a nested message loop can let a key-down on this EDIT
    // clear the pending swallow before this character arrives.
    /// <summary>Whether the WM_CHAR carriage return paired with an Enter key-down is dropped.</summary>
```

In `tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs`, replace the whole method `Open` (lines 59-70) with:

```csharp
    private static Host Open(params CommandPaletteItem[] items) => OpenWith(new StaticSource(items));

    private static Host OpenWith(StaticSource source, params ICommandPaletteSource[] extraSources)
    {
        var window = new Window { IsVisualNode = true };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var palette = new CommandPalette { PostToUi = action => action() };
        palette.Sources.Add(source);
        foreach (var extra in extraSources)
            palette.Sources.Add(extra);
        palette.Open(window);
        palette.OverlayForTest!.ArrangeOverride(new Rectangle(0, 0, 1000, 700));
        return new Host(palette, window, router, source);
    }
```

and replace the whole method `ThePlaceholderFollowsTheActiveSource` with:

```csharp
    [Fact]
    public void ThePlaceholderFollowsTheActiveSource()
    {
        var host = OpenWith(new StaticSource(Items("Save")), new PrefixedSource());
        var overlay = host.Overlay;

        Assert.Equal("Type a command", overlay.Search.Placeholder);
        Assert.Same(overlay.Search, host.Router.FocusedControl);
        Assert.True(overlay.Search.PlaceholderVisible);

        Type(overlay, ">");
        Assert.Equal("Search files", overlay.Search.Placeholder);

        Type(overlay, "");
        Assert.Equal("Type a command", overlay.Search.Placeholder);
    }
```

In `tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs`, give each of the three `TallContentDialog` call sites a disposed local. In `AutoHeight_GrowsPastSixHundred_WhenTheWindowAllows`, replace `var card = TallContentDialog().CardRectForTests(new Rectangle(0, 0, 1200, 1100));` with:

```csharp
        using var dialog = TallContentDialog();
        var card = dialog.CardRectForTests(new Rectangle(0, 0, 1200, 1100));
```

In `AutoHeight_StillFitsInsideTheWindow`, replace `var card = TallContentDialog().CardRectForTests(bounds);` with:

```csharp
        using var dialog = TallContentDialog();
        var card = dialog.CardRectForTests(bounds);
```

In `MaxAutoHeight_StillCapsWhenSet`, replace `var card = TallContentDialog(maxAuto: 500).CardRectForTests(new Rectangle(0, 0, 1200, 1100));` with:

```csharp
        using var dialog = TallContentDialog(maxAuto: 500);
        var card = dialog.CardRectForTests(new Rectangle(0, 0, 1200, 1100));
```

- [ ] **Step 3: Format**

Run: `csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs`

- [ ] **Step 4: Run the touched classes**

Run: `tools/test.sh --project win32ui CommandPaletteTests`, `tools/test.sh --project win32ui ModalDialogTests`, `tools/test.sh --project win32ui DialogKeyScopeTests` and `tools/test.sh --project win32ui TextBoxEnterForwardingTests`
Expected: PASS, the same test counts as before the edit. Then `tools/warnings.sh win32ui Controls/TextBox.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/CommandPaletteTests.cs tests/Darkraise.Win32UI.Tests/ModalDialogTests.cs tests/Darkraise.Win32UI.Tests/DialogKeyScopeTests.cs
git commit -m "refactor(tests): tidy palette helper and comments"
```

### Task 38: NodeGraph hands out its selection read-only

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs:1-11` (a using, `SelectedNodes`, `SelectedEdges`)
- Test: `tests/Darkraise.Win32UI.Tests/NodeGraphSelectionTests.cs` (append before the class's closing brace)

**Interfaces:**
- Consumes: nothing
- Produces: nothing

**Items:** 30

**Triage:** `CR-30`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 0 - risk 1 = 1

The same loophole as Task 10, on `NodeGraph`: `SelectedNodes` and `SelectedEdges` are the internal `List<GraphNode>` and `List<GraphEdge>` typed as read-only lists, so a caller can cast them back and add or remove items behind the graph's back (the `Selected` flags and every selection invariant `SelectNode` keeps would then disagree with the lists). Cached `ReadOnlyCollection` wrappers are handed out instead: live, so a consumer that kept the reference (the demo's properties panel reads `SelectedNodes[0]`) sees what it saw before, and allocated once. Internal code keeps using the lists.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/NodeGraphSelectionTests.cs`, add directly before the class's closing brace:

```csharp

    [Fact]
    public void TheSelectionIsHandedOutReadOnly_AndStaysLive()
    {
        var graph = ThreeNodes();
        var nodes = graph.SelectedNodes;
        var edges = graph.SelectedEdges;

        graph.SelectNode(graph.Nodes["a"]);

        Assert.True(((ICollection<GraphNode>)nodes).IsReadOnly);
        Assert.True(((ICollection<GraphEdge>)edges).IsReadOnly);
        Assert.Equal(new[] { graph.Nodes["a"] }, nodes); // the reference taken before the change sees it
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui NodeGraphSelectionTests`

Expected: FAIL on the first assertion: `nodes` is the internal `List<GraphNode>`, whose `ICollection<T>.IsReadOnly` is false.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs`, add `using System.Collections.ObjectModel;` as the first line of the file (above `namespace`), and replace:

```csharp
    public IReadOnlyList<GraphNode> SelectedNodes => _selectedNodes;

    public IReadOnlyList<GraphEdge> SelectedEdges => _selectedEdges;
```

with:

```csharp
    // Live read-only views: the lists themselves would let a caller cast them back and change the selection behind
    // the graph's back.
    private ReadOnlyCollection<GraphNode>? _selectedNodesView;
    private ReadOnlyCollection<GraphEdge>? _selectedEdgesView;

    public IReadOnlyList<GraphNode> SelectedNodes => _selectedNodesView ??= _selectedNodes.AsReadOnly();

    public IReadOnlyList<GraphEdge> SelectedEdges => _selectedEdgesView ??= _selectedEdges.AsReadOnly();
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui NodeGraph` (every NodeGraph class).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/NodeGraph/NodeGraph.Selection.cs` reports no warning, and `tools/build.sh samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj` reports no error (the demo's node-graph editor reads `SelectedNodes`).

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs tests/Darkraise.Win32UI.Tests/NodeGraphSelectionTests.cs
git add src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs tests/Darkraise.Win32UI.Tests/NodeGraphSelectionTests.cs
git commit -m "fix(nodegraph): hand out the selection read-only"
```

### Task 39: A ListBox right-click in the side Padding targets no row

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/ListBox.cs:641` (`OnMouseDown`, the `contextIndex` line)
- Test: `tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs` (after Task 29's `AHoverOrAClickInTheSidePadding_HitsNoRow`)

**Interfaces:**
- Consumes: nothing (Task 29 fixed the hover and left-click half in `OnMouseMove`; this is the right-click half)
- Produces: nothing

**Items:** 31

**Triage:** `CR-31`

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 1 = 2

The right-click branch of `ListBox.OnMouseDown` targets `ItemIndexAt(y)` alone, so a right press in the left or right Padding (or the border) selects the row at that height and opens its item menu. Under the plan's press rule a row is picked only on its painted geometry, so a right press beside the rows is a right press on no row: the empty-area menu answers it, as it does below the last row.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs`, add directly after `AHoverOrAClickInTheSidePadding_HitsNoRow`:

```csharp

    [Fact]
    public void ARightClickInTheSidePadding_TargetsNoRow()
    {
        // Padding left 30, right 10 inside a 1px border: the rows span x 31..188.
        var list = MakeList(new Padding(30, 24, 10, 6), items: 3, height: 200);
        var fill = PaintedSelection(list);
        int rowOneY = (int)(fill.Y + fill.H / 2f);
        int? itemHook = null;
        bool emptyHook = false;
        list.ItemContextMenu = i =>
        {
            itemHook = i;
            return null;
        };
        list.EmptyAreaContextMenu = () =>
        {
            emptyHook = true;
            return null;
        };

        list.OnMouseDown(MouseButton.Right, 10, rowOneY);

        Assert.Null(itemHook);
        Assert.True(emptyHook);
        Assert.Equal(-1, list.LastContextIndexForTest);

        // Positive control: the painted row itself still takes the right-click.
        list.OnMouseDown(MouseButton.Right, (int)(fill.X + fill.W / 2f), rowOneY);
        Assert.Equal(1, itemHook);
    }
```

- [ ] **Step 2: Run the test and watch it fail**

Run: `tools/test.sh --project win32ui ListBoxPaddingTests`

Expected: FAIL in `ARightClickInTheSidePadding_TargetsNoRow` only, on `Assert.Null(itemHook)`: actual 1, because `ItemIndexAt(rowOneY)` ignores x. If `ListBoxPaddingTests` lacks `using Darkraise.Win32UI.Core;` for `MouseButton`, add it; that is not the failure meant here.

- [ ] **Step 3: Implement**

In `src/Darkraise.Win32UI/Controls/ListBox.cs`, in the right-button branch of `OnMouseDown`, replace:

```csharp
            int contextIndex = ItemIndexAt(y);
```

with:

```csharp
            // The rows are painted inside the content box, so a right press in the side Padding or the border lands
            // on no row, as the hover reads it, and the empty-area menu answers it.
            var box = LocalContentBox();
            int contextIndex = x >= box.X && x < box.X + box.Width ? ItemIndexAt(y) : -1;
```

- [ ] **Step 4: Run the tests and watch them pass**

Run: `tools/test.sh --project win32ui ListBox` (every ListBox class, `ListBoxContextMenuTests` among them).

Expected: PASS, no failures. Then `tools/warnings.sh win32ui Controls/ListBox.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs
git add src/Darkraise.Win32UI/Controls/ListBox.cs tests/Darkraise.Win32UI.Tests/ListBoxPaddingTests.cs
git commit -m "fix(listbox): right-click in Padding hits no row"
```

### Task 40: Pin the 2,000-item acceptance and the open budget

**Files:**
- Test: `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs` (append)
- Test: `tests/Darkraise.Win32UI.Tests/MenuPopupTimingTests.cs` (new)
- Modify, only if the budget fails (Step 4): `src/Darkraise.Win32UI/Controls/MenuRendering.cs:55-85` (`ContentWidth`)

**Interfaces:**
- Consumes: C4 (Task 3), C5 (Task 5)
- Produces: nothing

**Items:** 6

**Triage:** `XP-151`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

The spec's acceptance: a 2,000-item ContextMenu opens without visible delay, and every row is reachable by wheel and keys. Two tests pin reachability over the whole list (a separator every fifty rows, so the heights vary); they pass on arrival, so each is shown red against a deliberate fault. The opening cost (sizing plus the first painted frame) is gated at 100 ms the way `FrameAnalysisTimingTests` gates spec section 8's budget: `Category=Timing`, skipped in Debug, alone in a `DisableParallelization` collection. Its remedy is decided here: the cost that grows with the menu is `MenuRendering.ContentWidth`, one DirectWrite layout per label, and a layout's width is its widest line, so the labels without a shortcut are measured as one layout per sub-arrow group, which gives the same width.

- [ ] **Step 1: Write the reachability tests**

In `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs`, add directly before the class's closing brace:

```csharp

    // ── Acceptance: a 2,000-item menu (spec 10.1) ──

    /// <summary>"Item 1" to "Item 2000" with a separator before every fiftieth-plus-one, so the row heights vary.</summary>
    internal static List<MenuItem> TwoThousand()
    {
        var items = new List<MenuItem>();
        for (int i = 1; i <= 2000; i++)
        {
            if (i > 1 && i % 50 == 1)
                items.Add(MenuItem.Separator());
            items.Add(Leaf($"Item {i}"));
        }
        return items;
    }

    [Fact]
    public void EveryRowOfATwoThousandItemMenu_IsReachableByTheKeys()
    {
        var items = TwoThousand();
        var popup = new MenuPopup(items, onDismiss: null);
        var (_, height) = popup.LayOutForTest(800);
        var reached = new HashSet<int>();

        for (int press = 0; press < 2000; press++)
        {
            popup.HandleNavigationKeyForTest(VirtualKeys.Down);
            int row = popup.HighlightedIndexForTest;
            reached.Add(row);
            AssertRowShows(popup, row, height);
        }

        Assert.Equal(items.Count(i => !i.IsSeparator), reached.Count);
    }

    [Fact]
    public void TheWheelReachesTheLastRowOfATwoThousandItemMenu()
    {
        var items = TwoThousand();
        var popup = new MenuPopup(items, onDismiss: null);
        var (_, height) = popup.LayOutForTest(800);

        int previous = -1;
        while (popup.ScrollOffsetForTest != previous)
        {
            previous = popup.ScrollOffsetForTest;
            popup.RouteWheel(-120, horizontal: false, 0, 0);
        }

        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
        Assert.Equal(items.Count - 1, popup.IndexFromYForTest(height - 2)); // the last row sits on the bottom border
    }
```

Create `tests/Darkraise.Win32UI.Tests/MenuPopupTimingTests.cs`:

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MenuPopupTimingCollectionDefinition
{
    public const string Name = "MenuPopupTiming";
}

/// <summary>
/// Spec 10.1's acceptance, a 2,000-item ContextMenu opens without visible delay, as a budget on what opening costs
/// before the window appears: sizing the popup and painting its first frame. It runs alone, because next to the
/// parallel classes it would measure the machine's load (closeout spec section 8), and only in Release. The collection
/// runs nothing beside it, so initializing the theme here races no other class.
/// </summary>
[Collection(MenuPopupTimingCollectionDefinition.Name)]
public sealed class MenuPopupTimingTests
{
    // About the delay a person starts to notice between a right-click and the menu.
    private const int BudgetMs = 100;

    private static bool IsDebugBuild =>
        typeof(MenuPopup).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    [Fact]
    [Trait("Category", "Timing")]
    public void ATwoThousandItemMenu_SizesAndPaintsAFrameWithinBudget()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "The 100 ms budget is measured in Release: run tools/test.sh --project win32ui -c Release MenuPopupTiming"
        );
        ThemeManager.Initialize();
        var items = MenuPopupScrollTests.TwoThousand();
        SizeAndPaint(items); // warm-up: JIT and the DirectWrite text-format cache

        var best = TimeSpan.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            long start = Stopwatch.GetTimestamp();
            SizeAndPaint(items);
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (elapsed < best)
                best = elapsed;
        }

        Assert.True(
            best <= TimeSpan.FromMilliseconds(BudgetMs),
            $"the best of three openings took {best.TotalMilliseconds:F1} ms to size and paint a frame"
        );
    }

    private static void SizeAndPaint(List<MenuItem> items)
    {
        var popup = new MenuPopup(items, onDismiss: null);
        var (width, height) = popup.LayOutForTest(1000);
        popup.OnPaintContent(new RecordingDrawingContext(), new Layout.Rectangle(0, 0, width, height));
    }
}
```

- [ ] **Step 2: Run the reachability tests, then show each red against its fault**

Run: `tools/test.sh --project win32ui MenuPopupScrollTests`

Expected: PASS (Tasks 3 to 6 built the behaviour). Then the faults, one at a time, each reverted before the next:

1. In `MenuPopup.UpdateHighlight`, delete the line `ScrollIntoView(idx);`. Run the same command: `EveryRowOfATwoThousandItemMenu_IsReachableByTheKeys` fails on its `AssertRowShows` message (a row below the viewport). Restore the line.
2. In `MenuPopup.ScrollByWheel`, replace `return SetScrollOffset(_scrollOffset - amount);` with `return false;`. Run the same command: `TheWheelReachesTheLastRowOfATwoThousandItemMenu` fails (expected `MaxScroll`, actual 0). Restore the line.

Quote both failing lines in the report. `git diff -- src` then prints nothing.

- [ ] **Step 3: Run the budget in Release**

Run: `tools/test.sh --project win32ui -c Release MenuPopupTiming`, then `tools/test.sh --project win32ui MenuPopupTiming` (Debug).

Expected: Release PASS with the measured time in the test output; Debug reports the test skipped with the Release message. If Release passes, skip Step 4.

- [ ] **Step 4: Only if the Release budget fails, measure the labels in groups**

In `tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs`, add directly after `TheWheelReachesTheLastRowOfATwoThousandItemMenu`:

```csharp

    [Fact]
    public void ContentWidth_IsTheWidestRowMeasuredAlone()
    {
        var items = new List<MenuItem>
        {
            Leaf("Open"),
            Leaf("A considerably longer label than the rest"),
            MenuItem.Separator(),
            new() { Text = "Export", ShortcutText = "Ctrl+Shift+E" },
            Leaf(""),
        };
        var parent = Leaf("A parent row with a sub-arrow, almost as long");
        parent.Children.Add(Leaf("child"));
        items.Add(parent);

        int expected = MenuRendering.MinItemWidth;
        foreach (var item in items.Where(i => !i.IsSeparator))
        {
            int w =
                MenuRendering.IconAreaWidth
                + MenuRendering.ItemPaddingH
                + (int)ThemeRenderer.MeasureText(item.Text).Width
                + MenuRendering.ItemPaddingH;
            if (!string.IsNullOrEmpty(item.ShortcutText))
                w += MenuRendering.ShortcutPadding + (int)ThemeRenderer.MeasureText(item.ShortcutText, ThemeManager.Current.FontSizeSm).Width;
            if (item.HasChildren)
                w += 16;
            expected = Math.Max(expected, w + MenuRendering.ItemPaddingH);
        }

        Assert.Equal(expected, MenuRendering.ContentWidth(items, null));
    }
```

(add `using Darkraise.Win32UI.Graphics;` to the file's usings for `ThemeRenderer`). Run `tools/test.sh --project win32ui MenuPopupScrollTests`: it passes against the current per-item code, which it describes. Then in `src/Darkraise.Win32UI/Controls/MenuRendering.cs`, add `using System.Text;` to the usings and replace `ContentWidth` (its doc comment stays) with:

```csharp
    public static int ContentWidth(IReadOnlyList<MenuItem> items, IDrawingContext? measureContext)
    {
        int width = MinItemWidth;
        // A text layout's width is its widest line, so the labels without a shortcut are measured as one layout per
        // sub-arrow group, not one each: a 2,000-item menu would otherwise build 2,000 layouts before it can open.
        var plain = new StringBuilder();
        var parents = new StringBuilder();
        foreach (var item in items)
        {
            if (item.IsSeparator)
                continue;

            if (string.IsNullOrEmpty(item.ShortcutText))
            {
                var group = item.HasChildren ? parents : plain;
                if (group.Length > 0)
                    group.Append('\n');
                group.Append(item.Text);
                continue;
            }

            var (textW, _) = measureContext is not null
                ? ThemeRenderer.MeasureText(measureContext, item.Text)
                : ThemeRenderer.MeasureText(item.Text);
            var (shortW, _) = measureContext is not null
                ? ThemeRenderer.MeasureText(measureContext, item.ShortcutText, Tokens.FontSizeSm)
                : ThemeRenderer.MeasureText(item.ShortcutText, Tokens.FontSizeSm);
            int itemWidth = IconAreaWidth + ItemPaddingH + (int)textW + ItemPaddingH + ShortcutPadding + (int)shortW;
            if (item.HasChildren)
                itemWidth += 16; // sub-arrow
            width = Math.Max(width, itemWidth + ItemPaddingH);
        }

        width = Math.Max(width, GroupWidth(plain, arrow: 0, measureContext));
        width = Math.Max(width, GroupWidth(parents, arrow: 16, measureContext));
        return width;
    }

    private static int GroupWidth(StringBuilder labels, int arrow, IDrawingContext? measureContext)
    {
        if (labels.Length == 0)
            return 0;
        string text = labels.ToString();
        var (textW, _) = measureContext is not null
            ? ThemeRenderer.MeasureText(measureContext, text)
            : ThemeRenderer.MeasureText(text);
        return IconAreaWidth + ItemPaddingH + (int)textW + ItemPaddingH + arrow + ItemPaddingH;
    }
```

Run `tools/test.sh --project win32ui Menu` (every menu class, `ContentWidth_IsTheWidestRowMeasuredAlone` and `MenuRenderingEllipsisTests` among them) and `tools/test.sh --project win32ui -c Release MenuPopupTiming`: PASS. If the budget still fails, report both measured times and stop: the remaining cost is not the labels. `tools/warnings.sh win32ui Controls/MenuRendering.cs` reports no warning.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs tests/Darkraise.Win32UI.Tests/MenuPopupTimingTests.cs $(git diff --name-only -- src/Darkraise.Win32UI/Controls/MenuRendering.cs)
git add tests/Darkraise.Win32UI.Tests/MenuPopupScrollTests.cs tests/Darkraise.Win32UI.Tests/MenuPopupTimingTests.cs $(git diff --name-only -- src/Darkraise.Win32UI/Controls/MenuRendering.cs)
git commit -m "test(menu): pin 2,000-item reach and open budget"
```

### Task 41: Close the plan 6 register rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-18-framework-closeout.md` (rows 6, 11, 22, 23, 24, 25, 30, 31)
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (row 151)
- Modify: `docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md` (66 lines, each named in the script)
- Create (git-ignored, not committed): `.superpowers/tmp/plan6-close.sh`, `.superpowers/tmp/plan6-items.tsv`, `.superpowers/tmp/plan6-commits.txt`

**Interfaces:**
- Consumes: every earlier task's `**Triage:**` line and its commit subject (C8); the probe and live-check records (C7); closeout plan 4's live-check record and Task 7's owed-check record (C9)
- Produces: nothing

**Items:** 6, 22, 23, 24, 25, 30, 31

**Triage:** none (register close-out: spec section 13; closeout register rows 6, 11, 22 to 25, 30 and 31)

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 2 - spec 0 - coupling 1 - risk 0 = 3

How the commits are found: the script reads this plan file (the one file under `docs/superpowers/plans/` whose first line starts `# Closeout plan 6`), takes each task's `**Triage:**` line and its `git commit -m "<subject>"` line, and looks the subject up in `git log --format='%h %s' master..HEAD`. Each item ID is matched to the commit of the task whose `**Triage:**` line names it. Before it writes anything it checks that every item with code has a commit, and stops if one has none. Items closed without code carry their ruling text in the script, written from the code read on 2026-10-19. The probe (Task 1) and the live check (Task 7) are written from their record files. Each owed live check (C9) and the parked finding that names it gets the outcome closeout plan 4 recorded in `docs/superpowers/notes/2026-10-19-closeout-live-checks.md`, else the outcome Task 7 recorded in `.superpowers/tmp/menus-owed-checks.txt`; a check neither record holds, or one recorded as not run, is written as `done — closed by owner ruling 2026-10-19 without a live check`, with its reason. The script stops with a clear message if the register script is not at the path it names.

- [ ] **Step 1: Write the close-out script**

Create `.superpowers/tmp/plan6-close.sh` with exactly this content (the quoted heredoc delimiter keeps every `$` literal until the script runs):

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan6-close.sh <<'SCRIPT'
#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
[ -f "$REG" ] || { echo "register script not found at $REG: find the installed dr-superpowers scripts/register and set REG to it" >&2; exit 1; }
# grep, not rg: in Git Bash rg is only a shell function, which a script cannot see.
PLAN=$(grep -l '^# Closeout plan 6' docs/superpowers/plans/*.md)
[ "$(printf '%s\n' "$PLAN" | wc -l)" -eq 1 ] || { echo "expected one plan file, got: $PLAN" >&2; exit 1; }
D=$(date +%F)
MAP=.superpowers/tmp/plan6-items.tsv
COMMITS=.superpowers/tmp/plan6-commits.txt
NOTE=docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md
CLOSEOUT=docs/superpowers/registers/2026-10-18-framework-closeout.md
XPREG=docs/superpowers/registers/2026-10-09-cross-platform.md

# 1. Item ID -> commit of the task whose **Triage:** line names it.
git log --format='%h %s' master..HEAD > "$COMMITS"
: > "$MAP"
items=""
while IFS= read -r line; do
  line=${line%$'\r'}
  case "$line" in
    '### Task '*) items="" ;;
    '**Triage:**'*) items=$(grep -oE '[A-Z]+(-[A-Za-z0-9]+)+' <<<"$line" | tr '\n' ' ' || true) ;;
    *'git commit -m "'*)
      subject=${line#*git commit -m \"}
      subject=${subject%%\"*}
      hash=$(awk -v s="$subject" 'substr($0, index($0, " ") + 1) == s { print $1; exit }' "$COMMITS")
      for id in $items; do printf '%s\t%s\n' "$id" "${hash:-MISSING}" >> "$MAP"; done
      ;;
  esac
done < "$PLAN"

# h ID [ID...]: the commits of the tasks naming any of these IDs, comma-separated.
h() { awk -F'\t' -v ids=" $* " 'index(ids, " " $1 " ") && !seen[$2]++ { out = out (out == "" ? "" : ", ") $2 } END { print out }' "$MAP"; }

# 2. Every item with code must have a commit; stop before writing anything otherwise.
missing=0
for id in XP-151 CR-22 CR-23 CR-24 CR-30 CR-31 CW-T25-1 CW-T02-1 CW-T03-1 CW-T04-1 CW-T04-2 CW-T05-1 CW-T05-2 CW-T06-1 CW-T06-2 CW-T06-3 CW-T08-2 CW-T09-1 CW-T10-1 CW-T12-1 CW-T13-1 CW-T14-1 CW-T14-3 CW-T15-1 CW-T15-2 CW-T16-1 CW-T17-1 CW-T17-2 CW-T17-3 CW-T19-1 CW-T19-2 CW-T20-1 CW-T20-2 CW-T21-2 CW-T22-1 CW-T27-1 CW-T24-1 CW-T25-2 CW-T28-1 CW-T26-1 CW-T30-1 CW-T32-1 CW-T47-2 CW-T33-2 CW-T36-1 CW-T36-2 CW-T34-2 CW-T37-1 CW-T44-1 CW-T46-1 CW-T46-3 CW-T34-1 CW-T41-1 CW-T42-1 CW-T37-2; do
  got=$(h "$id")
  case "$got" in ""|*MISSING*) echo "no commit for: $id (got '$got')" >&2; missing=1 ;; esac
done
[ "$missing" -eq 0 ] || exit 1
if grep -q 'by closeout plan 6' "$NOTE"; then echo "the followups note already carries plan 6 closings" >&2; exit 1; fi

# The probe and live-check records (Tasks 1 and 7); characters that would break a register cell are dropped.
clean() { tr -d '|"$`\\' | tr '\n' ' ' | sed 's/ *$//'; }
PROBE=$( (cat .superpowers/tmp/menus-wheel-probe.txt 2>/dev/null || echo "not run: no probe record was written") | clean)
LIVE=$( (cat .superpowers/tmp/menus-live-check.txt 2>/dev/null || echo "not run: no live-check record was written") | clean)
case "$LIVE" in
  "not run:"*) LIVE_NOTE="done — closed by owner ruling 2026-10-19 without a live check (${LIVE#not run: })" ;;
  *) LIVE_NOTE="$LIVE" ;;
esac

# The owed live checks (C9): closeout plan 4's record first, then this plan's Task 7 session, else the owner ruling.
REC=docs/superpowers/notes/2026-10-19-closeout-live-checks.md
OWN=.superpowers/tmp/menus-owed-checks.txt
owed() {
  local line
  line=$(grep -m1 -F -- "$1" "$REC" 2>/dev/null || true)
  if [ -n "$line" ]; then printf 'closeout plan 4 recorded it: %s' "$(printf '%s' "$line" | clean)"; return; fi
  line=$(grep -m1 -F -- "$1 " "$OWN" 2>/dev/null || true)
  case "$line" in
    "$1 seen"*) printf 'checked in closeout plan 6 Task 7: %s' "$(printf '%s' "${line#"$1 "}" | clean)" ;;
    "$1 not run: "*) printf 'done — closed by owner ruling 2026-10-19 without a live check (%s)' "$(printf '%s' "${line#"$1 not run: "}" | clean)" ;;
    *) printf 'done — closed by owner ruling 2026-10-19 without a live check (neither %s nor %s holds a line for it)' "$REC" "$OWN" ;;
  esac
}

# 3. The followups note: append to the end of each named line.
append() {
  local hits
  hits=$(awk -v p="$1" '{ sub(/\r$/, "") } index($0, p) == 1' "$NOTE" | wc -l)
  [ "$hits" -eq 1 ] || { echo "line prefix matched $hits lines: $1" >&2; exit 1; }
  awk -v p="$1" -v s="$2" '{ sub(/\r$/, "") } index($0, p) == 1 { sub(/ +$/, ""); $0 = $0 s } { print }' "$NOTE" > "$NOTE.tmp"
  mv "$NOTE.tmp" "$NOTE"
}
C=" — **Closed $D** by closeout plan 6:"
append "- Task 1: NumberInput.cs ArrangeOverride" "$C CW-T01-1 was already fixed in the closeout plan 2 final-review fix wave (11de31b9)."
append "- Task 2: CollapsibleSummaryTests" "$C CW-T02-1 a summary control that starts hit-test transparent gets the flag back ($(h CW-T02-1))."
append "- Task 3: OnThemeChanged override in RichTip" "$C CW-T03-1 a theme change without an open re-reads the insets ($(h CW-T03-1)); CW-T03-2 closed: The weight is pinned. RichTip.ApplyTokens is the only place the title weight is set, it runs in the RichTip constructor, and RichTooltipTests.TheLayoutIsTitleWithShortcutChip_ThenDescription_ThenIllustration asserts title.FontWeight equals FontWeightBold right after Attach, so dropping the weight line from ApplyTokens turns that test red. A re-read on open or theme change cannot be shown to differ, because ThemeTokens.FontWeightBold is the constant 600 in every theme (ThemeManager.cs)."
append "- Task 4: TextBox.cs Tab branch" "$C CW-T04-1 the Tab branch reads Shift once and CW-T04-2 an editor that yields Tab but keeps Shift+Tab is pinned ($(h CW-T04-1 CW-T04-2))."
append "- Task 5: UniformGridLayoutTests" "$C CW-T05-1 the height-axis cap and CW-T05-2 an explicit size with a Margin are pinned ($(h CW-T05-1 CW-T05-2))."
append "- Task 6: FilterChipGroupTests" "$C CW-T06-1, CW-T06-2 and CW-T06-3 are pinned ($(h CW-T06-1 CW-T06-2 CW-T06-3)); CW-T06-4 closed: Harmless and the right state. A disabled chip that stays Focusable in multi selection is never reached: Tab traversal (FocusManager.CollectFocusable) skips any control that is not Enabled, InputRouter.HandleMouseDown returns before focusing a disabled target, and FilterChipGroup.OnKeyDown steps over disabled chips. Leaving Focusable true means a re-enabled chip is a tab stop again with no recompute."
append "- Task 7: Slider.cs PaintStopsHairline" "$C CW-T07-1 closed: No size reaches it. Slider.PaintStopsHairline rings the track 1 px outside its bounds, but the track is inset along its length by ThumbInset (the thumb radius plus half its stroke) and centred across a cross extent the 16 px thumb also needs, so any explicit Width or Height small enough to clip the 1 px ring has already clipped the thumb itself."
append "- Task 8: OverlayCloseNowTests has unused" "$C CW-T08-1 closed: VkEscape is used by Popover_CloseNow_TakesItselfOffItsWindowsEscStack and WindowDestroy_ClosesEveryOpenOverlayAtOnce_NewestFirst_AndEmptiesTheEscStack (Task 9 added them), and using System, using System.Collections.Generic and using Xunit only repeat the test project's implicit and global usings (Darkraise.Win32UI.Tests.csproj ImplicitUsings and Using Include Xunit), as in 28 other test files; removing them from one file is churn, and no analyzer in the build reports them; CW-T08-2 the explicit Teardown in MenuPopup.CloseNow is pinned ($(h CW-T08-2)); CW-T08-3 closed: A second CloseNow on a disposed MenuPopup is unreachable. InputRouter.CloseOverlaysNow empties the stack before it walks a snapshot, so a root is closed at once exactly once, and a submenu is reached only through its parent's CloseNow, which nulls _subPopup before the call. A second call would still be harmless, because Control.Dispose returns early once disposed and DestroyHandle returns early without a created window."
append "- Task 9: the Popover Esc-stack test" "$C CW-T09-1 the test asserts its precondition ($(h CW-T09-1)); CW-T09-2 closed: The branch runs only with a live popup window (a non-zero Handle, a Direct2D manager or a leave animation in flight), which no test may create (CLAUDE.md: no real popup HWND outside the AutomationWindows collection). Its body is the same Teardown that OnDisposing and DismissForScaleChange run under the same guard, and the Alt+F4 live check owed to closeout plan 4 (parked item CW-P-T10) drives it; CW-T09-3 closed: Confirmed: nothing ticks a Tooltip shim after WM_DESTROY. Window.HandleMessage runs TeardownWindowResources before InputRouter.CloseOverlaysNow, and that calls FrameScheduler.ForceStop, which kills the frame timer and clears every continuous registration (the hover-tick shim included), then sets FrameScheduler to null. The shim keeps only a reference to the destroyed window until the Tooltip is collected."
append "- Task 10: CloseOverlaysNow stops" "$C CW-T10-1 closing the overlays before disposing the content is pinned ($(h CW-T10-1)); CW-T10-2 closed: InputRouter.CloseOverlaysNow walks a snapshot taken before it empties the stack, so an overlay that pops itself or another overlay while closing changes nothing the walk reads. A self-popping overlay is already exercised: Popover.CloseNow reaches LogicalClose, whose PopOverlayRegistration pops the popover, and WindowDestroy_ClosesEveryOpenOverlayAtOnce_NewestFirst_AndEmptiesTheEscStack drives that popover through the walk between two other overlays."
append "- Task 11: landedOutside" "$C CW-T11-1 closed: By design: Contract C2 reads hit != target, and its only readers (PresetThumbnailTile, AdjustmentsPanelView.AdjustmentTile, ToolRailView.RailButton) paint their own content and host no hit-visible child, so a release on any of them is never over a child of theirs. A future reader with hit-visible children would test ancestry instead of identity; CW-T11-2 closed: Every reader reads ReleaseLandedOutside once, as the first test in its right-button branch and before it raises its event, so a nested release delivered to the same control from inside a handler (a modal loop) resets the flag only after the outer read. Saving and restoring the flag in DispatchMouseUp would change nothing observable."
append "- Task 12: the Adjustments and ToolRail" "$C CW-T12-1 both tests gained a positive control ($(h CW-T12-1))."
append "- Task 13: LocalContentBox clamp" "$C CW-T13-1 the clamp is pinned ($(h CW-T13-1)); CW-T13-2 closed: The two differ only when border plus Padding exceed the control's size, where VisualTreeRenderer.ComputeContentArea yields a negative extent and LocalContentBox clamps it to zero. Both boxes are empty, nothing paints in either and no press can land in either, so the difference cannot be seen; CW-T13-3 closed: Contract-mandated: LocalContentBox mirrors ComputeContentArea, which does not clamp the origin either, so a negative Padding moves the painted box and the hit box together. Clamping only one of them would make presses miss what is painted (Contract C1 of closeout plan 2)."
append "- Task 14: AvatarGroup MeasureOverride" "$C CW-T14-1 the doc describes the inset measure ($(h CW-T14-1)); CW-T14-2 closed: The +N overflow disc is an ordinary entry of _slots and goes through the same SlotBounds and LocalContentBox calls in AvatarGroup.AvatarAt, OnPaintContent and PerformLayout as every other disc, so Padding_APressOnThePaintedRightmostDisc_HitsIt_AndArrangeFollows already pins its geometry under Padding; no fault can move the overflow disc alone, so a second test would add no detection; CW-T14-3 the left and top hit edges are pinned ($(h CW-T14-3))."
append "- Task 15: no test for the localX" "$C CW-T15-1 the left-padding guard is pinned and CW-T15-2 is fixed, the hover reads the painted cell row ($(h CW-T15-1 CW-T15-2))."
append "- Task 16: no test for an explicit Width/Height" "$C CW-T16-1 is pinned ($(h CW-T16-1)); CW-T16-2 closed: ToggleSwitch is a single-target control, so under the plan's press rule it takes its whole box, as a CheckBox does: the only value a press can change is the one it shows, and a press in Padding.Top or Padding.Bottom toggling is intended; a y gate would also break ThemeSettingsTests, which presses a switch that was never arranged."
append "- Task 17: pointer in the Padding zone" "$C CW-T17-1 is fixed, a press in the Padding selects nothing, and CW-T17-3 the Padding-plus-border case is pinned ($(h CW-T17-1 CW-T17-3)); CW-T17-2 the item measure is skipped under an explicit Width ($(h CW-T17-2))."
append "- Task 18: SegmentedDateTimeField" "$C CW-T18-1 closed: SegmentedDateTimeField.OnMouseDown activates the segment whose column the press lands in, whatever its y, and a press outside every column activates the first empty segment: a press anywhere on the field focuses it and picks a segment, as a TextBox places its caret by column whatever the row (TextBox.CharIndexFromPoint ignores y). A press changes only which segment is active, never a value, so a press in the vertical Padding does no harm; CW-T18-2 closed: SegmentedDateTimeField.OnMouseDown reads only LocalContentBox().X and ignores y (see CW-T18-1), so Padding.Top, Padding.Right and Padding.Bottom cannot move a hit; MouseDown_WithPadding_OnThePaintedSegment_SetsThatSegmentActive pins the one input that can, the left inset."
append "- Task 19: no test for the vertical" "$C CW-T19-1 and CW-T19-2 are pinned ($(h CW-T19-1 CW-T19-2)); CW-T19-3 closed: Padding changed no Slider paint: Slider.OnPaintContent already painted into the renderer's content box, and closeout plan 2 (521b0499) moved only the press mapping and the measure, so there is no visual change to look at; Padding_APressOnThePaintedThumb_LandsOnItsValue reads the painted thumb from a recording context and pins that a press lands on it."
append "- Task 20: overflow AnchorRect" "$C CW-T20-1 and CW-T20-2 are pinned ($(h CW-T20-1 CW-T20-2))."
append "- Task 21: measure test relies" "$C CW-T21-1 closed: The two deltas are the behaviour the measure change owns (Padding adds its own size and the border adds 2 px per axis); an absolute size would pin the editor font metrics and gutter, which density and theme are entitled to move. CodeDisplayPaddingTests.TheMeasureAddsThePaddingAndTheBorderAroundTheContent stands; CW-T21-2 a borderless padded editor is pinned ($(h CW-T21-2))."
append "- Task 22: no test presses inside" "$C CW-T22-1 presses in the Padding band are pinned for ColorSpectrum and HueSlider, AlphaSlider left out because its byte conversion saturates without the clamp, so no fault can show it red ($(h CW-T22-1)); CW-T22-2 closed: A process note on a task report (it quoted counts, not output); nothing in the code or tests to change."
append "- Task 24: hover ignores x" "$C CW-T24-1 is fixed: the side Padding hovers no row, so a click there no longer selects one ($(h CW-T24-1))."
append "- Task 25: measure and resize minimum" "$C CW-T25-1 is fixed through closeout register row 22: the TextBox HWND paint now paints into the content box, so the measure that adds Padding is right ($(h CW-T25-1)); CW-T25-2 the overflow threshold and the scrollbar track under Padding are pinned ($(h CW-T25-2))."
append "- Task 26: no fault check" "$C CW-T26-1 the Max fault check was run and the Max row went red; the task report quotes the line ($(h CW-T26-1))."
append "- Task 27: fault check 1" "$C CW-T27-1 the fault check on the second, value, gradient layer was run and the test went red; the task report quotes the line ($(h CW-T27-1))."
append "- Task 28: clearing the summary" "$C CW-T28-1 the clear is pinned to repaint ($(h CW-T28-1)); CW-T28-2 closed: The literal U+200A hair spaces match the neighbouring Caps test and the production Collapsible.HairSpace constant, which is the literal character by design (ER-T03-3); nothing to change."
append "- Task 29: RichTooltip width assertion" "$C CW-T29-1 closed: The test as a whole goes red under the wrap fault through its height assertion; the width assertion pins a separate contract, that the popup stays at its fixed RichTooltip.Width whether or not the text wraps, so it is meant to pass under that fault; CW-T29-2 closed: The hard-coded 12 and FontSizeSmall + 4 are the Md padding (6, 2) written out on purpose: a test that read KbdCapPainter.Padding would agree with any fault in that table, while the font size is read from the live tokens (KbdCapPainterTests.AnEmptyCapIsThePaddingAroundOneLineOfTheCapFont); CW-T29-3 closed: A process note on the plan 2 fault runs, which named the failing tests without quoting messages; nothing in the code or tests to change."
append "- Task 30: DrawDropIndicator" "$C CW-T30-1 the second copy has been gone since 75ac980d, DrawDropIndicator reads RowBounds, and the indicator width under overflow is pinned ($(h CW-T30-1))."
append "- Task 31: report quotes no fault-check" "$C CW-T31-1 closed: A process note on a task report (the report quoted no fault-check failure messages); nothing in the code or tests to change; CW-T31-2 closed: TheSpinnerTicksOnlyWhileBusyAndNotDense builds an HWND-free Window whose FrameScheduler never starts its timer (FrameScheduler.EnsureTimer runs only when the owner Handle is non-zero), so not disposing it holds no native resource; the same pattern is used by over two hundred other HWND-free test windows in the suite."
append "- Task 32: the degenerate-span theory" "$C CW-T32-1 the three rows are added ($(h CW-T32-1))."
append "- Task 33: the vertical bubble test" "$C CW-T33-1 closed: 8f is the radius of the default Md thumb (RangeSlider.ThumbDiameter is 16 for Md), pinned on purpose: a change to the thumb size is meant to fail this placement test; CW-T33-2 a zero-range press is pinned to grab the low thumb ($(h CW-T33-2)); CW-T33-3 closed: Each PC-21 item maps to its own test in RangeSliderTests: PC-21-3 MinEqualToMaxPinsBothEnds_AndNeverDividesByZero, PC-21-4 StepZeroKeepsUnroundedValues_KeysStepAHundredthOfTheRange_AndDrawsNoTicks, PC-21-5 AMinGapWiderThanTheRangePinsTheBandToTheWholeTrack_AndNeverThrows, PC-21-6 AVerticalTrackPressMapsUpwardFromMin, AVerticalDragMovesTheGrabbedThumbUpward and AVerticalBubbleSitsBesideTheFocusedThumb, PC-21-7 TicksMarkEachInnerStep_InBandOnesInThePrimaryForeground and TicksAreDroppedPastSixtySteps, PC-21-8 InputStateTests.ShiftHeld_StepsARangeSliderThumbTenSteps."
append "- Task 34: ThePlaceholderFollowsTheActiveSource" "$C CW-T34-1 one helper replaces the copy ($(h CW-T34-1)); CW-T34-2 a late failure after Dispose is pinned to leave the Status alone ($(h CW-T34-2))."
append "- Task 36: no boundary tests" "$C CW-T36-1 and CW-T36-2 are pinned ($(h CW-T36-1 CW-T36-2))."
append "- Task 37: InsideANonDismissibleDrawer" "$C CW-T37-1 the test asserts Escape reached the inner probe ($(h CW-T37-1)); CW-T37-2 the line carries its reason, or is gone where its task found it dead ($(h CW-T37-2))."
append "- Task 38: warnings sweep" "$C CW-T38-1 closed: The task ran tools/warnings.sh with the Controls/TextBox prefix only, but the controller's whole-branch warnings sweep at the final review covered every file and closeout plan 2 merged with no new warning; a process note; CW-T38-2 closed: The Ctrl+V character branch of TextBox.SwallowsEditChar reads the system clipboard (TryConsumePaste through CodeClipboard.GetText) and then syncs from the native EDIT, both live resources a headless test must not touch because the clipboard is shared with the desktop session; its decision is a one-line delegation whose interceptor half is pinned by TextBoxSeamTests and TagsInputTests."
append "- Task 39: the culture test" "$C CW-T39-1 closed: Deliberate: the TestCulture helper cannot set a custom NumberFormat.NegativeSign, and a culture with a minus sign that differs from the invariant one is the only way the BindableInt test goes red when either path reads the current culture; CW-T39-2 closed: A process note on a task report (it did not say which assertion each culture fault tripped); nothing in the code or tests to change."
append "- Task 40: the report does not name" "$C CW-T40-1 closed: A process note on a task report (the one skipped test was not named); nothing in the code or tests to change."
append "- Task 41: TextBox.cs three-line" "$C CW-T41-1 the rationale sits above the doc comment ($(h CW-T41-1)); CW-T41-2 closed: A process note on a task report (totals only, no raw command output); nothing in the code or tests to change."
append "- Task 42: ModalDialogTests" "$C CW-T42-1 the three dialogs are disposed ($(h CW-T42-1)); CW-T42-2 closed: A process note on a task report (counts without raw output); nothing in the code or tests to change."
append "- Task 43: report quotes counts" "$C CW-T43-1 closed: A process note on a task report (counts without raw output, the one skipped test unnamed); nothing in the code or tests to change."
append "- Task 44: the guard test" "$C CW-T44-1 an in-place replacement at an unchanged count is pinned ($(h CW-T44-1)); CW-T44-2 closed: Every caller of Breadcrumb.ComputeSlots passes an int width (LocalContentBox().Width, the paint content area width, or the test seam), so a NaN can never reach the cache key; and a NaN would only miss the cache and lay the slots out again, which is correct."
append "- Task 45: report quotes counts" "$C CW-T45-1 closed: A process note on a task report (counts without raw command output); nothing in the code or tests to change."
append "- Task 46: SplitButton Text setter" "$C CW-T46-1 the null tooltip is pinned ($(h CW-T46-1)); CW-T46-2 closed: A process note on a task report (counts without raw output); nothing in the code or tests to change; CW-T46-3 the test waits for the second firing with a 30 s bound instead of counting after a fixed delay ($(h CW-T46-3))."
append "- Task 47: report gives counts" "$C CW-T47-1 closed: A process note on a task report (counts without quoting failing lines); nothing in the code or tests to change; CW-T47-2 closed for the empty query, an empty query never reaches the pre-scan, because FuzzyMatcher.Match returns at m == 0 before it, and EmptyQueryMatchesWithZeroScoreAndNoSpans pins that path; the surrogate-pair half is pinned ($(h CW-T47-2))."
append "- Task 48: editor-redesign row 47" "$C CW-T48-1 was already fixed in the closeout plan 2 final-review fix wave (0dda87e9)."
append "- Task 3: wrapped-title demo hover check" "$C CW-P-T03 takes the outcome of CW-O-T03: $(owed CW-O-T03)."
append "- Task 7: stops-track hairline visual check" "$C CW-P-T07 takes the outcome of CW-O-T07: $(owed CW-O-T07)."
append "- Task 10: Alt+F4 hand check" "$C CW-P-T10 takes the outcome of CW-O-T10: $(owed CW-O-T10)."
append "- Task 17: dark/light capture looked at" "$C CW-P-T17 takes the outcome of CW-O-T17: $(owed CW-O-T17)."
append "- Task 3: Win32UI Demo, " "$C CW-O-T03: $(owed CW-O-T03)."
append "- Task 7: Win32UI Demo, " "$C CW-O-T07: $(owed CW-O-T07)."
append "- Task 25 (when reached)" "$C CW-O-T25a is answered by the Textarea check, CW-O-T25: $(owed CW-O-T25)."
append "- For plan 3 or 5:" "$C CW-O-P35 belongs to closeout plan 3, capture determinism (closeout register row 5)."
append "- Task 10: Win32UI Demo, " "$C CW-O-T10: $(owed CW-O-T10)."
append "- Task 17: Win32UI Demo, " "$C CW-O-T17: $(owed CW-O-T17)."
append "- Task 25: Win32UI Demo, " "$C CW-O-T25: $(owed CW-O-T25)."
append "- Task 21: Win32UI Demo, " "$C CW-O-T21: $(owed CW-O-T21)."
append "- Final review (may stand): UniformGridLayout.AlignInCell" "$C CW-FR-1 closed: May stand as the final review said. Re-measuring inside arrange is the established layout pattern here: StackLayout.Arrange measures every child again inside its own arrange. A child that caches its desired size keys the cache on the offer (Breadcrumb keys its slot cache on the available width), so a different offer recomputes rather than reading a stale size, and the axis AlignInCell keeps is the authored Width or Height, which a control returns whatever the offer."
append "- Final review, fixed in the final-review fix wave" "$C Nothing is open: both items were fixed (ff90f554, 052aae60)."
append "- Task 6: disabled chips still Focusable" "$C CW-D-T06 is CW-T06-4, closed as harmless (see the Task 6 line)."
append "- Task 7: capture.sh cannot reach" "$C CW-D-T07 belongs to closeout plan 3, capture determinism (closeout register row 5)."
append "- Task 9: Tooltip.Close bypass noted" "$C CW-D-T09 is CW-T09-3, closed after confirming nothing ticks the shim after WM_DESTROY (see the Task 9 line)."
append "- Task 46: TimerTests flake under load" "$C CW-D-T46 is CW-T46-3, fixed ($(h CW-T46-3))."
append "- Task 48: rg is only a shell function" "$C CW-D-T48 closed: a Git Bash environment note; the closeout plan 6 close-out script uses grep, so nothing needs exporting."
append "- Final review: Automation.TimerTests" "$C This is CW-T46-3, fixed ($(h CW-T46-3))."

# 4. The closeout register.
note_of() { awk -v r="$2" 'index($0, "| " r " |") == 1 { line = $0; sub(/\r$/, "", line); sub(/^\| /, "", line); sub(/ \|$/, "", line); n = split(line, a, / [|] /); print a[n]; exit }' "$1"; }
bash "$REG" set "$CLOSEOUT" 6 done --assigned "$PLAN" --note "closeout plan 6 ($PLAN), closed $D: a MenuPopup taller than the work area caps at it and scrolls; rows are located by a prefix sum, only visible rows are painted and hit-tested, the scroll offset reaches IndexFromY, ItemYFromIndex and the submenu anchor, the keys and type-ahead scroll the highlight into view, the wheel scrolls it from its own window or the owner Window, and the shared ScrollbarPainter hovers, steps and drags ($(h XP-151)); a 2,000-item ContextMenu is in the demo, and its reachability and its 100 ms budget are pinned by tests. Wheel probe: $PROBE. Live check: $LIVE_NOTE"
bash "$REG" set "$CLOSEOUT" 22 done --assigned "$PLAN" --note "fixed by closeout plan 6 ($PLAN) on $D: the TextBox HWND paint, CharIndexFromPoint and the clear-button hit read LocalContentBox, and Textarea.PaintedArea follows ($(h CR-22))"
bash "$REG" set "$CLOSEOUT" 23 done --assigned "$PLAN" --note "fixed by closeout plan 6 ($PLAN) on $D: ImageView.MeasureOverride applies the image aspect to the content box ($(h CR-23))"
bash "$REG" set "$CLOSEOUT" 24 done --assigned "$PLAN" --note "fixed by closeout plan 6 ($PLAN) on $D: TreeView.SelectedNodes and the SelectionChangedMulti payload are a live ReadOnlyCollection ($(h CR-24))"
bash "$REG" set "$CLOSEOUT" 25 done --assigned "$PLAN" --note "closed by closeout plan 6 ($PLAN) on $D: every bullet of $NOTE carries its outcome, a commit or a close ruling; each owed live check and the parked finding that names it carries the outcome closeout plan 4 recorded in $REC, else the outcome of closeout plan 6 Task 7's demo session, else its closure by owner ruling 2026-10-19 without a live check; CW-D-T07 and CW-O-P35 are closeout plan 3's (row 5)"
bash "$REG" set "$CLOSEOUT" 30 done --assigned "$PLAN" --note "fixed by closeout plan 6 ($PLAN) on $D: NodeGraph.SelectedNodes and SelectedEdges are live ReadOnlyCollections ($(h CR-30))"
bash "$REG" set "$CLOSEOUT" 31 done --assigned "$PLAN" --note "fixed by closeout plan 6 ($PLAN) on $D: a ListBox right-click in the side Padding or border targets no row, so the empty-area menu answers it ($(h CR-31))"
row11=$(note_of "$CLOSEOUT" 11)
[ -n "$row11" ] && [ "$row11" != "-" ] || { echo "could not read the row 11 note" >&2; exit 1; }
bash "$REG" set "$CLOSEOUT" 11 open --note "$row11; plan 6's share written by closeout plan 6 ($PLAN) on $D: cross-platform row 151 and the closeout plan 2 followups note"

# 5. The cross-platform register.
bash "$REG" set "$XPREG" 151 done --note "fixed by closeout plan 6 ($PLAN) on $D: the popup caps at the work area of its monitor and scrolls by wheel, scrollbar, keys and type-ahead, with rows located by a prefix sum ($(h XP-151)); closeout register row 6 has the record"
echo "plan 6 close-out written"
SCRIPT
bash -n .superpowers/tmp/plan6-close.sh && echo SYNTAX-OK
```

Expected: `SYNTAX-OK`.

- [ ] **Step 2: Run it**

```bash
bash .superpowers/tmp/plan6-close.sh
```

Expected: the last line is `plan 6 close-out written`. If it stops with `register script not found`, find the installed dr-superpowers `scripts/register`, set `REG` in both the script and Step 3 to it, and run again. If it stops with `no commit for: <ID>`, read `.superpowers/tmp/plan6-items.tsv` and the plan: either the task naming that ID has a different commit subject in the log than its `git commit -m` line (find the real commit with `git log --format='%h %s' master..HEAD`, report it, and stop), or no task names it (report BLOCKED with the ID). If it stops with `line prefix matched 0 lines`, the followups note changed after 2026-10-19: report the prefix and stop. If it stops after it began writing (any other error), run `git checkout -- docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-09-cross-platform.md` before running it again.

- [ ] **Step 3: Verify**

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
grep -c 'by closeout plan 6' docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md
grep -n 'MISSING' docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-09-cross-platform.md
bash "$REG" check docs/superpowers/registers/2026-10-09-cross-platform.md
bash "$REG" check docs/superpowers/registers/2026-10-18-framework-closeout.md
grep -nE '^\| (6|11|22|23|24|25|30|31) \|' docs/superpowers/registers/2026-10-18-framework-closeout.md
grep -nE '^\| 151 \|' docs/superpowers/registers/2026-10-09-cross-platform.md
```

Expected:
- the first `grep` prints `66`; the `MISSING` search prints nothing;
- the cross-platform check prints `register: 0 errors`; the closeout check prints only `ERROR 1: Covers path does not exist: ...` (the known Covers-cell limitation recorded as closeout row 21) and `register: 1 errors`;
- closeout rows 6, 22, 23, 24, 25, 30 and 31 read `done` with Assigned set to the plan path and a note with commit hashes (row 6 also carries the probe line and the live-check line or its owner-ruling closure); row 11 reads `open`, its note keeps its old text and ends with plan 6's share; cross-platform row 151 reads `done` with hashes.

- [ ] **Step 4: Commit**

```bash
git add -f docs/superpowers/notes/2026-10-18-closeout-win32ui-followups.md docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(registers): close closeout plan 6 rows"
```
