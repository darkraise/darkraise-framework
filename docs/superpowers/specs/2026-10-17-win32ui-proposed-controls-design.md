# Win32UI proposed controls: SplitButton, Breadcrumb, CommandPalette, EmptyState, RangeSlider, HotkeyInput, FilterChip

**Execution strategy:** parallel — the seven controls own disjoint source, test, demo and design-doc files; one foundation change (`View` becomes partial) runs first, HotkeyInput runs alone because it changes every window's key routing, and a closing part owns the shared catalog files.

**Source:** cross-platform register row 154 (`docs/superpowers/registers/2026-10-09-cross-platform.md`), whose items come from `docs/win32ui/design/controls-catalog.md`, Proposed / not yet built. Item register: `docs/superpowers/registers/2026-10-17-proposed-controls.md`. Owner rulings 2026-10-17, framework session: one spec for all seven; CommandPalette ships the control plus item sources, not a command registry; a recording HotkeyInput makes the window yield its preview hooks; the per-control approaches in sections 4 to 10; parallel execution.

## 1. Goals and non-goals

Goals:

1. Seven public controls in `Darkraise.Win32UI.Controls`, each with a `View` factory, a demo entry covering every variant, size and state, window-free tests, and a design-doc section.
2. One public matcher, `FuzzyMatcher`, in core (`Darkraise.Text.Matching`), with no UI dependency.
3. Three internal extractions so the new controls reuse painting instead of copying it: Slider's rail, tick and thumb painting; `TagChip`'s pill painting; `Kbd`'s cap painting. One shared algorithm: the breadcrumb collapse, out of `FileBrowserLogic`.
4. The catalog and the design index list the seven as shipping, and the SettingRow listing error is fixed.

Non-goals:

- Draml markup registration and `DruiSchema.xsd` entries. None of the seven joins `DramlEmitSchema`, so the schema parity tests are untouched.
- Built-in empty-content slots on `DataGrid`, `ListBox` and `TreeView`.
- A framework command registry or a framework-bound Ctrl+K. The app opens the palette from its own shortcut.
- The Win key in `KeyChord` or HotkeyInput: the Windows shell intercepts most Win chords before an application sees them.
- Migrating consumers. The modder (`../darkraise-modder`), darkfoto, the showcase's hand-built breadcrumb (`DashboardShellViewModel`) and `PlaceholderPane` stay as they are.
- A new HWND of any kind. Every popup used here already exists (`DropdownMenu`, the topmost overlay layer).

## 2. Sources of truth

The design docs under `docs/win32ui/design` own visuals, states, motion, copy and keyboard behaviour. This spec owns the public API, the reuse, the departures listed below and the acceptance tests. Where they conflict, this spec wins and the part updates the design doc to match.

| Control | Design-doc section | State today |
|---|---|---|
| SplitButton | `actions.md`, SplitButton | Deleted in `ef14ffef`; restore it from `git show ef14ffef^:docs/win32ui/design/actions.md` |
| Breadcrumb | `navigation.md`, new section | Only the file-dialog bar in `modals.md` (around line 494) |
| CommandPalette | `overlays.md`, new section | Scattered rules: `layout.md` (Label match highlight), `navigation.md` (Ctrl+K hint) |
| EmptyState | `feedback.md`, new section | The Center empty-state recipe in `layout.md` (around line 236) and design-system §9 |
| RangeSlider | `range-pickers.md`, RangeSlider | Spec-complete |
| HotkeyInput | `text-input.md`, HotkeyInput | Spec-complete |
| FilterChip | `selection.md`, FilterChip | Spec-complete |

New sections follow the template in `docs/win32ui/extending-controls.md` §4.5 (Purpose & when to use, Anatomy, Variants & sizes, States, Motion, Content & copy, Keyboard & accessibility, Do / Don't, D2D notes). Each existing section's status line changes from "proposed" to shipped.

Departures from the design docs, decided here:

1. **RangeSlider track click.** The Anatomy says a track click does not jump a thumb; the Motion section says the nearer thumb eases to the point. Ruling: pressing on the track grabs the nearer thumb, which eases to the press point over 150 ms and then follows the drag.
2. **RangeSlider merged tooltip** is painted inside the control, as Slider's value bubble is, not as the "single overlay window" the D2D notes describe.
3. **FilterChip check.** The selected check is mandatory in Filter mode, not optional, so selection is never colour-only (finding S1 of `docs/win32ui/reviews/2026-07-07-design-signoff-review.md`). The doc's "not a `Radius*` step" wording becomes `RadiusPill`.
4. **CommandPalette shortcut column** renders shortcut text in `ForegroundMuted`, as `DropdownMenu`'s shortcut column does, not as `Kbd` caps.

## 3. Shared conventions

- Every control is HWND-free and paints through the existing render host. Visual-state setters follow the Win32UI contracts in `CLAUDE.md`: `Invalidate()` for paint-only state, `InvalidateBoxStyle()` when the state feeds `ComputeBoxStyle`, plus `RequestHostLayout()` when the measured size changes.
- Sizes use the cell ladder (`CellSm` 24, `Cell` 32, `CellLg` 40). Motion uses the design-system durations and honours reduced motion.
- Each control's factory lives in its own `src/Darkraise.Win32UI/Builder/View.<Control>.cs` partial file. A control with configuration beyond two or three properties gets a `<Control>Builder : ViewBuilder<<Control>, <Control>Builder>`; the others get a one-line factory returning the control, as `View.Kbd` and `View.Toggle` do.
- Tests are window-free, in the style of `tests/Darkraise.Win32UI.Tests/ToggleTests.cs`: `[Collection("ThemeManager")]` where theme tokens are read, state assertions on `CurrentBoxStyle`, paint assertions through `RecordingDrawingContext`, and `internal …ForTest` seams to drive input. No test creates a popup or window HWND; menus are driven through the existing `*ForTest` seams.
- Demo entries follow the `/demo-entry` skill: `ComponentDemos.Section(heading, code, …)` so each section has its code popover.

## 4. SplitButton

A container holding an internal two-segment `ButtonGroup`, so the fusing, seam, per-corner radius, focus z-order and Left/Right movement already in `ButtonGroup.cs` and `Button.cs` apply unchanged.

API:

```csharp
public enum SplitButtonVariant { Primary, Secondary }

public sealed class SplitButton : Control
{
    public string Text { get; set; }
    public IconKind? Icon { get; set; }
    public SplitButtonVariant Variant { get; set; }   // default Primary
    public ButtonSize Size { get; set; }               // Sm, Md, Lg
    public bool IsBusy { get; set; }
    public ICommand? Command { get; set; }
    public string ChevronTooltip { get; set; }         // default "More options"
    public DropdownMenu Menu { get; }                  // AddItem / AddSeparator on it
    public event Action? Click;
}
```

Behaviour:

- The action segment acts on click; it never opens the menu. The chevron segment opens `Menu`, placed `BottomEnd` of the whole control's rectangle, so the panel's right edge aligns with the chevron.
- The chevron holds its pressed fill while the menu is open. This needs an internal latch on `Button` (a pressed-while-open flag read by `GetColors`), set and cleared from `Menu.Opened` and `Menu.Closed`.
- `IsBusy` swaps the action segment to its spinner; the chevron stays live.
- `Enabled = false` disables both segments.
- Two tab stops, action first. Space or Enter on the action fires `Click`. Space, Enter, Down or Alt+Down (`VirtualKeys.AltDown`) on the chevron opens the menu with its first row highlighted. Esc closes it and returns focus to the chevron.
- The divider is the on-colour hairline at 25% on Primary and `Border` on Secondary, which `ButtonGroup` already paints for those variants.

Tests: the action fires `Click` without opening the menu; the chevron opens the menu anchored bottom-end of the whole control; the latch holds while open and clears on close; busy affects only the action segment; tab order; Down and Alt+Down open the menu; disabled blocks both segments.

## 5. Breadcrumb

API:

```csharp
public sealed record BreadcrumbItem(string Label, IconKind? Icon = null, object? Tag = null);

public enum BreadcrumbSize { Sm, Md }

public sealed class Breadcrumb : Control
{
    public IReadOnlyList<BreadcrumbItem> Items { get; set; }
    public BreadcrumbSize Size { get; set; }           // default Md
    public event Action<BreadcrumbItem>? ItemClicked;
}
```

Behaviour:

- Segments are text buttons joined by 16px chevron glyphs in `ForegroundSubtle`. The last item is the current page: Emphasis weight, `Foreground`, not clickable, and it raises no event.
- A label shows in full up to 160px, then truncates in the middle.
- When the full trail does not fit, the root and the current item stay and the middle collapses into one "…" chip. The chip opens a `DropdownMenu` listing the hidden items in trail order; choosing one raises `ItemClicked`.
- The control is one tab stop. Left and Right move a visible focus between clickable segments, including the "…" chip; Enter or Space activates; Home and End go to the first and last clickable segment.
- An empty `Items` measures to zero width and paints nothing.

Reuse:

- `FileBrowserLogic.CollapseBreadcrumb` moves to an internal `BreadcrumbCollapse` helper next to `Breadcrumb`; `FileBrowserLogic` keeps a forwarding call or its callers move to the helper.
- `Dialogs/BreadcrumbBar.cs` becomes a file-browser wrapper that hosts a `Breadcrumb` and keeps its own parts: the root's monitor icon (passed as the first item's `Icon`), the 28px edit area at the right end, `SegmentClicked(string path)` (mapped from `ItemClicked` through `Tag`) and `EditRequested`. Its labels gain the middle truncation, which closes the hard-clip entry in `docs/win32ui/known-limitations.md`.

Tests: collapse keeps the root and the current item; the "…" menu lists exactly the hidden items in order; truncation at 160px; the current item raises nothing; keyboard movement and activation; the existing `BreadcrumbBarTests` and `FileBrowserLogicTests` stay green, edited only where the moved helper changes a call.

## 6. EmptyState

The `PlaceholderPane` recipe from the showcase, promoted and aligned with the design-system rules.

API:

```csharp
public enum EmptyStateKind { Functional, Illustrative }

public sealed class EmptyState : Control
{
    public IconKind? Icon { get; set; }
    public string Text { get; set; }                   // the one line
    public string? Hint { get; set; }                  // optional second line
    public string? ActionText { get; set; }            // the action shows only when set
    public EmptyStateKind Kind { get; set; }           // default Functional
    public event Action? Action;
}
```

Behaviour:

- A centred vertical stack at `Gap.Sm`, at most 360px wide: the icon, the line in Body `ForegroundMuted`, the hint in Small `ForegroundSubtle`, then a Secondary `Button` at a `SpacingMd` gap.
- Functional draws a 20px outline icon in `ForegroundMuted`; Illustrative draws a 48px icon in `ForegroundSubtle`, never `Primary`.
- When the control becomes visible it fades in over 180 ms (the fade half of Pop); reduced motion shows it at once.
- The copy rules (at most 60 characters, no period, the action restates the verb) are documented and demonstrated, not enforced at run time.

- The control stretches to fill the space its parent gives it and centres the stack in both axes, as `Center` does. A minimum height is the base `Control.MinHeight` in pixels; `Center` has no height enum, and none is added.

Tests: the stack is centred and capped at 360px; the icon size and colour per kind; the hint and the action are absent when unset; `Action` fires on the button; the fade runs once per show.

## 7. FilterChip and FilterChipGroup

API:

```csharp
public enum FilterChipMode { Filter, Removable, Assist, Choice, Dropdown }

public sealed class FilterChip : Control
{
    public string Text { get; set; }
    public IconKind? Icon { get; set; }
    public FilterChipMode Mode { get; set; }           // default Filter
    public bool IsSelected { get; set; }
    public int? Count { get; set; }                    // optional muted count segment
    public bool IsBusy { get; set; }
    public bool Dense { get; set; }                    // CellSm, no leading slot
    public DropdownMenu? Menu { get; set; }            // Dropdown mode
    public event Action? Click;
    public event Action? SelectedChanged;
    public event Action? RemoveRequested;
}

public sealed class FilterChipGroup : Control
{
    public bool SingleSelection { get; set; }          // true for Choice chips
    public IList<FilterChip> Chips { get; }
    public FilterChip? SelectedChip { get; }           // meaningful when SingleSelection
    public event Action? SelectionChanged;
}
```

Behaviour per mode:

| Mode | Click on the body | Trailing slot |
|---|---|---|
| Filter | toggles `IsSelected`, raises `SelectedChanged` | count, when set |
| Removable | toggles like Filter | × glyph; a click on it raises `RemoveRequested` and does not toggle |
| Assist | raises `Click`; never stays selected | none |
| Choice | selects (never deselects); the group clears the others | none |
| Dropdown | opens `Menu`, or raises `Click` when `Menu` is null | chevron |

- Selected: the 14% selection fill, a `Primary` border and `Foreground` text. In Filter, Removable and Choice modes the 16px leading check shows when selected; its width is reserved at rest so toggling never reflows the bar. A hovered selected chip paints its neutral hover step beneath the constant selection fill; the accent alpha never deepens.
- Dense chips drop the leading slot, including the check; a dense selected chip relies on fill and border, and the design doc says dense chips are for toolbar rows where that is acceptable.
- Removal is the app's job: `RemoveRequested` fires, and the app removes the chip, which plays the 150 ms fade and scale to 0.9 before it leaves the layout.
- `FilterChipGroup` lays chips out with `FlowLayout` (wrapping). With `SingleSelection` it is one tab stop, arrows move selection and focus together, and `SelectionChanged` fires; otherwise every chip is its own tab stop and Left and Right move focus.
- Painting moves out of `TagChip.cs` into an internal shared chip painter used by both `TagChip` and `FilterChip`. `TagChip` keeps its own behaviour.

Tests: each mode's click result per the table; the × raises `RemoveRequested` without toggling; the check shows when selected and its width is reserved at rest; the hover-under-selection fill keeps alpha 36; single-selection groups keep exactly one selected and rove focus; disabled chips ignore input; the existing `TagsInput` and `TagChip` tests stay green.

## 8. RangeSlider

API:

```csharp
public enum RangeSliderSize { Sm, Md, Lg }

public sealed class RangeSlider : Control
{
    public double Low { get; set; }
    public double High { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public double Step { get; set; }
    public double MinGap { get; set; }                 // default 0
    public Orientation Orientation { get; set; }
    public RangeSliderSize Size { get; set; }          // default Md
    public bool ShowTicks { get; set; }
    public bool ShowValueTooltip { get; set; }
    public string ValueFormat { get; set; }
    public event Action? RangeChanged;
    public event Action? DragCompleted;
    public event Action? DragCancelled;
}
```

Plus `BindingExtensions.Bind(this RangeSlider, …)` taking a low and a high double property, following the existing `Bind(this Slider, …)`.

Behaviour:

- Values clamp to `[Min, Max]`, snap to `Step`, and keep `High - Low >= MinGap`. Setting `Low` above `High - MinGap` clamps `Low`; it never pushes `High`.
- Pointer: a press anywhere grabs the nearer thumb. When both thumbs sit at the same point, a press on the `Max` side of them grabs the high thumb and any other press grabs the low thumb. On the track the grabbed thumb eases to the press point over 150 ms, then follows the drag live. A dragged thumb stops at its neighbour plus `MinGap`; thumbs never swap identity.
- Keyboard: two tab stops, low then high. Arrows move one `Step`; Shift+arrow and Page Up/Down move ten. Home and End go to the thumb's own limits: the low thumb's End is `High - MinGap`, the high thumb's Home is `Low + MinGap`.
- Esc during a drag restores that thumb's pre-drag value and raises `DragCancelled`. Capture loss also cancels.
- Tooltips: with `ShowValueTooltip`, each dragged or focused thumb shows its bubble; when the two bubbles would overlap they merge into one "low – high" pill centred on the band, crossfading over 90 ms.
- Rail, band between the thumb centres with squared ends, and thumbs drawn with the 1px stroke that keeps a touching pair readable, per `range-pickers.md`.
- Reuse: Slider's rail, tick, thumb and value-bubble painting moves out of `Slider.cs` into an internal shared painter. Slider's existing tests stay green without edits.

Tests: nearer-thumb grab including the tie rule; the ease then drag; no crossing with `MinGap` 0 and greater than 0; property clamping never pushes the other end; per-thumb Home and End; Esc restores only the dragged thumb; the merge threshold; vertical orientation puts low at the bottom; disabled ignores input.

## 9. HotkeyInput

API:

```csharp
public enum HotkeyInputMode { Default, ChordRequired, Sequence }
public enum HotkeyInputSize { Md, Lg }

public sealed class HotkeyInput : Control
{
    public KeySequence? Value { get; set; }            // the existing CodeEditorKeymap.KeySequence
    public HotkeyInputMode Mode { get; set; }
    public HotkeyInputSize Size { get; set; }          // default Md
    public string Placeholder { get; set; }            // default "Press a shortcut"
    public Func<KeySequence, string?>? ConflictCheck { get; set; }  // returns the owner's name, or null
    public TimeSpan SecondStrokeTimeout { get; set; }  // default 1.5 s
    public bool IsRecording { get; }
    public string? ConflictOwner { get; }
    public void StartRecording();
    public void CancelRecording();
    public event Action? ValueChanged;
}
```

Recording:

- Idle, the control is an ordinary tab stop; Tab passes through. A click, or Enter or Space while focused, starts recording. Losing focus cancels recording.
- While recording, every key is swallowed, including Tab and Enter. Modifier-only presses show a live preview ("Ctrl+…") and commit nothing. The first non-modifier key forms a chord from the held Ctrl, Shift and Alt.
- Default commits that chord. ChordRequired rejects a chord with neither Ctrl nor Alt, shows the error, and keeps recording. Sequence holds the first chord for `SecondStrokeTimeout`: a second chord commits the pair, and the timeout commits the first chord alone.
- A bare Esc cancels and restores the previous value. The trailing × clears `Value` to null and raises `ValueChanged`.
- On commit `Value` changes and `ValueChanged` fires. When `ConflictCheck` returns an owner, the control shows the Invalid state and the message "{chord} is already used by {owner}." and exposes `ConflictOwner`. The app keeps or reverts the value.

Routing (the one change to shared input code):

- `Control` gains `internal virtual bool YieldsPreviewChords => false`. `HotkeyInput` returns `IsRecording`, and also returns `IsRecording` from `CapturesNativeInput`, so the window's native-input path delivers every key message to it, Alt (system) keys included.
- `Window.TryDispatchNativeKey` skips `DispatchPreviewChord` when the target yields. Nothing changes for any other target, and the `WM_KEYDOWN` and `WM_SYSKEYDOWN` paths in `Window.cs` are untouched because a native-input target never reaches them.

Caps: the binding, the live preview and the conflict message's chord draw with `Kbd`'s cap painter, moved out of `Kbd.cs` into an internal shared painter. The trailing slot shows the keyboard glyph idle, the pulsing record dot while recording (1 to 0.4 to 1 over 1200 ms) and the × when a value is set, per `text-input.md`.

Tests: chord commit; modifier-only preview commits nothing; ChordRequired rejection keeps recording; the sequence pair and the timeout single; Esc cancel restores; × clears; the conflict message and `ConflictOwner`; losing focus cancels; with an `AppPreviewKeyDown` hook that claims Ctrl+S, a recording control records Ctrl+S and the hook is not invoked, while an idle control lets the hook claim it.

## 10. CommandPalette

### 10.1 FuzzyMatcher (core)

```csharp
namespace Darkraise.Text.Matching;

public readonly record struct MatchSpan(int Start, int Length);
public sealed record FuzzyMatch(int Score, IReadOnlyList<MatchSpan> Spans);

public static class FuzzyMatcher
{
    public static FuzzyMatch? Match(string query, string candidate);
}
```

- Case-insensitive subsequence matching using invariant culture. Null when any query character is unmatched; an empty query matches everything with score 0 and no spans.
- Scoring, highest first: an exact match, then a prefix, then matches starting at word boundaries (after a space, `-`, `_`, `:`, `/`, `.`, or a lower-to-upper camelCase change), then scattered matches. Consecutive matched characters earn a run bonus; gaps and a late first match cost a penalty. The matcher prefers the alignment with the highest score, not the first greedy one.
- Deterministic: the same inputs always give the same score and spans. Spans are merged and ordered.

Tests (core `tests/Darkraise.Tests/Text`): exact over prefix over boundary over scattered; camelCase boundaries; run bonus; the best alignment beats the greedy one; non-matches return null; spans are merged and ordered; empty query.

### 10.2 The control

API:

```csharp
public sealed record CommandPaletteItem(string Label)
{
    public string? Detail { get; init; }
    public IconKind? Icon { get; init; }
    public string? Shortcut { get; init; }
    public string? Group { get; init; }
    public Action? Invoke { get; init; }
    public object? Tag { get; init; }
}

public interface ICommandPaletteSource
{
    string? Prefix { get; }                            // null for the default source
    string Title { get; }
    string Placeholder { get; }
    Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default);
}

public sealed class CommandPalette
{
    public IList<ICommandPaletteSource> Sources { get; }
    public int MaxResults { get; set; }                // default 200
    public bool IsOpen { get; }
    public void Open(Window owner);
    public void Close();
    public event Action<CommandPaletteItem>? ItemInvoked;
    public event Action? Closed;
}
```

`CommandPalette` is a controller, not a `Control`: an app holds one and opens it on demand, and it owns an internal overlay control. Overlay: a topmost overlay in the `ModalDialog` style (`IsTopmostOverlay`, focus trapped, `ModalDialog`'s backdrop), 640 wide, its top edge at 20% of the window's height, holding a search field over a grouped result list, at most 420 tall. It is not a `Popover`, so it centres on the app rather than on an anchor and has no trigger-toggle behaviour.

Sources and loading:

- The default source is the one with a null `Prefix`. When the query starts with another source's prefix, that source is active and the prefix is stripped before matching.
- A source's items load once per opening, on first activation, with the status "Loading…". Switching source or closing cancels a pending load through its token; a stale result is dropped.
- A source that throws shows its message in the status line and no rows.

Results:

- Each item's `Label` is matched with `FuzzyMatcher`. With a query, rows are grouped by `Group`, groups are ordered by their best score, and rows within a group by score, then by source order. With no query, source order is kept and groups appear in first-seen order. Group headers show only when more than one group is present.
- Results are capped at `MaxResults`; the status reads "{shown} of {total}" when capped and "No matching results" when empty.
- Rows: the icon, the label with every span highlighted, the muted detail, and the shortcut text right-aligned in `ForegroundMuted`. The first row is highlighted after every query change.
- `Highlight` gains `public IReadOnlyList<MatchSpan>? Ranges` (when set it overrides `Query`), and the palette's rows use the same internal painter.

Keyboard: Up and Down move the highlight and wrap; Page Up and Page Down move by the visible page; Enter invokes the highlighted row (its `Invoke`, then `ItemInvoked`) and closes; Esc closes. Closing returns focus to the control that had it before `Open`.

Tests: prefix switching strips the prefix; the default source applies without one; load once per opening; cancellation drops a stale load; a throwing source shows its message; grouping and ordering with and without a query; the cap status; wrap navigation and paging; Enter invokes and closes; Esc returns focus; `Highlight.Ranges` paints each span.

## 11. Parallel decomposition

| Part | Wave | Owns | Consumes |
|---|---|---|---|
| Foundation | 0, alone | `Builder/View.cs` (made `static partial`, no other change) | — |
| SplitButton | 1 | new `SplitButton*` files; `Button.cs`, `ButtonGroup.cs`; `Builder/View.SplitButton.cs`; `ButtonsDemos.cs`; `actions.md` | foundation |
| Breadcrumb | 1 | new `Breadcrumb*` files; `Dialogs/BreadcrumbBar.cs`, `FileBrowserLogic.cs`, `FileBrowserView.cs`; `Builder/View.Breadcrumb.cs`; `NavigationDemos.cs`; `navigation.md`, `modals.md`, `known-limitations.md` | foundation |
| CommandPalette | 1 | new `CommandPalette*` files; core `Text/Matching/*`; `Highlight.cs`; `Builder/View.CommandPalette.cs`; `OverlayDemos.cs`; `overlays.md`, `layout.md` (the Label match-highlight passage only) | foundation |
| EmptyState | 1 | new `EmptyState*` files; `Builder/View.EmptyState.cs`; `FeedbackDemos.cs`; `feedback.md` | foundation |
| RangeSlider | 1 | new `RangeSlider*` files; `Slider.cs`; `Binding/BindingExtensions.cs`; `Builder/View.RangeSlider.cs`; `RangeDemos.cs`; `range-pickers.md` | foundation |
| FilterChip | 1 | new `FilterChip*` files; `TagChip.cs`; `Builder/View.FilterChip.cs`; `SelectionDemos.cs`; `selection.md` | foundation |
| HotkeyInput | 2, alone | new `HotkeyInput*` files; `Window.NativeInput.cs`, `Control.NativeInput.cs`; `Kbd.cs`; `Builder/View.HotkeyInput.cs`; `TextInputDemos.cs`; `text-input.md` | foundation |
| Closing | 3 | `controls-catalog.md`, `docs/win32ui/design/README.md`, the item register, row 154 of the cross-platform register | every part |

- `layout.md` has one owner in wave 1: the CommandPalette part, which touches only the Label match-highlight passage. EmptyState's design section goes in `feedback.md`, and it does not edit `layout.md`'s Center section.
- New test files are named after their control and owned by its part. FuzzyMatcher's tests belong to the CommandPalette part.
- Wave 1 parts share no runtime state beyond the `ThemeManager` collection, which already runs serially. HotkeyInput runs alone because its change reaches every window's key path.
- A part that finds it needs a file it does not own stops and reports, rather than editing it.

## 12. Acceptance

Per part:

1. The tests named in its section pass, and the full Win32UI suite (and core, for the CommandPalette part) passes after its wave merges.
2. `tools/warnings.sh win32ui` reports no new warnings in the files it owns, and `tools/warnings.sh core` none in `Text/Matching` for the CommandPalette part.
3. A demo entry with a code popover for every variant, size and state, and a dark and light capture of that page (`tools/capture.sh --mode dark,light "<Page>"`) that has been opened and looked at.
4. Its design-doc section is written or updated in the template, with its status line set to shipped and the departures in section 2 recorded.

Closing part:

1. `controls-catalog.md` lists the seven in their categories (SplitButton under Actions, Breadcrumb under Navigation, CommandPalette under Overlays, EmptyState under Feedback, RangeSlider under Range & pickers, HotkeyInput under Text input, FilterChip under Selection), each row in the catalog's column format; the total reads 116 controls across 16 categories; the Proposed table keeps no shipped control, SettingRow included; the Guidance paragraph no longer calls these controls proposed.
2. `docs/win32ui/design/README.md` lists all seven, and `actions.md`'s "compose a `Button` with a `DropdownMenu`" passages point to SplitButton.
3. All three suites pass (`tools/test.sh --project all`, with `--exclude-trait Category=Corpus` where the corpus is not checked out).
4. Rows 1 to 8 of `docs/superpowers/registers/2026-10-17-proposed-controls.md` are done, and row 154 of the cross-platform register is closed.

## 13. Files

New source: `src/Darkraise.Win32UI/Controls/{SplitButton,SplitButtonVariant,Breadcrumb,BreadcrumbItem,BreadcrumbCollapse,EmptyState,FilterChip,FilterChipGroup,FilterChipMode,RangeSlider,HotkeyInput,CommandPalette,CommandPaletteItem,ICommandPaletteSource}.cs` and the internal painters (`SliderPainter`, `ChipPainter`, `KbdCapPainter`); `src/Darkraise/Text/Matching/{FuzzyMatcher,FuzzyMatch,MatchSpan}.cs`; `src/Darkraise.Win32UI/Builder/View.<Control>.cs` for each control. Exact file splits inside a part are the part's choice.

Changed source: `Builder/View.cs`, `Button.cs`, `ButtonGroup.cs`, `Dialogs/BreadcrumbBar.cs`, `Dialogs/FileBrowserLogic.cs`, `Dialogs/FileBrowserView.cs`, `Highlight.cs`, `Slider.cs`, `Binding/BindingExtensions.cs`, `TagChip.cs`, `Kbd.cs`, `Window.NativeInput.cs`, `Control.NativeInput.cs`.

Demos: `samples/Darkraise.Win32UIDemo/Demos/{Buttons,Navigation,Overlay,Feedback,Range,Selection,TextInput}Demos.cs`.

Docs: `docs/win32ui/design/{actions,navigation,modals,overlays,layout,feedback,range-pickers,selection,text-input,controls-catalog,README}.md`, `docs/win32ui/known-limitations.md`.
