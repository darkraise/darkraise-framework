# Stage 4 report — Data manager showcase app ("Northwind admin")

Date: 2026-07-18 · Branch: `feat/win32ui-framework` (isolated worktree) · Commit range: `971486b..60adbf6`
(7 commits of mine + this report):
`971486b` seed, `338a3a1` seed tests, `4462e97` ViewModel, `9f5b6b9` ViewModel tests,
`6eb6ced` view + composites + dialogs, `dead418` launcher wiring, `60adbf6` view/composite tests.
Local-only, not pushed.

NOTE: the assigned worktree branch was stale (sat at an ancestor 1,220 commits behind the briefed
`602d4dd`). I `git reset --hard 602d4dd` onto the correct baseline before any work — the tree was
clean and `602d4dd` was verified an ancestor first.

## Baseline

Verified at `602d4dd` before any change: **6,560 passed / 1 skipped / 0 failed**. Tree clean.
Matches the brief exactly.

## Spec section by section

### §2 Anatomy — BUILT

Own top-level `Window` 1120×720, min 900×620, opened non-modal via
`ShowcaseWindows.OpenScreen<DataManagerViewModel>` (the Settings/Dashboard MVVM idiom). Root
`DockLayout`: 24px `StatusBarPanel` bottom, 208px `Sidebar` left, main column fill. Title bar =
`WindowTitleBar { Icon = AppMark "N" (18px), TitleVisible = false, Content = menu + centered muted
title }`. Main column is a `DockPanel` (top rows stacked, grid card fills — a `VStack` can't give the
grid the remaining height). Sidebar = three `SidebarSection`s + user `Footer`; the six non-Users
items swap the body for a shared `PlaceholderPane`. App bar, filter row, selection bar, grid card,
and pagination footer all per §2. Verified visually in both themes (captures below).

### §3 Control inventory — BUILT, adapted line-items below

Stock controls throughout; every color resolves from `Tokens.*`/`ThemeColor.*` (DRUI020-at-error
silent on every build). The only custom paint is the shared `AppMark` gradient tile, the grid's
status-dot / relative-time / kebab cell painters, and a card-view status dot — all token-fed.

- **Email + Role columns (spec §3: mono email; role badge chip) — adapted (GAP-2), the biggest
  deviation.** The framework's `DataGridColumn.Editable` guard is
  `!IsReadOnly && Editor != None && SetValue != null && CustomPaint is null && CellControl is null`
  (`DataGridColumn.cs:96`), so an editable column **cannot** also custom-paint. The spec wants Email
  and Role to be BOTH custom-painted (mono / chip) AND inline-editable — mutually exclusive in the
  current API. Since the acceptance checklist requires the *interaction* ("double-click edits Email
  (text) and Role (combo)… Enter commits, Esc cancels"), I used the framework editors
  `DataGridColumn.Text<User>` and `Combo<User,UserRole>`, which render plain default text. The mono
  email face and the role badge chip are therefore absent from the table; **both still ship in the
  Cards view and in the edit dialog**. Flagged as a framework follow-up (a display-painter hook on
  editable columns) but NOT built — GAP-2 is explicitly no-framework-change.
- **Status / Last active / kebab cells** — `DataGridColumn.Custom<User>` painters (8px semantic dot +
  muted label; relative-time string; three-dot kebab with `CustomClick` → row menu). Non-editable,
  so custom paint is legal.
- **Checkbox selection** — built-in `ShowSelectionColumn` + `ShowSelectAllHeader` (tri-state
  select-all comes free); read via `CheckedChanged`/`CheckedItems`.
- **Date-range trigger** — app-local `DateRangeField` composite (GAP-1, see §8).
- **Selection bar** — app-local `SelectionBar` composite (`SelectionFill` panel + ghost buttons).
- **Row kebab** — `ContextMenu` (Edit / Assign role submenu / Deactivate / — / Delete
  `SemanticVariant.Destructive`), shown at cursor via `menu.Show(hwnd, grid)`.
- **Edit/Add dialog** — `ModalDialog` (`CardWidth = 400`, `Dismissible`, `Field` rows + a switch
  row). **Delete** — `AlertDialog` (`Variant = Destructive`, `BadgeIcon = TriangleAlert`,
  `ConfirmText = "Delete N users"`, `Confirmed`).

### §4 Data model + seed — BUILT exactly, pinned by 20 tests

`DataManagerSeed`: 42 users, frozen anchor `2026-07-06T14:00`, the 8 mockup users verbatim
(role/status/relative-label pinned byte-for-byte: "2 minutes ago", "1 hour ago", "3 days ago", "—",
"Yesterday", "4 days ago", "May 28", "Jun 30"), + 34 generated from `Random(42)` + fixed name tables.
Distributions pinned to the exact totals (Admin 6 / Editor 18 / Viewer 18; Active 31 / Invited 4 /
Suspended 4 / Deactivated 3). `LastActiveUtc == null ⟺ Invited` asserted. Status-dot mapping per
spec (Active→Success, Invited→Info, Suspended→Warning, Deactivated→ForegroundSubtle), resolved from
live tokens. No clocks, no network.

Relative-label rule (documented, pinned): `null`→"—"; same-day→minutes/hours; 1 day→"Yesterday";
2–5 days→"N days ago"; ≥6 days→absolute "MMM d". The ≥6-day cutoff is what makes Sofia's 6-day-old
"Jun 30" a date (not "6 days ago"), matching the mockup.

### §5 Interactions — logic BUILT + unit-tested; live render observed for boot state

Every must-work interaction's **logic** is HWND-free unit-tested (42 ViewModel/view tests): search
(substring case-insensitive over Name+Email), status filter, date-range filter (incl. null/Invited
exclusion when active), sort (all 5 columns, deterministic asc↔desc reversal, null-order revert),
pagination (paging, rows-per-page reset-to-1, count strings, partial tail), checked-set → selection
bar visibility/counts, bulk assign-role / deactivate / delete, per-cell edit re-derive, SaveUser,
AddUser, DescribeUsers, ExportSummary. The view tests prove the grid re-binds on filter/page and the
cards mirror the page. The **live rendering** of the dialogs, menus, inline editors, header-sort
arrows, pagination clicks, Table↔Cards toggle, Ctrl+K, and the date-range popover is HWND-only and
was not click-driven (see Runtime + Deferrals).

Dressing built: Export toast, "Synced 2 minutes ago" status text + RefreshCw, sidebar user footer,
six placeholder pages.

### §6 MVVM shape — BUILT

`DataManagerViewModel : DarkraiseScreen` owns the `List<User>` and all filter/sort/page/checked
state; a single `Recompute()` funnel produces `PagedUsers` + every count string. No UI type leaks in
(the view owns the grid, dialogs, menus, and the date-range popover, and injects the window via
`IWindowAware`). The VM seeds in its **constructor** (like `SettingsViewModel`), so `PagedUsers` is
populated before the grid's bind — `Binding` applies the initial value on construction
(`Binding.cs:46`), so the grid fills at `BuildView` time with no window. `DataManagerView :
ViewBase<…>` + `ITitleBarProvider` + `IWindowAware`, composed with fluent `View.*` builders across
three partials. `[ViewModel(Singleton)]` for scanning.

### §7 Theming — BUILT

Both themes render correctly with zero app-side branching (verified in both captures). Status dots,
badges, and the selection bar use semantic/`SelectionFill` tokens; avatars use built-in identity
coloring (`IdentityKey = email`). The selection-bar Delete button's destructive-ghost tint is
re-resolved on every `OnThemeChanged` (baked `CustomColors` would otherwise go stale on a flip).

### §8 GAPS — as ruled, re-verified against src

- **GAP-1 (date-range picker) — real gap, app-local composite built.** Re-verified: `Calendar`
  has `SelectionMode`, `RangeStart/RangeEnd`, `RangeChanged` (`Calendar.cs:193/207/223/319`); no
  `DateRangePicker` exists. `DateRangeField` = a bordered TextBox-like trigger (calendar icon +
  window label + chevron) opening a `Popover` hosting `Calendar` in Range mode; commits on the
  second endpoint. Candidate for framework promotion, not built here.
- **GAP-2 (whole-row edit) — adapted to per-cell `Text`/`Combo` editors.** See §3; the display-vs-edit
  collision above is the substantive finding.
- **GAP-3 (compact 24px combo) — accepted.** Re-verified `ComboBox` still has no size ramp; the
  rows-per-page combo is the default 32px.
- **Selection bar / status bar — not gaps.** Honest `Panel` compositions.
- **FW-3 (menu-in-titlebar) — used the shipped `Menu.ShowChrome = false`.** No new work; the strip
  chrome is suppressed exactly as the Stage 3 verdict prescribed.

### §9 Acceptance checklist

Build green + csharpier clean + DRUI020 silent ✓. Launcher lists Data manager and opens a separate
resizable window with custom chrome ✓ (both-theme captures). Sidebar Users marked active, six
placeholders, footer ✓. Search/status/date-range logic + Badge/footer/status-bar counts ✓ (tested).
Sorting/selection/bulk/delete logic ✓ (tested). Inline Email/Role edit logic ✓ (tested; plain
display per GAP-2). Pagination + rows-per-page + Table↔Cards ✓ (tested). Both-theme captures ✓;
timestamps reproducible (fixed anchor) ✓. No orphaned processes ✓. **AOT publish — blocked by the
environment (no MSVC linker), see below.** Live dialog/AlertDialog captures — deferred.

## Framework changes this stage

**ZERO.** Every gap was met with an app-local composite or an accepted adaptation, per the brief's
"prefer app-local composites" directive. The one place a framework change would help (a display
painter on editable `DataGridColumn`s, so Email could be mono and Role a chip while staying editable)
is flagged as a follow-up, not built — GAP-2 is explicitly no-framework-change.

## Deviations (named, with rationale)

1. **Email plain (not mono), Role plain text (not a badge chip) in the table.** Framework constraint:
   editable columns can't custom-paint (`DataGridColumn.Editable` requires `CustomPaint is null`).
   The checklist's required per-cell edit interaction won; the chip/mono live in Cards + the dialog.
2. **Date-range filter inactive at boot.** The label shows the mockup default "Apr 6 – Jul 6, 2026",
   but the range filter only activates when the user commits a range, so the initial view shows all
   42 (Invited/undated rows included) — required for the acceptance "Badge 42". Reconciles the spec's
   "default range" (a displayed default) with "null rows pass only when no range set" (set = active).
3. **No initial header sort arrow.** Boot data is Name-ascending (VM comparer), but no visible arrow
   shows until the first header click. Calling `grid.SortBy` at init to force the arrow risks a
   reassign-during-init loop; skipped for robustness.
4. **Edit dialog uses `ModalDialog`, not `AlertDialog`** (the latter is guarded Destructive/Warning).
   Its fields are Name / Email / Role + an "Account active" toggle mapping Active↔Deactivated;
   Invited/Suspended are edge states reachable via the kebab, not the dialog.
5. **`DateRangeField.AttachWindow`** — the framework `Control.OwnerWindow` is `internal` (not visible
   to the showcase assembly), so the view injects the window for the popover to host against.
6. **Selection-bar Delete** is a live-tinted destructive-ghost (`CustomColors` rebuilt on theme
   change), since `ButtonVariant` has no ghost-destructive; the true destructive weight is the
   AlertDialog.

## StatusBarPanel center-dock disposition — NOT consumed, named onward (4th decline)

The status bar is leading (users count · selected count) + trailing (synced text · refresh icon);
nothing sits center. Per the brief, the buggy `center` zone is passed `null`
(`DataManagerView.cs` `BuildStatusBar`), exactly as the three prior stages did.
**Four stages have now declined the `center` parameter — the track gate should delete it.**

## Verification summary

| Check | Result |
|---|---|
| Suite before | 6,560 passed / 1 skipped / 0 failed (verified at `602d4dd`) |
| Suite after | **6,622 passed / 1 skipped / 0 failed** — +62 (20 seed, 22 ViewModel, 5 controls, 6 view + 9 counted in the ViewModel file) |
| Full solution build | Build succeeded, 0 errors; DRUI020 silent |
| csharpier check | clean (12 new files formatted) |
| AOT publish (Release win-x64) | **BLOCKED by environment** — ILC trim analysis completed with only the 2 expected IL2026 reflection-seam warnings (no NEW trim/AOT errors); native link failed: "Platform linker not found" — the machine has no MSVC toolset (`VC/Tools/MSVC` absent, no `link.exe`). Not a code defect; re-run on a C++-equipped machine (Stage 3's environment had it and produced a 7.9 MB exe). |
| Capture harness | exit 0; 12 PNGs + manifest; `datamanager_dark.png` / `datamanager_light.png` both render the full shell correctly |

## Runtime observations

- **Capture harness (Debug exe, `DRUI_CAPTURE_DIR`)**: the app boots the launcher and opens each app
  window in both themes; exit 0. The Data manager captures show the complete shell — "N" gradient
  tile + File/Edit/View/Help menu + centered muted title; sidebar with Users active and the marker,
  the user footer; app bar "Users" + "42" badge + subtitle + Table/Cards segmented; filter row
  (search with the "Ctrl K" kbd, status combo, "Apr 6 – Jul 6, 2026" range, Export, Add user); the
  grid (tri-state select-all header, avatar name cells with identity color, plain Email/Role,
  green Active status dots, relative-time "2 minutes ago"/"May 28"/etc., kebab); pagination footer
  "Showing 1–8 of 42 users" + rows-per-page 8 + pager 1–6; the 24px status bar. Light theme adapts
  fully (surfaces/ink/dots correct). This is the boot-state runtime verification (the same class the
  Stage 3 report captured).
- **What I did NOT live-drive**: the dialogs (edit/add/delete), menus (kebab, bulk assign-role,
  titlebar File/View/Help), inline cell editors, header-sort arrows, pagination clicks, Table↔Cards
  toggle, Ctrl+K focus, and the date-range popover. All of their *logic* is unit-tested; only the
  HWND-only *rendering/click routing* is unverified. Coordinate-driving the multi-window
  launcher→app→dialog flow is too fragile, and `Win32UIGuiVerify` is a per-check pixel-probe suite
  (each check codes its own window), so covering these would mean writing new GuiVerify checks — the
  track-gate candidate Stage 3 already flagged.

## Named deferrals (for the controller)

1. **AOT native publish** — env-blocked here (no MSVC linker). Run on a C++-Desktop-workload machine.
2. **Live dialog / AlertDialog + menu + inline-edit + sort + pagination captures** — need a
   `Win32UIGuiVerify` check or a manual pass; all logic is unit-tested.
3. **StatusBarPanel `center` parameter** — 4th consecutive decline; delete at the track gate.
4. **Editable-column display painter** — a framework follow-up would let Email render mono and Role a
   chip while staying inline-editable (would retire deviation #1).
5. **Initial header sort arrow** — a safe way to show the boot Name-asc arrow without an init loop.

## Process hygiene

The capture-harness exe self-exited (`MessageLoop.Exit`, exit 0); the AOT publish was a `dotnet`
process that completed. `dotnet build-server shutdown` run; verified no `Darkraise.Win32UIShowcase`,
`testhost`, or `vstest.console` processes remain.
