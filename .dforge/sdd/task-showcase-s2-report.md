# Stage 2 report — Automation dashboard showcase app ("Darkraise Jobs")

Date: 2026-07-17 · Branch: `feat/win32ui-framework` · Commit range: `c1a9c4e..45724b3`
(7 commits of mine: `ceb64e0` DataGrid.SortBy, `68c8c21` shell badges + sidebar footer slot,
`01b83d3` launcher photo-card removal, `01f4fcb` ShowcaseWindows window-ready seam,
`bee2d40` the app, `39dfa31` tests, `45724b3` sort-by-reference fix). Local-only, not pushed.
The controller's `c59da15`/`85b1d7e` ledger commits and the s1 fix round
(`468bed8`/`941e6aa`, +5 tests) landed interleaved — no conflicts.

## Baseline

Verified at `c1a9c4e` (= `baa4192` + one docs commit) before any change:
**6,430 passed / 1 skipped / 0 failed** (as briefed). Tree clean.

## Spec section by section

### §2 Anatomy — BUILT

1200×760 min 960×600 opened via `ShowcaseWindows.OpenScreen<DashboardShellViewModel>`; the
framework `AppShellView` supplies the title bar (Zap glyph tinted Primary + "Darkraise Jobs",
`ShellTitleMode.AppOnly`) through its stock `ITitleBarProvider`. `AppShell` composes: sidebar
(Monitoring/System sections from page categories), 56px `AppBar` (`Height = 56` over the 48
default, as spec'd), `NavigationHost` fill, status bar as `BottomPanel`, job-server card as
the sidebar footer. Overview page: `ScrollViewer` → 16px-padded column, gap `Lg` — stat row,
chart+donut row (`DockPanel`: donut fixed 300 right, chart card fills), runs block.

**Deviations (evidence-based):**
- **Status bar is 24px `CellSm`**, not the spec's 26 — shared-doc ruling #3, same as Stage 1.
- **Stat row is `UniformGrid` 4 columns** (the spec's own second option) rather than
  `WrapPanel`: the cards stretch to fill the row like the mockup's `1fr`; fixed-width
  WrapPanel cards would leave a right-edge gap.
- **Chart control height 240** (donut 236) — the spec's "plot height ~200" plus the legend and
  axis bands the Chart reserves inside its bounds.
- **Sidebar footer needed a framework seam**: `AppShellViewModel` had no route to
  `Sidebar.Footer` (slots existed only for AppBar/Bottom/Right). Added
  `AppShellViewModel.SidebarFooter` forwarded by `AppShellView` (`68c8c21`, 2 tests).
- The title bar carries the stock `AppShellView` ThemeSwitcher. The spec says "no per-app
  toggle", but the switcher is the framework shell's built-in chrome, and it mutates the
  process-global ThemeManager exactly per shared-doc §1.5 — kept as stock.
- Grid min-width ~880 is not enforced; the flex columns compress below it instead of clipping
  (at the 960 minimum window the grid stays fully visible).

### §3 Control inventory — BUILT, adapted line-items below

Stock controls throughout: `Stat` (Label/Value/Icon), `Badge`, `Chart`, `SegmentedControl`,
`DataGrid` (+`ShowSelectionColumn`), `ComboBox`, `DatePicker`, `AdornedInput`
(Search prefix + `KbdChord` suffix), `NotificationBell { UnreadCount = 3 }`, `Avatar`,
`DropdownMenu`, `ContextMenu`, `Toast`, `PlaceholderPane`, `StatusBarPanel`, `FocusHotkey`.

- **Sidebar count badge (GAP #4 / FW-2 extension)** — LANDED as spec'd proposed: `ShellPage`
  carries optional badge text; `AppShell.BuildSidebar` forwards it to `SidebarItem.Trailing`
  as a small `Badge`. The Stage-0 deferral "ShellPage badge forwarding" is closed (`68c8c21`).
- **Kbd chip** — `KbdChord("Ctrl","K")`, one Kbd per key (shared ruling #5 supersedes the
  spec's single "Ctrl K" chip).
- **Stat delta badges** — `Badge` has no semantic Success/Info variants (its `BadgeVariant`
  is Default/Secondary/Destructive/Outline + 17 fixed accents). Used `Green`/`Sky`/
  `Destructive`, the accent hues that carry the mockup's semantics. "In progress" uses the
  static `LoaderCircle` icon (GAP #3 ruling; determinism contract).
- **Job cell** — `DataGridColumn.Hosted<JobRun>` (live 26px plate `Panel` + `Icon` + label,
  hit-test-inert) instead of the spec's `Custom` paint hook: `IconPainter` is internal, so a
  paint hook cannot render Lucide glyphs from the sample assembly. Hosted cells are the
  framework's own idiom for exactly this and realize per-viewport.
- **Kebab glyph** — painted as three dots directly (same IconPainter constraint), hover-stepped
  Muted→Foreground; onClick opens the ContextMenu at the cursor.
- **Status chips** — `Custom` painted with the framework Badge's fill recipe (semantic
  `Base`+`Foreground`; Queued = `Surface3`+`Foreground`, Badge's Secondary recipe).
- **Trigger/Duration/Started cells** — `Custom` painted; cron strings and numerals in
  `FontFamilyMono` via the raw `IDrawingContext` (standard columns have no mono option).
- **Status filter funnel icon** — omitted (spec §8.2 / shared-doc ruling; `ComboBox.LeadingIcon`
  stays on the follow-up backlog).
- **Toast "View run" action** — text-only. No `Toast`/`NotificationCard` action-button seam
  exists; the spec's own fallback.
- **Avatar initials "QN"** ("Quang Nguyen · Administrator") — consistent with the Stage-1
  identity rather than the mockup's "QD".

### §4 Data model + seed — BUILT

`DashboardSeed`: the seven mockup rows as literals (job/icon/trigger/status/duration/progress/
started all spec-exact, pinned by tests), padded to 28 by three deterministic batch variations
(status rotation over Completed/Failed/Queued/Retrying only — the 64% row stays the single
Running row, matching the mockup's visible set; literal duration table; descending synthetic
start times). Stats, 24h chart tables (spec's SVG-decoded arrays, verified 14:00 → 144/12),
donut (976/103/205 = 1,284), status-bar literals — all as spec'd. 7d/30d ranges are fixed
literal tables (7 and 30 points, YMax 1400). No clocks, no randomness; determinism pinned by
a sequence-equality test.

**Deviations:** the queued Duration cell derives "Starts 03:00" from the cron trigger's
minute/hour fields (`QueuedCellText`); queued padded rows with Manual/Continuation triggers
render "Queued" (the spec defined only the one queued base row). The `Started` sort key for
queued rows is empty so they sort to the bottom under the default descending sort.

### §5 Interactions — ALL must-work items observed live (screenshots retained in the session scratchpad)

See Runtime observations. Static dressing honored: search types but doesn't filter; Kbd chip +
**working Ctrl+K** (shared-doc ruling #1 supersedes this spec's "visual only" — `FocusHotkey`
over `Window.PreviewKeyDown`); "New job…" shows a consistent Info toast ("not part of this
showcase"); bell static; DatePicker functional but non-filtering; refresh republishes the seed
flicker-free; 64% frozen; status bar literal.

**Deviation:** "Retry run" with no failed row checked shows an **Info** "Nothing to retry"
toast naming the checked run, rather than the spec's success toast — the honest variant of
"it still toasts (toast text names the checked run)".

### §6 MVVM — BUILT (second OpenScreen proof, first AppShellViewModel through it)

- `DashboardShellViewModel : AppShellViewModel`, `[ViewModel(ServiceLifetime.Transient)]` —
  **transient, not singleton, deliberately**: the shell VM owns live controls (AppBar, status
  bar, footer card) and `Window.DisposeContentTree` disposes them with the window; a singleton
  would host disposed controls on reopen. Reopen = fresh seeded window (observed live), which
  the determinism contract wants anyway. `OverviewViewModel : DarkraiseScreen` likewise
  transient; seeds in `OnInitializedAsync`; owns filter/checked/retry/range state; view seams
  are assignments (`ToastPresenter`, `HostWindow`).
- `AppShellView` is resolved for the subclass by `AppShellRegistration` (no per-app view);
  `OverviewView : ViewBase<OverviewViewModel>` under the `.ViewModels`→`.Views` convention,
  hosted by `NavigationHost`. Bindings: `.Bind`/`.BindText` for FilteredRuns→grid,
  RangeIndex→chart, CanRetry→button, SelectedCountText; `Command()` for Retry/Refresh;
  event wiring for SegmentedControl/ComboBox/CheckedChanged (no Bind helpers — demo-idiomatic).
- **Scaffold seam** (`01f4fcb`): `ShowcaseWindows.OpenScreen` now also delivers
  `OnWindowReady` to a ViewModel implementing `IWindowAware` — the shell VM has no app-owned
  view to receive the window, and it needs it for Ctrl+K and the kebab menu's HWND anchor.
- Toasts flow `Toast.Show(window, title, message, variant, position: BottomRight)`.

### §7 Theming — BUILT

Chart series colors are data-semantic (`Success.Base`/`Destructive.Base`) and donut
`SliceColors` = [Success, Destructive, `ForegroundSubtle`] — since those are snapshot `Color`
values, an invisible `ThemeHook` control (auto-managed TokensChanged subscription via
`Control.OnThemeChanged`) re-resolves them on every theme flip; custom-painted cells read
`c.Tokens` live at paint. Both themes captured and correct (launcher toggle re-themes the open
dashboard live; the light capture shows re-resolved semantic chart colors, light chips, plates,
status bar). Job-server dot = Success disc + `WithAlpha(70)` halo per the spec's recipe. No
hardcoded colors; DRUI020 (error severity) silent on every build.

**Deviation:** `YMax = 160` renders a 200-top axis — the chart rounds to its own tick steps.
Data max (144) and the mockup's shape are preserved; not fought.

### §8 Gaps — as ruled

8.1 `SliceColors` consumed (FW-4, landed Stage 0) — hero-visible in both themes, legend +
center total track visible slices. 8.2 funnel omitted. 8.3 static LoaderCircle badge.
8.4 landed this stage as the ShellPage badge forwarding (see §3).

## Framework changes this stage (all TDD, RED observed first)

1. **`DataGrid.SortBy(int, SortDirection?)`** (`ceb64e0`, 7 tests): the spec needs a default
   Started-desc sort and re-application after every `ItemsSource` reassignment (the setter
   drops the sorted order), but the only programmatic path was the internal test seam. Public
   method mirrors CycleSort semantics (single owner, indicator animation, SortChanged); the
   test seam now delegates.
2. **`SortBy(DataGridColumn, SortDirection?)` overload** (`45724b3`, 2 tests) — from a live
   bug: the desc chevron painted on the Duration header. `ShowSelectionColumn` inserts the
   grid-managed checkbox column at `Columns[0]`, shifting every declared index; the hardcoded
   index silently "sorted" a getter-less column (rows fell back to source order, which
   resembles Started-desc — the suite couldn't have caught what I didn't assert; the RUN did).
   The overload resolves the live index from the column reference.
3. **`ShellPage.Badge` + AppShell forwarding, `AppShellViewModel.SidebarFooter` + AppShellView
   forwarding** (`68c8c21`, 4 tests) — the Stage-0 deferral and the missing footer seam.

## Launcher card removal — DONE (`01b83d3`)

The Darkfoto placeholder card is gone (deferred to the darkfoto repository, rationale in
`9e74754`); the launcher ships **four** cards, heading reads "Four apps…", placeholder status
bars read "Stage N of 4", the capture harness walks the roster (10 PNGs: launcher + 4 apps ×
2 themes, exit 0). No prior test asserted the card count — added `ShowcaseAppsTests` (4 tests)
pinning the roster, order, stages, and the dashboard's stock-Zap card.

## StatusBarPanel center-dock disposition — NOT consumed, named onward

The dashboard status bar is leading group (dot + divider + two text cells) + trailing group
(storage · divider · mono "Refreshed 09:41:22") — **no center cell**, so per instruction the
buggy zone is untouched: `StatusBarPanel.Build`'s `center` parameter is still docked
`DockPosition.Right` (`samples/Darkraise.Win32UIShowcase/Shared/StatusBarPanel.cs:33`).
**The first center-cell consumer (Stage 3+) must fix the dock before using it.**

## Runtime observations (Win32 click/keyboard driver against the built exe; 27 screenshots in the session scratchpad)

- **Boot/launch:** launcher shows 4 cards; clicking Darkraise Jobs opens the 1200×760 window;
  re-clicking the card **activates the same HWND** (verified by foreground-handle identity);
  closing it leaves the launcher alive; reopening builds a fresh window (new HWND, pristine
  seeded state — transient VM design observed working).
- **Stat row:** four cards, Display-size values, icons, correctly-hued trend badges with
  trend icons, muted captions — both themes.
- **Chart:** legend + grid render; hover shows the crosshair + tooltip reading **"14:00 —
  Completed 144, Failed 12"** (the spec's decode-check point); "7 days" swaps to Jul 1–7 with
  the axis rescaling to 1400-range and the built-in data animation; "30 days" thins its
  30 labels; legend click toggles the Failed line off (dimmed entry).
- **Donut:** Success/Destructive/neutral slices, center "1,284 / runs", legend values;
  toggling "Queued" in the legend removes the slice **and recomputes the center total to
  1,079** — visible-slice sum, as designed.
- **Grid:** Started desc default with the chevron on Started (after the `45724b3` fix); the
  page ScrollViewer scrolls the full-height grid (wheel over the grid bubbles out — the
  nested-scroll path); checking 2 rows → "2 selected" + Retry enabled; select-all header →
  "28 selected"; header click cycles desc→none (rows return to source order, icon fades);
  status filter narrows to only-Failed and the page reflows to the shorter grid; queued rows
  render "Starts 03:00"/"Queued" duration text and sort last.
- **Retry flows:** toolbar retry with a Completed+Failed selection flipped only the Failed row
  to Queued, cleared the selection, and showed the bottom-right Success toast naming the run;
  under the Failed filter the flipped row drops from view; the kebab menu (Retry / View log /
  separator / destructive Cancel) opened on click and its Retry fired (verified via the menu's
  keyboard path — Down+Enter; one mouse attempt missed because the menu opened at the
  window-edge cursor and my driver aimed inside the clipped strip; toast + row flip observed).
  Toast auto-dismisses; its close button works.
- **App bar:** Ctrl+K focuses the search (focus ring; subsequent typing lands in the box; no
  'k' leak — Stage 1's CharSwallowLatch holds); account cluster opens Profile/Sign out;
  "New job…" shows the Info toast; bell renders the count chip; breadcrumb's second crumb
  follows navigation ("Jobs › Jobs" on the Jobs page).
- **Navigation:** all placeholder pages render the canonical empty state with a working
  "Back to overview" button; the current-item marker follows; Overview's view state (filter,
  search text, scroll) survives navigation away and back (NavigationHost detach semantics).
- **Both-theme captures:** `dashboard_dark.png`/`dashboard_light.png` via the Stage-0 harness
  (exit 0, reproducible — no timers).
- **NativeAOT:** `dotnet publish -c Release -r win-x64` succeeds → ~6.5 MB native exe, booted
  live, opened the dashboard with working chrome/charts/grid. Two IL2026 bootstrap-reflection
  warnings are pre-existing (visible in the baseline build log, tracked for the track gate).

## Verification summary

| Check | Result |
|---|---|
| Suite before | 6,430 passed / 1 skipped / 0 failed |
| Suite after | **6,488 passed / 1 skipped / 0 failed** — +53 mine (9 SortBy, 2 AppShell badge, 2 AppShellView footer, 4 launcher roster, 17 seed, 11 Overview VM, 8 shell VM), +5 from the controller's s1 fix round |
| Full solution build | Build succeeded; DRUI020 silent |
| csharpier check | clean (1,965 files) |
| AOT publish (Release win-x64) | succeeded; exe boots and runs the app |
| Capture harness | exit 0; 10 PNGs + manifest; dashboard verified in both themes |

## Named deferrals

1. **StatusBarPanel center dock** — still `DockPosition.Right`; falls to the first center-cell
   consumer (not this app; see disposition above).
2. **Toast action button** — no framework seam on `Toast`/`NotificationCard`; the "View run"
   action shipped as text-only (spec-sanctioned). Framework follow-up candidate alongside
   `ComboBox.LeadingIcon` (both remain on the shared-doc backlog).
3. **Kebab menu mouse-click at the window edge** — the ContextMenu opens at the cursor; when
   the kebab column hugs the window's right edge the menu extends past it (still on-screen and
   operable; keyboard path verified live). If a reviewer wants edge-flip behavior it's a
   `ContextMenu.Show` placement follow-up, not app code.
4. **`DirtyTabHeader` tests** — unchanged from Stage 1; first consumer is Stage 3.
5. **AOT IL2026 bootstrap warnings** — pre-existing pair (ViewModel scanning / view creation),
   scheduled for the track gate per Stage 0's deferral #5.

## Process hygiene

All driven app instances killed by PID (`taskkill /F /T`); `dotnet build-server shutdown` run;
verified no `Darkraise.Win32UIShowcase.exe`, `testhost`, or `vstest.console` processes remain.
