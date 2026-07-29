# Win32UI Controls Backlog Round 3 — Design (2026-07-30)

**Status:** approved by the user 2026-07-30. Feeds `superpowers:writing-plans`.

**Branch:** `feat/win32ui-framework`. **Baseline HEAD:** `87a3d423`. All work is LOCAL/unpushed — the user pushes.

**Predecessor:** `docs/superpowers/plans/2026-07-27-win32ui-controls-backlog-2-plan.md` (Round 2, 40 tasks,
closed 2026-07-29). Round 2's reported close state: **394 warnings / 0 errors**, **9,395 passed / 0 failed /
1 skipped**.

**Baseline re-verified for this round** at `87a3d423` on 2026-07-30:
`dotnet build "Darkraise Framework.slnx" --no-incremental` → **394 Warning(s) / 0 Error(s)**. The warning
count therefore still holds and is the number this round must not drift from. The test count was carried over
from Round 2's close and is re-measured at plan start rather than asserted here.

---

## 1. Goal

Land the user's 2026-07-30 Win32UI controls backlog: **13 numbered items across 8 controls**. Every functional
change ships a matching demo showcase where one is not already present; the suite stays green at every commit;
warnings do not drift from the 394 baseline.

**Done means:** every backlog ID in Appendix A maps to at least one completed task; `dotnet build` reports 0
errors and no new warnings; the full suite is green; each design doc contradicted by a behaviour change is
amended in the same commit as that change, with the commit body naming the rule it reverses; a consolidated
MANUAL-VERIFY checklist (§8) is handed to the user at close.

## 2. Grounding — what was verified in code before designing

Everything in this section was read in the working tree at `87a3d423`. Claims are split into **confirmed root
causes** (§2.1–2.5) and **unverified user observations** (§2.6), which are handled by an investigation task
before their fix task.

### 2.1 Slider demo page height growth — root cause CONFIRMED

`Control.ArrangeOverride` writes the arranged bounds straight into the size fields:

```
Control.cs:1401-1402    _width  = bounds.Width;
                        _height = bounds.Height;
```

`Height` is a plain accessor over `_height` (`Control.cs:235-237`). So after the first layout pass, `Height`
returns *the measured height, reserves included* — it does not distinguish a caller-set size from a
layout-assigned one.

`Slider.MeasureOverride` reads that raw value and then adds its reserves on top:

```
Slider.cs:1114-1118   var h = Height > 0 ? Height : Tokens.ControlHeight;
                      if (ShowValueTooltip) h += HorizontalTooltipReserve;
                      if (ShowTicks || ShowTickLabels) h += HorizontalRulerReserve;
```

Each re-measure therefore compounds one reserve. A theme switch re-measures the tree, so the Slider demo page
grows by one reserve per light/dark toggle — exactly the reported symptom. The vertical branch
(`Slider.cs:1097-1105`) has the identical defect on the width axis.

The framework already exposes the correct primitive and most controls use it:

```
Control.cs:251   public bool HasExplicitWidth  => _explicitWidth;
Control.cs:254   public bool HasExplicitHeight => _explicitHeight;
```

`_explicitWidth`/`_explicitHeight` are set only by the public `Width`/`Height` setters (`Control.cs:230`,
`:245`), never by `ArrangeOverride`. `Slider` is an outlier in reading `Height > 0` instead.

**Fix shape:** `Slider.MeasureOverride` switches to `HasExplicitHeight`/`HasExplicitWidth`. Because the defect
is a *pattern*, not a one-off, the same task sweeps `Controls/**` for other `MeasureOverride` bodies that read
`Width`/`Height` without the explicit guard and additively adjust the result. Controls that merely *return*
`Height` unguarded are not affected (no accumulation) and are out of scope.

### 2.2 WindowDialog footer divider — root cause CONFIRMED

Two reported defects, one cause. `WindowDialog` docks a `Divider` **control** as a child of `_root`:

```
WindowDialog.cs:281-286    if (ShowFooterDivider) { var divider = new Divider();
                             dock.SetDockPosition(divider, DockPosition.Bottom); _root.Add(divider); }
```

`_root` carries `ContentPad` horizontal padding (SpacingLg, 16px — `WindowDialog.cs:207`), so a child divider
is inset 16px on each side and can never bleed to the dialog edge. That is defect 1.

The gap between the hairline and the buttons is `FooterTopGap`:

```
WindowDialog.cs:74     private static readonly Padding FooterTopGap = new(0, 14, 0, 0);
WindowDialog.cs:383    row.Padding = FooterTopGap;
```

14px above the buttons, and **nothing** between the body and the hairline. That is defect 2.

`ModalDialog` — the base of both `Dialog` and `AlertDialog`, which the user cites as correct — does neither.
It paints its hairlines directly, across the full card width inset only by the 1px border:

```
ModalDialog.cs:511-517   if (Footer is not null)
                             ctx.DrawLine(card.X + 1, card.Bottom - FooterH + 0.5f,
                                          card.Right - 1, card.Bottom - FooterH + 0.5f, ...);
```

and reserves a fixed band, arranging the footer content inset within it:

```
ModalDialog.cs:38     private const int FooterH = 60;
ModalDialog.cs:550    Footer.ArrangeOverride(new Rectangle(card.X + Pad, card.Bottom - FooterH + 12,
                                                           card.Width - Pad * 2, FooterH - 24));
```

So the hairline is full-bleed and sits 12px above a 36px button row, with 12px below — a symmetric band.

**Fix shape (user-selected):** WindowDialog adopts ModalDialog's recipe. The `Divider` child is removed; the
hairline is painted in `WindowDialog`'s own paint pass across the full client width; the footer reserves a
fixed band with ModalDialog's inset rhythm. `ShowFooterDivider` keeps its current semantics (default on;
never drawn when there is no footer) — only the geometry changes.

### 2.3 CascadeSelect back-header row — root cause CONFIRMED

The branch (drill-in) rows already satisfy the request. `CascadeLevelRows` sets the cursor in its constructor
and highlights the row under the pointer:

```
CascadeLevelRows.cs:35       public CascadeLevelRows() => Cursor = CursorType.Hand;
CascadeLevelRows.cs:286-297  OnMouseMove → sets _highlightedIndex → Invalidate()
CascadeLevelRows.cs:223-226  isHighlighted → FillRectangle(..., tokens.Surface3)
```

The element that lacks both is the **pinned back header** on levels ≥ 2. It is painted inline by the overlay
rather than being a child control (`CascadeOverlay.cs:446-495`), and `CascadeOverlay` is a bare
`ContainerControl` that never assigns `Cursor` and holds no hover state. It *is* clickable — `OnMouseDown`
arms `_headerPressed` for `y < HeaderHeight` and `OnClick` calls `GoBack()` (`CascadeOverlay.cs:497-511`) — so
the affordance is missing on an interactive target. Confirmed as the user's "parent row".

**Fix shape:** the overlay tracks a hovered-header flag in `OnMouseMove` (cleared in `OnMouseLeave`), sets
`Cursor` to `Hand` while the pointer is above `HeaderHeight` and `Arrow` below it, and `PaintHeader` fills the
strip with `Surface3` when hovered — the same fill `CascadeLevelRows` uses, chosen for the same reason (the
overlay sits on `SurfaceOverlay`, which equals `Surface2` in dark mode, so a `Surface2` hover would be
invisible). The fill is painted under the existing cross-fade opacity so a mid-transition header does not
flash.

### 2.4 ListBox empty-space cursor — root cause CONFIRMED

```
ListBox.cs:61    Cursor = CursorType.Hand;
```

Assigned once in the constructor, so the hand cursor covers the entire control including the empty area below
the last item. The file dialog's listing is a `ListBox` (`FileBrowserView.cs:32`, `:203`), which is why the
symptom was reported there.

**Fix shape (user-selected: framework-wide):** the constructor assignment is removed and `Cursor` is resolved
per pointer position in `OnMouseMove` — `Hand` when the position maps to a real item index, `Arrow` otherwise
— mirroring the pattern `TreeView.cs:889` already uses. `OnMouseLeave` resets to `Arrow`.

**Accepted blast radius:** every `ListBox` consumer changes at once, including `ComboBox`'s dropdown list,
`MultiSelect`, and the file dialog. This is the intended behaviour everywhere; the plan carries a task to
re-check the affected dropdowns rather than assuming.

### 2.5 TreeView rename-editor cursor — root cause CONFIRMED

```
TreeView.cs:889   Cursor = newHovered != -1 ? CursorType.Hand : CursorType.Arrow;
```

Set from row hover with no exception for an open inline rename editor. The rename editor is a `TextBox`
rendered through the shared `InlineEditorHost` on the *painted* path, so it has no HWND of its own to own the
cursor (`TreeView.Editing.cs:15-16`, `:55-64`); the tree keeps receiving the mouse moves and overwrites the
cursor to `Hand`.

`CursorType.IBeam` already exists (`CursorType.cs:7`).

**Fix shape:** the cursor line gains an earlier branch — while `_renaming` is true and the point falls inside
`RenameRect(index)` for the renaming row, the cursor resolves to `IBeam`. `RenameRect` is already a private
helper with a test seam (`TreeView.Editing.cs:67`, `:191`), so no new geometry is introduced.

### 2.6 Unverified observations — investigate before fixing

Three items read as correct in static review. Each gets an investigation task that must produce a reproducing
test (or an explicit "cannot reproduce" finding) **before** any fix task for it is written.

**(a) DataGrid combo/date edits do not reflect.** Both commit paths write through `SetValue` *before* closing
their popover, and both close paths call `Invalidate()`:

```
DataGrid.Editing.cs:752-755   CommitComboSelection → TryWriteCell → CloseComboPopover → CellEdited
DataGrid.Editing.cs:915-918   CommitDate           → TryWriteCell → CloseDatePopover  → CellEdited
DataGrid.Editing.cs:678       TryWriteCell         → column.SetValue?.Invoke(item, newValue)
```

The paint path reads live through `ValueGetter` with no caching (`DataGrid.cs:717-719`), and the demo's row
type is a mutable reference class (`DataDemos.cs:45-53`). So the write, the read, and the repaint all look
correct. The investigation must therefore cover the possibility that the defect is in the *paint* path or in
popover teardown ordering, not in the commit.

**(b) TextBox with a suffix Button flickers and resizes when the dock pane is toggled.** The control is
`AdornedInput` — a `Panel` with a `DockLayout` in which the inner `TextBox` is the `Fill` child and the suffix
docks `Right` (`AdornedInput.cs:29-37`, `:102-131`). `AdornedInput` declares no `MeasureOverride`, so it
inherits `Panel`'s. The suspicion is a measure/arrange oscillation between the intrinsically-sized suffix
`Button` and the `Fill` field as the container width changes, possibly compounded by
`ApplyAffixInset` mutating `Padding` and calling `RequestHostLayout` (`AdornedInput.cs:141-145`, `:192-198`).
Unconfirmed.

**(c) Any residual Slider growth after §2.1.** §2.1's root cause is confirmed and should fully explain the
symptom, but the fix task verifies by toggling the theme repeatedly in a headless measure loop and asserting
the height is stable, rather than assuming §2.1 was the only contributor.

## 3. Non-goals

- No redesign of `Slider`, `Field`, `ListBox`, `CascadeSelect`, or the file dialog beyond the listed items.
- No new dependency in any project. `Darkraise.Win32UI` keeps `IsAotCompatible`.
- No progress UI, batching, undo, or background threading for the file operations in §7 (see §7.4).
- No change to `InlineEditorHost`'s native-EDIT vs painted-path selection, settled in Round 2.

## 4. Phase 1 — Cursor and hover affordances

Three independent fixes sharing one theme; grouped first because Phase 5's file-dialog work builds on the
`ListBox` change.

| # | Change | Site |
|---|---|---|
| 1.1 | `CascadeOverlay` back header: hand cursor + `Surface3` hover fill | `CascadeOverlay.cs` |
| 1.2 | `ListBox`: per-position cursor (hand over a row, arrow over empty space) | `ListBox.cs` |
| 1.3 | `TreeView`: `IBeam` over the open rename editor | `TreeView.cs`, `TreeView.Editing.cs` |

Shapes are given in §2.3, §2.4, §2.5 respectively.

**Docs touched:** `docs/win32ui/design/selection.md` (CascadeSelect back-header affordance).

## 5. Phase 2 — Measure correctness

| # | Change | Site |
|---|---|---|
| 2.1 | `Slider.MeasureOverride` → `HasExplicitWidth`/`HasExplicitHeight`; sweep `Controls/**` for the same pattern | `Slider.cs` + sweep |
| 2.2 | `Field` horizontal: `LabelAlign.Center` measures against the input; `Center` becomes the horizontal default | `Field.cs` |
| 2.3 | Investigate, then fix, the `AdornedInput` suffix-button flicker | `AdornedInput.cs` (probable) |

### 5.1 Field horizontal alignment (2.2)

Both halves of the user's selection, and they are separable.

**The measurement half.** In horizontal mode the label is painted into the left padding column with its
vertical alignment keyed off `LabelAlign`:

```
Field.cs:274-287   int vAlign = LabelAlign == LabelAlign.Center ? 1 : 0;
                   ctx.DrawText(labelText, ..., 0, contentArea.Y, contentArea.X, contentArea.Height,
                                hAlign: hAlign, vAlign: vAlign);
```

`contentArea.Height` is Field's own padded content box, which equals the input's height only when nothing
stretches the Field. A `Stretch`-aligned parent (the framework default for a child with no explicit cross
size) makes Field taller than an input that carries its own explicit `Height`, so `Center` centres the label
against the *box*, not against the input it labels — the label visually detaches. This is the same defect
class, on the other axis, that commit `369d654e` fixed for vertical `LabelTextAlign`, and it takes the same
remedy: fall back to `contentArea.Height` only when there is no `Input` or its height has not resolved
positive, and otherwise measure against `Input.Height`.

**The default half.** `LabelAlign` defaults to `Start` (`Field.cs:121`), which top-aligns the label with the
input's first text line. That is correct for a multi-line input and wrong for the single-line inputs that
dominate horizontal fields. The horizontal default becomes `Center`; `Start` remains available and unchanged
in meaning. Vertical orientation ignores `LabelAlign` entirely and is untouched.

The default flip is a **behaviour change for existing consumers**: a horizontal `Field` that relied on the
implicit `Start` now centres. The demo already exercises both (`TextInputDemos.cs:1841`, `:1852-1854`), and
the plan carries an explicit task to re-check every horizontal `Field` in the demos and showcases.

**Docs touched:** `docs/win32ui/design/text-input.md` (Field horizontal label alignment default).

## 6. Phase 3 — WindowDialog footer parity

One task; shape in §2.2. Acceptance is visual parity with `Dialog` and `AlertDialog` below the body: a
full-bleed hairline, and the same air above and below it that `ModalDialog` produces.

Because `WindowDialog` is a top-level window rather than a card inside a scrim, "full bleed" means the full
client width of the dialog, not `card.X + 1 → card.Right - 1`. The plan resolves the exact inset against
`WindowDialog`'s own border/chrome so the line meets the frame cleanly rather than overhanging it.

**Docs touched:** `docs/win32ui/design/modals.md:348-350` (WindowDialog footer divider geometry).

## 7. Phase 4 — DataGrid editors, and Phase 5 — File dialog

### 7.1 DataGrid Number cell shows its stepper (Phase 4)

The cell editor already hosts a real `NumberInput`; only the stepper is suppressed:

```
DataGrid.Editing.cs:446-455   new NumberInput { ShowStepper = false, Step1 = column.NumberStep, ... }
```

`ShowStepper` flips to `true`. This **reverses a standing rule**, so the same commit rewrites it:

```
data.md:36   "number (with stepper hidden — arrow keys step)"
```

Per the user's decision the recipe is rewritten, not merely annotated as overridden: the stepper is visible in
number cells, and arrow-key stepping remains available alongside it. The commit body names the reversed rule.

The plan must confirm the visible stepper does not clip in a dense (`Compact` density) row and that the
column's `NumberMin`/`NumberMax`/`NumberStep` still reach the now-visible buttons.

### 7.2 DataGrid combo/date reflect (Phase 4)

Investigation task first (§2.6a), producing a headless test that opens the editor, commits a value, and
asserts the painted cell text changed. If the investigation cannot reproduce, it reports that explicitly and
the item is escalated to the user with what was ruled out — it is not silently closed.

### 7.3 File dialog search debounce (Phase 5)

Today every keystroke re-walks the directory:

```
FileBrowserView.cs:522-526   searchBox.TextChanged += s => { _search = s; Refresh(); };
```

The debounce uses the primitive already paired in this codebase — `DebounceDispatcher` from core, with the
result marshalled back to the UI thread through `MessageLoop.BeginInvoke`, exactly as
`Draml/DramlFileWatcher.cs:20`, `:34`, `:65` does. Interval: 200ms.

`_search` is still assigned synchronously on `TextChanged` (so the field and any test seam stay current); only
`Refresh()` is deferred. Enter and the clear button flush immediately rather than waiting out the delay. The
existing `SetSearchForTest` seam (`FileBrowserView.cs:1225`) is extended so headless tests can drive both the
deferred and the flushed paths without a live message loop.

### 7.4 File dialog context menus (Phase 5)

Built on Phase 1's `ListBox` work, which is where right-click routing lands. `Control.ContextMenu` already
exists as a property (`Control.cs:185`) with right-click handling explicitly left per-control;
`TreeView.ContextMenu.cs` and `DataGrid.ContextMenu.cs` are the precedents to follow.

**On an item:** Rename, Delete, Cut, Copy, Copy path, Copy name.
**On empty space:** New folder, Refresh, Paste.

Per the user's selection there is deliberately **no Open/Open location** item; double-click and Enter remain
the only activation paths.

- **Rename** reuses the `InlineEditorHost` the new-folder flow already owns (`FileBrowserView.cs:216-217`,
  `:261-265`) rather than introducing a second editor.
- **Cut/Copy** write `CF_HDROP` via `Darkraise.Automation.Input.Clipboard.SetFiles`
  (`src/Darkraise/Automation/Input/Clipboard.cs:269`). **Paste** reads it back via `GetFiles` (`:228`), gated
  on `ContainsFiles` (`:116`). `Darkraise.Win32UI` already references `Darkraise`, so no new dependency.
  Cut-then-paste is a move; copy-then-paste is a copy.
- **Delete** confirms first, through the dialog stack already available in this assembly.
- **Refresh** re-runs the existing listing path.
- **Copy path / Copy name** are text-only clipboard writes.

**Scope guard (agreed with the user).** These operations mutate the real filesystem from inside a modal
picker. They stay minimal and synchronous: per-entry `File.Copy` / `File.Move` / `File.Delete` (and the
directory equivalents), an error dialog on failure, no progress UI, no batching, no undo. A failure part-way
through a multi-selection stops and reports what succeeded; it does not roll back.

**Clipboard ownership caveat.** `Automation.Input.Clipboard` opens the clipboard with a null owner, whereas
Win32UI's own `CodeClipboard` deliberately refuses to act without an owner HWND
(`Controls/CodeHighlighting/CodeClipboard.cs:59-69`). The plan must decide explicitly whether the file
operations pass the dialog's HWND through a new overload or accept the null-owner call, and record the reason.

**Docs touched:** `docs/win32ui/design/modals.md` (file dialog section, ~:480-501) for the context menus and
the debounced search.

## 8. Testing and verification

Headlessly unit-testable against the existing Win32UI suite: 1.1, 1.2, 1.3, 2.1, 2.2, Phase 3, 7.1, 7.3, and
the pure logic of 7.4 (menu composition, command enablement, clipboard round-trip).

Not testable before the cause is known: 2.3 and 7.2. Their regression tests are written **after** the
investigation identifies the defect, so the test encodes the actual failure rather than the current guess.

Every phase ends with a full `dotnet build` + suite run. Warnings must stay at the Round 2 baseline of 394;
tests must stay green. Build servers and test hosts are reaped after each run.

A consolidated MANUAL-VERIFY checklist is assembled as tasks complete and handed to the user at close, since
cursor shape, hover fill, hairline bleed, and flicker are not observable headlessly.

## Appendix A — Backlog ID map

| ID | Control | Item | Phase | Task |
|---|---|---|---|---|
| A-1 | CascadeSelect | Parent (back header) row needs pointer cursor + hover | 1 | 1.1 |
| B-1 | DataGrid | Number cell must render NumberInput, not a bare field | 4 | 7.1 |
| B-2 | DataGrid | Dropdown/datepicker value change does not reflect | 4 | 7.2 |
| C-1 | Field | Horizontal label not vertically centred with the input | 2 | 2.2 |
| D-1 | File Dialogs | Search box must debounce | 5 | 7.3 |
| D-2 | File Dialogs | Context menu on file/folder items | 5 | 7.4 |
| D-3 | File Dialogs | Context menu on empty list space | 5 | 7.4 |
| D-4 | File Dialogs | Normal cursor over empty list space | 1 | 1.2 |
| E-1 | Slider demo | Page height grows on each theme switch | 2 | 2.1 |
| F-1 | TextBox | Suffix-button field flickers/resizes on dock-pane toggle | 2 | 2.3 |
| G-1 | TreeView | Edit mode shows pointer cursor, should be text cursor | 1 | 1.3 |
| H-1 | WindowDialog | Footer divider must span full width | 3 | Phase 3 |
| H-2 | WindowDialog | Divider too close to body; match Dialog/AlertDialog | 3 | Phase 3 |

All 13 reported items are represented, but the row count does not equal the task count: H-1 and H-2 are two
symptoms of one cause (§2.2) and are fixed by a single task, while D-4 is satisfied by the framework-wide
`ListBox` change in Phase 1 rather than by any file-dialog code.

## Appendix B — Design docs requiring amendment

| Doc | What changes | Task |
|---|---|---|
| `design/data.md:36` | Number cell stepper: hidden → visible | 7.1 |
| `design/modals.md:348-350` | WindowDialog footer divider geometry | Phase 3 |
| `design/modals.md` (file dialog) | Context menus; debounced search | 7.3, 7.4 |
| `design/selection.md` | CascadeSelect back-header affordance | 1.1 |
| `design/text-input.md` | Field horizontal `LabelAlign` default | 2.2 |

Each amendment ships in the same commit as its behaviour change, with the commit body naming the reversed rule.
