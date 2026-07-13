# Win32UI 1.0 — Known Limitations

An honest accounting of what `Darkraise.Win32UI` 1.0 does not do, so you can decide up front whether it fits your
application. Each item states the current behavior as implemented in the code, not aspirations.

## 1. Accessibility: no UI Automation / screen-reader support

Win32UI controls are custom-drawn visual nodes rendered by Direct2D inside a single top-level window HWND. They are not
HWND-backed child windows, and the framework implements no accessibility provider of any kind: there is no `WM_GETOBJECT`
handling and no `IRawElementProviderSimple` / `IAccessible` implementation anywhere in the project. Assistive technology
(Narrator, NVDA, JAWS, UI Automation test tooling) sees one opaque window with no children. The only elements a screen
reader can find are the native `EDIT` controls hosted by `TextBox` (and, offscreen, `Textarea`).

Keyboard navigation itself does work: `InputRouter.HandleKeyDown` routes Tab / Shift+Tab through
`FocusManager.GetNextFocusable` to move focus across the control tree, Ctrl+Tab is forwarded to the focused control
(`TabControl` uses it for tab cycling), a focused editor can claim Tab for indentation via `WantsTabKey`, keyboard-driven
focus shows a focus-visible ring, and individual controls handle arrows / Enter / Space in their own `OnKeyDown`. What is
missing is the programmatic accessibility tree on top of that.

Do not choose Win32UI 1.0 for applications with accessibility-compliance requirements (Section 508, EN 301 549, WCAG-based
procurement rules).

## 2. IME / CJK text input

Support depends on how a control takes text input:

- **`TextBox`** hosts a real, visible, in-place Win32 `EDIT` child control and therefore inherits standard IME behavior —
  CJK composition works as in any native edit field.
- **`Textarea`** also hosts a real `EDIT`, but keeps it moved offscreen (at −9999,−9999) as a text/layout model while
  Direct2D paints the visible lines. Committed text arrives correctly, but the IME composition UI anchors to the offscreen
  `EDIT` caret, so the composition window does not appear at the visible caret position.
- **`CodeDisplay`** (the code editor) and **`InputOTP`** are fully custom-drawn and receive text only as translated
  `WM_CHAR` characters through `InputRouter.HandleChar`. The framework contains no `WM_IME_*` message handling and never
  calls `ImmSetCompositionWindow`, so at best the IME shows its default floating composition window somewhere other than
  the caret, and only the final committed characters reach the control. Any custom control that reads text via `OnChar`
  shares this limitation.

If your application needs first-class CJK input, restrict text entry to `TextBox` in 1.0.

## 3. Process architecture: x64 / ARM64 only

32-bit (x86) processes are not supported. `NativeMethods.User32.cs` (lines 191–195) declares direct imports of
`SetWindowLongPtrW` / `GetWindowLongPtrW`; the 32-bit `user32.dll` does not export these entry points (they are header
macros in 32-bit SDK builds), so the first call in an x86 process throws `EntryPointNotFoundException` deep inside window
setup. The runtime guard fails fast at application startup with a descriptive error when the process is 32-bit instead of
letting that crash happen. Build for `x64` or `ARM64` (or AnyCPU without Prefer32Bit).

## 4. Windows version floor

The framework is designed and tested on Windows 11. The Windows 11-only DWM polish attributes it uses —
`DWMWA_WINDOW_CORNER_PREFERENCE` (33), `DWMWA_BORDER_COLOR` (34), `DWMWA_CAPTION_COLOR` (35), `DWMWA_TEXT_COLOR` (36),
all introduced in build 22000 — are guarded to no-op on Windows 10, where windows and popups fall back to system-default
square corners and default frame colors. The per-monitor-V2 DPI awareness context requires Windows 10 1703 or later. In
practice the floor is a recent Windows 10 build, but Windows 10 has not been visually validated; expect the fallback
chrome there.

## 5. Localization

- **Calendar / date controls** are culture-aware: day and month names come from `CultureInfo.CurrentCulture` by default,
  with a per-control `Culture` property to override.
- **Built-in chrome strings are English literals** with no resource-based localization pipeline: dialog button captions
  (`OK`, `Cancel`, `Yes`, `No` in `MessageDialog` / `InputDialog`) and the file-browser UI text in `FileBrowserView` are
  hardcoded.
- **No RTL layout support.** There is no `WS_EX_LAYOUTRTL` usage and no flow-direction concept; layout is left-to-right
  only.
- **Invariant-culture formatting in places.** `NumberInput` parses and formats its value with
  `CultureInfo.InvariantCulture`, as do the DataGrid inline number editor (`DataGrid.Editing.cs`), the default
  `DataGridColumn.Number` / `DataGridColumn.Date` formatters, chart tick labels (`ChartScale`), and the file-browser size
  and date strings (`FileBrowserLogic`). Locales that use a decimal comma will see (and must type) `.` decimals in these
  spots.

## 6. DPI

Per-monitor-V2 DPI scaling is implemented at the window boundary: the process declares
`DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2` at message-loop startup; the visual tree, layout, and input all run in
logical units while render targets, window sizing, mouse input, native EDIT children, and overlay windows
(popovers, menus, tooltips, banners, dialogs) convert at the boundary; `WM_DPICHANGED` rescales a live window.
Known gaps: the offscreen-EDIT measuring sandbox used by TextBox/Textarea stays logical by design; a tray-icon
context menu on a non-primary monitor with a different DPI sizes by the system scale; fractional scales render
1px hairlines antialiased rather than pixel-snapped. Automated tests run at 96 DPI, so high-DPI behavior is
verified manually — report scaling artifacts on mixed-DPI monitor setups as bugs.

## 7. Layout & render contract gaps (design-system §13)

The §13 layout & render contract marks several rules as **[gap]** — stated as the contract but not yet enforced by
the framework. Until the polish roadmap's layout phase lands, expect:

- **No shrink.** No layout manager compresses children when space is tight (there is no flexbox `flex-shrink`
  equivalent); content overflows past the container edge instead. `Stack.Wrap` and `Grid.Responsive` are
  `[Obsolete]` no-op stubs, kept only for web-API parity (1.0 keeps the classes); `Grid.Responsive` now
  defaults to `false` so a serialized/builder path never records `true` for behavior that doesn't exist.
- ~~**All-or-nothing clipping.**~~ **Resolved.** `ContainerControl.Overflow` (`Overflow.Visible` /
  `Overflow.Hidden`) lets any container opt into clipping its children to the border-inset padding box,
  overriding whatever a subclass's `ComputeBoxStyle` would otherwise compute; left unset (the default),
  each class's built-in clipping behavior is unchanged. `Overflow.Hidden` never clips the container's own
  `OnPaintContent` drawing — an owner-draw host must still clip its own painting itself. Scrollable overflow
  is `ScrollViewer`'s job (§13.4), not a value of this enum — `Scroll`/`Auto` are deliberately absent.
- ~~**No universal `Min`/`Max`.**~~ **Resolved.** `Control.MinWidth`/`MaxWidth`/`MinHeight`/`MaxHeight` (0 = unset)
  clamp every measured result through the public `Control.Measure` (max applied first, then min — min wins).
  `Popover.MaxWidth`/`MaxHeight` now read the base members (source-compatible); `Center.MinHeight` (a dead
  enum, wired to nothing) was deleted in favor of the base `MinHeight`. `StackLayout`'s cross-axis Center/End
  offsets are clamped to the Start offset (CL-8, §13.6 safe alignment) so an oversized child never goes
  negative, and a Stretch child with a cross-axis `Max` is capped to it. A Stretch child's arranged cross
  size is derived directly from the container's cross extent (capped by `Max`) and never consults the
  child's own `Min` — only the Measure path clamps to `Min`, so a Stretch child can still be arranged
  narrower than its declared `MinWidth`/`MinHeight` in a tight container. Deeper §13.5/§13.6 stretch-vs-Max
  re-flow (re-aligning siblings around a capped stretch child) is still open.
- **`max-content` only.** Hug measurement reports the unwrapped extent; there is no `min-content`, so containers
  cannot shrink children honestly.
- **No ellipsis (partially resolved).** `Label` (`Controls/Label.cs`) wires `SetTrimming` +
  `CreateEllipsisTrimmingSign` for single-line (`Wrap == false`) text — overflowing card/row/tab labels
  trim to "…" instead of hard-clipping (modder UI-rebuild WO-1). `WindowTitleBar`'s title and
  `MenuRendering`'s item text (Menu/ContextMenu/DropdownMenu) now use the same seam; `MenuRendering`'s
  **shortcut column** was deliberately left hard-clipping by that pass (6.4) and is sweep-listed here.
  Other single-line consumers still hard-clip — e.g. tab captions (`TabGlyphLayout.PaintHeaderContent`),
  `DataGrid` column headers/cell text, `TreeView` node labels, `BreadcrumbBar` segment labels, `NavItem`
  labels, `AppBar` title/subtitle, `Stat`'s label/value/trend/caption, and `FileBrowserView`'s
  file-name/meta rows; each can adopt `IDrawingContext.DrawText(..., trim: true)` when it needs it — no
  further framework plumbing required.
- **No shared responsive helper, no measure cache.** Component-local reflow thresholds are hand-rolled per control,
  and every layout pass re-measures the subtree from scratch.

## 8. Collection virtualization

`ScrollViewer` (`Controls/ScrollViewer.cs`) has no virtualization: `PerformLayout` measures and arranges
every child every layout pass (`_contentHeight` accumulates by looping the full `Children` list), so a
scroll host with hundreds of real child controls measures/arranges/keeps them all alive regardless of
what's visible. The framework's virtualization precedents are `MenuItemsView` (backing
`DropdownMenu`/`VirtualizedDropdownMenu`/`ContextMenu`) and, in the same shape, `ComboBoxList` (an internal
nested class of `ComboBox`, `ComboBox.cs:273`, a scrollable procedurally-painted option list capped at
`MaxVisibleRows = 8`): both keep items as lightweight data records (not child `Control` instances) and
paint only the visible range procedurally — a pattern specific to their own list/menu rendering, not
a general mechanism for virtualizing arbitrary composed `Control` subtrees (e.g. a cover-grid cell or a
data row with several children), and neither is public — apps cannot reuse either as a general-purpose
virtualizer. Applications with large collections of real controls should render an initial capped batch
and grow it incrementally (a "show more" affordance) rather than materializing everything at once. A
general virtualized items panel is unbuilt; treat it as a candidate for a future Phase 7-class structural
rebuild (`docs/superpowers/plans/2026-07-10-win32ui-polish-roadmap.md`) if a consumer needs true collection
virtualization rather than incremental loading.
