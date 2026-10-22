# Win32UI Controls Backlog Round 2 — Design (2026-07-27)

**Status:** approved by the user 2026-07-27. Feeds `superpowers:writing-plans`.

**Branch:** `feat/win32ui-framework`. **Baseline HEAD:** `d3682bca`. All work is LOCAL/unpushed — the user pushes.

**Predecessor:** `docs/superpowers/plans/2026-07-22-win32ui-controls-backlog-plan.md` (106 items / 105 tasks,
closed 2026-07-27 at `d3682bca`). Verified baseline at that close: **394 warnings / 0 errors**,
**9,115 passed / 0 failed / 1 skipped**, tree clean.

---

## 1. Goal

Land the user's 2026-07-27 Win32UI controls backlog: **28 numbered items across 18 controls, ~31 discrete
changes** once the DataGrid inline-edit item's four sub-bullets are split. Every functional change ships a
matching demo showcase; the suite stays green at every commit; warnings do not drift from 394.

**Done means:** every backlog ID in Appendix A maps to at least one completed task; `dotnet build` 0 errors and
no new warnings; full suite green; each design doc contradicted by the backlog is amended in the same commit as
the behaviour change, with the commit body naming the rule it reverses; the consolidated MANUAL-VERIFY checklist
(§6) is handed to the user at close.

## 2. Grounding — what was verified in code before designing

Three claims were checked against the working tree at `d3682bca`. They are the only pre-verified premises in this
document; **everything else in the backlog is an unverified user observation** and is handled by Phase 0.

### 2.1 The Textbox resize crash — root cause CONFIRMED

`Direct2DDrawingContext.cs:551` is `Marshal.ThrowExceptionForHR(hr)` on the `CreateTextLayout` call opened at
`:543`. Its `maxWidth` argument arrives from `MeasureText`'s `float maxWidth = 10000f` parameter
(`:533`), passed through unvalidated at `:547`.

`TextBox.cs` calls `MeasureText` at `:756`, `:764`, `:776`, `:797`, `:798`, each passing its computed content
width `textW` as `maxWidth`. When the content area shrinks — collapsing the DockPane or resizing the window —
`textW` goes negative once padding and affix widths exceed the available width. DirectWrite rejects a negative
`maxWidth` with `E_INVALIDARG`, surfacing as the reported
`System.ArgumentException: 'Value does not fall within the expected range.'`

**Fix shape:** clamp `maxWidth` at the `MeasureText` boundary in `Direct2DDrawingContext`, so every caller is
protected rather than only `TextBox`. `TextBox`'s own negative-width arithmetic is a separate, secondary
question — a clamped measure returns a degenerate but valid layout, which is the correct behaviour for a control
squeezed below its minimum.

### 2.2 The three "not the built-in TextBox" items are ONE problem — CONFIRMED

`Controls/InlineEditorHost.cs` (234 lines) already exists and is already shared by all three reporters:

| Consumer | Site |
|---|---|
| DataGrid | `Controls/DataGrid.Editing.cs:38-39` |
| TreeView | `Controls/TreeView.Editing.cs:14-15` |
| FileDialog new-folder row | `Dialogs/FileBrowserView.cs:57`, `:215` |

So the shared mechanism landed. The *visual* result is wrong because of which path that mechanism selects. Per
`InlineEditorHost.cs`'s own remarks, a `TextBox` editor rides the **native-EDIT path**: the host stamps
`TextBox.InlineHost`, which (per `TextBox.cs:375-379`) shows the native EDIT **visible** at the control's
absolute window position instead of hidden, deliberately bypassing the framework's own painted rendering. The
host then paints a 1px `BorderFocus` outline behind it.

A native Win32 EDIT is a rectangular child HWND. Rounded corners and true vertical text centring are therefore
not achievable on that path at all — which is exactly what the user reports for all three controls.

The framework `TextBox` is a hybrid: it *always* owns a native EDIT handle (`TextBox.cs:226-227`
`NativeEditHandle`) for caret, clipboard, selection and IME, and normally keeps it hidden while painting text
and chrome itself. `InlineHost` is the opt-in that flips it visible.

**Fix shape (user-approved):** move inline editors onto the **normal painted path** — host a real framework
`TextBox` with its EDIT hidden, so rounded corners, theme fonts, vertical centring and correct height come for
free, while caret/clipboard/selection keep working through the hidden EDIT. The known risk is caret and IME
positioning, which is HWND-only and lands on the MANUAL-VERIFY list.

### 2.3 Suspected second shared mechanism — popover hosting (UNVERIFIED)

Three items describe a control misbehaving specifically when hosted in a popover, and working correctly in a
window:

- ColorPicker: fast drags on the colour and alpha sliders are not smooth in a popover, smooth in a window.
- CodeDisplay: Ctrl+C does nothing in the popover; the context menu appears but is inert, will not dismiss, and
  draws over unrelated windows.
- CascadeSelect: dropdown row heights shrink navigating to a parent and stretch navigating to a child.

This is a hypothesis, not a finding. Phase 0 decides whether it is one seam (popup-window input routing / paint
scaling) or three unrelated defects, and the plan branches accordingly.

## 3. Architecture — fix by mechanism, not by control

Phases 1 lands shared mechanisms once; Phases 2–4 are consumers; Phase 5 verifies.

| Phase | Purpose | Content |
|---|---|---|
| 0 | Premise verification | Reproduce and root-cause every item whose cause is unknown, in parallel, before any production code |
| 1 | Shared mechanisms | Inline-editor painted path; `MeasureText` width guard; popover-hosting seam if Phase 0 confirms one |
| 2 | Inline-editor consumers | DataGrid, TreeView, FileDialog editors |
| 3 | Paint and layout | ButtonGroup, Badge, Slider, Animation, Textbox affix, AlertDialog, Sheet, ListBox, ThemeSettings |
| 4 | Interaction and behaviour | CodeDisplay menu, ColorPicker, CascadeSelect, DataGrid dropdown cells, Toast, WindowDialog, FileDialog search/multi-select, Field |
| 5 | Verification | Parity sweep, full-solution rebuild, full suite, consolidated manual checklist |

**Why Phase 0 is mandatory.** The predecessor plan closed with **four stated root causes empirically disproven
during execution** (its T-6.17 enumeration cause, T-6.19 row arithmetic, T-6.20 Ctrl/Shift claim, T-7.3 test-pin
claim). Its own ledger warns: *"Verify every behavioural premise against real code before building on it."*
Phase 6 of that plan adopted parallel pre-flight premise verification and it worked. This plan adopts it from the
start. Phase 0 tasks produce findings only — no production edits.

## 4. Design-doc conflicts — the user's report is authoritative

**User ruling, 2026-07-27:** the backlog wins. There is **no decision-gate table** and no task blocks on doc
conflicts.

Known or likely conflicts: Slider suppressing the first and last step dots; Badge overlay stacking; ButtonGroup
separators in the filled variants; Toast stacked auto-close.

**Binding rule for every task that contradicts a doc in `docs/win32ui/design/`:**

1. Amend the doc **in the same commit** as the behaviour change.
2. State in the commit body which documented rule is being reversed, and that the 2026-07-27 backlog supersedes it.
3. Move — never delete — any test that pinned the superseded value, in the same commit.

**Stated concern, for the record:** some of these rules were deliberate decisions with reasons this backlog does
not address (Badge and Slider in particular). Proceeding as instructed; the per-commit record above is the only
recovery path if a reversal later proves wrong.

## 5. Per-task requirements

Every task carries:

- **A required model tier** from the existing four-tier rubric (`haiku` / `sonnet` / `opus` / `fable`). A plan
  where everything is one tier is a failed plan.
- **A named demo showcase file.** The user's standing rule, verbatim: *"Any change for the issues below that
  modifies, adjusts or adds to a control's functionality MUST add a corresponding showcase to the demo page
  accordingly."* A task is not done until the showcase builds and renders.
- **A failing test first** via xUnit + `tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs` wherever the
  change is paint- or layout-assertable.
- **An explicit MANUAL-VERIFY entry** where it is not.

## 6. Verification strategy

**User ruling:** automated coverage wherever possible, plus an explicit manual list — declared up front rather
than discovered at closure, which is how the predecessor plan ended.

Headless tests cover paint and layout. HWND-only behaviours cannot be: clipboard, native context menus, popup
window ordering, drag smoothness, caret placement, IME. Each such item gets a MANUAL-VERIFY entry naming the
demo page, exact repro steps, and the expected result. These collect into one checklist delivered at Phase 5.

Items already known to be MANUAL-VERIFY: CodeDisplay Ctrl+C and context-menu interaction/dismissal/z-order,
ColorPicker drag smoothness, Sheet drag-handle cursor, inline-editor caret placement and IME, FileDialog
multi-file preview.

## 7. Global constraints

Carried forward unchanged from the predecessor plan; they bind every task.

- **Build:** `dotnet build "Darkraise Framework.slnx"` — 0 errors, **no drift from 394 warnings**.
- **Test:** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` — ~9,115 tests in parallel, green at every
  commit. Tests pinning superseded values move in the same commit as the change. New tests mutating
  `ThemeManager` join `[Collection("ThemeManager")]`. The suite saturates the thread pool, so prefer
  deterministic waits over sleeps — time-boxed thread-pool tests are flake-prone at this parallelism.
- **Format (standalone CLI, NOT `dotnet csharpier`):** `csharpier format <changed files>`, printWidth 130.
- **Process hygiene:** kill every test host and build process spawned (`taskkill /F /T /PID <pid>`); run
  `dotnet build-server shutdown` after each session. Bound every run with an explicit timeout. No watch modes.
- **Framework rules:** zero third-party dependencies in `Darkraise.Win32UI`; NativeAOT-safe (no reflection-driven
  discovery, `[LibraryImport]` for new P/Invokes, vtable-slot pattern for new COM — never `ComImport`);
  file-scoped namespaces; `Nullable enable`; XML docs on all public members; `InternalsVisibleTo(Darkraise.Tests)`.
- **Draml parity:** every new public control or property lands in `Draml/DramlRegistry.cs`,
  `Generators/DruiSchema.xsd` and `Generators/DramlEmitSchema.cs` together —
  `tests/Darkraise.Tests/Generators/DramlEmitSchemaParityTests.cs` enforces it. New controls get a
  `Builder/View.cs` fluent factory.
- **Literals:** new colour/metric literals need a token or a `[ThemeExempt("reason")]` justification — the DRUI020
  analyzer runs at error severity.
- **Commits:** conventional, atomic per task (`feat(win32ui):` / `fix(win32ui):` / `refactor(win32ui):` /
  `test(win32ui):` / `docs(win32ui):` / `feat(win32ui-demo):`).
- **Builds serialize.** Worktree isolation is unavailable — it checks out the stale remote default ref, not this
  unpushed branch. Use `-m:1`, touched projects only; full-solution rebuild at phase boundaries.

## 8. Execution model

`superpowers:subagent-driven-development`: fresh implementer → controller verify (touched-project `-t:Rebuild`
against the 394-warning baseline + `--no-build` suite + Draml parity) → fresh independent reviewer on a
*different* model → fix loop. Progress ledger at
`.superpowers/sdd/progress-2026-07-27-controls-backlog-2.md`.

---

## Appendix A — the backlog, verbatim

Reproduced exactly as supplied on 2026-07-27 so this document is self-contained.

### AlertDialog
1. When the badge content is on the left, it must stay on the left of dialog content, so the badge content and text content is on the same row.

### Animation
1. Pulse animation on the demo page is totaly broken: it shows a square instead of icon. Fix it

### Badge
1. "When badge as overlay and near another control, it got overlapped." => this is a bug, need to fix it by changing the z-index, not implement ReservedOverlaySpace.

### ButtonGroup
1. In Primary, Destructive and Warning variants, there is no separator between the buttons. Fix it.
2. Outlined variant got render bug: The border looks like 2px and blur. Fix it.

### CascadeSelect
1. When go back from child to parent item, the dropdown items got shrinked in height. When select parent item to show childrend dropdown, the items got expanded in height (looks like got zoomed the height axis). Fix it

### CodeDisplay and CodeEditor
1. IN other demo page, the code display is being used to show the example code. But I could not copy using ctlr-C in that code display popover, also the context menu showed but could not interact and does not close in any way and display over other windows. Fix it.
2. When no text selected, Copy item in context menu must be disabled
3. When no text in clipboard, Paste item in contect menu must be disabled.

### ColorPicker
1. When show in popover, quickly dragging the color and alpha slider is not smooth like when it show in the window. Fix it.

### DataGrid
1. Inline edit mode:
    - Textbox and NumberInput still do not show same as built-in control of framework. They must render full control in cell, and can ignore cell padding in this case to make sure the control has enough height.
    - The control still have a non-rounded border around it when enter the inline edit mode. Fix it.
    - For textbox cell, when enter edit mode, the pointer should move to the end of text.
2. The dropdown cell render the dropdown full height af cell, let add a small spacing to the top and bottom edge of cell.
3. When dropdown cell is editable, let allow to single click on the dropdown to show the dropdown popover, no need to double click it.

### Field
1. In Horizontal orientation, add option to align label left/center/right

### FileDialog
1. New Folder name editor must use the built-in Textbox control. Currently it show a non-rounded textbox with no text alignment vertically. That's not the built-in textbox control. Fix it.
2. Search box must allow to search by wildcard.
3. When open multiple files, do not show file preview on the right panel, but show the stacked icon of files and number of selected files.

### Listbox
1. When render custom control in listbox item, must have the padding from item edge to its inner hosted content, and repsect the density settings.

### Theme Settings popover
1. It does not respect the Radius settings. Fix it.

### Sheet
1. Add hover effect to Drag Handle and change its cursor to pointer (hand drag icon)

### Slider
1. When show steps dot, do not show the first and last dot (the dots at the 2 heads of track).
2. When show tick labels, currently the label got clipped at the bottom in horizontal orientation. Fix it.
3. When show tick labels and orientation = vertical, sometimes there are not enough spaces to show all the labels and make them getting clipped. In that case, let show full ticks but only show tick label for some important milestone.

### Textbox
1. When open textbox demo page, then change content area size (by collapse the DockPane, or resize the window), it throw exception as Direct2DDrawingContext.cs line 551: System.ArgumentException: 'Value does not fall within the expected range.'. Investigate it.
2. Affix in textbox does not align middle vertically. Fix it.

### Toast
1. Stacked toast does not auto close. Fix it.

### Treeview
1. The editor still not the built-in textbox. Fix it.

### WindowDialog
1. When open a normal widnow dialog with just a text line, it still slipped the text content and show scrollbar. Fix it. The default behavior is: always grow to fit the content, until reach the max height of dialog.

---

## Appendix B — model assignment rubric

Carried forward from the predecessor plan. Assign per task, deliberately.

- **`haiku` (Haiku 4.5)** — mechanical, fully-specified, low-blast-radius edits: a demo section following an
  existing pattern, a one-line flag, a default change with its named test update. The task text must contain
  everything; haiku follows, it does not investigate.
- **`sonnet` (Sonnet 5)** — well-scoped single-control changes with a clear approach and an existing pattern to
  copy: a new enum/variant, a padding fix with named call sites, a property plus paint branch, a bounded demo build.
- **`opus` (Opus 4.8)** — multi-file changes, non-obvious or repro-first bugs, renderer/layout work with visual
  correctness risk, native/COM interop, anything where hit-test and paint must move together across files.
- **`fable` (Fable 5)** — cross-cutting architecture where a wrong abstraction is expensive to unwind: the
  inline-editor painted-path migration, and the popover-hosting seam if Phase 0 confirms one.
