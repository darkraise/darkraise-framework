# Win32UI layout contract: margins in every layout, padding in every measure

**Execution strategy:** sequential — the layouts land first so the control audit and the before/after capture diff judge the final layout rules; the work is one chain, and the diff compares one whole state against another.

**Revision 2 (2026-10-17):** folds in a Fable review (verdict "ready after the listed changes", ten findings, all accepted).

**Source:** editor redesign register row 36 (`docs/superpowers/registers/2026-10-14-editor-redesign.md`), found 2026-10-17 through the rail flyout rows: their glyph and chord margins never applied, and a padded `Label` was clipped. Owner rulings 2026-10-17: scope is "margins everywhere, padding audit" (not a base measure change, not only the two found defects); execution is sequential.

## 1. Problem

Two halves of the box model are honoured only in places.

- **Margins.** `StackLayout`, `FlowLayout`, `ToolBarLayout` and `UniformGridLayout` reserve a child's `Margin`; `DockLayout`, `GridLayout` and `CanvasLayout` ignore it. A margin set on a docked, gridded or canvas child silently does nothing.
- **Padding.** `Control.OnPaintContent` receives the content box, inside border and padding (`Control.cs`, the `contentArea` remark). A control that sizes itself from its content but leaves its own padding and border out of `MeasureOverride` is arranged too small and paints clipped. `Label` is one such control; 41 of the 71 `MeasureOverride` files under `src/Darkraise.Win32UI/Controls` never mention `Padding`.

Both are framework contract defects: consumers (darkfoto and the modder, through source project references) write margins and padding expecting them to work.

## 2. Goals and non-goals

Goals:

- Every one of the seven `ILayoutManager` implementations in `src/Darkraise.Win32UI/Layout` honours child margins with one rule (§3).
- Every control that paints inside its content box and sizes itself from its content measures its padding and border (§4).
- Nothing that renders correctly today changes except where an authored margin or padding now shows (§5).

Non-goals:

- Changing `Control.Measure` to add padding for every control (owner ruled against it).
- Negative margins.
- `Layout/Graph` and `Layout/Responsive`: neither contains an `ILayoutManager`.
- Re-auditing the 30 controls that already reference `Padding` in their measure file. The filter is textual (`TextBox` references `InnerTextPadding`; `CodeDisplay` is a partial class whose other file mentions `Padding`), so any padding-shaped or border-width miss noticed among the 30 is logged as its own register row, not fixed here.

## 3. The margin rule and the layouts

A child's margin is space outside its box that every layout reserves. Measure offers the child the available space minus its margin and reports the child's size plus its margin. Arrange places the child in its slot deflated by its margin. A margin larger than the space clamps the child to zero, never negative. A hidden child reserves nothing, margin included.

- **`DockLayout`.** A docked child consumes its size plus its margin along its docking edge, and its margin also deflates it across the other axis (a Top child's left and right margins narrow it). The arrange clamp `Math.Min(desired, remaining)` becomes a clamp against `Deflate(remaining, margin)`; `remaining` advances by the desired size plus the margin on the docking axis only. The Fill child is arranged into the remaining rectangle deflated by its margin. Measure accumulates the same quantities, so `consumedWidth`, `consumedHeight` and the desired extents include margins.
- **`GridLayout`.** Span handling is unchanged: `CalculateSizes` still attributes a child only to its start track, and no span distribution is added. The constraint passed to the child inside `CalculateSizes` is deflated by its margin on both axes, and the margin-inclusive size goes to the start track. Arrange (which does not measure) places the child in its cell rectangle deflated by its margin.
- **`CanvasLayout`.** A child anchored by Left and Top lands at the anchor plus its left and top margin; Right and Bottom anchors are moved inward by the right and bottom margin. A child stretched between Left and Right (or Top and Bottom) is deflated by its margin on that axis. The measured extent stays the extent of Left/Top-anchored children (still measured unbounded), now plus their margins; Right/Bottom-anchored children still do not contribute, as today.
- **The no-layout container path.** `ContainerControl.MeasureOverride` with `Layout == null` (and `Panel`'s equivalent) already adds child margins, but `ArrangeFill` ignores them: the Measure/Arrange disagreement this spec forbids. `ArrangeFill` is brought under the rule and arranges each child into its slot deflated by its margin. `FileBrowserView`'s `_list` (margin `0,4,12,4` inside `listHost`) is the known consumer.

A shared internal helper, `MarginMath` in `src/Darkraise.Win32UI/Layout/MarginMath.cs`, holds `Shrink(Size, Margin)`, `Grow(Size, Margin)` and `Deflate(Rectangle, Margin)`, each clamping at zero. The three changed layouts use it. The four layouts that already honour margins switch to it only where the swap is one line and changes no behaviour.

## 4. The padding rule and the audit

A control that paints inside its content box and sizes itself from its content reports that content size plus its own `Padding` and its border thickness. An explicit `Width` or `Height` still wins as given (border-box sizing, as `Label` already does with `HasExplicitWidth`).

A protected helper, `Control.InflateByBoxInsets(Size content)`, returns the content size plus `Padding.Horizontal` and `Padding.Vertical` plus the border the renderer insets by. It must equal what `VisualTreeRenderer.ComputeContentArea` subtracts, so it reads the same data the same way:

- the control's cached resting style (the resting value behind `CurrentBoxStyle`, built through `BuildBoxStyle` so the consumer `BorderThickness`/`BorderColor` overrides from `ApplyBorderOverrides` are included), initialised on first use; never the live `BoxTransition` value, and never a fresh `ComputeBoxStyle()` call, which skips the overrides and allocates on every measure (`DockLayout` and `GridLayout` measure a child two to four times per pass);
- `EffectiveBorderThickness`, per edge, rounded the way `ComputeContentArea` rounds it.

The renderer's rule is the one rule. `Panel.BorderLayoutInset` measures only the `BorderThickness` override, not `BorderWidth`; that divergence is logged as its own register row, not fixed here. `Control.Measure` clamps after `MeasureOverride`, so `MinWidth`, `MaxWidth`, `MinHeight` and `MaxHeight` bound the border-box, padding included.

A Fix control whose border width varies with state (for example `ColorPickerParts`' `_active ? 2f : 1f`, `CodeDisplay`'s `_showBorder ? BorderW : 0`) must also make that state's setter call `RequestHostLayout()`, since today it only calls `InvalidateBoxStyle()`. Measuring reads theme tokens (`ThemeManager.Current` throws before `Initialize`), so every test of a Fix control runs in `[Collection("ThemeManager")]`. Controls marked Fix call the helper on the content-sized part of their result. Controls whose size ramp adds its own token-derived padding (Badge, Kbd, Button and the like) are not touched.

`Label`: measures text plus padding and border; when `Wrap` is on, it wraps at the available (or explicit) width minus padding and border, matching where it paints.

### 4.1 Audit list

Each file gets exactly one verdict in the plan's first task, with a one-line reason:

- **Fix** — paints inside its content box, sizes from content, can carry padding, and its own geometry and hit-testing derive from the same inset the renderer uses. A control whose row, caret or hit geometry ignores `Padding` (for example `ListBox`'s `RowContentRect`, `CodeDisplay`'s caret mapping) is **Not applicable** here and gets its own register row: measuring the padding without moving that geometry widens the paint/hit mismatch.
- **Container** — derives from `Panel` or `ContainerControl` and overrides `MeasureOverride`; the check is whether the override still passes `Padding` to its layout manager or adds it itself. It is fixed if it drops it.
- **Not applicable** — fixed or explicit size, or no padding meaning (spacers, resize grips, dialogs).

The 41 files, all under `src/Darkraise.Win32UI/Controls` (subfolders included): `AlertDialog`, `AppBar`, `Animate`, `AvatarGroup`, `CardHead`, `CascadeLevelRows`, `CascadeOverlay`, `CheckBox`, `CodeDisplay`, `ColorPicker`, `ColorPickerParts` (`ColorSpectrum`), `Divider`, `DockPaneResizeGrip`, `DockPaneTrigger`, `FindReplaceBar`, `GraphZoomControls`, `Icon`, `Image`, `ImageView`, `InputGroup`, `InputOTP`, `Label`, `ListBox`, `MenuItemsView`, `Pagination`, `PickerTriggerStrip`, `ProgressBar`, `RadioButton`, `ScrubField`, `SegmentedControl`, `SegmentedDateTimeField`, `ShapeContent`, `SidebarCollapseButton`, `Slider`, `SpacerControl`, `StatusBarItem`, `TagChip`, `Textarea`, `ToggleSwitch`, `ToolBarSpacer`, `Transition`.

## 5. Verification

**Unit tests, written first** (`tests/Darkraise.Win32UI.Tests`, headless, no HWND):

- `DockLayout`: margins on each dock position and on Fill, in both Measure and Arrange; overflow clamps to zero; a hidden margined child reserves nothing.
- `GridLayout`: a margined child in a single cell and in a spanned cell, for track sizing and placement.
- `CanvasLayout`: anchored (Left/Top and Right/Bottom) and stretched children with margins, and the measured extent.
- `MarginMath`: grow, shrink and deflate, including the zero clamp.
- Each Fix control: padding grows its measured size by exactly padding plus border; an explicit size still wins. `Label` also: wrapped text wraps inside its padding.

**Demo coverage first.** `tools/capture.sh` renders only the Win32UI Demo, and `Demos/LayoutPrimitiveDemos.cs` sets no `Margin`. Before the baseline capture, add demo sections (standing rule: `ComponentDemos.Section`) with margined Dock, Grid and Canvas children and a padded `Label`, so the diff can see the change. The Showcase (`OverviewView` and the settings views) is outside the harness and is judged by one manual run of `Darkraise.Win32UIShowcase` after the change. `FileBrowserView` and `WindowDialog` are HWND dialogs outside the harness and get geometry unit tests on their docked children instead.

**Full-demo before/after capture diff.** Before the first code change, on `master`: `tools/capture.sh --all --mode dark --size 1800x1300 --out .superpowers/run/layout-before`. With no `--state`, the harness captures every state of every page that has them (`CaptureHarness`), so the Image Editor Surfaces states are included. After the last change, the same into `.superpowers/run/layout-after`. A scratch Python script (`.superpowers/run/layout-diff.py`, not committed) joins the two `manifest.tsv` files on preset, mode, page index, label and state, compares each PNG pair pixel by pixel with Pillow, and lists every pair that differs or exists on one side only. Each listed page is opened and ruled "authored margin or padding now shows" or "regression"; every regression is fixed before the plan closes, and the ruling list goes in the final task's report. Expected changes are the new margin and padding demo sections; any other changed page needs a ruling.

**Consumers.** darkfoto (`../darkfoto`) is built and its test suite run on this machine before the plan closes, with the entry point its own `CLAUDE.md` names. The modder is not built here; the changelog entry is its notice.

## 6. Cleanup and records

- The rail flyout row (`VariantRow` in `src/Darkraise.Imaging.Editor/ToolRailView.cs`) returns to a plain margin on its glyph and on its chord; the padded wrapper panel and its explanatory comment go. `AFlyoutRow_SpacesItsGlyphNameAndChord` keeps guarding the gaps.
- Workarounds whose comments become false, each ruled keep or convert in the plan: `Dialogs/FileBrowserView.cs` (the padded wrapper beside its "DockLayout ignores child margins" comment, and the comment at the file-name/filter gap), `Controls/WindowDialog.cs` (the message host's Padding and two comments citing DockLayout), `Controls/Field.cs` (the gap carried in the trailing control's `Width`), and `tests/Darkraise.Win32UI.Tests/FileBrowserViewTests.cs` (its comment). None double-spaces today (they used padding).
- `CHANGELOG.md`, `[Unreleased]` → `### Changed`: `DockLayout`, `GridLayout`, `CanvasLayout` and the no-layout container path honour child margins; controls that size from content now measure their padding and border (with the list of controls fixed). It names `.drui` markup too: `DramlBuilder` maps `Margin` attributes, so a docked child's markup margin now shifts it.
- Register row 36: Assigned to this spec once written; closed by the plan with the diff rulings.

## 7. Files

- `src/Darkraise.Win32UI/Layout/MarginMath.cs` (new), `DockLayout.cs`, `GridLayout.cs`, `CanvasLayout.cs`; one-line swaps in `StackLayout.cs`, `FlowLayout.cs`, `ToolBarLayout.cs`, `UniformGridLayout.cs` where they apply.
- `src/Darkraise.Win32UI/Controls/Control.cs` (`InflateByBoxInsets`), `ContainerControl.cs` (`ArrangeFill`).
- New margin and padding sections in `samples/Darkraise.Win32UIDemo/Demos/LayoutPrimitiveDemos.cs`.
- The workaround files of section 6 (`FileBrowserView.cs`, `WindowDialog.cs`, `Field.cs`, `FileBrowserViewTests.cs`).
- The Fix and Container files from §4.1, decided by the audit task.
- `src/Darkraise.Imaging.Editor/ToolRailView.cs` (cleanup).
- `CHANGELOG.md`.
- Tests under `tests/Darkraise.Win32UI.Tests/Layout` and alongside each fixed control's existing tests.
