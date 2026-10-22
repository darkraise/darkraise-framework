# Showcase spec — Automation dashboard ("Darkraise Jobs")

Track: Win32UI SHOWCASE APPS · Project: `samples/Darkraise.Win32UIShowcase` · App folder/namespace:
`Darkraise.Win32UIShowcase.Dashboard` · Mockup: `#showcase-dashboard` fragment · Date: 2026-07-17

## 1. Purpose

A job-automation monitoring dashboard — the "one shippable screen wiring together many controls at
once" showcase. The user sees a titled app window ("Darkraise Jobs") with a left sidebar (Monitoring
/ System sections, Overview current), a top app bar (breadcrumb, search box with a Ctrl K hint, a
"New job…" primary button, a notification bell, an account cluster), and a scrolling content column:
four KPI stat cards with trend badges, a "Jobs per hour" area+line chart with legend and a segmented
range picker, a "Run outcomes" donut with a center total, and a "Recent runs" DataGrid with a
checkbox selection column, status badges, an inline progress bar, filters, and a kebab actions
column. A slim status bar runs along the bottom, and retrying a run pops a success Toast in the
bottom-right corner. Launched from the Showcase launcher home window as its own top-level `Window`.

## 2. Anatomy

Root: one `Window` (initial 1200×760, `MinimumSize` ~960×600), default chrome via `WindowTitleBar`
(app glyph `IconKind.Zap` tinted Primary + "Darkraise Jobs" + standard caption buttons — all stock
`WindowChrome` behavior, nothing custom). Content is one `AppShell` (`Darkraise.Win32UI.Controls`),
which already composes everything below via its `DockLayout`:

| Region | Slot / primitive | Size (from mockup) |
|---|---|---|
| Sidebar | `AppShell.Sidebar` (built from `ShellPage` list) | stock Sidebar width; 2 sections |
| Sidebar footer | `Sidebar.Footer` = "Job server" status card | ~52px card, SurfaceRaised, RadiusMd |
| App bar | `AppShell.TopBar` = `AppBar` | height 56 (mockup `.appbar`; AppBar default is 48 — set `Height = 56`) |
| Page content | `NavigationHost` fill → per-page `ScrollViewer` | fills |
| Status bar | `AppShell.BottomPanel` = composed `Panel` | height 26, SurfaceHeader, 1px top hairline |
| Toast | `Toast.Show(window, …)` overlay | 360px wide, bottom-right |

Overview page content (inside a vertical `ScrollViewer`, `ContainerPadding` 16, section gap
`SpacingLg` 16):

1. **Stat row** — `View.WrapPanel` (or `UniformGrid` with 4 columns; WrapPanel matches the mockup's
   `minmax(190px, 1fr)` reflow better), gap 16, four `Card`s each hosting a `Stat`.
2. **Overview row** — `View.HStack` gap 16: chart `Card` (fill, ~3fr) + donut `Card` (fixed ~300px).
   Chart card header: `View.Inline` — title block (Title 16/600 + Caption) · legend (chart's own
   `ShowLegend`) · `SegmentedControl` ["24 hours", "7 days", "30 days"]. Chart plot height ~200px.
3. **Recent runs block** — `View.VStack` gap 12: toolbar `Inline` (gap 8) then the `DataGrid`
   (min width ~880 content; the page ScrollViewer handles vertical, grid columns size to fit).

## 3. Control inventory

| Mockup element (CSS class) | Win32UI control | Variant / notable props |
|---|---|---|
| `.titlebar` + caption buttons | `WindowTitleBar` (stock) | `Icon` = Zap (Primary tint), title "Darkraise Jobs" |
| `.sidebar`, `.sidebar-label`, `.sidebar-item` | `AppShell.Sidebar` / `SidebarSection` / `SidebarItem` | sections "Monitoring", "System"; current-item marker is built in |
| Jobs item count `badge primary` "3" | trailing `Badge` on the Jobs `SidebarItem` | GAP #4 — SidebarItem has no trailing-badge slot; see §8 |
| `.side-status` job-server card | `Sidebar.Footer` = `Box` (Card style) with dot + labels | dot = 8px disc `Panel`/custom-painted `Icon.Circle` filled Success |
| `.appbar .crumb` breadcrumb | composed `Inline`: `Label` (Muted "Jobs") + `Icon` ChevronRight + `Label` (16/600 "Overview") | no public breadcrumb control; `BreadcrumbBar` is `internal` to Dialogs — composition, not a gap |
| `.input.sunken.search` | `AdornedInput`, width 300 | `Prefix` = Search icon, `Suffix` = `Kbd` "Ctrl K", placeholder "Search jobs, runs, schedules" |
| "New job…" | `Button` `ButtonVariant.Primary` | leading `IconKind.Plus` |
| `.bell` + red dot | `NotificationBell` | `UnreadCount = 3` (renders a count chip; the mockup's bare dot is close enough) |
| `.account` avatar cluster | `Inline`: `Avatar` ("QD") + name/role `VStack` + ChevronDown icon | clicking opens a `DropdownMenu` (Profile / Sign out — actions are no-ops) |
| `.stat-card` ×4 | `Card` hosting `Stat` | `Label`, `Value`, `Icon`; delta rendered as a `Badge` row below (see next) |
| stat delta `badge success/destructive/info` | `Badge` Sm with `Icon` (TrendingUp/TrendingDown) + `Label` Caption "vs yesterday" in an `Inline` | "In progress" badge: static `IconKind.LoaderCircle` — see GAP #3 |
| `.chart-card` chart | `Chart` | `Kind = Area` default; series Kind overrides: Completed `ChartKind.Area`, Failed `ChartKind.Line` (per-series `ChartSeries.Kind` — verified); `Color` = `Tokens.Success.Base` / `Tokens.Destructive.Base`; `ShowLegend`, `ShowGrid`, `YMax = 160`; hover crosshair + tooltip are built in |
| `.segmented` range picker | `SegmentedControl` | 3 segments, index 0 selected |
| `.donut-card` donut | `Chart` `Kind = Donut` | `ShowCenterTotal`, `CenterCaption = "runs"`, `ShowLegendValues`; slice colors — GAP #1 |
| `.grid-toolbar` | `Inline` gap 8 | `Label` Emphasis "Recent runs" · `Badge` "128" (Secondary) · `Label` Caption "{n} selected" · `Button` Sm Secondary "Retry run" (Icon RefreshCw) · spacer · filter `ComboBox` · `DatePicker` · icon-only Ghost refresh `Button` |
| status filter `.combo` | `ComboBox` | items: All / Running / Completed / Failed / Queued / Retrying; the mockup's funnel icon inside the trigger — GAP #2 |
| date filter `.combo` | `DatePicker` | value 2026-07-07 (fixed) |
| `.dgrid` table | `DataGrid` | `ShowSelectionColumn = true`, `ShowSelectAllHeader = true`, `IsSortable = true`, default sort Started desc |
| job cell (`.job-cell` icon plate + name) | `DataGridColumn.Custom<JobRun>` paint hook | 26px RadiusMd plate (Surface2 + BorderSubtle) + 14px icon + name; custom painting keeps virtualization |
| Trigger column (`td.mono`) | text column, mono font for cron strings | plain text for "Manual"/"Continuation" |
| Status column badges | `DataGridColumn.Custom<JobRun>` painting a `Badge`-equivalent chip, or `CellControl`/`Hosted` Badge | semantic variant by status |
| Duration column w/ `.cell-progress` | `DataGridColumn.Custom<JobRun>` | running rows: 96px progress track + "64%" mono label (painted); finished rows: mono duration text |
| Started column + sort chevron | standard sortable column | grid paints the sort indicator |
| kebab `.row-actions` | `DataGridColumn.Custom<JobRun>` with `onClick` → `ContextMenu` (Retry / View log / Cancel) | width 44, non-sortable |
| `.statusbar` | composed `Panel` (`SurfaceLevel.Header`), `Inline` of Caption labels + Success dot + spacer | no StatusBar control exists — composition, not a framework gap |
| `.toast` | `Toast.Show(window, title, message, SemanticVariant.Success, position: BottomRight)` | title "Run queued", body per mockup; action button "View run" via the rich-content overload if trivial, else text-only |

## 4. Data model + seed data

All data is deterministic — generated in `DashboardSeed` (static class), `Random` with fixed seed
where randomness is used at all (prefer literal tables below; no I/O, no clock reads — "Refreshed
09:41:22" is a literal).

```csharp
enum RunStatus { Running, Completed, Failed, Queued, Retrying }
sealed record JobRun(string Job, IconKind Icon, string Trigger, RunStatus Status,
                     TimeSpan? Duration, double? Progress, string Started);
```

Grid rows (the mockup's seven, in order):

| Job | Icon | Trigger | Status | Duration/Progress | Started |
|---|---|---|---|---|---|
| Nightly index rebuild | AlignLeft | `0 2 * * *` | Running | 64% | 02:00 |
| Sync product catalog | RotateCw | Manual | Completed | 2 m 14 s | 01:47 |
| Send digest emails | Mail | `30 1 * * *` | Completed | 48 s | 01:30 |
| Retry failed webhooks | Bell | Continuation | Failed | 12 s | 01:12 |
| Clean temp storage | Trash2 | `0 3 * * 0` | Queued | — (Starts 03:00) | — |
| Import exchange rates | TrendingUp (chart) | `0 1 * * *` | Completed | 1 m 03 s | 01:00 |
| Generate usage report | FileText | Manual | Retrying | 3 m 40 s | 00:45 |

Pad to ~28 total rows (deterministic variations on these seven: suffix batch numbers, rotate
statuses/durations) so the grid actually scrolls and the "128" badge is at least plausible; the
badge itself stays the literal 128.

Stats: Runs today **1,284** (+12.4% Success badge, "vs yesterday", icon Activity) · Running now
**3** (Info badge "In progress", "across 4 workers", icon PlayCircle) · Failed (24 h) **7**
(Destructive badge "+3", "vs previous 24 h", icon XCircle) · Queue depth **42** (Success badge
"18%" down-trend, "vs an hour ago", icon Inbox).

Chart ("24 hours", 13 points, one per 2 h, labels 00:00…24:00 — the chart auto-thins crowded
category labels, verified in `CartesianChartRenderer`): Completed = `[40, 34, 42, 66, 86, 109, 125,
144, 118, 128, 99, 77, 86]`, Failed = `[6, 5, 8, 10, 14, 11, 18, 12, 22, 16, 19, 13, 16]`
(decoded from the mockup SVG paths; point 7 = 14:00 → 144/12, matching the mockup tooltip).
`YMax = 160`. "7 days" / "30 days" get their own fixed tables (7 and 30 points, same shape scaled).

Donut: Completed 976 (76%) · Failed 103 (8%) · Queued 205 (16%); center total 1,284 / "runs".

Status bar literals: "Connected to job server" (Success dot) · "4 workers · 1 busy" · "Queue 42" ·
spacer · "Storage: EF Core (SQLite)" · "Refreshed 09:41:22" (mono).

## 5. Interactions — what works vs. dressing

**Must work:**
- Sidebar navigation: 6 pages. Overview is the full screen above; Jobs / Schedules / Storage /
  Logs / Settings are minimal placeholder screens (Center empty state: icon + one line + a
  secondary action button, per the design system's canonical empty state) — enough to prove
  `AppShell` navigation and the current-item marker.
- Segmented range picker: switching 24 h / 7 d / 30 d replaces the chart's series (new
  `ChartSeries` instances → chart's built-in update animation plays) and X labels.
- Chart hover: crosshair + tooltip + legend hover/toggle — all built into `Chart`, no app code.
- DataGrid: header sort (Started desc default), checkbox selection column with select-all header;
  `CheckedChanged` drives the "{n} selected" label and enables/disables "Retry run".
- "Retry run": flips the checked row(s) with `Status == Failed` to Queued (updates the grid) and
  shows the Success toast ("Run queued"). With no failed row checked it still toasts (simplest
  honest behavior: toast text names the checked run).
- Toast: auto-dismisses (default duration), close button works.
- Status filter ComboBox: filters the grid rows by status (re-assigns ItemsSource; "128" badge and
  toolbar count update from the filtered set's checked items).
- Kebab column click: opens a `ContextMenu` (Retry / View log / Cancel) — items are no-ops except
  Retry, which behaves like the toolbar button for that row.
- Account cluster click: opens a `DropdownMenu` (Profile, Sign out) — items are no-ops.
- Theme: both themes must render correctly; theme switching arrives via the launcher/global
  `ThemeManager` (no per-app toggle in this mockup).

**Static dressing (explicitly not wired):**
- Search box: typing works (it's a real `AdornedInput`) but performs no search; the Ctrl K `Kbd`
  chip is visual only (no window-level accelerator seam exists — key events bubble from the focused
  control, verified in `InputRouter`; do not build one).
- "New job…" button: no-op (or toasts "Not implemented in this showcase" — pick one, be consistent).
- NotificationBell: static `UnreadCount = 3`, no popup.
- DatePicker: functional control, but changing the date does not re-filter (data has no real dates).
- Refresh icon button: re-assigns the same seed data (visible flicker-free no-op is acceptable);
  status-bar "Refreshed" stays literal.
- Stat cards, donut values, status bar, sidebar footer card: static.
- The running row's 64% progress does not tick — no timers, captures must be reproducible.

## 6. MVVM shape

Data-driven app → MVVM via the sanctioned seam. `[ViewModel]`-scanned; the Showcase launcher's
`App : DarkraiseApplication` includes the assembly in `Configure`.

- `DashboardShellViewModel : AppShellViewModel` — declares the 6 `ShellPage`s (key, label,
  `IconKind`, category "Monitoring"/"System", `ScreenFactory` for Overview, `ControlFactory` for
  placeholders), sets `AppBar` (the composed app bar control) and `BottomPanel` (status bar).
  Opened by the launcher as a new `Window { Content = new AppShellView(...) }` — mirror however the
  launcher track decides to host non-root shells; `ShutdownMode.OnLastWindowClose` (framework
  default) already gives correct multi-window lifetime.
- `OverviewViewModel : DarkraiseScreen` — owns: `Stats` (4 records), `ChartRange` (drives series
  swap), `Runs` (full list), `FilteredRuns`, `CheckedRuns`, `SelectedCountText`, `CanRetry`,
  `RetryCommand` (RelayCommand). Seed loading in `OnInitializedAsync`.
- `OverviewView : ViewBase<OverviewViewModel>` — `BuildView()` composes §2 with the fluent `View.*`
  builders; wires `SegmentedControl.SelectionChanged` → VM, `DataGrid.CheckedChanged` → VM,
  VM property changes → control updates via `BindingExtensions` (`.Bind` helpers) where a binding
  exists for the control type, plain event wiring otherwise (both are demo-idiomatic).
- Toast call needs the `Window`: resolve via any control's `OwnerWindow` (`Toast.Show(Control, …)`
  overload — verified).

## 7. Theming

Nothing beyond default tokens. Notable token choices: chart series use **semantic** colors
(`Success`/`Destructive`) via `ChartSeries.Color` because the series encode outcomes — this is
data-semantic, not UI state, and matches the mockup; do not use `ChartColors[0..4]` here. Job icon
plates: Surface2 fill + BorderSubtle + Muted icon. Status/sidebar dots: `Success.Base` disc with a
3px `Success.Subtle` halo ring. Status bar surface: `SurfaceLevel.Header`. Both themes must pass
without any hardcoded colors (DRUI020 enforces tokens at build).

## 8. GAPS — framework capabilities the mockup implies but that do not exist

1. **Donut per-slice semantic colors.** `Chart.VisibleSlices()` (Chart.cs ~line 681) always assigns
   `Tokens.ChartColors[i % len]` — `ChartSeries.Color` is per-series and pie slices come from one
   series, so the mockup's Success/Destructive/Subtle slices cannot be expressed. Evidence: read
   `VisibleSlices()` + `ChartSeries.cs` (only `Color`/`Kind` per series). **Minimal proposal:** add
   `public Color?[]? SliceColors { get; set; }` on `Chart`, index-aligned with `Labels`; null array
   or null entry falls back to the palette slot. One resolve-site change; legend/tooltip already
   consume the resolved slice color. Fallback if deferred: ship with palette colors and note the
   deviation.
2. **ComboBox leading icon.** The "Status: all" trigger shows a funnel icon inside the field;
   `ComboBox` exposes no prefix/icon slot (verified: no `Icon`/`Prefix` member; only the built-in
   chevron). **Minimal proposal:** drop the icon (text-only trigger, intent preserved). Do not add
   a framework prop for one showcase.
3. **Badge with a live spinner.** The "In progress"/"Running" badges embed a spinning arc. `Badge`
   supports a static `Icon` only (verified `Badge.cs` — `IconPainter.Stroke`, no frame ticking).
   **Minimal proposal:** use `Badge` with static `IconKind.LoaderCircle`. Motionless is acceptable
   (§7 motion: no ambient loops outside progress; a static glyph reads fine and keeps captures
   deterministic). No framework change.
4. **SidebarItem trailing badge.** The Jobs nav row carries a right-aligned count Badge
   (`.sidebar-item .badge { margin-left:auto }`). `SidebarItem` (Panel subclass built via
   `SidebarSection.AddItem(icon, label)`) exposes no trailing-content slot, and `AppShell`'s
   `ShellPage` has no badge field. Evidence: read `AppShell.BuildSidebar` + `SidebarItem.cs` public
   surface. **Minimal proposal:** add `public Control? Trailing { get; set; }` to `SidebarItem`
   (right-docked in its existing layout) and an optional `Badge` text on `ShellPage` that AppShell
   forwards. If the framework change is out of scope for this track, omit the count badge and note
   it in the app's README comment.

Checked and NOT gaps (exists): mixed area+line via `ChartSeries.Kind` override; donut center total
(`ShowCenterTotal`/`CenterCaption`); DataGrid checkbox selection column + select-all + events;
custom-painted cells with click (`DataGridColumn.Custom<T>`); per-column alignment; `Stat`; `Kbd`;
`AdornedInput` prefix/suffix; `AppBar` slots; `Sidebar.Footer`; `NotificationBell`; window-scoped
`Toast.Show` with position; multi-window shutdown modes.

## 9. Acceptance checklist

- [ ] `dotnet build "Darkraise Framework.slnx"` succeeds with the new project; DRUI020 clean.
- [ ] `csharpier check` clean.
- [ ] Launcher opens; clicking the Automation dashboard card opens the "Darkraise Jobs" window;
      closing it returns to (does not kill) the launcher.
- [ ] Sidebar shows Monitoring/System sections; Overview carries the current-item marker; clicking
      Jobs/Schedules/… navigates to placeholder pages and moves the marker; footer card visible.
- [ ] App bar: breadcrumb, search field focuses and accepts typing, Kbd chip visible, New job…
      button renders Primary, bell shows a count, account cluster opens its menu.
- [ ] Stat row: four cards with Display-size values and correctly-colored trend badges.
- [ ] Chart: legend, grid lines, area+line series in Success/Destructive; hovering shows crosshair
      + tooltip; legend click toggles a series; switching the segmented range animates new data.
- [ ] Donut: three slices, center "1,284 / runs", legend with values (slice colors per GAP #1
      resolution).
- [ ] Grid: sortable Started column (desc chevron), select-all + row checkboxes; checking rows
      updates "{n} selected" and enables Retry run; status filter narrows rows; kebab opens a menu.
- [ ] Retry run flips a checked Failed row to Queued and shows the bottom-right Success toast;
      toast closes on X and auto-dismisses.
- [ ] Status bar renders all five segments at 26px on SurfaceHeader.
- [ ] Both-theme captures of the full window (dark + light) via the showcase capture harness
      (reuse the demo's `DRUI_CAPTURE_DIR` pattern); no timers running → captures reproducible.
- [ ] No orphaned processes after run (`dotnet build-server shutdown`; kill launched app).
