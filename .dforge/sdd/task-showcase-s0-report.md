# Stage 0 report — showcase framework gaps + scaffold

Date: 2026-07-17 · Branch: `feat/win32ui-framework` · Commit range: `fe9f136..b7c96b6`
(4 commits: `3cccd0d` FW-1, `0c06100` FW-2, `65f8f75` FW-4, `b7c96b6` scaffold).
Commits are local-only, not pushed.

## Baseline

Verified at `fe9f136` before any change: **6,373 passed / 1 skipped / 0 failed** (as briefed).
The stale MenuPopup/Popover working-tree edits from the git-status snapshot were already stashed
(`stash@{0}`, left untouched); the tree was clean at baseline.

## Part A — framework items

### FW-1 `Label.Mono` — LANDED (`3cccd0d`)

- **RED evidence:** `tests/Darkraise.Tests/Win32UI/LabelMonoTests.cs` written first; the run failed
  with `CS0117: 'Label' does not contain a definition for 'Mono'` (and CS1061 on the builder) —
  5 tests, all red by compile failure.
- **Implementation:** `Label.Mono` (bool) resolves the face per paint via a
  `ResolvedFontFamily => Mono ? Tokens.FontFamilyMono : Tokens.FontFamily` helper — live-theme
  token read, no snapshot. `MeasureOverride` measures with the same family (the Kbd
  measure-with-what-you-draw rule), so mono glyphs never clip. The setter routes through Label's
  existing `InvalidateAndRelayout()` (size-affecting: repaint + `RequestHostLayout`, with the
  pinned-size shortcut preserved). `LabelBuilder.Mono()` added.
- **GREEN:** 5 new tests pass — paint family (mono + default), measure-wider-in-mono,
  relayout-on-change/same-value-guard, builder.

### FW-2 `SidebarItem.Trailing` — LANDED (`0c06100`)

- **RED evidence:** `tests/Darkraise.Tests/Win32UI/SidebarItemTrailingTests.cs` first; run failed
  with `CS1061: 'SidebarItem' does not contain a definition for 'Trailing'` — 6 tests red.
- **Implementation:** `public Control? Trailing` — hosted via the item's existing Add/Remove child
  idiom (assignment replaces and disposes the previous control, matching `ContainerControl.Remove`
  semantics). Non-focusable trailing controls get `IsHitTestVisible = false` (row stays the
  click/hover target); focusable ones (e.g. a small button) keep their own hit-testing.
  Right-docked by a `PerformLayout` override that re-pins the stack-flowed control to
  `Width - Padding.Right` (keeping the stack's centered Y). Hidden in collapsed mode alongside the
  label, and included in the collapse/expand label fade.
- **GREEN:** 6 new tests + all 41 existing Sidebar tests pass.

### FW-3 Menu bottom separator — VERIFIED-EXEMPT, nothing changed

The capability already ships. Evidence:

- `MenuItem.IsSeparator` + static factory `MenuItem.Separator()` —
  `src/Darkraise.Win32UI/Controls/MenuItem.cs:13,21`.
- Rendering: `MenuRendering.PaintItems` draws a separator row as a 1px `ForegroundSubtle` hairline
  centered in a 9px row, inset `ItemPaddingH` (`MenuRendering.cs:148-157`; ForegroundSubtle is the
  measured-contrast-passing recipe on SurfaceOverlay — same as `Divider.OnOverlay`).
- Interaction: hit-testing returns -1 over separators (`MenuRendering.IndexFromY:96-98`), keyboard
  navigation skips them (`MenuItemsView.IsNavigable:242`).
- **Recipe for "separator above the final destructive/exit block":** insert
  `MenuItem.Separator()` before the last item —
  - Menu bar / ContextMenu (both expose `List<MenuItem> Items`, children via `MenuItem.Children`):
    `fileMenu.Children.Add(MenuItem.Separator()); fileMenu.Children.Add(new MenuItem { Text = "Exit", Variant = SemanticVariant.Destructive, ... });`
  - DropdownMenu: `dm.AddSeparator()` (`DropdownMenu.cs:84`), already used exactly this way in
    the demo (`OverlayDemos.cs` "Sign out" pattern).
- Note: the shared doc's *other* FW-3 concern (Menu's standalone bottom separator clashing inside
  `WindowTitleBar.Content`) stays deferred to Stage 3 (code editor) per the doc's own ruling —
  "verify visually in the first menu-titlebar app; do not add speculatively."

### FW-4 `Chart.SliceColors` — LANDED (`65f8f75`)

- **RED evidence:** `tests/Darkraise.Tests/Win32UI/ChartSliceColorsTests.cs` first; run failed with
  `CS1061: 'Chart' does not contain a definition for 'SliceColors'` — 5 tests red.
- **Implementation:** `public Color?[]? SliceColors` — label-index-aligned; null entry or
  out-of-range index falls back to the `Tokens.ChartColors` palette slot; ignored by cartesian
  kinds. Resolution centralized in `ResolveSliceColor(int)`.
- **Deviation from the shared doc (evidence-based):** the doc claimed "one resolve-site change,
  legend/tooltip already consume the resolved color". Tooltip yes (flows through
  `VisibleSlices()`), but `PaintLegend` resolved pie swatch colors independently from the raw
  palette (`Chart.cs:1315` pre-change) — so the change touches **two** resolve sites
  (`VisibleSlices` + the legend's pie branch), both now calling `ResolveSliceColor`.
- **GREEN:** 5 new tests pass; all 110 Chart tests green.

Constraints held: no reflection, no HWNDs in any new test, and the DRUI020 analyzer (error
severity on Controls/Builder) stayed silent — the framework builds clean.

## Part B — showcase scaffold (`b7c96b6`)

`samples/Darkraise.Win32UIShowcase/` (new project, registered in `Darkraise Framework.slnx`):

- **csproj** mirrors the demo exactly: `net10.0-windows`, `PublishAot`, `AllowUnsafeBlocks`,
  generators as analyzer, `TrimmerRootAssembly`, drui/draml `AdditionalFiles`.
- **Launcher** — `App : DarkraiseApplication` (`PersistTheme = false`,
  `ShutdownMode.OnLastWindowClose`, showcase assembly registered for `[ViewModel]` scanning),
  `[RootViewModel] LauncherViewModel` + `LauncherView : ViewBase<>` card grid: five
  `ShowcaseAppDescriptor` cards (AppMark letter tiles for Halcyon/Northwind/Studio/Darkfoto, stock
  Primary-tinted Zap for Darkraise Jobs), taglines, stage captions, and a theme-toggle button that
  tracks `ThemeManager.TokensChanged`. Cards are focusable, Enter/Space-activatable, hover-stepped
  (`HoverStepFor(HostSurface, Raised)`), with hit-test-inert content.
- **Placeholder launch:** every card opens its app's own top-level `Window` at the app's final
  spec geometry (e.g. Halcyon 980×764 min 800×600), hosting `PlaceholderPane` ("X arrives in
  Stage N" + tagline) over a canonical status bar (leading text cell, dot cell, divider,
  **mono** stage cell — FW-1 visibly exercised).
- **`ShowcaseWindows`** — `OpenScreen<TVm>` (resolver → `DataTemplateBinder` view → configured
  window, `CloseAction`, activation-exception marshaling) and `Open(key, factory)`; relaunch
  activates via a key→Window map with stale-entry eviction on `Handle == 0`; `Get(key)` +
  `CloseAll()` for the harness.
- **Shared pieces** — `StatusBarPanel` (24px `CellSm` canon, `SurfaceHeader`, 1px top hairline;
  cells: text/mono/dot/interactive/progress/divider), `AppMark` (Primary→Primary.Pressed vertical
  gradient tile + centered bold letter), `PlaceholderPane`, `KbdChord` (one Kbd per key, optional
  "+" separators), `FocusHotkey` (over `Window.PreviewKeyDown`, Window.cs:209 — verified),
  `DirtyTabHeader` (icon + label + dirty dot / close button `HeaderTemplate` factory),
  `ToolbarSeparator` (1×N hairline), `CardHead`.
- **Capture wiring** — `ShowcaseCaptureHarness` on the demo's `DRUI_CAPTURE_DIR` pattern: walks
  launcher + all five apps, captures dark then light per target, restores the boot theme, closes
  each app, writes `manifest.tsv`, exits.

### Runtime verification — observed, not assumed

**Capture run** (`DRUI_CAPTURE_DIR` set): process exited 0; 12 PNGs + manifest produced. I
inspected the images: the launcher shows all five cards in **both** themes (dark and light) with
correct AppMark gradient tiles, titles, taglines, stage captions; placeholder windows render the
centered pane + 24px status bar with visibly-monospace stage cells in both themes.

**Interactive run** (real mouse clicks via a Win32 driver script against the built exe):

- boot → 1 window `[Darkraise Showcase]`
- click the Halcyon card → 2 windows `[Halcyon | Darkraise Showcase]`
- **re-click the same card → still 2 windows, and Halcyon became the foreground window**
  (activate-not-duplicate through the real click path)
- click the Darkraise Jobs card → 3 windows
- WM_CLOSE Halcyon → 2 windows, process alive
- WM_CLOSE the launcher → 1 window `[Darkraise Jobs]` still alive (closing the launcher does not
  kill open apps), process alive
- WM_CLOSE the last window → **process exited** (`OnLastWindowClose` observed)

No stray processes after the run (two strays from earlier crashed driver attempts were found
locking DLLs and were killed by PID; final state verified clean).

## Verification summary

| Check | Result |
|---|---|
| Suite before | 6,373 passed / 1 skipped / 0 failed |
| Suite after | **6,389 passed / 1 skipped / 0 failed** (+16: 5 LabelMono, 6 SidebarItemTrailing, 5 ChartSliceColors) |
| Full solution build (incl. demo, GuiVerify, showcase) | Build succeeded |
| DRUI020 | zero (error-severity analyzer, clean build) |
| csharpier check | clean (1,944 files) |

## Named deferrals

1. **`ShowcaseWindows.OpenScreen<TVm>` runtime proof** — implemented per the shared doc but no
   MVVM app exists yet to drive it end-to-end; first exercised by Settings in Stage 1. (The MVVM
   pipeline itself is runtime-proven — the launcher is `[RootViewModel]` + `ViewBase` +
   `DataTemplateBinder` through the bootstrapper.)
2. **`FocusHotkey` / `KbdChord` / `DirtyTabHeader` / `CardHead` / `ToolbarSeparator` /
   `StatusBarPanel.{InteractiveCell, ProgressCell}` runtime proof** — built to the shared doc's
   shapes; first consumers arrive in Stages 1–3 (they compile and the status-bar core cells are
   runtime-proven via the placeholder windows).
3. **FW-3 titlebar-clash check** — per the shared doc, decided visually in Stage 3's menu title
   bar; no speculative flag added.
4. **`ShellPage` badge-text forwarding for AppShell** (FW-2's optional extension, Dashboard only)
   — deferred to Stage 2 with its only consumer.
5. **AOT publish of the showcase** — the track plan schedules AOT publish at the track gate, not
   Stage 0; the csproj carries `PublishAot` from day one.

## Process hygiene

`dotnet build-server shutdown` run at session end; no test hosts, app processes, or watchers left
running.
