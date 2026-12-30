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

- **`TextBox`** and **`Textarea`** host a real Win32 `EDIT` child but keep it offscreen (at −9999,−9999) while Direct2D
  paints the text and the caret; a `TextBox` with `InlineHost` shows its `EDIT` in place instead. The `EDIT` owns input,
  so composed text commits correctly. The `EDIT` anchors the IME composition and candidate windows at its own, offscreen
  caret, so both controls re-anchor them at the caret Direct2D painted, after every composition message and whenever a
  repaint moves the caret during a composition. The coordinate mapping and the recorded caret are unit-tested;
  placement under a real IME (Vietnamese Telex, Japanese, Chinese, Korean) has not yet been checked by hand.
- **`CodeDisplay`**, **`InputOTP`**, and custom controls using only `OnChar` retain
  their legacy character input and default IME placement.
- **Opt-in native input controls** can implement `CapturesNativeInput`, `OnNativeKey`,
  and `OnTextInput` to receive complete Unicode keys and separate composition previews.
  `Window.SetTextInputCaret` positions native composition and candidate windows at a
  supplied client-pixel caret. Input is bounded and malformed text is rejected.
  The implementation has headless composition tests and a Native AOT keyboard probe;
  actual Japanese/Chinese/Korean IME interactions and candidate placement still require
  qualification before this path can claim the same coverage as a native `TextBox`.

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
the framework. The current gaps:

- **No shrink.** No layout manager compresses children when space is tight (there is no flexbox `flex-shrink`
  equivalent); content overflows past the container edge instead. `Stack.Wrap` and `Grid.Responsive` are
  `[Obsolete]` no-op stubs, kept only for web-API parity (1.0 keeps the classes); `Grid.Responsive` now
  defaults to `false` so a serialized/builder path never records `true` for behavior that doesn't exist.
- **Stretch-vs-`Max` re-flow.** A Stretch-aligned child's arranged cross-axis size is derived directly from the
  container's cross extent (capped by `Max`) and never consults the child's own `Min` — only the `Measure` path
  clamps to `Min`, so a Stretch child can still be arranged narrower than its declared `MinWidth`/`MinHeight` in a
  tight container; re-aligning siblings around a capped stretch child (§13.5/§13.6) is still open.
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
what's visible. The framework's virtualization precedents are `MenuItemsView` (backing `DropdownMenu`
only — `Menu`'s own dropdowns and every `ContextMenu` go through the separate, un-virtualized
`MenuPopup`; see §12) and, in the same shape, `ComboBoxList` (an internal
nested class of `ComboBox`, `ComboBox.cs:273`, a scrollable procedurally-painted option list capped at
`MaxVisibleItems = 8`): both keep items as lightweight data records (not child `Control` instances) and
paint only the visible range procedurally — a pattern specific to their own list/menu rendering, not
a general mechanism for virtualizing arbitrary composed `Control` subtrees (e.g. a cover-grid cell or a
data row with several children), and neither is public — apps cannot reuse either as a general-purpose
virtualizer. `TreeView` (`Controls/TreeView.cs`) is a third precedent in the same family: it flattens its
expanded nodes into `_flatNodes` and paints only the windowed range `[FirstVisibleIndex, LastVisibleIndex]`,
and a reference-keyed `_flatIndex` map makes every per-frame/per-input node lookup (focus outline, selection,
keyboard navigation, hosted-drag, rename, drop) O(1) instead of a linear `_flatNodes.IndexOf` scan — so a
paint or a keystroke costs O(visible rows), not O(total nodes). Unlike the menu/combo precedents its window
is public: `FirstVisibleIndex`, `LastVisibleIndex`, and `ScrollIntoView(TreeNode)`. It is still not a
general panel — the flattened `TreeNode` data model is its own, and `TreeNode.HostedContent` controls, once
realized on first scroll-into-view, are retained until their node leaves the tree. Applications with large
collections of real controls should render an initial capped batch
and grow it incrementally (a "show more" affordance) rather than materializing everything at once. A
general virtualized items panel is unbuilt; treat it as a candidate for a future Phase 7-class structural
rebuild (`docs/superpowers/plans/2026-07-10-win32ui-polish-roadmap.md`) if a consumer needs true collection
virtualization rather than incremental loading.

## 9. Window sizing is clamped to the monitor work area

`Window`'s `WM_GETMINMAXINFO` handler (`HandleGetMinMaxInfo` in `Controls/Window.cs`) caps `ptMaxSize` and
`ptMaxTrackSize` at the nearest monitor's work area, so a top-level window can never be sized — interactively or
programmatically — taller or wider than the work area. Consequence for tooling and capture harnesses: a full-page
screenshot of a page taller than the screen cannot be taken in one frame by growing the window; capture such pages
by scrolling in slices, or render the content to an offscreen target.

## 10. `IDrawingContext.DrawImageData` takes `byte[]` only

The raw-pixel blit entry point (`Graphics/IDrawingContext.cs`) is deliberately narrowed to `byte[]` — no
`ReadOnlySpan<byte>` or stream overloads. The Direct2D backend caches the uploaded bitmap keyed on the array
reference, and a span has no identity a cache can key on (an array's address is not stable under a compacting GC, so
pointer-keying would be unsound). Two consequences for callers: pixels must be materialized into a managed array (a
pooled buffer cannot be passed as a span slice), and mutating an array that was already drawn is not guaranteed to be
picked up — pass a new array to show new pixels.

## 11. Sanctioned §9 ellipsis: "Go to symbol…"

The empty-filter placeholder of the `CodeDisplay` outline's symbol picker (`CodeDisplay.Outline.cs`) reads
"Go to symbol…". This is a sanctioned design-system §9 case-1 ellipsis — the picker it labels requires further input
(typing a filter) before anything happens — not a violation of the placeholders-carry-no-ellipsis rule. Voice sweeps
must not flag it.

## 12. `MenuPopup` renders its whole item list

`Menu`'s dropdowns (`Controls/Menu.cs`) and every `ContextMenu` (`Controls/ContextMenu.cs`) are painted by
`MenuPopup` (`Controls/MenuPopup.cs`), which has no scroll offset, no visible-range window, and no row cap
anywhere in the file — a menu with hundreds of items pays the full measure/arrange/paint cost every pass, and
a list taller than the screen has no way to reach its tail. `DropdownMenu` is the exception: it uses
`MenuItemsView`, which caps its height and paints only the visible rows (§8). Windowing `MenuPopup` the same
way was considered and deliberately deferred (decision D14, optional task T-4.17 in the Tier A–C controls
backlog plan), on the grounds that application menus are authored by the developer and are short by
construction. Keep authored menus short; use a `DropdownMenu` or a command palette for a long list.

## 13. Image formats: the GDI+ set only

`Graphics/ImageDecoder.cs` decodes through GDI+ P/Invoke alone (no `System.Drawing`, no WIC), so the supported
formats are exactly GDI+'s: PNG, JPEG, BMP, GIF, TIFF, and ICO. **WebP, AVIF, and HEIF are not supported** and
cannot be added here — they would need a separate WIC COM interop workstream, which is deliberately out of
scope (decision D11). Callers needing those formats must transcode before handing pixels to `ImageSource`.

## 14. Animated GIFs render their first frame only

`ImageDecoder` never calls `GdipImageGetFrameCount`/`GdipImageSelectActiveFrame`, so a multi-frame GIF decodes
to a single still frame and neither `Image` nor `ImageView` has a playback loop. This is deliberate rather than
an oversight (decision D12): a looping animation is exactly the ambient motion the design system bans
(design-system §1.4), so playback would need its own spec — an explicit play/pause affordance and a
reduced-motion story — before it could ship. Use `Animate` for sanctioned looping motion and a static image
for everything else.

## 15. Sanctioned source break: three `View` factories return builders

`View.ImageView()`, `View.Drawer(...)`, and `View.Sheet(...)` return `ImageViewBuilder` / `DrawerBuilder` /
`SheetBuilder` rather than the bare `ImageView` / `Drawer` / `Sheet` control. Every other `View` factory already
returned a builder, and these three were the inconsistency; the 2026-07-27 parity sweep closed it as a deliberate
source-breaking change, without compatibility overloads. Use-as-`Control` is unaffected (the builders carry an
implicit conversion to `Control`), but reaching a control member or assigning to a `Drawer`/`Sheet`/`ImageView`-typed
target now needs `.Build()`, which returns the concrete control. Full migration notes:
`docs/win32ui/implementation-notes.md`, entry "2026-07-27".

## 16. Popup corner rounding: DWM's four-value coarseness collapses Rounded and Pill

`Popover` and `MenuPopup` (context menus, dropdowns) push a DWM corner preference on the theme's `Radius` axis via
`PopupChrome.CornerPreferenceFor(Radius)`, tracked live on open and on every theme change. Windows only exposes
`DWMWA_WINDOW_CORNER_PREFERENCE` as a **four-value enum** (`DWMWCP_DEFAULT`, `DWMWCP_DONOTROUND`, `DWMWCP_ROUND`,
`DWMWCP_ROUNDSMALL`) — there is no way to request an arbitrary corner radius from the compositor, so the mapping is
necessarily coarse: `Sharp` → `DWMWCP_DONOTROUND`, `Subtle` → `DWMWCP_ROUNDSMALL`, and **both `Rounded` and `Pill`
map to the same `DWMWCP_ROUND`** — a popup's window frame looks identical at those two Radius settings, by OS
design, not a bug. A theme switch between `Rounded` and `Pill` is still fully honored everywhere the framework
paints its own corners (cards, buttons, inputs); only the popup window's own DWM-drawn frame is limited to the
four-value ladder. The out-of-scope alternative for a visually distinct Pill popup would be a self-drawn rounded
surface (paint the popup's own background with `SetClipRoundedRect` and suppress the DWM frame entirely) instead of
relying on the native window chrome — not implemented in 1.0. The main application window's own frame
(`Window.cs`'s `ApplyWindowTheme`) has the same four-value ceiling, tracked separately.

## 17. CodeDisplay context menu: Copy/Cut require a selection

The `CodeDisplay` right-click menu's **Copy** and **Cut** items are disabled whenever nothing is selected (both the
editable and the read-only/viewer menu). Before this, menu Copy with no selection copied the whole document and
menu Cut with no selection cut the whole line — a convenience fallback that is now unreachable **from the menu**.
This is a deliberate capability narrowing, not a bug: the keyboard shortcuts Ctrl+C / Ctrl+X are unaffected and
still fall back to whole-document copy / whole-line cut with nothing selected (they call `CopySelectionOrAll()` /
`Cut()` directly and never pass through the menu's enablement gate), and **Select All** remains the menu's route to
copy-everything.

## 18. Explicit-grid shaping

`IShapedTextContext` supports bounded Unicode glyph shaping, font fallback, and
explicit cluster advances under Native AOT. On a render target without
`ID2D1DeviceContext7` a color glyph is drawn from its layers (COLR version 0);
one of another format is monochrome there. This hook
keeps independent clusters in logical input order and does not offer paragraph
bidirectional layout. It does not install missing fonts. Applications own cache
budgets, cell geometry, decorations, selection, and terminal protocol behavior.
Native AOT captures cover simulated display scales; actual monitor transitions and
Asian IME interaction still require application-level qualification.

## 19. HotkeyInput and IMEs

While an IME is converting input, Windows delivers keys as VK_PROCESSKEY, which HotkeyInput ignores, so a chord typed in
conversion mode is not recorded. Most IMEs pass Ctrl and Alt chords through; switch the IME to direct input to record a
bare key.

## Tray lifecycle qualification

TrayIcon uses a hidden top-level window for TaskbarCreated recovery. Hosts should
hide only after TryShow succeeds and restore on RegistrationFailed. Window.Hide
preserves the control tree; use Activate to restore it. Repeated Window.Show still
rebuilds rendering state and is unsuitable for repeated tray restoration.
Explorer restart and logoff need isolated-machine qualification. Tray keyboard
selection uses the existing legacy shell callback protocol.