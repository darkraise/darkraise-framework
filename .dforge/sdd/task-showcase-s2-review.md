# Stage 2 review — Automation dashboard showcase ("Darkraise Jobs")

Reviewer pass over `c1a9c4e..114f53d` (13 commits). Reviewed in an isolated worktree pinned at
`114f53d` (`.claude/worktrees/s2-review`), created detached so the concurrent Stage-3 implementer
in the main tree was never touched. All build/test evidence below is from the pinned range.

Primary subjects: `45724b3` (DataGrid.SortBy column-reference fix), `01f4fcb` (window-ready seam +
`ShellPage.Badge` + `SidebarFooter`), `bee2d40`/`39dfa31` (the dashboard app + its tests),
`01b83d3` (launcher photo-card removal). The interleaved S1 fix round (`468bed8`/`941e6aa`/`15e68cd`/
`85b1d7e`) was spot-checked only, as briefed.

## Verdict: APPROVE (ship)

The framework fix (`45724b3`) is correct at the root — a column *reference* resolved to a live
index, not a patched offset — and every existing sort path agrees with it post-fix. The scaffold
seams (`ShellPage.Badge`, `SidebarFooter`, the `IWindowAware` window-ready hook) are minimal,
AOT-safe, and forwarded correctly. The app is spec-faithful; each of its five named deviations is an
honest, framework-constraint-driven adaptation (one is not even a deviation — it is the spec's own
second option). The +53 tests are substantive with real teeth, not vacuous. Build is clean, the suite
is **6,488 / 1 / 0 exactly** as the report claims, and the S1 fix-round teeth hold. Every finding
below is LOW or INFO; none blocks the merge, and only one touches `src` (a doc-comment defect, no
build diagnostic).

## Verification performed (evidence)

| Check | Result |
|---|---|
| `dotnet build "Darkraise Framework.slnx"` (Debug) | Build succeeded, **0 errors**, 389 warnings (pre-existing trim/nullable set); DRUI020 is error-severity, so its silence is confirmed by the 0-error build |
| `dotnet test` (full suite, `--no-build`) | **Failed: 0, Passed: 6488, Skipped: 1, Total: 6489** — matches the report exactly |
| SortBy fix root-cause trace | Column-reference overload resolves live index via `Columns.IndexOf`; the 8.3-era `OnColumnInsertedAt`/`OnColumnRemovedAt` keep `_sortColumn`/`_focusCol` aligned across marker insert/remove — the fix is at the reference level, offsets never appear |
| Sort-path agreement | Header click (`CycleSort` w/ live `ColumnFromX` index), D-7 Ctrl+Up (`HandleHeaderFocusKey` → `CycleSort`), `EnsureSortStateInitialized`, and `SortChanged` all operate on live indices — no divergence |
| Selection-column-shift test teeth | `ShowSelectionColumn` setter inserts the marker **eagerly** (`SelectionColumn.cs:44`), so `SortBy_ColumnObject_SurvivesTheSelectionColumnIndexShift` genuinely exercises the shift (started at index 2); a wrong-index resolution would fail its `SourceIndexForTest(0)==1` assertion |
| `IconPainter` accessibility (Hosted-cell rationale) | `internal static class IconPainter` (`IconPainter.cs:13`) confirmed — a `Custom` paint hook in the sample assembly genuinely cannot stroke Lucide glyphs; the Hosted-cell adaptation is justified |
| Duplicate `<summary>` → CS1571? | **No** — targeted `--no-incremental` rebuild of `Darkraise.Win32UI` emits 0 CS1571 (the compiler warns on duplicate `<param>`, not duplicate `<summary>`); the defect is silent, cosmetic-only |
| S1 fix-round teeth (spot-check) | A1 `AccentSwatchRow.TokensChangedRepaintsForTests` counter frozen-after-dispose assertion present; A2 `ToolbarSeparator_PaintsItsHairlineAsContent` asserts the single BorderSubtle `FillRectangle` (W=1, H=18) — both exist and assert real side-effects, both green in the suite |
| Process hygiene | `dotnet build-server shutdown` clean; no `testhost`/`vstest`/`Win32UIShowcase` processes remain |

I did not launch the live windows (sanctioned but optional). The runtime behaviour is corroborated by
the green +53-test suite (which pins the seed, filter, retry, range-swap, and sort logic HWND-free),
the report's detailed runtime observations, and my static trace of the seam ordering below. I flag
this so the coordinator can decide whether a live pass adds anything; I judged it did not.

## Priority-by-priority

### 1. `45724b3` DataGrid.SortBy column-reference fix (src) — CORRECT, root-level

The live bug: with `ShowSelectionColumn = true` the grid inserts a checkbox column at `Columns[0]`,
so a hard-coded declared index selected the wrong (getter-less) column; `ApplySort` early-returned on
the null `ValueGetter`, rows fell back to source order (which resembled Started-desc), and the chevron
painted on the Duration header. The RUN caught what no assertion did.

The fix adds `SortBy(DataGridColumn column, SortDirection?)` which does
`Columns.IndexOf(column)` and delegates to the int overload. This is the correct root fix:

- **Reference, not offset.** The live position is resolved at call time; nothing hard-codes or
  patches an index delta.
- **The index-shift class is pinned by pre-existing bookkeeping.** `OnColumnInsertedAt(0)` bumps
  `_sortColumn`/`_focusCol` when the marker is inserted, and `OnColumnRemovedAt` reverses it
  (`DataGrid.SelectionColumn.cs:150-168`). So even if `SortBy` were called *before* the marker exists,
  the later insertion keeps `_sortColumn` aligned — the fix is double-safe against ordering. In the
  dashboard, the marker is in fact inserted eagerly (object-initializer `ShowSelectionColumn = true`
  runs before the columns are added), so `_startedColumn` resolves to its true live index directly.
- **All sort paths agree.** Header click (`CycleSort`), D-7 Ctrl+Up keyboard sort
  (`HandleHeaderFocusKey` → `CycleSort`), `EnsureSortStateInitialized`, and `SortBy` all use live
  indices; the `SortChanged` event carries the `DataGridColumn` reference (not an index), so
  consumers are shift-immune by construction.
- **Getter-less column now sorts correctly.** `_startedColumn` carries `text: r => ... r.Started`, so
  the Started column has a `ValueGetter`; queued rows emit an empty key and, under descending order,
  sort to the bottom — matching the report and the mockup's intent.

Tests (9 total): reorder, direction/owner, clear-others, clear-to-source, `SortChanged`,
reapply-after-reassignment, out-of-range throw, the **column-object shift survival** test, and
not-in-grid throw. The shift test has teeth (see the evidence table). See finding **F1** for the one
blemish: a stray duplicate doc-comment introduced alongside the overload.

### 2. `01f4fcb` window-ready seam + `ShellPage.Badge` + `SidebarFooter` (src/scaffold) — CORRECT

- **`IWindowAware` / `OnWindowReady`** (`ShowcaseWindows.cs`): delivered to both a view *and* a VM
  that implements it (`if (view is IWindowAware) …; if (vm is IWindowAware) …`). For the dashboard the
  view is the framework `AppShellView` (not `IWindowAware`) and the VM is, so only the VM branch
  fires; for Stage-1 Settings only the view branch fired. The two calls target different objects, so
  no double-invocation risk exists here. **AOT-safe** — a plain `is` pattern; the only RUC surface is
  the pre-existing `CreateViewWithInstance` (IL2026), unchanged by this seam.
- **Ordering is correct** (traced): `OnWindowReady` sets `_window` *before* `ObserveActivation(vm.ActivateAsync())`
  triggers the first navigation, so `CreateOverview` sees a non-null window when it assigns
  `HostWindow`/`ToastPresenter`. This closes the Stage-0 deferral the shell VM needed for Ctrl+K and
  the kebab HWND anchor.
- **`ShellPage.Badge`** (private-init, carried by both `ForControl`/`ForScreen`) → `AppShell.BuildSidebar`
  forwards a non-empty badge to `SidebarItem.Trailing = new Badge { Size = Sm }` (`AppShell.cs:184-185`).
  `SidebarItem.Trailing` (FW-2) right-docks past the label, makes a non-focusable trailing control
  hit-test-transparent, and **hides it while the rail is collapsed** (`_trailing.Visible = !_isCollapsed`)
  — so the count badge does not leak into the collapsed square. Correct forwarding.
- **`AppShellViewModel.SidebarFooter`** → `AppShellView.BuildView` forwards to `shell.Sidebar.Footer`.
  Tested both set and null.

Badge/footer coverage (4 tests) pins forwarding, both factories, the empty-badge null case, and the
Sm size — all with teeth.

### 3. The app (`bee2d40`) — spec-faithful, well-composed

- **Shell composition** (`DashboardShellViewModel`): six pages in Monitoring/System, Overview
  screen-backed and the rest canonical placeholders; 56px `AppBar` (breadcrumb / Ctrl+K search /
  New-job / bell / account cluster), status bar as `BottomPanel`, job-server `HaloDot` card as
  `SidebarFooter`. Placeholder pages carry a working "Back to overview" button.
- **Transient VM deviation — sound, and correctly distinguished from Settings' singleton.** The shell
  VM *owns live controls* (`AppBar`, `BottomPanel`, `SidebarFooter`) that `Window.DisposeContentTree`
  disposes on close; a singleton would host disposed controls on reopen. Settings' VM held only data,
  so a singleton correctly survived reopen keeping edits. Different requirements → different lifetimes;
  the determinism contract also wants a fresh seed per window. This is the right call, not a drift.
- **Deterministic seed** (`DashboardSeed`): the seven mockup rows as spec-exact literals padded to 28
  by three status-rotation batches (the single 64% Running row is preserved); stats, 24h/7d/30d chart
  tables (14:00 → 144/12 decode point pinned), donut 976/103/205 = 1,284, status-bar literals. No
  clocks, no randomness; `Runs_AreDeterministicAcrossCalls` pins sequence equality.
- **Retry-to-queued flow** (`OverviewViewModel`): `RetryChecked`/`RetryRun` flip only `Failed` rows to
  `Queued`, clear the checked set, re-filter, and toast; a non-failed selection produces an honest Info
  "Nothing to retry" toast naming the run (see deviation adjudication). See **F2** for a latent
  `IndexOf` fragility in `Requeue` — not a bug today.
- **Chart range switching + SliceColors**: `ApplyRange` rebuilds both series (so the built-in data
  animation plays) with live `Success.Base`/`Destructive.Base`; `ApplyDonutColors` sets
  `SliceColors = [Success, Destructive, ForegroundSubtle]`. An invisible `ThemeHook` re-resolves both
  on every theme flip (snapshot `Color`s would otherwise stale). Correct consumption of the FW-4
  `SliceColors` gap landed in Stage 0.
- **Semantic colour usage — clean.** Every colour is token-derived (`Tokens.Success.Base`,
  `Info.Base`, `Warning.Base`, `Surface2/3`, `BorderSubtle`, `Primary.Base`, `ForegroundSubtle`,
  `Success.WithAlpha(70)`, and `ThemeColor.*`). **No raw `Color`/hex literals** in any app file. The
  status chips custom-paint the framework Badge recipe (semantic Base + Foreground; Queued =
  Surface3). As the samples analyzer I found nothing DRUI020-class.

### 4. Launcher (`01b83d3`) — photo card gone, roster pinned, copy consistent

Four cards (settings/dashboard/code-editor/datamanager), stages 1–4; the Darkfoto placeholder is
removed (deferred to the darkfoto repo per `9e74754`). Heading now reads "Four apps…"; placeholder
status bars read "Stage N of 4". `ShowcaseAppsTests` (4 tests) pins the count == 4, no "photo" key,
the four keys/stages in order, and the dashboard's stock-Zap card (empty `Mark`). Copy is consistent.

### 5. Deviation adjudication (the five named + others)

| Deviation | Verdict |
|---|---|
| **UniformGrid stat row** (not WrapPanel) | **Not a deviation** — spec §2.1 explicitly offers "UniformGrid with 4 columns" as the second option; the `1fr` stretch matches the mockup better than fixed-width WrapPanel cards. Honest. |
| **Hosted job cells** (not `Custom` paint hook) | **Honest, constraint-driven** — `IconPainter` is `internal` (verified), so a sample-assembly paint hook cannot render Lucide glyphs; Hosted cells are the framework's own idiom for live controls in cells, and the spec itself lists Hosted as an option for the status column. |
| **Text-only toast** (no "View run" action) | **Honest, spec-sanctioned** — spec §3 says "action button … if trivial, else text-only"; no `Toast`/`NotificationCard` action seam exists. |
| **Green/Sky badge hues** (not semantic Success/Info) | **Honest, framework-limited** — `Badge.BadgeVariant` has no Success/Info; Green/Sky/Destructive are the closest theme-aware accent presets. Minor inconsistency worth noting: the stat deltas use the stock Badge accent hues while the grid status chips custom-paint the true semantic tokens; both are defensible, but a reader may wonder why the two "status colour" surfaces resolve colour differently. Non-blocking. |
| **Transient VMs** | **Honest, well-justified** — see Priority 3; correctly distinguished from the Settings singleton. |
| Status bar 24px `CellSm` (not spec 26) | Honest — shared-doc ruling #3, same as Stage 1; pinned by a test. |
| "Nothing to retry" Info toast (not fake Success) | Honest — spec said "it still toasts (toast text names the checked run)"; the impl does exactly that, more truthfully than a fake success. |
| YMax 160 → 200-top axis; chart/donut heights 240/236 | Honest — the Chart rounds tick steps and reserves legend/axis bands; data max and shape preserved. |
| Grid min-width ~880 not enforced | Honest — flex columns compress; at the 960 min window the grid stays fully visible. |

### 6. Vacuity sampling (+53 tests) — substantive

Spot-checked `DataGridSortByTests` (9), `AppShellTests`/`AppShellViewTests` badge+footer (4),
`DashboardSeedTests` (literal/decode/determinism pins), `DashboardOverviewViewModelTests` (filter,
checked, both retry paths, honest no-op, filter-drop, range swap, refresh), `DashboardShellViewModelTests`
(page order, categories, badge, title bar, AppBar slots, status-bar recipe), `ShowcaseAppsTests`
(roster). None are vacuous — each asserts a concrete, revert-sensitive side-effect. The runtime
claims (suite 6,488/1/0, clean build) are corroborated independently.

## Ranked findings (all LOW/INFO — none blocking)

**F1 — LOW (src / `DataGrid.cs`).** The `SortBy(DataGridColumn, SortDirection?)` overload carries a
duplicate `<summary>`. Lines 282–293 are one contiguous `///` block with **two** `<summary>`
elements above `public void SortBy(DataGridColumn column, …)` (line 294): the first (282–288) actually
documents the *int* overload ("index into `Columns`… assigning `ItemsSource` drops the sorted order,
re-apply…"), and it is now orphaned there — `public void SortBy(int columnIndex, …)` (line 303) has no
doc comment at all. This emits **no compiler diagnostic** (C# warns on duplicate `<param>` = CS1571,
but not duplicate `<summary>` — verified 0 CS1571 in a targeted rebuild despite
`GenerateDocumentationFile=true`), so it is cosmetic. **Fix:** move the 282–288 `<summary>` block down
to immediately above `SortBy(int columnIndex, …)` (line 303), leaving the reference overload with only
its own 289–293 summary.

**F2 — INFO (app / `OverviewViewModel.Requeue`).** `Requeue` locates the row with
`_runs.IndexOf(run)`, which relies on `JobRun` record value-equality. Today it is safe — every row's
`Job` string is unique (the seven base names plus "· batch N" suffixes), so `IndexOf` resolves the
intended instance — but it is a latent fragility: a future seed that produced two value-equal rows
would let a retry flip the first match rather than the checked one. **Optional hardening:** track the
checked rows by index/identity rather than value. Not a bug at 114f53d.

**F3 — INFO (app / `OverviewView` and `DashboardShellViewModel`).** Two minor polish items, both
acknowledged-benign: (a) `HaloDot.ComputeBoxStyle() => BoxStyle.Default` is a dead override — `HaloDot`
is a raw `Control`, whose box style never routes to the renderer (the Stage-1 `UsesBoxModel` finding);
it paints via `OnPaintContent`, so the override is pointless but harmless (removable).
(b) The breadcrumb renders "Jobs › Jobs" on the Jobs page (static root crumb "Jobs" + page crumb =
`ActiveItem.DisplayName` = "Jobs"); cosmetic, already noted in the report.

**F4 — INFO (app / `DashboardShellViewModel.BuildAccountCluster`).** The `DropdownMenu { Target =
cluster }` local is discarded; it stays alive via its subscription to the in-tree `cluster` control
and is GC'd with the transient VM graph on window close — no static-event leak, so no action needed.
Noted only because Stage-1's `AccentSwatchRow` explicitly disposes its non-tree `Popover` in
`OnDisposing`, and a reader comparing the two idioms may expect symmetry here. Verified benign.

## Routing summary

- **src (framework):** only **F1** (a doc-comment relocation on `DataGrid.SortBy`, no diagnostic). The
  `45724b3` sort-by-reference fix, the `IWindowAware` seam, `ShellPage.Badge`/`AppShell` forwarding,
  and `AppShellViewModel.SidebarFooter`/`AppShellView` forwarding are all correct and safe for every
  consumer.
- **app / scaffold (showcase):** F2 (retry `IndexOf` hardening), F3 (dead `HaloDot` override +
  cosmetic breadcrumb), F4 (dropdown lifetime — informational only). All optional polish; none block.
- **S1 fix round (already-reviewed-adjacent):** teeth confirmed present and green; nothing further.

Since no immediate fix round is dispatched (per the user directive), F1–F4 are written to be executed
after the pause without re-discovery: each names the exact file, line range, and the concrete change.
